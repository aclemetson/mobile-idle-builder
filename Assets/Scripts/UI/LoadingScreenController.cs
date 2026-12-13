using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The title screen: game title over the space sky with the loading bar and version. Everything loads here,
    /// after the company logo and on every later reload (prestige, account deletion), then the game appears.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class LoadingScreenController : MonoBehaviour
    {
        private const float FadeInSeconds = 0.5f;

        private LoadingBar _progressBar;
        private Label _percentLabel;
        private Label _loadingLabel;
        private GameDataPackStatus _shownStatus = GameDataPackStatus.Idle;
        private VisualElement _root;
        private float _displayed;   // what the bar shows, 0-1

        private void Start()
        {
            GameLogger.Info($"[LoadingScreen] Start — target: '{SceneLoader.TargetScene ?? "null"}'");

            var doc = GetComponent<UIDocument>();
            if (doc != null)
            {
                // Ensure this overlay renders above all game UI (DontDestroyOnLoad means it
                // survives into the destination scene where other UIDocuments exist at order 0).
                doc.sortingOrder = 100;

                var root = _root = doc.rootVisualElement;
                LocalizedLabels.Bind(root);
                _progressBar  = root?.Q<LoadingBar>("progress-bar");
                _percentLabel = root?.Q<Label>("percent-label");
                _loadingLabel = root?.Q<Label>("loading-label");

                var versionLabel = root?.Q<Label>("loading-version");
                if (versionLabel != null) versionLabel.text = VersionLabel.Format();

                var sky = root?.Q("title-sky");
                var skyTexture = gameObject.AddComponent<TitleSky>().Texture;
                if (sky != null && skyTexture != null) sky.style.backgroundImage = Background.FromRenderTexture(skyTexture);
                StartCoroutine(FadeIn(sky, root?.Q("loading-root")));

                // "Two saves found" at startup is answered here, before the save is applied to ECS
                // (ECSLoadBridge waits for it), so the chosen save is the only one ever loaded.
                SaveConflictPrompt.InitLoadingScreen(root);
                // A fresh install picks Apple / Google / guest here (UGSCloudSaveService.FirstSignInChooser).
                SignInChooserPrompt.InitLoadingScreen(root);
                // First launch: the language, before any other window (f7, LanguagePrompt).
                LanguagePrompt.InitLoadingScreen(root);
                // First launch: the privacy choice, answered before GameScene loads (f2, PrivacyConsentPrompt).
                PrivacyConsentPrompt.InitLoadingScreen(root);
            }

            if (string.IsNullOrEmpty(SceneLoader.TargetScene))
            {
                GameLogger.Info("[LoadingScreen] No target scene set — cannot load.");
                return;
            }

            StartCoroutine(LoadAsync(SceneLoader.TargetScene));
        }

        // The balance data check runs in LaunchGate, or in SaveManager on a new install; either way it shows here.
        private void Update()
        {
            var status = GameDataPackService.Status;
            if (_loadingLabel == null || status == _shownStatus) return;
            _shownStatus = status;
            _loadingLabel.text = status switch
            {
                GameDataPackStatus.Checking    => Loc.Ui("Checking game data..."),
                GameDataPackStatus.Downloading => Loc.Ui("Downloading game data..."),
                _                              => Loc.Ui("Loading..."),
            };
        }

        private static IEnumerator FadeIn(params VisualElement[] elements)
        {
            for (float t = 0f; ; t += Mathf.Min(Time.unscaledDeltaTime, 0.05f))
            {
                foreach (var e in elements)
                    if (e != null) e.style.opacity = Mathf.Clamp01(t / FadeInSeconds);
                if (t >= FadeInSeconds) yield break;
                yield return null;
            }
        }

        private IEnumerator LoadAsync(string targetScene)
        {
            // Wait for keyboard-dismiss WINDOW_INSETS_CHANGED events to fully settle before
            // calling LoadSceneAsync.  On Android the keyboard animates out over ~40ms and
            // emits several waves of WINDOW_INSETS_CHANGED; each wave can trigger a Vulkan
            // swapchain resize.  If LoadSceneAsync starts while a resize is still in flight
            // the GPU deadlocks.  0.1s covers the full dismiss cascade; WaitForEndOfFrame
            // then ensures the GPU has presented its last frame before we touch it again
            // (WaitForSecondsRealtime resumes at Update time, not end-of-frame).
            yield return new WaitForSecondsRealtime(0.1f);

            yield return LanguagePrompt.AskIfNeeded();

            // First launch (or a new version of the question): the privacy choice comes before the scene loads,
            // so ads, analytics and UGS never start before the player has answered.
            yield return PrivacyConsentPrompt.AskIfNeeded();

            // Coming from the splash: never load GameScene during maintenance or on an unsupported version.
            if (LaunchGate.Pending && _root != null)
            {
                var creep = StartCoroutine(CreepDuringChecks());
                yield return LaunchGate.Run(_root);
                StopCoroutine(creep);
            }

            yield return new WaitForEndOfFrame();

            GameLogger.Info($"[LoadingScreen] Phase1 — beginning async load of '{targetScene}'");
            AsyncOperation op = SceneManager.LoadSceneAsync(targetScene);
            if (op == null)
            {
                GameLogger.Error($"[LoadingScreen] Scene '{targetScene}' not found in Build Profile.");
                SceneLoader.CompleteTransition();
                Destroy(gameObject);
                yield break;
            }
            op.allowSceneActivation = false;

            // Phase 1 — scene file loading (op.progress: 0→0.9, displayed: 0%→90%).
            float displayed = _displayed;
            // Fast enough that the bar tracks real progress instead of adding >= 1.5 s of
            // animation on top of an already-finished load (#190).
            const float fillSpeed = 2f;
            float phase1LogTimer = 0f;

            while (op.progress < 0.9f || displayed < 0.9f)
            {
                float target = Mathf.Max(displayed, op.progress);   // never backwards from the launch checks' share
                displayed = Mathf.MoveTowards(displayed, target, Time.deltaTime * fillSpeed);
                UpdateProgress(displayed * 100f);
                phase1LogTimer += Time.deltaTime;
                if (phase1LogTimer >= 2f)
                {
                    phase1LogTimer = 0f;
                    GameLogger.Info($"[LoadingScreen] Phase1 wait — op.progress={op.progress:F2}  displayed={displayed:F2}");
                }
                yield return null;
            }
            GameLogger.Info($"[LoadingScreen] Phase1 complete — op.progress={op.progress:F2}  displayed={displayed:F2}");

            // Phase 2 — ECS SubScene entity initialisation (90%→100%).
            DontDestroyOnLoad(gameObject);
            op.allowSceneActivation = true;
            yield return null; // one frame for Awake calls in the incoming scene to run

            bool hasBridge = ECSLoadBridge.Instance != null;
            GameLogger.Info($"[LoadingScreen] Phase2 — ECSLoadBridge.Instance={(hasBridge ? "found" : "NULL")}");

            if (hasBridge)
            {
                float logTimer = 0f;
                // The bridge is a scene object: if it goes away mid-wait there is nothing left to wait for.
                while (ECSLoadBridge.Instance != null && !ECSLoadBridge.Instance.IsLoaded)
                {
                    displayed = Mathf.MoveTowards(displayed, 0.99f, Time.deltaTime * 0.05f);
                    UpdateProgress(displayed * 100f);
                    logTimer += Time.unscaledDeltaTime;
                    if (logTimer >= 2f)
                    {
                        logTimer = 0f;
                        GameLogger.Info($"[LoadingScreen] Phase2 still waiting — IsLoaded=false  displayed={displayed:F2}  " +
                                        $"awaitingSaveChoice={SaveManager.Instance?.AwaitingSaveChoice ?? false}");
                    }
                    yield return null;
                }
                GameLogger.Info($"[LoadingScreen] Phase2 complete — bridge {(ECSLoadBridge.Instance != null ? "loaded" : "gone")}");
            }

            // Phase 3 — done; snap to 100%, brief hold, reveal destination UI, remove overlay.
            GameLogger.Info("[LoadingScreen] Phase3 — snapping to 100%");
            try { UpdateProgress(100f); }
            catch (System.Exception ex) { GameLogger.Error($"[LoadingScreen] UpdateProgress(100f) threw: {ex.Message}"); }

            GameLogger.Info("[LoadingScreen] Phase3 — pre-yield");
            yield return new WaitForSecondsRealtime(0.1f);

            GameLogger.Info("[LoadingScreen] Phase3 — post-yield, calling CompleteTransition");
            SceneLoader.CompleteTransition();

            GameLogger.Info("[LoadingScreen] Phase3 — post-CompleteTransition, calling Destroy");
            Destroy(gameObject);
            GameLogger.Info("[LoadingScreen] Overlay destroyed — transition complete");
        }

        // The launch checks have no progress of their own; a slow crawl shows the app is working.
        private IEnumerator CreepDuringChecks()
        {
            while (true)
            {
                _displayed = Mathf.MoveTowards(_displayed, 0.15f, Time.unscaledDeltaTime * 0.06f);
                UpdateProgress(_displayed * 100f);
                yield return null;
            }
        }

        private void OnDestroy()
        {
            SaveConflictPrompt.ReleaseLoadingScreen();
            SignInChooserPrompt.ReleaseLoadingScreen();
            PrivacyConsentPrompt.ReleaseLoadingScreen();
            LanguagePrompt.ReleaseLoadingScreen();
        }

        private void UpdateProgress(float pct)
        {
            if (_progressBar  != null) _progressBar.Progress = pct / 100f;
            if (_percentLabel != null) _percentLabel.text  = $"{Mathf.RoundToInt(pct)}%";
        }
    }
}
