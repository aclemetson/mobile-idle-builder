using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Saves and the ECS runtime key buildings, items and recipes by their int ids, so two entries sharing an id
    /// silently alias each other in players' saved factories (#804 finding 1, #807). Reads game_data.json directly,
    /// so a collision fails before anyone imports. Building ids 27 and 28 belonged to removed buildings and stay
    /// retired: old saves may still hold them.
    /// </summary>
    [TestFixture]
    public class GameDataIdUniquenessTests
    {
        [Serializable] class ItemRow     { public string id; public int item_id; }
        [Serializable] class RecipeRow   { public string id; public int recipe_id; }
        [Serializable] class BuildingRow { public string id; public int building_id; }

        [Serializable]
        class IdsOnly
        {
            public List<ItemRow>     items     = new();
            public List<RecipeRow>   recipes   = new();
            public List<BuildingRow> buildings = new();
        }

        static readonly int[] RetiredBuildingIds = { 27, 28 };

        IdsOnly _data;

        [OneTimeSetUp]
        public void Load()
        {
            var json = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/game_data.json");
            Assert.IsNotNull(json, "Assets/Data/game_data.json not found");
            _data = JsonUtility.FromJson<IdsOnly>(json.text);
            Assert.That(_data.items.Count, Is.GreaterThan(100), "items did not parse");
            Assert.That(_data.recipes.Count, Is.GreaterThan(100), "recipes did not parse");
            Assert.That(_data.buildings.Count, Is.GreaterThan(10), "buildings did not parse");
        }

        static string Duplicates<T>(IEnumerable<T> rows, Func<T, int> num, Func<T, string> name) =>
            string.Join("; ", rows.GroupBy(num).Where(g => g.Count() > 1)
                .Select(g => $"{g.Key}: {string.Join(", ", g.Select(name))}"));

        [Test]
        public void ItemIds_AreUnique() =>
            Assert.IsEmpty(Duplicates(_data.items, r => r.item_id, r => r.id), "duplicate item_id");

        [Test]
        public void RecipeIds_AreUnique() =>
            Assert.IsEmpty(Duplicates(_data.recipes, r => r.recipe_id, r => r.id), "duplicate recipe_id");

        [Test]
        public void BuildingIds_AreUnique() =>
            Assert.IsEmpty(Duplicates(_data.buildings, r => r.building_id, r => r.id), "duplicate building_id");

        [Test]
        public void RetiredBuildingIds_AreNotReused()
        {
            var reused = _data.buildings.Where(b => RetiredBuildingIds.Contains(b.building_id))
                .Select(b => $"{b.id} ({b.building_id})").ToList();
            Assert.IsEmpty(reused, "building ids 27 and 28 are retired (removed buildings in old saves)");
        }
    }
}
