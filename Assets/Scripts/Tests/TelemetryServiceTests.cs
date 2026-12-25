using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Verifies TelemetryService event construction against a recording sink: the gating contract
    /// (no events unless collecting), correct event names, and that every event carries the right
    /// params plus the player-id / collection-phase stamps. Uses the StartForTesting seam so no UGS,
    /// network, or ECS world is required.
    /// </summary>
    [TestFixture]
    public class TelemetryServiceTests
    {
        class RecordingSink : IAnalyticsSink
        {
            public int StartCount;
            public int FlushCount;

            /// <summary>Set false to simulate a backend that refuses everything (UGS down, not signed in).</summary>
            public bool Accept = true;

            public readonly List<(string name, IDictionary<string, object> p)> Events = new();

            public int StopCount;

            public bool StartCollection()
            {
                StartCount++;
                return Accept;
            }

            public bool StopCollection()
            {
                StopCount++;
                return Accept;
            }

            public bool RecordEvent(string eventName, IDictionary<string, object> parameters)
            {
                if (!Accept) return false;
                Events.Add((eventName, new Dictionary<string, object>(parameters)));
                return true;
            }

            public bool Flush()
            {
                FlushCount++;
                return Accept;
            }

            public string Describe() => "recording sink (test)";

            public IDictionary<string, object> First(string name) =>
                Events.Find(e => e.name == name).p;
        }

        [Test]
        public void IsCancelledRead_OnlyWhenEveryFaultIsAnAbortedRead()
        {
            var aborted = new System.IO.IOException("Win32 IO returned 995.", unchecked((int)0x80070000) | 995);
            var denied  = new System.IO.IOException("Win32 IO returned 5.", unchecked((int)0x80070000) | 5);
            var network = new System.Net.WebException("upload failed");

            Assert.IsTrue(TelemetryService.IsCancelledRead(new System.AggregateException(aborted)));
            Assert.IsFalse(TelemetryService.IsCancelledRead(new System.AggregateException(denied)));
            Assert.IsFalse(TelemetryService.IsCancelledRead(new System.AggregateException(network)));
            Assert.IsFalse(TelemetryService.IsCancelledRead(new System.AggregateException(aborted, network)),
                "A real failure alongside a cancelled read must still be reported");
        }

        // Unity's lifecycle callbacks are private by convention; drive them the way the engine would.
        static void InvokePrivate(object target, string method, params object[] args) =>
            target.GetType()
                  .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)
                  .Invoke(target, args);

        TelemetryService _svc;

        [SetUp]
        public void SetUp()
        {
            _svc = new GameObject(nameof(TelemetryService)).AddComponent<TelemetryService>();
        }

        [TearDown]
        public void TearDown()
        {
            if (_svc != null) Object.DestroyImmediate(_svc.gameObject);
        }

        // ── Gating ────────────────────────────────────────────────────────────

        [Test]
        public void Record_SendsNothingToSink_BeforeCollectionStarts()
        {
            var sink = new RecordingSink();
            _svc.SetSinkForTesting(sink);              // collection NOT started
            _svc.RecordTier(3);
            _svc.RecordMegastructureStage(1);
            Assert.IsEmpty(sink.Events, "nothing may reach the backend before the flag decision lands");
        }

        // ── Player consent (f2, #536) ─────────────────────────────────────────

        [Test]
        public void DecideStart_NeedsTheFlagAndTheConsent()
        {
            Assert.AreEqual(TelemetryService.StartDecision.Collect,   TelemetryService.DecideStart(true,  true));
            Assert.AreEqual(TelemetryService.StartDecision.NoConsent, TelemetryService.DecideStart(true,  false));
            Assert.AreEqual(TelemetryService.StartDecision.FlagOff,   TelemetryService.DecideStart(false, true));
            Assert.AreEqual(TelemetryService.StartDecision.FlagOff,   TelemetryService.DecideStart(false, false));
        }

        [Test]
        public void WithdrawingConsent_StopsCollection_AndNothingMoreIsSent()
        {
            var store = new PrivacyConsentTests.MemoryStore();
            PrivacyConsent.UseStoreForTests(store);
            try
            {
                PrivacyConsent.Set(personalisedAds: false, analytics: true);
                var sink = new RecordingSink();
                _svc.StartForTesting(sink);
                _svc.RecordTier(2);
                Assert.AreEqual(1, sink.Events.Count);

                PrivacyConsent.Set(personalisedAds: false, analytics: false);
                _svc.NotifyConsentChangedForTests();

                Assert.AreEqual(1, sink.StopCount, "withdrawn consent must stop the backend");
                Assert.IsFalse(_svc.IsCollecting);
                _svc.RecordTier(3);
                Assert.AreEqual(1, sink.Events.Count, "nothing may be sent after consent is withdrawn");
            }
            finally { PrivacyConsent.UseStoreForTests(null); }
        }

        [Test]
        public void ConsentGivenBeforeServicesAreReady_DoesNotStartCollection()
        {
            var store = new PrivacyConsentTests.MemoryStore();
            PrivacyConsent.UseStoreForTests(store);
            try
            {
                var sink = new RecordingSink();
                _svc.SetSinkForTesting(sink);
                PrivacyConsent.Set(personalisedAds: true, analytics: true);
                _svc.NotifyConsentChangedForTests();   // UGS not ready: StartIfEnabled has not run
                Assert.AreEqual(0, sink.StartCount, "collection starts only once UGS is ready (StartIfEnabled)");
                Assert.IsFalse(_svc.IsCollecting);
            }
            finally { PrivacyConsent.UseStoreForTests(null); }
        }

        // ── Pre-start buffering ───────────────────────────────────────────────
        // UGS auth + the Remote Config fetch take seconds, and gameplay is already running: an offline
        // research completion resolves in ResearchService.Start() on the first frame, long before
        // StartIfEnabled. Treating "not decided yet" as "disabled" silently dropped every one of them.

        [Test]
        public void EventRecordedBeforeStart_IsBuffered_NotDropped()
        {
            var sink = new RecordingSink();
            _svc.SetSinkForTesting(sink);
            _svc.RecordResearch("recombination_i");    // offline completion, during the startup window

            Assert.IsEmpty(sink.Events, "must not reach the backend before the flag is resolved");
            Assert.AreEqual(1, _svc.PreStartCount, "the event must be held, not dropped");
        }

        [Test]
        public void BufferedEvent_IsDrainedAndStamped_WhenCollectionStarts()
        {
            var sink = new RecordingSink();
            _svc.SetSinkForTesting(sink);
            _svc.RecordResearch("recombination_i");    // buffered: no player id or phase exists yet

            _svc.StartForTesting(sink, phase: "phase-x", playerId: "pid-9");

            var p = sink.First("research_completed");
            Assert.IsNotNull(p, "the offline research completion must reach the backend once collection starts");
            Assert.AreEqual("recombination_i", p["research_id"], "the value captured at record time is preserved");
            Assert.AreEqual("pid-9",   p["player_id"],        "stamps are applied at drain, when they are first known");
            Assert.AreEqual("phase-x", p["collection_phase"]);
            Assert.AreEqual(0, _svc.PreStartCount, "the buffer is emptied by the drain");
        }

        [Test]
        public void BufferedEvents_AreDiscardedUnsent_WhenAnalyticsIsDisabled()
        {
            // analytics.enabled defaults false in an EditMode test (no FeatureFlagService).
            Assert.IsFalse(FeatureFlags.AnalyticsEnabled, "guard: default must be off");

            var sink = new RecordingSink();
            _svc.SetSinkForTesting(sink);
            _svc.RecordResearch("recombination_i");
            Assert.AreEqual(1, _svc.PreStartCount);

            _svc.StartIfEnabled();                     // resolves the flag: disabled

            Assert.IsEmpty(sink.Events, "buffering must never leak data for a player who isn't being collected from");
            Assert.AreEqual(0, _svc.PreStartCount, "the buffer is discarded, not left to grow");
        }

        [Test]
        public void Record_IsTrulyInert_OnceAnalyticsIsKnownDisabled()
        {
            var sink = new RecordingSink();
            _svc.SetSinkForTesting(sink);
            _svc.StartIfEnabled();                     // flag resolves to disabled
            Assert.IsFalse(_svc.IsCollecting);

            _svc.RecordTier(3);                        // taps after the decision must not buffer

            Assert.IsEmpty(sink.Events);
            Assert.AreEqual(0, _svc.PreStartCount, "a disabled session must not accumulate events in memory");
        }

        [Test]
        public void PreStartBuffer_IsBounded()
        {
            var sink = new RecordingSink();
            _svc.SetSinkForTesting(sink);

            for (int i = 0; i < 200; i++) _svc.RecordTier(i);

            Assert.AreEqual(64, _svc.PreStartCount,
                "a launch that never reaches StartIfEnabled must not grow the buffer without bound");
        }

        [Test]
        public void StartIfEnabled_DoesNotCollect_WhenFlagDefaultsOff()
        {
            // No FeatureFlagService in an EditMode test → analytics.enabled resolves to its
            // compile-time default (false), so collection must stay off.
            Assert.IsFalse(FeatureFlags.AnalyticsEnabled, "guard: default must be off");
            _svc.StartIfEnabled();
            Assert.IsFalse(_svc.IsCollecting);
        }

        // ── Event construction ────────────────────────────────────────────────

        [Test]
        public void RecordPrestige_EmitsEventWithPreResetParamsAndStamps()
        {
            var sink = new RecordingSink();
            _svc.StartForTesting(sink, phase: "prestige-tuning-v1", playerId: "pid-123");

            _svc.RecordPrestige(runCount: 5, netWorthBefore: 1000f, prestigeCurrencyEarned: 50,
                                buildingCount: 12, highestTier: 4);

            var p = sink.First("prestige_completed");
            Assert.IsNotNull(p, "prestige_completed event must be recorded");
            Assert.AreEqual(5L,    p["run_count"]);
            Assert.AreEqual(1000d, (double)p["networth_before"], 1e-3); // double since #284
            Assert.AreEqual(50L,   p["prestige_currency_earned"]);
            Assert.AreEqual(12,    p["building_count"]);
            Assert.AreEqual(4,     p["highest_tier"]);
            Assert.IsTrue(p.ContainsKey("playtime_run_sec"));
            // Stamps present on every event
            Assert.AreEqual("pid-123",            p["player_id"]);
            Assert.AreEqual("prestige-tuning-v1", p["collection_phase"]);
        }

        [Test]
        public void RecordTier_EmitsTierEvent()
        {
            var sink = new RecordingSink();
            _svc.StartForTesting(sink, phase: "p", playerId: "u");
            _svc.RecordTier(7);

            var p = sink.First("tier_reached");
            Assert.IsNotNull(p);
            Assert.AreEqual(7, p["tier"]);
            Assert.AreEqual("p", p["collection_phase"]);
        }

        [Test]
        public void ResearchAndTier_CarryTheRunClock()
        {
            var sink = new RecordingSink();
            _svc.StartForTesting(sink, phase: "p", playerId: "u");
            _svc.RecordResearch("recombination_i");
            _svc.RecordTier(2);

            foreach (var name in new[] { "research_completed", "tier_reached" })
            {
                var p = sink.First(name);
                Assert.AreEqual(1L, p["run_count"], $"{name}: first run, no save");
                Assert.IsInstanceOf<long>(p["playtime_run_sec"], name);
            }
        }

        [Test]
        public void RecordWallReached_And_WorldUnlocked_EmitTheirEvents()
        {
            var sink = new RecordingSink();
            _svc.StartForTesting(sink, phase: "p", playerId: "u");
            _svc.RecordWallReached("hydrogen_cyanide");
            _svc.RecordWorldUnlocked("world_chemistry");

            var wall = sink.First("wall_reached");
            Assert.AreEqual("hydrogen_cyanide", wall["research_id"]);
            Assert.IsInstanceOf<double>(wall["networth"]);
            Assert.AreEqual(1L, wall["run_count"]);
            Assert.IsTrue(wall.ContainsKey("playtime_run_sec"));
            Assert.AreEqual("u", wall["player_id"]);

            var world = sink.First("world_unlocked");
            Assert.AreEqual("world_chemistry", world["world_id"]);
            Assert.IsInstanceOf<long>(world["playtime_total_sec"]);
            Assert.AreEqual(1L, world["run_count"]);
        }

        [Test]
        public void RunPlaytime_CountsFromThePrestigeStamp_AcrossSessions()
        {
            var save = new SaveData { playtimeSec = 500 };
            Assert.AreEqual(500L, RunPlaytime.Seconds(save, 7), "first run: the whole lifetime");

            save.prestigeCount = 2;
            Assert.AreEqual(7L, RunPlaytime.Seconds(save, 7), "a run from before the stamp: this session");

            PrestigeRunReset.ResetRun(save, 0);
            Assert.AreEqual(500L, save.currentRun.playtimeStartSec);
            save.playtimeSec = 1250;
            Assert.AreEqual(750L, RunPlaytime.Seconds(save, 7));
            Assert.AreEqual(3L, RunPlaytime.Seconds(null, 3));
        }

        [Test]
        public void RecordMegastructureStage_EmitsStageEvent()
        {
            var sink = new RecordingSink();
            _svc.StartForTesting(sink, phase: "p", playerId: "u");
            _svc.RecordMegastructureStage(3);

            var p = sink.First("megastructure_stage");
            Assert.IsNotNull(p);
            Assert.AreEqual(3, p["stage"]);
        }

        [Test]
        public void DevForceStart_StartsCollection_AndFlushPassesThrough()
        {
            var sink = new RecordingSink();
            _svc.SetSinkForTesting(sink);          // inject before starting
            _svc.DevForceStart();                   // dev path: starts without the flag
            Assert.IsTrue(_svc.IsCollecting);
            Assert.AreEqual(1, sink.StartCount);

            _svc.RecordTier(2);                     // events now flow
            Assert.IsNotNull(sink.First("tier_reached"));

            Assert.IsTrue(_svc.Flush());
            Assert.AreEqual(1, sink.FlushCount);
        }

        // ── Delivery: flush on background / quit ──────────────────────────────
        // UGS batches events in memory, so an event recorded seconds before the OS kills a
        // backgrounded app never uploads unless we flush at the lifecycle boundary.

        [Test]
        public void OnApplicationPause_Backgrounded_FlushesBufferedEvents()
        {
            var sink = new RecordingSink();
            _svc.StartForTesting(sink, phase: "p", playerId: "u");
            _svc.RecordTier(4);

            InvokePrivate(_svc, "OnApplicationPause", true);

            Assert.AreEqual(1, sink.FlushCount, "backgrounding must flush buffered events");
        }

        [Test]
        public void OnApplicationPause_Resumed_DoesNotFlush()
        {
            var sink = new RecordingSink();
            _svc.StartForTesting(sink, phase: "p", playerId: "u");

            InvokePrivate(_svc, "OnApplicationPause", false);

            Assert.AreEqual(0, sink.FlushCount, "returning to the foreground is not an upload boundary");
        }

        [Test]
        public void OnApplicationQuit_FlushesBufferedEvents()
        {
            var sink = new RecordingSink();
            _svc.StartForTesting(sink, phase: "p", playerId: "u");
            _svc.RecordTier(4);

            InvokePrivate(_svc, "OnApplicationQuit");

            Assert.AreEqual(1, sink.FlushCount);
        }

        [Test]
        public void OnApplicationFocus_Lost_FlushesBufferedEvents()
        {
            // The editor and standalone desktop fire focus-loss and NOT pause, so hooking pause alone
            // left editor-recorded events stranded in the SDK buffer until a later launch uploaded them.
            var sink = new RecordingSink();
            _svc.StartForTesting(sink, phase: "p", playerId: "u");
            _svc.RecordTier(4);

            InvokePrivate(_svc, "OnApplicationFocus", false);

            Assert.AreEqual(1, sink.FlushCount, "losing focus must flush buffered events");
        }

        [Test]
        public void OnApplicationFocus_Gained_DoesNotFlush()
        {
            var sink = new RecordingSink();
            _svc.StartForTesting(sink, phase: "p", playerId: "u");
            _svc.RecordTier(4);

            InvokePrivate(_svc, "OnApplicationFocus", true);

            Assert.AreEqual(0, sink.FlushCount, "regaining focus is not an upload boundary");
        }

        [Test]
        public void FocusLossThenPause_FlushesOnce()
        {
            // Android fires both when the app is backgrounded. The pending-event guard must collapse
            // them into a single upload rather than making a second, empty network call.
            var sink = new RecordingSink();
            _svc.StartForTesting(sink, phase: "p", playerId: "u");
            _svc.RecordTier(4);

            InvokePrivate(_svc, "OnApplicationFocus", false);
            InvokePrivate(_svc, "OnApplicationPause", true);

            Assert.AreEqual(1, sink.FlushCount, "the Android focus-then-pause pair must produce one upload");
        }

        [Test]
        public void Boundary_WithNothingRecorded_DoesNotFlush()
        {
            var sink = new RecordingSink();
            _svc.StartForTesting(sink, phase: "p", playerId: "u");   // collecting, but nothing recorded

            InvokePrivate(_svc, "OnApplicationFocus", false);
            InvokePrivate(_svc, "OnApplicationPause", true);
            InvokePrivate(_svc, "OnApplicationQuit");

            Assert.AreEqual(0, sink.FlushCount, "a session that recorded nothing must not hit the network");
        }

        [Test]
        public void FailedFlush_LeavesEventsPending_AndRetriesAtNextBoundary()
        {
            var sink = new RecordingSink();
            _svc.StartForTesting(sink, phase: "p", playerId: "u");
            _svc.RecordTier(4);

            sink.Accept = false;                                  // backend refuses the upload
            InvokePrivate(_svc, "OnApplicationFocus", false);
            Assert.AreEqual(1, sink.FlushCount, "the failing flush is still attempted");

            sink.Accept = true;                                   // backend recovers
            InvokePrivate(_svc, "OnApplicationPause", true);
            Assert.AreEqual(2, sink.FlushCount,
                "a failed flush must leave the events pending so the next boundary retries them");
        }

        [Test]
        public void Flush_WhenNotCollecting_ReturnsFalse_AndDoesNotTouchSink()
        {
            var sink = new RecordingSink();
            _svc.SetSinkForTesting(sink);          // collection NOT started

            Assert.IsFalse(_svc.Flush());
            Assert.AreEqual(0, sink.FlushCount);
        }

        // ── Delivery: a refusing backend must be visible, not silent ──────────

        [Test]
        public void DevStatus_ReportsRefusedEvents_WhenBackendRejectsThem()
        {
            var sink = new RecordingSink { Accept = false };   // UGS down / not signed in
            _svc.StartForTesting(sink, phase: "p", playerId: "u");

            _svc.RecordTier(1);
            _svc.RecordResearch("r");

            Assert.IsEmpty(sink.Events, "a refusing backend records nothing");

            string status = _svc.DevStatus();
            StringAssert.Contains("0 event(s) accepted", status);
            StringAssert.Contains("2 refused", status,
                "a broken pipeline must be visible in 'analytics status', not silently look healthy");
        }

        // ── Dev console (alpha builds ship it; its use must be filterable) ────

        [Test]
        public void RecordDevConsoleUsed_EmitsOncePerSession_WithCommandAndStamps()
        {
            var sink = new RecordingSink();
            _svc.StartForTesting(sink, phase: "alpha-1", playerId: "pid-dev");

            _svc.RecordDevConsoleUsed("currency");
            _svc.RecordDevConsoleUsed("unlockall");

            var events = sink.Events.FindAll(e => e.name == "dev_console_used");
            Assert.AreEqual(1, events.Count, "one event per session is enough to flag the player");
            Assert.AreEqual("currency", events[0].p["command"], "the first command is the one reported");
            Assert.AreEqual("pid-dev",  events[0].p["player_id"]);
            Assert.AreEqual("alpha-1",  events[0].p["collection_phase"]);
        }

        [Test]
        public void RecordDevConsoleUsed_IsBuffered_BeforeCollectionStarts()
        {
            var sink = new RecordingSink();
            _svc.SetSinkForTesting(sink);
            _svc.RecordDevConsoleUsed("currency");     // a dev command in the startup window

            _svc.StartForTesting(sink, phase: "p", playerId: "u");

            Assert.IsNotNull(sink.First("dev_console_used"), "an early console command must not slip past the filter");
        }

        [Test]
        public void SaveData_DevConsoleUsed_DefaultsFalse_AndRoundTripsThroughJson()
        {
            Assert.IsFalse(new SaveData().devConsoleUsed, "a clean save must not be flagged");

            var json = JsonUtility.ToJson(new SaveData { devConsoleUsed = true });
            Assert.IsTrue(JsonUtility.FromJson<SaveData>(json).devConsoleUsed, "the flag is sticky across saves");
        }

        // ── Beta events (#567) ────────────────────────────────────────────────

        [Test]
        public void RecordTutorialStep_EmitsStepIdIndexAndPlaytime()
        {
            var sink = new RecordingSink();
            _svc.StartForTesting(sink, phase: "beta-1", playerId: "u");
            _svc.RecordTutorialStep("place_harvester", 2);

            var p = sink.First("tutorial_step");
            Assert.IsNotNull(p);
            Assert.AreEqual("place_harvester", p["step_id"]);
            Assert.AreEqual(2, p["step_index"]);
            Assert.IsInstanceOf<long>(p["playtime_total_sec"], "registered as Int; must be integral");
            Assert.AreEqual("beta-1", p["collection_phase"]);
        }

        [Test]
        public void RecordAdReward_EmitsPlacementGrantedAndAdFree()
        {
            var sink = new RecordingSink();
            _svc.StartForTesting(sink, phase: "p", playerId: "u");
            _svc.RecordAdReward("TimeWarp", granted: false, adFree: true);

            var p = sink.First("ad_reward");
            Assert.IsNotNull(p);
            Assert.AreEqual("TimeWarp", p["placement"]);
            Assert.AreEqual(false, p["granted"]);
            Assert.AreEqual(true, p["ad_free"]);
        }

        [Test]
        public void RecordIapPurchase_EmitsProductPriceAndCurrency()
        {
            var sink = new RecordingSink();
            _svc.StartForTesting(sink, phase: "p", playerId: "u");
            _svc.RecordIapPurchase("crystals_tier2", 4.99, "EUR");

            var p = sink.First("iap_purchase");
            Assert.IsNotNull(p);
            Assert.AreEqual("crystals_tier2", p["product_id"]);
            Assert.AreEqual(4.99, (double)p["price"], 1e-9);
            Assert.AreEqual("EUR", p["currency"]);
        }

        [Test]
        public void RecordPveLeague_EmitsActionTierAndRank()
        {
            var sink = new RecordingSink();
            _svc.StartForTesting(sink, phase: "p", playerId: "u");
            _svc.RecordPveLeague("finished", 2, 7);

            var p = sink.First("pve_league");
            Assert.IsNotNull(p);
            Assert.AreEqual("finished", p["action"]);
            Assert.AreEqual(2, p["league_tier"]);
            Assert.AreEqual(7, p["rank"]);
        }

        [Test]
        public void SeasonEvents_EmitTheirParams()
        {
            var sink = new RecordingSink();
            _svc.StartForTesting(sink, phase: "p", playerId: "u");
            _svc.RecordSeasonOpened("season_0", 3, 1, 2, 250, 1, 2.5);
            _svc.RecordSeasonTaskDone("season_0", "w1_craft", "week", 2, 40, 3, 290);
            _svc.RecordSeasonTierClaimed("season_0", 2, 0, 12345, 10, 3);
            _svc.RecordSeasonDailyDone("season_0", 3, 2, 3);
            _svc.RecordSeasonEnded("season_0", 17, 1730, 15);

            var o = sink.First("season_opened");
            Assert.AreEqual("season_0", o["season_id"]);
            Assert.AreEqual(3, o["season_day"]);
            Assert.AreEqual(1, o["season_week"]);
            Assert.AreEqual(2, o["season_tier"]);
            Assert.AreEqual(250, o["season_points"]);
            Assert.AreEqual(1, o["season_claimable"]);
            var t = sink.First("season_task_done");
            Assert.AreEqual("w1_craft", t["task_id"]);
            Assert.AreEqual("week", t["task_kind"]);
            Assert.AreEqual(2, t["stage"]);
            Assert.AreEqual(40, t["points"]);
            Assert.AreEqual(290, t["season_points"]);
            var c = sink.First("season_tier_claimed");
            Assert.AreEqual(2, c["season_tier"]);
            Assert.AreEqual(12345.0, (double)c["reward_entropy"], 1e-9);
            Assert.AreEqual(10L, c["reward_prestige"]);
            var d = sink.First("season_daily_done");
            Assert.AreEqual(2, d["dailies_done"]);
            Assert.AreEqual(3, d["dailies_total"]);
            var e = sink.First("season_ended");
            Assert.AreEqual(17, e["season_tier"]);
            Assert.AreEqual(1730, e["season_points"]);
            Assert.AreEqual(15, e["tiers_claimed"]);
        }

        [Test]
        public void RecordFeedbackOpened_EmitsSource()
        {
            var sink = new RecordingSink();
            _svc.StartForTesting(sink, phase: "p", playerId: "u");
            _svc.RecordFeedbackOpened("settings_discord");

            var p = sink.First("feedback_opened");
            Assert.IsNotNull(p);
            Assert.AreEqual("settings_discord", p["source"]);
        }

        [Test]
        public void RecordManagersRefunded_EmitsTheAmount()
        {
            var sink = new RecordingSink();
            _svc.StartForTesting(sink, phase: "p", playerId: "u");
            _svc.RecordManagersRefunded(1395);

            var p = sink.First("managers_refunded");
            Assert.IsNotNull(p);
            Assert.AreEqual(1395L, p["refund_amount"]);
        }

        [Test]
        public void BetaEvents_AreNotSent_BeforeCollectionStarts()
        {
            var sink = new RecordingSink();
            _svc.SetSinkForTesting(sink);
            _svc.RecordTutorialStep("s", 0);
            _svc.RecordAdReward("TimeWarp", true, false);
            _svc.RecordIapPurchase("ad_free", 9.99, "USD");
            _svc.RecordPveLeague("joined", 0, 0);
            _svc.RecordFeedbackOpened("settings_email");

            Assert.AreEqual(0, sink.Events.Count);
        }

        [Test]
        public void AddPlaytime_AccumulatesWholeSeconds_AndKeepsTheFraction()
        {
            var save = new SaveData();
            float carry = 0f;
            for (int i = 0; i < 25; i++) TelemetryService.AddPlaytime(save, ref carry, 0.1f);   // 2.5 s

            Assert.AreEqual(2L, save.playtimeSec);
            Assert.AreEqual(0.5f, carry, 1e-3f);
        }

        [Test]
        public void AddPlaytime_CapsALongFrame_AtOneSecond()
        {
            var save = new SaveData();
            float carry = 0f;
            TelemetryService.AddPlaytime(save, ref carry, 3600f);   // a resume from the background

            Assert.AreEqual(1L, save.playtimeSec);
        }

        [Test]
        public void AddPlaytime_NullSave_IsANoOp()
        {
            float carry = 0f;
            Assert.DoesNotThrow(() => TelemetryService.AddPlaytime(null, ref carry, 5f));
            Assert.AreEqual(0f, carry);
        }

        [Test]
        public void SaveData_PlaytimeSec_RoundTripsThroughJson()
        {
            var json = JsonUtility.ToJson(new SaveData { playtimeSec = 1234 });
            Assert.AreEqual(1234L, JsonUtility.FromJson<SaveData>(json).playtimeSec);
        }

        [Test]
        public void LeagueTier_IsLadderPosition_OrMinusOne()
        {
            var cfg = new PveConfig { leagues = new[] { new PveLeagueDef { id = "quark" }, new PveLeagueDef { id = "atom" } } };

            Assert.AreEqual(0, TournamentService.LeagueTier(cfg, "quark"));
            Assert.AreEqual(1, TournamentService.LeagueTier(cfg, "atom"));
            Assert.AreEqual(-1, TournamentService.LeagueTier(cfg, "unknown"));
            Assert.AreEqual(-1, TournamentService.LeagueTier(null, "quark"));
        }
    }
}
