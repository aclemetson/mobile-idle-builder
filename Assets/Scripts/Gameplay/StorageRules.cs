using System;
using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The Storage building's rules (Chemistry cycles, docs/agents/tasks/feature-chem-cycles.md). Pure, so the live
    /// system, the inspector and the tests agree.
    ///
    /// A Storage is a 1x1 building placed on a stream (or belt): one input, Overflow straight ahead and Loop out at 90
    /// degrees (flip the building to put it on the other side). Loop out starts a channel that runs past the loop's
    /// buildings and joins the stream again above the Storage, so the loop's material comes back in through the input.
    /// Its setting is a count per <b>key</b>: an element for chemistry items ("H 10, O 5": the loop always holds ten
    /// hydrogen and five oxygen atoms, in water, gas or a building), the item itself for anything without a formula.
    /// <list type="bullet">
    /// <item>An arriving item joins the loop (Loop out) when the loop is still short of every key it carries
    /// (<see cref="Joins"/>). A loop exactly on its setting is short of whatever just came back, so it goes round again.
    /// While the loop's buildings make a complete cycle, only that cycle's items may join (<see cref="CycleAdmits"/>).</item>
    /// <item>Everything else leaves by Overflow.</item>
    /// </list>
    /// </summary>
    public static class StorageRules
    {
        public const int MaxTargets     = 4;
        public const int MaxCount       = 99;
        /// <summary>The census walk stops after this many tiles and buildings (a guard, not a design limit).</summary>
        public const int MaxRegionNodes = 4096;

        /// <summary>Why a Storage's loop is not closed (<see cref="StorageStatus.Broken"/>).</summary>
        public enum Break : byte { None = 0, NoChannel = 1, EndsElsewhere = 2, SplitsOff = 3, NotBack = 4 }

        /// <summary>An item's budget keys with their counts.</summary>
        public delegate IReadOnlyList<(int key, int n)> KeysOf(int itemId);

        // ── Keys ──────────────────────────────────────────────────────────────

        // Element keys are minus the atomic number, so they are stable in saves.
        private static readonly string[] Periodic =
        {
            "H", "He", "Li", "Be", "B", "C", "N", "O", "F", "Ne", "Na", "Mg", "Al", "Si", "P", "S", "Cl", "Ar", "K", "Ca",
            "Sc", "Ti", "V", "Cr", "Mn", "Fe", "Co", "Ni", "Cu", "Zn", "Ga", "Ge", "As", "Se", "Br", "Kr", "Rb", "Sr", "Y",
            "Zr", "Nb", "Mo", "Tc", "Ru", "Rh", "Pd", "Ag", "Cd", "In", "Sn", "Sb", "Te", "I", "Xe", "Cs", "Ba", "La", "Ce",
            "Pr", "Nd", "Pm", "Sm", "Eu", "Gd", "Tb", "Dy", "Ho", "Er", "Tm", "Yb", "Lu", "Hf", "Ta", "W", "Re", "Os", "Ir",
            "Pt", "Au", "Hg", "Tl", "Pb", "Bi", "Po", "At", "Rn", "Fr", "Ra", "Ac", "Th", "Pa", "U", "Np", "Pu", "Am", "Cm",
            "Bk", "Cf", "Es", "Fm", "Md", "No", "Lr", "Rf", "Db", "Sg", "Bh", "Hs", "Mt", "Ds", "Rg", "Cn", "Nh", "Fl",
            "Mc", "Lv", "Ts", "Og",
        };
        private static readonly Dictionary<string, int> ElementCodes = new();
        private static readonly Dictionary<int, IReadOnlyList<(int, int)>> Cache = new();
        private static int _cacheVersion = -1;

        static StorageRules()
        {
            for (int i = 0; i < Periodic.Length; i++) ElementCodes[Periodic[i]] = -(i + 1);
        }

        /// <summary>The (negative) budget key of an element symbol: minus its atomic number.</summary>
        public static int ElementKey(string symbol)
        {
            if (symbol != null && ElementCodes.TryGetValue(symbol, out int code)) return code;
            // Not a real element (a test symbol): give it a code past the table, kept for the session.
            code = -(1000 + ElementCodes.Count);
            ElementCodes[symbol ?? ""] = code;
            return code;
        }

        /// <summary>The element symbol of a key from <see cref="ElementKey"/>, or null for an item key.</summary>
        public static string ElementSymbol(int key)
        {
            if (key >= 0) return null;
            if (-key <= Periodic.Length) return Periodic[-key - 1];
            foreach (var kv in ElementCodes) if (kv.Value == key) return kv.Key;
            return null;
        }

        /// <summary>Keys for an item: its atoms when it counts by atoms and has a formula, else itself once.</summary>
        public static IReadOnlyList<(int key, int n)> KeysFor(int itemId, string symbol, ItemCategory category)
        {
            var atoms = ChemFormula.CountsByAtoms(category) ? ChemFormula.Atoms(symbol) : null;
            if (atoms == null || atoms.Count == 0) return new[] { (itemId, 1) };
            var keys = new List<(int, int)>(atoms.Count);
            foreach (var kv in atoms) keys.Add((ElementKey(kv.Key), kv.Value));
            return keys;
        }

        /// <summary>The runtime key lookup, from <see cref="ItemDatabase"/>, cached per item. A negative id is already
        /// an element key and stands for itself.</summary>
        public static IReadOnlyList<(int key, int n)> KeysOfItem(int itemId)
        {
            if (itemId < 0) return new[] { (itemId, 1) };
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

        /// <summary>
        /// The per-key setting from a list of rows. Rows are keys already (an element key, or an item counted as
        /// itself), or items with a formula, which are expanded into their atoms: that is how a save from before the
        /// per-element setting (rows of items) and a cycle's loop target (items) become a setting.
        /// </summary>
        public static Dictionary<int, int> Budget(IReadOnlyList<(int key, int count)> rows, KeysOf keysOf)
        {
            var b = new Dictionary<int, int>();
            if (rows == null) return b;
            foreach (var (key, count) in rows)
                if (count > 0) Add(b, keysOf(key), count);
            return b;
        }

        /// <summary><see cref="Budget"/> as ordered rows (elements by atomic number, then items), capped at
        /// <see cref="MaxTargets"/> rows and <see cref="MaxCount"/> each.</summary>
        public static List<(int key, int count)> Normalize(IReadOnlyList<(int key, int count)> rows, KeysOf keysOf)
        {
            var b = Budget(rows, keysOf);
            var keys = new List<int>(b.Keys);
            // Elements by atomic number (H before O), then items by id.
            static long Rank(int k) => k < 0 ? -(long)k : 1_000_000L + k;
            keys.Sort((x, y) => Rank(x).CompareTo(Rank(y)));
            var list = new List<(int, int)>();
            foreach (int k in keys)
                if (b[k] > 0 && list.Count < MaxTargets) list.Add((k, Math.Min(MaxCount, b[k])));
            return list;
        }

        /// <summary>What the loop is short of: setting minus held, positive entries only.</summary>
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

        // ── Decisions ─────────────────────────────────────────────────────────

        /// <summary>
        /// Whether an arriving item joins the loop: the loop is still short of every key the item carries. An item
        /// carrying a key the setting does not name (carbon in a water loop) never joins. The loop can then end up
        /// over its setting by at most one item's worth less one of each key (<see cref="Slack"/>).
        /// </summary>
        public static bool Joins(Dictionary<int, int> budget, Dictionary<int, int> held, IReadOnlyList<(int key, int n)> keys)
        {
            if (budget == null || budget.Count == 0 || keys == null || keys.Count == 0) return false;
            foreach (var (key, _) in keys)
            {
                if (!budget.TryGetValue(key, out int want)) return false;
                int have = held != null && held.TryGetValue(key, out var h) ? h : 0;
                if (have >= want) return false;
            }
            return true;
        }

        /// <summary>
        /// Whether a loop running a cycle lets <paramref name="itemId"/> in: only the cycle's own items
        /// (<see cref="Cycles.ItemsOf"/>), so graphite or oxygen from upstream fields can't fill the carbon and
        /// oxygen a Lime Cycle keeps for limestone. A loop with no complete cycle (null) goes by elements alone.
        /// </summary>
        public static bool CycleAdmits(HashSet<int> cycleItems, int itemId) =>
            cycleItems == null || cycleItems.Contains(itemId);

        /// <summary>How far over its setting a loop fed only by <see cref="Joins"/> can be: per key, the most of it
        /// any one item carries, less one. Over that, something on the loop adds material.</summary>
        public static void NoteSlack(Dictionary<int, int> slack, IReadOnlyList<(int key, int n)> keys)
        {
            foreach (var (key, n) in keys)
                if (!slack.TryGetValue(key, out int s) || n - 1 > s) slack[key] = Math.Max(0, n - 1);
        }

        /// <summary>True when the loop holds more of a key than its setting plus slack (or a key it does not name).</summary>
        public static bool OverList(Dictionary<int, int> budget, Dictionary<int, int> slack, Dictionary<int, int> held)
        {
            if (held == null) return false;
            foreach (var kv in held)
            {
                if (kv.Value <= 0) continue;
                int want = budget.TryGetValue(kv.Key, out var b) ? b : 0;
                int tol  = slack != null && slack.TryGetValue(kv.Key, out var t) ? t : 0;
                if (kv.Value > want + tol) return true;
            }
            return false;
        }

        // ── Editing the setting ───────────────────────────────────────────────

        /// <summary>Sets a key's count (0 removes it); refuses a new row past <see cref="MaxTargets"/>.</summary>
        public static bool SetCount(List<(int key, int count)> targets, int key, int count)
        {
            count = Math.Max(0, Math.Min(MaxCount, count));
            int i = targets.FindIndex(t => t.key == key);
            if (count == 0) { if (i >= 0) targets.RemoveAt(i); return true; }
            if (i >= 0) { targets[i] = (key, count); return true; }
            if (targets.Count >= MaxTargets) return false;
            targets.Add((key, count));
            return true;
        }

        /// <summary>The count set for a key (0 = not set).</summary>
        public static int CountOf(IReadOnlyList<(int key, int count)> targets, int key)
        {
            if (targets != null) foreach (var (id, c) in targets) if (id == key) return c;
            return 0;
        }

        /// <summary>Display name of a key: the element symbol, else the item's name.</summary>
        public static string KeyName(int key) =>
            ElementSymbol(key) ?? ItemDatabase.GetStatic(key)?.DisplayName ?? $"#{key}";

        // ── Save ──────────────────────────────────────────────────────────────

        /// <summary>Flattens the setting to [key, count, …] for <see cref="BuildingSaveData.storageTargets"/>.</summary>
        public static int[] Flatten(IReadOnlyList<(int key, int count)> targets)
        {
            if (targets == null || targets.Count == 0) return null;
            var a = new int[targets.Count * 2];
            for (int i = 0; i < targets.Count; i++) { a[2 * i] = targets[i].key; a[2 * i + 1] = targets[i].count; }
            return a;
        }

        /// <summary>Inverse of <see cref="Flatten"/>; drops empty rows. Old saves hold items, which
        /// <see cref="Normalize"/> expands.</summary>
        public static List<(int key, int count)> Parse(int[] flat)
        {
            var list = new List<(int, int)>();
            if (flat == null) return list;
            for (int i = 0; i + 1 < flat.Length && list.Count < MaxTargets * 4; i += 2)
                if (flat[i + 1] > 0) list.Add((flat[i], Math.Min(MaxCount, flat[i + 1])));
            return list;
        }
    }
}
