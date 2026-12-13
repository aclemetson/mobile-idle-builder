using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Simulates item movement along conveyor belt chains.
    ///
    /// The simulation is <see cref="BeltTick"/>, a Burst job run on the main thread. What needs managed code (paying
    /// surplus sales, the delivery log) is listed by the job and done right after it. The
    /// cell lookups (<see cref="BeltTopology"/>) are kept between frames and rebuilt only when a belt or building is
    /// placed, moved, relinked or removed (#277).
    ///
    /// Passes per frame:
    ///   1. Plan the exits of items on belt splits.
    ///   2. Advance every item (<see cref="ConveyorItem"/> buffer, front first) up to the item ahead.
    ///   3. Transfer items: segment→next-segment or segment→building input buffer.
    ///   4. Pull items from building output buffers onto chain-head segments.
    ///
    /// A tile holds up to <see cref="BeltSettings.ItemsPerTile"/> items. Items keep
    /// <see cref="BeltSettings.Spacing"/> tiles apart along the whole chain (across tile edges too), so a
    /// belt carries speed / spacing items per second and a blocked belt packs at that spacing.
    /// </summary>
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(ProductionSystem))]
    public partial struct ConveyorSystem : ISystem
    {
        private EntityQuery _segmentQuery, _buildingQuery;      // every belt tile / building
        private EntityQuery _changedSegments, _changedBuildings; // the ones written since this system last ran
        private EntityQuery _bareSegments;                      // belt tiles with no item buffer yet
        private int         _segmentOrder, _buildingOrder;
        private BeltTopology _topology;
        private BeltTick     _tick;
        // Fractional entropy from surplus sales not yet paid: a 1e quark at 50% is worth 0.5, so two of
        // them pay 1 instead of each truncating to 0.
        private double _surplusCarry;

        /// <summary>How often the lookups were rebuilt (tests: an unchanged factory must not rebuild them).</summary>
        internal int TopologyBuilds;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<ConveyorSegmentData>();

            _segmentQuery  = state.GetEntityQuery(ComponentType.ReadOnly<ConveyorSegmentData>());
            _buildingQuery = state.GetEntityQuery(ComponentType.ReadOnly<BuildingData>(), ComponentType.ReadOnly<GridPosition>());

            // Different component sets from the two above on purpose: a system's queries with the same set are one
            // shared query, and the filter would apply to both.
            _changedSegments = state.GetEntityQuery(ComponentType.ReadOnly<ConveyorSegmentData>(), ComponentType.ReadOnly<ConveyorItem>());
            _changedSegments.SetChangedVersionFilter(ComponentType.ReadOnly<ConveyorSegmentData>());
            _changedBuildings = state.GetEntityQuery(ComponentType.ReadOnly<GridPosition>(), ComponentType.Exclude<ConveyorSegmentData>());
            _changedBuildings.SetChangedVersionFilter(ComponentType.ReadOnly<GridPosition>());
            _bareSegments = state.GetEntityQuery(ComponentType.ReadOnly<ConveyorSegmentData>(), ComponentType.Exclude<ConveyorItem>());

            _topology = new BeltTopology(Allocator.Persistent);
            _tick     = new BeltTick(ref state, _topology);
        }

        public void OnDestroy(ref SystemState state)
        {
            _topology.Dispose();
            _tick.Dispose();
        }

        public void OnUpdate(ref SystemState state)
        {
            state.CompleteDependency();

            // Every segment carries an item buffer (ConveyorPlacer adds it; this covers any made elsewhere).
            if (!_bareSegments.IsEmptyIgnoreFilter) state.EntityManager.AddComponent<ConveyorItem>(_bareSegments);

            if (TopologyChanged()) RebuildTopology(ref state);

            // Speed burst: the whole factory runs on a faster clock (FactoryClock, 1 when absent).
            float clockRate = FactoryClock.Sanitize(SystemAPI.TryGetSingleton<FactoryClock>(out var fc) ? fc.Rate : 1f);
            // Research effects (Transportation I etc.): belts move faster by this factor. 1 = no bonus.
            float speedMult = SystemAPI.TryGetSingleton<ResearchEffects>(out var fx) ? fx.ConveyorSpeedMult : 1f;

            _tick.Refresh(ref state);
            // Storage loops' joins (#830), from the census StorageSystem ran earlier this frame.
            _tick.LoopJoins.Clear();
            foreach (var st in SystemAPI.Query<RefRO<StorageStatus>>())
                if (st.ValueRO.LoopJoin != Entity.Null && st.ValueRO.LoopFeeder != Entity.Null)
                    _tick.LoopJoins.TryAdd(st.ValueRO.LoopJoin, st.ValueRO.LoopFeeder);
            _tick.Dt        = SystemAPI.Time.DeltaTime * clockRate;
            _tick.SpeedMult = speedMult > 0f ? speedMult : 1f;
            // Stream stacks (Chemistry): the largest stack the research allows, 1 before it.
            _tick.MaxStreamStack = StreamStackRules.MaxUnlocked(fx.MaxStreamStack);
            _tick.Spacing = BeltSettings.Spacing(SystemAPI.TryGetSingleton<BeltSettings>(out var bs)
                ? bs.ItemsPerTile : BeltSettings.DefaultItemsPerTile);
            _tick.Run();

            LogDeliveries();
            if (_tick.Sales.Length > 0) PaySurplus(ref state, clockRate);
        }

        // ----------------------------------------------------------------
        // Topology cache
        // ----------------------------------------------------------------

        // Order versions move when an entity is created, destroyed or gains/loses a component; the filters catch data
        // written in place (a building moved, belts relinked). This system's own writes don't count as changes.
        private bool TopologyChanged()
        {
            int segmentOrder  = _segmentQuery.GetCombinedComponentOrderVersion(false);
            int buildingOrder = _buildingQuery.GetCombinedComponentOrderVersion(false);

            bool changed = TopologyBuilds == 0 || segmentOrder != _segmentOrder || buildingOrder != _buildingOrder
                        || !_changedSegments.IsEmpty || !_changedBuildings.IsEmpty;
            _segmentOrder  = segmentOrder;
            _buildingOrder = buildingOrder;
            return changed;
        }

        private void RebuildTopology(ref SystemState state)
        {
            TopologyBuilds++;
            var segments  = _segmentQuery.ToEntityArray(Allocator.TempJob);
            var buildings = _buildingQuery.ToEntityArray(Allocator.TempJob);
            new BuildBeltTopology
            {
                Segments     = segments,
                Buildings    = buildings,
                SegmentData  = SystemAPI.GetComponentLookup<ConveyorSegmentData>(true),
                Bridges      = SystemAPI.GetComponentLookup<BeltBridge>(true),
                Positions    = SystemAPI.GetComponentLookup<GridPosition>(true),
                Footprints   = SystemAPI.GetComponentLookup<BuildingFootprint>(true),
                Topology     = _topology,
            }.Run();
            segments.Dispose();
            buildings.Dispose();
        }

        // ----------------------------------------------------------------
        // Managed follow-up
        // ----------------------------------------------------------------

        // The delivery direction may differ from the belt's own exit direction: logged so the tail is drawn bending
        // into the input it really feeds.
        private void LogDeliveries()
        {
            for (int i = 0; i < _tick.Deliveries.Length; i++)
                TailDeliveryLog.Record(_tick.Deliveries[i].Cell, _tick.Deliveries[i].Dir);
            for (int i = 0; i < _tick.Intakes.Length; i++)
                BeltIntakeLog.Record(_tick.Intakes[i]);
            for (int i = 0; i < _tick.Emissions.Length; i++)
                BeltOutflowLog.Record(_tick.Emissions[i]);
            for (int i = 0; i < _tick.Transfers.Length; i++)
                BeltTransferLog.Record(_tick.Transfers[i]);
        }

        // Surplus sales: the item reached a full input the recipe uses (full-input autosell), or it was
        // jamming an item the building needs (#200). Either way it is sold at the surplus price (#312) and
        // the belt keeps flowing. Each sale is logged per building for the inspector's surplus row.
        private void PaySurplus(ref SystemState state, float clockRate)
        {
            float fraction = SurplusSale.CurrentFraction();
            // Cyclotron Kick boost (1 when none is running) multiplies what the sales pay.
            double boost = SystemAPI.TryGetSingleton<EntropyIncomeBoost>(out var eb) && eb.Mult > 0f ? eb.Mult : 1d;
            float now    = UnityEngine.Time.time;
            for (int i = 0; i < _tick.Sales.Length; i++)
            {
                var s = _tick.Sales[i];
                double value = SurplusSale.ExactValue(SurplusSale.DemonPrice(s.ItemID), s.Quantity, fraction) * boost;
                _surplusCarry += value;
                if (s.Building != Entity.Null) SurplusSaleLog.Record(s.Building, value, now);
            }
            Sfx.Play(SfxId.FullSell);   // clunk + tinkle, at most every few seconds (SfxCatalog)

            long earned = (long)System.Math.Floor(_surplusCarry);
            if (earned <= 0 || !SystemAPI.TryGetSingletonRW<PlayerProgressData>(out var progress)) return;
            _surplusCarry -= earned;
            SurplusSaleLog.TotalEarned += earned;
            progress.ValueRW.BaseCurrency += earned;
            if (SystemAPI.TryGetSingletonRW<AutomationIncome>(out var income))
            {
                income.ValueRW.Total     += earned;
                income.ValueRW.Unboosted += earned / (boost * clockRate);
            }
        }
    }

    /// <summary>
    /// Where every belt and building is, and the order belts advance in. Kept between frames by
    /// <see cref="ConveyorSystem"/>.
    /// </summary>
    internal struct BeltTopology
    {
        public struct RampDown { public Entity Up; public int Side; }

        public NativeList<Entity>            Segments;    // every belt tile
        public NativeList<Entity>            TailFirst;   // the same tiles, each chain's tail first
        public NativeHashMap<int2, Entity>   SegmentAt;
        public NativeHashMap<int2, Entity>   BuildingAt;  // every cell of a building's footprint
        /// <summary>Overpasses: each ramp-down, with its ramp-up and the side the span arrives on (not a neighbour).</summary>
        public NativeHashMap<int2, RampDown> RampDowns;

        public BeltTopology(Allocator allocator)
        {
            Segments   = new NativeList<Entity>(64, allocator);
            TailFirst  = new NativeList<Entity>(64, allocator);
            SegmentAt  = new NativeHashMap<int2, Entity>(128, allocator);
            BuildingAt = new NativeHashMap<int2, Entity>(128, allocator);
            RampDowns  = new NativeHashMap<int2, RampDown>(8, allocator);
        }

        public void Dispose()
        {
            Segments.Dispose();
            TailFirst.Dispose();
            SegmentAt.Dispose();
            BuildingAt.Dispose();
            RampDowns.Dispose();
        }
    }

    [BurstCompile]
    internal struct BuildBeltTopology : IJob
    {
        [ReadOnly] public NativeArray<Entity> Segments, Buildings;
        [ReadOnly] public ComponentLookup<ConveyorSegmentData> SegmentData;
        [ReadOnly] public ComponentLookup<BeltBridge>          Bridges;
        [ReadOnly] public ComponentLookup<GridPosition>        Positions;
        [ReadOnly] public ComponentLookup<BuildingFootprint>   Footprints;
        public BeltTopology Topology;

        public void Execute()
        {
            Topology.Segments.Clear();
            Topology.SegmentAt.Clear();
            Topology.BuildingAt.Clear();
            Topology.RampDowns.Clear();
            Topology.Segments.AddRange(Segments);

            for (int i = 0; i < Segments.Length; i++)
            {
                int2 cell = SegmentData[Segments[i]].Cell;
                Topology.SegmentAt.TryAdd(cell, Segments[i]);
                if (Bridges.TryGetComponent(Segments[i], out var b))
                    Topology.RampDowns[b.Exit] = new BeltTopology.RampDown
                        { Up = Segments[i], Side = ConveyorTopology.DirBetween(b.Exit, cell) };
            }

            for (int i = 0; i < Buildings.Length; i++)
            {
                int2 cell = Positions[Buildings[i]].Cell;
                Topology.BuildingAt.TryAdd(cell, Buildings[i]);
                if (!Footprints.TryGetComponent(Buildings[i], out var fp)) continue;
                for (int dx = 0; dx < fp.Width;  dx++)
                for (int dy = 0; dy < fp.Height; dy++)
                    Topology.BuildingAt.TryAdd(cell + new int2(dx, dy), Buildings[i]);
            }

            OrderTailFirst();
        }

        private struct Ranked : System.IComparable<Ranked>
        {
            public int    Depth;   // hops from the chain's tail
            public int    Index;
            public Entity Segment;
            public int CompareTo(Ranked o) => Depth != o.Depth ? Depth.CompareTo(o.Depth) : Index.CompareTo(o.Index);
        }

        /// <summary>Segments ordered by how many hops they are from their chain's tail, tails first.</summary>
        private void OrderTailFirst()
        {
            var depth = new NativeHashMap<Entity, int>(Segments.Length, Allocator.Temp);
            var path  = new NativeList<Entity>(Allocator.Temp);
            for (int i = 0; i < Segments.Length; i++)
            {
                path.Clear();
                Entity cur = Segments[i];
                int d = -1;   // depth of the first known segment past the path, -1 when the path ends at a tail
                // Walk forward until a segment with a known depth, the tail, or a loop (guarded).
                while (path.Length <= Segments.Length && SegmentData.TryGetComponent(cur, out var seg))
                {
                    if (depth.TryGetValue(cur, out int known)) { d = known; break; }
                    path.Add(cur);
                    cur = seg.NextSegment;
                }
                for (int k = path.Length - 1; k >= 0; k--) depth.TryAdd(path[k], ++d);
            }

            var ranked = new NativeArray<Ranked>(Segments.Length, Allocator.Temp);
            for (int i = 0; i < ranked.Length; i++)
                ranked[i] = new Ranked { Depth = depth[Segments[i]], Index = i, Segment = Segments[i] };
            ranked.Sort();
            Topology.TailFirst.Clear();
            for (int i = 0; i < ranked.Length; i++) Topology.TailFirst.Add(ranked[i].Segment);
        }
    }

    /// <summary>One frame of every belt. Run by <see cref="ConveyorSystem"/>, which describes the passes.</summary>
    [BurstCompile]
    internal struct BeltTick : IJob
    {
        /// <summary>A belt's end (or split) put an item into a building's input this frame.</summary>
        public struct Delivery
        {
            public int2 Cell;   // the belt tile it left
            public int  Dir;    // toward the building
        }

        /// <summary>An item sold as surplus this frame. Building is Null at a stream's open mouth.</summary>
        public struct Sale { public Entity Building; public int ItemID, Quantity; }

        /// <summary>
        /// An item that left a belt into a building (or was sold at a stream's open mouth) this frame, for the intake
        /// animation (<see cref="BeltIntakeLog"/>). <c>Index</c> is its place in the tile's item buffer at the moment it
        /// was removed, so the visual side can hand that item's own visual over.
        /// </summary>
        public struct Intake
        {
            public Entity Segment, Building;   // Building is Null at an open stream mouth
            public int2   Cell;                // the belt tile it left
            public int    Dir;                 // toward the building (-1 at an open mouth)
            public int    Index, ItemID, Quantity;
            public byte   Kind;                // BeltIntakeLog.Deliver / Sold / SoldAtMouth
            public byte   Stays;               // 1: part of a stack was taken, the rest stays at Index (#829)
        }

        /// <summary>
        /// An item a building put onto a belt or stream this frame, for the outgoing animation (<see cref="BeltOutflowLog"/>).
        /// <c>Index</c> is its place in the tile's item buffer right after it was added (a bank drop inserts mid-buffer).
        /// </summary>
        public struct Emission
        {
            public Entity Segment, Building;
            public int2   Cell;                // the belt tile it entered
            public int    Dir;                 // from that tile toward the building
            public int    Index, ItemID;
        }

        /// <summary>
        /// An item that moved from the front of one belt tile onto the rear of the next this frame (<see cref="BeltTransferLog"/>),
        /// so the visual side keeps the item's own visual on it instead of swapping visuals between items at every tile edge.
        /// <c>ToIndex</c> is its place in the next tile's buffer right after it was added; it always leaves the front (index 0).
        /// </summary>
        public struct Transfer
        {
            public Entity From, To;
            public int    ToIndex, ItemID;
        }

        private struct Handover { public Entity From, Building; public int ItemID, Dir, Quantity; }
        private struct Pull     { public Entity Segment, Building; public int ItemID, FromDir, BuildingDir; }

        public float Dt, SpeedMult, Spacing;
        public int   MaxStreamStack;

        public NativeList<Delivery> Deliveries;
        public NativeList<Sale>     Sales;
        public NativeList<Intake>   Intakes;
        public NativeList<Emission> Emissions;
        public NativeList<Transfer> Transfers;

        private BeltTopology _map;

        /// <summary>
        /// A Storage loop's join -> the loop's last tile (#830, from <see cref="StorageStatus"/>): at that merge the loop
        /// has right of way, like a roundabout, so it never queues behind the stream it rejoins.
        /// </summary>
        public NativeHashMap<Entity, Entity> LoopJoins;

        private ComponentLookup<ConveyorSegmentData> _segments;
        private ComponentLookup<BeltSplit>           _splits;
        private BufferLookup<ConveyorItem>           _items;
        private BufferLookup<BuildingInputSlot>      _inputs;
        private BufferLookup<BuildingOutputSlot>     _outputs;
        private BufferLookup<StorageOverflowSlot>    _storageOverflow;
        [ReadOnly] private ComponentLookup<BeltBridge>              _bridges;
        [ReadOnly] private ComponentLookup<StreamSegment>           _streams;
        [ReadOnly] private ComponentLookup<StreamSource>            _springs;
        [ReadOnly] private ComponentLookup<StreamStack>             _stacks;
        [ReadOnly] private ComponentLookup<BuildingInventoryConfig> _configs;
        [ReadOnly] private ComponentLookup<RecipeProcessData>       _recipes;
        [ReadOnly] private ComponentLookup<EntropySinkTag>          _sinks;
        [ReadOnly] private ComponentLookup<StorageTag>              _storages;
        [ReadOnly] private ComponentLookup<InputOff>                _inputOff;
        [ReadOnly] private BufferLookup<RecipeInputSlot>            _recipeInputs;
        [ReadOnly] private BufferLookup<PlacedPortData>             _ports;
        [ReadOnly] private BufferLookup<OutputPortFilter>           _filters;

        public BeltTick(ref SystemState state, BeltTopology map) : this()
        {
            _map             = map;
            Deliveries       = new NativeList<Delivery>(32, Allocator.Persistent);
            Sales            = new NativeList<Sale>(32, Allocator.Persistent);
            Intakes          = new NativeList<Intake>(32, Allocator.Persistent);
            Emissions        = new NativeList<Emission>(32, Allocator.Persistent);
            Transfers        = new NativeList<Transfer>(64, Allocator.Persistent);
            LoopJoins       = new NativeHashMap<Entity, Entity>(8, Allocator.Persistent);
            _segments        = state.GetComponentLookup<ConveyorSegmentData>();
            _splits          = state.GetComponentLookup<BeltSplit>();
            _items           = state.GetBufferLookup<ConveyorItem>();
            _inputs          = state.GetBufferLookup<BuildingInputSlot>();
            _outputs         = state.GetBufferLookup<BuildingOutputSlot>();
            _storageOverflow = state.GetBufferLookup<StorageOverflowSlot>();
            _bridges         = state.GetComponentLookup<BeltBridge>(true);
            _streams         = state.GetComponentLookup<StreamSegment>(true);
            _springs         = state.GetComponentLookup<StreamSource>(true);
            _stacks          = state.GetComponentLookup<StreamStack>(true);
            _configs         = state.GetComponentLookup<BuildingInventoryConfig>(true);
            _recipes         = state.GetComponentLookup<RecipeProcessData>(true);
            _sinks           = state.GetComponentLookup<EntropySinkTag>(true);
            _storages        = state.GetComponentLookup<StorageTag>(true);
            _inputOff        = state.GetComponentLookup<InputOff>(true);
            _recipeInputs    = state.GetBufferLookup<RecipeInputSlot>(true);
            _ports           = state.GetBufferLookup<PlacedPortData>(true);
            _filters         = state.GetBufferLookup<OutputPortFilter>(true);
        }

        /// <summary>Points the lookups at the current data. Call before every run.</summary>
        public void Refresh(ref SystemState state)
        {
            _segments.Update(ref state);
            _splits.Update(ref state);
            _items.Update(ref state);
            _inputs.Update(ref state);
            _outputs.Update(ref state);
            _storageOverflow.Update(ref state);
            _bridges.Update(ref state);
            _streams.Update(ref state);
            _springs.Update(ref state);
            _stacks.Update(ref state);
            _configs.Update(ref state);
            _recipes.Update(ref state);
            _sinks.Update(ref state);
            _storages.Update(ref state);
            _inputOff.Update(ref state);
            _recipeInputs.Update(ref state);
            _ports.Update(ref state);
            _filters.Update(ref state);
        }

        public void Dispose()
        {
            Deliveries.Dispose();
            Sales.Dispose();
            Intakes.Dispose();
            Emissions.Dispose();
            Transfers.Dispose();
            LoopJoins.Dispose();
        }

        public void Execute()
        {
            Deliveries.Clear();
            Sales.Clear();
            Intakes.Clear();
            Emissions.Clear();
            Transfers.Clear();

            // Belt splits: every item that reached one is given its exit by weighted turns, among the sides that
            // have a belt or a building input facing the split, so it curves toward its branch as it crosses the tile.
            PlanSplitExits();
            AdvanceItems();

            var mergeTargets = new Targets(Allocator.Temp);
            var feederTurns  = new NativeHashMap<Entity, int>(8, Allocator.Temp);   // merge cells whose turn this frame is a building's (#206)
            var splitChoice  = new NativeHashMap<Entity, int>(8, Allocator.Temp);   // split segment -> the side it hands off to now
            DeliverItems(ref mergeTargets, ref splitChoice);
            // Streams: buildings on the banks take the items their recipe uses as they pass.
            StreamSidePickup();
            HandOffItems(mergeTargets, splitChoice, ref feederTurns);
            PullFromBuildings(mergeTargets, feederTurns);
            // Streams: bank buildings drop their products into the middle of the tile beside them.
            StreamSideDrop();
        }

        /// <summary>The belt tiles something wants to move onto, each once, in the order found.</summary>
        private struct Targets
        {
            public NativeList<Entity> Order;
            private NativeHashSet<Entity> _set;

            public Targets(Allocator a)
            {
                Order = new NativeList<Entity>(64, a);
                _set  = new NativeHashSet<Entity>(64, a);
            }

            public void Add(Entity e)     { if (_set.Add(e)) Order.Add(e); }
            public bool Contains(Entity e) => _set.Contains(e);
        }

        // ----------------------------------------------------------------
        // Pass 2 — Advance items (back-pressure aware)
        //
        // The front item runs to the hand-off point (1) while the next segment has room, else it
        // stops one spacing behind that segment's rearmost item. A tail's front item runs to 1 when an
        // adjacent input takes it now, else it rests mid-slot. Every item behind keeps one spacing
        // to the item ahead, so queued items pack side by side.
        // ----------------------------------------------------------------
        private void AdvanceItems()
        {
            // Tails first, so each segment sees where the segment ahead has moved to this frame. Reading a
            // stale rear costs a frame at every tile edge and the belt runs slow.
            for (int i = 0; i < _map.TailFirst.Length; i++)
            {
                var e   = _map.TailFirst[i];
                var buf = _items[e];
                if (buf.Length == 0) continue;

                var   seg  = _segments[e];
                float len  = Len(e);                                   // tiles (an overpass span is several)
                float step = Dt * SpeedMult / (seg.TransportTime * len);
                float sp   = Spacing / len;                            // item spacing in this segment's progress

                // Streams (Chemistry): a channel no Spring feeds is dry and nothing on it moves; a stream's
                // mouth never holds items back (a Calorimeter takes them, else they are sold as surplus).
                bool isStream = _streams.TryGetComponent(e, out var stream);
                if (isStream && stream.HasSource == 0) continue;

                float frontLimit = _splits.HasComponent(e) && SplitHasOutput(e, seg)
                    ? SplitFrontLimit(e, seg, buf[0].ItemID, buf[0].Quantity)
                    : seg.NextSegment != Entity.Null
                    ? FrontLimitInto(e, seg.NextSegment)
                    : isStream || TryPickInput(e, seg, buf[0].ItemID, buf[0].Quantity, out _, out _, out _)
                        ? BeltMotion.Open : BeltMotion.TailRest(sp);

                for (int k = 0; k < buf.Length; k++)
                {
                    var item  = buf[k];
                    float lim = k == 0 ? frontLimit : buf[k - 1].Progress - sp;
                    item.Progress = BeltMotion.Advance(item.Progress, step, lim);
                    buf[k] = item;
                }
            }
        }

        // ----------------------------------------------------------------
        // Pass 3 — Transfer items
        //
        // Tail segments deposit into an adjacent building input (independent contention handled
        // by the input buffer). Mid-chain segments hand off to their single NextSegment; when
        // several segments feed one cell (a 2-3 input merge), only one item enters the merge
        // cell per frame and the inbound directions take turns via the cell's MergeCursor, so
        // no branch starves.
        // ----------------------------------------------------------------
        private void DeliverItems(ref Targets mergeTargets, ref NativeHashMap<Entity, int> splitChoice)
        {
            // Quantity: units the item carries (a stream stack is delivered or sold whole).
            var deposits = new NativeList<Handover>(32, Allocator.Temp);
            var surplus  = new NativeList<Handover>(32, Allocator.Temp);

            for (int i = 0; i < _map.Segments.Length; i++)
            {
                var e = _map.Segments[i];
                if (!HasItems(e)) continue;

                var seg  = _segments[e];
                var item = _items[e][0];
                if (item.Progress < 1f) continue;

                if (_splits.HasComponent(e) && SplitHasOutput(e, seg))
                {
                    // A split: its planned side if that side has room, else the next side by turns that does.
                    int dir = ChooseSplitExit(e, seg, item);
                    if (dir >= 0 && _map.SegmentAt.TryGetValue(AdjacentCell(seg.Cell, dir), out Entity branch))
                    {
                        splitChoice[e] = dir;
                        mergeTargets.Add(branch);
                    }
                    else if (dir >= 0 && SplitInputAt(seg, dir, out Entity bldg))
                    {
                        // A building's input faces this side: the item goes straight in, as at a belt's tail.
                        deposits.Add(new Handover { From = e, Building = bldg, ItemID = item.ItemID, Dir = dir, Quantity = item.Quantity });
                    }
                    // else every output is backed up: the item waits
                }
                else if (seg.NextSegment != Entity.Null)
                {
                    // Defer to the per-target round-robin (handles single and merge cells alike).
                    if (RoomInto(seg.NextSegment, e, item.Progress))
                        mergeTargets.Add(seg.NextSegment);
                    // else: back-pressure — item waits
                }
                else
                {
                    // Tail segment — deposit into a building input whose port faces this cell,
                    // in whichever adjacent direction it sits (independent of the belt's exit dir).
                    bool streamMouth = _streams.HasComponent(e);
                    var  h = new Handover { From = e, ItemID = item.ItemID, Quantity = item.Quantity };
                    if (TryPickInput(e, seg, item.ItemID, item.Quantity, out Entity bldg, out int deliverDir, out var decision))
                    {
                        h.Building = bldg;
                        h.Dir      = deliverDir;
                        if (decision == InputDecision.Accept) deposits.Add(h);
                        else                                  surplus.Add(h);
                    }
                    // No adjacent input takes it: a belt's item waits at the tail; a stream's open mouth sells it.
                    else if (streamMouth) surplus.Add(h);
                }
            }

            for (int i = 0; i < deposits.Length; i++)
            {
                var h = deposits[i];
                if (!FrontIsReady(h.From, h.ItemID)) continue;
                SlotBufferUtils.AddToInputBuffer(_inputs[h.Building], h.ItemID, h.Quantity);
                _items[h.From].RemoveAt(0);
                var cell = _segments[h.From].Cell;
                Deliveries.Add(new Delivery { Cell = cell, Dir = h.Dir });
                LogIntake(h.From, h.Building, cell, h.Dir, 0, h.ItemID, h.Quantity, BeltIntakeLog.Deliver);
            }

            for (int i = 0; i < surplus.Length; i++)
            {
                var h = surplus[i];
                if (!FrontIsReady(h.From, h.ItemID)) continue;
                _items[h.From].RemoveAt(0);
                Sales.Add(new Sale { Building = h.Building, ItemID = h.ItemID, Quantity = h.Quantity });
                bool mouth = h.Building == Entity.Null;
                LogIntake(h.From, h.Building, _segments[h.From].Cell, mouth ? -1 : h.Dir, 0, h.ItemID, h.Quantity,
                          mouth ? BeltIntakeLog.SoldAtMouth : BeltIntakeLog.Sold);
            }
        }

        private void HandOffItems(in Targets mergeTargets, in NativeHashMap<Entity, int> splitChoice,
                                  ref NativeHashMap<Entity, int> feederTurns)
        {
            for (int t = 0; t < mergeTargets.Order.Length; t++)
            {
                var target = mergeTargets.Order[t];
                var tSeg   = _segments[target];

                // Round-robin over the 4 directions starting at MergeCursor; accept the first inbound
                // (a neighbour whose ExitDir points back at us) that has a ready item.
                int cursor = ((tSeg.MergeCursor % 4) + 4) % 4;
                Entity chosen = Entity.Null;
                int    chosenDir = -1;
                bool   buildingTurn = false;
                bool   isStreamTarget = _streams.HasComponent(target);
                // A Storage loop's join: the loop goes first whenever it has an item ready (#830), so the loop
                // never queues behind the stream it rejoins. The stream takes every gap the loop leaves.
                if (LoopJoins.TryGetValue(target, out Entity loopFeeder) && LoopReady(loopFeeder, target, out int loopDir))
                {
                    chosen    = loopFeeder;
                    chosenDir = loopDir;
                }
                for (int k = 0; k < 4 && chosen == Entity.Null; k++)
                {
                    int dir   = (cursor + k) % 4;
                    int2 nc   = AdjacentCell(tSeg.Cell, dir);
                    Entity inSeg;
                    if (_map.RampDowns.TryGetValue(tSeg.Cell, out var rd) && rd.Side == dir)
                        inSeg = rd.Up;                                    // a ramp-down takes its overpass on the span side
                    else if (!_map.SegmentAt.TryGetValue(nc, out inSeg))
                    {
                        // A building whose output faces this merge cell is one more source taking turns (#206):
                        // on its turn no belt hands over, and pass 4 pulls from it. Never on a stream: pass 4 skips
                        // streams (banks drop from the side, StreamSideDrop), so the turn would never pass on and a
                        // bank holding a part-filled stack would block the stream above it for good.
                        if (!isStreamTarget && !tSeg.IsChainHead && tSeg.NextSegment != Entity.Null && _map.BuildingAt.TryGetValue(nc, out var feeder)
                            && HasMatchingPort(feeder, nc, OppositeDir(dir), PortType.Output)
                            && NextFeedItem(feeder, OppositeDir(dir)) >= 0)
                        {
                            buildingTurn = true;
                            chosenDir    = dir;
                            break;
                        }
                        continue;
                    }

                    var inData = _segments[inSeg];
                    if (splitChoice.TryGetValue(inSeg, out int splitDir))
                    {
                        // A split hands off only to the side it chose this frame.
                        if (math.any(AdjacentCell(inData.Cell, splitDir) != tSeg.Cell)) continue;
                    }
                    else
                    {
                        if (_splits.HasComponent(inSeg)) continue;                                  // a split waiting on another side
                        if (inData.OutputBlocked) continue;                                         // dead-end: not connected
                        // Linked to us (ConveyorTopology): its output points here, or it's our overpass. A belt
                        // running under a ramp points at it but isn't linked.
                        if (inData.NextSegment != target) continue;
                    }
                    if (!HasItems(inSeg)) continue;
                    float frontProgress = _items[inSeg][0].Progress;
                    if (frontProgress < 1f) continue;
                    if (!RoomInto(target, inSeg, frontProgress)) continue;

                    chosen    = inSeg;
                    chosenDir = dir;
                    break;
                }

                if (buildingTurn)
                {
                    feederTurns[target] = chosenDir;
                    continue;
                }
                if (chosen == Entity.Null) continue;

                var chosenItem = _items[chosen][0];

                // Joins at the rear, keeping the overshoot so frame timing doesn't cost throughput.
                _items[target].Add(new ConveyorItem
                {
                    ItemID   = chosenItem.ItemID,
                    Progress = CarryInto(target, chosen, chosenItem.Progress),
                    InEdge   = ConveyorItem.EncodeEdge(chosenDir),  // the edge it came through (merge arm)
                    Stack    = chosenItem.Stack                     // a stream stack stays whole
                });
                _items[chosen].RemoveAt(0);
                LogTransfer(chosen, target, _items[target].Length - 1, chosenItem.ItemID);

                // Animate the item from the edge it actually arrived through, and advance the cursor.
                tSeg.EntryDir    = OppositeDir(chosenDir);   // travel direction in (a split's side, or the inbound's ExitDir)
                tSeg.MergeCursor = (chosenDir + 1) % 4;
                _segments[target] = tSeg;
            }
        }

        /// <summary>
        /// True when a Storage loop's last tile <paramref name="feeder"/> hands its front item into the join
        /// <paramref name="target"/> now (linked to it, item at the edge, room behind). <paramref name="dir"/> is the side of
        /// the join the loop comes in from.
        /// </summary>
        private bool LoopReady(Entity feeder, Entity target, out int dir)
        {
            dir = -1;
            if (!_segments.TryGetComponent(feeder, out var f) || f.OutputBlocked || f.NextSegment != target) return false;
            if (!HasItems(feeder)) return false;
            float front = _items[feeder][0].Progress;
            if (front < 1f || !RoomInto(target, feeder, front)) return false;
            var cell = _segments[target].Cell;
            for (int d = 0; d < 4; d++)
                if (math.all(AdjacentCell(cell, d) == f.Cell)) { dir = d; return true; }
            return false;   // not side by side (an overpass): leave it to the usual turns
        }

        // ----------------------------------------------------------------
        // Pass 4 — Pull items from building output buffers onto chain heads
        // ----------------------------------------------------------------
        private void PullFromBuildings(in Targets mergeTargets, in NativeHashMap<Entity, int> feederTurns)
        {
            var pulls = new NativeList<Pull>(32, Allocator.Temp);

            for (int i = 0; i < _map.Segments.Length; i++)
            {
                var e   = _map.Segments[i];
                var seg = _segments[e];
                bool isStream = _streams.HasComponent(e);
                int turnDir = -1;
                if (!seg.IsChainHead)
                {
                    // A merge cell takes from a building whose output faces it (#206) on the building's turn,
                    // or whenever no belt is waiting to hand over. Streams never: banks drop from the side.
                    if (isStream) continue;
                    if (seg.NextSegment == Entity.Null) continue;             // a belt that ends here takes nothing
                    if (feederTurns.TryGetValue(e, out int td)) turnDir = td;
                    else if (mergeTargets.Contains(e)) continue;          // a belt has this frame's turn
                }
                if (!BeltMotion.HasRoom(Rear(e), 0f, Spacing / Len(e))) continue; // no room at the entry edge yet

                // Scan all 4 neighbours for a building whose output port faces this segment.
                // We cannot rely solely on EntryDir because the belt's travel direction may be
                // perpendicular to the direction the connected building outputs toward us.
                for (int dir = 0; dir < 4; dir++)
                {
                    if (turnDir >= 0 && dir != turnDir) continue;
                    int2 cell = AdjacentCell(seg.Cell, dir);
                    if (!_map.BuildingAt.TryGetValue(cell, out Entity bldg)) continue;

                    // Port must face from the building toward this segment, i.e. OppositeDir(dir)
                    int facing = OppositeDir(dir);
                    if (!HasMatchingPort(bldg, cell, facing, PortType.Output)) continue;
                    int itemID = NextFeedItem(bldg, facing);
                    if (!seg.IsChainHead && itemID < 0) continue;
                    // A stream's head takes from its Spring, or from the Storage it leaves (#543, chem cycles); any
                    // other building beside it drops its product from the side like every bank building (StreamSideDrop).
                    if (isStream && !_springs.HasComponent(bldg) && !_storages.HasComponent(bldg)) continue;

                    if (itemID >= 0)   // else the building has nothing for this side yet
                    {
                        TakeFeedItem(bldg, facing, itemID);
                        pulls.Add(new Pull
                        {
                            Segment = e, Building = bldg, ItemID = itemID,
                            FromDir = seg.IsChainHead ? -1 : dir, BuildingDir = dir,
                        });
                    }
                    break;
                }
            }

            for (int i = 0; i < pulls.Length; i++)
            {
                // Enter exactly one spacing behind the rearmost item (or at the edge of an empty head), so
                // a full-speed source fills the belt at its rated spacing whatever the frame timing.
                var    p    = pulls[i];
                float? rear = Rear(p.Segment);
                float  sp   = Spacing / Len(p.Segment);
                if (!BeltMotion.HasRoom(rear, 0f, sp)) continue;
                _items[p.Segment].Add(new ConveyorItem
                {
                    ItemID   = p.ItemID,
                    Progress = rear == null ? 0f : rear.Value - sp,
                    InEdge   = p.FromDir >= 0 ? ConveyorItem.EncodeEdge(p.FromDir) : (byte)0,
                });
                LogEmission(p.Segment, p.Building, _segments[p.Segment].Cell, p.BuildingDir,
                            _items[p.Segment].Length - 1, p.ItemID);
                if (p.FromDir >= 0)
                {
                    // A merge cell fed by a building: animate from the building side, then hand the turn on.
                    var seg = _segments[p.Segment];
                    seg.EntryDir    = OppositeDir(p.FromDir);
                    seg.MergeCursor = (p.FromDir + 1) % 4;
                    _segments[p.Segment] = seg;
                }
            }
        }

        // ----------------------------------------------------------------
        // Belt splits (BeltSplit): weighted turns between 2-3 output sides
        // ----------------------------------------------------------------

        // A building whose input port faces the split on side d (a split placed right in front of an input).
        private bool SplitInputAt(in ConveyorSegmentData seg, int d, out Entity bldg)
        {
            int2 cell = AdjacentCell(seg.Cell, d);
            if (_map.BuildingAt.TryGetValue(cell, out bldg) && HasMatchingPort(bldg, cell, d, PortType.Input)
                && _inputs.HasBuffer(bldg) && _configs.HasComponent(bldg))
                return true;
            bldg = Entity.Null;
            return false;
        }

        // The split's output sides that lead somewhere: a belt, or a building input facing the split.
        private int OpenSplitSides(in BeltSplit split, in ConveyorSegmentData seg)
        {
            int open = 0;
            for (int d = 0; d < 4; d++)
                if (BeltSplitRules.Has(split.Mask, d)
                    && (_map.SegmentAt.ContainsKey(AdjacentCell(seg.Cell, d)) || SplitInputAt(seg, d, out _)))
                    open |= 1 << d;
            return open;
        }

        // True when at least one of the split's output sides has a belt or a building input to hand to.
        private bool SplitHasOutput(Entity e, in ConveyorSegmentData seg) => OpenSplitSides(_splits[e], seg) != 0;

        // Gives every item on a split without a planned exit one, by weighted turns among the open sides its
        // filters allow (Belt Filters: BeltSplitRules.Sides). An item no open side takes keeps no plan and waits.
        private void PlanSplitExits()
        {
            for (int i = 0; i < _map.Segments.Length; i++)
            {
                var e = _map.Segments[i];
                if (!_splits.TryGetComponent(e, out var split) || !HasItems(e)) continue;
                int  open = OpenSplitSides(split, _segments[e]);
                var  buf  = _items[e];
                bool changed = false;
                for (int k = 0; k < buf.Length; k++)
                {
                    var it    = buf[k];
                    int sides = BeltSplitRules.Sides(split, it.ItemID);
                    if (it.OutEdge != 0 && BeltSplitRules.Has(sides, it.OutEdge - 1)) continue;
                    int dir = BeltSplitRules.Pick(ref split, open & sides);
                    if (dir < 0) continue;
                    it.OutEdge = ConveyorItem.EncodeEdge(dir);
                    buf[k]  = it;
                    changed = true;
                }
                if (changed) _splits[e] = split;
            }
        }

        // The front item may run to the edge when any output has room for it; else it stops behind the best one.
        // A building input that takes the item lets it run to the edge, like a belt's tail.
        private float SplitFrontLimit(Entity e, in ConveyorSegmentData seg, int frontItem, int frontQty)
        {
            var split = _splits[e];
            int sides = BeltSplitRules.Sides(split, frontItem);   // only the sides its filters let it take
            float best = float.NegativeInfinity;
            for (int d = 0; d < 4; d++)
            {
                if (!BeltSplitRules.Has(sides, d)) continue;
                float lim;
                if (_map.SegmentAt.TryGetValue(AdjacentCell(seg.Cell, d), out Entity t)) lim = FrontLimitInto(e, t);
                else if (SplitInputAt(seg, d, out Entity b) && DecideDeposit(e, b, frontItem, frontQty) == InputDecision.Accept)
                    lim = BeltMotion.Open;
                else continue;
                if (lim > best) best = lim;
            }
            return best == float.NegativeInfinity ? BeltMotion.TailRest(Spacing / Len(e)) : best;
        }

        // A belt side has room when its rear is clear; a building side when its input takes this item now.
        private bool SplitSideHasRoom(Entity e, in ConveyorSegmentData seg, int d, in ConveyorItem front) =>
            _map.SegmentAt.TryGetValue(AdjacentCell(seg.Cell, d), out Entity t)
                ? RoomInto(t, e, front.Progress)
                : SplitInputAt(seg, d, out Entity b) && DecideDeposit(e, b, front.ItemID, front.Quantity) == InputDecision.Accept;

        // The side a split's ready front item leaves by: its planned side when that belt has room, else the next
        // side by turns whose belt has room (the item's plan is rewritten). -1 when every output is backed up.
        private int ChooseSplitExit(Entity e, in ConveyorSegmentData seg, in ConveyorItem front)
        {
            var split = _splits[e];
            int sides = BeltSplitRules.Sides(split, front.ItemID);   // Belt Filters: a named item waits for its side
            int room  = 0;
            for (int d = 0; d < 4; d++)
                if (BeltSplitRules.Has(sides, d) && SplitSideHasRoom(e, seg, d, front)) room |= 1 << d;

            int planned = front.OutEdge - 1;
            if (BeltSplitRules.Has(room, planned)) return planned;

            int dir = BeltSplitRules.Pick(ref split, room);
            if (dir < 0) return -1;
            _splits[e] = split;
            var buf = _items[e];
            var it  = buf[0];
            it.OutEdge = ConveyorItem.EncodeEdge(dir);
            buf[0] = it;
            return dir;
        }

        // ----------------------------------------------------------------
        // Streams (Chemistry, StreamSegment): side pickup and side drop
        // ----------------------------------------------------------------

        /// <summary>
        /// A building with an input port facing a stream segment takes, each frame, the first item on that
        /// segment its set recipe uses while that input is below its cap. Everything else floats past: no
        /// waiting, no surplus sale. Sinks are fed at the mouth only (tail path), never from the bank.
        /// </summary>
        private void StreamSidePickup()
        {
            for (int i = 0; i < _map.Segments.Length; i++)
            {
                var e = _map.Segments[i];
                if (!_streams.HasComponent(e) || !HasItems(e)) continue;
                var seg = _segments[e];

                for (int dir = 0; dir < 4; dir++)
                {
                    int2 cell = AdjacentCell(seg.Cell, dir);
                    if (!_map.BuildingAt.TryGetValue(cell, out Entity bldg)) continue;
                    if (_sinks.HasComponent(bldg) || _inputOff.HasComponent(bldg)) continue;
                    if (!HasMatchingPort(bldg, cell, dir, PortType.Input)) continue;

                    // A Storage takes only what the stream ending at it delivers (its input is that stream's mouth).
                    if (_storages.HasComponent(bldg)) continue;

                    if (!_recipes.TryGetComponent(bldg, out var recipe) || recipe.RecipeID < 0) continue;
                    if (!_recipeInputs.TryGetBuffer(bldg, out var recipeInputs)) continue;
                    if (!_inputs.TryGetBuffer(bldg, out var inputBuf) || !_configs.TryGetComponent(bldg, out var config)) continue;

                    var items = _items[e];
                    for (int k = 0; k < items.Length; k++)
                    {
                        int id  = items[k].ItemID;
                        int qty = items[k].Quantity;
                        if (!InputAcceptance.RecipeUses(recipeInputs, id)) continue;
                        // The building takes as many as its input has room for; the rest float on as a smaller
                        // stack (#829). Nothing waits for room.
                        int take = StreamStackRules.Grab(SlotBufferUtils.CountInInputBuffer(inputBuf, id), qty, config.InputCapacity);
                        if (take <= 0) continue;
                        SlotBufferUtils.AddToInputBuffer(inputBuf, id, take);
                        if (take == qty) items.RemoveAt(k);
                        else
                        {
                            var left = items[k];
                            int rest = qty - take;
                            left.Stack = (byte)(rest > 1 ? rest : 0);
                            items[k] = left;
                        }
                        LogIntake(e, bldg, seg.Cell, dir, k, id, take, BeltIntakeLog.Deliver, stays: take < qty);
                        break;
                    }
                    if (items.Length == 0) break;
                }
            }
        }

        /// <summary>
        /// A building with an output port facing a stream segment drops its next product into the middle of
        /// that tile when there is a gap (<see cref="StreamRules.DropIndex"/>); otherwise it keeps it. At a
        /// stream's head the Spring is pulled by pass 4 instead; every other building drops here (#543).
        /// </summary>
        private void StreamSideDrop()
        {
            var progresses = new NativeList<float>(8, Allocator.Temp);
            var quantities = new NativeList<int>(8, Allocator.Temp);
            for (int i = 0; i < _map.Segments.Length; i++)
            {
                var e = _map.Segments[i];
                if (!_streams.HasComponent(e)) continue;
                var seg = _segments[e];

                for (int dir = 0; dir < 4; dir++)
                {
                    int2 cell = AdjacentCell(seg.Cell, dir);
                    if (!_map.BuildingAt.TryGetValue(cell, out Entity bldg)) continue;
                    bool isStorage = _storages.HasComponent(bldg);
                    // Pass 4 pulls a Spring or a Storage into the head in front of it.
                    if (seg.IsChainHead && (isStorage || _springs.HasComponent(bldg))) continue;
                    if (_filters.HasBuffer(bldg)) continue;
                    if (!HasMatchingPort(bldg, cell, OppositeDir(dir), PortType.Output)) continue;

                    var items = _items[e];
                    progresses.Clear();
                    for (int k = 0; k < items.Length; k++) progresses.Add(items[k].Progress);
                    int at = StreamRules.DropIndex(progresses.AsArray().AsReadOnlySpan(), StreamRules.DropAt, Spacing);
                    if (at < 0) continue;

                    int itemID, qty = 1;
                    if (isStorage)
                    {
                        // A Storage drops from the queue of the port facing this tile: Loop out or Overflow.
                        itemID = NextFeedItem(bldg, OppositeDir(dir));
                        if (itemID < 0) continue;
                        TakeFeedItem(bldg, OppositeDir(dir), itemID);
                    }
                    else
                    {
                        if (!_outputs.TryGetBuffer(bldg, out var outputBuf)) continue;
                        if (outputBuf.Length == 0 || outputBuf[0].Quantity <= 0) continue;

                        // Stack setting: drop once a product reaches a full stack (StreamStackRules.PickDrop).
                        int slot  = 0;
                        int stack = _stacks.TryGetComponent(bldg, out var setting)
                            ? StreamStackRules.Effective(setting.Size, MaxStreamStack) : 1;
                        if (stack > 1)
                        {
                            quantities.Clear();
                            for (int k = 0; k < outputBuf.Length; k++) quantities.Add(outputBuf[k].Quantity);
                            int outCap = _configs.TryGetComponent(bldg, out var config) ? config.OutputCapacity : int.MaxValue;
                            slot = StreamStackRules.PickDrop(quantities.AsArray().AsReadOnlySpan(), stack,
                                                             SlotBufferUtils.TotalInOutputBuffer(outputBuf), outCap, out qty);
                            if (slot < 0) continue;   // still filling the stack
                        }
                        itemID = outputBuf[slot].ItemID;
                        SlotBufferUtils.RemoveFromOutputBuffer(outputBuf, itemID, qty);
                    }

                    items.Insert(at, new ConveyorItem
                    {
                        ItemID   = itemID,
                        Progress = StreamRules.DropAt,
                        InEdge   = ConveyorItem.EncodeEdge(dir),
                        Stack    = (byte)(qty > 1 ? qty : 0),
                    });
                    LogEmission(e, bldg, seg.Cell, dir, at, itemID);
                }
            }
        }

        // ----------------------------------------------------------------
        // Building inputs
        // ----------------------------------------------------------------

        // How far upstream (in segments) a jammed tail looks for an item the building is short of.
        private const int JamLookback = 32;

        /// <summary>
        /// What the input of <paramref name="bldg"/> does with <paramref name="itemID"/> waiting on
        /// <paramref name="tail"/>. See <see cref="InputAcceptance"/> for the rules (#200).
        /// </summary>
        private InputDecision DecideDeposit(Entity tail, Entity bldg, int itemID, int qty)
        {
            // Switched off by the player: takes nothing, so the item goes to another input or waits.
            if (_inputOff.HasComponent(bldg)) return InputDecision.Wait;
            var inputBuf = _inputs[bldg];
            int cap      = _configs[bldg].InputCapacity;
            // A Storage takes any stack while it has room for one more (#830): StorageSystem.Route splits it unit by
            // unit at once (the loop's shortfall to Loop out, the rest to Overflow), so a big stack never waits.
            if (_storages.HasComponent(bldg))
                return SlotBufferUtils.CountInInputBuffer(inputBuf, itemID) < cap ? InputDecision.Accept : InputDecision.Wait;
            // A stream stack goes in whole (StreamStackRules.HasRoomFor): it counts as full once the last unit
            // would not fit. For one unit (qty 1) this is the plain count.
            int count    = SlotBufferUtils.CountInInputBuffer(inputBuf, itemID) + (qty > 1 ? qty - 1 : 0);

            if (!_recipes.TryGetComponent(bldg, out var recipe) || recipe.RecipeID < 0
                || !_recipeInputs.TryGetBuffer(bldg, out var recipeInputs))
                return InputAcceptance.Decide(count, cap, recipeSet: false, recipeUsesItem: false, neededItemBehind: false);

            bool uses = InputAcceptance.RecipeUses(recipeInputs, itemID);
            if (uses)   // a craft bigger than the cap is gathered in the creation buffer (CraftStaging, #268)
                return count < cap ? InputDecision.Accept : InputDecision.Overflow; // skip the belt walk

            return InputAcceptance.Decide(count, cap, recipeSet: true, uses,
                NeededItemBehind(tail, recipeInputs, inputBuf));
        }

        /// <summary>
        /// Walks the belt upstream from <paramref name="tail"/> (primary inbound chain, up to
        /// <see cref="JamLookback"/> segments) looking for an item the building is short of.
        /// </summary>
        private bool NeededItemBehind(Entity tail, DynamicBuffer<RecipeInputSlot> recipeInputs,
                                      DynamicBuffer<BuildingInputSlot> inputBuf)
        {
            // On the tail itself, only the items queued behind the front.
            Entity cur = tail;
            for (int n = 0; n <= JamLookback && _segments.TryGetComponent(cur, out var seg); n++)
            {
                var items = _items[cur];
                for (int k = n == 0 ? 1 : 0; k < items.Length; k++)
                    if (InputAcceptance.IsShortOf(recipeInputs, inputBuf, items[k].ItemID)) return true;
                cur = seg.PrevSegment;
            }
            return false;
        }

        /// <summary>
        /// The input a tail item goes to, and what that input does with it. A tail can sit in front of
        /// several inputs, and Maxwell's Demon has one on every edge tile, so a belt ending beside it
        /// used to sell whatever it carried to the first input the scan met (#275: every proton bound
        /// for a 2x1 Atom Generator next to the Demon was sold). Inputs are tried in
        /// <see cref="TailInputPriority"/> order and the first that doesn't make the item wait wins, so
        /// a building that needs the item gets it and the Demon still takes anything nobody else wants.
        /// False (item waits) when no adjacent input takes it now.
        /// </summary>
        private bool TryPickInput(Entity tail, in ConveyorSegmentData seg, int itemID, int qty,
                                  out Entity building, out int deliverDir, out InputDecision decision)
        {
            building   = Entity.Null;
            deliverDir = -1;
            decision   = InputDecision.Wait;
            // An input that takes the item always beats one that would sell it as surplus: never sell into a
            // full building while another input beside the tail (including the Demon, at full price) has room.
            Entity overflowBldg = Entity.Null;
            int    overflowDir  = -1;
            int bestAcceptRank = int.MaxValue, bestOverflowRank = int.MaxValue;
            // A stream's mouth feeds sinks and Storage only (a Storage at the mouth closes a cycle loop): bank
            // buildings take what they need from the side.
            bool streamTail = _streams.HasComponent(tail);
            for (int dir = 0; dir < 4; dir++)
            {
                int2 candidate = AdjacentCell(seg.Cell, dir);
                if (!_map.BuildingAt.TryGetValue(candidate, out Entity cand)) continue;
                if (!HasMatchingPort(cand, candidate, dir, PortType.Input)) continue;
                bool isSink = _sinks.HasComponent(cand);
                if (streamTail && !isSink && !_storages.HasComponent(cand)) continue;

                int rank = TailInputPriority.Rank(dir == seg.ExitDir, isSink);
                if (rank >= bestAcceptRank) continue;
                var d = DecideDeposit(tail, cand, itemID, qty);
                if (d == InputDecision.Accept)
                {
                    bestAcceptRank = rank;
                    building       = cand;
                    deliverDir     = dir;
                    decision       = d;
                }
                else if (d == InputDecision.Overflow && rank < bestOverflowRank)
                {
                    bestOverflowRank = rank;
                    overflowBldg     = cand;
                    overflowDir      = dir;
                }
            }
            if (building == Entity.Null && overflowBldg != Entity.Null)
            {
                building   = overflowBldg;
                deliverDir = overflowDir;
                decision   = InputDecision.Overflow;
            }
            return building != Entity.Null;
        }

        // ----------------------------------------------------------------
        // Building outputs
        // ----------------------------------------------------------------

        /// <summary>
        /// The item a building's output port facing <paramref name="portFacing"/> would hand to a belt next, or -1
        /// when it has none for that side: the first output, or for a Filter (#321) the first its rules send there.
        /// </summary>
        private int NextFeedItem(Entity building, int portFacing)
        {
            // A Storage's Overflow port feeds from its own queue (StorageSystem); Loop out from the output buffer.
            if (IsStorageOverflow(building, portFacing))
            {
                var over = _storageOverflow[building];
                for (int k = 0; k < over.Length; k++) if (over[k].Quantity > 0) return over[k].ItemID;
                return -1;
            }
            if (!_outputs.TryGetBuffer(building, out var outputBuf) || outputBuf.Length == 0) return -1;
            if (!_filters.TryGetBuffer(building, out var rules)) return outputBuf[0].ItemID;

            for (int k = 0; k < outputBuf.Length; k++)
                if (outputBuf[k].Quantity > 0 && portFacing >= 0 && portFacing < 4
                    && (PortFilterRules.Sides(rules, outputBuf[k].ItemID) & (1 << portFacing)) != 0)
                    return outputBuf[k].ItemID;
            return -1;
        }

        /// <summary>Removes the item <see cref="NextFeedItem"/> picked from the queue that port feeds from.</summary>
        private void TakeFeedItem(Entity building, int portFacing, int itemID)
        {
            if (IsStorageOverflow(building, portFacing))
            {
                var over = _storageOverflow[building];
                for (int k = 0; k < over.Length; k++)
                {
                    if (over[k].ItemID != itemID) continue;
                    var slot = over[k];
                    slot.Quantity--;
                    if (slot.Quantity <= 0) over.RemoveAt(k); else over[k] = slot;
                    return;
                }
                return;
            }
            SlotBufferUtils.RemoveFromOutputBuffer(_outputs[building], itemID, 1);
        }

        private bool IsStorageOverflow(Entity building, int portFacing) =>
            _storages.HasComponent(building) && _ports.TryGetBuffer(building, out var ports)
            && StorageSystem.IsOverflowFacing(ports, portFacing);

        /// <summary>
        /// Returns true if building has a port of the required type at portCell facing in dir.
        /// Output ports store the facing they exit toward.
        /// Input ports store the facing of the direction they accept from (same convention).
        /// </summary>
        private bool HasMatchingPort(Entity building, int2 portCell, int dir, PortType required)
        {
            if (!_ports.TryGetBuffer(building, out var ports)) return false;
            for (int i = 0; i < ports.Length; i++)
            {
                var p = ports[i];
                if (p.PortType == (int)required && p.CellX == portCell.x && p.CellY == portCell.y && p.Facing == dir)
                    return true;
            }
            return false;
        }

        // ----------------------------------------------------------------
        // Overpasses (BeltBridge): a span's one segment is several tiles long. Progress runs 0..1 over all of it,
        // so its items step and sit closer in progress; these convert at a hand-off between segments of different
        // lengths, keeping belt speed and spacing in tiles everywhere.
        // ----------------------------------------------------------------

        /// <summary>Length of a segment in tiles: 1, or an overpass span's <see cref="BeltBridge.Length"/>.</summary>
        private float Len(Entity e) => _bridges.TryGetComponent(e, out var b) ? math.max(1, b.Length) : 1f;

        /// <summary>How far <paramref name="cur"/>'s front item may go: one spacing (in tiles) behind <paramref name="next"/>'s rear.</summary>
        private float FrontLimitInto(Entity cur, Entity next)
        {
            float? rear = Rear(next);
            if (rear == null) return BeltMotion.Open;
            float ln = Len(next);
            return 1f + (rear.Value - Spacing / ln) * ln / Len(cur);
        }

        /// <summary>True when <paramref name="next"/> has room for <paramref name="from"/>'s front item (at <paramref name="frontProgress"/>).</summary>
        private bool RoomInto(Entity next, Entity from, float frontProgress)
        {
            float ln = Len(next);
            return BeltMotion.HasRoom(Rear(next), (frontProgress - 1f) * Len(from) / ln, Spacing / ln);
        }

        /// <summary>The handed-off item's progress on <paramref name="next"/>, keeping its overshoot in tiles.</summary>
        private float CarryInto(Entity next, Entity from, float progress) =>
            math.max(0f, (progress - 1f) * Len(from) / Len(next));

        /// <summary>Progress of the rearmost item on <paramref name="seg"/>, or null when it carries none.</summary>
        private float? Rear(Entity seg)
        {
            if (!_items.TryGetBuffer(seg, out var buf) || buf.Length == 0) return null;
            return buf[buf.Length - 1].Progress;
        }

        private bool HasItems(Entity seg) => _items.TryGetBuffer(seg, out var buf) && buf.Length > 0;

        /// <summary>True when <paramref name="seg"/>'s front item is still <paramref name="itemID"/> and ready to leave.</summary>
        private bool FrontIsReady(Entity seg, int itemID)
        {
            if (!HasItems(seg)) return false;
            var front = _items[seg][0];
            return front.ItemID == itemID && front.Progress >= 1f;
        }

        // ----------------------------------------------------------------
        // Grid helpers
        // ----------------------------------------------------------------

        // For the intake animation only; capped so a huge factory can't flood the visual side.
        private void LogIntake(Entity segment, Entity building, int2 cell, int dir, int index, int itemId, int quantity, byte kind,
                               bool stays = false)
        {
            if (Intakes.Length >= BeltIntakeLog.MaxPerFrame) return;
            Intakes.Add(new Intake
            {
                Segment = segment, Building = building, Cell = cell, Dir = dir,
                Index = index, ItemID = itemId, Quantity = quantity, Kind = kind, Stays = (byte)(stays ? 1 : 0),
            });
        }

        // For the outgoing animation only; capped like the intakes.
        private void LogEmission(Entity segment, Entity building, int2 cell, int dir, int index, int itemId)
        {
            if (Emissions.Length >= BeltOutflowLog.MaxPerFrame) return;
            Emissions.Add(new Emission
            {
                Segment = segment, Building = building, Cell = cell, Dir = dir, Index = index, ItemID = itemId,
            });
        }

        // For the visual hand-off only; capped like the intakes (a missed one costs a visual swap, never an item).
        private void LogTransfer(Entity from, Entity to, int toIndex, int itemId)
        {
            if (Transfers.Length >= BeltTransferLog.MaxPerFrame) return;
            Transfers.Add(new Transfer { From = from, To = to, ToIndex = toIndex, ItemID = itemId });
        }

        private static int2 AdjacentCell(int2 cell, int dir) => ConveyorTopology.Adjacent(cell, dir);

        private static int OppositeDir(int dir) => ConveyorTopology.Opposite(dir);
    }
}
