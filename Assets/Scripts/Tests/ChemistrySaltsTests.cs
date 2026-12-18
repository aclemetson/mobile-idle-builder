using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Uses for the mined salts (docs/agents/tasks/feature-chem-acids-bases.md, scripts/chemistry_salts.py): the Lime
    /// Cycle, the acid + base recipes and bone mineral in the Path to Biology. The generic cycle checks (closes,
    /// 1.5x on the loop) live in <see cref="ChemistryCycleTests"/> and cover the Lime Cycle too.
    /// </summary>
    [TestFixture]
    public class ChemistrySaltsTests
    {
        static readonly string[] AcidBase = { "salt_cake", "limestone_fizz", "gypsum", "bone_mineral", "saltpeter", "sal_ammoniac" };

        Dictionary<string, RecipeSO> _recipes;

        [OneTimeSetUp]
        public void Load()
        {
            _recipes = Resources.Load<RecipeDatabaseSO>("RecipeDatabase")?.allRecipes?.Where(r => r != null)
                                .ToDictionary(r => r.id);
            Assert.IsNotNull(_recipes, "RecipeDatabase missing: run Import Game Data");
        }

        static float Value(ItemSO item, int qty) => item.baseSellValue * qty;

        static float Gain(RecipeSO r) =>
            Value(r.outputItem, Mathf.Max(1, r.outputQuantity))
            + (r.byproducts ?? new RecipeIngredient[0]).Sum(b => Value(b.item, b.quantity))
            - r.inputs.Sum(i => Value(i.item, i.quantity));

        [Test]
        public void EveryMinedSalt_IsAnIngredientSomewhere()
        {
            foreach (var salt in new[] { "halite", "sylvite", "limestone" })
                Assert.IsTrue(_recipes.Values.Any(r => r.inputs.Any(i => i.item != null && i.item.id == salt)),
                    $"{salt} is mined but nothing uses it");
        }

        [Test]
        public void LimeCycle_IsAClosedThreeStepLoop()
        {
            var cycle = Resources.Load<CycleDatabaseSO>("CycleDatabase")?.cycles?.SingleOrDefault(c => c.id == "lime_cycle");
            Assert.IsNotNull(cycle, "lime_cycle missing: run Import Game Data");
            CollectionAssert.AreEqual(new[] { "calcination", "slaking", "carbonation" }, cycle.steps.Select(s => s.recipe).ToArray());
            Assert.AreEqual("lime_cycle", cycle.research);
        }

        /// <summary>Each acid + base recipe earns: its products are worth more than what goes in.</summary>
        [Test]
        public void EveryAcidBaseRecipe_Gains_AndBalances()
        {
            foreach (var id in AcidBase)
            {
                Assert.IsTrue(_recipes.TryGetValue(id, out var r), $"{id} missing: run Import Game Data");
                Assert.Greater(Gain(r), 0f, $"{id} loses value");
                Assert.AreEqual("compound_synthesizer", r.validBuildings.Single().id, $"{id} is made in the Compound Synthesizer");

                var net = new Dictionary<string, int>();
                void Add(ItemSO item, int n)
                {
                    var atoms = ChemFormula.Atoms(item.symbol);
                    Assert.IsNotNull(atoms, $"{item.id} has no formula ('{item.symbol}')");
                    foreach (var kv in atoms) net[kv.Key] = (net.TryGetValue(kv.Key, out var v) ? v : 0) + kv.Value * n;
                }
                foreach (var i in r.inputs) Add(i.item, -i.quantity);
                Add(r.outputItem, Mathf.Max(1, r.outputQuantity));
                foreach (var b in r.byproducts ?? new RecipeIngredient[0]) Add(b.item, b.quantity);
                foreach (var kv in net) Assert.AreEqual(0, kv.Value, $"{id}: {kv.Key} does not balance");
            }
        }

        /// <summary>Sink limestone &lt; burn it to quicklime and sink that &lt; one trip round the Lime Cycle.</summary>
        [Test]
        public void LimeOrder_SinkLessThanKilnLessThanTheCycle()
        {
            var kiln = _recipes["calcination"];
            float sink = Value(kiln.inputs.Single().item, 1);
            float kilnThenSink = Gain(kiln) + sink + kiln.heat;
            float trip = new[] { "calcination", "slaking", "carbonation" }.Sum(id => _recipes[id].loopEntropy);
            Assert.Less(sink, kilnThenSink);
            Assert.Less(kilnThenSink, trip);
        }

        [Test]
        public void PathToBiology_StageThree_NeedsNoLateSalts()
        {
            WorldTasks.All = null;   // the imported sets
            var tasks = WorldTasks.For("world_biology");
            Assert.IsNotNull(tasks, "Resources/WorldTaskSets has Biology's tasks: run Import Game Data");
            var stage = tasks.stages.Single(s => s.id == "bio_task_3");
            // Acids and Bases is priced to run beside Engineering since 2026-12-17, so Biology can't wait for it.
            CollectionAssert.AreEqual(new[] { "glycine", "glucose", "adenine" }, stage.items.Select(i => i.id).ToArray());
        }
    }
}
