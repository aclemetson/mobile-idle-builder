using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using State = MobileIdleBuilder.TelemetryService.BuildingState;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// The beta events that go to our own store only (#567, live balance loop step 2): Unity must never see them or
    /// the extra snapshot fields, and the session, research and jam figures must mean what the review job reads.
    /// </summary>
    [TestFixture]
    public class TelemetryStudioTests
    {
        class Sink : IAnalyticsSink
        {
            public readonly List<(string name, IDictionary<string, object> p)> Events = new();
            public int Flushes;
            public bool StartCollection() => true;
            public bool StopCollection() => true;
            public bool RecordEvent(string name, IDictionary<string, object> p) { Events.Add((name, p)); return true; }
            public bool Flush() { Flushes++; return true; }
            public string Describe() => "test";
            public IDictionary<string, object> Last(string name) => Events.Last(e => e.name == name).p;
            public int Count(string name) => Events.Count(e => e.name == name);
        }

        GameObject _go;
        TelemetryService _svc;
        Sink _unity, _studio;

        [SetUp]
        public void SetUp()
        {
            _go     = new GameObject("TelemetryStudioTests");
            _svc    = _go.AddComponent<TelemetryService>();
            _unity  = new Sink();
            _studio = new Sink();
            _svc.SetStudioSinkForTesting(_studio);
        }

        [TearDown]
        public void TearDown() => UnityEngine.Object.DestroyImmediate(_go);

        void RecordEveryStudioEvent()
        {
            _svc.BeginSessionForTesting();
            _svc.RecordOfflineReturn(new IdleCollectionResult { ElapsedSeconds = 100, CappedSeconds = 60, MaxSeconds = 60, EntropyEarned = 5 }, false);
            _svc.RecordShopUpgrade("quick_hands", 2, 10, 5);
            _svc.RecordCrystals(5, "login", "", 5);
            _svc.RecordRecipeSet("combiner", "proton", false);
            _svc.RecordBuildingUpgraded("combiner", "speed", 2, 100);
            _svc.RecordFieldBought("up_quark", 1, 100);
            _svc.RecordResearchStarted("recombination_i", 10, 20, 30, false);
            _svc.RecordDailyClaimed(1, 5, 500, 0);
            _svc.RecordAchievementClaimed("prog_first_craft", "Progression", 5, 0);
            _svc.RecordCyclotron(0.5f, 4, 2, 2f, 0);
            _svc.RecordWorldTaskStage("stage_1", 1, 5);
            _svc.RecordShopOpened("SpeedUps", "hud");
            _svc.RecordGameLoaded(4.2f, new TelemetryService.PerfSample { Buildings = 3, World = "physics" });
            _svc.OnBackgrounded("pause", DateTime.UtcNow);
        }

        [Test]
        public void StudioEvents_ReachOurStore_AndNeverUnity()
        {
            _svc.StartForTesting(_unity, "beta_closed", "p1");
            RecordEveryStudioEvent();

            Assert.IsEmpty(_unity.Events, "Unity has no schema for these and marks them invalid");
            CollectionAssert.AreEquivalent(TelemetryEvents.StudioOnly, _studio.Events.Select(e => e.name).Distinct());
            foreach (var (name, p) in _studio.Events)
            {
                Assert.AreEqual("p1", p["player_id"], name);
                Assert.AreEqual("beta_closed", p["collection_phase"], name);
                Assert.AreEqual(32, ((string)p["session_id"]).Length, name);
            }
        }

        [Test]
        public void StudioEvents_AreNotSent_WithoutCollection()
        {
            _svc.SetSinkForTesting(_unity);
            RecordEveryStudioEvent();
            Assert.IsEmpty(_studio.Events, "held until the analytics flag and the player's consent are known");
            Assert.IsEmpty(_unity.Events);
        }

        [Test]
        public void SharedEvents_ReachBoth_AndUnityGetsNoExtraFields()
        {
            _svc.StartForTesting(_unity);
            _svc.RecordTier(3);
            Assert.AreEqual(3, _unity.Last("tier_reached")["tier"]);
            Assert.AreEqual(3, _studio.Last("tier_reached")["tier"]);
            Assert.IsFalse(_unity.Last("tier_reached").ContainsKey("session_id"), "not a registered field");
        }

        [Test]
        public void EventLists_HaveNoOverlapOrDuplicates()
        {
            var all = TelemetryEvents.All.ToList();
            Assert.AreEqual(all.Count, all.Distinct().Count());
        }

        [Test]
        public void SessionEnd_IsSentOncePerBackground_WithTheTotalSoFar()
        {
            _svc.StartForTesting(_unity);
            _svc.NoteLaunch(true, null);
            _svc.BeginSessionForTesting();
            Assert.AreEqual(true, _studio.Last("session_start")["new_install"]);
            Assert.AreEqual(-1L, _studio.Last("session_start")["seconds_away"]);

            var t = new DateTime(2027, 1, 18, 12, 0, 0, DateTimeKind.Utc);
            for (int i = 0; i < 10; i++) _svc.StudioFrame(1f, true);
            _svc.RecordTutorialStep("place_combiner", 4);
            _svc.OnBackgrounded("pause", t);
            _svc.OnBackgrounded("quit", t);
            Assert.AreEqual(1, _studio.Count("session_end"), "pause then quit is one end");
            Assert.AreEqual(10L, _studio.Last("session_end")["length_sec"]);
            Assert.AreEqual("place_combiner", _studio.Last("session_end")["last_tutorial_step"]);
            Assert.AreEqual(1, _studio.Flushes);

            string session = (string)_studio.Last("session_start")["session_id"];
            _svc.OnForegrounded(t.AddMinutes(5));
            for (int i = 0; i < 5; i++) _svc.StudioFrame(1f, true);
            _svc.OnBackgrounded("pause", t.AddMinutes(6));
            Assert.AreEqual(session, _studio.Last("session_end")["session_id"], "a short trip away is the same session");
            Assert.AreEqual(15L, _studio.Last("session_end")["length_sec"]);

            _svc.OnForegrounded(t.AddMinutes(6 + 45));
            Assert.AreEqual(2, _studio.Count("session_start"));
            Assert.AreEqual(45L * 60, _studio.Last("session_start")["seconds_away"]);
            Assert.AreEqual(false, _studio.Last("session_start")["new_install"]);
            Assert.AreNotEqual(session, _studio.Last("session_start")["session_id"]);
        }

        [Test]
        public void FrameRate_IgnoresLoading_AndReportsTheWorstWindow()
        {
            _svc.StartForTesting(_unity);
            _svc.BeginSessionForTesting();
            for (int i = 0; i < 10; i++) _svc.StudioFrame(0.5f, false);   // loading: 2 fps, not counted
            for (int i = 0; i < 330; i++) _svc.StudioFrame(1f / 60f, true);
            for (int i = 0; i < 110; i++) _svc.StudioFrame(1f / 20f, true);
            _svc.OnBackgrounded("pause", DateTime.UtcNow);
            var p = _studio.Last("session_end");
            Assert.That((double)p["fps_low"], Is.InRange(19d, 25d));
            Assert.That((double)p["fps_avg"], Is.InRange(35d, 45d));
        }

        [Test]
        public void SessionEnd_TiesTheSlowestWindow_ToTheFactoryAndThePhone()
        {
            _svc.StartForTesting(_unity);
            var probe = new TelemetryService.PerfSample { Buildings = 10, World = "physics", HeapMb = 40, Thermal = 0, Battery = 80 };
            _svc.PerfProbeForTesting = () => probe;
            _svc.BeginSessionForTesting();

            for (int i = 0; i < 330; i++) _svc.StudioFrame(1f / 60f, true);   // fast, small factory
            probe = new TelemetryService.PerfSample { Buildings = 120, World = "chemistry", HeapMb = 55, Thermal = 2, Battery = 74 };
            for (int i = 0; i < 110; i++) _svc.StudioFrame(1f / 20f, true);   // slow, big factory, phone hot
            probe = new TelemetryService.PerfSample { Buildings = 60, World = "physics", HeapMb = 50, Thermal = 1, Battery = 71 };
            for (int i = 0; i < 330; i++) _svc.StudioFrame(1f / 60f, true);
            _svc.NoteLowMemory();
            _svc.OnBackgrounded("pause", DateTime.UtcNow);

            var p = _studio.Last("session_end");
            Assert.AreEqual(120L, p["fps_low_buildings"], "the factory size when it ran slowest");
            Assert.AreEqual("chemistry", p["fps_low_world"]);
            Assert.AreEqual(120L, p["buildings_max"]);
            Assert.AreEqual(55d, p["heap_peak_mb"]);
            Assert.AreEqual(2L, p["thermal_max"]);
            Assert.AreEqual(1L, p["low_memory"]);
            Assert.AreEqual(80L, p["battery_start"]);
            Assert.AreEqual(71L, p["battery_end"]);
            Assert.AreEqual(false, p["on_charger"]);
        }

        [Test]
        public void SessionFigures_StartOverWithANewSession()
        {
            _svc.StartForTesting(_unity);
            var probe = new TelemetryService.PerfSample { Buildings = 50, World = "physics", HeapMb = 60, Thermal = 3, Battery = 90, OnCharger = true };
            _svc.PerfProbeForTesting = () => probe;
            _svc.BeginSessionForTesting();
            for (int i = 0; i < 110; i++) _svc.StudioFrame(1f / 20f, true);
            _svc.NoteLowMemory();
            var t = new DateTime(2027, 1, 18, 12, 0, 0, DateTimeKind.Utc);
            _svc.OnBackgrounded("pause", t);

            probe = new TelemetryService.PerfSample { Buildings = 5, World = "biology", HeapMb = 30, Thermal = 0, Battery = 60 };
            _svc.OnForegrounded(t.AddHours(2));   // a new session
            _svc.OnBackgrounded("pause", t.AddHours(2.1));

            var p = _studio.Last("session_end");
            Assert.AreEqual(-1L, p["fps_low_buildings"], "no full window in this session");
            Assert.AreEqual(5L, p["buildings_max"]);
            Assert.AreEqual(0L, p["thermal_max"]);
            Assert.AreEqual(0L, p["low_memory"]);
            Assert.AreEqual(60L, p["battery_start"]);
            Assert.AreEqual(false, p["on_charger"]);
        }

        [Test]
        public void GameLoaded_SaysHowLongTheLaunchTook()
        {
            _svc.StartForTesting(_unity);
            _svc.RecordGameLoaded(6.06f, new TelemetryService.PerfSample { Buildings = 42, World = "chemistry" });
            var p = _studio.Last("game_loaded");
            Assert.AreEqual(6.1d, p["load_sec"]);
            Assert.AreEqual(42L, p["buildings"]);
            Assert.AreEqual("chemistry", p["world_id"]);
            Assert.IsEmpty(_unity.Events, "studio only");
        }

        [Test]
        public void ThermalLevels_ShareOneScale()
        {
            Assert.AreEqual(-1, DevicePerf.FromIos(-1));
            Assert.AreEqual(0, DevicePerf.FromIos(0));
            Assert.AreEqual(2, DevicePerf.FromIos(2));
            Assert.AreEqual(3, DevicePerf.FromIos(3));
            Assert.AreEqual(-1, DevicePerf.FromAndroid(-1));
            Assert.AreEqual(1, DevicePerf.FromAndroid(1));
            Assert.AreEqual(3, DevicePerf.FromAndroid(3), "severe");
            Assert.AreEqual(3, DevicePerf.FromAndroid(6), "shutdown is still the top of our scale");
        }

        [Test]
        public void SecondsSince_HandlesMissingAndFutureTimes()
        {
            var now = new DateTime(2027, 1, 18, 12, 0, 0, DateTimeKind.Utc);
            Assert.AreEqual(-1, TelemetryService.SecondsSince(null, now));
            Assert.AreEqual(-1, TelemetryService.SecondsSince("not a date", now));
            Assert.AreEqual(3600, TelemetryService.SecondsSince(now.AddHours(-1).ToString("o"), now));
            Assert.AreEqual(0, TelemetryService.SecondsSince(now.AddHours(1).ToString("o"), now));
        }

        [Test]
        public void ResearchStarted_SaysWhetherThePlayerWaitedOnMoneyOrTheTimer()
        {
            _svc.StartForTesting(_unity);
            _svc.BeginSessionForTesting();
            _svc.NoteLabs(true);
            _svc.NoteAffordable("a");                                       // could pay, but the lab is busy
            for (int i = 0; i < 100; i++) _svc.StudioFrame(1f, true);
            _svc.NoteLabs(false);
            for (int i = 0; i < 3; i++) _svc.StudioFrame(1f, true);
            _svc.RecordResearchStarted("a", 10, 50, 60, false);
            Assert.AreEqual(103L, _studio.Last("research_started")["affordable_sec"]);
            Assert.AreEqual(3L,   _studio.Last("research_started")["lab_free_sec"]);

            _svc.NoteLabs(false);
            for (int i = 0; i < 40; i++) _svc.StudioFrame(1f, true);
            _svc.NoteAffordable("b");                                       // the lab stood empty until the money came
            _svc.RecordResearchStarted("b", 10, 10, 60, false);
            Assert.AreEqual(0L,  _studio.Last("research_started")["affordable_sec"]);
            Assert.AreEqual(40L, _studio.Last("research_started")["lab_free_sec"]);
        }

        [Test]
        public void SnapshotTimes_Are1_3_5_10_ThenEvery5Minutes()
        {
            float t = 0f;
            var at = new List<float>();
            for (int i = 0; i < 6; i++) { t += TelemetryService.SnapshotDelay(i); at.Add(t / 60f); }
            CollectionAssert.AreEqual(new[] { 1f, 3f, 5f, 10f, 15f, 20f }, at);
        }

        [Test]
        public void Crafts_IsFalseForBuildingsWithoutRecipes()
        {
            var all = Resources.Load<BuildingDatabaseSO>("BuildingDatabase").allBuildings;
            int Type(string id) => System.Array.Find(all, b => b != null && b.id == id).buildingId;
            foreach (var id in new[] { "basic_generator", "power_relay", "storage", "spring" })
                Assert.IsFalse(TelemetryService.Crafts(Type(id)), id);
            foreach (var id in new[] { "strong_force_combiner", "atomic_assembler", "electrolyzer", "fusion_reactor" })
                Assert.IsTrue(TelemetryService.Crafts(Type(id)), id);
        }

        [Test]
        public void Classify_NamesTheFirstReasonABuildingIsStuck()
        {
            Assert.AreEqual(State.NoRecipe,  TelemetryService.Classify(false, 0, 20, 1f, false, false, false));
            Assert.AreEqual(State.Blocked,   TelemetryService.Classify(true, 20, 20, 0f, true, false, false), "a full output comes first");
            Assert.AreEqual(State.Unpowered, TelemetryService.Classify(true, 0, 20, 0f, true, true, true));
            Assert.AreEqual(State.Starved,   TelemetryService.Classify(true, 0, 20, 1f, true, false, false));
            Assert.AreEqual(State.Running,   TelemetryService.Classify(true, 0, 20, 1f, true, true, true));
            Assert.AreEqual(State.Running,   TelemetryService.Classify(true, 0, 20, 1f, false, false, false), "a harvester has no inputs");
            Assert.AreEqual(State.Running,   TelemetryService.Classify(true, 0, 20, 1f, true, false, true), "mid-craft");
        }

        [Test]
        public void SurplusShare_StaysBetween0And1()
        {
            Assert.AreEqual(0.25, TelemetryService.SurplusShare(100, 25), 1e-9);
            Assert.AreEqual(0d, TelemetryService.SurplusShare(0, 25));
            Assert.AreEqual(1d, TelemetryService.SurplusShare(100, 250));
        }

        [Test]
        public void ZeroCrystals_SendNothing()
        {
            _svc.StartForTesting(_unity);
            _svc.RecordCrystals(0, "cyclotron", "", 10);
            Assert.AreEqual(0, _studio.Count("crystals_changed"));
        }

        [Test]
        public void DevCoverage_ListsWhatHasNotFired()
        {
            _svc.StartForTesting(_unity);
            _svc.RecordTier(2);
            _svc.RecordTier(3);
            string text = _svc.DevCoverage();
            StringAssert.Contains("tier_reached x2", text);
            StringAssert.Contains("offline_return", text.Split('\n')[1]);
            StringAssert.Contains("tier=3", _svc.DevLog(1));
        }
    }
}
