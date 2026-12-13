using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Plays sound effects: <c>Sfx.Play(SfxId.Tap)</c> from anywhere. A small pool of 2D AudioSources; each
    /// sound has its level, repeat limit and pitch spread in <see cref="SfxCatalog"/>. Volume =
    /// <see cref="SettingsData.sfxVolume"/> x the catalog level; master volume is the AudioListener's.
    /// Repeat limits use unscaled time, so a paused game (dialogues set timeScale 0) still clicks.
    /// Also owns the looping beds (<see cref="SfxAmbience"/>) on the same GameObject.
    /// Self-bootstrapped (no scene placement, nothing to wire), persists across scenes.
    /// </summary>
    public class SfxService : SingletonMonoBehaviour<SfxService>
    {
        protected override bool PersistAcrossScenes => true;

        const int PoolSize = 8;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Bootstrap()
        {
            if (Instance != null) return;
            new GameObject(nameof(SfxService)).AddComponent<SfxService>();
        }

        readonly AudioSource[]                  _pool = new AudioSource[PoolSize];
        readonly Dictionary<string, AudioClip>  _clips = new();
        readonly SfxRateLimiter                 _limiter = new();
        int _next;

        /// <summary>Effects volume from Settings, 0..1.</summary>
        public static float SettingsVolume => Mathf.Clamp01(SettingsService.Instance?.Current?.sfxVolume ?? 1f);

        protected override void Awake()
        {
            base.Awake();
            if (Instance != this) return;
            for (int i = 0; i < PoolSize; i++)
            {
                var s = gameObject.AddComponent<AudioSource>();
                s.playOnAwake  = false;
                s.spatialBlend = 0f;
                s.priority     = 64;      // below the music (0), above nothing in particular
                _pool[i] = s;
            }
            gameObject.AddComponent<SfxAmbience>();
            gameObject.AddComponent<SfxWatchers>();
        }

        /// <summary>Plays <paramref name="id"/> unless it played too recently. Pitch and level scale on top of the catalog's.</summary>
        public void PlayOne(SfxId id, float pitch = 1f, float volumeScale = 1f)
        {
            if (!SfxCatalog.Has(id)) return;
            var def = SfxCatalog.Get(id);
            if (!_limiter.TryPlay(id, Time.unscaledTime, def.MinInterval)) return;
            float volume = def.Volume * volumeScale * SettingsVolume;
            if (volume <= 0.001f) return;
            var clip = Clip(SfxCatalog.ClipPath(id));
            if (clip == null) return;

            var source = NextSource();
            source.pitch  = pitch * SfxCatalog.Pitch(def, Random.value);
            source.volume = volume;
            source.clip   = clip;
            source.Play();
        }

        /// <summary>Counts <paramref name="id"/> as just played without playing it: a more specific sound covered it.</summary>
        public void Hold(SfxId id)
        {
            if (SfxCatalog.Has(id)) _limiter.TryPlay(id, Time.unscaledTime, 0f);
        }

        /// <summary>Loads (once) and returns a clip, or null when it is missing.</summary>
        internal AudioClip Clip(string path)
        {
            if (_clips.TryGetValue(path, out var clip)) return clip;
            clip = Resources.Load<AudioClip>(path);
            if (clip == null) GameLogger.Warning($"[SfxService] Missing sound Resources/{path}");
            _clips[path] = clip;
            return clip;
        }

        // A free source if there is one, else the one that started longest ago.
        AudioSource NextSource()
        {
            for (int i = 0; i < PoolSize; i++)
            {
                var s = _pool[(_next + i) % PoolSize];
                if (!s.isPlaying) { _next = (_next + i + 1) % PoolSize; return s; }
            }
            var oldest = _pool[_next];
            _next = (_next + 1) % PoolSize;
            return oldest;
        }
    }

    /// <summary>
    /// Short entry point for game code: <c>Sfx.Play(SfxId.Tap)</c>. Silent until the service exists. Key moments
    /// also vibrate (<see cref="HapticMap"/>, p3), whatever the volume.
    /// </summary>
    public static class Sfx
    {
        public static void Play(SfxId id, float pitch = 1f, float volumeScale = 1f)
        {
            SfxService.Instance?.PlayOne(id, pitch, volumeScale);
            Haptics.ForSfx(id);
        }

        /// <summary>Plays <paramref name="id"/> and keeps <paramref name="covered"/> quiet for its repeat limit.</summary>
        public static void PlayInstead(SfxId id, SfxId covered)
        {
            Play(id);
            SfxService.Instance?.Hold(covered);
        }

        /// <summary>The placement sound of the live world.</summary>
        public static void PlayPlace() => Play(SfxCatalog.PlaceFor(SfxAmbience.LiveWorldId()));
    }
}
