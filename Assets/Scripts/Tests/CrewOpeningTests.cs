using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// C10b: the crew world's opening (a new player finishes the first Roaster about 20 minutes after entering Engineering).
    /// The numbers below are spelled out from the <c>OPENING</c> table in scripts/crew_money.py, so a data edit has to agree
    /// with it and the opening can't drift back to the $58,300 / 40-minute research silently.
    /// </summary>
    [TestFixture]
    public class CrewOpeningTests
    {
        static ResearchSO[] AllResearch => Resources.Load<ResearchDatabaseSO>("ResearchDatabase").allResearch.Where(r => r != null).ToArray();
        static ResearchSO R(string id) => AllResearch.Single(r => r.id == id);

        [Test]
        public void TheSeedGrant_IsTheOpeningsFiveThousand()
        {
            var cfg = UnityEditor.AssetDatabase.LoadAssetAtPath<GameConfigSO>("Assets/Data/settings/game_config.asset");
            Assert.AreEqual(5000, cfg.crewSeedGrant, "OPENING seed_grant");
            Assert.AreEqual(5000, MoneyWallet.DefaultSeedGrant, "the fallback matches the data");
        }

        [Test]
        public void TheWorkRate_IsTwo_InTheDataAndTheDefaults()
        {
            var cfg = UnityEditor.AssetDatabase.LoadAssetAtPath<GameConfigSO>("Assets/Data/settings/game_config.asset");
            Assert.AreEqual(2f, cfg.crewWorkRate, 1e-6, "crew_work_rate (the sim's workRate)");
            Assert.AreEqual(2f, CrewConfig.Default.WorkRate, 1e-6);
            Assert.AreEqual(2f, CrewConfig.From(cfg).WorkRate, 1e-6);
        }

        [Test]
        public void TheFirstThreeResearch_UseTheOpeningTable()
        {
            var op = R("ore_prospecting");
            Assert.AreEqual(0L, op.moneyCost, "free");
            Assert.AreEqual(90, op.durationSeconds, "Ore Prospecting timer");
            Assert.IsFalse(ResearchDeliveries.Needs(op), "no goods");

            var bm = R("base_metals");
            Assert.AreEqual(500L, bm.moneyCost);
            Assert.AreEqual(150, bm.durationSeconds);
            Assert.AreEqual(1, bm.deliveries.Length);
            Assert.AreEqual("hematite", bm.deliveries[0].item.id);
            Assert.AreEqual(8, bm.deliveries[0].quantity, "hematite for Base Metals");

            var ro = R("roasting");
            Assert.AreEqual(1000L, ro.moneyCost);
            Assert.AreEqual(150, ro.durationSeconds);
            Assert.AreEqual(1, ro.deliveries.Length);
            Assert.AreEqual("coal", ro.deliveries[0].item.id, "from the coal vein the run starts with (owner 2026-12-09)");
            Assert.AreEqual(5, ro.deliveries[0].quantity, "coal for Roasting");
        }

        [Test]
        public void EveryLaterResearch_KeepsItsPriceGoodsAndTimer()
        {
            // The values from before C10b: steelmaking's and the Preventive Maintenance prices come from cost_base_currency, which the opening leaves alone.
            var steel = R("steelmaking");
            Assert.AreEqual(61_700L, steel.moneyCost);
            Assert.AreEqual(6300, steel.durationSeconds, "owner 2026-12-09: the time the fast opening saves is added back here");
            Assert.AreEqual(6300, R("electrolysis").durationSeconds, "and here; its money and goods stay as they were");
            Assert.AreEqual(39, steel.deliveries[0].quantity, "iron oxide for Steelmaking");
            Assert.AreEqual(5_000L, R("preventive_maintenance_1").moneyCost, "owner 2026-12-09: $5,000 / $8,000 / $20,000");
            Assert.AreEqual(8_000L, R("preventive_maintenance_2").moneyCost);
            Assert.AreEqual(20_000L, R("preventive_maintenance_3").moneyCost);
            Assert.AreEqual(5_830_000_000L, R("base_metals").costBaseCurrency, "net worth and prestige still see the list price");
            Assert.AreEqual(5_830_000_000L, R("roasting").costBaseCurrency);
        }

        [Test]
        public void ChalcopyriteHasNoVeinAtTheStart_TheFirstSeamCosts2920()
        {
            // Base Metals unlocks the chalcopyrite seam for sale. Roasting no longer needs it (its goods are coal from a base vein,
            // owner 2026-12-09), so it is the first copper step after the tutorial.
            var f = UnityEditor.AssetDatabase.LoadAssetAtPath<FieldSO>("Assets/Data/fields/chalcopyrite_field.asset");
            Assert.IsNotNull(f);
            Assert.AreEqual("base_metals", f.purchaseResearchId);
            Assert.AreEqual(292_000_000L, f.purchaseCostBase);
            Assert.AreEqual(2920L, f.purchaseCostBase / 100_000L, "$2,920 at crew_money_scale 100,000");
        }
    }
}
