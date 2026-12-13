using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Runs Storage buildings (Chemistry cycles, docs/agents/tasks/feature-chem-cycles.md; rules in
    /// <see cref="StorageRules"/>). A Storage sits on a stream (or belt): the stream above it ends at its input,
    /// Overflow (its second output port, straight ahead) carries on towards the Calorimeter, and Loop out (its first
    /// output port, at 90 degrees) starts the loop: a channel past the loop's buildings that joins the stream again
    /// above the Storage.
    /// <para>
    /// Every frame it walks the loop from Loop out. Along the loop's own channel (up to where it joins the stream) it
    /// counts the items on the tiles and in the buildings beside them; past the join it only checks that the stream
    /// ends at this Storage (<see cref="StorageStatus.Closed"/>, else <see cref="StorageStatus.Broken"/> says why).
    /// Then it routes what reached its input: into the loop while the loop is short of everything the item carries
    /// (<see cref="StorageRules.Joins"/>), else out of Overflow. <see cref="ConveyorSystem"/> hands Loop out's queue
    /// (<see cref="BuildingOutputSlot"/>) and Overflow's (<see cref="StorageOverflowSlot"/>) to the channels in front.
    /// </para>
    /// <para>
    /// Streams never stall here (#830): the census records where the loop joins the stream
    /// (<see cref="StorageStatus.LoopJoin"/>) and ConveyorSystem gives the loop right of way there; the input takes any
    /// stack; and when Overflow's queue is full in a stream world the rest spills, sold at the surplus rate.
    /// </para>
    /// </summary>
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateBefore(typeof(ConveyorSystem))]
    public partial class StorageSystem : SystemBase
    {
        private readonly Dictionary<Entity, HashSet<Entity>> _flagged = new();   // buildings each Storage set OnLoop on
        private EntityQuery _storageQuery, _segmentQuery, _buildingQuery;
        private double _saleCarry;

        protected override void OnCreate()
        {
            _storageQuery  = GetEntityQuery(typeof(StorageTag), typeof(BuildingInventoryConfig));
            _segmentQuery  = GetEntityQuery(typeof(ConveyorSegmentData));
            _buildingQuery = GetEntityQuery(typeof(BuildingData), typeof(GridPosition));
            RequireForUpdate<StorageTag>();
        }

        protected override void OnUpdate()
        {
            var storages = _storageQuery.ToEntityArray(Allocator.Temp);
            ForgetRemoved(storages);
            BuildMaps(out var segMap, out var buildingMap, out var inbound);

            for (int s = 0; s < storages.Length; s++)
            {
                var e = storages[s];
                var budget = StorageRules.Budget(ReadTargets(EntityManager, e), StorageRules.KeysOfItem);

                var members = new List<Entity>();
                var slack   = new Dictionary<int, int>();
                var held    = Census(e, segMap, buildingMap, inbound, members, slack, out var broken,
                                     out var loopFeeder, out var loopJoin);

                var st = EntityManager.GetComponentData<StorageStatus>(e);
                st.LoopFeeder = loopFeeder;
                st.LoopJoin   = loopJoin;
                st.Closed    = (byte)(broken == StorageRules.Break.None ? 1 : 0);
                st.Broken    = (byte)broken;
                st.Buildings = members.Count;
                MarkCycle(e, members, st.Closed != 0, budget, slack, held, ref st);
                EntityManager.SetComponentData(e, st);
                WriteLoopCounts(EntityManager.GetBuffer<StorageLoopCount>(e), budget, held);

                Route(e, budget, held);
            }

            segMap.Dispose();
            buildingMap.Dispose();
            storages.Dispose();
        }

        // ── Routing ───────────────────────────────────────────────────────────

        private void Route(Entity e, Dictionary<int, int> budget, Dictionary<int, int> held)
        {
            int cap      = EntityManager.GetComponentData<BuildingInventoryConfig>(e).OutputCapacity;
            var input    = EntityManager.GetBuffer<BuildingInputSlot>(e);
            var loopOut  = EntityManager.GetBuffer<BuildingOutputSlot>(e);
            var overflow = EntityManager.GetBuffer<StorageOverflowSlot>(e);
            var seen     = EntityManager.GetBuffer<FilterSeenItem>(e);
            int overflowed = 0;
            // Streams never stall (#830): with the Overflow queue full, what would wait in the input spills over
            // and is sold at the surplus rate, like an open stream mouth. On belts it still waits.
            bool spills = SystemAPI.TryGetSingleton<ActiveWorldRules>(out var rules) && rules.StreamTransport != 0;
            List<(int item, int qty)> spilled = null;
            // A loop running a complete cycle takes only that cycle's items (MarkCycle ran first this frame).
            var cycleItems = Cycles.ItemsOf(EntityManager.GetComponentData<StorageStatus>(e).Cycle - 1);

            for (int i = input.Length - 1; i >= 0; i--)
            {
                int item = input[i].ItemID, qty = input[i].Quantity, moved = 0;
                FilterSystem.RememberSeen(seen, item);
                var keys = StorageRules.KeysOfItem(item);
                bool cycleItem = StorageRules.CycleAdmits(cycleItems, item);
                for (int u = 0; u < qty; u++)
                {
                    if (cycleItem && StorageRules.Joins(budget, held, keys))
                    {
                        // The loop's own material never leaks: while Loop out is backed up it waits here.
                        if (SlotBufferUtils.TotalInOutputBuffer(loopOut) >= cap) break;
                        SlotBufferUtils.AddToOutputBuffer(loopOut, item, 1);
                        StorageRules.Add(held, keys);
                    }
                    else if (Total(overflow) < cap) { AddTo(overflow, item, 1); overflowed++; }
                    else if (spills) { (spilled ??= new List<(int, int)>()).Add((item, 1)); overflowed++; }
                    else break;   // belts: both outputs backed up, the rest waits in the input and the belt backs up
                    moved++;
                }
                if (moved > 0) SlotBufferUtils.RemoveFromInputBuffer(input, item, moved);
            }

            SellOpenOverflow(e, overflow);
            if (spilled != null) SellAtSurplus(e, spilled);

            if (overflowed > 0)
            {
                var st = EntityManager.GetComponentData<StorageStatus>(e);
                st.Overflowed += overflowed;
                EntityManager.SetComponentData(e, st);
            }
        }

        /// <summary>
        /// In a stream world an Overflow port with no stream in front of it sells what reaches it at the surplus
        /// rate, like an open stream mouth, so a Storage never stalls. On belts it waits for a belt.
        /// </summary>
        private void SellOpenOverflow(Entity e, DynamicBuffer<StorageOverflowSlot> overflow)
        {
            if (overflow.Length == 0) return;
            if (!SystemAPI.TryGetSingleton<ActiveWorldRules>(out var rules) || rules.StreamTransport == 0) return;
            if (!TryOverflowPort(EntityManager, e, out var port)) return;
            var front = Step(new int2(port.CellX, port.CellY), port.Facing);
            if (HasSegmentAt(front)) return;

            var sold = new List<(int item, int qty)>(overflow.Length);
            for (int i = 0; i < overflow.Length; i++) sold.Add((overflow[i].ItemID, overflow[i].Quantity));
            overflow.Clear();
            SellAtSurplus(e, sold);
        }

        /// <summary>Sells items at the surplus rate (the Demon's price x the surplus fraction), paid as entropy.</summary>
        private void SellAtSurplus(Entity e, List<(int item, int qty)> items)
        {
            float  fraction = SurplusSale.CurrentFraction();
            double boost    = SystemAPI.TryGetSingleton<EntropyIncomeBoost>(out var eb) && eb.Mult > 0f ? eb.Mult : 1d;
            double clock    = SystemAPI.TryGetSingleton<FactoryClock>(out var fc) && fc.Rate > 0f ? fc.Rate : 1d;
            double value    = 0;
            foreach (var (item, qty) in items)
                value += SurplusSale.ExactValue(SurplusSale.DemonPrice(item), qty, fraction) * boost;
            SurplusSaleLog.Record(e, value, UnityEngine.Time.time);

            _saleCarry += value;
            long earned = (long)System.Math.Floor(_saleCarry);
            if (earned <= 0 || !SystemAPI.TryGetSingletonEntity<PlayerProgressData>(out var progressEntity)) return;
            _saleCarry -= earned;
            SurplusSaleLog.TotalEarned += earned;
            var progress = EntityManager.GetComponentData<PlayerProgressData>(progressEntity);
            progress.BaseCurrency += earned;
            EntityManager.SetComponentData(progressEntity, progress);
            if (SystemAPI.TryGetSingletonEntity<AutomationIncome>(out var incomeEnt))
            {
                var income = EntityManager.GetComponentData<AutomationIncome>(incomeEnt);
                income.Total     += earned;
                income.Unboosted += earned / (boost * clock);
                EntityManager.SetComponentData(incomeEnt, income);
            }
        }

        private bool HasSegmentAt(int2 cell)
        {
            var segs = _segmentQuery.ToComponentDataArray<ConveyorSegmentData>(Allocator.Temp);
            bool found = false;
            for (int i = 0; i < segs.Length && !found; i++) found = segs[i].Cell.Equals(cell);
            segs.Dispose();
            return found;
        }

        // ── Census ────────────────────────────────────────────────────────────

        /// <summary>
        /// What the loop holds, by key: Loop out's queue, the items on the loop's own tiles (from Loop out up to where
        /// its channel joins another stream) and in the buildings on them (stream banks; on belts the buildings a tile
        /// ends at, followed out through their outputs). Past the join it only follows the stream to check it ends at
        /// this Storage's input. <paramref name="broken"/> is <see cref="StorageRules.Break.None"/> when it does.
        /// </summary>
        private Dictionary<int, int> Census(Entity storage, NativeHashMap<int2, Entity> segMap,
                                            NativeHashMap<int2, Entity> buildingMap, Dictionary<Entity, int> inbound,
                                            List<Entity> members, Dictionary<int, int> slack, out StorageRules.Break broken,
                                            out Entity loopFeeder, out Entity loopJoin)
        {
            loopFeeder = Entity.Null;
            loopJoin   = Entity.Null;
            var held = new Dictionary<int, int>();
            var loopOut = EntityManager.GetBuffer<BuildingOutputSlot>(storage, isReadOnly: true);
            for (int i = 0; i < loopOut.Length; i++) Count(held, slack, loopOut[i].ItemID, loopOut[i].Quantity);

            broken = StorageRules.Break.NoChannel;
            if (!TryLoopPort(EntityManager, storage, out var port)) return held;
            if (!segMap.TryGetValue(Step(new int2(port.CellX, port.CellY), port.Facing), out var cur)) return held;

            var visited = new HashSet<Entity>();
            var seenBldg = new HashSet<Entity> { storage };
            bool exclusive = true;
            Entity start = cur, prev = Entity.Null;
            for (int nodes = 0; nodes < StorageRules.MaxRegionNodes; nodes++)
            {
                if (!EntityManager.Exists(cur) || !visited.Add(cur)) { broken = StorageRules.Break.NotBack; return held; }
                var data   = EntityManager.GetComponentData<ConveyorSegmentData>(cur);
                bool stream = EntityManager.HasComponent<StreamSegment>(cur);

                // The loop's own channel ends where another stream (or belt) flows into it: that merge tile is the
                // loop's join, where it has right of way (#830). Only a tile-to-tile hand-off counts (prev feeds cur).
                if (exclusive && cur != start && inbound.TryGetValue(cur, out int ins) && ins > 1)
                {
                    exclusive = false;
                    if (prev != Entity.Null) { loopFeeder = prev; loopJoin = cur; }
                }
                prev = cur;

                if (exclusive)
                {
                    if (EntityManager.HasBuffer<ConveyorItem>(cur))
                    {
                        var items = EntityManager.GetBuffer<ConveyorItem>(cur, isReadOnly: true);
                        for (int i = 0; i < items.Length; i++) Count(held, slack, items[i].ItemID, items[i].Quantity);
                    }
                    if (stream)
                        for (int d = 0; d < 4; d++)
                        {
                            var cell = Step(data.Cell, d);
                            if (!buildingMap.TryGetValue(cell, out var b) || seenBldg.Contains(b)) continue;
                            if (EntityManager.HasComponent<StorageTag>(b) || EntityManager.HasComponent<EntropySinkTag>(b)) continue;
                            if (!HasPort(EntityManager, b, cell, d, PortType.Input)
                                && !HasPort(EntityManager, b, cell, (d + 2) % 4, PortType.Output)) continue;
                            seenBldg.Add(b);
                            members.Add(b);
                            CountSlots(b, held, slack);
                        }
                }

                if (EntityManager.HasComponent<BeltSplit>(cur)) { broken = StorageRules.Break.SplitsOff; return held; }
                if (data.NextSegment != Entity.Null && !data.OutputBlocked) { cur = data.NextSegment; continue; }

                // A tail: the building whose input it feeds.
                Entity fed = Entity.Null;
                for (int d = 0; d < 4 && fed == Entity.Null; d++)
                {
                    var cell = Step(data.Cell, d);
                    if (buildingMap.TryGetValue(cell, out var b) && HasPort(EntityManager, b, cell, d, PortType.Input)) fed = b;
                }
                if (fed == storage) { broken = StorageRules.Break.None; return held; }
                if (fed == Entity.Null || stream || EntityManager.HasComponent<EntropySinkTag>(fed) || EntityManager.HasComponent<StorageTag>(fed))
                {
                    broken = StorageRules.Break.EndsElsewhere;
                    return held;
                }
                // On belts the loop runs through a building: count it and carry on from its output.
                if (seenBldg.Add(fed) && exclusive) { members.Add(fed); CountSlots(fed, held, slack); }
                Entity next = Entity.Null;
                var ports = EntityManager.GetBuffer<PlacedPortData>(fed, isReadOnly: true);
                for (int i = 0; i < ports.Length && next == Entity.Null; i++)
                    if (ports[i].PortType == (int)PortType.Output
                        && segMap.TryGetValue(Step(new int2(ports[i].CellX, ports[i].CellY), ports[i].Facing), out var o)
                        && !visited.Contains(o))
                        next = o;
                if (next == Entity.Null) { broken = StorageRules.Break.EndsElsewhere; return held; }
                prev = Entity.Null;   // through a building: the next tile is not handed to by a tile
                cur  = next;
            }
            broken = StorageRules.Break.NotBack;
            return held;
        }

        private static void Count(Dictionary<int, int> held, Dictionary<int, int> slack, int itemId, int qty)
        {
            var keys = StorageRules.KeysOfItem(itemId);
            StorageRules.Add(held, keys, qty);
            StorageRules.NoteSlack(slack, keys);
        }

        private void CountSlots(Entity b, Dictionary<int, int> held, Dictionary<int, int> slack)
        {
            if (EntityManager.HasBuffer<BuildingInputSlot>(b))
            {
                var buf = EntityManager.GetBuffer<BuildingInputSlot>(b, isReadOnly: true);
                for (int i = 0; i < buf.Length; i++) Count(held, slack, buf[i].ItemID, buf[i].Quantity);
            }
            if (EntityManager.HasBuffer<CraftStagingSlot>(b))
            {
                var buf = EntityManager.GetBuffer<CraftStagingSlot>(b, isReadOnly: true);
                for (int i = 0; i < buf.Length; i++) Count(held, slack, buf[i].ItemID, buf[i].Quantity);
            }
            if (EntityManager.HasBuffer<BuildingOutputSlot>(b))
            {
                var buf = EntityManager.GetBuffer<BuildingOutputSlot>(b, isReadOnly: true);
                for (int i = 0; i < buf.Length; i++) Count(held, slack, buf[i].ItemID, buf[i].Quantity);
            }
        }

        private void BuildMaps(out NativeHashMap<int2, Entity> segMap, out NativeHashMap<int2, Entity> buildingMap,
                               out Dictionary<Entity, int> inbound)
        {
            var segs  = _segmentQuery.ToEntityArray(Allocator.Temp);
            var bldgs = _buildingQuery.ToEntityArray(Allocator.Temp);
            segMap      = new NativeHashMap<int2, Entity>(math.max(1, segs.Length * 2), Allocator.Temp);
            buildingMap = new NativeHashMap<int2, Entity>(math.max(1, bldgs.Length * 4), Allocator.Temp);
            inbound     = new Dictionary<Entity, int>();
            for (int i = 0; i < segs.Length; i++)
            {
                var d = EntityManager.GetComponentData<ConveyorSegmentData>(segs[i]);
                segMap.TryAdd(d.Cell, segs[i]);
                if (d.NextSegment != Entity.Null && !d.OutputBlocked)
                    inbound[d.NextSegment] = (inbound.TryGetValue(d.NextSegment, out var n) ? n : 0) + 1;
            }
            for (int i = 0; i < bldgs.Length; i++)
            {
                var cell = EntityManager.GetComponentData<GridPosition>(bldgs[i]).Cell;
                int w = 1, h = 1;
                if (EntityManager.HasComponent<BuildingFootprint>(bldgs[i]))
                {
                    var fp = EntityManager.GetComponentData<BuildingFootprint>(bldgs[i]);
                    w = fp.Width; h = fp.Height;
                }
                for (int dx = 0; dx < w; dx++)
                for (int dy = 0; dy < h; dy++)
                    buildingMap.TryAdd(new int2(cell.x + dx, cell.y + dy), bldgs[i]);
            }
            segs.Dispose();
            bldgs.Dispose();
        }

        /// <summary>
        /// Chem cycles: the loop holds a complete cycle when every step's recipe is set on one of its buildings
        /// (<see cref="Cycles.Complete"/>). On a closed loop that is on its setting those step buildings get
        /// <see cref="RecipeProcessData.OnLoop"/> so ProductionSystem pays their loop entropy; buildings that left the
        /// loop (or a loop that broke) lose it.
        /// </summary>
        private void MarkCycle(Entity storage, List<Entity> members, bool closed, Dictionary<int, int> budget,
                               Dictionary<int, int> slack, Dictionary<int, int> held, ref StorageStatus st)
        {
            // A loop holding more than its setting allows is being fed from outside (a source on the loop): not a
            // closed cycle, so no loop pay. An empty setting keeps nothing in the loop either.
            bool over = StorageRules.OverList(budget, slack, held);
            st.OverList = (byte)(over ? 1 : 0);
            bool onList = budget.Count > 0 && !over;

            var recipes = new HashSet<int>();
            foreach (var m in members)
                if (EntityManager.HasComponent<RecipeProcessData>(m))
                    recipes.Add(EntityManager.GetComponentData<RecipeProcessData>(m).RecipeID);

            int complete = Cycles.Complete(recipes, out int best);
            st.Cycle     = complete + 1;
            st.NearCycle = best + 1;

            var flag = new HashSet<Entity>();
            if (closed && onList && complete >= 0)
                foreach (var m in members)
                    if (EntityManager.HasComponent<RecipeProcessData>(m)
                        && Cycles.IsStep(complete, EntityManager.GetComponentData<RecipeProcessData>(m).RecipeID))
                        flag.Add(m);

            if (_flagged.TryGetValue(storage, out var before))
                foreach (var m in before)
                    if (!flag.Contains(m)) SetOnLoop(m, 0);
            foreach (var m in flag) SetOnLoop(m, 1);
            _flagged[storage] = flag;

            if (EntityManager.HasBuffer<StorageLoopRecipe>(storage))
            {
                var buf = EntityManager.GetBuffer<StorageLoopRecipe>(storage);
                buf.Clear();
                foreach (int r in recipes) if (r >= 0) buf.Add(new StorageLoopRecipe { RecipeID = r });
            }
        }

        private void SetOnLoop(Entity b, byte on)
        {
            if (!EntityManager.Exists(b) || !EntityManager.HasComponent<RecipeProcessData>(b)) return;
            var rp = EntityManager.GetComponentData<RecipeProcessData>(b);
            if (rp.OnLoop == on) return;
            rp.OnLoop = on;
            EntityManager.SetComponentData(b, rp);
        }

        private void ForgetRemoved(NativeArray<Entity> live)
        {
            if (_flagged.Count == 0) return;
            var keep = new HashSet<Entity>();
            for (int i = 0; i < live.Length; i++) keep.Add(live[i]);
            var gone = new List<Entity>();
            foreach (var k in _flagged.Keys) if (!keep.Contains(k)) gone.Add(k);
            foreach (var k in gone)
            {
                foreach (var m in _flagged[k]) SetOnLoop(m, 0);
                _flagged.Remove(k);
            }
        }

        // ── Shared helpers (also used by ConveyorSystem, StreamFlowSystem and the inspector) ────

        /// <summary>The Storage's setting as (key, count) rows.</summary>
        public static List<(int key, int count)> ReadTargets(EntityManager em, Entity e)
        {
            var list = new List<(int, int)>();
            if (!em.HasBuffer<StorageTarget>(e)) return list;
            var buf = em.GetBuffer<StorageTarget>(e, isReadOnly: true);
            for (int i = 0; i < buf.Length; i++) list.Add((buf[i].Key, buf[i].Count));
            return list;
        }

        /// <summary>Replaces the Storage's setting. Item rows (a cycle's loop target, an old save) become their atoms.</summary>
        public static void WriteTargets(DynamicBuffer<StorageTarget> buf, IReadOnlyList<(int key, int count)> rows)
        {
            buf.Clear();
            foreach (var (key, count) in StorageRules.Normalize(rows, StorageRules.KeysOfItem))
                buf.Add(new StorageTarget { Key = key, Count = count });
        }

        /// <summary>Loop out: the Storage's first output port (at 90 degrees to the stream).</summary>
        public static bool TryLoopPort(EntityManager em, Entity e, out PlacedPortData port) => TryOutputPort(em, e, 0, out port);

        /// <summary>Overflow out: the Storage's second output port (straight ahead).</summary>
        public static bool TryOverflowPort(EntityManager em, Entity e, out PlacedPortData port) => TryOutputPort(em, e, 1, out port);

        /// <summary>The Storage's input port (the only one).</summary>
        public static bool TryInputPort(EntityManager em, Entity e, out PlacedPortData port)
        {
            port = default;
            if (!em.HasBuffer<PlacedPortData>(e)) return false;
            var ports = em.GetBuffer<PlacedPortData>(e, isReadOnly: true);
            for (int i = 0; i < ports.Length; i++)
                if (ports[i].PortType == (int)PortType.Input) { port = ports[i]; return true; }
            return false;
        }

        /// <summary>True when the output port facing <paramref name="facing"/> is the Storage's Overflow port.</summary>
        public static bool IsOverflowFacing(EntityManager em, Entity e, int facing) =>
            em.HasBuffer<PlacedPortData>(e) && IsOverflowFacing(em.GetBuffer<PlacedPortData>(e, isReadOnly: true), facing);

        internal static bool IsOverflowFacing(DynamicBuffer<PlacedPortData> ports, int facing) =>
            TryOutputPort(ports, 1, out var p) && p.Facing == facing;

        private static bool TryOutputPort(EntityManager em, Entity e, int index, out PlacedPortData port)
        {
            port = default;
            return em.HasBuffer<PlacedPortData>(e)
                && TryOutputPort(em.GetBuffer<PlacedPortData>(e, isReadOnly: true), index, out port);
        }

        private static bool TryOutputPort(DynamicBuffer<PlacedPortData> ports, int index, out PlacedPortData port)
        {
            port = default;
            int n = 0;
            for (int i = 0; i < ports.Length; i++)
            {
                if (ports[i].PortType != (int)PortType.Output) continue;
                if (n++ == index) { port = ports[i]; return true; }
            }
            return false;
        }

        private static bool HasPort(EntityManager em, Entity b, int2 cell, int dir, PortType type)
        {
            if (!em.HasBuffer<PlacedPortData>(b)) return false;
            var ports = em.GetBuffer<PlacedPortData>(b, isReadOnly: true);
            for (int i = 0; i < ports.Length; i++)
                if (ports[i].PortType == (int)type && ports[i].CellX == cell.x && ports[i].CellY == cell.y && ports[i].Facing == dir)
                    return true;
            return false;
        }

        internal static int2 Step(int2 c, int dir) => dir switch
        {
            0 => new int2(c.x, c.y + 1),
            1 => new int2(c.x + 1, c.y),
            2 => new int2(c.x, c.y - 1),
            3 => new int2(c.x - 1, c.y),
            _ => c
        };

        private static void WriteLoopCounts(DynamicBuffer<StorageLoopCount> buf, Dictionary<int, int> budget, Dictionary<int, int> held)
        {
            buf.Clear();
            foreach (var kv in budget)
                buf.Add(new StorageLoopCount { Key = kv.Key, Want = kv.Value, Have = held.TryGetValue(kv.Key, out var h) ? h : 0 });
        }

        private static void AddTo(DynamicBuffer<StorageOverflowSlot> buf, int item, int qty)
        {
            for (int i = 0; i < buf.Length; i++)
                if (buf[i].ItemID == item) { var s = buf[i]; s.Quantity += qty; buf[i] = s; return; }
            buf.Add(new StorageOverflowSlot { ItemID = item, Quantity = qty });
        }

        private static int Total(DynamicBuffer<StorageOverflowSlot> buf)
        {
            int n = 0;
            for (int i = 0; i < buf.Length; i++) n += buf[i].Quantity;
            return n;
        }
    }
}
