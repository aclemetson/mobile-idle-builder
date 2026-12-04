using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Ad test mode (<c>ads.test_mode</c>): dev builds can swap the real ad network for a test-ad card
    /// that still grants the reward. Covers the flag rule, provider choice, and the card's callback.
    /// </summary>
    [TestFixture]
    public class AdTestModeTests
    {
        [TearDown]
        public void TearDown() => TestAdProvider.Presenter = null;

        // ── Flag rule ──────────────────────────────────────────────────────────

        [Test]
        public void TestMode_OnlyInDevBuilds()
        {
            Assert.IsTrue (FeatureFlags.ResolveAdsTestMode(devBuild: true,  flagValue: true));
            Assert.IsFalse(FeatureFlags.ResolveAdsTestMode(devBuild: true,  flagValue: false));
            Assert.IsFalse(FeatureFlags.ResolveAdsTestMode(devBuild: false, flagValue: true),
                "A production build must ignore the flag, so a dashboard mistake can't hand out free rewards");
            Assert.IsFalse(FeatureFlags.ResolveAdsTestMode(devBuild: false, flagValue: false));
        }

        [Test]
        public void TestMode_DefaultsOn_SoDevBuildsNeverShowRealAdsByAccident()
        {
            Assert.IsTrue(FeatureFlags.AdsTestModeDefault);
            CollectionAssert.Contains(
                System.Array.ConvertAll(FeatureFlags.All, f => f.Key), FeatureFlags.AdsTestModeKey,
                "ads.test_mode must be fetched from Remote Config");
        }

        // ── Provider choice ────────────────────────────────────────────────────

        [Test]
        public void CreateProvider_TestMode_UsesTestProvider() =>
            Assert.IsInstanceOf<TestAdProvider>(AdService.CreateProvider(testMode: true));

        [Test]
        public void CreateProvider_NotTestMode_InEditor_UsesMock() =>
            Assert.IsInstanceOf<MockAdProvider>(AdService.CreateProvider(testMode: false));

        // ── Test-ad card callback ──────────────────────────────────────────────

        [Test]
        public void Finish_EarnsTheReward()
        {
            System.Action<bool> close = null;
            TestAdProvider.Presenter = cb => close = cb;
            bool? earned = null;

            new TestAdProvider().ShowRewarded(e => earned = e);
            Assert.IsNull(earned, "Nothing is decided until the tester picks a button");

            close(true);
            Assert.AreEqual(true, earned);
        }

        [Test]
        public void Skip_EarnsNothing()
        {
            TestAdProvider.Presenter = cb => cb(false);
            bool? earned = null;
            new TestAdProvider().ShowRewarded(e => earned = e);
            Assert.AreEqual(false, earned);
        }

        [Test]
        public void Callback_FiresOnlyOnce()
        {
            TestAdProvider.Presenter = cb => { cb(true); cb(false); cb(true); };
            int calls = 0;
            new TestAdProvider().ShowRewarded(_ => calls++);
            Assert.AreEqual(1, calls);
        }

        [Test]
        public void NoCard_CountsAsWatched()
        {
            TestAdProvider.Presenter = null;
            bool? earned = null;
            new TestAdProvider().ShowRewarded(e => earned = e);
            Assert.AreEqual(true, earned);
        }

        [Test]
        public void TestProvider_IsAlwaysReady()
        {
            var p = new TestAdProvider();
            Assert.IsTrue(p.IsRewardedReady);
            p.LoadRewarded();
            Assert.IsTrue(p.IsRewardedReady);
        }

        // ── Android back ───────────────────────────────────────────────────────

        [Test]
        public void Back_SkipsTheTestAd_BeforeAnyOtherModal()
        {
            var s = new BackNavigation.State
            {
                TestAdOpen = true, ConfirmOpen = true, SurgeOfferOpen = true, PanelOpen = true,
            };
            Assert.AreEqual(BackNavigation.Layer.TestAd, BackNavigation.TopLayer(s));
        }

        // ── Tracking consent (#176) ───────────────────────────────────────────

        /// <summary>Records the order AdService drives a provider in.</summary>
        sealed class RecordingProvider : IAdProvider
        {
            readonly List<string> _log;
            public bool ThrowOnInit;
            public RecordingProvider(List<string> log) => _log = log;
            public Task InitializeAsync()
            {
                _log.Add("init");
                if (ThrowOnInit) throw new InvalidOperationException("no network");
                return Task.CompletedTask;
            }
            public bool IsRewardedReady => false;
            public void LoadRewarded() => _log.Add("load");
            public void ShowRewarded(Action<bool> onClosed) => onClosed(false);
            public void LaunchTestSuite() { }
        }

        // TestFlight runs ads.test_mode (TestAdProvider), whose init never asked, so the prompt never showed there.
        [Test]
        public void Consent_IsAskedBeforeAnyProviderStarts_IncludingTestAds()
        {
            var log = new List<string>();
            var task = AdService.InitProviderAsync(new RecordingProvider(log), () => { log.Add("consent"); return Task.CompletedTask; });

            Assert.IsTrue(task.IsCompleted);
            CollectionAssert.AreEqual(new[] { "consent", "init", "load" }, log);
        }

        [Test]
        public void ProviderStillStarts_WhenTheConsentRequestFails()
        {
            var log = new List<string>();
            UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
            try
            {
                AdService.InitProviderAsync(new RecordingProvider(log), () => throw new InvalidOperationException("bridge")).Wait();
            }
            finally { UnityEngine.TestTools.LogAssert.ignoreFailingMessages = false; }
            CollectionAssert.AreEqual(new[] { "init", "load" }, log, "ads must not depend on the tracking answer");
        }

        [Test]
        public void ProviderInitFailure_IsContained()
        {
            var log = new List<string>();
            UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
            try
            {
                var provider = new RecordingProvider(log) { ThrowOnInit = true };
                Assert.DoesNotThrow(() => AdService.InitProviderAsync(provider, () => Task.CompletedTask).Wait());
            }
            finally { UnityEngine.TestTools.LogAssert.ignoreFailingMessages = false; }
            CollectionAssert.AreEqual(new[] { "init" }, log);
        }

        [Test]
        public void TheGameAsks_TheRealConsentBridge()
        {
            Assert.AreEqual(nameof(AdConsent.RequestIfNeededAsync), AdService.RequestTrackingConsent.Method.Name);
        }

        // ── Privacy choice first (f2, #536) ───────────────────────────────────
        // AdService starts while the first-launch privacy card is still open; found in the Editor 2026-12-01
        // ("Tracking prompt skipped" logged before "Showing the privacy choice").

        // A UnityTest: the continuation after the answer is posted to Unity's main-thread context, so blocking on
        // the task would deadlock; yielding frames lets it run.
        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator NothingStarts_UntilThePlayerHasAnsweredThePrivacyChoice()
        {
            var log = new List<string>();
            var answered = new TaskCompletionSource<bool>();
            var task = AdService.InitProviderAsync(new RecordingProvider(log),
                                                   () => { log.Add("tracking"); return Task.CompletedTask; },
                                                   () => answered.Task);

            yield return null;
            Assert.IsFalse(task.IsCompleted);
            CollectionAssert.IsEmpty(log, "no tracking prompt and no ad SDK while the privacy card is open");

            answered.SetResult(true);
            for (int i = 0; i < 60 && !task.IsCompleted; i++) yield return null;
            Assert.IsTrue(task.IsCompleted);
            CollectionAssert.AreEqual(new[] { "tracking", "init", "load" }, log);
        }

        [Test]
        public void TheGameWaits_OnTheRealPrivacyChoice()
        {
            Assert.AreEqual(nameof(PrivacyConsent.WhenSettledAsync), AdService.WaitForPrivacyChoice.Method.Name);
        }
    }
}
