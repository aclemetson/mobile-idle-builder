using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Owner 2026-12-10: the Recipes panel in the Engineering world. Chain tabs instead of Physics' families, worth in $, mined ores listed
    /// (a base vein's always), and the tabs beside the cards like the Builder's.
    /// </summary>
    public class CrewRecipeMenuTests
    {
        [TestCase(0, ItemCategory.RawResource, CrewRecipeMenu.Ores)]
        [TestCase(0, ItemCategory.Molecule, CrewRecipeMenu.Ores)]          // silica is mined
        [TestCase(1, ItemCategory.Molecule, CrewRecipeMenu.Refined)]       // iron oxide
        [TestCase(1, ItemCategory.Alloy, CrewRecipeMenu.Refined)]          // alumina
        [TestCase(2, ItemCategory.Alloy, CrewRecipeMenu.Materials)]        // pig iron
        [TestCase(3, ItemCategory.Alloy, CrewRecipeMenu.Materials)]        // steel
        [TestCase(3, ItemCategory.Component, CrewRecipeMenu.Parts)]        // circuit board
        [TestCase(7, ItemCategory.Component, CrewRecipeMenu.Parts)]        // Dyson Node
        public void Tabs_FollowTheChain(int depth, ItemCategory category, string tab) =>
            Assert.AreEqual(tab, CrewRecipeMenu.TabOf(depth, category));

        [Test]
        public void Tabs_NoMolecules()
        {
            foreach (var tab in CrewRecipeMenu.Tabs) Assert.AreNotEqual("Molecules", CrewRecipeMenu.TabLabel(tab));
            Assert.AreEqual("Ores", CrewRecipeMenu.TabLabel(CrewRecipeMenu.Ores));
            Assert.AreEqual("Parts", CrewRecipeMenu.TabLabel(CrewRecipeMenu.Parts));
        }

        [Test]
        public void Ores_ABaseVeinsOreAlwaysShows()
        {
            Assert.IsTrue(CrewRecipeMenu.OreShows(harvestResearched: false, onABaseVein: true), "hematite, coal, silica can be tapped");
            Assert.IsTrue(CrewRecipeMenu.OreShows(true, false), "bauxite after Base Metals");
            Assert.IsFalse(CrewRecipeMenu.OreShows(false, false));
        }

        [Test]
        public void Worth_IsInDollars()
        {
            Assert.AreEqual("Worth $209.30 each", CrewRecipeMenu.WorthText(209.3));
            StringAssert.StartsWith("Worth $", CrewRecipeMenu.WorthText(661272.8));
        }

        [Test]
        public void Mined_SaysByWhatOrToTap()
        {
            Assert.AreEqual("Mined by a Metal Harvester", CrewRecipeMenu.MinedText(true, "Metal Harvester"));
            Assert.AreEqual("Tap its vein on the map", CrewRecipeMenu.MinedText(false, "Metal Harvester"));
            Assert.AreEqual("Place a Roaster to make this", CrewRecipeMenu.PlaceToMake("Roaster"));
        }

        [Test]
        public void Tabs_DoNotClashWithPhysics()
        {
            foreach (var tab in CrewRecipeMenu.Tabs) CollectionAssert.DoesNotContain(RecipeMenu.Tabs, tab);
        }
    }
}
