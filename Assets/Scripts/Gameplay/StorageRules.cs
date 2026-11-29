using System;
using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The Storage building's rules (Chemistry cycles, docs/agents/tasks/feature-chem-cycles.md). Pure, so the live
    /// system, the inspector and the tests agree.
    ///
    /// The loop list (items and counts) becomes a <b>budget</b>: element counts for chemistry items (1 CH4 + 2 O2 =
    /// C1 H4 O4), the item itself for anything without a formula. The loop is kept on that budget, whatever form
    /// the atoms are in as they go round, so a methane that has burned to CO2 + water is not replaced.
    /// <list type="bullet">
    /// <item>An item arriving at Loop in goes straight back out Loop out when the loop is short of all it holds.</item>
    /// <item>Fresh material at Feed in joins only if it is on the loop list (<see cref="RouteFeed"/>).</item>
    /// <item>Otherwise it joins the reserve while the reserve is under one budget's worth.</item>
    /// <item>Otherwise it leaves by Overflow.</item>
    /// <item>While the loop is short, the reserve tops it up: a listed item first, then anything that fits.</item>
    /// </list>
    /// </summary>
    public static class StorageRules
    {
        public const int   MaxTargets     = 4;
        public const int   MaxCount       = 99;
        public const float CensusInterval = 0.5f;
        /// <summary>The census walk stops after this many belt tiles and buildings (a guard, not a design limit).</summary>
        public const int   MaxRegionNodes = 4096;

        public enum Route { Loop, Stock, Overflow }

        /// <summary>An item's budget keys with their counts.</summary>
        public delegate IReadOnlyList<(int key, int n)> KeysOf(int itemId);

        // ── Keys ──────────────────────────────────────────────────────────────

        private static readonly Dictionary<string, int> ElementCodes = new();
        private static readonly List<string>            ElementNames = new();
        private static readonly Dictionary<int, IReadOnlyList<(int, int)>> Cache = new();
        private static int _cacheVersion = -1;

        /// <summary>The (negative) budget key of an element symbol.</summary>
        public static int ElementKey(string symbol)
        {
            if (!ElementCodes.TryGetValue(symbol, out int code))
            {
                ElementNames.Add(symbol);
                code = -ElementNames.Count;
                ElementCodes[symbol] = code;
            }
            return code;
        }

        /// <summary>The element symbol of a key from <see cref="ElementKey"/>, or null for an item key.</summary>
        public static string ElementSymbol(int key) =>
            key < 0 && -key <= ElementNames.Count ? ElementNames[-key - 1] : null;

        /// <summary>Keys for an item: its atoms when it counts by atoms and has a formula, else itself once.</summary>
        public static IReadOnlyList<(int key, int n)> KeysFor(int itemId, string symbol, ItemCategory category)
        {
            var atoms = ChemFormula.CountsByAtoms(category) ? ChemFormula.Atoms(symbol) : null;
            if (atoms == null || atoms.Count == 0) return new[] { (itemId, 1) };
            var keys = new List<(int, int)>(atoms.Count);
            foreach (var kv in atoms) keys.Add((ElementKey(kv.Key), kv.Value));
            return keys;
        }

        /// <summary>The runtime key lookup, from <see cref="ItemDatabase"/>, cached per item.</summary>
        public static IReadOnlyList<(int key, int n)> KeysOfItem(int itemId)
        {
            if (_cacheVersion != ItemDatabase.Version) { Cache.Clear(); _cacheVersion = ItemDatabase.Version; }
            if (Cache.TryGetValue(itemId, out var keys)) return keys;
            var item = ItemDatabase.GetStatic(itemId);
            keys = item != null ? KeysFor(itemId, item.symbol, item.category) : new[] { (itemId, 1) };
            Cache[itemId] = keys;
            return keys;
        }

        // ── Budget arithmetic ─────────────────────────────────────────────────

        /// <summary>Adds <paramref name="times"/> x an item's keys into <paramref name="into"/>.</summary>
        public static void Add(Dictionary<int, int> into, IReadOnlyList<(int key, int n)> keys, int times = 1)
        {
            foreach (var (key, n) in keys)
                into[key] = (into.TryGetValue(key, out var v) ? v : 0) + n * times;
        }

        /// <summary>The budget a loop list asks for.</summary>
        public static Dictionary<int, int> Budget(IReadOnlyList<(int itemId, int count)> targets, KeysOf keysOf)
        {
            var b = new Dictionary<int, int>();
            if (targets == null) return b;
            foreach (var (item, count) in targets)
                if (count > 0) Add(b, keysOf(item), count);
            return b;
        }

        /// <summary>
        /// How far over its list a loop may run (per key): one unit of the listed item that carries the most of that
        /// key. A loop short of carbon but full of hydrogen can then take one methane (C1 H4) from the reserve; the
        /// spare hydrogen leaves by Overflow when it next comes round. Without this the loop stayed short for good.
        /// </summary>
        public static Dictionary<int, int> Tolerance(IReadOnlyList<(int itemId, int count)> targets, KeysOf keysOf)
        {
            var t = new Dictionary<int, int>();
            if (targets == null) return t;
            foreach (var (item, count) in targets)
            {
                if (count <= 0) continue;
                foreach (var (key, n) in keysOf(item))
                    if (!t.TryGetValue(key, out var have) || n > have) t[key] = n;
            }
            return t;
        }

        /// <summary>What the loop may still take before it is over its list: budget + tolerance - held, per key.</summary>
        public static Dictionary<int, int> Headroom(Dictionary<int, int> budget, Dictionary<int, int> tolerance,
                                                    Dictionary<int, int> held)
        {
            var h = new Dictionary<int, int>();
            foreach (var kv in budget)
            {
                int tol  = tolerance != null && tolerance.TryGetValue(kv.Key, out var t) ? t : 0;
                int have = held != null && held.TryGetValue(kv.Key, out var x) ? x : 0;
                if (kv.Value + tol - have > 0) h[kv.Key] = kv.Value + tol - have;
            }
            return h;
        }

        /// <summary>True when the loop holds more than its list allows (budget + tolerance) of any key.</summary>
        public static bool OverList(Dictionary<int, int> budget, Dictionary<int, int> tolerance, Dictionary<int, int> held)
        {
            if (held == null) return false;
            foreach (var kv in held)
            {
                int want = budget.TryGetValue(kv.Key, out var b) ? b : 0;
                int tol  = tolerance != null && tolerance.TryGetValue(kv.Key, out var t) ? t : 0;
                if (kv.Value > want + tol) return true;
            }
            return false;
        }

        /// <summary>What the loop is short of: budget minus held, positive entries only.</summary>
        public static Dictionary<int, int> Shortfall(Dictionary<int, int> budget, Dictionary<int, int> held)
        {
            var d = new Dictionary<int, int>();
            foreach (var kv in budget)
            {
                int have = held != null && held.TryGetValue(kv.Key, out var h) ? h : 0;
                if (kv.Value > have) d[kv.Key] = kv.Value - have;
            }
            return d;
        }

        /// <summary>True when every key of the item fits inside <paramref name="room"/> (nothing overshoots).</summary>
        public static bool Fits(Dictionary<int, int> room, IReadOnlyList<(int key, int n)> keys)
        {
            if (room == null || room.Count == 0 || keys == null || keys.Count == 0) return false;
            foreach (var (key, n) in keys)
                if (!room.TryGetValue(key, out var r) || r < n) return false;
            return true;
        }

        /// <summary>Takes an item's keys out of <paramref name="room"/> (after <see cref="Fits"/>).</summary>
        public static void Take(Dictionary<int, int> room, IReadOnlyList<(int key, int n)> keys)
        {
            foreach (var (key, n) in keys)
            {
                if (!room.TryGetValue(key, out var r)) continue;
                if (r - n <= 0) room.Remove(key); else room[key] = r - n;
            }
        }

        // ── Decisions ─────────────────────────────────────────────────────────

        /// <summary>
        /// Where an item arriving at Loop in goes. <paramref name="shortfall"/> is what the loop lacks and
        /// <paramref name="reserveRoom"/> what the reserve can still hold (budget minus the reserve); both are
        /// reduced by the caller with <see cref="Take"/> when the item is sent there.
        /// </summary>
        public static Route RouteArrival(Dictionary<int, int> shortfall, Dictionary<int, int> reserveRoom,
                                         IReadOnlyList<(int key, int n)> keys)
        {
            if (Fits(shortfall, keys))   return Route.Loop;
            if (Fits(reserveRoom, keys)) return Route.Stock;
            return Route.Overflow;
        }

        /// <summary>
        /// Where an item arriving at Feed in goes. Fresh material joins only in the forms the loop list names: an
        /// unlisted item that happens to fit the element budget (raw H2 for a methane loop) would fill the loop and
        /// the reserve with atoms no step turns back into what the cycle burns, so it leaves by Overflow.
        /// </summary>
        public static Route RouteFeed(bool listed, Dictionary<int, int> shortfall, Dictionary<int, int> reserveRoom,
                                      IReadOnlyList<(int key, int n)> keys) =>
            listed ? RouteArrival(shortfall, reserveRoom, keys) : Route.Overflow;

        /// <summary>
        /// The reserve item to release into a short loop: the first listed item that fits, else the first other
        /// item that fits; -1 when nothing fits (the loop waits for an arrival).
        /// </summary>
        public static int PickTopUp(IReadOnlyList<(int itemId, int qty)> stock, IReadOnlyList<(int itemId, int count)> targets,
                                    Dictionary<int, int> shortfall, KeysOf keysOf, Dictionary<int, int> headroom = null)
        {
            if (stock == null || shortfall == null || shortfall.Count == 0) return -1;
            if (targets != null)
                foreach (var (item, count) in targets)
                    if (count > 0 && Has(stock, item) && Fits(shortfall, keysOf(item))) return item;
            foreach (var (item, qty) in stock)
                if (qty > 0 && Fits(shortfall, keysOf(item))) return item;
            // Nothing fits exactly: a listed item that supplies something the loop lacks may overshoot the rest,
            // as far as the tolerance allows (see Tolerance).
            if (headroom != null && targets != null)
                foreach (var (item, count) in targets)
                    if (count > 0 && Has(stock, item) && Supplies(shortfall, keysOf(item)) && Fits(headroom, keysOf(item)))
                        return item;
            return -1;
        }

        static bool Supplies(Dictionary<int, int> shortfall, IReadOnlyList<(int key, int n)> keys)
        {
            foreach (var (key, _) in keys) if (shortfall.ContainsKey(key)) return true;
            return false;
        }

        private static bool Has(IReadOnlyList<(int itemId, int qty)> stock, int item)
        {
            foreach (var (id, q) in stock) if (id == item && q > 0) return true;
            return false;
        }

        // ── Editing the loop list ─────────────────────────────────────────────

        /// <summary>Sets an item's count (0 removes it); refuses a new row past <see cref="MaxTargets"/>.</summary>
        public static bool SetCount(List<(int itemId, int count)> targets, int itemId, int count)
        {
            count = Math.Max(0, Math.Min(MaxCount, count));
            int i = targets.FindIndex(t => t.itemId == itemId);
            if (count == 0) { if (i >= 0) targets.RemoveAt(i); return true; }
            if (i >= 0) { targets[i] = (itemId, count); return true; }
            if (targets.Count >= MaxTargets) return false;
            targets.Add((itemId, count));
            return true;
        }

        /// <summary>The count listed for an item (0 = not listed).</summary>
        public static int CountOf(IReadOnlyList<(int itemId, int count)> targets, int itemId)
        {
            if (targets != null) foreach (var (id, c) in targets) if (id == itemId) return c;
            return 0;
        }

        // ── Save ──────────────────────────────────────────────────────────────

        /// <summary>Flattens the loop list to [itemId, count, …] for <see cref="BuildingSaveData.storageTargets"/>.</summary>
        public static int[] Flatten(IReadOnlyList<(int itemId, int count)> targets)
        {
            if (targets == null || targets.Count == 0) return null;
            var a = new int[targets.Count * 2];
            for (int i = 0; i < targets.Count; i++) { a[2 * i] = targets[i].itemId; a[2 * i + 1] = targets[i].count; }
            return a;
        }

        /// <summary>Inverse of <see cref="Flatten"/>; drops empty rows and anything past <see cref="MaxTargets"/>.</summary>
        public static List<(int itemId, int count)> Parse(int[] flat)
        {
            var list = new List<(int, int)>();
            if (flat == null) return list;
            for (int i = 0; i + 1 < flat.Length && list.Count < MaxTargets; i += 2)
                if (flat[i + 1] > 0) list.Add((flat[i], Math.Min(MaxCount, flat[i + 1])));
            return list;
        }
    }
}
