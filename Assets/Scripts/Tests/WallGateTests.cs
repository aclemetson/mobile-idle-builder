using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Upgrade-gated walls (P6 C, 2026-12-02, scripts/wall_gates.py): a wall's research needs prestige shop levels
    /// (WallGate), checked by ResearchService.CanPurchase and explained on the Research panel.
    /// </summary>
    [TestFixture]
    public class WallGateTests
    {
        static ResearchSO Gated(params (string id, int level)[] needs)
        {
            var r = ScriptableObject.CreateInstance<ResearchSO>();
            r.id = "wall";
            r.requiredUpgrades = needs.Select(n => new UpgradeRequirement { upgradeId = n.id, level = n.level }).ToArray();
            return r;
        }

        [Test]
        public void NoRequirements_IsAlwaysMet()
        {
            var r = ScriptableObject.CreateInstance<ResearchSO>();
            Assert.IsTrue(WallGate.Met(r, _ => 0));
            Assert.IsNull(WallGate.LockText(r, _ => 0, id => id));
            Object.DestroyImmediate(r);
        }

        [Test]
        public void MetOnlyWhenEveryLevelIsOwned()
        {
            var r = Gated(("catalysis", 3), ("spring_pressure", 3));
            var owned = new Dictionary<string, int> { ["catalysis"] = 3, ["spring_pressure"] = 2 };
            int Level(string id) => owned.TryGetValue(id, out var l) ? l : 0;

            Assert.IsFalse(WallGate.Met(r, Level));
            Assert.AreEqual(new[] { "spring_pressure" }, WallGate.Missing(r, Level).Select(m => m.upgradeId).ToArray());
            owned["spring_pressure"] = 4;
            Assert.IsTrue(WallGate.Met(r, Level), "owning more than needed is fine");
            Object.DestroyImmediate(r);
        }

        [Test]
        public void LockText_NamesTheMissingLevels()
        {
            var r = Gated(("catalysis", 5), ("quantum_yield", 3));
            string text = WallGate.LockText(r, id => id == "quantum_yield" ? 3 : 0,
                id => id == "catalysis" ? "Catalysis" : "Quantum Yield");
            Assert.AreEqual("Needs Catalysis V (prestige shop)", text);
            Object.DestroyImmediate(r);
        }

        [Test]
        public void GeneratedWalls_CarryTheirGates()
        {
            var all = Resources.Load<ResearchDatabaseSO>("ResearchDatabase").allResearch.Where(r => r != null)
                .ToDictionary(r => r.id);
            var expected = new Dictionary<string, (string, int)[]>
            {
                ["explosive_burning"]    = new[] { ("research_overdrive", 2), ("entropy_echo", 1) },
                ["prebiotic_nitrogen"]   = new[] { ("spring_pressure", 2) },
                ["radioactive_isotopes"] = new[] { ("fission_yield", 2) },
                ["phosphorus_chemistry"] = new[] { ("catalysis", 2) },
                ["spallation_11"]        = new[] { ("neutron_economy", 2), ("quantum_yield", 3) },
                ["fatty_acids"]          = new[] { ("catalysis", 3), ("spring_pressure", 3) },
                ["iron_convergence"]     = new[] { ("fission_yield", 3), ("neutron_economy", 3) },
                ["energy_currency"]      = new[] { ("catalysis", 5) },
            };
            foreach (var kv in expected)
                CollectionAssert.AreEqual(kv.Value,
                    all[kv.Key].requiredUpgrades.Select(q => (q.upgradeId, q.level)).ToArray(), kv.Key);

            // Only these walls are gated; Oxygen, Sodium and Silicon stay economic (r1).
            var gated = all.Values.Where(r => r.requiredUpgrades != null && r.requiredUpgrades.Length > 0)
                .Select(r => r.id).OrderBy(x => x);
            CollectionAssert.AreEqual(expected.Keys.OrderBy(x => x), gated);
        }

        [Test]
        public void GateLevels_AreRealShopLevels_InATierOpenByThen()
        {
            // Every gate sits past Silicon, so Chemistry is open: shop tiers 1-3 (ShopTiers.Derived) are available.
            foreach (var r in Resources.Load<ResearchDatabaseSO>("ResearchDatabase").allResearch)
            {
                if (r?.requiredUpgrades == null) continue;
                foreach (var q in r.requiredUpgrades)
                {
                    var def = PersistentUpgradeService.All.FirstOrDefault(u => u.id == q.upgradeId);
                    Assert.IsNotNull(def, $"{r.id}: '{q.upgradeId}' is not a shop upgrade");
                    Assert.That(q.level, Is.InRange(1, def.maxLevel), $"{r.id}: {q.upgradeId} level");
                    Assert.LessOrEqual(def.tier, 3, $"{r.id}: {q.upgradeId} must be buyable once Chemistry opens");
                }
            }
        }
    }
}
