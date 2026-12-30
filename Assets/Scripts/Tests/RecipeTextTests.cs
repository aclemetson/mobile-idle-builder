using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    public class RecipeTextTests
    {
        [Test]
        public void Term_ShortSymbol_TakesTheQuantityLikeACoefficient()
        {
            Assert.AreEqual("3He", RecipeText.Term("He", "Helium-4", 3));
            Assert.AreEqual("2H₂", RecipeText.Term("H₂", "Hydrogen Gas", 2));
            Assert.AreEqual("O₂", RecipeText.Term("O₂", "Oxygen Gas", 1), "one is left out");
            Assert.AreEqual("p⁺", RecipeText.Term("p⁺", "Proton", 1));
        }

        [Test]
        public void Term_IsotopeSymbol_IsSpacedFromItsQuantity()
        {
            Assert.AreEqual("2 H-2", RecipeText.Term("H-2", "Deuterium", 2));
        }

        [Test]
        public void Term_LongOrMissingSymbol_FallsBackToTheName()
        {
            Assert.AreEqual("ATP", RecipeText.Term("C₁₀H₁₆N₅O₁₃P₃", "ATP", 1), "a formula longer than the name");
            Assert.AreEqual("2 Glucose", RecipeText.Term("C₆H₁₂O₆", "Glucose", 2), "over the symbol length limit");
            Assert.AreEqual("Urea", RecipeText.Term("CH₄N₂O", "Urea", 1), "the name is shorter");
            Assert.AreEqual("4 Hydrogen", RecipeText.Term(null, "Hydrogen", 4));
            Assert.AreEqual("Carb", RecipeText.Term("Carb", "Carbohydrate", 1));
            Assert.AreEqual("2 Palmitic Acid", RecipeText.Term("C₁₆H₃₂O₂", "Palmitic Acid (fatty acid)", 2), "the note in brackets is dropped");
        }

        [Test]
        public void Formula_JoinsTermsAsASum()
        {
            Assert.AreEqual("2H₂ + O₂", RecipeText.Formula(new[] { "2H₂", "O₂" }));
            Assert.AreEqual("", RecipeText.Formula(new string[0]));
            Assert.AreEqual("", RecipeText.Formula(null));
        }

        [Test]
        public void MethodLine_WithInputs_ListsBuildingAndInputs()
        {
            Assert.AreEqual("Atomic Assembler · p⁺ + n⁰ + e⁻",
                RecipeText.MethodLine("Atomic Assembler", "", "p⁺ + n⁰ + e⁻", ""));
        }

        [Test]
        public void MethodLine_WithMethodLabel_PutsInputsInBrackets()
        {
            Assert.AreEqual("Fusion Reactor · p-p chain (4H)", RecipeText.MethodLine("Fusion Reactor", "p-p chain", "4H", ""));
        }

        [Test]
        public void MethodLine_WithCoProducts_AppendsThem()
        {
            Assert.AreEqual("Fission Reactor · U-235 → + Kr + 3n⁰",
                RecipeText.MethodLine("Fission Reactor", "", "U-235", "Kr + 3n⁰"));
        }

        [Test]
        public void MethodLine_NoInputs_IsJustTheBuilding()
        {
            Assert.AreEqual("Nucleon Harvester", RecipeText.MethodLine("Nucleon Harvester", "", "", ""));
            Assert.AreEqual("Nucleon Harvester", RecipeText.MethodLine("Nucleon Harvester", null, null, null));
        }

        [Test]
        public void InspectorSubtitle_ShowsProductThenIngredients()
        {
            Assert.AreEqual("Worm → 2Org", HUDBuildingInspectorSubController.SubtitleText(new[] { "Worm" }, "2Org"));
            Assert.AreEqual("Proton", HUDBuildingInspectorSubController.SubtitleText(new[] { "Proton" }, ""), "a harvester takes nothing");
        }

        [Test]
        public void FormulaTerm_PrefersTheFormulaOverAShorterName()
        {
            Assert.AreEqual("CH₄N₂O", RecipeText.FormulaTerm("CH₄N₂O", "Urea", 1), "Chemistry writes the formula");
            Assert.AreEqual("2NH₃", RecipeText.FormulaTerm("NH₃", "Ammonia", 2));
            Assert.AreEqual("C₁₆H₃₂O₂", RecipeText.FormulaTerm("C₁₆H₃₂O₂", "Palmitic Acid (fatty acid)", 1));
            Assert.AreEqual("ATP", RecipeText.FormulaTerm("C₁₀H₁₆N₅O₁₃P₃", "ATP", 1), "past the length limit the name reads better");
            Assert.AreEqual("Water", RecipeText.FormulaTerm(null, "Water", 1));
        }

        [Test]
        public void Equation_PutsInputsBeforeTheArrow()
        {
            Assert.AreEqual("CO₂ + 2NH₃ → CH₄N₂O + H₂O", RecipeText.Equation("CO₂ + 2NH₃", "CH₄N₂O + H₂O"));
            Assert.AreEqual("H₂O", RecipeText.Equation("", "H₂O"), "a harvester takes nothing");
            Assert.AreEqual("", RecipeText.Equation(null, null));
        }

        [Test]
        public void ChemEquation_WritesTheWholeReaction()
        {
            var co2   = Item("CO₂", "Carbon Dioxide");
            var nh3   = Item("NH₃", "Ammonia");
            var urea  = Item("CH₄N₂O", "Urea");
            var water = Item("H₂O", "Water");
            var heat  = Item("γ", "Photon");
            heat.escapesAsEntropy = true;
            var r = UnityEngine.ScriptableObject.CreateInstance<RecipeSO>();
            try
            {
                r.inputs         = new[] { new RecipeIngredient { item = co2, quantity = 1 }, new RecipeIngredient { item = nh3, quantity = 2 } };
                r.outputItem     = urea;
                r.outputQuantity = 1;
                r.byproducts     = new[] { new RecipeIngredient { item = water, quantity = 1 }, new RecipeIngredient { item = heat, quantity = 1 } };
                Assert.AreEqual("CO₂ + 2NH₃ → CH₄N₂O + H₂O", RecipeText.ChemEquation(r), "an escaping byproduct is left out");
                Assert.AreEqual("→ CH₄N₂O + H₂O", RecipeText.ChemProducts(r), "the picker's line under the ingredient table");
            }
            finally
            {
                foreach (var o in new UnityEngine.Object[] { r, co2, nh3, urea, water, heat }) UnityEngine.Object.DestroyImmediate(o);
            }
        }

        [Test]
        public void MethodLine_WithoutInputs_KeepsTheBuildingAndCoProducts()
        {
            var u235 = Item("U-235", "Uranium-235");
            var kr   = Item("Kr", "Krypton");
            var b    = UnityEngine.ScriptableObject.CreateInstance<BuildingSO>();
            b.name   = "Fission Reactor";
            var r    = UnityEngine.ScriptableObject.CreateInstance<RecipeSO>();
            try
            {
                r.inputs         = new[] { new RecipeIngredient { item = u235, quantity = 1 } };
                r.byproducts     = new[] { new RecipeIngredient { item = kr, quantity = 1 } };
                r.validBuildings = new[] { b };
                string building  = b.DisplayName ?? b.name;
                Assert.AreEqual(building + " · U-235 → + Kr", RecipeText.MethodLine(r));
                Assert.AreEqual(building + " → + Kr", RecipeText.MethodLine(r, withInputs: false),
                    "the picker lists the inputs in its table, so the method line leaves them out");
            }
            finally
            {
                foreach (var o in new UnityEngine.Object[] { r, b, u235, kr }) UnityEngine.Object.DestroyImmediate(o);
            }
        }

        static ItemSO Item(string symbol, string name)
        {
            var i = UnityEngine.ScriptableObject.CreateInstance<ItemSO>();
            i.symbol = symbol;
            i.name   = name;
            return i;
        }

        [Test]
        public void NullRecipe_IsEmpty()
        {
            Assert.AreEqual("", RecipeText.MethodLine((RecipeSO)null));
            Assert.AreEqual("", RecipeText.InputsFormula(null));
            Assert.AreEqual("", RecipeText.ChemEquation(null));
            Assert.AreEqual("", RecipeText.ChemProducts(null));
            Assert.AreEqual("", RecipeText.MethodLine(null, withInputs: false));
        }
    }
}
