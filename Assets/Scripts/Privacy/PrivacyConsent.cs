using System;
using System.Threading.Tasks;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The player's privacy choice (f2, #536): personalised ads and analytics, asked once on first launch for
    /// everyone (<see cref="PrivacyConsentPrompt"/>) and changeable in Settings. Kept per device in PlayerPrefs,
    /// not in the save: it is read before any save loads (the ad and analytics SDKs need it at startup), and the
    /// SDKs it drives are per device too.
    ///
    /// Undecided counts as no consent, so nothing is collected or personalised before the player answers.
    /// Raising <see cref="CurrentVersion"/> (new purposes, new partners) asks everyone again.
    ///
    /// Consumers: <see cref="UnityConsentBridge"/> (Unity's EndUserConsent: analytics + Unity ads intents),
    /// <see cref="TelemetryService"/> (starts or stops collection), <see cref="AdConsent"/> (LevelPlay GDPR/CCPA
    /// flags, iOS ATT only when ads may be personalised).
    /// </summary>
    public static class PrivacyConsent
    {
        /// <summary>Version of the consent text and purposes. A stored answer below this is asked again.</summary>
        public const int CurrentVersion = 1;

        internal const string VersionKey   = "privacy.consent.version";
        internal const string AdsKey       = "privacy.consent.ads";
        internal const string AnalyticsKey = "privacy.consent.analytics";

        /// <summary>Storage seam so EditMode tests never write the Editor's real PlayerPrefs.</summary>
        internal interface IStore
        {
            int  GetInt(string key, int fallback);
            void SetInt(string key, int value);
            void Save();
        }

        sealed class PlayerPrefsStore : IStore
        {
            public int  GetInt(string key, int fallback) => PlayerPrefs.GetInt(key, fallback);
            public void SetInt(string key, int value)    => PlayerPrefs.SetInt(key, value);
            public void Save()                           => PlayerPrefs.Save();
        }

        static IStore s_store = new PlayerPrefsStore();

        /// <summary>Raised after the choice changes (first answer or a Settings toggle).</summary>
        public static event Action Changed;

        /// <summary>True once the player has answered the current version of the question.</summary>
        public static bool IsDecided => s_store.GetInt(VersionKey, 0) >= CurrentVersion;

        /// <summary>Ad partners may personalise ads (GDPR consent, not opted out of sale under CCPA).</summary>
        public static bool PersonalisedAds => IsDecided && s_store.GetInt(AdsKey, 0) == 1;

        /// <summary>Gameplay analytics may be collected (still also gated by the analytics.enabled flag).</summary>
        public static bool Analytics => IsDecided && s_store.GetInt(AnalyticsKey, 0) == 1;

        // Completed once the player has answered this launch, or the card could not be shown.
        static TaskCompletionSource<bool> s_settled = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        /// Finishes when there is an answer to act on: at once if the player already decided, otherwise when
        /// they answer the first-launch card. Ad init waits on this, so LevelPlay and the iOS tracking prompt
        /// never run on the "undecided" default while the card is still open.
        /// </summary>
        public static Task WhenSettledAsync() => IsDecided ? Task.CompletedTask : s_settled.Task;

        /// <summary>
        /// The card could not be shown (no loading-screen host): stop waiting and go on with no consent, so
        /// ads never hang on a question nobody can see.
        /// </summary>
        public static void ContinueUndecided() => s_settled.TrySetResult(false);

        /// <summary>Records the player's answer and tells every consumer.</summary>
        public static void Set(bool personalisedAds, bool analytics)
        {
            bool changed = !IsDecided || personalisedAds != PersonalisedAds || analytics != Analytics;
            s_store.SetInt(AdsKey, personalisedAds ? 1 : 0);
            s_store.SetInt(AnalyticsKey, analytics ? 1 : 0);
            s_store.SetInt(VersionKey, CurrentVersion);
            s_store.Save();
            GameLogger.Info($"[Privacy] Consent set: personalised ads {(personalisedAds ? "yes" : "no")}, " +
                            $"analytics {(analytics ? "yes" : "no")}.");
            if (changed) Changed?.Invoke();
            s_settled.TrySetResult(true);
        }

        /// <summary>One line for the dev console.</summary>
        public static string Describe()
            => IsDecided
                ? $"decided (v{s_store.GetInt(VersionKey, 0)}): personalised ads {PersonalisedAds}, analytics {Analytics}"
                : "not decided yet (treated as no consent)";

        /// <summary>
        /// Test seam: swap the storage. Pass null to restore PlayerPrefs. Subscribers are left alone (the real
        /// ones live for the Editor session); tests unsubscribe their own handlers.
        /// </summary>
        internal static void UseStoreForTests(IStore store)
        {
            s_store   = store ?? new PlayerPrefsStore();
            s_settled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }
}
