using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    /// <summary>Prestige shop tiers (#645): which milestone opens which tier, and that a tier stays open.</summary>
    [TestFixture]
    public class ShopTiersTests
    {
        private static readonly string[] WallPrereqs = { "first_fusion_a", "first_fusion_b" };

        private static SaveData Save(params string[] research) =>
            new SaveData { unlockedResearch = research.ToList() };

        [Test]
        public void Derived_FreshSave_IsTier1()
        {
            Assert.AreEqual(1, ShopTiers.Derived(new SaveData(), WallPrereqs));
            Assert.AreEqual(1, ShopTiers.Derived(null, WallPrereqs));
        }

        [Test]
        public void Derived_OxygenWall_OpensWhenItsPrerequisitesAreDone()
        {
            Assert.AreEqual(1, ShopTiers.Derived(Save("first_fusion_a"), WallPrereqs), "one prerequisite is not the wall");
            Assert.AreEqual(2, ShopTiers.Derived(Save(WallPrereqs), WallPrereqs), "the player can see Oxygen's research");
            Assert.AreEqual(2, ShopTiers.Derived(Save(ShopTiers.OxygenWallResearch), null), "past the wall also counts");
        }

        [Test]
        public void Derived_LaterMilestones()
        {
            var chem = new SaveData { unlockedWorlds = new List<string> { WorldGate.Chemistry } };
            Assert.AreEqual(3, ShopTiers.Derived(chem, WallPrereqs));
            chem.unlockedWorlds.Add(WorldGate.Biology);
            Assert.AreEqual(4, ShopTiers.Derived(chem, WallPrereqs));
            chem.unlockedWorlds.Add(WorldGate.Engineering);
            Assert.AreEqual(5, ShopTiers.Derived(chem, WallPrereqs));
            Assert.AreEqual(6, ShopTiers.Derived(new SaveData { ascensionCount = 1 }, WallPrereqs));
        }

        [Test]
        public void Update_IsSticky_ThroughPrestige()
        {
            var save = Save(WallPrereqs);
            Assert.AreEqual(2, ShopTiers.Update(save, WallPrereqs, null));
            Assert.AreEqual(2, save.prestigeShopTier);

            save.unlockedResearch.Clear();   // prestige resets the research that proved it
            Assert.AreEqual(2, ShopTiers.Update(save, WallPrereqs, null), "a reached tier stays open");
        }

        [Test]
        public void Catalogue_TiersMatchTheRoadmap()
        {
            int TierOf(string id) => PersistentUpgradeService.FindDef(id).tier;
            Assert.AreEqual(1, TierOf("ignition_drive"));
            Assert.AreEqual(1, TierOf("assembly_line"));
            Assert.AreEqual(2, TierOf("research_overdrive"));
            Assert.AreEqual(2, TierOf("parallel_labs"));
            Assert.AreEqual(3, TierOf("fission_yield"));
            Assert.AreEqual(4, TierOf("growth_media"));
            Assert.AreEqual(5, TierOf("precision"));
            Assert.AreEqual(1, TierOf("expanded_vault"), "listed since f4 wired its effect");
            Assert.AreEqual(1, TierOf("turnkey_builder"), "listed since f4 wired its effect");
        }

        [Test]
        public void Catalogue_EveryPrerequisiteOpensNoLaterThanItsUpgrade()
        {
            foreach (var def in PersistentUpgradeService.All.Where(ShopTiers.Listed))
                foreach (var (reqId, _) in def.prereqs)
                {
                    var req = PersistentUpgradeService.FindDef(reqId);
                    Assert.IsTrue(ShopTiers.Listed(req), $"{def.id} needs hidden {reqId}");
                    Assert.LessOrEqual(req.tier, def.tier, $"{def.id} (tier {def.tier}) needs {reqId} (tier {req.tier})");
                }
        }

        [Test]
        public void IsOpen_RespectsTierAndHidden()
        {
            var hidden = new UpgradeDef("hidden_test", "Hidden", "", UpgradeEffectType.VaultCapacity, 0f, 1, new[] { 1 }, tier: 0);
            var labs  = PersistentUpgradeService.FindDef("parallel_labs");
            Assert.IsFalse(ShopTiers.IsOpen(hidden, ShopTiers.Max), "hidden is never open");
            Assert.IsFalse(ShopTiers.IsOpen(labs, 1));
            Assert.IsTrue(ShopTiers.IsOpen(labs, 2));
        }
    }
}
