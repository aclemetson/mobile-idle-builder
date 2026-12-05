using System.Collections;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.Video;

namespace MobileIdleBuilder
{
    [RequireComponent(typeof(UIDocument))]
    public class SplashScreenController : MonoBehaviour
    {
        // Minimum time the game title stays up. The maintenance gate runs in parallel from the start, so
        // the title ends at max(totalDuration, gate finished) instead of totalDuration + gate (#190).
        [SerializeField] private float totalDuration  = 2f;
        [SerializeField] private float fadeInDuration = 0.5f;
        [SerializeField] private float maintenanceTimeoutSeconds = 4f;

        // Company logo, one clip per orientation. Plays once per launch; a tap skips it.
        [SerializeField] private VideoClip logoPortrait;
        [SerializeField] private VideoClip logoLandscape;

        private const float LogoFadeSeconds = 0.6f;

        // The title's camera: the Physics sky's black hole sits above the title and drifts slowly.
        private const float SkyFov        = 50f;
        private const float BlackHoleY    = 0.45f;   // -1 bottom .. 1 top of the screen
        private const float SkyDriftSpeed = 0.35f;   // degrees per second
        private static readonly Vector3 BlackHoleDir = new(0.42f, -0.30f, 0.86f);   // SpaceSky.shader _BHDir

        private static bool s_logoPlayed;
        private SplashLogoPlayer _logo;
        private Transform _skyCamera;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetLogoPlayed() => s_logoPlayed = false;

        private void Awake()
        {
            // SplashScene shares gamePanelSettings with LoadingScreen and GameScene, whose UIScaler
            // components set its scale at runtime. Without this the splash (and its maintenance
            // overlay) rendered at the asset's saved 1x on a fresh launch but at the scaled size
            // after a mid-session maintenance kick-out (#195).
            var doc = GetComponent<UIDocument>();
            if (doc != null && doc.panelSettings != null)
                doc.panelSettings.scale = UIScaler.ScaleForScreen(Screen.width, Screen.height);
        }

        private IEnumerator Start()
        {
            var root    = GetComponent<UIDocument>().rootVisualElement;
            LocalizedLabels.Bind(root);
            var content = root.Q("splash-content");
            float started = Time.realtimeSinceStartup;

            // Maintenance gate: never load GameScene while maintenance is enabled and reachable.
            // Fail-open inside the gate keeps offline players from being locked out. Started now so
            // UGS init + Remote Config fetch overlap the splash instead of following it.
            var maintTask = MaintenanceGate.IsUnderMaintenanceAsync(maintenanceTimeoutSeconds);

            // Company logo first; not shown again when maintenance sends a player back here.
            bool portrait = Screen.height >= Screen.width;
            var clip      = portrait ? logoPortrait : logoLandscape;
            var overlay   = root.Q("splash-logo");
            if (!s_logoPlayed && clip != null && overlay != null)
            {
                s_logoPlayed = true;
                _logo = new SplashLogoPlayer(gameObject, overlay, clip, portrait);
                yield return _logo.Play();
            }

            // Only now: drawing the sky behind the video would cost frames for nothing.
            ShowSky(root);
            if (_logo != null)
            {
                if (_logo.Succeeded) yield return _logo.FadeOut(LogoFadeSeconds);
                else _logo.Hide();
            }

            // Then the game title over the space sky. A tap moves on.
            float titleStarted = Time.realtimeSinceStartup;
            bool tapped = false;
            root.RegisterCallback<PointerDownEvent>(_ => tapped = true);
            float elapsed = 0f;
            while (elapsed < fadeInDuration)
            {
                elapsed += Time.unscaledDeltaTime;   // a paused game can land here
                float t = Mathf.Clamp01(elapsed / fadeInDuration);
                if (content != null) content.style.opacity = t;
                yield return null;
            }

            if (content != null) content.style.opacity = 1f;

            // Hand off once the title has had its time (or a tap) and the gate has answered.
            yield return new WaitUntil(() =>
                maintTask.IsCompleted && (tapped || Time.realtimeSinceStartup - titleStarted >= totalDuration));
            GameLogger.Info($"[Splash] Leaving after {Time.realtimeSinceStartup - started:F2}s");

            if (maintTask.Result)
                ShowMaintenance(root);
            else
                ContinueOrPromptUpdate(root);
        }

        private void OnDestroy() => _logo?.Release();

        private void Update()
        {
            if (_skyCamera != null) _skyCamera.Rotate(0f, SkyDriftSpeed * Time.deltaTime, 0f, Space.Self);
        }

