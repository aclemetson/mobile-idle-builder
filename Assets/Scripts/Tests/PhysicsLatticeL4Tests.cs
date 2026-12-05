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
    /// Physics lattice L4 (2026-12-05): Spallation Chamber (cap 5) and Decay Chamber (cap 5) stacking with their own
    /// improvement lines, the picker that lists each recipe once at its tallest fitting stack, and the layered
    /// construct every stackable kind uses.
    /// </summary>
    [TestFixture]
    public class PhysicsLatticeL4Tests
    {
        [Serializable] class GdIng      { public string item; public int quantity; }
        [Serializable] class GdEffect   { public string type; public float value; }
        [Serializable] class GdRecipe   { public string id; public string output_item; public List<GdIng> inputs; public List<GdIng> byproducts; public List<string> valid_buildings; public string required_research; public float base_craft_time; public string stack_of; public int min_stack; }
        [Serializable] class GdLevel    { public int level; public float factor; public int cost_base_currency; }
        [Serializable] class GdBuilding { public string id; public string[] supported_recipes; public int stack_cap; public string stack_effect; public List<GdLevel> stack_efficiency_levels; }
        [Serializable] class GdResearch { public string id; public string[] prerequisites; public long cost_base_currency; public string track; public bool resets_on_prestige; public List<GdEffect> effects; }
        [Serializable] class GameData   { public List<GdRecipe> recipes; public List<GdBuilding> buildings; public List<GdResearch> research; }

        GameData _gd;
        Dictionary<string, GdRecipe> _recipes;
        Dictionary<string, GdResearch> _research;
        Dictionary<string, GdBuilding> _buildings;

        [OneTimeSetUp]
        public void Load()
        {
            _gd        = JsonUtility.FromJson<GameData>(File.ReadAllText("Assets/Data/game_data.json"));
            _recipes   = _gd.recipes.ToDictionary(r => r.id);
            _research  = _gd.research.ToDictionary(r => r.id);
            _buildings = _gd.buildings.ToDictionary(b => b.id);
        }

        [TestCase("fusion_reactor", 5, "FusionStack")]
        [TestCase("neutron_capture", 5, "SpallationStack")]
        [TestCase("radioactive_containment", 5, "DecayStack")]   // owner 2026-12-05: 5 (the chain is five decays)
        public void StackableBuildings_CapsAndEffects(string id, int cap, string effect)
        {
            var b = _buildings[id];
            Assert.AreEqual(cap, b.stack_cap, "owner: Fusion 5, Spallation 5, Decay 5");
            Assert.AreEqual(effect, b.stack_effect);
            Assert.AreEqual(0.5f, b.stack_efficiency_levels.Last().factor, 1e-4f);
            foreach (var s in _gd.recipes.Where(r => r.stack_of != null && r.stack_of != "" && r.valid_buildings[0] == id))
            {
                CollectionAssert.Contains(b.supported_recipes, s.id);
                Assert.LessOrEqual(s.min_stack, cap, s.id);
            }
        }

        [Test]
        public void SpallationStack_ChipsSeveralProtonsOffInOneCraft()
        {
            // spall_iridium <- platinum <- gold <- mercury <- thallium: four layers.
            var s = _recipes["spall_iridium_stack4"];
            Assert.AreEqual("spall_iridium", s.stack_of);
            var ins = s.inputs.ToDictionary(i => i.item, i => i.quantity);
            Assert.AreEqual(1, ins["thallium"]);
            Assert.AreEqual(4, ins["neutron_flux"]);
            Assert.AreEqual(4, s.byproducts.Single(b => b.item == "proton").quantity);
            Assert.AreEqual(4 * 30f * 0.8f, s.base_craft_time, 0.01f);
            Assert.IsFalse(_recipes.ContainsKey("spall_mercury_stack2"), "Thallium comes from outside: nothing to fold");
        }

        [Test]
        public void DecayStack_UraniumToLeadInFiveLayers_NoSixthLayerRecipe()
        {
            var s = _recipes["decay_polonium_stack5"];
            CollectionAssert.AreEqual(new[] { "uranium" }, s.inputs.Select(i => i.item));
            Assert.AreEqual(5, s.byproducts.Single(b => b.item == "alpha_particle").quantity);
            Assert.AreEqual(24f, s.base_craft_time, 0.01f);
            Assert.IsFalse(_gd.recipes.Any(r => r.min_stack == 6), "the U -> Pb chain is five decays");
        }

        [TestCase("spallation_stacking", "spallation_1", "SpallationStack")]
        [TestCase("decay_stacking", "heavy_elements", "DecayStack")]
        public void StackingLines_AreImprovementsAfterTheirBuilding(string line, string prereq, string effect)
        {
            string prev = prereq;
            for (int n = 1; n <= 4; n++)
            {
                var r = _research[$"{line}_{n}"];
                CollectionAssert.AreEqual(new[] { prev }, r.prerequisites);
                Assert.AreEqual("improvement", r.track);
                Assert.IsTrue(r.resets_on_prestige);
                Assert.AreEqual(effect, r.effects.Single().type);
                Assert.GreaterOrEqual(r.cost_base_currency, _research[prev].cost_base_currency);
                prev = r.id;
            }
        }

        [Test]
        public void StackedRecipes_ShareTheirBaseRecipesResearch()
        {
            foreach (var s in _gd.recipes.Where(r => !string.IsNullOrEmpty(r.stack_of)))
                Assert.AreEqual(_recipes[s.stack_of].required_research, s.required_research, s.id);
        }

        // ── Picker ───────────────────────────────────────────────────────────────────────────────────

        readonly List<UnityEngine.Object> _made = new();

        [TearDown]
        public void Clean()
        {
            foreach (var o in _made) if (o != null) UnityEngine.Object.DestroyImmediate(o);
            _made.Clear();
        }

        RecipeSO Recipe(string id, int minStack = 1, string stackOf = "")
        {
            var r = ScriptableObject.CreateInstance<RecipeSO>();
            _made.Add(r);
            r.id = id; r.minStack = minStack; r.stackOf = stackOf; r.baseCraftTime = 30f;
            return r;
        }

        [Test]
        public void PickerList_OffersEachRecipeOnce_AtItsTallestFittingStack()
        {
            var gold   = Recipe("spall_gold");
            var gold2  = Recipe("spall_gold_stack2", 2, "spall_gold");
            var plat   = Recipe("spall_platinum");
            var plat2  = Recipe("spall_platinum_stack2", 2, "spall_platinum");
            var plat3  = Recipe("spall_platinum_stack3", 3, "spall_platinum");
            var all    = new[] { gold, plat, gold2, plat2, plat3 };

            CollectionAssert.AreEqual(new[] { gold, plat }, StackRules.PickerList(all, 1));
            CollectionAssert.AreEqual(new[] { gold2, plat2 }, StackRules.PickerList(all, 2));
            CollectionAssert.AreEqual(new[] { gold2, plat3 }, StackRules.PickerList(all, 5), "Gold has no 3-high stack");
        }

        // ── Visual ───────────────────────────────────────────────────────────────────────────────────

        [TestCase(BuildingStructureKind.FusionReactor, 1, 1)]
        [TestCase(BuildingStructureKind.SpallationChamber, 1, 1)]
        [TestCase(BuildingStructureKind.RadioactiveContainment, 2, 2)]
        public void StackedConstruct_LiftsTheLivePartsAndFillsTheLayersBelow(BuildingStructureKind kind, int fw, int fh)
        {
            var host = new GameObject(kind.ToString(), typeof(MeshFilter), typeof(MeshRenderer));
            _made.Add(host);
            var s = host.AddComponent<EnergyConstructStructure>();
            s.Initialize(Entity.Null, kind, fw, fh, BeltItemVisuals.UpQuark);
            var construct = host.transform.Find("Construct");
            int parts = construct.GetComponentsInChildren<MeshFilter>().Length;

            s.SetStackHeight(3);
            float rise = EnergyConstructStructure.Rise(fw, fh);
            Assert.AreEqual(2 * rise, construct.localPosition.y, 1e-4f);
            var layers = host.transform.Find("Layers");
            Assert.IsNotNull(layers);
            Assert.Greater(layers.childCount, 0);
            Assert.LessOrEqual(layers.childCount, 2 * parts, "two still copies at most per part");

            s.SetStackHeight(1);
            Assert.AreEqual(0f, construct.localPosition.y, 1e-4f);
        }
    }
}
