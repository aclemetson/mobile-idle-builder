using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
using UnityEngine.Video;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Plays the Clemtek Softworks logo over the splash (clips rendered by scripts/clemtek_logo), from a raw file in
    /// StreamingAssets (see <see cref="SplashScreenController"/> for why not an imported VideoClip). A tap skips it. The last frame stays up until the caller fades it to black.
    /// </summary>
    public sealed class SplashLogoPlayer
    {
        private const float PrepareTimeout = 5f;
        private const float UnitySplashTimeout = 6f;

        // Black before the logo: the GPU is still catching up with the launch, which made the first frames stutter.
        private const float MinSettle = 0.5f, MaxSettle = 1f;
        private const int   SmoothFrames = 12;

        // Unity stops video while the app is not in front (a system pop-up at launch), and it may not resume.
        private const float StallRetry = 0.5f, StallTimeout = 1.5f;

        // Share of each clip (width, height) the finished logo needs, with a small margin. Screens of another
        // shape may crop the clip down to this, never further.
        internal static readonly Vector2 PortraitSafe  = new Vector2(0.86f, 0.36f);
        internal static readonly Vector2 LandscapeSafe = new Vector2(0.70f, 0.76f);

        private readonly VisualElement _overlay;
        private readonly VisualElement _frame;
        private readonly VideoPlayer _player;
        private RenderTexture _texture;   // made once the video's size is known
        private readonly Vector2 _safe;
        private bool _skipped, _finished, _failed;
        private string _error;

        /// <summary>How the logo went at this launch, for the dev console's <c>splash status</c>.</summary>
        public static string LastReport { get; private set; } = "The splash scene did not run at this launch.";

        internal static void Report(string line)
        {
            LastReport = line;
            GameLogger.Info($"[Splash] {line}");
        }

        public SplashLogoPlayer(GameObject host, VisualElement overlay, string url, bool portrait)
        {
            _overlay = overlay;
            _frame   = overlay.Q("splash-logo-video");
            _safe    = portrait ? PortraitSafe : LandscapeSafe;

            _player = host.AddComponent<VideoPlayer>();
            _player.playOnAwake     = false;
            _player.source          = VideoSource.Url;
            _player.url             = url;
            _player.isLooping       = false;
            _player.skipOnDrop      = true;
            _player.renderMode      = VideoRenderMode.RenderTexture;
            _player.audioOutputMode = VideoAudioOutputMode.Direct;
            // The default clock is the audio DSP clock. On iOS at a cold launch it may not run yet, and the video
            // then never leaves its first (black) frame: the logo did not show on iPhone or iPad.
            _player.timeUpdateMode  = VideoTimeUpdateMode.UnscaledGameTime;
            _player.loopPointReached += _ => _finished = true;
            _player.errorReceived    += (_, message) =>
            {
                GameLogger.Warning($"[Splash] Logo video failed: {message}");
                _error  = message;
                _failed = true;
            };

            _overlay.RegisterCallback<GeometryChangedEvent>(_ => Layout());
            _overlay.RegisterCallback<PointerDownEvent>(_ => _skipped = true);
        }

        /// <summary>Ends when the clip finishes, is skipped or fails.</summary>
        public IEnumerator Play()
        {
            float waited = 0f;
            _player.Prepare();
            while (!_player.isPrepared && !_failed && !_skipped)
            {
                waited += Step();
                if (waited > PrepareTimeout)
                {
                    GameLogger.Warning("[Splash] Logo video took too long to prepare; skipping it.");
                    _failed = true;
                }
                yield return null;
            }
            if (_failed || _skipped)
            {
                Report(_skipped ? $"Skipped by a tap while preparing ({waited:F2}s)."
                     : _error != null ? $"Video error while preparing {_player.url}: {_error}"
                     : $"Not prepared after {waited:F2}s ({_player.url}); skipped.");
                yield break;
            }
            ShowTexture((int)_player.width, (int)_player.height);

            // Unity's own splash can still cover the screen while this scene already runs.
            for (float t = 0f; !SplashScreen.isFinished && t < UnitySplashTimeout; t += Step())
                yield return null;

            float settling = 0f;
            for (int smooth = 0; settling < MaxSettle && !_skipped && (settling < MinSettle || smooth < SmoothFrames); settling += Step())
            {
                yield return null;
                smooth = Time.unscaledDeltaTime < 0.025f ? smooth + 1 : 0;
            }
            if (_skipped)
            {
                Report($"Skipped by a tap before playing (prepared in {waited:F2}s).");
                yield break;
            }

            _player.Play();
            float left = (float)_player.length + 1f;   // in case the end event never comes
            float began = Time.realtimeSinceStartup, longest = 0f;
            int frames = 0;
            long shown = -1;
            float stalled = 0f, nextRetry = StallRetry;
            string ending = "timed out";
            while (!_finished && !_skipped && !_failed && left > 0f)
            {
                left -= Step();
                yield return null;
                frames++;
                longest = Mathf.Max(longest, Time.unscaledDeltaTime);

                if (_player.frame != shown)
                {
                    shown     = _player.frame;
                    stalled   = 0f;
                    nextRetry = StallRetry;
                    continue;
                }
                stalled += Step();
                if (stalled > StallTimeout)
                {
                    GameLogger.Warning($"[Splash] Logo video stuck on frame {shown}; moving on.");
                    ending = $"stuck on frame {shown}";
                    break;
                }
                if (stalled > nextRetry && !_player.isPlaying)
                {
                    nextRetry += StallRetry;
                    _player.Play();
                }
            }
            if (_finished) ending = "finished";
            else if (_skipped) ending = "skipped by a tap";
            else if (_failed) ending = $"video error: {_error}";
            Report($"Logo {ending}: prepared in {waited:F2}s, settled in {settling:F2}s, video frame {_player.frame}/{_player.frameCount}, " +
                   $"{frames} screen frames in {Time.realtimeSinceStartup - began:F2}s, longest frame {longest * 1000f:F0} ms, " +
                   $"{_player.width}x{_player.height}.");

            if (_skipped) _player.Pause();   // silences it and keeps the frame
        }

        // Frame time with long freezes capped: a slow launch blocks the main thread for seconds, and that
        // must not count as the video being slow. Unscaled, so a paused game can't hang it either.
        private static float Step() => Mathf.Min(Time.unscaledDeltaTime, 0.1f);

        /// <summary>Fades the last frame to black.</summary>
        public IEnumerator FadeOut(float seconds)
        {
            for (float t = 0f; t < seconds && !_failed; t += Step())
            {
                _frame.style.opacity = 1f - t / seconds;
                yield return null;
            }
            _frame.style.opacity = 0f;
            _player.Stop();
        }

        /// <summary>Call from OnDestroy: the texture is not a scene object, so it would leak.</summary>
        public void Release()
        {
            if (_player != null) _player.targetTexture = null;
            if (_texture == null) return;
            _texture.Release();
            Object.Destroy(_texture);
        }

        // Starts black, so nothing shows before the first video frame lands.
        private void ShowTexture(int width, int height)
        {
            _texture = new RenderTexture(Mathf.Max(1, width), Mathf.Max(1, height), 0) { name = "SplashLogo" };
            var previous = RenderTexture.active;
            RenderTexture.active = _texture;
            GL.Clear(false, true, Color.black);
            RenderTexture.active = previous;

            _player.targetTexture        = _texture;
            _frame.style.backgroundImage = Background.FromRenderTexture(_texture);
            Layout();
        }

        private void Layout()
        {
            if (_texture == null) return;
            var area = new Vector2(_overlay.resolvedStyle.width, _overlay.resolvedStyle.height);
            if (!(area.x > 0f && area.y > 0f)) return;
            Rect r = FitRect(area, new Vector2(_texture.width, _texture.height), _safe);
            _frame.style.left   = r.x;
            _frame.style.top    = r.y;
            _frame.style.width  = r.width;
            _frame.style.height = r.height;
        }

        /// <summary>
        /// Where to draw a clip on a screen: centred, filling the screen if it can without cropping into
        /// the clip's <paramref name="safe"/> share, else as large as keeps that share visible.
        /// </summary>
        internal static Rect FitRect(Vector2 screen, Vector2 clip, Vector2 safe)
        {
            float cover = Mathf.Max(screen.x / clip.x, screen.y / clip.y);
            float limit = Mathf.Min(screen.x / (clip.x * safe.x), screen.y / (clip.y * safe.y));
            Vector2 size = clip * Mathf.Min(cover, limit);
            return new Rect((screen - size) * 0.5f, size);
        }
    }
}
