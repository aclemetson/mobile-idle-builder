using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Physics lattice L2 (2026-12-05, scripts/physics_lattice_l2.py): the Photon field and Plasma, and the Deuterium
    /// Extractor, a 2x3 field building that must stand over two rows of quark fields and a row of lepton fields
    /// (owner, 2026-12-05). Covers the data and the pure field-pattern rule the placement controller uses.
    /// </summary>
    [TestFixture]
    public class PhysicsLatticeL2Tests
    {
        [Serializable] class GdIng      { public string item; public int quantity; }
        [Serializable] class GdDrop     { public string item; }
        [Serializable] class GdRecipe   { public string id; public string output_item; public List<GdIng> inputs; public List<string> valid_buildings; public string required_research; public float collector_seconds; public float base_craft_time; }
        [Serializable] class GdPort     { public string port_type; }
        [Serializable] class GdBuilding { public string id; public int[] footprint; public string placement_rule; public string[] compatible_fields; public string[] field_layout; public string[] supported_recipes; public List<GdPort> ports; public string required_research; public string structure_kind; public bool requires_power; public float base_power_cost_ev; public List<GdUpgrade> upgrade_levels; }
        [Serializable] class GdUpgrade  { public int level; public float power_cost_ev; }
        [Serializable] class GdField    { public string id; public string field_type; public List<GdDrop> drops; public string purchase_research; }
        [Serializable] class GdOverride { public string field; public float density_multiplier; }
        [Serializable] class GdSite     { public string id; public List<GdOverride> field_overrides; }
        [Serializable] class GdResearch { public string id; public string[] prerequisites; public string[] unlocks_recipes; public string[] unlocks_buildings; public long cost_base_currency; public float duration_seconds; }
        [Serializable] class GameData   { public List<GdRecipe> recipes; public List<GdBuilding> buildings; public List<GdField> fields; public List<GdSite> sites; public List<GdResearch> research; }

        static readonly string[] Layout = { "Lepton,Lepton", "Quark,Quark", "Quark,Quark" };
        static readonly Vector2Int Fp = new(2, 3);

        GameData _gd;
        Dictionary<string, GdRecipe> _recipes;
        Dictionary<string, GdBuilding> _buildings;
        Dictionary<string, GdResearch> _research;

        [OneTimeSetUp]
        public void Load()
        {
            _gd        = JsonUtility.FromJson<GameData>(File.ReadAllText("Assets/Data/game_data.json"));
            _recipes   = _gd.recipes.ToDictionary(r => r.id);
            _buildings = _gd.buildings.ToDictionary(b => b.id);
            _research  = _gd.research.ToDictionary(r => r.id);
        }

        // ── Field pattern rule ────────────────────────────────────────────────────────────────────────

        [Test]
        public void RequiredAt_Unturned_LeptonRowIsSouth()
        {
            Assert.AreEqual("Lepton", FieldLayout.RequiredAt(Layout, Fp, false, 0, new Vector2Int(0, 0)));
            Assert.AreEqual("Lepton", FieldLayout.RequiredAt(Layout, Fp, false, 0, new Vector2Int(1, 0)));
            Assert.AreEqual("Quark",  FieldLayout.RequiredAt(Layout, Fp, false, 0, new Vector2Int(0, 1)));
            Assert.AreEqual("Quark",  FieldLayout.RequiredAt(Layout, Fp, false, 0, new Vector2Int(1, 2)));
        }

        [Test]
        public void RequiredAt_TurnedOnce_LeptonColumnIsWest()
        {
            // 2x3 turned CW becomes 3x2: (x, y) -> (y, W-1-x), so the south row (y = 0) lands in column x = 0.
            for (int y = 0; y < 2; y++)
            {
                Assert.AreEqual("Lepton", FieldLayout.RequiredAt(Layout, Fp, false, 1, new Vector2Int(0, y)));
                Assert.AreEqual("Quark",  FieldLayout.RequiredAt(Layout, Fp, false, 1, new Vector2Int(2, y)));
            }
        }

        [Test]
        public void RequiredAt_TurnedTwice_LeptonRowIsNorth()
        {
            Assert.AreEqual("Lepton", FieldLayout.RequiredAt(Layout, Fp, false, 2, new Vector2Int(0, 2)));
            Assert.AreEqual("Quark",  FieldLayout.RequiredAt(Layout, Fp, false, 2, new Vector2Int(0, 0)));
        }

        [Test]
        public void RequiredAt_NoLayout_IsNull()
        {
            Assert.IsNull(FieldLayout.RequiredAt(null, Fp, false, 0, Vector2Int.zero));
            Assert.IsNull(FieldLayout.RequiredAt(Array.Empty<string>(), Fp, false, 0, Vector2Int.zero));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void Place_KeepsEveryCellInsideTheTurnedFootprint(int rotation)
        {
            var turned = PortUtils.RotatedFootprint(Fp, rotation);
            var seen = new HashSet<Vector2Int>();
            for (int x = 0; x < Fp.x; x++)
                for (int y = 0; y < Fp.y; y++)
                {
                    var c = FieldLayout.Place(new Vector2Int(x, y), Fp, false, rotation);
                    Assert.IsTrue(c.x >= 0 && c.y >= 0 && c.x < turned.x && c.y < turned.y, $"{c} rot {rotation}");
                    Assert.IsTrue(seen.Add(c), $"two cells land on {c}");
                }
        }

        [Test]
        public void Fits_OnlyOverTheRightPattern()
        {
            string Right(Vector2Int c) => c.y == 0 ? "Lepton" : "Quark";
            Assert.IsTrue(FieldLayout.Fits(Layout, Fp, false, 0, Right));
            Assert.IsFalse(FieldLayout.Fits(Layout, Fp, false, 2, Right), "turned the wrong way round");
            Assert.IsFalse(FieldLayout.Fits(Layout, Fp, false, 0, c => "Quark"), "no lepton fields");
            Assert.IsFalse(FieldLayout.Fits(Layout, Fp, false, 0, c => c == new Vector2Int(1, 2) ? null : Right(c)),
                           "one tile on bare ground");
            Assert.IsTrue(FieldLayout.Fits(null, Fp, false, 0, c => null), "no layout: always fits");
        }

        // ── Data ──────────────────────────────────────────────────────────────────────────────────────

        [Test]
        public void DeuteriumExtractor_Is2x3OverFourQuarkAndTwoLeptonFields()
        {
            var b = _buildings["deuterium_extractor"];
            CollectionAssert.AreEqual(new[] { 2, 3 }, b.footprint);
            Assert.AreEqual("MustBeOnField", b.placement_rule);
            Assert.AreEqual("DeuteriumExtractor", b.structure_kind);
            var tiles = b.field_layout.SelectMany(row => row.Split(',')).Select(s => s.Trim()).ToList();
            Assert.AreEqual(4, tiles.Count(t => t == "Quark"));
            Assert.AreEqual(2, tiles.Count(t => t == "Lepton"));
            CollectionAssert.IsSubsetOf(tiles.Distinct(), b.compatible_fields);
            Assert.AreEqual(1, b.ports.Count(p => p.port_type == "Output"));
        }

        [Test]
        public void DeuteriumExtractor_MakesDeuteriumOneASecond_AfterTheTutorial()
        {
            var b = _buildings["deuterium_extractor"];
            CollectionAssert.AreEqual(new[] { "extract_deuterium" }, b.supported_recipes);
            var r = _recipes["extract_deuterium"];
            Assert.AreEqual("deuterium", r.output_item);
            Assert.IsEmpty(r.inputs);
            Assert.AreEqual(1f, r.collector_seconds, 1e-4f);
            Assert.AreEqual(r.base_craft_time, r.collector_seconds, 1e-4f);

            var node = _research["deuterium_extraction"];
            Assert.AreEqual(node.id, b.required_research);
            Assert.AreEqual(node.id, r.required_research);
            // After CNO Cycle (owner 2026-12-06; was after Stellar Fusion at 25K): a one-step Deuterium source belongs
            // with the first-fusion elements, and research never costs less than its prerequisite.
            CollectionAssert.AreEquivalent(new[] { "cno_cycle" }, node.prerequisites);
            Assert.GreaterOrEqual(node.cost_base_currency, _research["cno_cycle"].cost_base_currency * 1.05);
            Assert.Greater(node.duration_seconds, 120f, "takes longer than CNO Cycle's 2 min");
            CollectionAssert.Contains(node.unlocks_buildings, "deuterium_extractor");
            CollectionAssert.Contains(node.unlocks_recipes, "extract_deuterium");
        }

        [TestCase("nucleon_harvester", 10f, 50f)]     // does a Strong Force Combiner's job
        [TestCase("deuterium_extractor", 40f, 170f)]  // does two Combiners' and an Atom Generator's job
        public void HarvestersThatReplaceCrafters_DrawPower(string id, float l1, float l4)
        {
            // Owner 2026-12-06: they take the jobs of powered buildings, so they are not free to run.
            var b = _buildings[id];
            Assert.IsTrue(b.requires_power, id);
            Assert.AreEqual(l1, b.base_power_cost_ev, 1e-4f);
            Assert.AreEqual(l4, b.upgrade_levels.Single(u => u.level == 4).power_cost_ev, 1e-4f);
            float last = b.base_power_cost_ev;
            foreach (var u in b.upgrade_levels.OrderBy(u => u.level))
            {
                Assert.Greater(u.power_cost_ev, last, $"{id} Lv{u.level} draws more than the level below");
                last = u.power_cost_ev;
            }
        }

        [Test]
        public void PlainHarvester_StaysUnpowered()
        {
            Assert.IsFalse(_buildings["harvester"].requires_power, "the plain Harvester is the free start of every chain");
        }

        [Test]
        public void PhotonField_YieldsGammaPhotons_ForSaleAfterMidElements()
        {
            var f = _gd.fields.Single(x => x.id == "photon_field");
            Assert.AreEqual("Photon", f.field_type);
            CollectionAssert.AreEqual(new[] { "gamma_photon" }, f.drops.Select(d => d.item));
            Assert.AreEqual("mid_elements", f.purchase_research);
            // Known to the Physics site (so the Build menu sells it and saved fields restore), but none spawn.
            var ov = _gd.sites.Single(s => s.id == "site_origin").field_overrides.Single(o => o.field == "photon_field");
            Assert.AreEqual(0f, ov.density_multiplier);

            var h = _buildings["harvester"];
            CollectionAssert.Contains(h.compatible_fields, "Photon");
            CollectionAssert.Contains(h.supported_recipes, "collect_photon");
            Assert.AreEqual("gamma_photon", _recipes["collect_photon"].output_item);
        }

        [Test]
        public void Plasma_MadeInTheAtomGenerator_AndBurnsMagnesiumToArgon()
        {
            var p = _recipes["plasma"];
            CollectionAssert.AreEquivalent(new[] { "hydrogen", "gamma_photon" }, p.inputs.Select(i => i.item));
            CollectionAssert.Contains(_buildings["atomic_assembler"].supported_recipes, "plasma");
            Assert.AreEqual("mid_elements", p.required_research);
            foreach (var id in new[] { "fuse_magnesium", "fuse_silicon", "fuse_sulfur", "fuse_argon" })
                Assert.AreEqual(1, _recipes[id].inputs.Count(i => i.item == "plasma" && i.quantity == 1), id);
            // the Fusion Reactor's third slot (Part) carries it
            Assert.IsTrue(_recipes["fuse_argon"].inputs.Count <= 3);
        }
    }
}
