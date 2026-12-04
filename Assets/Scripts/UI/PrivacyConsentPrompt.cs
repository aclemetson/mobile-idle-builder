using System.Collections;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The first-launch privacy card on the loading screen (<c>privacy-consent</c> in LoadingScreen.uxml, f2 #536):
    /// personalised ads and gameplay analytics, each off until the player turns it on. "Decline all" and "Accept
    /// all" sit side by side with the same weight, and "Save my choices" keeps the two toggles as set. Shown to
    /// everyone once (decided 2026-12-01), before GameScene starts loading, so no ad, analytics or UGS code runs
    /// before the answer and the card never overlaps the sign-in window. Changeable later in Settings > Privacy.
    /// </summary>
    public sealed class PrivacyConsentPrompt
    {
        internal static string Message => Loc.Ui(
            "Quantum Foundry shows optional reward ads and uses gameplay analytics to balance the game. " +
            "Choose what you allow.");

        static PrivacyConsentPrompt s_loading;
        static readonly object s_modalOwner = new();

        readonly VisualElement _root;
        readonly Toggle _ads, _analytics;
        bool _open;

        PrivacyConsentPrompt(VisualElement root)
        {
            _root      = root;
            _ads       = root.Q<Toggle>("privacy-consent__ads");
            _analytics = root.Q<Toggle>("privacy-consent__analytics");

            var decline = root.Q<Button>("privacy-consent__decline");
            var accept  = root.Q<Button>("privacy-consent__accept");
            var save    = root.Q<Button>("privacy-consent__save");
            var policy  = root.Q<Button>("privacy-consent__policy");
            if (decline != null) decline.clicked += () => Answer(false, false);
            if (accept  != null) accept.clicked  += () => Answer(true, true);
            if (save    != null) save.clicked    += Save;
            if (policy  != null) policy.clicked  += () => Application.OpenURL(FeatureFlags.PrivacyPolicyUrl);
            HUDController.SetElementVisible(_root, false);
        }

        /// <summary>True while the card is up.</summary>
        public static bool IsOpen => s_loading != null && s_loading._open;

        /// <summary>Called by LoadingScreenController with its root.</summary>
        public static void InitLoadingScreen(VisualElement loadingRoot)
        {
            var root = loadingRoot?.Q("privacy-consent");
            s_loading = root != null ? new PrivacyConsentPrompt(root) : null;
        }

        /// <summary>The loading screen is going away.</summary>
        public static void ReleaseLoadingScreen()
        {
            if (s_loading != null && s_loading._open && !PrivacyConsent.IsDecided)
            {
                GameLogger.Warning("[Privacy] Loading screen closed with the privacy choice open; continuing with no consent.");
                PrivacyConsent.ContinueUndecided();
            }
            s_loading?.Close();
            s_loading = null;
        }

        /// <summary>
        /// Shows the card if the player has not answered the current version, and waits for the answer.
        /// Without a card to show (missing UXML) it goes on at once: undecided counts as no consent.
        /// </summary>
        public static IEnumerator AskIfNeeded()
        {
            if (PrivacyConsent.IsDecided) yield break;
            var prompt = s_loading;
            if (prompt == null)
            {
                GameLogger.Warning("[Privacy] No privacy card on the loading screen; continuing with no consent.");
                PrivacyConsent.ContinueUndecided();
                yield break;
            }
            prompt.Open();
            while (!PrivacyConsent.IsDecided && s_loading == prompt) yield return null;
            prompt.Close();
        }

        void Open()
        {
            if (_open) return;
            _open = true;
            var message = _root.Q<Label>("privacy-consent__message");
            if (message != null) message.text = Message;
            _ads?.SetValueWithoutNotify(false);
            _analytics?.SetValueWithoutNotify(false);
            HUDController.SetElementVisible(_root, true);
            UIInputBlocker.SetModal(s_modalOwner, true);
            GameLogger.Info("[Privacy] Showing the privacy choice.");
        }

        internal void Close()
        {
            if (!_open) return;
            _open = false;
            HUDController.SetElementVisible(_root, false);
            UIInputBlocker.SetModal(s_modalOwner, false);
        }

        internal void Answer(bool personalisedAds, bool analytics) => PrivacyConsent.Set(personalisedAds, analytics);

        /// <summary>"Save my choices": the two toggles as they are.</summary>
        internal void Save() => Answer(_ads?.value ?? false, _analytics?.value ?? false);

        /// <summary>Test seam: the registered card.</summary>
        internal static PrivacyConsentPrompt Current => s_loading;

        /// <summary>Test seam: open the card as the loading screen would.</summary>
        internal void OpenForTests() => Open();
    }
}
