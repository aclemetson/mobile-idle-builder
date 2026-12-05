using System.Collections;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.Video;

namespace MobileIdleBuilder
{
    /// <summary>
    /// First scene of the app: plays the company logo and nothing else, then hands over to the title screen
    /// (<see cref="LoadingScreenController"/>), which does all the loading.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class SplashScreenController : MonoBehaviour
    {
        // One clip per orientation. Plays once per launch; a tap skips it.
        [SerializeField] private VideoClip logoPortrait;
        [SerializeField] private VideoClip logoLandscape;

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
            LogoPlaying = !s_logoPlayed && (Portrait ? logoPortrait : logoLandscape) != null;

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
            // Not shown again when maintenance sends a player back here.
            var overlay = GetComponent<UIDocument>().rootVisualElement.Q("splash-logo");
            bool portrait = Portrait;
            var clip = portrait ? logoPortrait : logoLandscape;
            if (LogoPlaying && overlay != null && clip != null)
            {
                s_logoPlayed = true;
                _logo = new SplashLogoPlayer(gameObject, overlay, clip, portrait);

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

        private void OnDestroy()
        {
            LogoPlaying = false;
            _logo?.Release();
        }
    }
}
