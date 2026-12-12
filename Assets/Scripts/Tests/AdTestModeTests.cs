using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Ad modes (<c>ads.mode</c>): dev and QA builds can swap the real ad network for an empty card or a simulated
    /// countdown that still grants the reward. Covers the flag rule, provider choice, and the empty card's callback.
    /// </summary>
    [TestFixture]
    public class AdTestModeTests
    {
        [TearDown]
        public void TearDown()
        {
            TestAdProvider.Presenter = null;
            UnityEngine.AudioListener.pause = false;
        }

        // ── Flag rule ──────────────────────────────────────────────────────────

        [Test]
        public void AdsMode_ProductionIsAlwaysReal(
            [Values("empty", "simulated", "real", "", null, "junk")] string value) =>
            Assert.AreEqual(AdsMode.Real, FeatureFlags.ResolveAdsMode(value, isDev: false, isQa: false),
                "A production build must ignore the flag, so a dashboard mistake can't hand out free rewards");

        [TestCase("empty", AdsMode.Empty)]
        [TestCase("simulated", AdsMode.Simulated)]
        [TestCase(" Real ", AdsMode.Real)]
        public void AdsMode_TestBuildsFollowTheFlag(string value, AdsMode expected)
        {
            Assert.AreEqual(expected, FeatureFlags.ResolveAdsMode(value, isDev: true,  isQa: false));
            Assert.AreEqual(expected, FeatureFlags.ResolveAdsMode(value, isDev: false, isQa: true));
        }

        [Test]
        public void AdsMode_MissingOrUnknown_NeverShowsRealAdsInATestBuild([Values("", null, "junk")] string value)
        {
            Assert.AreEqual(AdsMode.Empty,     FeatureFlags.ResolveAdsMode(value, isDev: true,  isQa: false));
            Assert.AreEqual(AdsMode.Simulated, FeatureFlags.ResolveAdsMode(value, isDev: false, isQa: true));
        }

        [Test]
        public void ModeKeys_AreFetchedFromRemoteConfig()
        {
            var keys = System.Array.ConvertAll(FeatureFlags.All, f => f.Key);
            CollectionAssert.IsSubsetOf(new[] { "ads.mode", "ads.simulated_seconds", "iap.mode", "iap.simulated_budget_usd" }, keys);
        }

        // ── Provider choice ────────────────────────────────────────────────────

        [Test]
        public void CreateProvider_Empty_UsesTestProvider() =>
            Assert.IsInstanceOf<TestAdProvider>(AdService.CreateProvider(AdsMode.Empty));

        [Test]
        public void CreateProvider_Simulated_UsesSimulatedProvider() =>
            Assert.IsInstanceOf<SimulatedAdProvider>(AdService.CreateProvider(AdsMode.Simulated));

        [Test]
        public void CreateProvider_Real_InEditor_UsesMock() =>
            Assert.IsInstanceOf<MockAdProvider>(AdService.CreateProvider(AdsMode.Real));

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

        // ── Game sound under an ad ────────────────────────────────────────────

        // iOS draws the ad over the game, and the music kept playing under it (0.6.441).
        [Test]
        public void GameSound_IsOffWhileTheAdShows_AndBackBeforeTheReward([Values] bool earned)
        {
            Action<bool> close = null;
            TestAdProvider.Presenter = cb => close = cb;
            bool? result = null, mutedAtReward = null;

            AdService.ShowMuted(new TestAdProvider(), e => { result = e; mutedAtReward = UnityEngine.AudioListener.pause; });
            Assert.IsTrue(UnityEngine.AudioListener.pause, "silent while the ad is open");

            close(earned);
            Assert.AreEqual(earned, result);
            Assert.AreEqual(false, mutedAtReward, "the reward sound must be heard");
            Assert.IsFalse(UnityEngine.AudioListener.pause);
        }

        [Test]
        public void GameSound_ComesBack_WhenTheAdCannotBeShown()
        {
            TestAdProvider.Presenter = _ => throw new InvalidOperationException("sdk");
            Assert.Throws<InvalidOperationException>(() => AdService.ShowMuted(new TestAdProvider(), _ => { }));
            Assert.IsFalse(UnityEngine.AudioListener.pause);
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

        // TestFlight runs empty ads (TestAdProvider), whose init never asked, so the prompt never showed there.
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
