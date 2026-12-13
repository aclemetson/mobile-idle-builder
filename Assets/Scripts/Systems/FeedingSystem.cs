using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Living worlds (Biology): carries items without belts. Every building hands what it made to the buildings whose
    /// recipe uses it and that can reach it, sharing in turns until each input is full. The rest is sold to Maxwell's
    /// Demon, or goes to the inventory when the building is set to Keep.
    ///
    /// Items put in the Demon's input are paid and counted for the world tasks by <see cref="EntropySinkSystem"/>,
    /// exactly like items that arrive by belt. The offline counterpart is <see cref="LivingIdleAnalyzer"/>.
    /// </summary>
    [BurstCompile]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(ProductionSystem))]
    [UpdateAfter(typeof(CollectorSystem))]
    [UpdateBefore(typeof(EntropySinkSystem))]
    public partial struct FeedingSystem : ISystem
    {
        const int MaxLoggedFeeds = 256;   // dropped when nothing draws them (tests, batch mode)

        // Who can reach whom, rebuilt only when a building appears, goes or moves: the eaters in reach of building i
        // are _eaters[_first[i] .. _first[i + 1]), as indices into _nodes.
        NativeList<Entity> _nodes;
        NativeList<int>    _first;
        NativeList<int>    _eaters;
        ulong              _layoutHash;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            _nodes  = new NativeList<Entity>(64, Allocator.Persistent);
            _first  = new NativeList<int>(65, Allocator.Persistent);
            _eaters = new NativeList<int>(256, Allocator.Persistent);
            state.RequireForUpdate<LivingBuilding>();
        }

        [BurstCompile]
        public void OnDestroy(ref SystemState state)
        {
            _nodes.Dispose();
            _first.Dispose();
            _eaters.Dispose();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            RefreshLayout(ref state);

            Entity demon = Entity.Null;
            foreach (var (bd, e) in SystemAPI.Query<RefRO<BuildingData>>()
                         .WithAll<DemonTag, EntropySinkTag, BuildingInputSlot>().WithEntityAccess())
                if (bd.ValueRO.IsActive) { demon = e; break; }

            bool hasInventory = SystemAPI.TryGetSingletonBuffer<InventorySlot>(out var inventory);
            bool logging      = SystemAPI.TryGetSingletonBuffer<FeedEvent>(out var log);
            if (logging && log.Length > MaxLoggedFeeds) log.Clear();

            for (int p = 0; p < _nodes.Length; p++)
            {
                var from = _nodes[p];
                var outputs = SystemAPI.GetBuffer<BuildingOutputSlot>(from);
                if (outputs.Length == 0) continue;
                var living = SystemAPI.GetComponent<LivingBuilding>(from);

                for (int s = outputs.Length - 1; s >= 0; s--)
                {
                    int item = outputs[s].ItemID;
                    int left = outputs[s].Quantity;
                    if (left > 0) left = Feed(ref state, p, item, left, ref living.Cursor, logging, log);

                    if (left > 0 && living.Keep != 0 && hasInventory)
                    {
                        SlotBufferUtils.AddToInventory(ref inventory, item, left);
                        left = 0;
                    }
                    else if (left > 0 && living.Keep == 0 && demon != Entity.Null)
                    {
                        SlotBufferUtils.AddToInputBuffer(SystemAPI.GetBuffer<BuildingInputSlot>(demon), item, left);
                        if (logging) log.Add(new FeedEvent { From = from, To = demon, ItemID = item });
                        left = 0;
                    }

                    if (left <= 0) outputs.RemoveAt(s);
                    else outputs[s] = new BuildingOutputSlot { ItemID = item, Quantity = left };
                }
                SystemAPI.SetComponent(from, living);
            }
        }

        /// <summary>
        /// Shares <paramref name="left"/> of one item between the hungry buildings in reach of node
        /// <paramref name="p"/>, in turns starting at <paramref name="cursor"/>. Returns what nobody had room for.
        /// </summary>
        int Feed(ref SystemState state, int p, int item, int left, ref int cursor, bool logging, DynamicBuffer<FeedEvent> log)
        {
            int first = _first[p], count = _first[p + 1] - first;
            while (left > 0 && count > 0)
            {
                int hungry = 0;
                for (int i = 0; i < count; i++)
                    if (Room(ref state, _nodes[_eaters[first + i]], item) > 0) hungry++;
                if (hungry == 0) break;

                int share = math.max(1, left / hungry);
                int start = cursor;
                for (int i = 0; i < count && left > 0; i++)
                {
                    int k    = (int)((uint)(start + i) % (uint)count);
                    var to   = _nodes[_eaters[first + k]];
                    int give = math.min(math.min(Room(ref state, to, item), share), left);
                    if (give <= 0) continue;
                    SlotBufferUtils.AddToInputBuffer(SystemAPI.GetBuffer<BuildingInputSlot>(to), item, give);
                    if (logging) log.Add(new FeedEvent { From = _nodes[p], To = to, ItemID = item });
                    left  -= give;
                    cursor = k + 1;
                }
            }
            return left;
        }

        /// <summary>How many more of <paramref name="item"/> this building takes (0 when its recipe doesn't use it).</summary>
        int Room(ref SystemState state, Entity eater, int item)
        {
            if (SystemAPI.HasComponent<InputOff>(eater)) return 0;   // switched off by the player
            if (!InputAcceptance.RecipeUses(SystemAPI.GetBuffer<RecipeInputSlot>(eater), item)) return 0;
            return SystemAPI.GetComponent<BuildingInventoryConfig>(eater).InputCapacity
                 - SlotBufferUtils.CountInInputBuffer(SystemAPI.GetBuffer<BuildingInputSlot>(eater), item);
        }

        void RefreshLayout(ref SystemState state)
        {
            ulong hash = 14695981039346656037UL;
            foreach (var (living, pos, e) in SystemAPI.Query<RefRO<LivingBuilding>, RefRO<GridPosition>>()
                         .WithAll<RecipeInputSlot, BuildingInputSlot, BuildingOutputSlot>()
                         .WithAll<BuildingInventoryConfig>().WithEntityAccess())
            {
                hash = (hash ^ (uint)e.Index) * 1099511628211UL;
                hash = (hash ^ (uint)e.Version) * 1099511628211UL;
                hash = (hash ^ (uint)pos.ValueRO.Cell.x) * 1099511628211UL;
                hash = (hash ^ (uint)pos.ValueRO.Cell.y) * 1099511628211UL;
                hash = (hash ^ math.asuint(living.ValueRO.Reach)) * 1099511628211UL;
            }
            if (hash == _layoutHash && _first.Length > 0) return;
            _layoutHash = hash;

            _nodes.Clear(); _first.Clear(); _eaters.Clear();
            var rects = new NativeList<int4>(64, Allocator.Temp);
            var reach = new NativeList<float>(64, Allocator.Temp);
            foreach (var (living, pos, e) in SystemAPI.Query<RefRO<LivingBuilding>, RefRO<GridPosition>>()
                         .WithAll<RecipeInputSlot, BuildingInputSlot, BuildingOutputSlot>()
                         .WithAll<BuildingInventoryConfig>().WithEntityAccess())
            {
                int2 size = 1;
                if (SystemAPI.HasComponent<BuildingFootprint>(e))
                {
                    var fp = SystemAPI.GetComponent<BuildingFootprint>(e);
                    size = new int2(fp.Width, fp.Height);
                }
                _nodes.Add(e);
                rects.Add(new int4(pos.ValueRO.Cell, pos.ValueRO.Cell + size - 1));
                reach.Add(living.ValueRO.Reach);
            }
            for (int p = 0; p < _nodes.Length; p++)
            {
                _first.Add(_eaters.Length);
                for (int i = 0; i < _nodes.Length; i++)
                    if (i != p && InReach(rects[i], reach[i], rects[p])) _eaters.Add(i);
            }
            _first.Add(_eaters.Length);
            rects.Dispose();
            reach.Dispose();
        }

        /// <summary>
        /// Burst copy of <see cref="PowerCoverageMath.FootprintWithinRadius"/> (min xy, max xy): the eater's circle
        /// touches the food's square. FeedingSystemTests checks the two agree.
        /// </summary>
        internal static bool InReach(int4 eater, float reach, int4 food)
        {
            if (reach <= 0f) return false;
            float2 size   = eater.zw - eater.xy + 1;
            float2 centre = (float2)(eater.xy + eater.zw) * 0.5f;
            float  radius = reach + math.cmax(size) * 0.5f;
            float2 gap    = math.max(0f, math.max((float2)food.xy - 0.5f - centre, centre - ((float2)food.zw + 0.5f)));
            return math.dot(gap, gap) <= radius * radius;
        }
    }
}
