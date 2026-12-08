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
    }

    /// <summary>A crew building as the job board sees it: a work spot, what it holds and what is already reserved.</summary>
    public sealed class CrewBoardBuilding
    {
        public int  Key;                      // anchor key (x * 10000 + y)
        public int  SpotX, SpotY;             // the work spot cell
        public bool HasSpot = true;           // false: every neighbour is blocked, nothing can be hauled to or from it
        public bool IsDemon;                  // Maxwell's Demon: the surplus sink, never a source or a consumer
        public bool Running;                  // at least one worker of the building's role is posted on it
        public int  OutputCapacity;
        public CrewPriority Priority;         // C4c; the Demon is always Normal whatever this says (see EffectivePriority)
        public CrewPriority EffectivePriority => IsDemon ? CrewPriority.Normal : Priority;
        public readonly List<CrewBoardInput> Inputs = new List<CrewBoardInput>();
        public readonly Dictionary<int, int> Out      = new Dictionary<int, int>();   // item -> quantity in the output buffer
        public readonly Dictionary<int, int> Outgoing = new Dictionary<int, int>();   // reserved to leave (not picked up yet)
        public readonly Dictionary<int, int> Incoming = new Dictionary<int, int>();   // reserved to arrive
    }

    /// <summary>An idle transporter: where it stands (cell) and its level (the cart).</summary>
    public struct CrewBoardWorker
    {
        public int Id;
        public int X, Y;
        public int Level;
    }

    /// <summary>One job the board hands out: worker <see cref="WorkerId"/> carries <see cref="Qty"/> of <see cref="Item"/> from <see cref="Source"/> to <see cref="Dest"/>.</summary>
    public struct CrewHaulPlan
    {
        public int WorkerId;
        public int Source, Dest;     // building anchor keys
        public int Item;
        public int Qty;
        public int Priority;
    }

    /// <summary>
    /// The crew world's job board (C4b; docs/agents/tasks/crew-c4b-transporters.md): pure, no Unity, unit-tested. It mirrors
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
        public const int PrioInput = 3, PrioSurplus = 5;   // EngSim's priority numbers (lab, site, coal and orders come with C5)
        public const int Unreachable = int.MaxValue;

        /// <summary>Items a worker of <paramref name="level"/> carries per trip.</summary>
        public static int Capacity(CrewConfig c, int level) =>
            Math.Max(1, (int)Math.Round(c.CartCapacity * CrewRules.Units(c, level), MidpointRounding.AwayFromZero));

        /// <summary>Manhattan distance between two cells.</summary>
        public static int Manhattan(int ax, int ay, int bx, int by) => Math.Abs(ax - bx) + Math.Abs(ay - by);

        struct Need { public CrewBoardBuilding To; public int Item, Qty, Priority, Order; }

        /// <summary>An open need as the Jobs view lists it: what <see cref="Dest"/> still wants of <see cref="Item"/> and what is already on its way.</summary>
        public struct OpenNeed
        {
            public CrewBoardBuilding Dest;
            public int Item;
            public int Wanted;      // still to be booked (after the incoming reservations)
            public int OnTheWay;    // reserved to arrive
        }

        // Priority rank: High before Normal (Off buildings are filtered out before ranking).
        static int Rank(CrewBoardBuilding b) => b.EffectivePriority == CrewPriority.High ? 0 : 1;

        // The needs of every running consumer that is not Off, sorted by (class, priority High first, the board's order).
        static List<Need> BuildNeeds(IReadOnlyList<CrewBoardBuilding> buildings, CrewConfig cfg, Dictionary<long, int> incoming)
        {
            var needs = new List<Need>();
            int order = 0;
            foreach (var b in buildings)
            {
                if (b.IsDemon || !b.Running || !b.HasSpot || b.EffectivePriority == CrewPriority.Off) continue;
                foreach (var inp in b.Inputs)
                {
                    int qty = Math.Max(cfg.BufferUnits, inp.RecipeQty * 2) - inp.Have - Get(incoming, b.Key, inp.Item);
                    if (qty > 0) needs.Add(new Need { To = b, Item = inp.Item, Qty = qty, Priority = PrioInput, Order = order++ });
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
        public static List<OpenNeed> OpenNeeds(IReadOnlyList<CrewBoardBuilding> buildings, CrewConfig cfg)
        {
            var list = new List<OpenNeed>();
            if (buildings == null) return list;
            var incoming = new Dictionary<long, int>();
            foreach (var b in buildings) foreach (var kv in b.Incoming) Add(incoming, b.Key, kv.Key, kv.Value);
            foreach (var n in BuildNeeds(buildings, cfg, incoming))
                list.Add(new OpenNeed { Dest = n.To, Item = n.Item, Wanted = n.Qty, OnTheWay = Get(incoming, n.To.Key, n.Item) });
            return list;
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
                                              CrewConfig cfg, Func<int, int, int, int, int> dist = null)
        {
            dist ??= Manhattan;
            var plans = new List<CrewHaulPlan>();
            if (buildings == null || idle == null || idle.Count == 0) return plans;

            var outgoing = new Dictionary<long, int>();
            var incoming = new Dictionary<long, int>();
            foreach (var b in buildings)
            {
                foreach (var kv in b.Outgoing) Add(outgoing, b.Key, kv.Key, kv.Value);
                foreach (var kv in b.Incoming) Add(incoming, b.Key, kv.Key, kv.Value);
            }

            // 1. Needs: the inputs of every running consumer.
            var needs = BuildNeeds(buildings, cfg, incoming);

            var pool = new List<CrewBoardWorker>(idle);

            // 2. Match each need with the nearest source, then the nearest transporter to it.
            foreach (var n in needs)
            {
                int left = n.Qty;
                while (left > 0 && pool.Count > 0)
                {
                    var src = NearestSource(buildings, outgoing, n.Item, n.To, dist);
                    if (src == null) break;
                    int wi = NearestWorker(pool, src, dist);
                    if (wi < 0) break;
                    var w = pool[wi];
                    int free = Free(src, outgoing, n.Item);
                    int q = Math.Min(Math.Min(Capacity(cfg, w.Level), left), free);
                    if (q <= 0) break;
                    plans.Add(new CrewHaulPlan { WorkerId = w.Id, Source = src.Key, Dest = n.To.Key, Item = n.Item, Qty = q, Priority = n.Priority });
                    Add(outgoing, src.Key, n.Item, q);
                    Add(incoming, n.To.Key, n.Item, q);
                    pool.RemoveAt(wi);
                    left -= q;
                }
            }

            // 3. Surplus: output nobody asked for goes to the Demon to be sold.
            var origins = new List<CrewBoardBuilding>(buildings);
            origins.Sort((x, y) => Rank(x) != Rank(y) ? Rank(x).CompareTo(Rank(y)) : IndexOf(buildings, x).CompareTo(IndexOf(buildings, y)));   // High first, stable
            foreach (var b in origins)
            {
                if (pool.Count == 0) break;
                if (b.IsDemon || !b.HasSpot || b.Out.Count == 0 || b.EffectivePriority == CrewPriority.Off) continue;
                var items = new List<int>(b.Out.Keys);
                items.Sort();
                foreach (int item in items)
                {
                    if (pool.Count == 0) break;
                    int free = Free(b, outgoing, item);
                    if (free <= 0) continue;
                    int threshold = Math.Max(1, Math.Min(Capacity(cfg, pool[0].Level), b.OutputCapacity / 2));
                    if (free < threshold) continue;
                    var demon = NearestDemon(buildings, b, dist);
                    if (demon == null) continue;
                    int wi = NearestWorker(pool, b, dist);
                    if (wi < 0) continue;
                    var w = pool[wi];
                    int q = Math.Min(Capacity(cfg, w.Level), free);
                    plans.Add(new CrewHaulPlan { WorkerId = w.Id, Source = b.Key, Dest = demon.Key, Item = item, Qty = q, Priority = PrioSurplus });
                    Add(outgoing, b.Key, item, q);
                    Add(incoming, demon.Key, item, q);
                    pool.RemoveAt(wi);
                }
            }
            return plans;
        }

        static int IndexOf(IReadOnlyList<CrewBoardBuilding> list, CrewBoardBuilding b)
        {
            for (int i = 0; i < list.Count; i++) if (ReferenceEquals(list[i], b)) return i;
            return -1;
        }

        static int Free(CrewBoardBuilding b, Dictionary<long, int> outgoing, int item) =>
            (b.Out.TryGetValue(item, out int have) ? have : 0) - Get(outgoing, b.Key, item);

        static CrewBoardBuilding NearestSource(IReadOnlyList<CrewBoardBuilding> buildings, Dictionary<long, int> outgoing, int item,
                                               CrewBoardBuilding to, Func<int, int, int, int, int> dist)
        {
            CrewBoardBuilding best = null;
            int bd = int.MaxValue;
            foreach (var b in buildings)
            {
                if (b == to || b.IsDemon || !b.HasSpot || b.EffectivePriority == CrewPriority.Off) continue;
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
