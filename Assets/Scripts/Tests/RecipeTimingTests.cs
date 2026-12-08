using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using MobileIdleBuilder;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Edit Mode tests that verify baseCraftTime values for key recipes across all
    /// 5 tiers, and confirm ingredient counts for tutorial-critical recipes.
    ///
    /// Source of truth: Assets/Data/game_data.json (via RecipeDatabaseSO).
    /// If a test fails, check the JSON entry for the recipe and re-import via
    /// 'MobileIdleBuilder > Import Game Data' if needed.
    /// </summary>
    [TestFixture]
    public class RecipeTimingTests
    {
        private List<RecipeJson> _recipes;

        [OneTimeSetUp]
        public void LoadRecipes()
        {
            _recipes = RecipeTestData.LoadRuntimeRecipes();
        }

        // ── Tier 1 — Subatomic craft times ───────────────────────────────────

        [Test]
        public void Proton_CraftTime_Is5s()
        {
            // 5 s (#645, was 2 s): a Lv1 Combiner uses 0.4 up quark/s, exactly one Lv1 Harvester at the quark
            // field's 2.5 s pace. The whole opening chain slowed x2.5 and its prices rose x2.5.
            Assert.AreEqual(5f, RequireRecipe("proton").base_craft_time, 0.001f);
        }

        [Test]
        public void Neutron_CraftTime_Is5s()
        {
            Assert.AreEqual(5f, RequireRecipe("neutron").base_craft_time, 0.001f);
        }

        // ── Tier 2 — Element craft times (owner tuning 2026-12-02, nucleon_pacing.py TUNED_RECIPES) ──
        // Hydrogen and Deuterium take the same 5 s; assembling Helium from nucleons takes as long as the D + D route
        // (two Deuterium, then one fusion), 20 s, so the route that pays a gamma is the better one.

        [Test]
        public void Hydrogen_CraftTime_Is5s()
        {
            Assert.AreEqual(5f, RequireRecipe("hydrogen").base_craft_time, 0.001f);
        }

        [Test]
        public void Helium_CraftTime_Is20s()
        {
            Assert.AreEqual(20f, RequireRecipe("helium_4").base_craft_time, 0.001f);
        }

        [Test]
        public void HydrogenAndDeuterium_TakeTheSameTime()
        {
            Assert.AreEqual(RequireRecipe("hydrogen").base_craft_time, RequireRecipe("assemble_deuterium").base_craft_time, 0.001f);
        }

        [Test]
        public void DeuteriumRoute_TakesAsLongAsAssembledHelium()
        {
            float dRoute = 2f * RequireRecipe("assemble_deuterium").base_craft_time + RequireRecipe("fuse_deuterium").base_craft_time;
            Assert.AreEqual(RequireRecipe("helium_4").base_craft_time, dRoute, 0.001f,
                "2 Deuterium + one D+D fusion must take as long as one assembled Helium: the gamma is the D route's edge");
        }

        [Test]
        public void Deuterium_CraftTime_NoSlowerThanHalfAHelium()
        {
            // Two Deuterium (then one fusion) must take no more Atom Generator time than one Helium, so the
            // tutorial's D + D route is never the worse choice (it also pays a gamma byproduct). Equal since the
            // Ignition rebalance: Deuterium 2 s, matched to one proton + one neutron Combiner.
            Assert.LessOrEqual(2f * RequireRecipe("assemble_deuterium").base_craft_time,
                               RequireRecipe("helium_4").base_craft_time);
        }

        [Test]
        public void IronConvergence_CraftTime_Is60s()
        {
            // Item Timeline (2026-11-23): Iron joins Manganese and Cobalt, the slowest fusion step.
            Assert.AreEqual(60f, RequireRecipe("iron_convergence").base_craft_time, 0.001f);
        }

        // ── Tier 3 — Molecular craft times ───────────────────────────────────

        [Test]
        public void Water_CraftTime_Is15s()
        {
            // H2O: 3 atoms. Was 4 H + 8 O at 60 s; time scaled with the atom count (2026-11-18).
            Assert.AreEqual(15f, RequireRecipe("water").base_craft_time, 0.001f);
        }

        // ── Tier 4 — Materials craft times ───────────────────────────────────

        [Test]
        public void Steel_CraftTime_Is150s()
        {
            Assert.AreEqual(150f, RequireRecipe("steel").base_craft_time, 0.001f);
        }

        // ── Tier 5 — Component craft times ───────────────────────────────────

        [Test]
        public void QuantumProcessor_CraftTime_Is2400s()
        {
            // Item Timeline phase 4: Engineering parts are few and slow (2 circuit boards + a superconductor).
            Assert.AreEqual(2400f, RequireRecipe("quantum_processor").base_craft_time, 0.001f);
        }

        // ── Ingredient counts for tutorial-critical recipes ───────────────────

        [Test]
        public void Proton_Has3Inputs_2UpQuark_1DownQuark()
        {
            var r = RequireRecipe("proton");
            RequireInput(r, "up_quark",   quantity: 2);
            RequireInput(r, "down_quark", quantity: 1);
        }

        [Test]
        public void Hydrogen_Has2Inputs_1Proton_1Electron()
        {
            // Neutron input exists in the recipe but with quantity 0 — filter to qty > 0
            var r    = RequireRecipe("hydrogen");
            var real = r.inputs?.Where(i => i.quantity > 0).ToList();
            Assert.AreEqual(2, real?.Count,
                "Hydrogen should have exactly 2 inputs with quantity > 0 (proton, electron)");
            RequireInput(r, "proton",   quantity: 1);
            RequireInput(r, "electron", quantity: 1);
        }

        [Test]
        public void Methane_IsCH4_4Hydrogen_1Carbon_25s()
        {
            // CH4: one carbon. It once took 6, starving Methane lines of Carbon (fixed 2026-11-18,
            // craft time halved with the atom count: 10 atoms / 80 s -> 5 atoms / 40 s).
            // 2026-11-19 natural feedstock: C + 2 H2 -> CH4, from graphite and hydrogen gas.
            // 2026-11-27: 25 s, the same as CO2, so the two differ in value only by their inputs.
            var r = RequireRecipe("methane");
            RequireInput(r, "hydrogen_gas", quantity: 2);
            RequireInput(r, "graphite",     quantity: 1);
            Assert.AreEqual(25f, r.base_craft_time, 0.001f);
        }

        // Molecules use their real formula. Several were multiples or plain wrong (water 4 H + 8 O, ammonia 7 N,
        // UF6 from silicon); fixed 2026-11-18, craft time scaled with the atom count. Since 2026-11-19 Chemistry
        // reacts the gases as found (H2, O2, N2), so some reactions make two molecules
        // (2 H2 + O2 -> 2 H2O); ChemistryFeedstockTests checks the atoms balance.
        [TestCase("water",                "hydrogen_gas", 2, "oxygen_gas",   1, 15f)]
        // Ammonia 72 s for two (2026-11-27): 36 s a molecule, so it is worth more than methane and CO2.
        [TestCase("ammonia",              "hydrogen_gas", 3, "nitrogen_gas", 1, 72f)]
        public void Molecule_MatchesItsFormula(string id, string a, int qa, string b, int qb, float seconds)
        {
            var r = RequireRecipe(id);
            Assert.AreEqual(2, r.inputs.Count(i => i.quantity > 0), $"{id}: exactly two elements");
            RequireInput(r, a, quantity: qa);
            RequireInput(r, b, quantity: qb);
            Assert.AreEqual(seconds, r.base_craft_time, 0.001f);
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        private RecipeJson RequireRecipe(string id)
        {
            var r = _recipes.FirstOrDefault(x => x.id == id);
            Assert.IsNotNull(r, $"Recipe with id '{id}' not found in the runtime recipe list");
            return r;
        }

        private static void RequireInput(RecipeJson recipe, string inputId, int quantity)
        {
            var match = recipe.inputs?.FirstOrDefault(i => i.id == inputId);
            Assert.IsNotNull(match,
                $"Recipe '{recipe.name}': expected input '{inputId}' not found");
            Assert.AreEqual(quantity, match.quantity,
                $"Recipe '{recipe.name}': input '{inputId}' should be {quantity}, got {match.quantity}");
        }
    }
}
