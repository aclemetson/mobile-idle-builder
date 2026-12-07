using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// The Biology snapshot's books balance (2026-12-07 parity check): every item made is either eaten or sold, never
    /// both and never more. Before, a layout with joins and shared inputs sold and ate ~25% more than it made, so a
    /// world paid more while away than it earned while watched.
    /// </summary>
    [TestFixture]
    public class LivingIdleBalanceTests
    {
        // Buildings (= recipes): 1 and 2 are pools; 3: 1 -> 3; 4: 3 + 2 -> 4; 5: 3 x2 -> 5; 6: 4 + 5 -> 6; 7: 3 + 5 -> 7.
        static readonly Dictionary<int, (int[] ins, int[] qty, float time)> Recipes = new()
        {
            { 3, (new[] { 1 },    new[] { 1 },    1f) },
            { 4, (new[] { 3, 2 }, new[] { 1, 1 }, 1f) },
            { 5, (new[] { 3 },    new[] { 2 },    0.5f) },
            { 6, (new[] { 4, 5 }, new[] { 1, 1 }, 2f) },
            { 7, (new[] { 3, 5 }, new[] { 1, 2 }, 1.5f) },
        };

        static float PoolRate(int id) => id == 1 ? 1f : 0.3f;
        const float Bonus = 1.5f;

        static IdleCollectionSnapshot Run(IDictionary<BuildingSaveData, float> rates, out List<BuildingSaveData> buildings)
        {
            buildings = new List<BuildingSaveData>();
            int x = 0;
            foreach (int id in new[] { 1, 2, 3, 3, 4, 5, 6, 7, 9 })
                buildings.Add(new BuildingSaveData { buildingId = id, recipeId = id, position = new[] { x++, 0 } });
            return LivingIdleAnalyzer.BuildSnapshot(
                new GridSaveData { buildings = buildings },
                id => id == 1 || id == 2, id => id == 9, _ => Vector2Int.one, _ => 20f,
                (id, _) => id, b => PoolRate(b.buildingId), _ => 1f,
                (id, _) => Recipes.TryGetValue(id, out var r)
                    ? new IdleRecipeInfo
                    {
                        Valid = true, OutputItemId = id, OutputQuantity = 1, CraftTimeSeconds = r.time,
                        InputItemIds = r.ins, InputQuantities = r.qty,
                    }
                    : default,
                1f, "", getOutputMultiplier: _ => Bonus, craftRates: rates);
        }

        [Test]
        public void EveryItemMade_IsEatenOrSold_NeverMore()
        {
            var rates = new Dictionary<BuildingSaveData, float>();
            var snap  = Run(rates, out var buildings);

            var made  = new Dictionary<int, float>();
            var eaten = new Dictionary<int, float>();
            var sold  = new Dictionary<int, float>();
            void Add(Dictionary<int, float> d, int k, float v) { d.TryGetValue(k, out float h); d[k] = h + v; }

            foreach (var b in buildings)
            {
                if (b.buildingId == 1 || b.buildingId == 2) { Add(made, b.buildingId, PoolRate(b.buildingId) * Bonus); continue; }
                if (!rates.TryGetValue(b, out float crafts)) continue;
                Add(made, b.buildingId, crafts * Bonus);
                var r = Recipes[b.buildingId];
                for (int i = 0; i < r.ins.Length; i++) Add(eaten, r.ins[i], crafts * r.qty[i]);
            }
            foreach (var c in snap.chains) if (!c.notDelivered) Add(sold, c.itemId, c.itemsPerSecond);

            foreach (var kv in made)
            {
                eaten.TryGetValue(kv.Key, out float e);
                sold.TryGetValue(kv.Key, out float s);
                Assert.AreEqual(kv.Value, e + s, 1e-3f, $"item {kv.Key}: made {kv.Value}, eaten {e}, sold {s}");
            }
            foreach (var kv in eaten)
                Assert.IsTrue(made.ContainsKey(kv.Key), $"item {kv.Key} eaten but never made");
        }
    }
}
