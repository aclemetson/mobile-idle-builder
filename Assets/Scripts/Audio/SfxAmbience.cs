using System.Collections.Generic;
using Unity.Entities;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Target levels (0..1, before the catalog's mix level) for the looping beds. Pure, testable.
    /// Physics hums with its field; belts and harvesters get louder the more of them there are. Chemistry
    /// flows with water and a low furnace roar; Biology breathes. Build mode adds a hum in every world.
    /// </summary>
    public static class AmbienceMix
    {
        public const float BeltsForFull      = 60f;
        public const float HarvestersForFull = 12f;

        public static float Target(SfxLoop loop, bool loaded, string worldId, int belts, int harvesters, bool building)
        {
            if (!loaded) return 0f;
            bool chemistry = worldId == "world_chemistry";
            bool biology   = worldId == "world_biology";
            bool physics   = !chemistry && !biology;
            return loop switch
            {
                SfxLoop.Field      => physics ? 1f : 0f,
                SfxLoop.Belts      => physics && belts > 0 ? Scale(0.35f, belts / BeltsForFull) : 0f,
                SfxLoop.Harvesters => !biology && harvesters > 0 ? Scale(0.4f, harvesters / HarvestersForFull) : 0f,
                SfxLoop.Water      => chemistry ? (belts > 0 ? Scale(0.5f, belts / BeltsForFull) : 0.3f) : 0f,
                SfxLoop.Furnace    => chemistry ? 0.6f : 0f,
                SfxLoop.Living     => biology ? 1f : 0f,
                SfxLoop.BuildMode  => building ? 1f : 0f,
                _                  => 0f,
            };
        }

        // A floor so one belt is audible, rising to full at the "full" count.
        static float Scale(float floor, float fraction) => Mathf.Clamp01(floor + (1f - floor) * Mathf.Clamp01(fraction));
    }

    /// <summary>
    /// Runs the looping beds (<see cref="SfxLoop"/>) on <see cref="SfxService"/>'s GameObject: one AudioSource
    /// per loop, fading toward <see cref="AmbienceMix.Target"/>. Counts belts and harvesters from ECS every
    /// couple of seconds, and drops a distant thunder roll now and then in Chemistry's storm sky.
    /// Silent until the save is loaded (<see cref="ECSLoadBridge.IsLoaded"/>).
    /// </summary>
    public class SfxAmbience : MonoBehaviour
    {
        const float FadePerSecond = 0.5f;
        const float CountEvery    = 2f;

        /// <summary>Set by the placement controllers while the player is placing buildings or drawing belts.</summary>
        public static bool PlacingBuildings, PlacingBelts;

        readonly Dictionary<SfxLoop, AudioSource> _sources = new();
        readonly Dictionary<SfxLoop, float>       _levels  = new();
        int   _belts, _harvesters;
        float _nextCount, _nextThunder;
        EntityQuery _beltQuery, _harvesterQuery;
        World _queryWorld;

        void Awake()
        {
            foreach (SfxLoop loop in System.Enum.GetValues(typeof(SfxLoop)))
            {
                var s = gameObject.AddComponent<AudioSource>();
                s.loop = true; s.playOnAwake = false; s.spatialBlend = 0f; s.priority = 32; s.volume = 0f;
                _sources[loop] = s;
                _levels[loop]  = 0f;
            }
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        void OnDestroy() => SceneManager.sceneLoaded -= OnSceneLoaded;

        // A reload (prestige) destroys the controllers without telling us: start from "not placing".
        static void OnSceneLoaded(Scene s, LoadSceneMode m) { PlacingBuildings = false; PlacingBelts = false; }

        /// <summary>The live world's id once the save is final, else null.</summary>
        public static string LiveWorldId()
        {
            var bridge = ECSLoadBridge.Instance;
            if (bridge == null || !bridge.IsLoaded) return null;
            var worlds = WorldService.Instance;
            return worlds != null ? worlds.GetWorld(worlds.ActiveIndex)?.id : null;
        }

        void Update()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            bool loaded = ECSLoadBridge.Instance != null && ECSLoadBridge.Instance.IsLoaded;
            string world = loaded ? LiveWorldId() : null;
            if (loaded && Time.unscaledTime >= _nextCount) { _nextCount = Time.unscaledTime + CountEvery; Count(); }

            float settings = SfxService.SettingsVolume;
            bool building = PlacingBuildings || PlacingBelts;
            foreach (var pair in _sources)
            {
                var loop = pair.Key;
                float target = AmbienceMix.Target(loop, loaded, world, _belts, _harvesters, building);
                float level = Mathf.MoveTowards(_levels[loop], target, FadePerSecond * dt);
                _levels[loop] = level;
                Apply(loop, pair.Value, level * settings);
            }

            if (loaded && world == "world_chemistry") Thunder();
        }

        void Apply(SfxLoop loop, AudioSource source, float level)
        {
            if (level <= 0.001f)
            {
                if (source.isPlaying) source.Stop();
                return;
            }
            var (path, mix) = SfxCatalog.Loop(loop);
            if (source.clip == null)
            {
                source.clip = SfxService.Instance != null ? SfxService.Instance.Clip(path) : null;
                if (source.clip == null) return;
            }
            source.volume = level * mix;
            if (!source.isPlaying)
            {
                source.time = Random.Range(0f, source.clip.length * 0.9f);   // beds don't all start in step
                source.Play();
            }
        }

        void Thunder()
        {
            if (_nextThunder <= 0f) { _nextThunder = Time.unscaledTime + Random.Range(20f, 50f); return; }
            if (Time.unscaledTime < _nextThunder) return;
            _nextThunder = Time.unscaledTime + Random.Range(45f, 100f);
            Sfx.Play(SfxId.Storm);
        }

        void Count()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated) { _belts = _harvesters = 0; return; }
            if (_queryWorld != world)
            {
                _queryWorld     = world;
                _beltQuery      = world.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<ConveyorSegmentData>());
                _harvesterQuery = world.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<CollectorData>());
            }
            _belts      = _beltQuery.CalculateEntityCount();
            _harvesters = _harvesterQuery.CalculateEntityCount();
        }
    }
}
