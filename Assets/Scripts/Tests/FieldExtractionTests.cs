using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Every field a player can own must have a building that can stand on it and collect its drops. The Uranium
    /// Vein shipped with a collect_uranium recipe on the Harvester, but the Harvester's compatible_fields left out
    /// "Uranium", so placement refused it (WrongField) and a bought vein could only be tapped by hand.
    /// </summary>
    [TestFixture]
    public class FieldExtractionTests
    {
        [Serializable] class GdIng      { public string item; }
        [Serializable] class GdDrop     { public string item; }
        [Serializable] class GdRecipe   { public string id; public string output_item; public List<GdIng> inputs; }
        [Serializable] class GdBuilding { public string id; public string placement_rule; public string[] compatible_fields; public string[] supported_recipes; }
        [Serializable] class GdField    { public string id; public string field_type; public List<GdDrop> drops; public string purchase_research; }
        [Serializable] class GameData   { public List<GdRecipe> recipes; public List<GdBuilding> buildings; public List<GdField> fields; }

        GameData _gd;
        Dictionary<string, GdRecipe> _recipes;

        [OneTimeSetUp]
        public void Load()
        {
            _gd      = JsonUtility.FromJson<GameData>(File.ReadAllText("Assets/Data/game_data.json"));
            _recipes = _gd.recipes.ToDictionary(r => r.id);
        }

        /// <summary>A field matters when a player can buy it or a recipe collects one of its drops.</summary>
        bool IsObtainable(GdField f, HashSet<string> drops) =>
            !string.IsNullOrEmpty(f.purchase_research) ||
            _gd.recipes.Any(r => (r.inputs == null || r.inputs.Count == 0) && drops.Contains(r.output_item));

        [Test]
        public void EveryObtainableField_HasABuildingThatCanCollectIt()
        {
            var missing = new List<string>();
            foreach (var f in _gd.fields)
            {
                var drops = new HashSet<string>(f.drops.Select(d => d.item));
                if (!IsObtainable(f, drops)) continue;

                bool collectable = _gd.buildings.Any(b =>
                    b.placement_rule == "MustBeOnField" &&
                    b.compatible_fields != null && b.compatible_fields.Contains(f.field_type) &&
                    b.supported_recipes != null &&
                    b.supported_recipes.Any(id => _recipes.TryGetValue(id, out var r) && drops.Contains(r.output_item)));

                if (!collectable) missing.Add($"{f.id} ({f.field_type}: {string.Join(", ", drops)})");
            }
            Assert.IsEmpty(missing, "No field building can be placed on these fields and collect their drops:\n  " +
                                    string.Join("\n  ", missing));
        }

        [Test]
        public void EveryCollectRecipeBuilding_CanStandOnAFieldThatDropsItsItem()
        {
            // Every input-free recipe on a field building must be offered on at least one field it can stand on,
            // or it can never run (the uranium case, seen from the recipe side). Mirrors FieldRecipes.For: a field
            // offers the recipes that collect its drops, or, when none do, every input-free recipe (the Nucleon
            // Harvester's proton and neutron on a quark field, #313).
            var broken = new List<string>();
            foreach (var b in _gd.buildings.Where(b => b.placement_rule == "MustBeOnField" && b.supported_recipes != null))
            {
                var inputFree = b.supported_recipes
                    .Where(id => _recipes.TryGetValue(id, out var r) && (r.inputs == null || r.inputs.Count == 0))
                    .ToList();
                var offered = new HashSet<string>();
                foreach (var f in _gd.fields.Where(f => b.compatible_fields != null && b.compatible_fields.Contains(f.field_type)))
                {
                    var drops    = new HashSet<string>(f.drops.Select(d => d.item));
                    var matching = inputFree.Where(id => drops.Contains(_recipes[id].output_item)).ToList();
                    offered.UnionWith(matching.Count > 0 ? matching : inputFree);
                }
                foreach (var id in inputFree.Where(id => !offered.Contains(id)))
                    broken.Add($"{b.id}: {id} ({_recipes[id].output_item})");
            }
            Assert.IsEmpty(broken, "These collect recipes sit on buildings that cannot stand on their field:\n  " +
                                   string.Join("\n  ", broken));
        }

        [Test]
        public void HarvesterAsset_AcceptsTheUraniumVein()
        {
            // Guards a stale import: the runtime reads BuildingSO.compatibleFields, not game_data.json.
            var harvester = AssetDatabase.LoadAssetAtPath<BuildingSO>("Assets/Data/buildings/harvester.asset");
            Assert.IsNotNull(harvester, "harvester.asset missing");
            CollectionAssert.Contains(harvester.compatibleFields, "Uranium",
                "Re-import game data (Tools > Import Game Data) so the Harvester can be placed on the Uranium Vein");
        }
    }
}
