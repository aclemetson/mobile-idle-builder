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

        static ResearchSO Node(string id, params ResearchSO[] prereqs)
        {
            var r = ScriptableObject.CreateInstance<ResearchSO>();
            r.id = id;
            r.prerequisites = prereqs;
            return r;
        }

        [Test]
        public void ReachedBy_TheWallWhoseLastPrerequisiteJustFinished_WhileItsLevelsAreMissing()
        {
            var a = Node("a");
            var b = Node("b");
            var wall = Gated(("catalysis", 2));
            wall.prerequisites = new[] { a, b };
            var plain = Node("plain", a);                       // no shop levels: not a wall
            var all = new[] { a, b, wall, plain };
            var done = new HashSet<string> { "a" };
            int level = 0;

            List<string> Reached(ResearchSO completed) =>
                WallGate.ReachedBy(completed, all, done.Contains, _ => true, _ => level).Select(r => r.id).ToList();

            CollectionAssert.IsEmpty(Reached(a), "b is still missing");
            done.Add("b");
            CollectionAssert.AreEqual(new[] { "wall" }, Reached(b));
            CollectionAssert.IsEmpty(WallGate.ReachedBy(b, all, done.Contains, _ => false, _ => level),
                "a wall in a locked world is not reached");
            level = 2;
            CollectionAssert.IsEmpty(Reached(b), "levels owned: the player walks through");
            level = 0;
            done.Add("wall");
            CollectionAssert.IsEmpty(Reached(b), "already unlocked");

            foreach (var r in all) Object.DestroyImmediate(r);
        }

        [Test]
        public void GeneratedWalls_CarryTheirGates()
        {
            var all = Resources.Load<ResearchDatabaseSO>("ResearchDatabase").allResearch.Where(r => r != null)
                .ToDictionary(r => r.id);
            var expected = new Dictionary<string, (string, int)[]>
            {
                // P6 round 2 (2026-12-11, scripts/retier_sim.py): Chemistry levels x0.5, Biology x1.5, Engineering x1.4.
                // Titanium (explosive_burning) is no longer gated: since the lattice it falls with Iron (owner 2026-12-05)
                ["prebiotic_nitrogen"]   = new[] { ("spring_pressure", 1) },
                ["radioactive_isotopes"] = new[] { ("fission_yield", 2) },
                ["phosphorus_chemistry"] = new[] { ("catalysis", 1) },
                ["spallation_11"]        = new[] { ("neutron_economy", 2), ("quantum_yield", 3) },
                ["fatty_acids"]          = new[] { ("catalysis", 2), ("spring_pressure", 2) },
                ["iron_convergence"]     = new[] { ("fission_yield", 3), ("neutron_economy", 3) },
                ["energy_currency"]      = new[] { ("catalysis", 3) },
                // P6 F: the later worlds
                // Biology: one small gate a node (g20, owner 2026-12-17)
                ["cell_biology"]         = new[] { ("growth_media", 1) },
                ["bio_endosymbiosis"]    = new[] { ("growth_media", 2) },
                ["multicellular_life"]   = new[] { ("growth_media", 3) },
                ["bio_animals"]          = new[] { ("assembly_line", 5) },
                ["bio_land_animals"]     = new[] { ("quantum_yield", 4) },
                ["bio_mammals"]          = new[] { ("memory_resonance", 6) },
                ["ecosystems"]           = new[] { ("growth_media", 4), ("entropy_echo", 1) },
                ["bio_early_humans"]     = new[] { ("growth_media", 5) },
                ["light_alloys"]         = new[] { ("furnace_heat", 3) },
                // Engineering: one level a stage (owner 2026-12-17)
                ["semiconductors"]       = new[] { ("furnace_heat", 4) },
                ["superconductors"]      = new[] { ("furnace_heat", 5), ("precision", 1) },
                ["metamaterials"]        = new[] { ("furnace_heat", 6), ("precision", 2) },
                ["containment"]          = new[] { ("precision", 3) },
                ["structures"]           = new[] { ("precision", 4) },
                ["antimatter"]           = new[] { ("precision", 5) },
                ["gravitics"]            = new[] { ("precision", 6) },
                ["dyson_engineering"]    = new[] { ("precision", 7) },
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
            // A shop tier opens at a milestone (ShopTiers.Derived): 2 the Oxygen wall, 3 Chemistry, 4 Biology,
            // 5 Engineering. A wall may only need tiers whose milestone's block comes no later than the wall's block.
            var db = Resources.Load<ResearchDatabaseSO>("ResearchDatabase");
            var byId = db.allResearch.Where(r => r != null).ToDictionary(r => r.id);
            int Order(ResearchSO r) => System.Array.Find(db.blocks, b => b.id == r.block)?.order ?? int.MaxValue;
            var milestone = new Dictionary<int, string>
            {
                [1] = null, [2] = ShopTiers.OxygenWallResearch, [3] = "chemistry_lab",
                [4] = "biology_lab", [5] = "ore_prospecting",
            };
            foreach (var r in byId.Values)
            {
                if (r.requiredUpgrades == null) continue;
                foreach (var q in r.requiredUpgrades)
                {
                    var def = PersistentUpgradeService.All.FirstOrDefault(u => u.id == q.upgradeId);
                    Assert.IsNotNull(def, $"{r.id}: '{q.upgradeId}' is not a shop upgrade");
                    Assert.That(q.level, Is.InRange(1, def.maxLevel), $"{r.id}: {q.upgradeId} level");
                    Assert.IsTrue(milestone.ContainsKey(def.tier), $"{r.id}: {q.upgradeId} is tier {def.tier}");
                    string m = milestone[def.tier];
                    if (m == null) continue;
                    Assert.LessOrEqual(Order(byId[m]), Order(r),
                        $"{r.id}: {q.upgradeId} (tier {def.tier}) opens at {m}, after this wall");
                    Assert.AreNotEqual(m, r.id, $"{r.id} can't need a tier its own research opens");
                }
            }
        }
    }
}
