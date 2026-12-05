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
        public void NullRecipe_IsEmpty()
        {
            Assert.AreEqual("", RecipeText.MethodLine((RecipeSO)null));
            Assert.AreEqual("", RecipeText.InputsFormula(null));
        }
    }
}
