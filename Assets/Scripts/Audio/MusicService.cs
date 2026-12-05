using UnityEngine;
using UnityEngine.SceneManagement;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Background music: each world plays its own theme (<see cref="MusicTracks"/>). A track change
    /// (switching world, or the game loading into a different world than the title screen played)
    /// fades the old track out and the new one in (<see cref="MusicFader"/>); the same track keeps
    /// playing through scene loads (title screen, prestige reload).
    /// <para>
    /// The save is not loaded on the title screen, so until <see cref="ECSLoadBridge.IsLoaded"/> it
    /// plays the last world heard (PlayerPrefs <see cref="LastWorldKey"/>). The splash stays silent.
    /// Volume = <see cref="SettingsData.musicVolume"/> x fade; master volume is the AudioListener's.
    /// Fades run on unscaled time, so a paused game (dialogues set timeScale 0) still fades.
    /// </para>
    /// Self-bootstrapped (no scene placement, nothing to wire), persists across scenes.
    /// </summary>
    public class MusicService : SingletonMonoBehaviour<MusicService>
    {
        protected override bool PersistAcrossScenes => true;

        internal const string LastWorldKey    = "music_last_world";
        const string          SplashSceneName = "SplashScene";
        const float           MaxFadeStep     = 0.1f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Bootstrap()
        {
            if (Instance != null) return;
            new GameObject(nameof(MusicService)).AddComponent<MusicService>();
        }

        readonly MusicFader _fader = new MusicFader();
        AudioSource _source;
        string      _lastWorldId;

        /// <summary>Resources path of the track playing (or fading out), null when silent.</summary>
        public string CurrentTrack => _fader.Current;

        protected override void Awake()
        {
            base.Awake();
            if (Instance != this) return;

            _source = gameObject.AddComponent<AudioSource>();
            _source.loop         = true;
            _source.playOnAwake  = false;
            _source.spatialBlend = 0f;
            _source.priority     = 0;      // never culled for sound effects
            _source.volume       = 0f;
            _lastWorldId = PlayerPrefs.GetString(LastWorldKey, MusicTracks.DefaultWorldId);
        }

        void Update()
        {
            _fader.Target = DesiredTrack();
            // Cap the step: a world switch is one long frame (the grid handoff), and an uncapped
            // step would finish the whole fade-out inside it, cutting the old track instead.
            switch (_fader.Tick(Mathf.Min(Time.unscaledDeltaTime, MaxFadeStep)))
            {
                case MusicFadeAction.Start: Play(_fader.Current); break;
                case MusicFadeAction.Stop:  StopClip();           break;
            }
            float musicVolume = SettingsService.Instance?.Current?.musicVolume ?? 1f;
            _source.volume = _fader.Volume * Mathf.Clamp01(musicVolume);
        }

        string DesiredTrack()
        {
            if (SceneManager.GetActiveScene().name == SplashSceneName) return null;

            string worldId = LoadedWorldId();
            if (worldId != null && worldId != _lastWorldId)
            {
                _lastWorldId = worldId;
                PlayerPrefs.SetString(LastWorldKey, worldId);
                PlayerPrefs.Save();
            }
            return MusicTracks.ForWorld(_lastWorldId);
        }

        /// <summary>The live world's id once the save is final, else null.</summary>
        static string LoadedWorldId()
        {
            var bridge = ECSLoadBridge.Instance;
            if (bridge == null || !bridge.IsLoaded) return null;
            var worlds = WorldService.Instance;
            return worlds != null ? worlds.GetWorld(worlds.ActiveIndex)?.id : null;
        }

        void Play(string track)
        {
            StopClip();
            var clip = Resources.Load<AudioClip>(track);
            if (clip == null)
            {
                GameLogger.Warning($"[MusicService] Missing music clip Resources/{track}");
                return;
            }
            _source.clip = clip;
            _source.Play();
            GameLogger.Info($"[MusicService] Playing {track}");
        }

        void StopClip()
        {
            var old = _source.clip;
            if (old == null) return;
            _source.Stop();
            _source.clip = null;
            Resources.UnloadAsset(old);    // free the old stream; only one theme is loaded at a time
        }
    }
}
