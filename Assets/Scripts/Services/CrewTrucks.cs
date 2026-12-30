using System;
using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>The dock's stock as the truck rules see it (the service backs it with the dock's input buffer; tests with a dictionary).</summary>
    public interface ICrewStock
    {
        int  Count(string item);
        void Take(string item, int qty);
    }

    /// <summary>A product the company can make: its item id and chain depth (<c>crew_depth</c>).</summary>
    public struct CrewProduct
    {
        public string Item;
        public int    Depth;
    }

    /// <summary>
    /// A tiny xorshift32 generator whose whole state is one saved number (<see cref="CurrentRunData.crewTruckRng"/>), so a truck
    /// order sequence is the same after a save and load, and tests are stable. State 0 means "not started": it seeds from
    /// <see cref="DefaultSeed"/>.
    /// </summary>
    public struct CrewRng
    {
        public const uint DefaultSeed = 20261208u;
        public uint State;

        public CrewRng(uint state) { State = state == 0u ? DefaultSeed : state; }

        public uint NextUInt()
        {
            if (State == 0u) State = DefaultSeed;
            uint x = State;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            State = x;
            return x;
        }

        /// <summary>A number in [0, <paramref name="n"/>).</summary>
        public int Next(int n) => n <= 1 ? 0 : (int)(NextUInt() % (uint)n);
    }

    /// <summary>What one <see cref="CrewTrucks.Step"/> did.</summary>
    public struct CrewTruckStep
    {
        public double Earned;     // pay from the trucks that filled and left
        public int    Paid;       // how many trucks that was
        public int    Shipped;    // items those trucks carried away (the season's deliveries)
        public int    NewOrders;  // how many trucks came back with an order
    }

    /// <summary>
    /// The crew world's truck dock rules (C5a; docs/agents/tasks/archive/crew-c5a-trucks-dock.md), pure and unit-tested. They mirror
    /// <c>EngSim.Trucking</c>, <c>NewOrder</c>, <c>OrderItems</c>, <c>OrderPay</c> and the spot sale in <c>Payday</c> (the numbers
    /// the crew sim tuned). <see cref="CrewService"/> wraps them with the wallet, the dock's buffers and the loaders.
    /// <list type="bullet">
    /// <item><b>Bays:</b> <c>min(4, 1 + loaders / crew_loaders_per_bay)</c>, one truck per bay; a loader needs a slot at the dock,
    /// 2 per bay (<see cref="LoaderSlots"/>).</item>
    /// <item><b>Truck:</b> away <c>crew_truck_turnaround</c> (60 s), then arrives with one order: an item and <c>crew_order_size</c>
    /// (20). No deadline: it waits until full.</item>
    /// <item><b>Loading:</b> the arrived loaders load one truck at a time at <c>crew_load_rate</c> x their level multiplier from
    /// the dock's stock. A striking loader does not count.</item>
    /// <item><b>Pay:</b> when full, qty x money_value x (1 + crew_order_premium x depth).</item>
    /// <item><b>Spot sale:</b> on a payday, dock stock no waiting truck wants sells at crew_vein_price x money_value.</item>
    /// <item><b>Sphere parts</b> (the current Dyson Sphere stage's needs) are held: never ordered, loaded past the hold or
    /// spot-sold.</item>
    /// </list>
    /// </summary>
    public static class CrewTrucks
    {
        public const int   MaxBays = 4;
        /// <summary>A bay that has just opened gets its first truck this many seconds later (EngSim's 10).</summary>
        public const float FirstArrival = 10f;
        /// <summary>A truck that finds nothing to order tries again after this many seconds (EngSim's 10).</summary>
        public const float RetryAfter = 10f;

        // ── The road (2026-12-10, owner: trucks drive out over a bridge into a tunnel and back) ─────────────────────
        /// <summary>Seconds the drive in takes, from the tunnel to the bay: the truck's order is picked as it starts.</summary>
        public const float ArriveDrive = 10f;
        /// <summary>Seconds the drive out takes, from the bay into the tunnel.</summary>
        public const float LeaveDrive  = 7f;
        /// <summary>Least seconds between two trucks reaching the dock, so their turns on the pad never meet.</summary>
        public const float ArrivalGap  = 6f;
        /// <summary>Least seconds between two trucks pulling out: full trucks queue at their bays.</summary>
        public const float LeaveGap    = 2.5f;
        /// <summary>A driving-in truck turns on the pad from this many seconds before it arrives ...</summary>
        public const float PadInFrom   = 7.5f;
        /// <summary>... until this many (then it backs up its lane).</summary>
        public const float PadInTo     = 2.6f;
        /// <summary>A leaving truck crosses the pad from this many seconds after it pulls out ...</summary>
        public const float PadOutFrom  = 3.2f;
        /// <summary>... until this many.</summary>
        public const float PadOutTo    = 4.8f;

        // ── Bays and slots ───────────────────────────────────────────────────

        /// <summary>Bays for <paramref name="loaders"/> loaders posted at the dock: <c>min(4, 1 + loaders / crew_loaders_per_bay)</c>.</summary>
        public static int Bays(CrewConfig c, int loaders) =>
            Math.Min(MaxBays, 1 + Math.Max(0, loaders) / Math.Max(1, c.LoadersPerBay));

        /// <summary>Loader slots the dock offers with <paramref name="loaders"/> posted: 2 per bay (it grows as bays open), at most 8.</summary>
        public static int LoaderSlots(CrewConfig c, int loaders) => c.SlotsPerBuilding * Bays(c, loaders);

        /// <summary>Loaders posted on the dock (anyone with the loader role and the dock's post).</summary>
        public static int LoadersAt(IReadOnlyList<CrewWorkerSaveData> roster, int dockKey)
        {
            int n = 0;
            if (roster != null)
                foreach (var w in roster) if (w != null && w.role == CrewRules.Loader && w.postPosKey == dockKey) n++;
            return n;
        }

        /// <summary>Items per second the loaders load: each arrived, non-striking loader of the dock gives <c>crew_load_rate x units(level)</c>.</summary>
        public static float LoadPerSecond(CrewConfig c, IReadOnlyList<CrewWorkerSaveData> roster, int dockKey, ICollection<int> arrived,
                                          float condition = CrewWear.Full)
        {
            float load = 0f;
            if (roster == null) return 0f;
            foreach (var w in roster)
                if (w != null && w.role == CrewRules.Loader && w.postPosKey == dockKey && !w.striking && (arrived == null || arrived.Contains(w.id)))
                    load += c.LoadRate * CrewRules.Units(c, w.level);
            return load * CrewWear.Factor(condition);   // C6c: a worn dock loads slower, a broken one not at all
        }

        // ── Orders ───────────────────────────────────────────────────────────

        /// <summary>
        /// The items trucks order: the products within <c>crew_order_span</c> chain steps of the newest unlocked one
        /// (depth &gt;= deepest - span). Sorted by id, so the pick is stable.
        /// </summary>
        public static List<string> OrderItems(CrewConfig c, IEnumerable<CrewProduct> unlocked)
        {
            var set = new SortedSet<string>(StringComparer.Ordinal);
            if (unlocked == null) return new List<string>();
            int deepest = int.MinValue;
            var list = new List<CrewProduct>(unlocked);
            foreach (var p in list) deepest = Math.Max(deepest, p.Depth);
            foreach (var p in list)
                if (!string.IsNullOrEmpty(p.Item) && !CrewSupply.IsSupplyItem(p.Item) && p.Depth >= deepest - c.OrderSpan) set.Add(p.Item);   // C11c: Ecosystems are supplied, never ordered
            return new List<string>(set);
        }

        /// <summary>
        /// Picks a truck's next order: from the order items the company makes now (<paramref name="making"/>), else from any order
        /// item; never a sphere part (<paramref name="hold"/> &gt; 0). Null when nothing is left to order.
        /// </summary>
        public static string PickItem(IReadOnlyList<string> orderItems, ICollection<string> making, Func<string, int> hold, ref CrewRng rng)
        {
            var pool = new List<string>();
            if (orderItems != null)
                foreach (var k in orderItems)
                    if (!CrewSupply.IsSupplyItem(k) && making != null && making.Contains(k) && (hold == null || hold(k) <= 0)) pool.Add(k);
            if (pool.Count == 0 && orderItems != null)
                foreach (var k in orderItems)
                    if (!CrewSupply.IsSupplyItem(k) && (hold == null || hold(k) <= 0)) pool.Add(k);
            if (pool.Count == 0) return null;
            pool.Sort(StringComparer.Ordinal);
            return pool[rng.Next(pool.Count)];
        }

        /// <summary>What a full order pays: qty x money_value x (1 + crew_order_premium x chain depth).</summary>
        public static double OrderPay(CrewConfig c, int qty, double moneyValue, int depth) =>
            qty * moneyValue * (1d + c.OrderPremium * depth);

        /// <summary>What the waiting trucks still want: item -> quantity left to load (waiting = back at the dock with an order).</summary>
        public static Dictionary<string, int> Wanted(IReadOnlyList<CrewTruckSaveData> trucks, int bays)
        {
            var want = new Dictionary<string, int>();
            if (trucks == null) return want;
            foreach (var t in trucks)
            {
                if (t == null || t.bay >= bays || t.away > 0f || string.IsNullOrEmpty(t.item)) continue;
                int left = t.qty - t.loaded;
                if (left > 0) want[t.item] = (want.TryGetValue(t.item, out int v) ? v : 0) + left;
            }
            return want;
        }

        // ── The step ─────────────────────────────────────────────────────────

        /// <summary>
        /// Advances every active bay by <paramref name="dt"/> seconds of factory time. Missing bays are added (a new bay's truck
        /// arrives after <see cref="FirstArrival"/>); trucks of bays past <paramref name="bays"/> sit idle. An away truck counts down
        /// and, when it is back, gets an order from <paramref name="newOrder"/> (null: tries again in <see cref="RetryAfter"/>).
        /// <paramref name="load"/> items per second go to the first waiting truck that has stock (one truck loads at a time). A full
        /// truck pays through <paramref name="pay"/> (item, qty) and leaves for <c>crew_truck_turnaround</c>.
        /// </summary>
        public static CrewTruckStep Step(CrewConfig c, List<CrewTruckSaveData> trucks, int bays, float dt, float load,
                                         ICrewStock dock, Func<string, int> hold, Func<string> newOrder, Func<string, int, double> pay)
        {
            var result = new CrewTruckStep();
            if (trucks == null) return result;
            for (int b = 0; b < bays; b++)
            {
                bool has = false;
                foreach (var t in trucks) if (t != null && t.bay == b) { has = true; break; }
                if (!has)
                {
                    var nt = new CrewTruckSaveData { bay = b };
                    nt.away = nt.trip = Staggered(trucks, nt, bays, FirstArrival);
                    trucks.Add(nt);
                }
            }
            trucks.Sort((x, y) => x.bay.CompareTo(y.bay));

            foreach (var t in trucks)
            {
                if (t == null || t.bay >= bays) continue;
                if (t.away > 0f)
                {
                    float before = t.away;
                    t.away -= dt;
                    // leaving the tunnel: the order is known now, so the truck can be drawn driving in with it
                    if (before > ArriveDrive && t.away <= ArriveDrive && string.IsNullOrEmpty(t.next))
                        t.next = newOrder?.Invoke() ?? "";
                    if (t.away <= 0f) { t.away = 0f; Arrive(t, c, newOrder, ref result); }
                    continue;
                }
                if (string.IsNullOrEmpty(t.item)) { Arrive(t, c, newOrder, ref result); continue; }   // a truck with no order (an odd save)

                int avail = (dock != null ? dock.Count(t.item) : 0) - (hold != null ? Math.Max(0, hold(t.item)) : 0);
                if (load <= 0f || avail <= 0) continue;
                t.loadAcc += load * dt;
                load = 0f;                                     // one truck loads at a time
                while (t.loadAcc >= 1f && avail > 0 && t.loaded < t.qty)
                {
                    dock.Take(t.item, 1);
                    t.loaded++;
                    t.loadAcc -= 1f;
                    avail--;
                }
                if (t.loaded >= t.qty)
                {
                    result.Earned += pay != null ? pay(t.item, t.qty) : 0d;
                    result.Paid++;
                    result.Shipped += t.qty;
                    t.leave = LeaveDelay(trucks, t, bays);
                    t.away = t.trip = Staggered(trucks, t, bays, c.TruckTurnaround);
                    t.item = ""; t.qty = 0; t.loaded = 0; t.loadAcc = 0f; t.next = "";
                }
            }
            return result;
        }

        /// <summary>
        /// Dev: brings every away truck of the active bays in now (its away time drops to a hair, so the next <see cref="Step"/> has it arrive with
        /// an order). Returns how many.
        /// </summary>
        public static int BringIn(IList<CrewTruckSaveData> trucks, int bays)
        {
            int n = 0;
            if (trucks == null) return 0;
            foreach (var t in trucks)
                if (t != null && t.bay < bays && t.away > 0f) { t.away = 0.001f; n++; }
            return n;
        }

        static void Arrive(CrewTruckSaveData t, CrewConfig c, Func<string> newOrder, ref CrewTruckStep result)
        {
            string item = !string.IsNullOrEmpty(t.next) ? t.next : newOrder?.Invoke();
            t.next = "";
            if (string.IsNullOrEmpty(item))
            {
                t.away = t.trip = RetryAfter; t.leave = -1f;
                t.item = ""; t.qty = 0; t.loaded = 0; t.loadAcc = 0f;
                return;
            }
            t.item = item; t.qty = c.OrderSize; t.loaded = 0; t.loadAcc = 0f;
            result.NewOrders++;
        }

        // ── Spacing on the road ──────────────────────────────────────────────

        /// <summary>
        /// The time away to give <paramref name="self"/> so it reaches the dock at least <see cref="ArrivalGap"/> s apart from
        /// every other truck on the road: <paramref name="want"/>, pushed later past any truck arriving too close to it.
        /// </summary>
        public static float Staggered(IReadOnlyList<CrewTruckSaveData> trucks, CrewTruckSaveData self, int bays, float want)
        {
            float a = want;
            if (trucks == null) return a;
            for (int pass = 0; pass < 2 * MaxBays; pass++)
            {
                bool moved = false;
                foreach (var o in trucks)
                {
                    if (o == null || o == self || o.bay >= bays || o.away <= 0f) continue;
                    if (Math.Abs(o.away - a) < ArrivalGap - 1e-4f) { a = o.away + ArrivalGap; moved = true; }
                }
                if (!moved) break;
            }
            return a;
        }

        /// <summary>
        /// Seconds a truck that has just filled waits at its bay before it pulls out: at least <see cref="LeaveGap"/> after the
        /// truck ahead of it pulled out (a queue when several fill together), and never on the pad while a truck driving in
        /// turns there.
        /// </summary>
        public static float LeaveDelay(IReadOnlyList<CrewTruckSaveData> trucks, CrewTruckSaveData self, int bays)
        {
            float d = 0f;
            if (trucks == null) return d;
            for (int pass = 0; pass < 4 * MaxBays; pass++)
            {
                bool moved = false;
                foreach (var o in trucks)
                {
                    if (o == null || o == self || o.bay >= bays || o.away <= 0f) continue;
                    if (o.trip > 0f && o.leave >= 0f)
                    {
                        float start = o.away - (o.trip - o.leave);         // when it pulls (or pulled) out, from now
                        if (d > start - LeaveGap + 1e-4f && d < start + LeaveGap - 1e-4f) { d = start + LeaveGap; moved = true; }
                    }
                    float inFrom = o.away - PadInFrom, inTo = o.away - PadInTo;   // its turn on the pad, from now
                    if (d + PadOutFrom < inTo && d + PadOutTo > inFrom) { d = inTo - PadOutFrom + 1e-3f; moved = true; }
                }
                if (!moved) break;
            }
            return Math.Max(0f, d);
        }

        // ── Spot sale ────────────────────────────────────────────────────────

        /// <summary>
        /// The payday spot sale: every dock item that no waiting truck wants (<paramref name="wanted"/>) sells at
        /// <c>crew_vein_price x money_value</c> a piece, keeping what the sphere still needs (<paramref name="hold"/>). Removes what
        /// it sells from the dock and returns the money. <paramref name="stockItems"/> lists what the dock holds.
        /// </summary>
        public static double SpotSale(CrewConfig c, ICrewStock dock, IEnumerable<string> stockItems, ICollection<string> wanted,
                                      Func<string, int> hold, Func<string, double> moneyValue, out int sold)
        {
            double total = 0d;
            sold = 0;
            if (dock == null || stockItems == null) return 0d;
            foreach (var k in new List<string>(stockItems))
            {
                if (wanted != null && wanted.Contains(k)) continue;
                if (CrewSupply.IsSupplyItem(k)) continue;   // C11c: supplied Ecosystems are for the Dyson Node, never sold
                int n = dock.Count(k) - (hold != null ? Math.Max(0, hold(k)) : 0);
                if (n <= 0) continue;
                total += n * (moneyValue != null ? moneyValue(k) : 0d) * c.VeinPrice;
                dock.Take(k, n);
                sold += n;
            }
            return total;
        }
    }
}
