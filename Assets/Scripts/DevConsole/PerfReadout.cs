#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;

namespace MobileIdleBuilder.Dev
{
    /// <summary>
    /// The <c>perf</c> dev console readout (dev builds and the Editor only), made to measure the two #958 findings that need a phone:
    /// item 2 (every building animates every frame) and item 5 (the building inspector restyles twice a second).
    ///
    /// Over the last 5 seconds it shows frame ms (average and p95), script ms (the main thread from the start of Update to the end of
    /// PreLateUpdate: ECS systems, MonoBehaviour Update and LateUpdate), main-thread ms (EarlyUpdate to the end of PostLateUpdate, so
    /// including render submission but not the wait for the next frame), GC allocation a second (where the player has that counter),
    /// the number of animated buildings and whether the inspector is open. The frame-rate cap hides headroom, so <c>perf uncap</c>
    /// lifts it while the readout is on; script ms and main-thread ms are not capped either way.
    ///
    /// <c>perf anim off</c> switches off the per-frame animation scripts of every building (the *Structure components and the port
    /// arrows). None of them has OnEnable/OnDisable, so switching them off only stops their Update. Compare script ms with
    /// <c>perf anim on</c> for item 2; open and close a building's inspector for item 5.
    /// </summary>
    public sealed class PerfReadout : MonoBehaviour
    {
        const float Window = 5f;

        /// <summary>The components <c>perf anim off</c> switches off: every building's per-frame animation script.</summary>
        internal static readonly Type[] AnimatedTypes =
        {
            typeof(BioOrganismStructure), typeof(CalorimeterStructure), typeof(ChemCycleStructure), typeof(ChemEquipmentStructure),
            typeof(CollectorStructure), typeof(CrewBuildingStructure), typeof(CrystalStructure), typeof(EnergyConstructStructure),
            typeof(EntropySinkStructure), typeof(MaterialsForgeStructure), typeof(MetalDrillStructure),
            typeof(MolecularSynthesizerStructure), typeof(SpringStructure), typeof(PortGroundArrow),
        };

        static PerfReadout _instance;
        static bool _animOff;
        static int _oldTarget, _oldVsync;
        static bool _uncapped;

        // Player loop timestamps (Stopwatch ticks), written by the inserted systems.
        static long _earlyStart, _updateStart, _scriptEnd, _frameEnd;
        static double _lastScriptMs, _lastMainMs;

        struct Sample { public float T, Frame, Script, Main; public long Gc; }

        readonly List<Sample> _samples = new List<Sample>();
        readonly List<float> _sort = new List<float>();
        ProfilerRecorder _gc;
        string _text = "collecting...";
        float _nextText;
        GUIStyle _style;

        // Marker types for the inserted player loop systems.
        struct PerfEarlyStart { }
        struct PerfUpdateStart { }
        struct PerfScriptEnd { }
        struct PerfFrameEnd { }

        public static bool Visible => _instance != null;
        public static bool AnimationsOff => _animOff;

        public static void Show()
        {
            if (_instance != null) return;
            var go = new GameObject(nameof(PerfReadout));
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<PerfReadout>();
        }

        public static void Hide()
        {
            if (_instance != null) Destroy(_instance.gameObject);
            _instance = null;
            Uncap(false);
            SetAnimations(true);
        }

        /// <summary>Lifts (or restores) the frame-rate cap: phones default to 30 fps, which hides how much time a frame has left.</summary>
        public static void Uncap(bool on)
        {
            if (on == _uncapped) return;
            if (on)
            {
                _oldTarget = Application.targetFrameRate; _oldVsync = QualitySettings.vSyncCount;
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 120;
            }
            else
            {
                Application.targetFrameRate = _oldTarget; QualitySettings.vSyncCount = _oldVsync;
            }
            _uncapped = on;
        }

