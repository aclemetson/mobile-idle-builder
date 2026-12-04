using System.Collections.Generic;
using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    /// <summary>The player's privacy choice (f2, #536): stored per device, undecided means no consent.</summary>
    public class PrivacyConsentTests
    {
        /// <summary>In-memory PlayerPrefs stand-in, so tests never touch the Editor's real prefs.</summary>
        internal sealed class MemoryStore : PrivacyConsent.IStore
        {
            public readonly Dictionary<string, int> Values = new();
            public int  GetInt(string key, int fallback) => Values.TryGetValue(key, out int v) ? v : fallback;
            public void SetInt(string key, int value)    => Values[key] = value;
            public void Save() { }
        }

        MemoryStore _store;
        int _changes;
        void CountChange() => _changes++;

        [SetUp]
        public void SetUp()
        {
            _store = new MemoryStore();
            PrivacyConsent.UseStoreForTests(_store);
            _changes = 0;
            PrivacyConsent.Changed += CountChange;
        }

        [TearDown]
        public void TearDown()
        {
            PrivacyConsent.Changed -= CountChange;
            PrivacyConsent.UseStoreForTests(null);
        }

        [Test]
        public void FreshInstall_IsUndecided_AndConsentsToNothing()
        {
            Assert.IsFalse(PrivacyConsent.IsDecided);
            Assert.IsFalse(PrivacyConsent.PersonalisedAds);
            Assert.IsFalse(PrivacyConsent.Analytics);
        }

        [Test]
        public void Set_StoresEachPurposeSeparately()
        {
            PrivacyConsent.Set(personalisedAds: false, analytics: true);
            Assert.IsTrue(PrivacyConsent.IsDecided);
            Assert.IsFalse(PrivacyConsent.PersonalisedAds);
            Assert.IsTrue(PrivacyConsent.Analytics);
        }

        [Test]
        public void DecliningEverything_StillCountsAsDecided()
        {
            PrivacyConsent.Set(personalisedAds: false, analytics: false);
            Assert.IsTrue(PrivacyConsent.IsDecided, "a 'no' is an answer: the card must not come back");
        }

        [Test]
        public void AnAnswerToAnOlderVersion_IsAskedAgain()
        {
            _store.Values[PrivacyConsent.VersionKey]   = PrivacyConsent.CurrentVersion - 1;
            _store.Values[PrivacyConsent.AdsKey]       = 1;
            _store.Values[PrivacyConsent.AnalyticsKey] = 1;
            Assert.IsFalse(PrivacyConsent.IsDecided);
            Assert.IsFalse(PrivacyConsent.PersonalisedAds, "an outdated yes is not consent to the current purposes");
            Assert.IsFalse(PrivacyConsent.Analytics);
        }

        // Without ENABLE_UNITY_CONSENT the bridge compiles to a stub and analytics could never start (#536).
        [Test]
        public void UnitysConsentApi_IsCompiledIn()
        {
            StringAssert.DoesNotContain("not available", UnityConsentBridge.Describe());
            StringAssert.StartsWith("EndUserConsent: analytics", UnityConsentBridge.Describe());
        }

        [Test]
        public void WhenSettled_WaitsForTheAnswer()
        {
            var settled = PrivacyConsent.WhenSettledAsync();
            Assert.IsFalse(settled.IsCompleted);
            PrivacyConsent.Set(false, false);
            Assert.IsTrue(settled.Wait(1000), "a 'decline all' is an answer too");
            Assert.IsTrue(PrivacyConsent.WhenSettledAsync().IsCompleted, "already decided: no wait");
        }

        [Test]
        public void WhenSettled_IsReleased_WhenTheCardCannotBeShown()
        {
            var settled = PrivacyConsent.WhenSettledAsync();
            PrivacyConsent.ContinueUndecided();
            Assert.IsTrue(settled.Wait(1000), "ads must never hang on a question nobody can see");
            Assert.IsFalse(PrivacyConsent.IsDecided, "still undecided: asked again next launch");
            Assert.IsFalse(PrivacyConsent.PersonalisedAds);
        }

        [Test]
        public void Changed_FiresOnTheFirstAnswer_AndOnARealChange_Only()
        {
            PrivacyConsent.Set(true, true);
            Assert.AreEqual(1, _changes, "first answer");
            PrivacyConsent.Set(true, true);
            Assert.AreEqual(1, _changes, "same answer again: nothing to tell the SDKs");
            PrivacyConsent.Set(true, false);
            Assert.AreEqual(2, _changes, "analytics withdrawn");
        }
    }
}
