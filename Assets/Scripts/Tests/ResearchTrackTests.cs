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
        static readonly string[] Improvements =
        {
            "transportation_1", "transportation_2", "overpasses", "overpasses_ii", "surplus_containment", "gas_compression",
        };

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
        public void Improvements_AreExactlyTheBoostNodes()
        {
            var tagged = _research.Where(r => r.track == ResearchTrack.Improvement).Select(r => r.id).OrderBy(x => x);
            CollectionAssert.AreEqual(Improvements.OrderBy(x => x), tagged);
        }

        [Test]
        public void Improvements_FollowTheLadder()
        {
            // 15 min floor, x2 per improvement before it in its own chain (decided 2026-11-30).
            Assert.AreEqual(15 * 60, Get("transportation_1").durationSeconds);
            Assert.AreEqual(30 * 60, Get("transportation_2").durationSeconds);
            Assert.AreEqual(60 * 60, Get("overpasses").durationSeconds);
            Assert.AreEqual(120 * 60, Get("overpasses_ii").durationSeconds);
            Assert.AreEqual(15 * 60, Get("surplus_containment").durationSeconds);
            Assert.AreEqual(15 * 60, Get("gas_compression").durationSeconds);
            foreach (var r in _research.Where(r => r.track == ResearchTrack.Improvement))
                Assert.GreaterOrEqual(r.durationSeconds, 15 * 60, $"{r.id} is under the 15 min floor");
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

            foreach (var r in new[] { main, boost, chem }) Object.DestroyImmediate(r);
        }

        [Test]
        public void Shows_NoTrackTabs_ShowsBothTracks()
        {
            // During the tutorial, or in a world with no improvements, there is one list.
            var boost = Node("b", WorldGate.Physics, ResearchTrack.Improvement);
            Assert.IsTrue(ResearchPanelSubController.Shows(boost, WorldGate.Physics, ResearchTrack.Main, false, null));
            Object.DestroyImmediate(boost);
        }

        [Test]
        public void Shows_TutorialTarget_AlwaysShows()
        {
            var chem = Node("c", WorldGate.Chemistry, ResearchTrack.Main);
            Assert.IsTrue(ResearchPanelSubController.Shows(chem, WorldGate.Physics, ResearchTrack.Improvement, true, "c"));
            Object.DestroyImmediate(chem);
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
