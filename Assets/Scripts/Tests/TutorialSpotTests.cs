using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// The Physics tutorial glows the owner's layout (2026-12-02): every placement step names fixed spots
    /// ("spot:&lt;key&gt;@x,y,r;..."), and placement starts the ghost turned the way the spot wants. These check the
    /// parser and, against game_data.json, that the layout fits the starting build area, sits on the starting fields,
    /// never overlaps, and that every powered building is in reach of a generator by the step that powers it.
    /// </summary>
    [TestFixture]
    public class TutorialSpotTests
    {
        [TearDown] public void ClearSpots() => TutorialRouteGuide.ClearActiveSpots();

        // ── Parser ───────────────────────────────────────────────────────────

        [Test]
        public void ParsesSeveralSpots_WithOrientation()
        {
            Assert.IsTrue(TutorialRouteGuide.TryParseSpots("spot:harvester@4,14,1;4,15,1", out var key, out var spots));
            Assert.AreEqual("harvester", key);
            Assert.AreEqual(2, spots.Count);
            Assert.AreEqual(new Vector2Int(4, 15), spots[1].Anchor);
            Assert.AreEqual(1, spots[1].Orientation);
        }

        [Test]
        public void OrientationDefaultsToZero()
        {
            Assert.IsTrue(TutorialRouteGuide.TryParseSpots("spot:basic_generator@5,13", out _, out var spots));
            Assert.AreEqual(0, spots[0].Orientation);
        }

        [TestCase("spot:harvester")]
        [TestCase("spot:@4,9")]
        [TestCase("spot:harvester@4")]
        [TestCase("spot:harvester@4,9,7")]
        [TestCase("power:harvester")]
        public void RejectsMalformed(string target) =>
            Assert.IsFalse(TutorialRouteGuide.TryParseSpots(target, out _, out _));

        [Test]
        public void ASpotIsAPlacementSuggestion() =>
            Assert.IsTrue(TutorialRouteGuide.IsPlacementSuggestion("spot:fusion_reactor@8,13,3", _ => false));

        [Test]
        public void Footprint_TurnsOnlyWhenTheBuildingTurns()
        {
            Assert.AreEqual(new Vector2Int(1, 2), TutorialRouteGuide.SpotFootprint(new Vector2Int(2, 1), true, 3));
            Assert.AreEqual(new Vector2Int(2, 1), TutorialRouteGuide.SpotFootprint(new Vector2Int(2, 1), true, 2));
            Assert.AreEqual(Vector2Int.one, TutorialRouteGuide.SpotFootprint(Vector2Int.one, false, 1), "a Harvester's r is its output");
        }

        [Test]
        public void ActiveOrientation_MatchesTheTappedSpot_OrTheFirst()
        {
            TutorialRouteGuide.SetActiveSpots("harvester", new[]
            {
                new TutorialRouteGuide.Spot(new Vector2Int(4, 9), 0),
                new TutorialRouteGuide.Spot(new Vector2Int(4, 14), 1),
            });
            Assert.IsTrue(TutorialRouteGuide.TryActiveOrientation("harvester", new Vector2Int(4, 14), out int r));
            Assert.AreEqual(1, r);
            Assert.IsTrue(TutorialRouteGuide.TryActiveOrientation("harvester", null, out r));
            Assert.AreEqual(0, r);
            Assert.IsFalse(TutorialRouteGuide.TryActiveOrientation("harvester", new Vector2Int(9, 9), out _), "not a spot");
            Assert.IsFalse(TutorialRouteGuide.TryActiveOrientation("basic_generator", null, out _), "another building");
            TutorialRouteGuide.ClearActiveSpots();
            Assert.IsFalse(TutorialRouteGuide.TryActiveOrientation("harvester", null, out _));
        }

        // ── The layout in game_data.json ─────────────────────────────────────

        [Serializable] class OnEnter { public string highlight_target; }
        [Serializable] class Step { public string id; public OnEnter on_enter; }
        [Serializable] class Level { public int level; public float influence_radius_tiles; }
        [Serializable] class Bld
        {
            public string id; public int[] footprint; public List<Port> ports; public bool requires_power;
            public float influence_radius_tiles; public bool is_power_source;
        }
        [Serializable] class Port { public string type; }
        [Serializable] class Fld { public string id; public int purchase_group_size; }
        [Serializable] class Root { public List<Step> tutorial_steps; public List<Bld> buildings; public List<Fld> fields; }

        static readonly Vector2Int[] StartingFields = { new(4, 9), new(5, 9), new(6, 8) };
        static readonly RectInt Demon = new(9, 9, 3, 3);

        static readonly string[] PlacementSteps =
        {
            "place_first_building", "place_quark_harvester", "place_sfc", "place_generator", "place_atom_generator",
            "place_quark_field_pair", "place_neutron_harvesters", "place_neutron_combiner", "place_fusion_reactor",
            "power_for_fusion", "place_carbon_reactor", "power_for_carbon_reactor",
        };

        class Placed { public string Step, Key; public RectInt Rect; public bool Field; }

        static List<Placed> Layout(out Root data)
        {
            data = JsonUtility.FromJson<Root>(File.ReadAllText(Path.Combine(Application.dataPath, "Data/game_data.json")));
            var bld = data.buildings.ToDictionary(b => b.id);
            var placed = new List<Placed>();
            foreach (var s in data.tutorial_steps.Where(s => PlacementSteps.Contains(s.id)))
            {
                Assert.IsTrue(TutorialRouteGuide.TryParseSpots(s.on_enter?.highlight_target, out var key, out var spots),
                    $"{s.id}: glows a fixed spot");
                bool field = !bld.ContainsKey(key);
                Vector2Int fp; bool turns;
                if (field)
                {
                    var f = data.fields.FirstOrDefault(x => x.id == key);
                    Assert.IsNotNull(f, $"{s.id}: '{key}' is a building or field id");
                    fp = new Vector2Int(Mathf.Max(1, f.purchase_group_size), 1); turns = true;
                }
                else
                {
                    var b = bld[key];
                    fp = new Vector2Int(b.footprint[0], b.footprint[1]); turns = b.ports != null && b.ports.Count > 0;
                }
                foreach (var sp in spots)
                {
                    var f2 = TutorialRouteGuide.SpotFootprint(fp, turns, sp.Orientation);
                    placed.Add(new Placed { Step = s.id, Key = key, Field = field, Rect = new RectInt(sp.Anchor, f2) });
                }
            }
            return placed;
        }

        static IEnumerable<Vector2Int> Cells(RectInt r)
        {
            for (int x = r.xMin; x < r.xMax; x++)
            for (int y = r.yMin; y < r.yMax; y++)
                yield return new Vector2Int(x, y);
        }

        [Test]
        public void EveryPlacementStep_GlowsASpot_InTheStartingBuildArea()
        {
            var placed = Layout(out _);
            Assert.AreEqual(PlacementSteps.Length, placed.Select(p => p.Step).Distinct().Count());
            foreach (var p in placed)
                foreach (var c in Cells(p.Rect))
                    Assert.IsTrue(BuildAreaRules.Contains(c.x, c.y, 0, 22, 22), $"{p.Step}: {c} is outside the 14x14 start");
        }

        [Test]
        public void Harvesters_SitOnFields_AndNothingElseOverlaps()
        {
            var placed = Layout(out _);
            var fields = new HashSet<Vector2Int>(StartingFields);
            foreach (var p in placed.Where(p => p.Field)) foreach (var c in Cells(p.Rect)) Assert.IsTrue(fields.Add(c), $"{p.Step}: {c} is already a field");

            var taken = new Dictionary<Vector2Int, string>();
            foreach (var c in Cells(Demon)) taken[c] = "Maxwell's Demon";
            foreach (var p in placed.Where(p => !p.Field))
                foreach (var c in Cells(p.Rect))
                {
                    if (p.Key == "harvester") Assert.IsTrue(fields.Contains(c), $"{p.Step}: the Harvester at {c} is not on a field");
                    else Assert.IsFalse(fields.Contains(c), $"{p.Step}: {c} is a field");
                    Assert.IsFalse(taken.TryGetValue(c, out var who), $"{p.Step}: {c} overlaps {who}");
                    taken[c] = p.Step;
                }
        }

        [Test]
        public void EveryPoweredBuilding_IsInReach_ByTheStepThatPowersIt()
        {
            // A building may go down before its generator (the Fusion Reactor, then power_for_fusion): it must be in
            // reach of a Lv1 generator spot placed by the next generator step at the latest.
            var placed = Layout(out var data);
            var bld = data.buildings.ToDictionary(b => b.id);
            float radius = bld["basic_generator"].influence_radius_tiles;
            var generators = new List<RectInt>();
            var waiting = new List<Placed>();

            void CheckWaiting()
            {
                foreach (var p in waiting)
                    Assert.IsTrue(generators.Any(g => PowerCoverageMath.FootprintWithinRadius(
                            g.xMin, g.yMin, g.xMax - 1, g.yMax - 1, p.Rect.xMin, p.Rect.yMin, p.Rect.xMax - 1, p.Rect.yMax - 1, radius)),
                        $"{p.Step}: {p.Key} at {p.Rect.position} has no generator in reach");
                waiting.Clear();
            }

            foreach (var p in placed)
            {
                if (p.Key == "basic_generator") { generators.Add(p.Rect); CheckWaiting(); }
                else if (!p.Field && bld[p.Key].requires_power) waiting.Add(p);
            }
            CheckWaiting();
        }
    }
}
