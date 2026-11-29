using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Runs Storage buildings (Chemistry cycles, docs/agents/tasks/feature-chem-cycles.md; rules in
    /// <see cref="StorageRules"/>). Every <see cref="StorageRules.CensusInterval"/> it walks the loop from Loop out
    /// (the Storage's first output port) along the belts and through the buildings they feed until it is back at
    /// Loop in, and counts what the loop holds against the loop list's budget. Between walks the count is kept up
    /// to date from what the Storage itself releases and receives. Each frame it routes arrivals (back into the
    /// loop, into the reserve, or out of Overflow, its second output port) and tops a short loop up from the
    /// reserve. <see cref="ConveyorSystem"/> then hands Loop out's queue (<see cref="BuildingOutputSlot"/>) and
    /// Overflow's queue (<see cref="StorageOverflowSlot"/>) to the belts in front of each port.
    /// </summary>
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateBefore(typeof(ConveyorSystem))]
    public partial class StorageSystem : SystemBase
    {
        private sealed class Ledger
        {
            public Dictionary<int, int> Held     = new();   // budget keys in the loop now
            public Dictionary<int, int> Accounted = new();  // input-buffer items already taken out of Held
            public HashSet<Entity>      Flagged  = new();   // buildings this Storage set OnLoop on
        }

        private readonly Dictionary<Entity, Ledger> _ledgers = new();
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
            // Recounted every frame (2026-11-29): a count kept up between recounts drifted and let the Storage think
            // the loop was over its list, so returning loop material went to Overflow and the loop leaked.
            bool censusTick = true;

            var storages = _storageQuery.ToEntityArray(Allocator.Temp);
            ForgetRemoved(storages);

            NativeHashMap<int2, Entity> segMap = default, buildingMap = default;
            bool mapsBuilt = false;

            for (int s = 0; s < storages.Length; s++)
            {
                var e = storages[s];
                bool fresh = !_ledgers.TryGetValue(e, out var ledger);
                if (fresh) { ledger = new Ledger(); _ledgers[e] = ledger; }

                var targets = ReadTargets(EntityManager, e);
                var budget  = StorageRules.Budget(targets, StorageRules.KeysOfItem);

                // 1. Arrivals: items reaching Loop in have left the loop.
                var input = EntityManager.GetBuffer<BuildingInputSlot>(e, isReadOnly: true);
                for (int i = 0; i < input.Length; i++)
                {
                    int done = ledger.Accounted.TryGetValue(input[i].ItemID, out var a) ? a : 0;
                    int newly = input[i].Quantity - done;
                    if (newly <= 0) continue;
                    StorageRules.Add(ledger.Held, StorageRules.KeysOfItem(input[i].ItemID), -newly);
                    ledger.Accounted[input[i].ItemID] = input[i].Quantity;
                }

                // 2. Census: count the loop from scratch (the input buffer is not part of it).
                if (censusTick || fresh)
                {
                    if (!mapsBuilt) { BuildMaps(out segMap, out buildingMap); mapsBuilt = true; }
                    var members = new List<Entity>();
                    ledger.Held = Census(e, segMap, buildingMap, out bool closed, out int buildings, members);
                    ledger.Accounted.Clear();
                    input = EntityManager.GetBuffer<BuildingInputSlot>(e, isReadOnly: true);
                    for (int i = 0; i < input.Length; i++) ledger.Accounted[input[i].ItemID] = input[i].Quantity;

                    var st = EntityManager.GetComponentData<StorageStatus>(e);
                    st.Closed    = (byte)(closed ? 1 : 0);
                    st.Buildings = buildings;
                    MarkCycle(e, ledger, members, closed, budget, StorageRules.Tolerance(targets, StorageRules.KeysOfItem), ref st);
                    EntityManager.SetComponentData(e, st);
                    WriteLoopCounts(EntityManager.GetBuffer<StorageLoopCount>(e), budget, ledger.Held);
                }

                Route(e, ledger, targets, budget);
            }

            if (mapsBuilt) { segMap.Dispose(); buildingMap.Dispose(); }
            storages.Dispose();
        }

        // ── Routing ───────────────────────────────────────────────────────────

        private void Route(Entity e, Ledger ledger, List<(int itemId, int count)> targets, Dictionary<int, int> budget)
        {
            int cap       = EntityManager.GetComponentData<BuildingInventoryConfig>(e).OutputCapacity;
            var input     = EntityManager.GetBuffer<BuildingInputSlot>(e);
            var loopOut   = EntityManager.GetBuffer<BuildingOutputSlot>(e);
            var overflow  = EntityManager.GetBuffer<StorageOverflowSlot>(e);
            var stock     = EntityManager.GetBuffer<StorageStock>(e);
            var seen      = EntityManager.GetBuffer<FilterSeenItem>(e);
            for (int i = 0; i < input.Length; i++) FilterSystem.RememberSeen(seen, input[i].ItemID);

            var shortfall   = StorageRules.Shortfall(budget, ledger.Held);
            var reserveRoom = StorageRules.Shortfall(budget, StockKeys(stock));
            int overflowed  = 0;

            for (int i = input.Length - 1; i >= 0; i--)
            {
                int item = input[i].ItemID, qty = input[i].Quantity, moved = 0;
                var keys = StorageRules.KeysOfItem(item);
                for (int u = 0; u < qty; u++)
                {
                    var route = StorageRules.RouteArrival(shortfall, reserveRoom, keys);
                    if (route == StorageRules.Route.Loop)
                    {
                        // The loop's own material never leaks: while Loop out is backed up it waits here.
                        if (SlotBufferUtils.TotalInOutputBuffer(loopOut) >= cap) break;
                        SlotBufferUtils.AddToOutputBuffer(loopOut, item, 1);
                        StorageRules.Take(shortfall, keys);
                        StorageRules.Add(ledger.Held, keys);
                    }
                    else if (route == StorageRules.Route.Stock && StorageRules.Fits(reserveRoom, keys))
                    {
                        AddTo(stock, item, 1);
                        StorageRules.Take(reserveRoom, keys);
                    }
                    else if (Total(overflow) < cap)
                    {
                        AddTo(overflow, item, 1);
                        overflowed++;
                    }
                    else break;   // both outputs backed up: the rest waits in the input, so the belt backs up
                    moved++;
                }
                if (moved <= 0) continue;
                int left = ledger.Accounted.TryGetValue(item, out var acc) ? acc - moved : 0;
                if (left > 0) ledger.Accounted[item] = left; else ledger.Accounted.Remove(item);
                SlotBufferUtils.RemoveFromInputBuffer(input, item, moved);
            }

            // Feed in: fresh material, not part of the loop. Same order: a short loop, the reserve, then Overflow.
            // Only items on the loop list may join; anything else fed in (a belt ending at Feed in brings it all)
            // goes straight to Overflow (StorageRules.RouteFeed).
            if (EntityManager.HasBuffer<StorageFeedSlot>(e))
            {
                var feed = EntityManager.GetBuffer<StorageFeedSlot>(e);
                for (int i = feed.Length - 1; i >= 0; i--)
                {
                    var slot = feed[i];
                    FilterSystem.RememberSeen(seen, slot.ItemID);
                    var keys = StorageRules.KeysOfItem(slot.ItemID);
                    bool listed = StorageRules.CountOf(targets, slot.ItemID) > 0;
                    int moved = 0;
                    for (int u = 0; u < slot.Quantity; u++)
                    {
                        var route = StorageRules.RouteFeed(listed, shortfall, reserveRoom, keys);
                        if (route == StorageRules.Route.Loop && SlotBufferUtils.TotalInOutputBuffer(loopOut) < cap)
                        {
                            SlotBufferUtils.AddToOutputBuffer(loopOut, slot.ItemID, 1);
                            StorageRules.Take(shortfall, keys);
                            StorageRules.Add(ledger.Held, keys);
                        }
                        else if (route != StorageRules.Route.Overflow && StorageRules.Fits(reserveRoom, keys))
                        {
                            AddTo(stock, slot.ItemID, 1);
                            StorageRules.Take(reserveRoom, keys);
                        }
                        else if (Total(overflow) < cap) { AddTo(overflow, slot.ItemID, 1); overflowed++; }
                        else break;
                        moved++;
                    }
                    if (moved >= slot.Quantity) feed.RemoveAt(i);
                    else if (moved > 0) { slot.Quantity -= moved; feed[i] = slot; }
                }
            }

            // Top a short loop up from the reserve (overshooting another element by at most one listed item).
            var stockList = new List<(int, int)>(stock.Length);
            for (int i = 0; i < stock.Length; i++) stockList.Add((stock[i].ItemID, stock[i].Quantity));
            var tolerance = StorageRules.Tolerance(targets, StorageRules.KeysOfItem);
            while (shortfall.Count > 0 && SlotBufferUtils.TotalInOutputBuffer(loopOut) < cap)
            {
                var headroom = StorageRules.Headroom(budget, tolerance, ledger.Held);
                int pick = StorageRules.PickTopUp(stockList, targets, shortfall, StorageRules.KeysOfItem, headroom);
                if (pick < 0) break;
                var keys = StorageRules.KeysOfItem(pick);
                RemoveFrom(stock, pick, 1);
                for (int i = 0; i < stockList.Count; i++)
                    if (stockList[i].Item1 == pick) { stockList[i] = (pick, stockList[i].Item2 - 1); break; }
                SlotBufferUtils.AddToOutputBuffer(loopOut, pick, 1);
                StorageRules.Take(shortfall, keys);
                StorageRules.Add(ledger.Held, keys);
            }

            // What Feed in may take next: what the loop still lacks plus the reserve's room.
            if (EntityManager.HasBuffer<StorageRoom>(e))
            {
                var room = EntityManager.GetBuffer<StorageRoom>(e);
                room.Clear();
                var sum = new Dictionary<int, int>(shortfall);
                foreach (var kv in reserveRoom) sum[kv.Key] = (sum.TryGetValue(kv.Key, out var v) ? v : 0) + kv.Value;
                foreach (var kv in sum) if (kv.Value > 0) room.Add(new StorageRoom { Key = kv.Key, N = kv.Value });
            }

            SellOpenOverflow(e, overflow);

            if (overflowed > 0)
            {
                var st = EntityManager.GetComponentData<StorageStatus>(e);
                st.Overflowed += overflowed;
                EntityManager.SetComponentData(e, st);
            }
        }

        /// <summary>
        /// In a stream world an Overflow port with no stream in front of it sells what reaches it at the surplus
        /// rate, like an open stream mouth, so a Storage never stalls its loop. On belts it waits for a belt.
        /// </summary>
        private void SellOpenOverflow(Entity e, DynamicBuffer<StorageOverflowSlot> overflow)
        {
            if (overflow.Length == 0) return;
            if (!SystemAPI.TryGetSingleton<ActiveWorldRules>(out var rules) || rules.StreamTransport == 0) return;
            if (!TryOverflowPort(EntityManager, e, out var port)) return;
            var front = Step(new int2(port.CellX, port.CellY), port.Facing);
            if (HasSegmentAt(front)) return;

            float  fraction = SurplusSale.CurrentFraction();
            double boost    = SystemAPI.TryGetSingleton<EntropyIncomeBoost>(out var eb) && eb.Mult > 0f ? eb.Mult : 1d;
            double clock    = SystemAPI.TryGetSingleton<FactoryClock>(out var fc) && fc.Rate > 0f ? fc.Rate : 1d;
            double value    = 0;
            for (int i = 0; i < overflow.Length; i++)
                value += SurplusSale.ExactValue(SurplusSale.DemonPrice(overflow[i].ItemID), overflow[i].Quantity, fraction) * boost;
            overflow.Clear();
            SurplusSaleLog.Record(e, value, UnityEngine.Time.time);

            _saleCarry += value;
            long earned = (long)System.Math.Floor(_saleCarry);
            if (earned <= 0 || !SystemAPI.TryGetSingletonEntity<PlayerProgressData>(out var progressEntity)) return;
            _saleCarry -= earned;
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
        /// Budget keys held by the loop that starts at <paramref name="storage"/>'s Loop out: items on every belt
        /// tile reached and in every building those belts feed (inputs, creation buffer, outputs), following each
        /// building's outputs on, plus Loop out's own queue. <paramref name="closed"/> = the walk got back to Loop in.
        /// </summary>
        private Dictionary<int, int> Census(Entity storage, NativeHashMap<int2, Entity> segMap,
                                            NativeHashMap<int2, Entity> buildingMap, out bool closed, out int buildings,
                                            List<Entity> members)
        {
            var held = new Dictionary<int, int>();
            closed = false;
            buildings = 0;

            var loopOut = EntityManager.GetBuffer<BuildingOutputSlot>(storage, isReadOnly: true);
            for (int i = 0; i < loopOut.Length; i++)
                StorageRules.Add(held, StorageRules.KeysOfItem(loopOut[i].ItemID), loopOut[i].Quantity);

            if (!TryLoopPort(EntityManager, storage, out var port)) return held;

            var segQueue  = new Queue<Entity>();
            var bldgQueue = new Queue<Entity>();
            var seenSegs  = new HashSet<Entity>();
            var seenBldgs = new HashSet<Entity> { storage };
            if (segMap.TryGetValue(Step(new int2(port.CellX, port.CellY), port.Facing), out var first)) segQueue.Enqueue(first);

            int nodes = 0;
            while ((segQueue.Count > 0 || bldgQueue.Count > 0) && nodes++ < StorageRules.MaxRegionNodes)
            {
                if (segQueue.Count > 0)
                {
                    var seg = segQueue.Dequeue();
                    if (!seenSegs.Add(seg) || !EntityManager.Exists(seg)) continue;
                    var data = EntityManager.GetComponentData<ConveyorSegmentData>(seg);
                    if (EntityManager.HasBuffer<ConveyorItem>(seg))
                    {
                        var items = EntityManager.GetBuffer<ConveyorItem>(seg, isReadOnly: true);
                        for (int i = 0; i < items.Length; i++)
                            StorageRules.Add(held, StorageRules.KeysOfItem(items[i].ItemID), items[i].Quantity);
                    }

                    if (data.NextSegment != Entity.Null) segQueue.Enqueue(data.NextSegment);

                    bool tail = data.NextSegment == Entity.Null;
                    if (EntityManager.HasComponent<BeltSplit>(seg))
                    {
                        var split = EntityManager.GetComponentData<BeltSplit>(seg);
                        for (int d = 0; d < 4; d++)
                        {
                            if ((split.Mask & (1 << d)) == 0) continue;
                            var c = Step(data.Cell, d);
                            if (segMap.TryGetValue(c, out var branch)) segQueue.Enqueue(branch);
                            else Feed(c, d, storage, buildingMap, bldgQueue, tail: true, ref closed);
                        }
                    }
                    else if (tail || EntityManager.HasComponent<StreamSegment>(seg))
                    {
                        // A belt hands items on at its tail only; a stream also feeds every bank building beside it.
                        for (int d = 0; d < 4; d++) Feed(Step(data.Cell, d), d, storage, buildingMap, bldgQueue, tail, ref closed);
                    }
                }
                else
                {
                    var b = bldgQueue.Dequeue();
                    if (!seenBldgs.Add(b) || !EntityManager.Exists(b)) continue;
                    buildings++;
                    members.Add(b);
                    CountSlots(b, held);
                    if (EntityManager.HasComponent<StorageTag>(b)) continue;   // another Storage ends this loop's walk
                    var ports = EntityManager.GetBuffer<PlacedPortData>(b, isReadOnly: true);
                    for (int i = 0; i < ports.Length; i++)
                        if (ports[i].PortType == (int)PortType.Output
                            && segMap.TryGetValue(Step(new int2(ports[i].CellX, ports[i].CellY), ports[i].Facing), out var next))
                            segQueue.Enqueue(next);
                }
            }
            return held;
        }

        /// <summary>A belt tile hands items toward <paramref name="cell"/> (direction <paramref name="dir"/>): queue
        /// the building whose input faces it, or note that the loop is closed when that building is the Storage.</summary>
        private void Feed(int2 cell, int dir, Entity storage, NativeHashMap<int2, Entity> buildingMap,
                          Queue<Entity> bldgQueue, bool tail, ref bool closed)
        {
            if (!buildingMap.TryGetValue(cell, out var b)) return;
            if (!HasPort(EntityManager, b, cell, dir, PortType.Input)) return;
            // A sink (Calorimeter) the loop merely passes takes nothing mid-stream: not part of the loop.
            if (b != storage && EntityManager.HasComponent<EntropySinkTag>(b)) return;
            if (b == storage) { if (tail && IsLoopInPort(EntityManager, b, cell, dir)) closed = true; }   // the loop's own mouth only
            else bldgQueue.Enqueue(b);
        }

        private void CountSlots(Entity b, Dictionary<int, int> held)
        {
            if (EntityManager.HasBuffer<BuildingInputSlot>(b))
            {
                var buf = EntityManager.GetBuffer<BuildingInputSlot>(b, isReadOnly: true);
                for (int i = 0; i < buf.Length; i++) StorageRules.Add(held, StorageRules.KeysOfItem(buf[i].ItemID), buf[i].Quantity);
            }
            if (EntityManager.HasBuffer<CraftStagingSlot>(b))
            {
                var buf = EntityManager.GetBuffer<CraftStagingSlot>(b, isReadOnly: true);
                for (int i = 0; i < buf.Length; i++) StorageRules.Add(held, StorageRules.KeysOfItem(buf[i].ItemID), buf[i].Quantity);
            }
            if (EntityManager.HasBuffer<BuildingOutputSlot>(b))
            {
                var buf = EntityManager.GetBuffer<BuildingOutputSlot>(b, isReadOnly: true);
                for (int i = 0; i < buf.Length; i++) StorageRules.Add(held, StorageRules.KeysOfItem(buf[i].ItemID), buf[i].Quantity);
            }
        }

        private void BuildMaps(out NativeHashMap<int2, Entity> segMap, out NativeHashMap<int2, Entity> buildingMap)
        {
            var segs  = _segmentQuery.ToEntityArray(Allocator.Temp);
            var bldgs = _buildingQuery.ToEntityArray(Allocator.Temp);
            segMap      = new NativeHashMap<int2, Entity>(math.max(1, segs.Length * 2), Allocator.Temp);
            buildingMap = new NativeHashMap<int2, Entity>(math.max(1, bldgs.Length * 4), Allocator.Temp);
            for (int i = 0; i < segs.Length; i++)
                segMap.TryAdd(EntityManager.GetComponentData<ConveyorSegmentData>(segs[i]).Cell, segs[i]);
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
        /// (<see cref="Cycles.Complete"/>). On a closed loop those step buildings get <see cref="RecipeProcessData.OnLoop"/>
        /// so ProductionSystem pays their loop entropy; buildings that left the loop (or a loop that broke) lose it.
        /// </summary>
        private void MarkCycle(Entity storage, Ledger ledger, List<Entity> members, bool closed,
                               Dictionary<int, int> budget, Dictionary<int, int> tolerance, ref StorageStatus st)
        {
            // A loop holding more than its list (beyond one listed item's worth, StorageRules.Tolerance) is being fed
            // from outside (a source on the loop): it is not a closed cycle, so it earns no loop pay. An empty list
            // keeps nothing in the loop either.
            bool over = StorageRules.OverList(budget, tolerance, ledger.Held);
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

            foreach (var m in ledger.Flagged)
                if (!flag.Contains(m)) SetOnLoop(m, 0);
            foreach (var m in flag) SetOnLoop(m, 1);
            ledger.Flagged = flag;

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
            if (_ledgers.Count == 0) return;
            var keep = new HashSet<Entity>();
            for (int i = 0; i < live.Length; i++) keep.Add(live[i]);
            var gone = new List<Entity>();
            foreach (var k in _ledgers.Keys) if (!keep.Contains(k)) gone.Add(k);
            foreach (var k in gone)
            {
                foreach (var m in _ledgers[k].Flagged) SetOnLoop(m, 0);
                _ledgers.Remove(k);
            }
        }

        // ── Shared helpers (also used by ConveyorSystem and the inspector) ────

        /// <summary>The Storage's loop list as plain tuples.</summary>
        public static List<(int itemId, int count)> ReadTargets(EntityManager em, Entity e)
        {
            var list = new List<(int, int)>();
            if (!em.HasBuffer<StorageTarget>(e)) return list;
            var buf = em.GetBuffer<StorageTarget>(e, isReadOnly: true);
            for (int i = 0; i < buf.Length; i++) list.Add((buf[i].ItemID, buf[i].Count));
            return list;
        }

        /// <summary>Replaces the Storage's loop list.</summary>
        public static void WriteTargets(DynamicBuffer<StorageTarget> buf, IReadOnlyList<(int itemId, int count)> targets)
        {
            buf.Clear();
            foreach (var (item, count) in targets)
                if (count > 0) buf.Add(new StorageTarget { ItemID = item, Count = count });
        }

        /// <summary>Loop out: the Storage's first output port.</summary>
        public static bool TryLoopPort(EntityManager em, Entity e, out PlacedPortData port) => TryOutputPort(em, e, 0, out port);

        /// <summary>Overflow out: the Storage's second output port.</summary>
        public static bool TryOverflowPort(EntityManager em, Entity e, out PlacedPortData port) => TryOutputPort(em, e, 1, out port);

        /// <summary>The Storage's input port at <paramref name="cell"/> facing <paramref name="dir"/> is its n-th Input
        /// (0 = Loop in, 1 = Feed in).</summary>
        private static bool IsInputPort(EntityManager em, Entity e, int2 cell, int dir, int index)
        {
            if (!em.HasBuffer<PlacedPortData>(e)) return false;
            var ports = em.GetBuffer<PlacedPortData>(e, isReadOnly: true);
            int n = 0;
            for (int i = 0; i < ports.Length; i++)
            {
                if (ports[i].PortType != (int)PortType.Input) continue;
                if (n++ != index) continue;
                return ports[i].CellX == cell.x && ports[i].CellY == cell.y && ports[i].Facing == dir;
            }
            return false;
        }

        /// <summary>Loop in: the Storage's first input port, where the loop's mouth (or belt) comes back.</summary>
        public static bool IsLoopInPort(EntityManager em, Entity e, int2 cell, int dir) => IsInputPort(em, e, cell, dir, 0);

        /// <summary>Feed in: the Storage's second input port, for fresh material from the sources.</summary>
        public static bool IsFeedPort(EntityManager em, Entity e, int2 cell, int dir) => IsInputPort(em, e, cell, dir, 1);

        /// <summary>Whether Feed in should take an item now (it fits what the loop lacks plus the reserve's room).</summary>
        public static bool FeedWants(EntityManager em, Entity e, int itemId)
        {
            // Only items on the loop list: a raw gas that merely fits the element budget (H2 for a methane loop)
            // would fill it with a form no step turns back into what the cycle burns.
            if (StorageRules.CountOf(ReadTargets(em, e), itemId) <= 0) return false;
            if (!em.HasBuffer<StorageRoom>(e)) return false;
            var room = em.GetBuffer<StorageRoom>(e, isReadOnly: true);
            var d = new Dictionary<int, int>();
            for (int i = 0; i < room.Length; i++) d[room[i].Key] = room[i].N;
            return StorageRules.Fits(d, StorageRules.KeysOfItem(itemId));
        }

        /// <summary>Takes an item into Feed in and shrinks its room so one frame cannot over-take.</summary>
        public static void TakeFeed(EntityManager em, Entity e, int itemId, int qty)
        {
            var feed = em.GetBuffer<StorageFeedSlot>(e);
            bool added = false;
            for (int i = 0; i < feed.Length && !added; i++)
                if (feed[i].ItemID == itemId) { var s = feed[i]; s.Quantity += qty; feed[i] = s; added = true; }
            if (!added) feed.Add(new StorageFeedSlot { ItemID = itemId, Quantity = qty });
            if (!em.HasBuffer<StorageRoom>(e)) return;
            var room = em.GetBuffer<StorageRoom>(e);
            foreach (var (key, n) in StorageRules.KeysOfItem(itemId))
                for (int i = 0; i < room.Length; i++)
                    if (room[i].Key == key) { var r = room[i]; r.N -= n * qty; room[i] = r; }
        }

        /// <summary>True when the output port facing <paramref name="facing"/> is the Storage's Overflow port.</summary>
        public static bool IsOverflowFacing(EntityManager em, Entity e, int facing) =>
            TryOverflowPort(em, e, out var p) && p.Facing == facing;

        private static bool TryOutputPort(EntityManager em, Entity e, int index, out PlacedPortData port)
        {
            port = default;
            if (!em.HasBuffer<PlacedPortData>(e)) return false;
            var ports = em.GetBuffer<PlacedPortData>(e, isReadOnly: true);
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

        private static int2 Step(int2 c, int dir) => dir switch
        {
            0 => new int2(c.x, c.y + 1),
            1 => new int2(c.x + 1, c.y),
            2 => new int2(c.x, c.y - 1),
            3 => new int2(c.x - 1, c.y),
            _ => c
        };

        private static Dictionary<int, int> StockKeys(DynamicBuffer<StorageStock> stock)
        {
            var d = new Dictionary<int, int>();
            for (int i = 0; i < stock.Length; i++) StorageRules.Add(d, StorageRules.KeysOfItem(stock[i].ItemID), stock[i].Quantity);
            return d;
        }

        private static void WriteLoopCounts(DynamicBuffer<StorageLoopCount> buf, Dictionary<int, int> budget, Dictionary<int, int> held)
        {
            buf.Clear();
            foreach (var kv in budget)
                buf.Add(new StorageLoopCount { Key = kv.Key, Want = kv.Value, Have = held.TryGetValue(kv.Key, out var h) ? h : 0 });
        }

        private static void AddTo(DynamicBuffer<StorageStock> buf, int item, int qty)
        {
            for (int i = 0; i < buf.Length; i++)
                if (buf[i].ItemID == item) { var s = buf[i]; s.Quantity += qty; buf[i] = s; return; }
            buf.Add(new StorageStock { ItemID = item, Quantity = qty });
        }

        private static void RemoveFrom(DynamicBuffer<StorageStock> buf, int item, int qty)
        {
            for (int i = 0; i < buf.Length; i++)
            {
                if (buf[i].ItemID != item) continue;
                var s = buf[i];
                s.Quantity -= qty;
                if (s.Quantity <= 0) buf.RemoveAt(i); else buf[i] = s;
                return;
            }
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
