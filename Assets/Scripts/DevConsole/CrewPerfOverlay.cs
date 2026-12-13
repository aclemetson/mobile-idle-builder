#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;
using MobileIdleBuilder.Crew;
using Unity.Profiling;
using UnityEngine;

namespace MobileIdleBuilder.Dev
{
    /// <summary>
    /// C10c: the small on-screen readout of <c>crew perf &lt;n&gt;</c> (dev builds and the Editor only). Over the last 5 seconds:
    /// frame ms average and p95, the crew's managed work a frame (<see cref="CrewPerfStats.ServiceMs"/>, and the hauler's 4 Hz tick on its own),
    /// the move system's scheduling ms (<see cref="CrewSpikeStats.MoveMs"/>; the jobs run on worker threads), GC allocation a second and flow-field
    /// rebuilds a second. IMGUI, like the C0 spike's readout (<c>crew test</c> boots a separate scene; that one cannot be shown over the live world).
    /// </summary>
    public sealed class CrewPerfOverlay : MonoBehaviour
    {
        const float Window = 5f;
        static CrewPerfOverlay _instance;

        public static void Show()
        {
            if (_instance != null) return;
            var go = new GameObject(nameof(CrewPerfOverlay));
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<CrewPerfOverlay>();
        }

        public static void Hide()
        {
            if (_instance != null) Destroy(_instance.gameObject);
            _instance = null;
        }

        struct Sample { public float T, Frame, Service, Haul, Move; public long Gc; public int Builds; }

        readonly List<Sample> _samples = new List<Sample>();
        readonly List<float> _sort = new List<float>();
        ProfilerRecorder _gc;
        int _lastBuilds = -1;
        string _text = "collecting...";
        float _nextText;
        GUIStyle _style;

        void OnEnable() => _gc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
        void OnDisable() => _gc.Dispose();

        void Update()
        {
            var cache = CrewNavHost.Cache;
            int total = cache != null ? cache.TotalFieldBuilds : 0;
            int builds = _lastBuilds >= 0 && total >= _lastBuilds ? total - _lastBuilds : 0;
            _lastBuilds = total;
            _samples.Add(new Sample
            {
                T = Time.unscaledTime, Frame = Time.unscaledDeltaTime * 1000f, Service = (float)CrewPerfStats.ServiceMs, Haul = (float)CrewPerfStats.HaulMs,
                Move = (float)CrewSpikeStats.MoveMs, Gc = _gc.Valid ? _gc.LastValue : 0, Builds = builds,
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
            float frame = 0, service = 0, move = 0, haulMax = 0;
            long gc = 0; int builds = 0;
            _sort.Clear();
            foreach (var s in _samples)
            {
                frame += s.Frame; service += s.Service; move += s.Move; gc += s.Gc; builds += s.Builds;
                if (s.Haul > haulMax) haulMax = s.Haul;
                _sort.Add(s.Frame);
            }
            _sort.Sort();
            float p95 = _sort[Mathf.Min(n - 1, (int)(n * 0.95f))];
            var crew = CrewService.Instance;
            return $"crew perf  workers {crew?.Roster.Count ?? 0}  grid {CrewNavHost.Width}x{CrewNavHost.Height}\n"
                 + $"frame {frame / n:0.0} ms avg  {p95:0.0} ms p95  ({n / span:0} fps)\n"
                 + $"crew systems {service / n:0.00} ms avg  hauler tick max {haulMax:0.00} ms\n"
                 + $"move system (schedule) {move / n:0.00} ms\n"
                 + $"GC alloc {gc / span / 1024.0:0.0} KB/s\n"
                 + $"flow-field rebuilds {builds / span:0.0}/s";
        }

        void OnGUI()
        {
            _style ??= new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, wordWrap = false };
            _style.fontSize = Mathf.Max(14, Screen.height / 45);
            _style.normal.textColor = Color.white;
            var size = _style.CalcSize(new GUIContent(_text));
            GUI.Box(new Rect(8, Screen.height * 0.12f, size.x + 16, size.y + 12), _text, _style);
        }
    }
}
#endif
