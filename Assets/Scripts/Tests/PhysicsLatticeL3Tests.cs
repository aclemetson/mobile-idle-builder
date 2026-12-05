using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Physics lattice L3 (2026-12-05): Fusion Reactor stacking. A stack of n is one building that offers the stacked
    /// recipes of scripts/stack_recipes.py (n rungs folded into one craft, 80% of their time and power; the stack
    /// efficiency upgrade takes both to 50%). The Fusion Stacking line raises the height 2 to 5 (owner). Covers the data,
    /// the pure <see cref="StackRules"/>, and the recipe core the inspector and layer removal share.
    /// </summary>
    [TestFixture]
    public class PhysicsLatticeL3Tests
    {
        [Serializable] class GdIng      { public string item; public int quantity; }
        [Serializable] class GdEffect   { public string type; public float value; }
        [Serializable] class GdRecipe   { public string id; public string output_item; public List<GdIng> inputs; public List<string> valid_buildings; public string required_research; public float base_craft_time; public string stack_of; public int min_stack; public string method_label; }
        [Serializable] class GdLevel    { public int level; public float factor; public int cost_base_currency; }
        [Serializable] class GdBuilding { public string id; public string[] supported_recipes; public int stack_cap; public string stack_effect; public List<GdLevel> stack_efficiency_levels; }
        [Serializable] class GdResearch { public string id; public string[] prerequisites; public long cost_base_currency; public string track; public bool resets_on_prestige; public bool advances_curve; public List<GdEffect> effects; }
        [Serializable] class GameData   { public List<GdRecipe> recipes; public List<GdBuilding> buildings; public List<GdResearch> research; }

        GameData _gd;
        Dictionary<string, GdRecipe> _recipes;
        Dictionary<string, GdResearch> _research;
        GdBuilding _reactor;

        [OneTimeSetUp]
        public void Load()
        {
            _gd       = JsonUtility.FromJson<GameData>(File.ReadAllText("Assets/Data/game_data.json"));
            _recipes  = _gd.recipes.ToDictionary(r => r.id);
            _research = _gd.research.ToDictionary(r => r.id);
            _reactor  = _gd.buildings.Single(b => b.id == "fusion_reactor");
        }

        // ── Data ──────────────────────────────────────────────────────────────────────────────────────

        [Test]
        public void FusionReactor_StacksFiveHigh_WithEfficiencyFrom80To50Percent()
        {
            Assert.AreEqual(5, _reactor.stack_cap);
            Assert.AreEqual("FusionStack", _reactor.stack_effect);
            var f = _reactor.stack_efficiency_levels.OrderBy(l => l.level).Select(l => l.factor).ToArray();
            Assert.AreEqual(0.8f, f.First(), 1e-4f);
            Assert.AreEqual(0.5f, f.Last(), 1e-4f, "owner: building upgrades take stacks to 50%");
            for (int i = 1; i < f.Length; i++) Assert.Less(f[i], f[i - 1]);
        }

        [Test]
        public void EveryStackedRecipe_FoldsAFusionRecipe_AndIsOfferedByTheReactor()
        {
            var stacked = _gd.recipes.Where(r => !string.IsNullOrEmpty(r.stack_of) && r.valid_buildings[0] == "fusion_reactor").ToList();
            Assert.Greater(stacked.Count, 40);
            foreach (var s in stacked)
            {
                var b = _recipes[s.stack_of];
                Assert.AreEqual(b.output_item, s.output_item, s.id);
                Assert.AreEqual(b.required_research, s.required_research, s.id);
                CollectionAssert.AreEqual(new[] { "fusion_reactor" }, s.valid_buildings, s.id);
                CollectionAssert.Contains(_reactor.supported_recipes, s.id);
                Assert.That(s.min_stack, Is.InRange(2, 5), s.id);
                Assert.AreEqual($"Stack of {s.min_stack}", s.method_label, s.id);
                Assert.Greater(s.base_craft_time, b.base_craft_time * 0.8f, $"{s.id}: folding adds the lower rungs' time");
                Assert.IsTrue(s.inputs.Count >= 1);
            }
        }

        [Test]
        public void FullIronStack_IsHeliumPlasmaHydrogenWallAndCobalt()
        {
            // The design artifact's Iron map: five layers, five distinct inputs.
            var s = _recipes["iron_convergence_stack5"];
            var ins = s.inputs.ToDictionary(i => i.item, i => i.quantity);
            CollectionAssert.AreEquivalent(new[] { "helium_4", "plasma", "hydrogen", "tungsten_wall", "cobalt" }, ins.Keys);
            Assert.AreEqual(12, ins["helium_4"]);
            Assert.AreEqual(5, s.min_stack);
            Assert.AreEqual(156f, s.base_craft_time, 0.01f);
        }

        [Test]
        public void CarbonStack2_FoldsOxygenIntoHelium_At80PercentOfTheTime()
        {
            // fuse_oxygen = C + He (8 s); fuse_carbon = 3 He (15 s): (8 + 15) x 0.8 = 18.4 s from 4 Helium.
            var s = _recipes["fuse_oxygen_stack2"];
            Assert.AreEqual(4, s.inputs.Single(i => i.item == "helium_4").quantity);
            Assert.AreEqual(1, s.inputs.Count);
            Assert.AreEqual(18.4f, s.base_craft_time, 0.01f);
        }

        [Test]
        public void FusionStackingLine_IsImprovementResearch_ThatResetsOnPrestige()
        {
            string prev = "cno_cycle";
            for (int n = 1; n <= 4; n++)
            {
                var r = _research[$"fusion_stacking_{n}"];
                CollectionAssert.AreEqual(new[] { prev }, r.prerequisites);
                Assert.AreEqual("improvement", r.track);
                Assert.IsTrue(r.resets_on_prestige, "owner: stacks never outlive their research");
                Assert.IsFalse(r.advances_curve);
                Assert.AreEqual("FusionStack", r.effects.Single().type);
                Assert.AreEqual(1f, r.effects.Single().value);
                Assert.GreaterOrEqual(r.cost_base_currency, _research[prev].cost_base_currency);
                prev = r.id;
            }
        }

        // ── StackRules ────────────────────────────────────────────────────────────────────────────────

        readonly List<UnityEngine.Object> _made = new();

        [TearDown]
        public void Clean()
        {
            foreach (var o in _made) if (o != null) UnityEngine.Object.DestroyImmediate(o);
            _made.Clear();
        }

        BuildingSO Reactor()
        {
            var b = ScriptableObject.CreateInstance<BuildingSO>();
            _made.Add(b);
            b.stackCap = 5;
            b.entropyCost = 1500;
            b.basePowerCostEV = 40f;
            b.requiresPower = true;
            b.stackEfficiencyLevels = new[]
            {
                new BuildingStackEfficiencyLevel { level = 1, factor = 0.8f },
                new BuildingStackEfficiencyLevel { level = 2, factor = 0.7f, costBaseCurrency = 20_000 },
                new BuildingStackEfficiencyLevel { level = 3, factor = 0.6f, costBaseCurrency = 80_000 },
                new BuildingStackEfficiencyLevel { level = 4, factor = 0.5f, costBaseCurrency = 320_000 },
            };
            return b;
        }

        RecipeSO Recipe(string id, float time, int minStack = 1, string stackOf = "")
        {
            var r = ScriptableObject.CreateInstance<RecipeSO>();
            _made.Add(r);
            r.id = id; r.baseCraftTime = time; r.minStack = minStack; r.stackOf = stackOf;
            r.recipeId = id.GetHashCode() & 0xffff;
            r.inputs = Array.Empty<RecipeIngredient>();
            return r;
        }

        [Test]
        public void MaxHeight_IsOnePlusTheLine_CappedByTheBuilding()
        {
            var b = Reactor();
            Assert.AreEqual(1, StackRules.MaxHeight(b, 0f));
            Assert.AreEqual(3, StackRules.MaxHeight(b, 2f));
            Assert.AreEqual(5, StackRules.MaxHeight(b, 9f));
            Assert.AreEqual(1, StackRules.MaxHeight(ScriptableObject.CreateInstance<BuildingSO>(), 4f), "not stackable");
        }

        [Test]
        public void Efficiency_RescalesStackedTimeAndPower_LeavesPlainRecipesAlone()
        {
            var b = Reactor();
            var plain = Recipe("fuse_carbon", 15f);
            var stack = Recipe("fuse_oxygen_stack2", 18.4f, 2, "fuse_oxygen");

            Assert.AreEqual(15f, StackRules.CraftTime(plain, b, 4), 1e-4f);
            Assert.AreEqual(18.4f, StackRules.CraftTime(stack, b, 1), 1e-4f, "data times are built at 80%");
            Assert.AreEqual(18.4f * 0.5f / 0.8f, StackRules.CraftTime(stack, b, 4), 1e-4f);

            Assert.AreEqual(40f, StackRules.DrawEV(b, 1, plain, 4), 1e-4f);
            Assert.AreEqual(2 * 40f * 0.8f, StackRules.DrawEV(b, 1, stack, 1), 1e-4f, "two layers at 80%");
            Assert.AreEqual(2 * 40f * 0.5f, StackRules.DrawEV(b, 1, stack, 4), 1e-4f);
        }

        [Test]
        public void NextEfficiency_WalksTheTable_ThenStops()
        {
            var b = Reactor();
            Assert.AreEqual(4, StackRules.MaxEfficiencyLevel(b));
            Assert.AreEqual(20_000, StackRules.NextEfficiency(b, 1).Value.costBaseCurrency);
            Assert.IsNull(StackRules.NextEfficiency(b, 4));
            Assert.AreEqual(0.8f, StackRules.Factor(ScriptableObject.CreateInstance<BuildingSO>(), 3), 1e-4f);
        }

        [Test]
        public void AfterHeight_FallsBackToTheTallestStackThatFits()
        {
            var b = Reactor();
            var baseR = Recipe("fuse_argon", 20f);
            var s2 = Recipe("fuse_argon_stack2", 30f, 2, "fuse_argon");
            var s3 = Recipe("fuse_argon_stack3", 48f, 3, "fuse_argon");
            var s4 = Recipe("fuse_argon_stack4", 60f, 4, "fuse_argon");
            var other = Recipe("fuse_neon_stack3", 26f, 3, "fuse_neon");
            b.supportedRecipes = new[] { baseR, s2, s3, s4, other };

            Assert.AreSame(s4, StackRules.AfterHeight(b, s4, 4), "still fits");
            Assert.AreSame(s3, StackRules.AfterHeight(b, s4, 3));
            Assert.AreSame(baseR, StackRules.AfterHeight(b, s3, 1));
            Assert.IsTrue(StackRules.Offers(baseR, 1));
            Assert.IsFalse(StackRules.Offers(s2, 1));
            Assert.IsTrue(StackRules.Offers(s2, 2));
        }

        [Test]
        public void StackSpent_CountsLayersAboveTheFirst_AndTheEfficiencyUpgrade()
        {
            var b = Reactor();
            Assert.AreEqual(0, StackRules.StackSpent(b, 1, 1, 0f));
            Assert.AreEqual(2 * 1500 + 20_000 + 80_000, StackRules.StackSpent(b, 3, 3, 0f));
            Assert.AreEqual(2 * 750, StackRules.StackSpent(b, 3, 1, 0.5f), "layers at the prestige cost reduction");
        }

        [Test]
        public void SoleAvailable_NeverPicksAStackedRecipe_ForANewBuilding()
        {
            var b = Reactor();
            var plain = Recipe("fuse_carbon", 15f);
            b.supportedRecipes = new[] { plain, Recipe("fuse_oxygen_stack2", 18.4f, 2, "fuse_oxygen") };
            Assert.AreSame(plain, RecipeAvailability.SoleAvailable(b, _ => true));
        }

        [Test]
        public void ApplyRecipe_SetsStackTimeAndDraw()
        {
            using var world = new World("StackTest");
            var em = world.EntityManager;
            var b = Reactor();
            var stack = Recipe("fuse_oxygen_stack2", 18.4f, 2, "fuse_oxygen");
            var e = em.CreateEntity(typeof(RecipeProcessData), typeof(BuildingData), typeof(PowerConsumer));
            em.AddBuffer<RecipeInputSlot>(e);
            em.AddBuffer<RecipeOutputSlot>(e);
            em.SetComponentData(e, new BuildingData { UpgradeLevel = 1 });
            em.AddComponentData(e, new BuildingStack { Height = 2, Level = 4 });

            StackRules.ApplyRecipe(em, e, b, stack);

            var rp = em.GetComponentData<RecipeProcessData>(e);
            Assert.AreEqual(stack.recipeId, rp.RecipeID);
            Assert.AreEqual(18.4f * 0.5f / 0.8f, rp.CraftTime, 1e-4f);
            Assert.AreEqual(2 * 40f * 0.5f, em.GetComponentData<PowerConsumer>(e).DrawEV, 1e-4f);
            Assert.AreEqual((2, 4), StackRules.Read(em, e));
        }
    }
}
