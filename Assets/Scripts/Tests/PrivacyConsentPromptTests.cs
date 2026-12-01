using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.UIElements;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// The first-launch privacy card (f2, #536) on the real LoadingScreen.uxml, and the ad-side consent rules.
    /// </summary>
    [TestFixture]
    public class PrivacyConsentPromptTests
    {
        VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            PrivacyConsent.UseStoreForTests(new PrivacyConsentTests.MemoryStore());
            _root = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/LoadingScreen.uxml").CloneTree();
            PrivacyConsentPrompt.InitLoadingScreen(_root);
        }

        [TearDown]
        public void TearDown()
        {
            PrivacyConsentPrompt.ReleaseLoadingScreen();
            PrivacyConsent.UseStoreForTests(null);
        }

        VisualElement Card => _root.Q("privacy-consent");

        [Test]
        public void LoadingScreen_HasTheCard_HiddenUntilAsked()
        {
            Assert.IsNotNull(PrivacyConsentPrompt.Current);
            Assert.IsTrue(Card.ClassListContains("hidden"));
            Assert.IsFalse(PrivacyConsentPrompt.IsOpen);
        }

        [Test]
        public void Card_HasBothToggles_OffByDefault_AndBothAnswersAtTheSameWeight()
        {
            PrivacyConsentPrompt.Current.OpenForTests();
            Assert.IsFalse(Card.ClassListContains("hidden"));
            Assert.IsFalse(_root.Q<Toggle>("privacy-consent__ads").value, "no pre-ticked consent");
            Assert.IsFalse(_root.Q<Toggle>("privacy-consent__analytics").value, "no pre-ticked consent");

            var decline = _root.Q<Button>("privacy-consent__decline");
            var accept  = _root.Q<Button>("privacy-consent__accept");
            Assert.IsNotNull(decline);
            Assert.IsNotNull(accept);
            CollectionAssert.AreEquivalent(accept.GetClasses(), decline.GetClasses(),
                "declining must look exactly as easy as accepting");
            Assert.AreEqual(PrivacyConsentPrompt.Message, _root.Q<Label>("privacy-consent__message").text);
        }

        [Test]
        public void SaveMyChoices_RecordsTheTogglesAsSet()
        {
            PrivacyConsentPrompt.Current.OpenForTests();
            _root.Q<Toggle>("privacy-consent__analytics").value = true;
            PrivacyConsentPrompt.Current.Save();
            Assert.IsTrue(PrivacyConsent.IsDecided);
            Assert.IsTrue(PrivacyConsent.Analytics);
            Assert.IsFalse(PrivacyConsent.PersonalisedAds);
        }

        [Test]
        public void AskIfNeeded_WaitsForTheAnswer_ThenCloses()
        {
            IEnumerator ask = PrivacyConsentPrompt.AskIfNeeded();
            Assert.IsTrue(ask.MoveNext(), "undecided: the card waits");
            Assert.IsTrue(PrivacyConsentPrompt.IsOpen);
            Assert.IsTrue(ask.MoveNext(), "still waiting");

            PrivacyConsentPrompt.Current.Answer(false, false);   // Decline all
            Assert.IsFalse(ask.MoveNext(), "answered: the load goes on");
            Assert.IsFalse(PrivacyConsentPrompt.IsOpen);
            Assert.IsTrue(Card.ClassListContains("hidden"));
        }

        [Test]
        public void AskIfNeeded_DoesNothing_OnceDecided()
        {
            PrivacyConsent.Set(true, false);
            Assert.IsFalse(PrivacyConsentPrompt.AskIfNeeded().MoveNext());
            Assert.IsFalse(PrivacyConsentPrompt.IsOpen);
        }

        [Test]
        public void AskIfNeeded_WithoutACard_GoesOn_WithNoConsent()
        {
            PrivacyConsentPrompt.ReleaseLoadingScreen();
            Assert.IsFalse(PrivacyConsentPrompt.AskIfNeeded().MoveNext());
            Assert.IsFalse(PrivacyConsent.Analytics);
            Assert.IsFalse(PrivacyConsent.PersonalisedAds);
        }

        // ── Ad networks ───────────────────────────────────────────────────────

        [TestCase(true)]
        [TestCase(false)]
        public void EveryMediatedNetwork_GetsThePlayersAnswer(bool personalised)
        {
            var consents = AdConsent.NetworkConsents(personalised);
            CollectionAssert.Contains(consents.Keys, "IronSource", "the only network mediated today");
            foreach (var kv in consents) Assert.AreEqual(personalised, kv.Value, kv.Key);
        }

        [Test]
        public void TrackingPrompt_IsOnlyAsked_WhenPersonalisedAdsAreAllowed()
        {
            Assert.IsTrue(AdConsent.ShouldAskForTracking(true));
            Assert.IsFalse(AdConsent.ShouldAskForTracking(false));
        }

        [Test]
        public void Settings_HasBothPrivacyToggles()
        {
            var hud = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/GameHUD.uxml").CloneTree();
            Assert.IsNotNull(hud.Q<Toggle>("toggle-personalised-ads"));
            Assert.IsNotNull(hud.Q<Toggle>("toggle-analytics"));
        }
    }
}
