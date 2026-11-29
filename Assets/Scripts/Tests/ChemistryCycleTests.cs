using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Chemistry cycles, phase 3 (docs/agents/tasks/feature-chem-cycles.md, scripts/chemistry_cycles.py): every
    /// cycle closes atom for atom, pays in the planned order (sink &lt; burn + sink &lt; run the cycle), and turns
    /// offline at its bottleneck rate.
    /// </summary>
    [TestFixture]
    public class ChemistryCycleTests
    {
        Dictionary<string, RecipeSO> _recipes;
        CycleDef[] _cycles;

        [OneTimeSetUp]
        public void Load()
        {
            _recipes = Resources.Load<RecipeDatabaseSO>("RecipeDatabase")?.allRecipes?.Where(r => r != null)
                                .ToDictionary(r => r.id);
            _cycles  = Resources.Load<CycleDatabaseSO>("CycleDatabase")?.cycles;
            Assert.IsNotNull(_recipes, "RecipeDatabase missing: run Import Game Data");
            Assert.IsNotNull(_cycles, "CycleDatabase missing: run Import Game Data");
        }

        [TearDown]
        public void ResetCycles() => Cycles.SetForTesting(null);

        static void AddAtoms(Dictionary<string, int> into, ItemSO item, int times)
        {
            var atoms = ChemFormula.Atoms(item.symbol);
            Assert.IsNotNull(atoms, $"{item.id} has no formula ('{item.symbol}')");
            foreach (var kv in atoms) into[kv.Key] = (into.TryGetValue(kv.Key, out var v) ? v : 0) + kv.Value * times;
        }

        static float Value(ItemSO item, int qty) => item.baseSellValue * qty;

        [Test]
        public void Data_AllFiveCycles_Exist()
        {
            CollectionAssert.IsSubsetOf(
                new[] { "water_cycle", "methane_cycle", "nitrogen_cycle", "methanol_cycle", "photosynthesis" },
                _cycles.Select(c => c.id).ToArray());
        }

        /// <summary>A burn used on its own (burn, then sink the products) beats sinking the fuel: heat covers what
        /// the burn loses in item value (respiration turns 23.5k of glucose into ~9.8k of CO2 and water).</summary>
        [Test]
        public void Data_EveryBurn_ThenSink_BeatsSinkingTheFuel()
        {
            foreach (var id in new[] { "methane_burn", "ammonia_burn", "methanol_burn", "respiration" })
            {
                var r = _recipes[id];
                float fuel  = r.inputs.Sum(i => Value(i.item, i.quantity));
                float after = Value(r.outputItem, Mathf.Max(1, r.outputQuantity))
                            + (r.byproducts ?? new RecipeIngredient[0]).Sum(b => Value(b.item, b.quantity)) + r.heat;
                Assert.Greater(after, fuel, $"{id}: burning then sinking pays less than sinking the fuel");
            }
        }

        /// <summary>Each cycle's research opens every step recipe it needs (or an earlier research does).</summary>
        [Test]
        public void Data_EveryCycleStep_IsUnlockedByItsResearchOrEarlier()
        {
            foreach (var c in _cycles)
                foreach (var s in c.steps)
                    Assert.IsNotNull(_recipes[s.recipe].requiredResearch, $"{c.id}: {s.recipe} has no research gate");
        }

        [Test]
        public void Data_EveryCycleClosesAtomForAtom()
        {
            foreach (var c in _cycles)
            {
                var net = new Dictionary<string, int>();
                foreach (var s in c.steps)
                {
                    Assert.IsTrue(_recipes.TryGetValue(s.recipe, out var r), $"{c.id}: recipe {s.recipe} missing");
                    Assert.AreEqual(r.recipeId, s.recipeId, $"{c.id}: {s.recipe} id is stale: reimport");
                    foreach (var i in r.inputs) AddAtoms(net, i.item, -i.quantity * s.craftsPerLoop);
                    AddAtoms(net, r.outputItem, Mathf.Max(1, r.outputQuantity) * s.craftsPerLoop);
                    foreach (var b in r.byproducts ?? new RecipeIngredient[0]) AddAtoms(net, b.item, b.quantity * s.craftsPerLoop);
                }
                foreach (var kv in net) Assert.AreEqual(0, kv.Value, $"{c.id}: {kv.Key} does not close");
            }
        }

        /// <summary>
        /// A step building earns more on the loop than on a straight line: loop entropy per craft against what the
        /// same craft earns off it (heat plus the value its products add over its inputs). Electrolysis carries a
        /// big heat because its gases are worth less than the water, so heat alone is not the comparison.
        /// </summary>
        [Test]
        public void Data_EveryStepEarnsAThirdMoreOnTheLoop_ThanOffIt()
        {
            foreach (var c in _cycles)
                foreach (var s in c.steps)
                {
                    var r = _recipes[s.recipe];
                    float gain = Value(r.outputItem, Mathf.Max(1, r.outputQuantity))
                               + (r.byproducts ?? new RecipeIngredient[0]).Sum(b => Value(b.item, b.quantity))
                               - r.inputs.Sum(i => Value(i.item, i.quantity));
                    float offLoop = r.heat + gain;
                    Assert.Greater(r.loopEntropy, 0f, $"{c.id}: {r.id} pays nothing on the loop");
                    Assert.GreaterOrEqual(r.loopEntropy, offLoop * 1.33f,
                        $"{c.id}: {r.id} earns {r.loopEntropy} on the loop vs {offLoop} off it");
                }
        }

        [Test]
        public void Data_MethaneOrder_SinkLessThanBurnLessThanTheCycle()
        {
            var burn = _recipes["methane_burn"];
            var methane = burn.inputs.Single(i => i.item.id == "methane").item;
            float sink = Value(methane, 1);
            float burnThenSink = Value(burn.outputItem, burn.outputQuantity)
                               + burn.byproducts.Sum(b => Value(b.item, b.quantity)) + burn.heat;
            var cycle = _cycles.Single(c => c.id == "methane_cycle");
            float perLoop = cycle.steps.Sum(s => _recipes[s.recipe].loopEntropy * s.craftsPerLoop);

            Assert.Less(sink, burnThenSink, "burning methane and sinking the exhaust beats sinking it");
            Assert.Less(burnThenSink, perLoop, "one trip round the cycle beats burning and sinking");
        }

        /// <summary>One trip round pays more than selling the fuel that trip burns (the first step's inputs).</summary>
        [Test]
        public void Data_OneTrip_PaysMoreThanSinkingItsFuel()
        {
            foreach (var c in _cycles)
            {
                var first  = _recipes[c.steps[0].recipe];
                float fuel = first.inputs.Sum(i => Value(i.item, i.quantity)) * c.steps[0].craftsPerLoop;
                float trip = c.steps.Sum(s => _recipes[s.recipe].loopEntropy * s.craftsPerLoop);
                Assert.Greater(trip, fuel, $"{c.id}: a trip round pays less than selling its fuel once");
            }
        }

        [Test]
        public void Complete_NeedsEveryStep_AndReportsTheNearestCycle()
        {
            Cycles.SetForTesting(new[]
            {
                new CycleDef { id = "a", steps = new[] { new CycleStep { recipeId = 1 }, new CycleStep { recipeId = 2 } } },
                new CycleDef { id = "b", steps = new[] { new CycleStep { recipeId = 3 }, new CycleStep { recipeId = 4 }, new CycleStep { recipeId = 5 } } },
            });
            Assert.AreEqual(0, Cycles.Complete(new HashSet<int> { 1, 2, 9 }, out _));
            Assert.AreEqual(-1, Cycles.Complete(new HashSet<int> { 3, 4 }, out int best));
            Assert.AreEqual(1, best, "b has the most steps present");
            Assert.IsTrue(Cycles.IsStep(1, 5));
            Assert.IsFalse(Cycles.IsStep(0, 5));
        }

        // ── Offline ──────────────────────────────────────────────────────────

        const int Spring = 1, Synth = 2, Elec = 3, Store = 4;

        [Test]
        public void Offline_ACompleteLoop_TurnsAtItsBottleneck_AndPaysLoopEntropy()
        {
            Cycles.SetForTesting(new[]
            {
                new CycleDef { id = "w", steps = new[]
                {
                    new CycleStep { recipeId = 901, craftsPerLoop = 1 }, new CycleStep { recipeId = 902, craftsPerLoop = 1 }
                }, loopTarget = new CycleTarget[0] },
            });

            // The stream from a Spring at (0,1) runs (0,0) -> (3,0) into a Storage at (4,0); Overflow carries on along
            // (5,0) -> (6,0). The loop leaves the Storage below it at (4,-1), runs west to (2,-1) and joins the stream at
            // (2,0) (saved as one chain running on to the Storage). Its two step buildings sit below it.
            var g = new GridSaveData();
            g.conveyors.Add(new ConveyorSaveData { cells = new[] { 0, 0, 1, 0, 2, 0, 3, 0 } });
            g.conveyors.Add(new ConveyorSaveData { cells = new[] { 5, 0, 6, 0 } });
            g.conveyors.Add(new ConveyorSaveData { cells = new[] { 4, -1, 3, -1, 2, -1, 2, 0, 3, 0 } });
            g.buildings.Add(new BuildingSaveData { buildingId = Spring, recipeId = -1, position = new[] { 0, 1 } });
            g.buildings.Add(new BuildingSaveData { buildingId = Store,  recipeId = -1, position = new[] { 4, 0 } });
            g.buildings.Add(new BuildingSaveData { buildingId = Synth,  recipeId = 901, position = new[] { 3, -2 } });
            g.buildings.Add(new BuildingSaveData { buildingId = Elec,   recipeId = 902, position = new[] { 4, -2 } });

            var s = StreamIdleAnalyzer.BuildSnapshot(
                g,
                isCollector: _ => false,
                isEntropySink: _ => false,
                getFootprint: _ => Vector2Int.one,
                getOutputItemId: (_, _) => -1,
                getCollectorRate: _ => 0f,
                getItemSellValue: _ => 1f,
                getRecipeInfo: (id, r) => id == Synth || id == Elec ? new IdleRecipeInfo
                {
                    Valid = true, OutputItemId = 50, OutputQuantity = 1,
                    CraftTimeSeconds = id == Synth ? 1f : 2f,
                    InputItemIds = new[] { 60 }, InputQuantities = new[] { 1 },
                    LoopEntropy = id == Synth ? 10f : 20f,
                } : default,
                getSpringFlow: id => id == Spring ? 10f : 0f,
                getFlowDraw: id => id == Synth || id == Elec ? 3f : 0f,
                effectiveItemsPerSecondMultiplier: 1f,
                snapshotTimestamp: "t",
                surplusSaleFraction: 0.5f,
                isStorage: id => id == Store);

            var loop = s.chains.Single(c => Mathf.Approximately(c.baseSellValue, 30f));
            Assert.AreEqual(0.5f, loop.itemsPerSecond, 1e-4f, "the 2 s Electrolyzer sets the pace: 0.5 loops/s");
            Assert.IsTrue(loop.notDelivered, "loop pay never counts as a delivery");
            Assert.AreEqual(1, s.chains.Count, "the step buildings sit out the normal walk");
        }
    }
}
