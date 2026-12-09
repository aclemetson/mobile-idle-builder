using System.Collections.Generic;
using System.Text;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Element counts read from an item's chemical symbol ("C₆H₁₂O₆", "H2O"). Used by the Storage building to
    /// keep a closed loop on an element budget (Chemistry cycles, docs/agents/tasks/feature-chem-cycles.md) and by
    /// the balance tests. Pure and static.
    /// </summary>
    public static class ChemFormula
    {
        /// <summary>
        /// Atom counts per element symbol, or null when <paramref name="symbol"/> is not a formula. Groups in
        /// parentheses or brackets multiply by the count after them, nested too: "Ca(OH)₂" is Ca 1, O 2, H 2 and
        /// "Ca₃(PO₄)₂" is Ca 3, P 2, O 8.
        /// </summary>
        public static Dictionary<string, int> Atoms(string symbol)
        {
            if (string.IsNullOrEmpty(symbol)) return null;
            var sb = new StringBuilder(symbol.Length);
            foreach (char ch in symbol)
                sb.Append(ch >= '₀' && ch <= '₉' ? (char)('0' + (ch - '₀')) : ch);
            string plain = sb.ToString();

            int pos = 0;
            var counts = ParseGroup(plain, ref pos, '\0');
            return counts != null && pos == plain.Length && counts.Count > 0 ? counts : null;
        }

        // Reads elements and groups until `close` (or the end when close is '\0'); null on anything else.
        private static Dictionary<string, int> ParseGroup(string s, ref int pos, char close)
        {
            var counts = new Dictionary<string, int>();
            while (pos < s.Length && s[pos] != close)
            {
                char ch = s[pos];
                Dictionary<string, int> part;
                if (ch == '(' || ch == '[')
                {
                    char end = ch == '(' ? ')' : ']';
                    pos++;
                    part = ParseGroup(s, ref pos, end);
                    if (part == null || part.Count == 0 || pos >= s.Length || s[pos] != end) return null;
                    pos++;
                }
                else if (ch >= 'A' && ch <= 'Z')
                {
                    int start = pos++;
                    if (pos < s.Length && s[pos] >= 'a' && s[pos] <= 'z') pos++;
                    part = new Dictionary<string, int> { [s.Substring(start, pos - start)] = 1 };
                }
                else return null;

                int n = ReadCount(s, ref pos);
                if (n <= 0) return null;
                foreach (var kv in part)
                    counts[kv.Key] = (counts.TryGetValue(kv.Key, out var c) ? c : 0) + kv.Value * n;
            }
            return counts;
        }

        private static int ReadCount(string s, ref int pos)
        {
            int start = pos;
            while (pos < s.Length && s[pos] >= '0' && s[pos] <= '9') pos++;
            return pos == start ? 1 : int.Parse(s.Substring(start, pos - start));
        }

        /// <summary>
        /// Whether an item of this category is counted by its atoms. Physics items (elements, isotopes, nucleons,
        /// particles) change identity by nuclear reactions, so they count as themselves.
        /// </summary>
        public static bool CountsByAtoms(ItemCategory category) => category switch
        {
            ItemCategory.RawResource     => true,
            ItemCategory.Molecule        => true,
            ItemCategory.OrganicCompound => true,
            ItemCategory.Biomolecule     => true,
            _                            => false
        };
    }
}