        /// <summary>Switches every building's animation script on or off. Returns how many components changed.</summary>
        public static int SetAnimations(bool on)
        {
            _animOff = !on;
            int changed = 0;
            foreach (var type in AnimatedTypes)
                foreach (var obj in FindObjectsByType(type, FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    if (obj is Behaviour b && b.enabled != on) { b.enabled = on; changed++; }
            return changed;
        }

        /// <summary>Every building animation script in the scene (on or off).</summary>
        public static int CountAnimated()
        {
            int n = 0;
            foreach (var type in AnimatedTypes)
                n += FindObjectsByType(type, FindObjectsInactive.Exclude, FindObjectsSortMode.None).Length;
            return n;
        }

        void OnEnable()
        {
            _gc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
            InstallTimers();
        }

        void OnDisable()
        {
            _gc.Dispose();
            RemoveTimers();
        }

        int _animatedCount;
        float _nextCount;

        void Update()
        {
            // Buildings placed while the animations are off start switched on: keep them off.
            if (Time.unscaledTime >= _nextCount)
            {
                _nextCount = Time.unscaledTime + 1f;
                if (_animOff) SetAnimations(false);
                _animatedCount = CountAnimated();
            }
            _samples.Add(new Sample
            {
                T = Time.unscaledTime, Frame = Time.unscaledDeltaTime * 1000f, Script = (float)_lastScriptMs, Main = (float)_lastMainMs,
                Gc = _gc.Valid ? _gc.LastValue : -1,
            });
            float cutoff = Time.unscaledTime - Window;
            int drop = 0;
            while (drop < _samples.Count && _samples[drop].T < cutoff) drop++;
            if (drop > 0) _samples.RemoveRange(0, drop);
            if (Time.unscaledTime >= _nextText) { _nextText = Time.unscaledTime + 0.5f; _text = Format(); }
        }

        string Format()
        {
            int n = _samples.Count;
            if (n < 2) return "collecting...";
            double span = _samples[n - 1].T - _samples[0].T;
            if (span <= 0.0) return "collecting...";
            float frame = 0, script = 0, main = 0;
            long gc = 0; bool gcValid = true;
            foreach (var s in _samples)
            {
                frame += s.Frame; script += s.Script; main += s.Main;
                if (s.Gc < 0) gcValid = false; else gc += s.Gc;
            }
            var inspector = FindAnyObjectByType<HUDBuildingInspectorSubController>();
            bool inspectorOpen = inspector != null && inspector.IsOpen;
            string gcText = gcValid ? $"{gc / span / 1024.0:0.0} KB/s" : "n/a in this build";
            return $"perf  {(_uncapped ? "uncapped" : "capped")}  inspector {(inspectorOpen ? "OPEN" : "closed")}\n"
                 + $"frame {frame / n:0.0} ms avg  {P95(s => s.Frame):0.0} ms p95  ({n / span:0} fps)\n"
                 + $"scripts {script / n:0.00} ms avg  {P95(s => s.Script):0.00} p95\n"
                 + $"main thread {main / n:0.00} ms avg  {P95(s => s.Main):0.00} p95\n"
                 + $"GC alloc {gcText}\n"
                 + $"building anims {_animatedCount} {(_animOff ? "OFF" : "on")}";
        }

        /// <summary>The readout plus the device, for pasting into a bug report or chat (<c>perf copy</c>).</summary>
        public static string Report()
        {
            string readout = _instance != null ? _instance.Format() : "readout off (type 'perf' first and wait 5 s)";
            int q = QualitySettings.GetQualityLevel();
            string quality = q >= 0 && q < QualitySettings.names.Length ? QualitySettings.names[q] : q.ToString();
            return readout + "\n"
                 + $"device {SystemInfo.deviceModel} | {SystemInfo.graphicsDeviceName} | {SystemInfo.systemMemorySize} MB | {SystemInfo.processorCount} cores\n"
                 + $"screen {Screen.width}x{Screen.height} | quality {quality} | target fps {Application.targetFrameRate} vsync {QualitySettings.vSyncCount}\n"
                 + $"version {Application.version} | {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC";
        }

        float P95(Func<Sample, float> pick)
        {
            _sort.Clear();
            foreach (var s in _samples) _sort.Add(pick(s));
            _sort.Sort();
            return _sort[Mathf.Min(_sort.Count - 1, (int)(_sort.Count * 0.95f))];
        }

        void OnGUI()
        {
            _style ??= new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, wordWrap = false };
            _style.fontSize = Mathf.Max(14, Screen.height / 45);
            _style.normal.textColor = Color.white;
            var size = _style.CalcSize(new GUIContent(_text));
            GUI.Box(new Rect(8, Screen.height * 0.12f, size.x + 16, size.y + 12), _text, _style);
        }

        // ---- Player loop timers ----

        static void InstallTimers()
        {
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            RemoveOurs(ref loop);
            Insert(ref loop, typeof(EarlyUpdate), first: true, typeof(PerfEarlyStart), () => _earlyStart = Stopwatch.GetTimestamp());
            Insert(ref loop, typeof(UnityEngine.PlayerLoop.Update), first: true, typeof(PerfUpdateStart), () => _updateStart = Stopwatch.GetTimestamp());
            Insert(ref loop, typeof(PreLateUpdate), first: false, typeof(PerfScriptEnd), () =>
            {
                _scriptEnd = Stopwatch.GetTimestamp();
                if (_updateStart != 0) _lastScriptMs = (_scriptEnd - _updateStart) * 1000.0 / Stopwatch.Frequency;
            });
            Insert(ref loop, typeof(PostLateUpdate), first: false, typeof(PerfFrameEnd), () =>
            {
                _frameEnd = Stopwatch.GetTimestamp();
                if (_earlyStart != 0) _lastMainMs = (_frameEnd - _earlyStart) * 1000.0 / Stopwatch.Frequency;
            });
            PlayerLoop.SetPlayerLoop(loop);
        }

        static void RemoveTimers()
        {
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            if (RemoveOurs(ref loop)) PlayerLoop.SetPlayerLoop(loop);
            _earlyStart = _updateStart = _scriptEnd = _frameEnd = 0;
            _lastScriptMs = _lastMainMs = 0;
        }

        internal static bool IsOurs(Type t) =>
            t == typeof(PerfEarlyStart) || t == typeof(PerfUpdateStart) || t == typeof(PerfScriptEnd) || t == typeof(PerfFrameEnd);

        static void Insert(ref PlayerLoopSystem loop, Type phase, bool first, Type marker, PlayerLoopSystem.UpdateFunction run)
        {
            var subs = loop.subSystemList;
            if (subs == null) return;
            for (int i = 0; i < subs.Length; i++)
            {
                if (subs[i].type != phase) continue;
                var list = new List<PlayerLoopSystem>(subs[i].subSystemList ?? Array.Empty<PlayerLoopSystem>());
                var sys = new PlayerLoopSystem { type = marker, updateDelegate = run };
                if (first) list.Insert(0, sys); else list.Add(sys);
                subs[i].subSystemList = list.ToArray();
                return;
            }
        }

        /// <summary>Removes the readout's timers from a player loop, at any depth. True when any was found.</summary>
        internal static bool RemoveOurs(ref PlayerLoopSystem loop)
        {
            if (loop.subSystemList == null) return false;
            bool found = false;
            var kept = new List<PlayerLoopSystem>(loop.subSystemList.Length);
            foreach (var sub in loop.subSystemList)
            {
                if (IsOurs(sub.type)) { found = true; continue; }
                var copy = sub;
                if (RemoveOurs(ref copy)) found = true;
                kept.Add(copy);
            }
            if (found) loop.subSystemList = kept.ToArray();
            return found;
        }

        internal static void InstallTimersForTest() => InstallTimers();
        internal static void RemoveTimersForTest() => RemoveTimers();
        internal static int CountOurs(PlayerLoopSystem loop)
        {
            int n = IsOurs(loop.type) ? 1 : 0;
            if (loop.subSystemList != null) foreach (var s in loop.subSystemList) n += CountOurs(s);
            return n;
        }
    }
}
#endif
