using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// P6 (2026-12-02, owner): Chemistry mines run at their worth (scripts/mine_pacing.py): an Extractor takes the
    /// recipe's craft time per item, so it earns value / craft entropy a second as the Item Timeline model prices it.
    /// Also: fields outside the build area are hidden (FieldGenerator.ShowOnly) until Grid Expansion opens them.
    /// </summary>
    [TestFixture]
    public class ChemistryMinePacingTests
    {
        static BuildingSO Building(string id) =>
            AssetDatabase.LoadAssetAtPath<BuildingSO>($"Assets/Data/buildings/{id}.asset");

        static RecipeSO Recipe(string id) =>
            AssetDatabase.LoadAssetAtPath<RecipeSO>($"Assets/Data/recipes/{id}.asset");

        [TestCase("collect_hydrogen_gas", 4f)]
        [TestCase("collect_oxygen_gas", 4f)]
        [TestCase("collect_graphite", 6f)]
        [TestCase("collect_nitrogen_gas", 6f)]
        [TestCase("collect_native_sulfur", 20f)]
        [TestCase("collect_halite", 20f)]
        public void Extractor_TakesTheCraftTimePerItem(string recipe, float seconds)
        {
            var r = Recipe(recipe);
            Assert.IsNotNull(r, recipe);
            Assert.AreEqual(seconds, r.baseCraftTime, 1e-4f, "the model's craft time");
            Assert.AreEqual(1f / seconds, BuildingSO.CollectorRateForLevel(Building("element_harvester"), 1, r), 1e-5f);
        }

        [Test]
        public void HydrogenExtractor_EarnsTheModelsWage()
        {
            // 130 e a unit at 4 s = 32.5 e/s (it was 130 e/s at the old 1 s pace).
            var r = Recipe("collect_hydrogen_gas");
            float perSecond = BuildingSO.CollectorRateForLevel(Building("element_harvester"), 1, r) * r.outputItem.baseSellValue;
            Assert.AreEqual(r.outputItem.baseSellValue / r.baseCraftTime, perSecond, 1e-3f);
        }

        [Test]
        public void Fields_OutsideTheArea_AreHidden_AndCome_BackWhenOpened()
        {
            FieldGenerator.ClearRegistryForTests();
            var inside  = new GameObject("inside").AddComponent<FieldInstance>();
            var outside = new GameObject("outside").AddComponent<FieldInstance>();
            try
            {
                FieldGenerator.RegisterInstanceForTests(new Vector2Int(5, 5), inside);
                FieldGenerator.RegisterInstanceForTests(new Vector2Int(1, 1), outside);

                FieldGenerator.ShowOnly((x, y) => BuildAreaRules.Contains(x, y, 0, 22, 22));
                Assert.IsTrue(inside.gameObject.activeSelf);
                Assert.IsFalse(outside.gameObject.activeSelf, "(1,1) is outside the 14x14 at 3..16");

                FieldGenerator.ShowOnly((x, y) => BuildAreaRules.Contains(x, y, 2, 22, 22));
                Assert.IsTrue(outside.gameObject.activeSelf, "Grid Expansion II opens (1,1)");
            }
            finally
            {
                FieldGenerator.ClearRegistryForTests();
                Object.DestroyImmediate(inside.gameObject);
                Object.DestroyImmediate(outside.gameObject);
            }
        }
    }
}
