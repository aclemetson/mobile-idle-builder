using System;
using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>A crew building's hauling priority (C4c). The numbers are what the save keeps (Normal is never stored).</summary>
    public enum CrewPriority
    {
        Normal = 0,
        High   = 1,   // planned before Normal buildings of the same job class
        Off    = 2,   // transporters ignore the building: no deliveries to it, no pickups from it
    }

    /// <summary>One recipe input of a crew building as the job board sees it.</summary>
    public sealed class CrewBoardInput
    {
        public int Item;
        public int RecipeQty;
        /// <summary>Held at the building: the input buffer plus what the creation buffer already took from it.</summary>
        public int Have;
        /// <summary>C7: the recipe takes this item hot (a hot-input building and a <c>crew_hot</c> item): only furnaces supply it, and a cold load is refused.</summary>
        public bool Hot;
    }

    /// <summary>A crew building as the job board sees it: a work spot, what it holds and what is already reserved.</summary>
    public sealed class CrewBoardBuilding
    {
        public int  Key;                      // anchor key (x * 10000 + y)
        public int  SpotX, SpotY;             // the work spot cell
        public bool HasSpot = true;           // false: every neighbour is blocked, nothing can be hauled to or from it
        public bool IsDemon;                  // Maxwell's Demon: a legacy surplus sink (off in the crew world since C5a), never a source or a consumer
        public bool IsDock;                   // C5a: the truck dock: wants what the waiting trucks order, takes surplus when no pile has room
        public bool IsPile;                   // C5a: a storage pile: holds any mix up to PileCapacity, a source for needs and orders, a surplus destination
        public int  PileCapacity;             // IsPile: items it holds in all (output stock plus incoming reservations count against it)
        public bool IsPlant;                  // C6a: a coal power plant: a staffed one wants coal (PlantCoalItem) up to CrewPower.CoalStock, between the lab and the inputs
        public int  PlantCoalItem;            // IsPlant: the ECS id of coal
        public int  PlantCoal;                // IsPlant: coal held in its input buffer
        public bool IsLab;                    // C5b: the research lab: wants the goods of the available crew research (see LabWants), never a source
        public CrewLabMode LabMode;           // IsLab: Auto, Now or Hold
        public double LabMoney, LabPayroll;   // IsLab: the money held and the payroll, for the Auto rule
        public readonly List<CrewLabWant> LabWants = new List<CrewLabWant>();   // IsLab: what the available research still lacks
        public bool IsSite;                   // C11d: the Dyson Sphere's megastructure site: wants the current stage's parts (SiteWants) at PrioSite, never a source
        public readonly List<CrewLabWant> SiteWants = new List<CrewLabWant>();   // IsSite: what the current stage still lacks at the site (Item = ECS id, Remaining = quantity less what the site holds)
        public bool UnderConstruction;        // C6b: a construction site: nothing is hauled to or from it, it has no needs (see CrewJobBoard.Built)
        public bool  Wears;                   // C6c: a built building that wears (CrewWear.Wears): a builder on Maintain may repair it
        public float Condition = 100f;       // Wears: its condition, 0-100 (CrewCondition; 100 until it has one)
        public float BuildLeft;               // UnderConstruction: builder-seconds still to do (the builders' target list)
        public bool IsFurnace;                // C7: makes a hot item (the Blast Furnace): a hot load picked up here starts with heat, and it is the only source of hot inputs
        public bool Running;                  // at least one worker of the building's role is posted on it
        public int  OutputCapacity;
        public CrewPriority Priority;         // C4c; the Demon is always Normal whatever this says (see EffectivePriority)
        public CrewPriority EffectivePriority => IsDemon || IsDock || IsLab || IsSite ? CrewPriority.Normal : Priority;   // the Demon, the dock and the lab are always Normal
        public readonly List<CrewBoardInput> Inputs = new List<CrewBoardInput>();
        public readonly Dictionary<int, int> Out      = new Dictionary<int, int>();   // item -> quantity in the output buffer (the dock's: unloaded supply items, C11c)
        public readonly Dictionary<int, int> Outgoing = new Dictionary<int, int>();   // reserved to leave (not picked up yet)
        public readonly Dictionary<int, int> Incoming = new Dictionary<int, int>();   // reserved to arrive
        public readonly Dictionary<int, int> DockStock = new Dictionary<int, int>();  // IsDock: goods at the dock (the loaders load from it)
        /// <summary>C7: true when this building's recipe takes <paramref name="item"/> hot.</summary>
        public bool NeedsHot(int item)
        {
            foreach (var inp in Inputs) if (inp.Item == item && inp.Hot) return true;
            return false;
        }
        public readonly Dictionary<int, int> Orders    = new Dictionary<int, int>();  // IsDock: item -> what the waiting trucks still want loaded
    }

    /// <summary>An idle transporter: where it stands (cell) and its level (the cart).</summary>
    public struct CrewBoardWorker
    {
        public int Id;
        public int X, Y;
        public int Level;
        public int From, To;   // its route (CrewRoutes): anchor keys it picks up from and delivers to first; 0 = any
    }

    /// <summary>One job the board hands out: worker <see cref="WorkerId"/> carries <see cref="Qty"/> of <see cref="Item"/> from <see cref="Source"/> to <see cref="Dest"/>.</summary>
    public struct CrewHaulPlan
    {
        public int WorkerId;
        public int Source, Dest;     // building anchor keys
        public int Item;
        public int Qty;
        public int Priority;
        /// <summary>C7: a hot-input need whose source is farther than a level-1 transporter can walk loaded in <c>crew_heat_seconds</c> (the load will arrive cold; the job is posted anyway).</summary>
        public bool TooFar;
    }

    /// <summary>
    /// The crew world's job board (C4b; docs/agents/tasks/archive/crew-c4b-transporters.md): pure, no Unity, unit-tested. It mirrors
    /// <c>EngSim.JobBoard</c> (the numbers the crew sim tuned) and works on a snapshot, never on ECS.
    /// <list type="number">
    /// <item><b>Needs.</b> For every running building (a worker of its role posted) and each input of its recipe:
    /// <c>max(crew_buffer_units, 2 x the recipe quantity) - held - incoming</c>. Harvesters have no inputs, so no needs.
    /// Needs are served in priority order (<see cref="PrioInput"/>, then surplus).</item>
    /// <item><b>Matching.</b> For each need: the nearest source with free stock (output minus outgoing reservations), then the
    /// nearest idle transporter to that source; quantity = min(cart, need left, free stock). The reservations are updated
    /// so one stock is never booked twice.</item>
    /// <item><b>Surplus.</b> An output nobody asked for, once its free stock reaches min(cart, half the output capacity), goes
    /// to the Demon, which sells it.</item>
    /// </list>
    /// The cart is <c>round(crew_cart_capacity x CrewRules.Units(level))</c>. Distances come from a callback (the game uses
    /// walking reachability and Manhattan distance; tests use Manhattan); <see cref="Unreachable"/> means no path.
    /// </summary>
    public static class CrewJobBoard
    {
        public const int PrioLab = 0, PrioSite = 1, PrioCoal = 2, PrioInput = 3, PrioOrder = 4, PrioSurplus = 5;   // EngSim's priority numbers (the build site is the builders' job, see CrewBuild)
        public const int Unreachable = int.MaxValue;

        /// <summary>Items a worker of <paramref name="level"/> carries per trip.</summary>
        public static int Capacity(CrewConfig c, int level) =>
            Math.Max(1, (int)Math.Round(c.CartCapacity * CrewRules.Units(c, level), MidpointRounding.AwayFromZero));

        /// <summary>Manhattan distance between two cells.</summary>
        public static int Manhattan(int ax, int ay, int bx, int by) => Math.Abs(ax - bx) + Math.Abs(ay - by);

        struct Need { public CrewBoardBuilding To; public int Item, Qty, Priority, Order; public bool Hot; }

        /// <summary>Why a routed transporter has no job (owner 2026-12-10: the Routes tab says so under each one).</summary>
        public enum RouteWait { None, EndGone, EndOff, NothingToPickUp, NoNeedAtTo, LabOnAuto, LabOnHold, NeedsOtherItems }

        /// <summary>
        /// Why the routed transporter <paramref name="w"/> would get nothing on its route now, with the building it is about
        /// (<paramref name="about"/>, a key) and the item (<paramref name="item"/>, -1 when none). <see cref="RouteWait.None"/> when its
        /// route has work, or it has no route. Mirrors <see cref="TryRoute"/>, ignoring what other transporters have booked.
        /// </summary>
        public static RouteWait WhyWaiting(CrewBoardWorker w, IReadOnlyList<CrewBoardBuilding> buildings, CrewConfig cfg, out int about, out int item)
        {
            about = 0; item = -1;
            if (w.From == 0 && w.To == 0) return RouteWait.None;
            CrewBoardBuilding from = null, to = null;
            if (w.From != 0)
            {
                about = w.From;
                if ((from = ByKey(buildings, w.From)) == null || !from.HasSpot) return RouteWait.EndGone;
                if (from.EffectivePriority == CrewPriority.Off) return RouteWait.EndOff;
            }
            if (w.To != 0)
            {
                about = w.To;
                if ((to = ByKey(buildings, w.To)) == null || !to.HasSpot) return RouteWait.EndGone;
                if (to.EffectivePriority == CrewPriority.Off) return RouteWait.EndOff;
            }

            // A lab that wants goods its mode is holding back.
            if (to != null && to.IsLab)
            {
                foreach (var lw in to.LabWants)
                {
                    if (lw.Remaining <= 0 || CrewLab.Allows(to.LabMode, to.LabMoney, lw.MoneyCost, to.LabPayroll, cfg.GoodsStartAt)) continue;
                    about = to.Key; item = lw.Item;
                    return to.LabMode == CrewLabMode.Hold ? RouteWait.LabOnHold : RouteWait.LabOnAuto;
                }
            }

            var needs = BuildNeeds(buildings, cfg, new Dictionary<long, int>());
            var wanted = new List<int>();
            foreach (var n in needs) if (to == null || n.To == to) if (!wanted.Contains(n.Item)) wanted.Add(n.Item);
            bool sink = to == null || to.IsPile || to.IsDock;   // surplus may go there
            if (!sink && wanted.Count == 0) { about = to.Key; return RouteWait.NoNeedAtTo; }

            if (from != null)
            {
                bool any = false;
                foreach (var kv in from.Out) if (kv.Value > 0) { any = true; break; }
                if (!any) { about = from.Key; return RouteWait.NothingToPickUp; }
                if (!sink)
                {
                    foreach (int it in wanted) if (from.Out.TryGetValue(it, out int q) && q > 0) return RouteWait.None;
                    about = to.Key; item = wanted[0];
                    return RouteWait.NeedsOtherItems;
                }
            }
            return RouteWait.None;
        }

        /// <summary>An open need as the Jobs view lists it: what <see cref="Dest"/> still wants of <see cref="Item"/> and what is already on its way.</summary>
        public struct OpenNeed
        {
            public CrewBoardBuilding Dest;
            public int Item;
            public int Wanted;      // still to be booked (after the incoming reservations)
            public int OnTheWay;    // reserved to arrive
            public bool IsOrder;    // C5a: a waiting truck's order at the dock (the Jobs view's truck badge)
        public bool IsLab;      // C5b: research goods wanted at the lab (the Jobs view's lab badge)
            public bool IsSite;     // C11d: a Dyson Sphere part wanted at the megastructure site (the Jobs view's Sphere badge)
            public bool IsCoal;     // C6a: coal wanted at a power plant (the Jobs view's coal badge)
            public bool IsHot;      // C7: the building needs the item hot (only furnaces supply it)
            public bool TooFar;     // C7: IsHot and no furnace is within a level-1 transporter's hot range
        }

        // Priority rank: High before Normal (Off buildings are filtered out before ranking).
        static int Rank(CrewBoardBuilding b) => b.EffectivePriority == CrewPriority.High ? 0 : 1;

        // The needs of every running consumer that is not Off, sorted by (class, priority High first, the board's order).
        // C6b: a construction site does nothing, so the board does not see it at all: no needs, never a source, a sink or a pile.
        static IReadOnlyList<CrewBoardBuilding> Built(IReadOnlyList<CrewBoardBuilding> buildings)
        {
            if (buildings == null) return buildings;
            bool any = false;
            for (int i = 0; i < buildings.Count && !any; i++) any = buildings[i].UnderConstruction;
            if (!any) return buildings;
            var built = new List<CrewBoardBuilding>(buildings.Count);
            foreach (var b in buildings) if (!b.UnderConstruction) built.Add(b);
            return built;
        }

        static List<Need> BuildNeeds(IReadOnlyList<CrewBoardBuilding> buildings, CrewConfig cfg, Dictionary<long, int> incoming)
        {
            buildings = Built(buildings);
            var needs = new List<Need>();
            int order = 0;
            // The lab wants the goods of the available research first (EngSim: PrioLab), when its mode allows it. It has no workers,
            // so it needs no one posted on it.
            foreach (var b in buildings)
            {
                if (!b.IsLab || !b.HasSpot) continue;
                foreach (var w in b.LabWants)
                {
                    if (!CrewLab.Allows(b.LabMode, b.LabMoney, w.MoneyCost, b.LabPayroll, cfg.GoodsStartAt)) continue;
                    int qty = w.Remaining - Get(incoming, b.Key, w.Item);
                    if (qty > 0) needs.Add(new Need { To = b, Item = w.Item, Qty = qty, Priority = PrioLab, Order = order++ });
                }
            }
            // C11d: the megastructure site wants the current stage's parts right after the lab goods (EngSim: PrioSite), before coal and inputs.
            // It has no workers: the builders put the stage up once everything is there.
            foreach (var b in buildings)
            {
                if (!b.IsSite || !b.HasSpot) continue;
                foreach (var w in b.SiteWants)
                {
                    int qty = w.Remaining - Get(incoming, b.Key, w.Item);
                    if (qty > 0) needs.Add(new Need { To = b, Item = w.Item, Qty = qty, Priority = PrioSite, Order = order++ });
                }
            }
            // A staffed power plant keeps CrewPower.CoalStock coal (EngSim: PrioCoal), after the lab goods and before the building inputs.
            foreach (var b in buildings)
            {
                if (!b.IsPlant || !b.Running || !b.HasSpot || b.EffectivePriority == CrewPriority.Off) continue;
                int qty = CrewPower.CoalNeed(b.PlantCoal) - Get(incoming, b.Key, b.PlantCoalItem);
                if (qty > 0) needs.Add(new Need { To = b, Item = b.PlantCoalItem, Qty = qty, Priority = PrioCoal, Order = order++ });
            }
            foreach (var b in buildings)
            {
                if (b.IsDemon || b.IsLab || b.IsSite || b.IsPlant || !b.Running || !b.HasSpot || b.EffectivePriority == CrewPriority.Off) continue;
                foreach (var inp in b.Inputs)
                {
                    int qty = Math.Max(cfg.BufferUnits, inp.RecipeQty * 2) - inp.Have - Get(incoming, b.Key, inp.Item);
                    if (qty > 0) needs.Add(new Need { To = b, Item = inp.Item, Qty = qty, Priority = PrioInput, Order = order++, Hot = inp.Hot });
                }
            }
            // The dock wants what the waiting trucks order (EngSim: PrioOrder): quantity left - at the dock - already on its way.
            foreach (var b in buildings)
            {
                if (!b.IsDock || !b.HasSpot) continue;
                var items = new List<int>(b.Orders.Keys);
                items.Sort();
                foreach (int item in items)
                {
                    int have = b.DockStock.TryGetValue(item, out int h) ? h : 0;
                    int qty = b.Orders[item] - have - Get(incoming, b.Key, item);
                    if (qty > 0) needs.Add(new Need { To = b, Item = item, Qty = qty, Priority = PrioOrder, Order = order++ });
                }
            }
            needs.Sort((x, y) =>
            {
                if (x.Priority != y.Priority) return x.Priority.CompareTo(y.Priority);
                int rx = Rank(x.To), ry = Rank(y.To);
                return rx != ry ? rx.CompareTo(ry) : x.Order.CompareTo(y.Order);   // stable
            });
            return needs;
        }

        /// <summary>The open needs in board order (input class, High first), for the Jobs view. Reads the buildings' reservations; changes nothing.</summary>
        public static List<OpenNeed> OpenNeeds(IReadOnlyList<CrewBoardBuilding> buildings, CrewConfig cfg, Func<int, int, int, int, int> dist = null)
        {
            dist ??= Manhattan;
            var list = new List<OpenNeed>();
            if (buildings == null) return list;
            buildings = Built(buildings);
            var incoming = new Dictionary<long, int>();
            foreach (var b in buildings) foreach (var kv in b.Incoming) Add(incoming, b.Key, kv.Key, kv.Value);
            foreach (var n in BuildNeeds(buildings, cfg, incoming))
                list.Add(new OpenNeed
                {
                    Dest = n.To, Item = n.Item, Wanted = n.Qty, OnTheWay = Get(incoming, n.To.Key, n.Item), IsOrder = n.Priority == PrioOrder, IsLab = n.Priority == PrioLab, IsSite = n.Priority == PrioSite, IsCoal = n.Priority == PrioCoal,
                    IsHot = n.Hot, TooFar = n.Hot && !FurnaceInRange(buildings, n.To, cfg, dist),
                });
            return list;
        }

        // C7: is a built furnace within a level-1 transporter's hot range of the building (any stock; the Jobs view's "too far" flag)?
        static bool FurnaceInRange(IReadOnlyList<CrewBoardBuilding> buildings, CrewBoardBuilding to, CrewConfig cfg, Func<int, int, int, int, int> dist)
        {
            float range = CrewHeat.HotRange(cfg, 1);
            foreach (var b in buildings)
            {
                if (!b.IsFurnace || !b.HasSpot || b.EffectivePriority == CrewPriority.Off) continue;
                int d = dist(b.SpotX, b.SpotY, to.SpotX, to.SpotY);
                if (d != Unreachable && d < range) return true;
            }
            return false;
        }

        static long K(int key, int item) => ((long)key << 32) | (uint)item;
        static int Get(Dictionary<long, int> d, int key, int item) => d.TryGetValue(K(key, item), out int v) ? v : 0;
        static void Add(Dictionary<long, int> d, int key, int item, int qty) => d[K(key, item)] = Get(d, key, item) + qty;

        /// <summary>The needs the buildings have now (after their incoming reservations), highest priority first. For tests and the inspector.</summary>
        public static int NeedOf(CrewConfig c, CrewBoardInput input, int incoming) =>
            Math.Max(c.BufferUnits, input.RecipeQty * 2) - input.Have - incoming;

        /// <summary>
        /// Plans the hauls for this moment. <paramref name="idle"/> must hold only transporters that are free to take a job
        /// (no haul, not Confused). <paramref name="dist"/> gives the walking distance between two cells
        /// (<see cref="Unreachable"/> when there is no path). The buildings' reservations are read, not changed.
        /// </summary>
        public static List<CrewHaulPlan> Plan(IReadOnlyList<CrewBoardBuilding> buildings, IReadOnlyList<CrewBoardWorker> idle,
                                              CrewConfig cfg, Func<int, int, int, int, int> dist = null, Func<int, int> hold = null)
        {
            dist ??= Manhattan;
            var plans = new List<CrewHaulPlan>();
            if (buildings == null || idle == null || idle.Count == 0) return plans;
            buildings = Built(buildings);   // C6b: construction sites are not part of the economy yet

            var outgoing = new Dictionary<long, int>();
            var incoming = new Dictionary<long, int>();
            foreach (var b in buildings)
            {
                foreach (var kv in b.Outgoing) Add(outgoing, b.Key, kv.Key, kv.Value);
                foreach (var kv in b.Incoming) Add(incoming, b.Key, kv.Key, kv.Value);
            }

            // 1. Needs: the inputs of every running consumer.
            var needs = BuildNeeds(buildings, cfg, incoming);
            var remaining = new int[needs.Count];
            for (int i = 0; i < needs.Count; i++) remaining[i] = needs[i].Qty;

            var pool = new List<CrewBoardWorker>(idle);
            var pileIn = new Dictionary<int, int>();   // items already on their way to each pile
            foreach (var b in buildings)
                if (b.IsPile) { int sum = 0; foreach (var kv in b.Incoming) sum += kv.Value; pileIn[b.Key] = sum; }

            // 1b. Routed transporters (owner 2026-12-09) work only their route (owner 2026-12-10: they kept taking other jobs, so a
            //     route did not hold). With nothing on it they wait; they never join the pool.
            for (int pi = 0; pi < pool.Count;)
            {
                var w = pool[pi];
                if (w.From != 0 || w.To != 0)
                {
                    TryRoute(w, buildings, needs, remaining, outgoing, incoming, pileIn, cfg, dist, hold, plans);
                    pool.RemoveAt(pi);
                }
                else pi++;
            }

            // 2. Match each need with the nearest source, then the nearest transporter to it.
            for (int ni = 0; ni < needs.Count; ni++)
            {
                var n = needs[ni];
                int left = remaining[ni];
                while (left > 0 && pool.Count > 0)
                {
                    var src = NearestSource(buildings, outgoing, n.Item, n.To, dist, n.Hot);
                    if (src == null) break;
                    int wi = NearestWorker(pool, src, dist);
                    if (wi < 0) break;
                    var w = pool[wi];
                    int free = Free(src, outgoing, n.Item);
                    int q = Math.Min(Math.Min(Capacity(cfg, w.Level), left), free);
                    if (q <= 0) break;
                    bool tooFar = n.Hot && !CrewHeat.ArrivesHot(cfg, 1, dist(src.SpotX, src.SpotY, n.To.SpotX, n.To.SpotY));
                    plans.Add(new CrewHaulPlan { WorkerId = w.Id, Source = src.Key, Dest = n.To.Key, Item = n.Item, Qty = q, Priority = n.Priority, TooFar = tooFar });
                    Add(outgoing, src.Key, n.Item, q);
                    Add(incoming, n.To.Key, n.Item, q);
                    pool.RemoveAt(wi);
                    left -= q;
                }
            }

            // 3. Surplus: output nobody asked for goes to the nearest storage pile with room, else to the dock (its spot sale buys it
            //    on payday). The Demon is a legacy last resort (off in the crew world). Sphere parts are never sent: they stay for the player.
            var origins = new List<CrewBoardBuilding>(buildings.Count);   // High first, then the board's order (a stable partition, no sort)
            foreach (var b in buildings) if (Rank(b) == 0) origins.Add(b);
            foreach (var b in buildings) if (Rank(b) != 0) origins.Add(b);
            foreach (var b in origins)
            {
                if (pool.Count == 0) break;
                if (b.IsDemon || b.IsDock || b.IsPile || b.IsLab || b.IsSite || !b.HasSpot || b.Out.Count == 0 || b.EffectivePriority == CrewPriority.Off) continue;
                var items = new List<int>(b.Out.Keys);
                items.Sort();
                foreach (int item in items)
                {
                    if (pool.Count == 0) break;
                    if (hold != null && hold(item) > 0) continue;   // sphere parts stay in the output
                    int free = Free(b, outgoing, item);
                    if (free <= 0) continue;
                    int threshold = Math.Max(1, Math.Min(Capacity(cfg, pool[0].Level), b.OutputCapacity / 2));
                    if (free < threshold) continue;
                    var sink = NearestPileWithRoom(buildings, b, pileIn, dist) ?? NearestDock(buildings, b, dist) ?? NearestDemon(buildings, b, dist);
                    if (sink == null) continue;
                    int wi = NearestWorker(pool, b, dist);
                    if (wi < 0) continue;
                    var w = pool[wi];
                    int q = Math.Min(Capacity(cfg, w.Level), free);
                    if (sink.IsPile) q = Math.Min(q, PileRoom(sink, pileIn));
                    if (q <= 0) continue;
                    plans.Add(new CrewHaulPlan { WorkerId = w.Id, Source = b.Key, Dest = sink.Key, Item = item, Qty = q, Priority = PrioSurplus });
                    Add(outgoing, b.Key, item, q);
                    Add(incoming, sink.Key, item, q);
                    if (sink.IsPile) pileIn[sink.Key] = (pileIn.TryGetValue(sink.Key, out int pi) ? pi : 0) + q;
                    pool.RemoveAt(wi);
                }
            }
            return plans;
        }

        /// <summary>
        /// One routed transporter's job (owner 2026-12-09, <see cref="CrewRoutes"/>): the first open need (board order) at its To (any
        /// building when unset) that its From can fill (the nearest source when unset); else its From's surplus to its To when that is a pile
        /// or the dock, or to the nearest pile with room, then the dock, when To is unset. A route end that is gone, Off or unreachable
        /// gives nothing. False = nothing on the route: the transporter waits (routes are strict, owner 2026-12-10).
        /// </summary>
        static bool TryRoute(CrewBoardWorker w, IReadOnlyList<CrewBoardBuilding> buildings, List<Need> needs, int[] remaining,
                             Dictionary<long, int> outgoing, Dictionary<long, int> incoming, Dictionary<int, int> pileIn, CrewConfig cfg,
                             Func<int, int, int, int, int> dist, Func<int, int> hold, List<CrewHaulPlan> plans)
        {
            CrewBoardBuilding from = null, to = null;
            if (w.From != 0 && ((from = ByKey(buildings, w.From)) == null || !from.HasSpot || from.EffectivePriority == CrewPriority.Off)) return false;
            if (w.To != 0 && ((to = ByKey(buildings, w.To)) == null || !to.HasSpot || to.EffectivePriority == CrewPriority.Off)) return false;
            int cap = Capacity(cfg, w.Level);

            for (int ni = 0; ni < needs.Count; ni++)
            {
                var n = needs[ni];
                if (remaining[ni] <= 0 || (to != null && n.To != to)) continue;
                CrewBoardBuilding src;
                if (from != null)
                {
                    if (from == n.To || Free(from, outgoing, n.Item) <= 0 || (n.Hot && !from.IsFurnace)) continue;
                    if (dist(from.SpotX, from.SpotY, n.To.SpotX, n.To.SpotY) == Unreachable) continue;
                    src = from;
                }
                else if ((src = NearestSource(buildings, outgoing, n.Item, n.To, dist, n.Hot)) == null) continue;
                if (dist(w.X, w.Y, src.SpotX, src.SpotY) == Unreachable) continue;
                int q = Math.Min(Math.Min(cap, remaining[ni]), Free(src, outgoing, n.Item));
                if (q <= 0) continue;
                bool tooFar = n.Hot && !CrewHeat.ArrivesHot(cfg, 1, dist(src.SpotX, src.SpotY, n.To.SpotX, n.To.SpotY));
                plans.Add(new CrewHaulPlan { WorkerId = w.Id, Source = src.Key, Dest = n.To.Key, Item = n.Item, Qty = q, Priority = n.Priority, TooFar = tooFar });
                Add(outgoing, src.Key, n.Item, q);
                Add(incoming, n.To.Key, n.Item, q);
                remaining[ni] -= q;
                return true;
            }

            // Surplus along the route: only into a pile or the dock.
            if (to != null && !to.IsPile && !to.IsDock) return false;
            var origins = new List<CrewBoardBuilding>();
            if (from != null) origins.Add(from);
            else foreach (var b in buildings) if (Rank(b) == 0) origins.Add(b);
            if (from == null) foreach (var b in buildings) if (Rank(b) != 0) origins.Add(b);
            foreach (var b in origins)
            {
                if (b.IsDemon || b.IsLab || b.IsSite || b.IsDock || !b.HasSpot || b.Out.Count == 0 || b.EffectivePriority == CrewPriority.Off) continue;
                if (b.IsPile && from == null) continue;   // a pile's stock moves only on a route that names it
                if (dist(w.X, w.Y, b.SpotX, b.SpotY) == Unreachable) continue;
                // A pile's stock never goes on to another pile by itself (they would trade it back and forth): to the dock.
                var sink = to ?? (b.IsPile ? null : NearestPileWithRoom(buildings, b, pileIn, dist)) ?? NearestDock(buildings, b, dist);
                if (sink == null || sink == b || dist(b.SpotX, b.SpotY, sink.SpotX, sink.SpotY) == Unreachable) continue;
                var items = new List<int>(b.Out.Keys);
                items.Sort();
                foreach (int item in items)
                {
                    if (hold != null && hold(item) > 0) continue;   // sphere parts stay in the output
                    int free = Free(b, outgoing, item);
                    int threshold = b.IsPile ? 1 : Math.Max(1, Math.Min(cap, b.OutputCapacity / 2));
                    if (free < threshold) continue;
                    int q = Math.Min(cap, free);
                    if (sink.IsPile) q = Math.Min(q, PileRoom(sink, pileIn));
                    if (q <= 0) continue;
                    plans.Add(new CrewHaulPlan { WorkerId = w.Id, Source = b.Key, Dest = sink.Key, Item = item, Qty = q, Priority = PrioSurplus });
                    Add(outgoing, b.Key, item, q);
                    Add(incoming, sink.Key, item, q);
                    if (sink.IsPile) pileIn[sink.Key] = (pileIn.TryGetValue(sink.Key, out int pv) ? pv : 0) + q;
                    return true;
                }
            }
            return false;
        }

        static CrewBoardBuilding ByKey(IReadOnlyList<CrewBoardBuilding> buildings, int key)
        {
            foreach (var b in buildings) if (b.Key == key) return b;
            return null;
        }

        /// <summary>
        /// C7: where a load goes that a hot-input building refused cold, taken on as surplus: the nearest storage pile with room for all of it,
        /// else the dock, else the Demon (the C5a rule). <paramref name="from"/> only needs its work spot (the transporter's cell). Null when
        /// nothing can take it.
        /// </summary>
        public static CrewBoardBuilding RefusedSink(IReadOnlyList<CrewBoardBuilding> buildings, CrewBoardBuilding from, int qty, Func<int, int, int, int, int> dist = null)
        {
            dist ??= Manhattan;
            buildings = Built(buildings);
            var pileIn = new Dictionary<int, int>();
            foreach (var b in buildings)
                if (b.IsPile) { int sum = 0; foreach (var kv in b.Incoming) sum += kv.Value; pileIn[b.Key] = sum; }
            CrewBoardBuilding best = null;
            int bd = int.MaxValue;
            foreach (var b in buildings)
            {
                if (!b.IsPile || !b.HasSpot || b.EffectivePriority == CrewPriority.Off || PileRoom(b, pileIn) < qty) continue;
                int d = dist(from.SpotX, from.SpotY, b.SpotX, b.SpotY);
                if (d == Unreachable) continue;
                if (d < bd) { bd = d; best = b; }
            }
            return best ?? NearestDock(buildings, from, dist) ?? NearestDemon(buildings, from, dist);
        }

        // Room left in a pile: its capacity less what it holds and what is already on its way.
        static int PileRoom(CrewBoardBuilding pile, Dictionary<int, int> pileIn)
        {
            int held = 0;
            foreach (var kv in pile.Out) held += kv.Value;
            return Math.Max(0, pile.PileCapacity - held - (pileIn.TryGetValue(pile.Key, out int v) ? v : 0));
        }

        static CrewBoardBuilding NearestPileWithRoom(IReadOnlyList<CrewBoardBuilding> buildings, CrewBoardBuilding from, Dictionary<int, int> pileIn,
                                                     Func<int, int, int, int, int> dist)
        {
            CrewBoardBuilding best = null;
            int bd = int.MaxValue;
            foreach (var b in buildings)
            {
                if (!b.IsPile || !b.HasSpot || b.EffectivePriority == CrewPriority.Off || PileRoom(b, pileIn) <= 0) continue;
                int d = dist(from.SpotX, from.SpotY, b.SpotX, b.SpotY);
                if (d == Unreachable) continue;
                if (d < bd) { bd = d; best = b; }
            }
            return best;
        }

        static CrewBoardBuilding NearestDock(IReadOnlyList<CrewBoardBuilding> buildings, CrewBoardBuilding from, Func<int, int, int, int, int> dist)
        {
            CrewBoardBuilding best = null;
            int bd = int.MaxValue;
            foreach (var b in buildings)
            {
                if (!b.IsDock || !b.HasSpot) continue;
                int d = dist(from.SpotX, from.SpotY, b.SpotX, b.SpotY);
                if (d == Unreachable) continue;
                if (d < bd) { bd = d; best = b; }
            }
            return best;
        }

        static int IndexOf(IReadOnlyList<CrewBoardBuilding> list, CrewBoardBuilding b)
        {
            for (int i = 0; i < list.Count; i++) if (ReferenceEquals(list[i], b)) return i;
            return -1;
        }

        static int Free(CrewBoardBuilding b, Dictionary<long, int> outgoing, int item) =>
            (b.Out.TryGetValue(item, out int have) ? have : 0) - Get(outgoing, b.Key, item);

        static CrewBoardBuilding NearestSource(IReadOnlyList<CrewBoardBuilding> buildings, Dictionary<long, int> outgoing, int item,
                                               CrewBoardBuilding to, Func<int, int, int, int, int> dist, bool hot = false)
        {
            CrewBoardBuilding best = null;
            int bd = int.MaxValue;
            foreach (var b in buildings)
            {
                // C11c: the dock is a source only for what sits in its output buffer: the supply truck's Ecosystems (the loaders unload them there).
                // Its input buffer, the trucks' stock, is not in Out, so it is never taken from.
                if (b == to || b.IsDemon || b.IsLab || b.IsSite || !b.HasSpot || b.EffectivePriority == CrewPriority.Off) continue;
                if (hot && !b.IsFurnace) continue;   // C7: a hot input is only taken from a furnace (a pile's or the dock's stock is cold)
                if (Free(b, outgoing, item) <= 0) continue;
                int d = dist(b.SpotX, b.SpotY, to.SpotX, to.SpotY);
                if (d == Unreachable) continue;
                if (d < bd) { bd = d; best = b; }
            }
            return best;
        }

        static CrewBoardBuilding NearestDemon(IReadOnlyList<CrewBoardBuilding> buildings, CrewBoardBuilding from, Func<int, int, int, int, int> dist)
        {
            CrewBoardBuilding best = null;
            int bd = int.MaxValue;
            foreach (var b in buildings)
            {
                if (!b.IsDemon || !b.HasSpot) continue;
                int d = dist(from.SpotX, from.SpotY, b.SpotX, b.SpotY);
                if (d == Unreachable) continue;
                if (d < bd) { bd = d; best = b; }
            }
            return best;
        }

        // Index in the pool of the nearest transporter that can walk to the building's work spot; -1 when none can.
        static int NearestWorker(List<CrewBoardWorker> pool, CrewBoardBuilding at, Func<int, int, int, int, int> dist)
        {
            int best = -1, bd = int.MaxValue;
            for (int i = 0; i < pool.Count; i++)
            {
                int d = dist(pool[i].X, pool[i].Y, at.SpotX, at.SpotY);
                if (d == Unreachable) continue;
                if (d < bd) { bd = d; best = i; }
            }
            return best;
        }
    }
}
