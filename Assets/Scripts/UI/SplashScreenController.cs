using System.Collections;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// First scene of the app: plays the company logo and nothing else, then hands over to the title screen
    /// (<see cref="LoadingScreenController"/>), which does all the loading.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class SplashScreenController : MonoBehaviour
    {
        // One clip per orientation, played once per launch; a tap skips it. Raw files in StreamingAssets, played by
        // URL: the iOS build runs Unity on Linux, which cannot import H.264 .mp4 files, so an imported VideoClip
        // arrived empty and the logo never showed on iPhone or iPad. The device's own decoder plays the raw file.
        internal const string PortraitFile  = "Splash/logo_portrait.mp4";
        internal const string LandscapeFile = "Splash/logo_landscape.mp4";

        private const float LogoFadeSeconds = 0.4f;
        private const int   LogoFrameRate   = 60;   // the clips are 60 fps; phones default to 30

        /// <summary>
        /// True from launch until the company logo has ended. Heavy startup work (ads, store) waits for it:
        /// it blocks the main thread, which made the video stutter.
        /// </summary>
        public static bool LogoPlaying { get; private set; }

        private static bool s_logoPlayed;
        private SplashLogoPlayer _logo;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetLogoPlayed() => s_logoPlayed = LogoPlaying = false;

        private static bool Portrait => Screen.height >= Screen.width;

        private void Awake()
        {
            // In Awake, so it is set before PremiumServicesBootstrap's services reach their Start.
            LogoPlaying = !s_logoPlayed;

            // The logo covers the whole screen: draw nothing behind it.
            var cam = FindFirstObjectByType<Camera>();
            if (cam == null) return;
            cam.clearFlags      = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.cullingMask     = 0;
            cam.allowHDR        = cam.allowMSAA = false;
        }

        private IEnumerator Start()
        {
            // Dev builds: a dev-console request ('crew test') boots this launch into a dev scene. Checked before the
            // game loads anything, so no save or service singleton follows into it.
            if (DevBootScene.TryConsume(out string devScene))
            {
                GameLogger.Info($"[Splash] Dev boot into '{devScene}'");
                LogoPlaying = false;
                UnityEngine.SceneManagement.SceneManager.LoadScene(devScene);
                yield break;
            }

            // Not shown again when maintenance sends a player back here.
            var overlay = GetComponent<UIDocument>().rootVisualElement.Q("splash-logo");
            bool portrait = Portrait;
            // Already shown at this launch: keep that showing's report for 'splash status'.
            if (LogoPlaying && overlay == null)
                SplashLogoPlayer.Report("Not played: the splash UI has no 'splash-logo' element.");
            if (LogoPlaying && overlay != null)
            {
                s_logoPlayed = true;
                _logo = new SplashLogoPlayer(gameObject, overlay, ClipUrl(portrait ? PortraitFile : LandscapeFile), portrait);

                int frameRate = Application.targetFrameRate;
                Application.targetFrameRate = LogoFrameRate;
                yield return _logo.Play();
                yield return _logo.FadeOut(LogoFadeSeconds);
                Application.targetFrameRate = frameRate;
            }
            LogoPlaying = false;

            LaunchGate.Pending = true;
            SceneLoader.GoTo("GameScene");
        }

        /// <summary>Where the player reads a StreamingAssets file (a jar: URL inside the Android package).</summary>
        internal static string ClipUrl(string file) => Application.streamingAssetsPath + "/" + file;

        private void OnDestroy()
        {
            LogoPlaying = false;
            _logo?.Release();
        }
    }
}
