using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Research split (#641, r1): every research is Main or Improvement (scripts/research_tracks.py), the Research
    /// panel shows the two on their own tabs, and improvements run on the 15 min x2 ladder.
    /// </summary>
    [TestFixture]
    public class ResearchTrackTests
    {
        static readonly string[] Roman = { "i", "ii", "iii", "iv", "v" };

        // The improvement lines (scripts/research_tracks.py, 2026-12-01): line -> its level ids, level 1 first.
        static readonly Dictionary<string, string[]> Lines = new()
        {
            ["transportation"] = Enumerable.Range(1, 10).Select(n => "transportation_" + n).ToArray(),
            ["containment"]    = Enumerable.Range(1, 5).Select(n => n == 1 ? "surplus_containment" : "surplus_containment_" + Roman[n - 1]).ToArray(),
            ["overpasses"]     = Enumerable.Range(1, 5).Select(n => n == 1 ? "overpasses" : "overpasses_" + Roman[n - 1]).ToArray(),
            ["appraisal"]      = Enumerable.Range(1, 10).Select(n => "appraisal_" + n).ToArray(),
            ["expansion"]      = Enumerable.Range(1, 4).Select(n => "grid_expansion_" + n).ToArray(),
            // P6 (2026-12-02): one Grid Expansion line per world.
            ["expansion_chemistry"]   = Enumerable.Range(1, 4).Select(n => "grid_expansion_chemistry_" + n).ToArray(),
            ["expansion_biology"]     = Enumerable.Range(1, 4).Select(n => "grid_expansion_biology_" + n).ToArray(),
            ["expansion_engineering"] = Enumerable.Range(1, 4).Select(n => "grid_expansion_engineering_" + n).ToArray(),
            ["atp_reserves"]          = Enumerable.Range(1, 5).Select(n => "atp_reserves_" + n).ToArray(),
            ["fusion_stacking"]       = Enumerable.Range(1, 4).Select(n => "fusion_stacking_" + n).ToArray(),   // lattice L3
            ["spallation_stacking"]   = Enumerable.Range(1, 4).Select(n => "spallation_stacking_" + n).ToArray(), // lattice L4
            ["decay_stacking"]        = Enumerable.Range(1, 4).Select(n => "decay_stacking_" + n).ToArray(),
            ["preventive_maintenance"] = Enumerable.Range(1, 3).Select(n => "preventive_maintenance_" + n).ToArray(),   // crew wear (C6c)
        };

        static IEnumerable<string> Improvements => Lines.Values.SelectMany(x => x).Append("gas_compression").Append("belt_filters");

        ResearchSO[] _research;

        [OneTimeSetUp]
        public void Load()
        {
            _research = Resources.Load<ResearchDatabaseSO>("ResearchDatabase")?.allResearch?.Where(r => r != null).ToArray();
            Assert.IsNotNull(_research, "ResearchDatabase missing: run Import Game Data");
        }

        ResearchSO Get(string id) => _research.Single(r => r.id == id);

        // ── Parse ─────────────────────────────────────────────────────────────

        [TestCase(null, ResearchTrack.Main)]
        [TestCase("", ResearchTrack.Main)]
        [TestCase("main", ResearchTrack.Main)]
        [TestCase("improvement", ResearchTrack.Improvement)]
        [TestCase("Improvement", ResearchTrack.Improvement)]
        public void TryParse_KnownValues(string value, ResearchTrack expected)
        {
            Assert.IsTrue(ResearchTracks.TryParse(value, out var track));
            Assert.AreEqual(expected, track);
        }

        [Test]
        public void TryParse_UnknownValue_FailsAsMain()
        {
            Assert.IsFalse(ResearchTracks.TryParse("boost", out var track));
            Assert.AreEqual(ResearchTrack.Main, track);
        }

        // ── Data ──────────────────────────────────────────────────────────────

        [Test]
        public void Improvements_AreExactlyTheLines()
        {
            var tagged = _research.Where(r => r.track == ResearchTrack.Improvement).Select(r => r.id).OrderBy(x => x);
            CollectionAssert.AreEqual(Improvements.OrderBy(x => x), tagged);
            Assert.AreEqual(68, tagged.Count(), "35 + 3 world Grid Expansion lines of 4 (P6; Engineering is the one crew world since C2a) + 5 ATP Reserves + 3 stacking lines of 4 + 3 Preventive Maintenance (C6c) + Belt Filters");
        }

        [Test]
        public void LineTimers_FifteenMinutesTimesOnePointThree_CappedAtFourHours()
        {
            foreach (var line in Lines.Values)
                for (int n = 1; n <= line.Length; n++)
                {
                    int want = (int)Math.Min(4 * 3600, Math.Round(15 * 60 * Math.Pow(1.3, n - 1)));
                    Assert.AreEqual(want, Get(line[n - 1]).durationSeconds, line[n - 1]);
                }
            Assert.AreEqual(15 * 60, Get("gas_compression").durationSeconds);
            Assert.AreEqual(15 * 60, Get("belt_filters").durationSeconds);
            Assert.AreEqual(9544, Get("transportation_10").durationSeconds, "level 10 is about 2.7 h");
        }

        [Test]
        public void LinePrices_StartWhereTheOldNodesDid_AndRiseEveryLevel()
        {
            Assert.AreEqual(81_600, Get("transportation_1").costBaseCurrency);
            Assert.AreEqual(81_600, Get("appraisal_1").costBaseCurrency);
            Assert.AreEqual(600_000, Get("overpasses").costBaseCurrency);
            Assert.AreEqual(1_500, Get("grid_expansion_1").costBaseCurrency, "cheap: the map starts at 12x12");
            Assert.AreEqual(5_610_000, Get("appraisal_10").costBaseCurrency, "x1.6 a level");
            foreach (var line in Lines.Values)
                for (int n = 1; n < line.Length; n++)
                {
                    Assert.Greater(Get(line[n]).costBaseCurrency, Get(line[n - 1]).costBaseCurrency, line[n]);
                    CollectionAssert.Contains(Get(line[n]).prerequisites.Select(p => p.id).ToList(), line[n - 1],
                        $"{line[n]} follows {line[n - 1]}");
                }
        }

        [Test]
        public void LineEffects_MatchTheirLine()
        {
            float Sum(string line, ResearchEffectType type) =>
                Lines[line].Sum(id => Get(id).effects.Where(e => e.type == type).Sum(e => e.value));
            Assert.AreEqual(2f, Sum("transportation", ResearchEffectType.ConveyorSpeed), 1e-5f, "x3 belts at X");
            Assert.AreEqual(5f, Sum("containment", ResearchEffectType.CapacityLevel), 1e-5f, "capacity level 6 at V");
            Assert.AreEqual(12f, Sum("overpasses", ResearchEffectType.OverpassSpan), 1e-5f, "12 tiles at V");
            Assert.AreEqual(2f, Sum("appraisal", ResearchEffectType.ItemValue), 1e-5f, "x3 value at X");
            Assert.AreEqual(4f, Sum("expansion", ResearchEffectType.BuildArea), 1e-5f, "the whole 20x20 at IV");
        }

        [Test]
        public void ChemistryCycles_AreMain()
        {
            foreach (var id in new[] { "water_cycle", "carbon_cycle", "nitrogen_cycle", "methanol_cycle", "photosynthesis" })
                Assert.AreEqual(ResearchTrack.Main, Get(id).track, id);
        }

        [Test]
        public void Tutorial_NeverAsksForAnImprovement()
        {
            // The tutorial list has no track tabs; an improvement there would also stall it for 15 min or more.
            string json = File.ReadAllText(Path.Combine(Application.dataPath, "Data", "game_data.json"));
            int start = json.IndexOf("\"tutorial_steps\"", System.StringComparison.Ordinal);
            int end = json.IndexOf("\"_world_tutorials_note\"", start, System.StringComparison.Ordinal);
            Assert.Greater(start, 0); Assert.Greater(end, start);
            string steps = json.Substring(start, end - start);
            foreach (var id in Improvements)
                StringAssert.DoesNotContain($"\"{id}\"", steps, $"a tutorial step points at improvement {id}");
        }

        // ── Panel filter ──────────────────────────────────────────────────────

        static ResearchSO Node(string id, string world, ResearchTrack track)
        {
            var r = ScriptableObject.CreateInstance<ResearchSO>();
            r.id = id; r.world = world; r.track = track;
            return r;
        }

        [Test]
        public void Shows_FiltersByWorldAndTrack()
        {
            var main  = Node("m", WorldGate.Physics, ResearchTrack.Main);
            var boost = Node("b", WorldGate.Physics, ResearchTrack.Improvement);
            var chem  = Node("c", WorldGate.Chemistry, ResearchTrack.Main);

            Assert.IsTrue(ResearchPanelSubController.Shows(main, WorldGate.Physics, ResearchTrack.Main, true, null));
            Assert.IsFalse(ResearchPanelSubController.Shows(boost, WorldGate.Physics, ResearchTrack.Main, true, null));
            Assert.IsTrue(ResearchPanelSubController.Shows(boost, WorldGate.Physics, ResearchTrack.Improvement, true, null));
            Assert.IsFalse(ResearchPanelSubController.Shows(main, WorldGate.Physics, ResearchTrack.Improvement, true, null));
            Assert.IsFalse(ResearchPanelSubController.Shows(chem, WorldGate.Physics, ResearchTrack.Main, true, null));

            foreach (var r in new[] { main, boost, chem }) UnityEngine.Object.DestroyImmediate(r);
        }

        [Test]
        public void Shows_NoTrackTabs_ShowsBothTracks()
        {
            // During the tutorial, or in a world with no improvements, there is one list.
            var boost = Node("b", WorldGate.Physics, ResearchTrack.Improvement);
            Assert.IsTrue(ResearchPanelSubController.Shows(boost, WorldGate.Physics, ResearchTrack.Main, false, null));
            UnityEngine.Object.DestroyImmediate(boost);
        }

        [Test]
        public void Shows_TutorialTarget_AlwaysShows()
        {
            var chem = Node("c", WorldGate.Chemistry, ResearchTrack.Main);
            Assert.IsTrue(ResearchPanelSubController.Shows(chem, WorldGate.Physics, ResearchTrack.Improvement, true, "c"));
            UnityEngine.Object.DestroyImmediate(chem);
        }

        [Test]
        public void TreeHighlight_WithAHiddenPrerequisite_DoesNotThrow()
        {
            // Transportation I needs Automation I, which the Improvements tab hides. The highlight walk looked the
            // prerequisite up in the shown list and threw, leaving the tree half-built and panned off-screen.
            var shown = new[] { Get("transportation_1"), Get("transportation_2"), Get("surplus_containment") };
            var hot = ResearchTreeView.HotSet(shown, "transportation_1");
            Assert.IsTrue(hot.Contains("transportation_2"), "what it unlocks lights up");
            Assert.IsTrue(hot.Contains("automation_i"), "the hidden prerequisite is still part of its chain");
            Assert.IsFalse(hot.Contains("surplus_containment"));
        }

        [Test]
        public void ImprovementsTab_CountsWhatCanStart()
        {
            Assert.AreEqual("Improvements", ResearchPanelSubController.ImprovementsTabText(0));
            Assert.AreEqual("Improvements (2)", ResearchPanelSubController.ImprovementsTabText(2));
        }
    }
}
