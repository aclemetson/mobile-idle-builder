using System.Collections;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The checks between the splash and the game, shown on the title screen (LoadingScreen.uxml): maintenance
    /// (<see cref="MaintenanceGate"/>), then the update prompt (<see cref="AppUpdateCheck"/>), then the live-ops
    /// balance data (<see cref="GameDataPackService"/>, #765). Only a load that comes from the splash runs them (<see cref="Pending"/>); prestige and other reloads do not.
    /// </summary>
    public static class LaunchGate
    {
        private const float MaintenanceTimeoutSeconds = 4f;

        /// <summary>Set by the splash: the next load must pass the checks first.</summary>
        public static bool Pending { get; set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetPending() => Pending = false;

        /// <summary>Ends when the game may load. It never ends for a build below the minimum version.</summary>
        public static IEnumerator Run(VisualElement root)
        {
            Pending = false;
            GameDataPackService.BeginLaunch();

            // Fail-open inside the gate keeps offline players from being locked out.
            while (true)
            {
                var check = MaintenanceGate.IsUnderMaintenanceAsync(MaintenanceTimeoutSeconds);
                while (!check.IsCompleted) yield return null;
                if (!check.Result) break;
                yield return ShowMaintenance(root);   // until the player taps Retry
            }
            root.Q("maintenance-panel")?.AddToClassList("hidden");

            // Uses the flags the maintenance gate just fetched, or the cached ones when it timed out.
            string current = Application.version;
            var kind = AppUpdateCheck.Evaluate(current);
            GameLogger.Info($"[Update] current={current} latest={AppUpdateCheck.LatestVersion} " +
                            $"min={AppUpdateCheck.MinimumVersion} enabled={FeatureFlags.UpdateEnabled} -> {kind}");
            if (kind != AppUpdateKind.None) yield return ShowUpdate(root, kind, current);

            ShowTitle(root, true);

            // Nothing has loaded yet, so the whole game starts on the new numbers. Bounded: never blocks play.
            yield return GameDataPackService.Run();
        }

        /// <summary>The panels need the plain background to stay readable, so the title and sky step aside.</summary>
        private static void ShowTitle(VisualElement root, bool shown)
        {
            root.Q("loading-root")?.EnableInClassList("hidden", !shown);
            root.Q("title-sky")?.EnableInClassList("hidden", !shown);
        }

        private static IEnumerator ShowMaintenance(VisualElement root)
        {
            GameLogger.Info("[Maintenance] Active — showing maintenance screen, not loading GameScene.");
            ShowTitle(root, false);

            var message = root.Q<Label>("maintenance-message");
            var time    = root.Q<Label>("maintenance-time");
            var retry   = root.Q<Button>("btn-maintenance-retry");

            if (message != null) message.text = FeatureFlags.MaintenanceMessage;
            if (time != null)
            {
                string t = MaintenanceGate.FormatEstimatedReturn(FeatureFlags.MaintenanceUntilUtc);
                time.text = t;
                time.style.display = string.IsNullOrEmpty(t) ? DisplayStyle.None : DisplayStyle.Flex;
            }
            root.Q("maintenance-panel")?.RemoveFromClassList("hidden");

            bool tapped = false;
            void OnRetry() => tapped = true;
            if (retry != null)
            {
                retry.SetEnabled(true);
                retry.clicked += OnRetry;
            }
            while (!tapped) yield return null;
            retry.clicked -= OnRetry;
            retry.SetEnabled(false);   // until the new check answers
        }

        /// <summary>"Later" continues, unless the build is below the minimum.</summary>
        private static IEnumerator ShowUpdate(VisualElement root, AppUpdateKind kind, string current)
        {
            var panel    = root.Q("update-panel");
            var message  = root.Q<Label>("update-message");
            var versions = root.Q<Label>("update-versions");
            var update   = root.Q<Button>("btn-update");
            var later    = root.Q<Button>("btn-update-later");
            if (panel == null || later == null)
            {
                GameLogger.Warning("[Update] update-panel missing from LoadingScreen.uxml; loading the game.");
                yield break;
            }

            string url = AppUpdateCheck.UpdateUrl;
            bool required = kind == AppUpdateKind.Required;
            ShowTitle(root, false);

            if (message != null)
            {
                string body = FeatureFlags.UpdateMessage;
                if (required) body += "\n" + Loc.Ui("This version is no longer supported. Please update to keep playing.");
                if (string.IsNullOrEmpty(url))
                    body += AppUpdateCheck.IsIos ? "\n" + Loc.Ui("Update from the App Store.") : "\n" + Loc.Ui("Update from the Play Store.");
                message.text = body;
            }
            if (versions != null)
            {
                string target = required && string.IsNullOrEmpty(AppUpdateCheck.LatestVersion)
                    ? AppUpdateCheck.MinimumVersion : AppUpdateCheck.LatestVersion;
                versions.text = Loc.Ui("Installed {0}  ·  Available {1}", current, target);
            }
            if (update != null)
            {
                update.style.display = string.IsNullOrEmpty(url) ? DisplayStyle.None : DisplayStyle.Flex;
                update.clicked += () =>
                {
                    GameLogger.Info($"[Update] Opening {url}");
                    Application.OpenURL(url);
                };
            }

            bool continued = false;
            later.style.display = required ? DisplayStyle.None : DisplayStyle.Flex;
            later.clicked += () => continued = true;
            panel.RemoveFromClassList("hidden");
            while (!continued) yield return null;
            panel.AddToClassList("hidden");
        }
    }
}
