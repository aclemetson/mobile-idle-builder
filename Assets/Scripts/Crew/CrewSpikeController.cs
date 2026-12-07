using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace MobileIdleBuilder.Crew
{
    /// <summary>
    /// C0 spike driver for Assets/Scenes/Dev/CrewSpike.unity: builds a square grid with random obstacle
    /// blocks and a few destinations, spawns walking agents (ECS, moved by <see cref="CrewMoveSystem"/>),
    /// draws them with GPU instancing and shows an on-screen readout with agent/grid buttons.
    /// <see cref="StartBenchmark"/> runs the measurement table and logs it (and keeps it in <see cref="LastReport"/>).
    /// Dev scene only: it touches no save, service or game singleton.
    /// </summary>
    public sealed class CrewSpikeController : MonoBehaviour
    {
        public static readonly int[] AgentOptions = { 50, 100, 200, 400 };
        public static readonly int[] GridOptions  = { 20, 30, 40, 60 };
        const int Batch = 500;

        [SerializeField] Shader shader;
        [SerializeField] int gridSize = 40;
        [SerializeField] int agentCount = 200;
        [SerializeField] int destinationCount = 8;
        [SerializeField, Range(0f, 0.4f)] float obstacleFill = 0.2f;
        [SerializeField] int seed = 12345;

        public static CrewSpikeController Instance { get; private set; }
        public static string LastReport = "";
        public bool BenchmarkRunning { get; private set; }

        World _world;
        EntityManager _em;
        Entity _navEntity;
        EntityQuery _agentQuery;
        CrewFlowFieldCache _cache;
        Unity.Mathematics.Random _rng;

        Mesh _worker, _glyph, _cube, _quad;
        Material _matWorker, _matGlyph, _matObstacle, _matGround, _matDest;
        NativeArray<Matrix4x4> _agentMatrices, _glyphMatrices;
        readonly List<Matrix4x4> _obstacleMatrices = new List<Matrix4x4>();
        readonly List<Matrix4x4> _destMatrices = new List<Matrix4x4>();

        // readout (exponential averages)
        float _frameMs, _moveMs, _renderMs, _pathMsFrame;
        double _lastRebuildMs; int _lastRebuildFields;
        double _renderMsRaw;

        void Awake()
        {
            Instance = this;
            _worker = CrewMeshes.Worker();
            _glyph  = CrewMeshes.QuestionMark();
            _cube   = CrewMeshes.Cube();
            _quad   = CrewMeshes.Quad();
            if (shader == null) shader = Shader.Find("MobileIdleBuilder/CrewInstanced");
            _matWorker   = MakeMaterial(new Color(0.25f, 0.55f, 0.95f));
            _matGlyph    = MakeMaterial(new Color(1f, 0.92f, 0.2f), 1f);
            _matObstacle = MakeMaterial(new Color(0.45f, 0.45f, 0.5f));
            _matGround   = MakeMaterial(new Color(0.16f, 0.18f, 0.2f), 1f);
            _matDest     = MakeMaterial(new Color(0.2f, 0.8f, 0.35f), 1f);
        }

        Material MakeMaterial(Color c, float ambient = 0.45f)
        {
            var m = new Material(shader) { enableInstancing = true, name = "Crew_" + c };
            m.SetColor("_BaseColor", c);
            m.SetFloat("_Ambient", ambient);
            return m;
        }

        void Start()
        {
            _world = World.DefaultGameObjectInjectionWorld;
            _em = _world.EntityManager;
            _agentQuery = _em.CreateEntityQuery(ComponentType.ReadWrite<CrewAgent>());
            Setup(gridSize, agentCount);
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (_world != null && _world.IsCreated)
            {
                _em.DestroyEntity(_agentQuery);
                if (_em.Exists(_navEntity)) _em.DestroyEntity(_navEntity);
            }
            _cache?.Dispose();
            if (_agentMatrices.IsCreated) _agentMatrices.Dispose();
            if (_glyphMatrices.IsCreated) _glyphMatrices.Dispose();
        }

        // ------------------------------------------------------------------ setup

        public void Setup(int size, int agents)
        {
            gridSize = size; agentCount = agents;
            _rng = new Unity.Mathematics.Random((uint)(seed + size * 7919));

            _em.CompleteAllTrackedJobs();
            _em.DestroyEntity(_agentQuery);
            _cache?.Dispose();
            _cache = new CrewFlowFieldCache(size, size, 32);

            // Destinations first (spread out), then obstacle blocks that keep a ring around them free.
            var reserved = new HashSet<int>();
            int dests = Mathf.Min(destinationCount, 32);
            for (int d = 0, tries = 0; d < dests && tries < 1000; tries++)
            {
                int x = _rng.NextInt(1, size - 1), y = _rng.NextInt(1, size - 1);
                bool far = true;
                for (int i = 0; i < _cache.DestCount && far; i++)
                {
                    int c = _cache.DestCells[i];
                    far = math.abs(c % size - x) + math.abs(c / size - y) >= size / 4;
                }
                if (!far && tries < 900) continue;
                _cache.GetOrAddDestination(x, y);
                for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) reserved.Add((y + dy) * size + x + dx);
                d++;
            }

            int target = (int)(size * size * obstacleFill), filled = 0;
            for (int tries = 0; filled < target && tries < 5000; tries++)
                filled += PlaceBlock(reserved, false);

            _cache.RebuildStale();
            _lastRebuildMs = _cache.LastRebuildMs; _lastRebuildFields = _cache.LastRebuildCount;
            UpsertNav();
            RebuildStaticMatrices();
            SpawnAgents(agents);
            FitCamera();
        }

        /// <summary>Places one random 1-3 x 1-3 obstacle block; returns the cells newly blocked.</summary>
        int PlaceBlock(HashSet<int> reserved, bool avoidAgents)
        {
            int size = gridSize;
            int w = _rng.NextInt(1, 4), h = _rng.NextInt(1, 4);
            int x0 = _rng.NextInt(0, size - w + 1), y0 = _rng.NextInt(0, size - h + 1);
            for (int y = y0; y < y0 + h; y++)
            for (int x = x0; x < x0 + w; x++)
                if (reserved != null && reserved.Contains(y * size + x)) return 0;
            int n = 0;
            for (int y = y0; y < y0 + h; y++)
            for (int x = x0; x < x0 + w; x++)
                if (!_cache.IsBlocked(x, y)) { _cache.SetBlocked(x, y, true); n++; }
            return n;
        }

        void SpawnAgents(int count)
        {
            var arch = _em.CreateArchetype(typeof(CrewAgent));
            using var ents = _em.CreateEntity(arch, count, Allocator.Temp);
            int size = gridSize;
            for (int i = 0; i < count; i++)
            {
                int x, y, guard = 0;
                do { x = _rng.NextInt(0, size); y = _rng.NextInt(0, size); }
                while (_cache.IsBlocked(x, y) && ++guard < 100);
                _em.SetComponentData(ents[i], new CrewAgent
                {
                    Position = new float2(x + _rng.NextFloat(0.2f, 0.8f), y + _rng.NextFloat(0.2f, 0.8f)),
                    Cell = -1,
                    Target = _rng.NextInt(0, math.max(1, _cache.DestCount)),
                    Speed = _rng.NextFloat(1.4f, 2.0f),
                    State = CrewAgentState.Walking,
                    Heading = new float2(0, 1),
                    Seed = _rng.NextUInt() | 1u,
                });
            }
            EnsureMatrixCapacity(count);
        }

        void UpsertNav()
        {
            if (_navEntity == Entity.Null || !_em.Exists(_navEntity))
                _navEntity = _em.CreateEntity(typeof(CrewNav));
            _em.SetComponentData(_navEntity, _cache.ToNav());
        }

        void EnsureMatrixCapacity(int n)
        {
            if (_agentMatrices.IsCreated && _agentMatrices.Length >= n) return;
            if (_agentMatrices.IsCreated) _agentMatrices.Dispose();
            if (_glyphMatrices.IsCreated) _glyphMatrices.Dispose();
            _agentMatrices = new NativeArray<Matrix4x4>(math.max(n, 16), Allocator.Persistent);
            _glyphMatrices = new NativeArray<Matrix4x4>(math.max(n, 16), Allocator.Persistent);
        }

        void RebuildStaticMatrices()
        {
            _obstacleMatrices.Clear();
            for (int y = 0; y < gridSize; y++)
            for (int x = 0; x < gridSize; x++)
                if (_cache.IsBlocked(x, y))
                    _obstacleMatrices.Add(Matrix4x4.TRS(new Vector3(x + 0.5f, 0f, y + 0.5f), Quaternion.identity, new Vector3(0.96f, 0.7f, 0.96f)));
            _destMatrices.Clear();
            for (int i = 0; i < _cache.DestCount; i++)
            {
                int c = _cache.DestCells[i];
                _destMatrices.Add(Matrix4x4.TRS(new Vector3(c % gridSize + 0.5f, 0f, c / gridSize + 0.5f), Quaternion.identity, new Vector3(0.9f, 0.04f, 0.9f)));
            }
        }

        void FitCamera()
        {
            var cam = Camera.main;
            if (cam == null) return;
            float s = gridSize;
            cam.transform.position = new Vector3(s * 0.5f, s * 0.95f, -s * 0.12f);
            cam.transform.rotation = Quaternion.Euler(62f, 0f, 0f);
            cam.farClipPlane = s * 4f;
        }

        /// <summary>Adds one random obstacle block away from destinations and rebuilds the stale fields now. Returns the rebuild ms.</summary>
        public double AddRandomObstacle(bool singleThread = false)
        {
            var reserved = new HashSet<int>();
            for (int i = 0; i < _cache.DestCount; i++) reserved.Add(_cache.DestCells[i]);
            _em.CompleteAllTrackedJobs();
            for (int tries = 0; tries < 50; tries++) if (PlaceBlock(reserved, false) > 0) break;
            _cache.RebuildStale(singleThread);
            _lastRebuildMs = _cache.LastRebuildMs; _lastRebuildFields = _cache.LastRebuildCount;
            RebuildStaticMatrices();
            return _cache.LastRebuildMs;
        }

        // ------------------------------------------------------------------ frame

        void Update()
        {
            _frameMs = Mathf.Lerp(_frameMs, Time.unscaledDeltaTime * 1000f, 0.05f);
            // Pathing: rebuild fields made stale by obstacle changes (normally zero work per frame).
            if (_cache != null && _cache.StaleCount() > 0)
            {
                _em.CompleteAllTrackedJobs();
                _cache.RebuildStale();
                _lastRebuildMs = _cache.LastRebuildMs; _lastRebuildFields = _cache.LastRebuildCount;
                _pathMsFrame = (float)_cache.LastRebuildMs;
            }
            else _pathMsFrame = 0f;
            _moveMs = Mathf.Lerp(_moveMs, (float)CrewSpikeStats.MoveMs, 0.05f);
        }

        void LateUpdate()
        {
            if (_cache == null) return;
            long t0 = Stopwatch.GetTimestamp();
            var cam = Camera.main;
            var camRot = cam != null ? cam.transform.rotation : Quaternion.identity;

            using var agents = _agentQuery.ToComponentDataArray<CrewAgent>(Allocator.TempJob);
            EnsureMatrixCapacity(agents.Length);
            var glyphCount = new NativeArray<int>(1, Allocator.TempJob);
            new AgentMatricesJob
            {
                Agents = agents,
                Matrices = _agentMatrices.Reinterpret<float4x4>(),
                Glyphs = _glyphMatrices.Reinterpret<float4x4>(),
                GlyphCount = glyphCount,
                CamRot = camRot,
                Bob = Time.time,
            }.Run();
            int glyphs = glyphCount[0];
            glyphCount.Dispose();

            float s = gridSize;
            var bounds = new Bounds(new Vector3(s * 0.5f, 0.5f, s * 0.5f), new Vector3(s + 2f, 4f, s + 2f));
            Draw(_matWorker, _worker, _agentMatrices, agents.Length, bounds);
            Draw(_matGlyph, _glyph, _glyphMatrices, glyphs, bounds);
            DrawList(_matObstacle, _cube, _obstacleMatrices, bounds);
            DrawList(_matDest, _cube, _destMatrices, bounds);
            var ground = new RenderParams(_matGround) { worldBounds = bounds, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
            Graphics.RenderMesh(ground, _quad, 0, Matrix4x4.TRS(new Vector3(0, -0.01f, 0), Quaternion.identity, new Vector3(s, 1f, s)));

            _renderMsRaw = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            _renderMs = Mathf.Lerp(_renderMs, (float)_renderMsRaw, 0.05f);
        }

        static void Draw(Material mat, Mesh mesh, NativeArray<Matrix4x4> m, int count, Bounds b)
        {
            var rp = new RenderParams(mat) { worldBounds = b, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
            for (int start = 0; start < count; start += Batch)
                Graphics.RenderMeshInstanced(rp, mesh, 0, m, Mathf.Min(Batch, count - start), start);
        }

        static void DrawList(Material mat, Mesh mesh, List<Matrix4x4> m, Bounds b)
        {
            var rp = new RenderParams(mat) { worldBounds = b, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
            for (int start = 0; start < m.Count; start += Batch)
                Graphics.RenderMeshInstanced(rp, mesh, 0, m, Mathf.Min(Batch, m.Count - start), start);
        }

        [BurstCompile(CompileSynchronously = true)]
        struct AgentMatricesJob : IJob
        {
            [ReadOnly] public NativeArray<CrewAgent> Agents;
            public NativeArray<float4x4> Matrices;
            public NativeArray<float4x4> Glyphs;
            public NativeArray<int> GlyphCount;
            public quaternion CamRot;
            public float Bob;

            public void Execute()
            {
                int g = 0;
                for (int i = 0; i < Agents.Length; i++)
                {
                    var a = Agents[i];
                    var pos = new float3(a.Position.x, 0f, a.Position.y);
                    var fwd = new float3(a.Heading.x, 0f, a.Heading.y);
                    if (math.lengthsq(fwd) < 1e-6f) fwd = new float3(0, 0, 1);
                    Matrices[i] = float4x4.TRS(pos, quaternion.LookRotationSafe(fwd, math.up()), new float3(1f));
                    if (a.State == CrewAgentState.Confused)
                    {
                        float bob = 0.05f * math.sin(Bob * 4f + i);
                        Glyphs[g++] = float4x4.TRS(pos + new float3(0, 1.05f + bob, 0), CamRot, new float3(1f));
                    }
                }
                GlyphCount[0] = g;
            }
        }

        // ------------------------------------------------------------------ readout

        void OnGUI()
        {
            float scale = Mathf.Max(1f, Screen.height / 720f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            GUILayout.BeginArea(new Rect(8, 8, 420, 720 - 16));
            GUILayout.BeginVertical(GUI.skin.box);
            float fps = _frameMs > 0 ? 1000f / _frameMs : 0f;
            GUILayout.Label($"FPS {fps:0}  frame {_frameMs:0.0} ms");
            GUILayout.Label($"Agents {agentCount} (confused {CrewSpikeStats.Confused})  grid {gridSize}x{gridSize}  dests {_cache?.DestCount}");
            GUILayout.Label($"Move system {_moveMs:0.000} ms   render prep {_renderMs:0.000} ms");
            GUILayout.Label($"Pathing this frame {_pathMsFrame:0.000} ms   last rebuild {_lastRebuildMs:0.000} ms ({_lastRebuildFields} fields)");

            GUILayout.BeginHorizontal();
            GUILayout.Label("Agents", GUILayout.Width(60));
            foreach (int n in AgentOptions)
                if (GUILayout.Button(n.ToString(), GUILayout.Height(36))) Setup(gridSize, n);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label("Grid", GUILayout.Width(60));
            foreach (int n in GridOptions)
                if (GUILayout.Button(n.ToString(), GUILayout.Height(36))) Setup(n, agentCount);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Add obstacle", GUILayout.Height(36))) AddRandomObstacle();
            GUI.enabled = !BenchmarkRunning;
            if (GUILayout.Button(BenchmarkRunning ? "Benchmark..." : "Benchmark", GUILayout.Height(36))) StartBenchmark();
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            if (!string.IsNullOrEmpty(LastReport)) GUILayout.Label(LastReport);
            GUILayout.EndVertical();
            GUILayout.EndArea();
        }

        // ------------------------------------------------------------------ benchmark

        public void StartBenchmark(float warmup = 1.5f, float sample = 4f)
        {
            if (!BenchmarkRunning) StartCoroutine(Benchmark(warmup, sample));
        }

        IEnumerator Benchmark(float warmup, float sample)
        {
            BenchmarkRunning = true;
            int restoreGrid = gridSize, restoreAgents = agentCount;
            var sb = new StringBuilder();
            sb.AppendLine($"Crew C0 benchmark ({SystemInfo.processorType}, {SystemInfo.processorCount} threads, {SystemInfo.graphicsDeviceName}, editor={Application.isEditor})");
            sb.AppendLine("grid agents | frame avg/p95 ms | move avg/max ms (parallel) | move avg ms (1 thread) | render prep ms | rebuild all fields ms parallel / 1 thread | per field ms (1 thread) | confused");

            int[] grids = { 20, 30, 40, 60 };
            int[] counts = { 200, 400 };
            foreach (int g in grids)
            foreach (int n in counts)
            {
                Setup(g, n);
                CrewSpikeStats.ForceSingleThread = false;
                float t = 0f;
                while (t < warmup) { t += Time.unscaledDeltaTime; yield return null; }

                var frames = new List<float>(); double moveSum = 0, moveMax = 0, renderSum = 0; int samples = 0;
                t = 0f;
                while (t < sample)
                {
                    yield return null;
                    t += Time.unscaledDeltaTime;
                    frames.Add(Time.unscaledDeltaTime * 1000f);
                    moveSum += CrewSpikeStats.MoveMs; moveMax = System.Math.Max(moveMax, CrewSpikeStats.MoveMs);
                    renderSum += _renderMsRaw; samples++;
                }

                CrewSpikeStats.ForceSingleThread = true;
                double move1Sum = 0; int move1 = 0;
                t = 0f;
                while (t < sample * 0.5f) { yield return null; t += Time.unscaledDeltaTime; move1Sum += CrewSpikeStats.MoveMs; move1++; }
                CrewSpikeStats.ForceSingleThread = false;

                // Obstacle added -> every destination's field rebuilt (parallel jobs, then single-threaded).
                double rebuildPar = 0, rebuildOne = 0; const int reps = 8;
                for (int r = 0; r < reps; r++) { rebuildPar += AddRandomObstacle(false); yield return null; }
                for (int r = 0; r < reps; r++) { rebuildOne += AddRandomObstacle(true); yield return null; }
                rebuildPar /= reps; rebuildOne /= reps;
                int fields = Mathf.Max(1, _cache.DestCount);

                frames.Sort();
                float avg = 0; foreach (var f in frames) avg += f; avg /= Mathf.Max(1, frames.Count);
                float p95 = frames.Count > 0 ? frames[Mathf.Min(frames.Count - 1, (int)(frames.Count * 0.95f))] : 0;
                sb.AppendLine($"{g}x{g} {n} | {avg:0.00} / {p95:0.00} | {moveSum / samples:0.000} / {moveMax:0.000} | {move1Sum / Mathf.Max(1, move1):0.000} | {renderSum / samples:0.000} | {rebuildPar:0.000} / {rebuildOne:0.000} ({fields} fields) | {rebuildOne / fields:0.0000} | {CrewSpikeStats.Confused}");
            }

            LastReport = sb.ToString();
            Debug.Log("[CrewSpike] " + LastReport);
            Setup(restoreGrid, restoreAgents);
            BenchmarkRunning = false;
        }
    }
}
