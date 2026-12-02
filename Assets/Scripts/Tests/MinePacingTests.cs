using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// P6 (2026-12-02, owner): every field mine runs at its worth (scripts/mine_pacing.py): a collector takes the
    /// recipe's craft time per item, so it earns value / craft entropy a second as the Item Timeline model prices it,
    /// and the Metallurgy / Engineering delivery stages are sized to that pace. Also: fields outside the build area
    /// are hidden (FieldGenerator.ShowOnly) until Grid Expansion opens them.
    /// </summary>
    [TestFixture]
    public class MinePacingTests
    {
        [Test]
        public void EveryMine_RunsAtItsCraftTime()
        {
            int mines = 0;
            foreach (var r in LoadAllRecipes())
            {
                if (r == null || r.validBuildings == null) continue;
                bool onField = false;
                foreach (var b in r.validBuildings)
                    if (b != null && b.placementRule == PlacementRule.MustBeOnField) onField = true;
                if (!onField) continue;
                mines++;
                Assert.AreEqual(r.baseCraftTime, BuildingSO.CollectorSeconds(r), 1e-4f, $"{r.id} mines at its craft time");
            }
            Assert.GreaterOrEqual(mines, 25, "Physics, Chemistry, Biology and Metallurgy mines");
        }

        static RecipeSO[] LoadAllRecipes()
        {
            var guids = AssetDatabase.FindAssets("t:RecipeSO", new[] { "Assets/Data/recipes" });
            var all = new RecipeSO[guids.Length];
            for (int i = 0; i < guids.Length; i++)
                all[i] = AssetDatabase.LoadAssetAtPath<RecipeSO>(AssetDatabase.GUIDToAssetPath(guids[i]));
            return all;
        }

        [TestCase("metal_harvester", "collect_hematite", 60f)]
        [TestCase("organic_harvester", "collect_glucose", 20f)]
        [TestCase("organic_harvester", "collect_atp", 299f)]
        public void OtherWorlds_MinesTakeTheirCraftTime(string building, string recipe, float seconds)
        {
            Assert.AreEqual(1f / seconds, BuildingSO.CollectorRateForLevel(Building(building), 1, Recipe(recipe)), 1e-6f);
        }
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
        public void DeliveryStages_AreSizedForTheModelPace()
        {
            // scripts/mine_pacing.py STAGES: about 3 h of five model-paced mines each (they were sized for 1 s mines).
            var gd = JsonUtility.FromJson<StagesRoot>(System.IO.File.ReadAllText(
                System.IO.Path.Combine(Application.dataPath, "Data/game_data.json")));
            int Qty(string stage, string item)
            {
                foreach (var wt in gd.more_world_tasks)
                    foreach (var st in wt.stages)
                        if (st.id == stage)
                            foreach (var it in st.items)
                                if (it.item == item) return it.quantity;
                Assert.Fail($"{stage}/{item} missing");
                return 0;
            }
            Assert.AreEqual(55, Qty("metal_task_1", "protein"));
            Assert.AreEqual(10, Qty("metal_task_2", "prokaryotic_cell"));
            Assert.AreEqual(1, Qty("metal_task_4", "ecosystem"), "the Biology capstone stays one Ecosystem");
            Assert.AreEqual(130, Qty("eng_task_1", "steel"));
        }

        [System.Serializable] class StagesRoot { public WorldTasks[] more_world_tasks; }
        [System.Serializable] class WorldTasks { public string world; public Stage[] stages; }
        [System.Serializable] class Stage { public string id; public StageItem[] items; }
        [System.Serializable] class StageItem { public string item; public int quantity; }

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
