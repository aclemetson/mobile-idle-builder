using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// The studio event store's client (#864): queueing, batching, retries without double counting, the disk queue,
    /// and the JSON it writes. The site side has its own tests (clemteksoftworks-site test/telemetry.test.js).
    /// </summary>
    public class StudioSinkTests
    {
        /// <summary>Holds each request until the test answers it.</summary>
        class Transport : IStudioTransport
        {
            public readonly List<(string method, string url, string token, string body, Action<long, string> done)> Calls = new();
            public void Send(string method, string url, string bearerToken, string jsonBody, Action<long, string> done) =>
                Calls.Add((method, url, bearerToken, jsonBody, done));
            public void Answer(long status) => Calls[^1].done(status, status == 0 ? "no connection" : null);
        }

        const string Url = "https://example.test/api/telemetry";
        string _dir;
        Transport _transport;
        string _token;

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "studio-sink-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            LocalSaveService.SaveDirectoryOverride = _dir;
            _transport = new Transport();
            _token = "token-1";
        }

        [TearDown]
        public void TearDown()
        {
            LocalSaveService.SaveDirectoryOverride = null;
            try { Directory.Delete(_dir, true); } catch (IOException) { }
        }

        StudioSink NewSink()
        {
            var sink = new StudioSink(_transport, Url, () => _token);
            sink.StartCollection();
            return sink;
        }

        static Dictionary<string, object> P(params (string k, object v)[] kv)
        {
            var d = new Dictionary<string, object>();
            foreach (var (k, v) in kv) d[k] = v;
            return d;
        }

        static void Record(StudioSink sink, int count)
        {
            for (int i = 0; i < count; i++) sink.RecordEvent("tutorial_step", P(("step_index", i)));
        }

        [Test]
        public void NothingIsTakenBeforeCollectionStarts()
        {
            var sink = new StudioSink(_transport, Url, () => _token);
            Assert.IsFalse(sink.RecordEvent("session_start", P()));
            Assert.AreEqual(0, sink.Queued);
        }

        [Test]
        public void WithdrawingConsentThrowsAwayTheQueueAndSendsNothing()
        {
            var sink = NewSink();
            Record(sink, 3);
            sink.Flush();
            _transport.Answer(0);
            sink.StopCollection();
            Assert.AreEqual(0, sink.Queued);
            Assert.IsFalse(File.Exists(Path.Combine(_dir, StudioSink.FileName)));
            Assert.IsFalse(sink.RecordEvent("session_start", P()));
            sink.Tick(10000f);
            Assert.AreEqual(1, _transport.Calls.Count);
        }

        [Test]
        public void SendsABatchAtTheCountWithTheTokenAndWithoutThePlayerId()
        {
            var sink = NewSink();
            sink.RecordEvent("session_start", P(("player_id", "secret-player"), ("new_install", true)));
            Record(sink, StudioSink.SendAtCount - 2);
            sink.Tick(1f);
            Assert.AreEqual(0, _transport.Calls.Count, "under the count and before the timer: nothing goes");

            Record(sink, 1);
            sink.Tick(2f);
            Assert.AreEqual(1, _transport.Calls.Count);
            var call = _transport.Calls[0];
            Assert.AreEqual("POST", call.method);
            Assert.AreEqual(Url, call.url);
            Assert.AreEqual("token-1", call.token);
            StringAssert.Contains("\"batch\":\"", call.body);
            StringAssert.Contains("\"name\":\"session_start\"", call.body);
            StringAssert.DoesNotContain("secret-player", call.body);
            StringAssert.DoesNotContain("player_id", call.body);

            _transport.Answer(200);
            Assert.AreEqual(0, sink.Queued);
        }

        [Test]
        public void SendsWhatIsQueuedOnTheTimer()
        {
            var sink = NewSink();
            Record(sink, 3);
            sink.Tick(StudioSink.SendEverySeconds + 1f);
            Assert.AreEqual(1, _transport.Calls.Count);
        }

        [Test]
        public void AFailedBatchIsRetriedWithTheSameIdAfterABackOff()
        {
            var sink = NewSink();
            Record(sink, 5);
            sink.Flush();
            string first = _transport.Calls[0].body;
            _transport.Answer(503);
            Assert.AreEqual(5, sink.Queued);

            Record(sink, 2);   // new events wait for the next batch
            sink.Flush();
            Assert.AreEqual(1, _transport.Calls.Count, "a flush during the back-off sends nothing");

            sink.Tick(StudioSink.FirstRetrySeconds + 1f);
            Assert.AreEqual(2, _transport.Calls.Count);
            Assert.AreEqual(first, _transport.Calls[1].body, "the retry is exactly the first batch, same id");

            _transport.Answer(200);
            Assert.AreEqual(2, sink.Queued);
        }

        [Test]
        public void NoConnectionKeepsTheEventsAndBacksOffLonger()
        {
            var sink = NewSink();
            Record(sink, 1);
            sink.Flush();
            _transport.Answer(0);
            sink.Tick(StudioSink.FirstRetrySeconds + 1f);
            _transport.Answer(0);
            sink.Tick(StudioSink.FirstRetrySeconds * 2f + 2f);
            Assert.AreEqual(2, _transport.Calls.Count, "the second wait is twice the first");
            sink.Tick(StudioSink.FirstRetrySeconds * 3f + 3f);
            Assert.AreEqual(3, _transport.Calls.Count);
            Assert.AreEqual(1, sink.Queued);
        }

        [Test]
        public void ABatchTheSiteRefusesIsDroppedNotRetriedForever()
        {
            var sink = NewSink();
            Record(sink, 4);
            sink.Flush();
            _transport.Answer(400);
            Assert.AreEqual(0, sink.Queued);
        }

        [Test]
        public void WaitsWhenNotSignedIn()
        {
            _token = null;
            var sink = NewSink();
            Record(sink, 1);
            sink.Flush();
            Assert.AreEqual(0, _transport.Calls.Count);
            _token = "token-2";
            sink.Tick(StudioSink.FirstRetrySeconds + 1f);
            Assert.AreEqual("token-2", _transport.Calls[0].token);
        }

        [Test]
        public void TheQueueSurvivesARestartAndKeepsItsBatchId()
        {
            var sink = NewSink();
            Record(sink, 3);
            sink.Flush();
            string sent = _transport.Calls[0].body;   // no answer: the app is killed here

            var again = NewSink();
            Assert.AreEqual(3, again.Queued);
            again.Flush();
            Assert.AreEqual(BatchIdOf(sent), BatchIdOf(_transport.Calls[1].body),
                "same events, same id: the site stores the batch once even if the first try arrived");
        }

        [Test]
        public void ASentQueueLeavesNoFileBehind()
        {
            var sink = NewSink();
            Record(sink, 2);
            sink.Flush();
            Assert.IsTrue(File.Exists(Path.Combine(_dir, StudioSink.FileName)));
            _transport.Answer(200);
            Assert.IsFalse(File.Exists(Path.Combine(_dir, StudioSink.FileName)));
        }

        [Test]
        public void ClearForgetsTheQueueAndItsFile()
        {
            var sink = NewSink();
            Record(sink, 2);
            sink.Flush();
            sink.Clear();
            Assert.AreEqual(0, sink.Queued);
            Assert.IsFalse(File.Exists(Path.Combine(_dir, StudioSink.FileName)));
            Assert.AreEqual(0, NewSink().Queued);
        }

        [Test]
        public void PastTheCap_TheOldestGoFirst()
        {
            var sink = NewSink();
            for (int i = 0; i < StudioSink.MaxQueued + 5; i++) sink.RecordEvent("tutorial_step", P(("step_index", i)));
            Assert.AreEqual(StudioSink.MaxQueued, sink.Queued);
            sink.Flush();
            StringAssert.Contains("\"step_index\":5}", _transport.Calls[0].body.Substring(0, 400));
        }

        [Test]
        public void ABatchHoldsAtMostMaxBatchEvents()
        {
            var sink = NewSink();
            Record(sink, StudioSink.MaxBatch + 10);
            sink.Flush();
            int events = _transport.Calls[0].body.Split(new[] { "{\"id\":" }, StringSplitOptions.None).Length - 1;
            Assert.AreEqual(StudioSink.MaxBatch, events);
            _transport.Answer(200);
            Assert.AreEqual(10, sink.Queued);
        }

        [Test]
        public void EventLine_WritesValidJsonForEveryValueType()
        {
            var line = StudioSink.EventLine("0123456789abcdef0123456789abcdef", new DateTime(2026, 12, 13, 1, 2, 3, DateTimeKind.Utc),
                "player_snapshot", P(("s", "say \"hi\"\n\\ok"), ("i", 3), ("l", 4L), ("f", 1.5f), ("d", double.NaN),
                                     ("b", true), ("skip", null), ("player_id", "x")));
            Assert.AreEqual("{\"id\":\"0123456789abcdef0123456789abcdef\",\"t\":\"2026-12-13T01:02:03.000Z\",\"name\":\"player_snapshot\"," +
                            "\"p\":{\"s\":\"say \\\"hi\\\"\\n\\\\ok\",\"i\":3,\"l\":4,\"f\":1.5,\"d\":0,\"b\":true}}", line);
        }

        [Test]
        public void DeleteRemote_TreatsAMissingRouteAsNothingStoredAndReportsOtherErrors()
        {
            var t = StudioSink.DeleteRemoteAsync(_transport, Url, "tok");
            Assert.AreEqual("DELETE", _transport.Calls[0].method);
            _transport.Answer(404);
            Assert.IsNull(t.Result);

            t = StudioSink.DeleteRemoteAsync(_transport, Url, "tok");
            _transport.Answer(200);
            Assert.IsNull(t.Result);

            t = StudioSink.DeleteRemoteAsync(_transport, Url, "tok");
            _transport.Answer(500);
            StringAssert.Contains("500", t.Result);

            Assert.AreEqual("not signed in", StudioSink.DeleteRemoteAsync(_transport, Url, null).Result);
        }

        [TestCase(RuntimePlatform.Android, "android")]
        [TestCase(RuntimePlatform.IPhonePlayer, "ios")]
        [TestCase(RuntimePlatform.WindowsEditor, "editor")]
        [TestCase(RuntimePlatform.WindowsPlayer, "other")]
        public void PlatformName_MatchesWhatTheSiteAccepts(RuntimePlatform p, string expected) =>
            Assert.AreEqual(expected, StudioSink.PlatformName(p));

        [Test]
        public void TheSiteKnowsEveryEventTheGameSends()
        {
            // The site's allow-list (src/telemetry.js EVENTS) is a copy of TelemetryEvents.All; this list is the copy
            // the site was last updated to. A new event: add it here, in TelemetryEvents, and in the site's EVENTS.
            var site = new HashSet<string>
            {
                "prestige_completed", "building_placed", "research_completed", "tier_reached", "wall_reached", "world_unlocked",
                "megastructure_stage", "broadcast_shown", "managers_refunded", "game_update_notice", "player_snapshot",
                "notification_permission", "notification_preference", "notification_opened_local", "dev_console_used",
                "tutorial_step", "ad_reward", "iap_purchase", "pve_league", "feedback_opened", "code_redeemed",
                "session_start", "session_end", "offline_return", "shop_upgrade_bought", "crystals_changed", "recipe_set",
                "building_upgraded", "field_bought", "research_started", "daily_claimed", "achievement_claimed", "cyclotron_result",
                "world_task_stage", "shop_opened", "game_loaded",
                "season_opened", "season_task_done", "season_tier_claimed", "season_daily_done", "season_ended",
            };
            CollectionAssert.AreEquivalent(site, new List<string>(TelemetryEvents.All));
        }

        static string BatchIdOf(string body)
        {
            int at = body.IndexOf("\"batch\":\"", StringComparison.Ordinal) + 9;
            return body.Substring(at, 64);
        }
    }
}
