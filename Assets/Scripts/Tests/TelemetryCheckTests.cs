using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.UIElements;
using Level = MobileIdleBuilder.TelemetryCheck.Level;

namespace MobileIdleBuilder.Tests
{
    /// <summary>Settings > Telemetry (dev and QA builds): the checks, their wording and the tab itself.</summary>
    public class TelemetryCheckTests
    {
        class Transport : IStudioTransport
        {
            public readonly List<(string method, string url, string token, string body, Action<long, string> done)> Calls = new();
            public void Send(string method, string url, string bearerToken, string jsonBody, Action<long, string> done) =>
                Calls.Add((method, url, bearerToken, jsonBody, done));
        }

        const string Url = "https://example.test/api/telemetry";
        static readonly TelemetryCheck.Switches AllOn =
            new() { Consent = true, AnalyticsFlag = true, StudioFlag = true, SignedIn = true };

        Transport _transport;
        TelemetryCheck _check;
        string _token;
        Level? _level;
        string _text;

        [SetUp]
        public void SetUp()
        {
            _transport = new Transport();
            _token = "token-1";
            _check = new TelemetryCheck(_transport, Url, () => _token);
            _level = null;
            _text = null;
        }

        void Send(TelemetryCheck.Switches s) => _check.SendTest(s, (l, t) => { _level = l; _text = t; });

        [Test]
        public void TheTestEvent_GoesStraightToOurStore_AndReportsTheAnswer()
        {
            Send(AllOn);
            Assert.AreEqual(1, _transport.Calls.Count);
            var call = _transport.Calls[0];
            Assert.AreEqual("POST", call.method);
            Assert.AreEqual(Url, call.url);
            Assert.AreEqual("token-1", call.token);
            StringAssert.IsMatch("\"batch\":\"[a-f0-9]{64}\"", call.body);
            StringAssert.Contains("\"name\":\"feedback_opened\"", call.body);
            StringAssert.Contains("\"source\":\"telemetry_test\"", call.body);
            Assert.IsNull(_level, "nothing is claimed before the site answers");

            call.done(200, null);
            Assert.AreEqual(Level.Good, _level);
        }

        [Test]
        public void WithoutConsent_NothingIsSent()
        {
            var s = AllOn;
            s.Consent = false;
            Send(s);
            Assert.AreEqual(0, _transport.Calls.Count);
            Assert.AreEqual(Level.Bad, _level);
            StringAssert.Contains("Gameplay Analytics is off", _text);
        }

        [Test]
        public void NotSignedIn_NothingIsSent()
        {
            _token = null;
            Send(AllOn);
            Assert.AreEqual(0, _transport.Calls.Count);
            StringAssert.Contains("not signed in", _text);
        }

        [Test]
        public void AFlagThatIsOff_IsNamedEvenWhenTheTestArrives()
        {
            var s = AllOn;
            s.StudioFlag = false;
            Send(s);
            _transport.Calls[0].done(200, null);
            Assert.AreEqual(Level.Warning, _level);
            StringAssert.Contains("analytics.studio.enabled is off", _text);
        }

        [TestCase(0, "No answer")]
        [TestCase(401, "401")]
        [TestCase(503, "503")]
        public void AFailedSend_IsNotReportedAsReceived(long status, string expected)
        {
            Send(AllOn);
            _transport.Calls[0].done(status, "err");
            Assert.AreEqual(Level.Bad, _level);
            StringAssert.Contains(expected, _text);
        }

        [Test]
        public void TheProbe_WaitsForAllThree_AndCountsAnyHttpAnswer()
        {
            TelemetryCheck.Reach? got = null;
            _check.Probe(r => got = r);
            Assert.AreEqual(3, _transport.Calls.Count);
            foreach (var c in _transport.Calls) Assert.IsNull(c.token, "a probe never carries the player's token");

            _transport.Calls[0].done(200, null);
            _transport.Calls[1].done(0, "blocked");
            Assert.IsNull(got);
            _transport.Calls[2].done(405, "HTTP/1.1 405");
            Assert.IsTrue(got.Value.UnityServices);
            Assert.IsFalse(got.Value.UnityAnalytics);
            Assert.IsTrue(got.Value.Studio, "405 still means the address was reached");
        }

        [TestCase(true,  true,  true,  Level.Good,    "No block found")]
        [TestCase(true,  false, true,  Level.Bad,     "Likely blocked")]
        [TestCase(true,  false, false, Level.Bad,     "Likely blocked")]
        [TestCase(true,  true,  false, Level.Bad,     "Our server can't be reached")]
        [TestCase(false, false, false, Level.Bad,     "Nothing answered")]
        [TestCase(false, true,  true,  Level.Warning, "Some Unity services")]
        [TestCase(false, false, true,  Level.Warning, "Some Unity services")]
        public void TheVerdict_TellsABlockFromADeadConnection(bool services, bool analytics, bool studio, Level level, string text)
        {
            var (l, t) = TelemetryCheck.BlockVerdict(
                new TelemetryCheck.Reach { UnityServices = services, UnityAnalytics = analytics, Studio = studio });
            Assert.AreEqual(level, l);
            StringAssert.Contains(text, t);
        }

        [Test]
        public void TheTab_IsAddedOnceWithItsThreeButtons_AndIsNotInTheSharedLayout()
        {
            var root = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/GameHUD.uxml").Instantiate();
            string tab  = MenuTabs.TabButtonName(HUDSettingsSubController.TabPrefix, TelemetryCheckPanel.Tab);
            string page = MenuTabs.PageName(HUDSettingsSubController.TabPrefix, TelemetryCheckPanel.Tab);
            Assert.IsNull(root.Q(tab), "production builds load this layout: the tab must not be in it");

            Assert.IsNotNull(TelemetryCheckPanel.AddTo(root, _check));
            Assert.IsNull(TelemetryCheckPanel.AddTo(root, _check), "a second Initialize adds nothing");
            Assert.AreEqual(1, root.Query<Button>(tab).ToList().Count);
            Assert.IsTrue(root.Q(page).ClassListContains("hidden"), "General is the tab shown first");
            foreach (var b in new[] { "btn-telemetry-connection", "btn-telemetry-block", "btn-telemetry-test" })
                Assert.IsNotNull(root.Q(page).Q<Button>(b), b);
        }

        [Test]
        public void TheConnectionText_ShowsWhatIsOff()
        {
            var s = AllOn;
            s.Consent = false;
            string text = TelemetryCheckPanel.ConnectionText("qa", s, new TelemetryCheck.Reach { Studio = true });
            StringAssert.Contains("Environment: qa", text);
            StringAssert.Contains("Gameplay Analytics (your choice): OFF", text);
            StringAssert.Contains("Our server: answers", text);
            StringAssert.Contains("Unity Analytics: NO ANSWER", text);
        }
    }
}