        /// <summary>Puts the Physics world's space sky behind the title. Without it the plain dark background stays.</summary>
        private void ShowSky(VisualElement root)
        {
            var cam = FindFirstObjectByType<Camera>();   // the splash camera has no MainCamera tag
            if (cam == null || !SpaceBackdrop.Apply(cam, new WorldTheme { backdrop = SpaceBackdrop.BackdropId })) return;

            cam.fieldOfView = SkyFov;
            float pitch = Mathf.Atan(BlackHoleY * Mathf.Tan(SkyFov * 0.5f * Mathf.Deg2Rad)) * Mathf.Rad2Deg;
            _skyCamera = cam.transform;
            _skyCamera.rotation = Quaternion.LookRotation(BlackHoleDir) * Quaternion.Euler(pitch, 0f, 0f);
            root.Q("splash-root")?.AddToClassList("splash-root--sky");
        }

        /// <summary>The maintenance and update panels need the plain background to stay readable.</summary>
        private void HideSky(VisualElement root) => root.Q("splash-root")?.RemoveFromClassList("splash-root--sky");

        /// <summary>
        /// Update prompt (<see cref="AppUpdateCheck"/>, flag <c>update.enabled</c>): uses the flags the
        /// maintenance gate just fetched, or the cached ones when it timed out. An older build pauses here
        /// with an Update link; "Later" continues unless the build is below the minimum.
        /// </summary>
        private void ContinueOrPromptUpdate(VisualElement root)
        {
            string current = Application.version;
            var kind = AppUpdateCheck.Evaluate(current);
            GameLogger.Info($"[Update] current={current} latest={AppUpdateCheck.LatestVersion} " +
                            $"min={AppUpdateCheck.MinimumVersion} enabled={FeatureFlags.UpdateEnabled} -> {kind}");

            if (kind == AppUpdateKind.None || !ShowUpdate(root, kind, current))
                SceneLoader.GoTo("GameScene");
        }

        /// <summary>Shows the update panel. False if the panel is missing from the UXML (then the game just loads).</summary>
        private bool ShowUpdate(VisualElement root, AppUpdateKind kind, string current)
        {
            var panel    = root.Q("update-panel");
            var message  = root.Q<Label>("update-message");
            var versions = root.Q<Label>("update-versions");
            var update   = root.Q<Button>("btn-update");
            var later    = root.Q<Button>("btn-update-later");
            if (panel == null)
            {
                GameLogger.Warning("[Update] update-panel missing from SplashScreen.uxml; loading the game.");
                return false;
            }

            string url = AppUpdateCheck.UpdateUrl;
            bool required = kind == AppUpdateKind.Required;
            _logo?.Hide();
            HideSky(root);

            var content = root.Q("splash-content");
            if (content != null) content.style.display = DisplayStyle.None;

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
            if (later != null)
            {
                later.style.display = required ? DisplayStyle.None : DisplayStyle.Flex;
                later.clicked += () => SceneLoader.GoTo("GameScene");
            }

            panel.RemoveFromClassList("hidden");
            return true;
        }

        private void ShowMaintenance(VisualElement root)
        {
            GameLogger.Info("[Maintenance] Active — showing maintenance screen, not loading GameScene.");
            _logo?.Hide();
            HideSky(root);

            var content = root.Q("splash-content");
            var panel   = root.Q("maintenance-panel");
            var message = root.Q<Label>("maintenance-message");
            var time    = root.Q<Label>("maintenance-time");
            var retry   = root.Q<Button>("btn-maintenance-retry");

            if (content != null) content.style.display = DisplayStyle.None;

            if (message != null) message.text = FeatureFlags.MaintenanceMessage;
            if (time != null)
            {
                string t = MaintenanceGate.FormatEstimatedReturn(FeatureFlags.MaintenanceUntilUtc);
                time.text = t;
                time.style.display = string.IsNullOrEmpty(t) ? DisplayStyle.None : DisplayStyle.Flex;
            }

            if (retry != null)
                retry.clicked += () => StartCoroutine(RetryRoutine(root));

            if (panel != null) panel.RemoveFromClassList("hidden");
        }

        private IEnumerator RetryRoutine(VisualElement root)
        {
            var retry = root.Q<Button>("btn-maintenance-retry");
            if (retry != null) retry.SetEnabled(false);

            var task = MaintenanceGate.IsUnderMaintenanceAsync(maintenanceTimeoutSeconds);
            yield return new WaitUntil(() => task.IsCompleted);

            if (!task.Result)
            {
                root.Q("maintenance-panel")?.AddToClassList("hidden");
                ContinueOrPromptUpdate(root);
            }
            else if (retry != null)
                retry.SetEnabled(true); // still under maintenance — allow another retry
        }
    }
}
