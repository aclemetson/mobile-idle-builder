using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Shape rules for the research tree and the capture ladder (2026-11-02 balance pass).
    /// </summary>
    [TestFixture]
    public class ProgressionBalanceTests
    {
        [Serializable] class GdEffect   { public string type; public float value; }
        [Serializable] class GdResearch { public string id; public List<string> prerequisites; public long cost_base_currency; public string block; public List<GdEffect> effects; }
        [Serializable] class GdBlock    { public string id; public float target_hours; public int order; }
        [Serializable] class GdIng      { public string item; public int quantity; }
        [Serializable] class GdRecipe   { public string id; public string stack_of; public List<GdIng> inputs; public string output_item; public List<string> valid_buildings; public string required_research; public float base_craft_time; }
        [Serializable] class GameData   { public List<GdResearch> research; public List<GdRecipe> recipes; public List<GdBlock> research_blocks; }

        GameData _gd;
        Dictionary<string, GdResearch> _research;

        [OneTimeSetUp]
        public void Load()
        {
            _gd       = JsonUtility.FromJson<GameData>(File.ReadAllText("Assets/Data/game_data.json"));
            _research = _gd.research.ToDictionary(r => r.id);
        }

        [Test]
        public void BeltSpeedLine_TwentyPercentSteps_ToTripleSpeed()
        {
            // Transportation I-X (#641 lines, 2026-12-01): +20% belt speed each, so x3 at X; effects add up.
            float Effect(string id)
            {
                var r = _gd.research.First(x => x.id == id);
                Assert.IsNotNull(r.effects, id);
                Assert.AreEqual(1, r.effects.Count, id);
                Assert.AreEqual("ConveyorSpeed", r.effects[0].type, id);
                return r.effects[0].value;
            }
            Assert.AreEqual(1.2f, 1f + Effect("transportation_1"), 1e-6f);
            float total = 1f;
            for (int n = 1; n <= 10; n++) total += Effect("transportation_" + n);
            Assert.AreEqual(3f, total, 1e-5f);
            Assert.IsFalse(_research.ContainsKey("transportation_11"));
            CollectionAssert.Contains(_research["transportation_2"].prerequisites, "transportation_1");
            Assert.AreEqual("foundations", _research["transportation_2"].block);
        }

        [Test]
        public void ResearchNeverCostsLessThanItsPrerequisites()
        {
            // The tutorial's first nodes are cheap on purpose: Hydrogen Synthesis, Automation I and Proteins are taught early.
            var tutorialDiscounts = new HashSet<string> { "hydrogen_synthesis", "automation_i", "bio_proteins" };
            // Preventive Maintenance (C6c) is priced at half its gate research by the owner's brief (scripts/crew_money.py MAINTENANCE): an
            // optional crew improvement that is cheap beside the gate it follows.
            foreach (var r in _gd.research.Where(r => !tutorialDiscounts.Contains(r.id) && !r.id.StartsWith("preventive_maintenance_")))
                foreach (var p in r.prerequisites ?? new List<string>())
                    if (_research.TryGetValue(p, out var pre))
                        Assert.GreaterOrEqual(r.cost_base_currency, pre.cost_base_currency,
                            $"{r.id} ({r.cost_base_currency:N0}) costs less than its prerequisite {p} ({pre.cost_base_currency:N0})");
        }

        [Test]
        public void ResearchCosts_ArePositive_AndStoreExactly()
        {
            // ResearchSO.costBaseCurrency is a long; game_data.json holds numbers as doubles, exact up to 2^53.
            foreach (var r in _gd.research)
            {
                Assert.Greater(r.cost_base_currency, 0L, $"{r.id} has no cost");
                Assert.LessOrEqual(r.cost_base_currency, 1L << 53, $"{r.id} is too large to store exactly");
            }
        }

        [Test]
        public void EveryResearch_BelongsToABlock_AndBlocksHaveTargets()
        {
            var ids = new HashSet<string>(_gd.research_blocks.Select(b => b.id));
            Assert.IsNotEmpty(ids, "research_blocks missing");
            foreach (var b in _gd.research_blocks)
                Assert.Greater(b.target_hours, 0f, $"block {b.id} needs target_hours");
            foreach (var r in _gd.research)
                Assert.IsTrue(ids.Contains(r.block), $"{r.id} names block '{r.block}', which does not exist");
        }

        [Test]
        public void Prerequisites_NeverSitInALaterBlock()
        {
            // A block start (dev console 'block load') unlocks every earlier block; a prerequisite in a later block
            // would leave an earlier node unreachable and the phase order meaningless.
            var order = _gd.research_blocks.ToDictionary(b => b.id, b => b.order);
            foreach (var r in _gd.research)
                foreach (var p in r.prerequisites ?? new List<string>())
                    if (_research.TryGetValue(p, out var pre))
                        Assert.LessOrEqual(order[pre.block], order[r.block], $"{r.id} ({r.block}) requires {p} from the later block {pre.block}");
        }

        [Test]
        public void EarningRate_ClimbsAfterTheTutorial_NoRecipeOutEarnsItsUnlock()
        {
            // A raw collect recipe earns about the wage of its research, so a mine cannot out-earn the chain it opens
            // (#332). Since 2026-11-23 metals are mined as ores in Engineering (scripts/economy_plan.py prices them).
            var byId = _gd.recipes.ToDictionary(r => r.id);
            Assert.IsFalse(byId.ContainsKey("collect_iron"), "Chemistry no longer mines Physics metals");
            foreach (var id in new[] { "collect_hematite", "collect_chalcopyrite", "collect_bauxite" })
                Assert.GreaterOrEqual(byId[id].base_craft_time, 10f, $"{id} must not mine an ore every couple of seconds");
        }

        [Test]
        public void SpallationNeverGetsFaster_TheLaterItsResearch()
        {
            int Depth(string id)
            {
                var r = _research[id];
                return r.prerequisites == null || r.prerequisites.Count == 0
                    ? 0 : 1 + r.prerequisites.Where(_research.ContainsKey).Select(Depth).DefaultIfEmpty(-1).Max();
            }

            foreach (var prefix in new[] { "spall_" })
            {
                var byTier = _gd.recipes.Where(r => r.id.StartsWith(prefix) && string.IsNullOrEmpty(r.stack_of))
                                        .GroupBy(r => Depth(r.required_research))
                                        .OrderBy(g => g.Key).ToList();
                for (int i = 1; i < byTier.Count; i++)
                    Assert.GreaterOrEqual(byTier[i].Min(r => r.base_craft_time), byTier[i - 1].Max(r => r.base_craft_time),
                        $"{prefix}: research depth {byTier[i].Key} must not be faster than depth {byTier[i - 1].Key}");
                Assert.Greater(byTier.Count, 5, $"{prefix}: the descent spans the Spallation nodes");
            }
        }
    }
}
