using System;
using System.Collections.Generic;
using System.Threading.Tasks;
#if UNITY_IOS && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif
#if LEVELPLAY_ADS
using Unity.Services.LevelPlay;
#endif

namespace MobileIdleBuilder
{
    /// <summary>
    /// Central place for ad-related privacy consent. On iOS 14+ the App Tracking Transparency (ATT) prompt is
    /// shown before LevelPlay initialises, so the ad SDK sees the player's choice from its first request.
    /// Android needs no runtime prompt (the AD_ID permission comes in with play-services-ads-identifier).
    ///
    /// Native side: Assets/Plugins/iOS/TrackingAuthorization.mm. Info.plist usage string and framework link:
    /// Assets/Scripts/Editor/IOSTrackingPostProcess.cs. Editor and Android return immediately.
    /// </summary>
    public static class AdConsent
    {
        /// <summary>ATTrackingManagerAuthorizationStatus values.</summary>
        public enum TrackingStatus { NotDetermined = 0, Restricted = 1, Denied = 2, Authorized = 3 }

        // The prompt only appears while the app is active, and the player may leave it open. Ads must
        // not wait forever on it: after this, init goes ahead and the SDK treats tracking as not allowed.
        const double MaxWaitSeconds = 60;
        const int PollMilliseconds = 250;

        /// <summary>
        /// LevelPlay network keys that get the GDPR consent (LevelPlay docs, "Regulation advanced settings").
        /// ironSource is the only network mediated today; Unity Ads is listed so adding it later never runs
        /// without the player's answer. Add a key here with every network enabled in the dashboard.
        /// </summary>
        internal static readonly string[] GdprNetworks = { "IronSource", "UnityAds" };

        /// <summary>The per-network GDPR consents LevelPlay gets for this answer (pure; tested).</summary>
        internal static Dictionary<string, bool> NetworkConsents(bool personalisedAds)
        {
            var consents = new Dictionary<string, bool>();
            foreach (string network in GdprNetworks) consents[network] = personalisedAds;
            return consents;
        }

        /// <summary>
        /// Passes the player's privacy choice (<see cref="PrivacyConsent"/>, f2) to LevelPlay: GDPR consent per
        /// network, and the CCPA "do not sell" flag when personalised ads are declined. Call before LevelPlay.Init
        /// (LevelPlay's rule) and again whenever the choice changes. A no-op without the SDK.
        /// </summary>
        public static void ApplyToAdNetworks()
        {
            bool ads = PrivacyConsent.PersonalisedAds;
#if LEVELPLAY_ADS
            try
            {
                LevelPlayPrivacySettings.SetGDPRConsents(NetworkConsents(ads));
                LevelPlayPrivacySettings.SetCCPA(!ads);
            }
            catch (Exception e)
            {
                GameLogger.Warning($"[Ads] Could not pass the privacy choice to LevelPlay: {e.Message}");
                return;
            }
#endif
            GameLogger.Info($"[Ads] Privacy choice for ad networks: personalised {(ads ? "allowed" : "declined")}.");
        }

        /// <summary>
        /// Whether to show the iOS tracking prompt at all: only when the player allowed personalised ads in our
        /// own privacy card. After a "no" there, asking again for tracking would contradict it.
        /// </summary>
        internal static bool ShouldAskForTracking(bool personalisedAds) => personalisedAds;

        /// <summary>Requests tracking consent if the platform requires it, and waits for the answer.</summary>
        public static async Task RequestIfNeededAsync()
        {
            if (!ShouldAskForTracking(PrivacyConsent.PersonalisedAds))
            {
                GameLogger.Info("[Ads] Tracking prompt skipped: personalised ads declined in the privacy choice.");
                return;
            }
#if UNITY_IOS && !UNITY_EDITOR
            if ((TrackingStatus)MIB_TrackingAuthorizationStatus() != TrackingStatus.NotDetermined) return;

            MIB_RequestTrackingAuthorization();
            DateTime deadline = DateTime.UtcNow.AddSeconds(MaxWaitSeconds);
            TrackingStatus status;
            while ((status = (TrackingStatus)MIB_TrackingAuthorizationStatus()) == TrackingStatus.NotDetermined
                   && DateTime.UtcNow < deadline)
                await Task.Delay(PollMilliseconds);
            GameLogger.Info($"[Ads] App Tracking Transparency: {status}");
#else
            await Task.CompletedTask;
#endif
        }

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern int MIB_TrackingAuthorizationStatus();
        [DllImport("__Internal")] static extern void MIB_RequestTrackingAuthorization();
#endif
    }
}
