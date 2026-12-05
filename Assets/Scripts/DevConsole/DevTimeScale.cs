#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder.Dev
{
    /// <summary>
    /// The dev console's <c>time &lt;x&gt;</c>: runs the whole game x times faster (or slower) for testing.
    /// <list type="bullet">
    /// <item>Time.timeScale, re-asserted every frame (dialogue pauses still hold the game at 0, scene loads reset it).</item>
    /// <item>GameClock moves with the game time actually let through, so research, cooldowns, boosts and daily
    /// resets keep pace (the same rule as the playtest driver).</item>
    /// <item>ECS substeps: above 1x the SimulationSystemGroup runs fixed 1/30 s steps, as many per frame as the
    /// scaled time needs. Without them a frame's delta is capped (Time/World.MaximumDeltaTime) and a building
    /// finishes at most one craft per frame, so fast recipes would quietly lose output.</item>
    /// </list>
    /// While a playtest driver exists it owns Time.timeScale; the console hands the speed to it and keeps the
    /// substeps here. Nothing persists: the speed is gone after an app restart.
    /// </summary>
    public sealed class DevTimeScale : MonoBehaviour
    {
        public const float MinScale = 0.1f;
        public const float MaxScale = 100f;
        /// <summary>Game seconds per ECS step while sped up (a 30 fps frame).</summary>
        public const float SubstepSeconds = 1f / 30f;

        static DevTimeScale s_Instance;

        float _scale = 1f;
        float _origMaxDelta = -1f;
        float _origWorldMaxDelta = -1f;
        World _substepWorld;

        // Measured speed: game seconds per real second over a rolling window.
        double _winGame, _winReal;
        float  _measured = 1f;

        public static DevTimeScale Instance => s_Instance;
        public static float Requested => s_Instance != null ? s_Instance._scale : 1f;
        public static float Measured  => s_Instance != null ? s_Instance._measured : 1f;

        /// <summary>Clamps a requested speed to the allowed range.</summary>
        public static float Clamp(float scale) => Mathf.Clamp(scale, MinScale, MaxScale);

        /// <summary>The GameClock shift for one frame: the game time let through minus the real time that passed.</summary>
        public static double ClockShift(double gameDelta, double realDelta) => gameDelta - realDelta;

        /// <summary>
        /// Unity's frame cap while sped up. Time.maximumDeltaTime limits the UNSCALED frame time (then timeScale
        /// multiplies it), so a hitch adds at most this much real time, times the speed, of game time.
        /// </summary>
        public const float HitchCapSeconds = 0.1f;

        /// <summary>
        /// The ECS world's cap: exactly the most game time Unity can let through in one frame. ECS clips its own
        /// delta to World.MaximumDeltaTime (default 1/3 s), so without this a hitch at 20x gave the clocks 2 s of
        /// game time but production much less, and research ran ahead of the factory.
        /// </summary>
        public static float WorldMaxDeltaFor(float scale, float unityMaxDelta) => Mathf.Max(1f / 3f, unityMaxDelta * scale);

        /// <summary>Sets the speed (clamped). 1 removes the component and restores everything.</summary>
        public static float Set(float scale)
        {
            scale = Clamp(scale);
            if (Mathf.Approximately(scale, 1f)) { Off(); return 1f; }
            HookQuit();
            if (s_Instance == null)
            {
                var go = new GameObject("[DevTimeScale]");
                DontDestroyOnLoad(go);
                s_Instance = go.AddComponent<DevTimeScale>();
            }
            s_Instance._scale = scale;
            s_Instance._winGame = s_Instance._winReal = 0;
            s_Instance.ApplyLimits();
            Playtest.PlaytestDriver.Instance?.SetTimeScale(scale);
            return scale;
        }

        public static void Off()
        {
            Playtest.PlaytestDriver.Instance?.SetTimeScale(1f);
            if (s_Instance != null) Destroy(s_Instance.gameObject);
        }

        void ApplyLimits()
        {
            if (_origMaxDelta < 0) _origMaxDelta = Time.maximumDeltaTime;
            Time.maximumDeltaTime = _scale > 1f ? Mathf.Min(_origMaxDelta, HitchCapSeconds) : _origMaxDelta;
            float cap = WorldMaxDeltaFor(_scale, Time.maximumDeltaTime);

            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated) return;
            if (_substepWorld != world)
            {
                RestoreWorld();
                _substepWorld      = world;
                _origWorldMaxDelta = world.MaximumDeltaTime;
            }
            world.MaximumDeltaTime = _scale > 1f ? Mathf.Max(_origWorldMaxDelta, cap) : _origWorldMaxDelta;
            var sim = world.GetExistingSystemManaged<SimulationSystemGroup>();
            if (sim != null && _scale > 1f && sim.RateManager == null)
                sim.RateManager = new SubstepRateManager(SubstepSeconds);
            else if (sim != null && _scale <= 1f && sim.RateManager is SubstepRateManager)
                sim.RateManager = null;
        }

        void RestoreWorld()
        {
            if (_substepWorld == null || !_substepWorld.IsCreated) { _substepWorld = null; return; }
            var sim = _substepWorld.GetExistingSystemManaged<SimulationSystemGroup>();
            if (sim != null && sim.RateManager is SubstepRateManager) sim.RateManager = null;
            if (_origWorldMaxDelta > 0) _substepWorld.MaximumDeltaTime = _origWorldMaxDelta;
            _substepWorld = null;
        }

        void Update()
        {
            // The clock follows game time only while the game actually runs at another speed. Paused (dialogue),
            // at 1x, or loading, it stays on wall time as it does without 'time': otherwise the 0.1 s frame cap
            // would hold timers back through every long loading frame. The playtest driver keeps GameClock itself.
            if (Time.timeScale == 0f || Mathf.Approximately(Time.timeScale, 1f) || SceneLoader.IsTransitioning) return;
            if (Playtest.PlaytestDriver.Instance == null)
                GameClock.DevShift(TimeSpan.FromSeconds(ClockShift(Time.deltaTime, Time.unscaledDeltaTime)));

            _winGame += Time.deltaTime;
            _winReal += Time.unscaledDeltaTime;
            if (_winReal >= 2.0)
            {
                _measured = (float)(_winGame / _winReal);
                _winGame = _winReal = 0;
            }
        }

        void LateUpdate()
        {
            // A scene reload can bring a new default world; keep the substeps on it.
            if (_substepWorld != World.DefaultGameObjectInjectionWorld) ApplyLimits();
            if (Playtest.PlaytestDriver.Instance != null) return;           // the driver decides timeScale
            if (SceneLoader.IsTransitioning) return;                         // loading waits on scaled time
            var dialogue = DialogueControllerCache.Get();
            float target = dialogue != null && dialogue.IsPausingGame ? 0f : _scale;
            if (!Mathf.Approximately(Time.timeScale, target)) Time.timeScale = target;
        }

        static bool s_QuitHooked;

        // 'time off' keeps the game time already gained (timers stay where they got to), but the offset is a
        // static: without this it outlives Play Mode in the Editor (exiting Play raises Application.quitting)
        // and shifts every later GameClock read, e.g. in EditMode tests.
        static void HookQuit()
        {
            if (s_QuitHooked) return;
            s_QuitHooked = true;
            Application.quitting += () => { GameClock.DevReset(); s_QuitHooked = false; };
        }

        void OnDestroy()
        {
            if (s_Instance == this) s_Instance = null;
            RestoreWorld();
            if (_origMaxDelta > 0) Time.maximumDeltaTime = _origMaxDelta;
            if (!Mathf.Approximately(Time.timeScale, 0f)) Time.timeScale = 1f;
        }

        /// <summary>
        /// Splits each frame's game time into fixed steps, carrying the remainder to the next frame. Not Unity's
        /// FixedRateCatchUpManager: that one counts from t=0, so switching it on mid-session replayed all the game
        /// time since launch as extra production.
        /// </summary>
        internal sealed class SubstepRateManager : IRateManager
        {
            double _owed;
            bool   _pushed;

            public float Timestep { get; set; }

            public SubstepRateManager(float step) => Timestep = step;

            public bool ShouldGroupUpdate(ComponentSystemGroup group)
            {
                var world = group.World;
                if (_pushed) { world.PopTime(); _pushed = false; }
                else _owed += world.Time.DeltaTime;   // first call this frame

                if (_owed < Timestep) return false;
                _owed -= Timestep;
                world.PushTime(new Unity.Core.TimeData(world.Time.ElapsedTime - _owed, Timestep));
                _pushed = true;
                return true;
            }
        }

        /// <summary>Finds the scene's DialogueController at most once a second (it is reloaded with the scene).</summary>
        static class DialogueControllerCache
        {
            static DialogueController s_Dialogue;
            static float s_Next;

            public static DialogueController Get()
            {
                if (s_Dialogue == null && Time.realtimeSinceStartup >= s_Next)
                {
                    s_Dialogue = FindAnyObjectByType<DialogueController>();
                    s_Next = Time.realtimeSinceStartup + 1f;
                }
                return s_Dialogue;
            }
        }
    }
}
#endif
