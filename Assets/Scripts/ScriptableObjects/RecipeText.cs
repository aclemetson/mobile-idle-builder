using System.Collections.Generic;
using System.Text;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Text shown under a recipe's name in the building picker (#336). Pure functions so EditMode tests
    /// need no assets. Recipes are named after their product; the second line is its ingredients in short
    /// form ("3He", "2H₂ + O₂") and, when several recipes make the same product, where and how it is made.
    /// </summary>
    public static class RecipeText
    {
        /// <summary>Longest symbol used in place of a name; longer ones (ATP's formula) read worse than the name.</summary>
        public const int MaxSymbolLength = 6;

        /// <summary>
        /// One ingredient in short form: the item's symbol when it is short and no longer than the name, else the
        /// name. A quantity above one goes in front, touching a symbol like a chemical coefficient ("3He", "2H₂")
        /// and spaced from a name or an isotope ("2 Glucose", "2 H-2").
        /// </summary>
        public static string Term(string symbol, string name, int quantity) =>
            Term(symbol, name, quantity, MaxSymbolLength, preferSymbol: false);

        /// <summary>Longest formula a Chemistry line writes out ("C₁₆H₃₂O₂"); a longer one reads worse than the name.</summary>
        public const int MaxFormulaLength = 10;

        /// <summary>
        /// One term the way a chemist writes it: the item's formula whenever it has one up to
        /// <see cref="MaxFormulaLength"/> ("CH₄N₂O", not "Urea"), else its name. Quantities as in <see cref="Term(string, string, int)"/>.
        /// </summary>
        public static string FormulaTerm(string symbol, string name, int quantity) =>
            Term(symbol, name, quantity, MaxFormulaLength, preferSymbol: true);

        static string Term(string symbol, string name, int quantity, int maxSymbol, bool preferSymbol)
        {
            name ??= "";
            // "Palmitic Acid (fatty acid)" -> "Palmitic Acid": the note in brackets is for the codex, not a recipe line.
            int bracket = name.IndexOf(" (", System.StringComparison.Ordinal);
            if (bracket > 0) name = name.Substring(0, bracket);
            bool useSymbol = !string.IsNullOrEmpty(symbol) && symbol.Length <= maxSymbol
                             && (preferSymbol || name.Length == 0 || symbol.Length <= name.Length);
            string label = useSymbol ? symbol : name;
            if (quantity <= 1) return label;
            bool tight = useSymbol && label.Length > 0 && char.IsLetter(label[0])
                         && label.IndexOf('-') < 0 && label.IndexOf(' ') < 0;
            return tight ? $"{quantity}{label}" : $"{quantity} {label}";
        }

        /// <summary>Terms joined as a sum: "2H₂ + O₂". Empty when there are none.</summary>
        public static string Formula(IList<string> terms)
        {
            if (terms == null || terms.Count == 0) return "";
            var parts = new List<string>(terms.Count);
            foreach (var t in terms) if (!string.IsNullOrEmpty(t)) parts.Add(t);
            return string.Join(" + ", parts);
        }

        /// <summary>
        /// "Building · 3He", "Building · label (4H)", "Building" when there are no inputs,
        /// each optionally followed by " → + Kr + 3n⁰" for co-products that land in the building.
        /// </summary>
        public static string MethodLine(string buildingName, string methodLabel, string inputs, string coProducts)
        {
            var sb = new StringBuilder();
            sb.Append(buildingName ?? "");
            inputs ??= "";

            if (!string.IsNullOrEmpty(methodLabel))
            {
                sb.Append(" · ").Append(methodLabel);
                if (inputs.Length > 0) sb.Append(" (").Append(inputs).Append(')');
            }
            else if (inputs.Length > 0)
            {
                sb.Append(" · ").Append(inputs);
            }

            if (!string.IsNullOrEmpty(coProducts)) sb.Append(" → + ").Append(coProducts);
            return sb.ToString();
        }

        /// <summary>A recipe's ingredients in short form ("3He"); empty when it takes none.</summary>
        public static string InputsFormula(RecipeSO recipe)
        {
            if (recipe?.inputs == null) return "";
            var terms = new List<string>();
            foreach (var i in recipe.inputs)
                if (i.item != null && i.quantity > 0) terms.Add(Term(i.item.symbol, i.item.DisplayName ?? i.item.name, i.quantity));
            return Formula(terms);
        }

        /// <summary>A reaction: "CO₂ + 2NH₃ → CH₄N₂O + H₂O". Either side alone when the other is empty.</summary>
        public static string Equation(string inputs, string products)
        {
            inputs ??= "";
            products ??= "";
            if (inputs.Length == 0) return products;
            if (products.Length == 0) return inputs;
            return $"{inputs} → {products}";
        }

        /// <summary>
        /// A recipe as a chemical equation in formulas (<see cref="FormulaTerm"/>): its inputs, then its product and the
        /// byproducts that land in the building ("CO₂ + 2NH₃ → CH₄N₂O + H₂O"). Byproducts that escape as entropy are left out.
        /// </summary>
        public static string ChemEquation(RecipeSO recipe)
        {
            if (recipe == null) return "";
            var ins = new List<string>();
            if (recipe.inputs != null)
                foreach (var i in recipe.inputs)
                    if (i.item != null && i.quantity > 0) ins.Add(FormulaTerm(i.item.symbol, i.item.DisplayName ?? i.item.name, i.quantity));

            return Equation(Formula(ins), ProductsFormula(recipe));
        }

        /// <summary>
        /// The right side of <see cref="ChemEquation"/> after an arrow ("→ CH₄N₂O + H₂O"): the line under the building
        /// picker's ingredient table in Chemistry. Empty when the recipe makes nothing.
        /// </summary>
        public static string ChemProducts(RecipeSO recipe)
        {
            string products = recipe == null ? "" : ProductsFormula(recipe);
            return products.Length == 0 ? "" : "→ " + products;
        }

        static string ProductsFormula(RecipeSO recipe)
        {
            var outs = new List<string>();
            if (recipe.outputItem != null)
                outs.Add(FormulaTerm(recipe.outputItem.symbol, recipe.outputItem.DisplayName ?? recipe.outputItem.name,
                                     recipe.outputQuantity > 0 ? recipe.outputQuantity : 1));
            if (recipe.byproducts != null)
                foreach (var b in recipe.byproducts)
                    if (b.item != null && b.quantity > 0 && !b.item.escapesAsEntropy)
                        outs.Add(FormulaTerm(b.item.symbol, b.item.DisplayName ?? b.item.name, b.quantity));
            return Formula(outs);
        }

        /// <summary>Method line for a recipe asset: first valid building, its inputs, and non-escaping byproducts.</summary>
        public static string MethodLine(RecipeSO recipe) => MethodLine(recipe, withInputs: true);

        /// <summary>
        /// <see cref="MethodLine(RecipeSO)"/>, leaving the inputs out when <paramref name="withInputs"/> is false
        /// (the building picker lists them in its ingredient table).
        /// </summary>
        public static string MethodLine(RecipeSO recipe, bool withInputs)
        {
            if (recipe == null) return "";

            string building = "";
            if (recipe.validBuildings != null && recipe.validBuildings.Length > 0 && recipe.validBuildings[0] != null)
                building = recipe.validBuildings[0].DisplayName ?? recipe.validBuildings[0].name;

            // Byproducts that escape as entropy never reach the building, so they stay off the line.
            var co = new List<string>();
            if (recipe.byproducts != null)
                foreach (var b in recipe.byproducts)
                    if (b.item != null && b.quantity > 0 && !b.item.escapesAsEntropy)
                        co.Add(Term(b.item.symbol, b.item.DisplayName ?? b.item.name, b.quantity));

            return MethodLine(building, recipe.MethodLabel, withInputs ? InputsFormula(recipe) : "", Formula(co));
        }
    }
}
