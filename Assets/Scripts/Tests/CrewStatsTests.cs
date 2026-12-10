using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    /// <summary>Owner 2026-12-10: the Engineering tab of the Statistics panel is in $, from the crew world's money.</summary>
    [TestFixture]
    public class CrewStatsTests
    {
        [Test]
        public void TheCrewTabsIncome_ReadsInDollars_SignedAndWithCents()
        {
            Assert.AreEqual("$2.40 /s", StatsSubController.MoneyIncomeText(2.4));
            Assert.AreEqual("-$0.85 /s", StatsSubController.MoneyIncomeText(-0.85), "wages above earnings");
            Assert.AreEqual("$0.00 /s", StatsSubController.MoneyIncomeText(double.NaN));
            StringAssert.StartsWith("$", StatsSubController.MoneyIncomeText(12_500));
            StringAssert.DoesNotContain("◈", StatsSubController.MoneyIncomeText(12_500));
        }

        [Test]
        public void TheCoalPlant_TakesTheFullInspector_SoOperatorsCanBePosted()
        {
            var plant = UnityEngine.ScriptableObject.CreateInstance<BuildingSO>();
            plant.isPowerSource = true; plant.world = WorldGate.Engineering;
            var generator = UnityEngine.ScriptableObject.CreateInstance<BuildingSO>();
            generator.isPowerSource = true; generator.world = "world_physics";
            try
            {
                Assert.IsFalse(HUDBuildingInspectorSubController.UsesPowerCard(plant), "the crew section (slots, hire, assign) must show");
                Assert.IsTrue(HUDBuildingInspectorSubController.UsesPowerCard(generator), "other worlds keep the compact card");
                Assert.IsFalse(HUDBuildingInspectorSubController.UsesPowerCard(null));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(plant);
                UnityEngine.Object.DestroyImmediate(generator);
            }
        }

        [Test]
        public void TheCrewWorldsLayoutRate_IsItsSavedMoneyPerSecond_NotEntropy()
        {
            var save = new SaveData();
            save.currentRun.activeWorldIndex = 3;
            save.idleSnapshot = new IdleCollectionSnapshot { moneyPerSecond = 4.5 };
            Assert.AreEqual(4.5, WorldStats.LayoutMoneyRate(save, null, null, 3), 1e-9);
            Assert.AreEqual(0d, WorldStats.LayoutMoneyRate(save, null, null, 1), "another world's tab");
            Assert.AreEqual(0d, WorldStats.LayoutRate(save, null, null, 3), "the crew world pays no entropy");
        }
    }
}
