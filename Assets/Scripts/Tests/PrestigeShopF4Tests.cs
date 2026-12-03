using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>f4: Turnkey Builder (free harvesters), Expanded Vault (buffer capacity), tournament wins.</summary>
    public class PrestigeShopF4Tests
    {
        static BuildingSO Building(string id)
        {
            var so = ScriptableObject.CreateInstance<BuildingSO>();
            so.id = id;
            return so;
        }

        [Test]
        public void EveryWorldsHarvester_CountsAsAHarvester()
        {
            foreach (string id in new[] { "harvester", "nucleon_harvester", "element_harvester", "metal_harvester", "organic_harvester" })
                Assert.IsTrue(FreeHarvesters.IsHarvester(Building(id)), id);
            foreach (string id in new[] { "combiner", "storage", "harvester_x", "" })
                Assert.IsFalse(FreeHarvesters.IsHarvester(Building(id)), id);
            Assert.IsFalse(FreeHarvesters.IsHarvester(null));
        }

        [Test]
        public void FreeHarvesters_CostNothing_UntilThisRunsAreUsed()
        {
            var h = Building("harvester");
            var c = Building("combiner");
            Assert.AreEqual(0, FreeHarvesters.Price(h, 95, FreeHarvesters.Left(granted: 2, used: 1)));
            Assert.AreEqual(95, FreeHarvesters.Price(h, 95, FreeHarvesters.Left(granted: 2, used: 2)), "all used");
            Assert.AreEqual(95, FreeHarvesters.Price(h, 95, FreeHarvesters.Left(granted: 0, used: 0)), "no Turnkey Builder");
            Assert.AreEqual(400, FreeHarvesters.Price(c, 400, 3), "only harvesters are free");
            Assert.AreEqual(0, FreeHarvesters.Left(1, 5));
        }

        [Test]
        public void TurnkeyBuilder_IsListed_AndGrantsOnePlacementPerLevel()
        {
            var turnkey = PersistentUpgradeService.FindDef("turnkey_builder");
            var vault   = PersistentUpgradeService.FindDef("expanded_vault");
            Assert.IsTrue(ShopTiers.Listed(turnkey) && ShopTiers.Listed(vault), "no longer hidden (tier 0)");
            Assert.AreEqual(UpgradeEffectType.BuildingStartPrePlaced, turnkey.effectType);
            Assert.AreEqual(1f, turnkey.effectPerLevel);
            Assert.AreEqual(0.2f, vault.effectPerLevel, 1e-6f);
            Assert.AreEqual(5, vault.maxLevel);
        }

        [Test]
        public void ExpandedVault_AddsTwentyPercentPerLevel_ToBufferCapacity()
        {
            Assert.AreEqual(20, CapacityRules.WithVault(20, 0f));
            Assert.AreEqual(24, CapacityRules.WithVault(20, 0.2f));
            Assert.AreEqual(40, CapacityRules.WithVault(20, 1.0f), "max level: double");
            Assert.AreEqual(6, CapacityRules.WithVault(5, 0.2f), "rounded");
            Assert.AreEqual(20, CapacityRules.WithVault(20, -1f), "never below the base");
        }

        [Test]
        public void ATournamentWin_IsThePromotionZone_OrTheChampionPodium()
        {
            var bronze   = new PveLeagueDef { id = "bronze", promote = 15 };
            var champion = new PveLeagueDef { id = "champion", promote = 0 };
            Assert.IsTrue(TournamentRules.IsWin(bronze, 1));
            Assert.IsTrue(TournamentRules.IsWin(bronze, 15));
            Assert.IsFalse(TournamentRules.IsWin(bronze, 16));
            Assert.IsTrue(TournamentRules.IsWin(champion, 3));
            Assert.IsFalse(TournamentRules.IsWin(champion, 4));
            Assert.IsFalse(TournamentRules.IsWin(bronze, 0), "unknown rank");
            Assert.IsFalse(TournamentRules.IsWin((PveLeagueDef)null, 1));

            var cfg = new PveConfig { leagues = new[] { bronze, champion } };
            Assert.IsTrue(TournamentRules.IsWin(cfg, "champion", 2));
            Assert.IsFalse(TournamentRules.IsWin(cfg, "gold", 1), "unknown league");
            Assert.IsFalse(TournamentRules.IsWin(null, "bronze", 1));
        }
    }
}
