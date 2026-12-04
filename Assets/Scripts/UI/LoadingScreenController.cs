using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    [RequireComponent(typeof(UIDocument))]
    public class LoadingScreenController : MonoBehaviour
    {
        private ProgressBar _progressBar;
        private Label _percentLabel;

        private void Start()
        {
            GameLogger.Info($"[LoadingScreen] Start — target: '{SceneLoader.TargetScene ?? "null"}'");

            var doc = GetComponent<UIDocument>();
            if (doc != null)
            {
                // Ensure this overlay renders above all game UI (DontDestroyOnLoad means it
                // survives into the destination scene where other UIDocuments exist at order 0).
                doc.sortingOrder = 100;

                var root = doc.rootVisualElement;
                LocalizedLabels.Bind(root);
                _progressBar  = root?.Q<ProgressBar>("progress-bar");
                _percentLabel = root?.Q<Label>("percent-label");

                var versionLabel = root?.Q<Label>("loading-version");
                if (versionLabel != null) versionLabel.text = VersionLabel.Format();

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
            float displayed = 0f;
            // Fast enough that the bar tracks real progress instead of adding >= 1.5 s of
            // animation on top of an already-finished load (#190).
            const float fillSpeed = 2f;
            float phase1LogTimer = 0f;

            while (op.progress < 0.9f || displayed < 0.9f)
            {
                float target = (op.progress / 0.9f) * 0.9f;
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

        private void OnDestroy()
        {
            SaveConflictPrompt.ReleaseLoadingScreen();
            SignInChooserPrompt.ReleaseLoadingScreen();
            PrivacyConsentPrompt.ReleaseLoadingScreen();
            LanguagePrompt.ReleaseLoadingScreen();
        }

        private void UpdateProgress(float pct)
        {
            if (_progressBar  != null) _progressBar.value  = pct;
            if (_percentLabel != null) _percentLabel.text  = $"{Mathf.RoundToInt(pct)}%";
        }
    }
}
