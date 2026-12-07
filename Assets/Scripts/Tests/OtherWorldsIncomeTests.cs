using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Worlds keep earning while the player is in another one (2026-12-07): the full-rate earner, and the snapshot now
    /// counting a crafting building's own speed (level and Craft Speed manager) as live production does.
    /// </summary>
    [TestFixture]
    public class OtherWorldsIncomeTests
    {
        static IdleCollectionSnapshot Snap(params IdleChainEntry[] chains)
        {
            var s = new IdleCollectionSnapshot();
            s.chains.AddRange(chains);
            return s;
        }

        static IdleChainEntry Sink(int item, float perSecond, float value, bool delivered = true) => new()
            { itemId = item, itemsPerSecond = perSecond, baseSellValue = value, endsAtEntropySink = true, notDelivered = !delivered };

        [Test]
        public void Earner_PaysTheFullRate_NoIdleCut()
        {
            var earner = new OtherWorldsEarner();
            long paid = 0;
            for (int s = 0; s < 60; s++) paid += earner.Tick(Snap(Sink(1, 2f, 10f)), 1, 1d).EntropyEarned;
            Assert.AreEqual(1200, paid, "2 items/s x 10 for 60 s, in full");
        }

        [Test]
        public void Earner_CarriesParts_SoSlowChainsStillPay()
        {
            // An organism every 100 s worth 5,000: nothing whole in one second, but it must arrive.
            var earner = new OtherWorldsEarner();
            var snap = Snap(Sink(7, 0.01f, 5000f));
            long entropy = 0, delivered = 0;
            for (int s = 0; s < 250; s++)
            {
                var r = earner.Tick(snap, 2, 1d);
                entropy += r.EntropyEarned;
                if (r.DemonDelivered.TryGetValue(7, out long d)) delivered += d;
            }
            Assert.AreEqual(12500, entropy, 1, "250 s x 50 /s, paid smoothly");
            Assert.AreEqual(2, delivered, "two whole organisms reached the Demon");
        }

        [Test]
        public void Earner_ItemsGoToInventory_ByproductsPayButDeliverNothing()
        {
            var earner = new OtherWorldsEarner();
            var snap = Snap(new IdleChainEntry { itemId = 3, itemsPerSecond = 1.5f, endsAtEntropySink = false },
                            Sink(4, 1f, 2f, delivered: false));
            var r = earner.Tick(snap, 0, 2d);
            Assert.AreEqual(3, r.ItemsEarned[3]);
            Assert.AreEqual(4, r.EntropyEarned);
            Assert.AreEqual(0, r.DemonDelivered.Count, "byproduct entropy is not a delivery");
        }

        [Test]
        public void Earner_AdFreeBonus_SurvivesSmallIncomes()
        {
            // 1 entropy a second with +20% must pay 12 over 10 s, not 10 from rounding each second down.
            var earner = new OtherWorldsEarner();
            long paid = 0;
            for (int s = 0; s < 10; s++) paid += earner.Tick(Snap(Sink(1, 1f, 1f)), 0, 1d, 1.2d).EntropyEarned;
            Assert.AreEqual(12, paid);
        }

        [Test]
        public void Earner_SitesCarrySeparately()
        {
            var earner = new OtherWorldsEarner();
            var half = Snap(Sink(1, 0.5f, 1f));
            Assert.AreEqual(0, earner.Tick(half, 1, 1d).EntropyEarned);
            Assert.AreEqual(0, earner.Tick(half, 2, 1d).EntropyEarned, "site 2's half is its own");
            Assert.AreEqual(1, earner.Tick(half, 1, 1d).EntropyEarned);
        }

        [Test]
        public void Earner_LifeFormsGainGenerations()
        {
            var earner = new OtherWorldsEarner();
            var snap = new IdleCollectionSnapshot();
            snap.lifeForms.Add(new IdleChainEntry { itemId = 9, itemsPerSecond = 0.25f });
            var r = earner.Tick(snap, 3, 8d);
            Assert.AreEqual(2, r.LifeFormsMade[9]);
        }

        // ── Snapshot: a crafting building's own speed ────────────────────────

        static IdleCollectionSnapshot CollectorSynth(float craftSpeed, IDictionary<BuildingSaveData, float> craftRates = null)
        {
            // Collector (item 10 at 10/s) -> synth (1 x item 10 -> item 20 in 2 s) -> Demon.
            var grid = new GridSaveData
            {
                buildings = new List<BuildingSaveData>
                {
                    new() { buildingId = 1, recipeId = 0, position = new[] { 0, 0 } },
                    new() { buildingId = 3, recipeId = 7, position = new[] { 4, 0 }, level = 3 },
                    new() { buildingId = 2, recipeId = -1, position = new[] { 8, 0 } },
                },
                conveyors = new List<ConveyorSaveData>
                {
                    new() { cells = new[] { 1,0, 2,0, 3,0 } },
                    new() { cells = new[] { 5,0, 6,0, 7,0 } },
                }
            };
            return IdleGraphAnalyzer.BuildSnapshot(
                grid, id => id == 1, id => id == 2, _ => Vector2Int.one,
                (_, __) => 10, _ => 10f, id => id == 20 ? 4f : 1f, 1f, DateTime.UtcNow.ToString("O"),
                null,
                (b, _) => b == 3
                    ? new IdleRecipeInfo
                    {
                        Valid = true, OutputItemId = 20, OutputQuantity = 1, CraftTimeSeconds = 2f,
                        InputItemIds = new[] { 10 }, InputQuantities = new[] { 1 }
                    }
                    : default,
                getCraftSpeed: craftSpeed > 0f ? b => b.buildingId == 3 ? craftSpeed : 1f : null,
                craftRates: craftRates);
        }

        static float DeliveredOf(IdleCollectionSnapshot snap, int item)
        {
            float rate = 0f;
            foreach (var c in snap.chains) if (c.itemId == item && c.endsAtEntropySink && !c.notDelivered) rate += c.itemsPerSecond;
            return rate;
        }

        [Test]
        public void Snapshot_UpgradedCraftingBuilding_RunsAtItsSpeed()
        {
            Assert.AreEqual(0.5f, DeliveredOf(CollectorSynth(0f), 20), 1e-4f, "level 1: one craft per 2 s");
            Assert.AreEqual(2f,   DeliveredOf(CollectorSynth(4f), 20), 1e-4f, "x4 speed: two crafts a second");
        }

        [Test]
        public void Snapshot_CraftSpeed_StillLimitedByInputs()
        {
            Assert.AreEqual(10f, DeliveredOf(CollectorSynth(100f), 20), 1e-3f, "never faster than the 10/s it is fed");
        }

        [Test]
        public void Snapshot_ReportsEachFedCraftersRate_ForThePrimer()
        {
            var rates = new Dictionary<BuildingSaveData, float>();
            CollectorSynth(4f, rates);
            Assert.AreEqual(1, rates.Count, "only the crafting building; the collector and the Demon are not primed");
            foreach (var kv in rates)
            {
                Assert.AreEqual(3, kv.Key.buildingId);
                Assert.AreEqual(2f, kv.Value, 1e-4f);
            }
        }

        [Test]
        public void CraftIdleSpeed_LevelTimesManager()
        {
            var so = ScriptableObject.CreateInstance<BuildingSO>();
            try
            {
                so.upgradeLevels = new[] { new BuildingUpgradeLevel { level = 2, outputRate = 1.5f } };
                Assert.AreEqual(1f,   GridSaveService.CraftIdleSpeed(so, new BuildingSaveData { level = 1 }, 1f), 1e-5f);
                Assert.AreEqual(1.5f, GridSaveService.CraftIdleSpeed(so, new BuildingSaveData { level = 2 }, 1f), 1e-5f);
                Assert.AreEqual(3f,   GridSaveService.CraftIdleSpeed(so, new BuildingSaveData { level = 2 }, 2f), 1e-5f);
            }
            finally { UnityEngine.Object.DestroyImmediate(so); }
        }

        [Test]
        public void CraftIdleSpeed_StackedRecipe_RunsAtItsEfficiencyLevel_AsLive()
        {
            var so = ScriptableObject.CreateInstance<BuildingSO>();
            var r  = ScriptableObject.CreateInstance<RecipeSO>();
            try
            {
                r.recipeId = 5; r.baseCraftTime = 10f; r.minStack = 3;
                so.supportedRecipes = new[] { r };
                so.stackEfficiencyLevels = new[] { new BuildingStackEfficiencyLevel { level = 2, factor = 0.5f } };
                var bsd = new BuildingSaveData { level = 1, recipeId = 5, stackLevel = 2 };
                float live = StackRules.CraftTime(r, so, 2);
                Assert.AreEqual(10f / live, GridSaveService.CraftIdleSpeed(so, bsd, 1f), 1e-4f,
                    "the snapshot crafts in the same time the live building does");
                r.minStack = 1;
                Assert.AreEqual(1f, GridSaveService.CraftIdleSpeed(so, bsd, 1f), 1e-5f, "unstacked: as listed");
            }
            finally { UnityEngine.Object.DestroyImmediate(so); UnityEngine.Object.DestroyImmediate(r); }
        }
    }
}
