using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Element counts read from an item's chemical symbol ("C₆H₁₂O₆", "H2O"). Used by the Storage building to
    /// keep a closed loop on an element budget (Chemistry cycles, docs/agents/tasks/feature-chem-cycles.md) and by
    /// the balance tests. Pure and static.
    /// </summary>
    public static class ChemFormula
    {
        private static readonly Regex Whole = new(@"^([A-Z][a-z]?\d*)+$", RegexOptions.Compiled);
        private static readonly Regex Part  = new(@"([A-Z][a-z]?)(\d*)", RegexOptions.Compiled);

        /// <summary>Atom counts per element symbol, or null when <paramref name="symbol"/> is not a plain formula.</summary>
        public static Dictionary<string, int> Atoms(string symbol)
        {
            if (string.IsNullOrEmpty(symbol)) return null;
            var sb = new StringBuilder(symbol.Length);
            foreach (char ch in symbol)
                sb.Append(ch >= '₀' && ch <= '₉' ? (char)('0' + (ch - '₀')) : ch);
            string plain = sb.ToString();
            if (!Whole.IsMatch(plain)) return null;

            var counts = new Dictionary<string, int>();
            foreach (Match m in Part.Matches(plain))
            {
                int n = m.Groups[2].Value.Length > 0 ? int.Parse(m.Groups[2].Value) : 1;
                counts[m.Groups[1].Value] = (counts.TryGetValue(m.Groups[1].Value, out var c) ? c : 0) + n;
            }
            return counts;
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
