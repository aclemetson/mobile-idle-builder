using System;
using UnityEngine;
#if ENABLE_UNITY_CONSENT
using UnityEngine.UnityConsent;
#endif

namespace MobileIdleBuilder
{
    /// <summary>
    /// Unity's Developer Data consent signal (<c>EndUserConsent</c>, Unity 6.2+), which UGS Analytics 6.3 uses
    /// instead of the obsolete Start/StopDataCollection (#536).
    ///
    /// Analytics intent: the analytics SDK starts collecting when it reads Granted (at UGS init or later), and
    /// Unity treats no signal at all as granted. So every launch sets an explicit Denied before any scene loads,
    /// and only <see cref="TelemetryService"/> grants it, once the player consented AND analytics.enabled is on.
    /// Whatever a past session left behind can never start collection on its own.
    ///
    /// Ads intent: follows <see cref="PrivacyConsent.PersonalisedAds"/> (Unity's own ad products read it; the
    /// LevelPlay flags are set in <see cref="AdConsent"/>).
    /// </summary>
    public static class UnityConsentBridge
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Boot()
        {
            Set(analytics: false, ads: PrivacyConsent.PersonalisedAds);
            PrivacyConsent.Changed += () => SetAds(PrivacyConsent.PersonalisedAds);
        }

        /// <summary>Grants or denies analytics. Returns false if the signal could not be set.</summary>
        public static bool SetAnalytics(bool granted) => Set(analytics: granted, ads: null);

        /// <summary>Grants or denies personalised ads for Unity's ad products.</summary>
        public static void SetAds(bool granted) => Set(analytics: null, ads: granted);

        /// <summary>Changes the given intents and keeps the other one as it is.</summary>
        static bool Set(bool? analytics, bool? ads)
        {
#if ENABLE_UNITY_CONSENT
            try
            {
                ConsentState state = EndUserConsent.GetConsentState();
                if (analytics.HasValue) state.AnalyticsIntent = analytics.Value ? ConsentStatus.Granted : ConsentStatus.Denied;
                if (ads.HasValue)       state.AdsIntent       = ads.Value       ? ConsentStatus.Granted : ConsentStatus.Denied;
                EndUserConsent.SetConsentState(state);
                return true;
            }
            catch (Exception ex)
            {
                GameLogger.Warning($"[Privacy] EndUserConsent.SetConsentState failed: {ex.Message}");
                return false;
            }
#else
            GameLogger.Warning("[Privacy] ENABLE_UNITY_CONSENT is not defined: Unity's consent API is missing, " +
                               "analytics cannot be started.");
            return false;
#endif
        }

        /// <summary>One line for the dev console.</summary>
        public static string Describe()
        {
#if ENABLE_UNITY_CONSENT
            try
            {
                ConsentState state = EndUserConsent.GetConsentState();
                return $"EndUserConsent: analytics {state.AnalyticsIntent}, ads {state.AdsIntent}";
            }
            catch (Exception ex) { return $"EndUserConsent: unreadable ({ex.Message})"; }
#else
            return "EndUserConsent: not available (ENABLE_UNITY_CONSENT undefined)";
#endif
        }
    }
}
