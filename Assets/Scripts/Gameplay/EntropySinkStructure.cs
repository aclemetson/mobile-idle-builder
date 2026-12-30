using System.Collections.Generic;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Maxwell's Demon (3x3 entropy sink) as a sorting gate, drawn as light like the other Physics buildings
    /// (owner pick 2026-12-06, mockups in scripts/demon_concepts/mockup_demon.py, round 2). A gate ring sits on the
    /// floor at the centre; a membrane of light stands over it; two chambers float either side, warm (fast,
    /// jittering sparks) and cool (slow particles settled in a grid).
    /// <para>
    /// Belts flow in without a seam: every input port with a belt in front gets a FEED, a ribbon drawn with the belt
    /// material (<see cref="ConveyorVisualizer.GetFlowMaterial"/>, one world-aligned lattice) that leaves the
    /// footprint edge on the belt's own heading and curves into a radial approach to the gate
    /// (<see cref="SinkFeeds"/>, shared with the Calorimeter). Its <c>uv.y</c> counts cells from the edge, so the wave packets carry on in phase.
    /// Each belt item the demon takes rides its own belt's feed into the gate at belt speed, shrinking as it goes
    /// (<see cref="ItemIntakeAnimator"/>, via <see cref="TryGetFeed"/>/<see cref="FeedPointWorld"/>); at the gate it
    /// flashes and a sorted orb lifts into one of the chambers (<see cref="ItemArrived"/>). Burns no item rode in for
    /// (<see cref="SinkActivity"/>, e.g. a deposit by hand) send an orb up from the gate.
    /// </para>
    /// BuildingVisualizer attaches this to any building carrying <see cref="DemonTag"/> and scales the host to the
    /// footprint, so one local unit spans it. Geometry is authored in cells (<see cref="C"/>) and divided by 3.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class EntropySinkStructure : MonoBehaviour
    {
        private const string GlowShader = "MobileIdleBuilder/EnergyGlow";
        private const int    Queue      = 3100;   // after the belt lattice, like the belt items
        private const float  Cells      = 3f;     // footprint size in cells (one local unit = the footprint)

        /// <summary>Gate ring radius, in cells from the centre.</summary>
        public const float GateRadius = 0.3f;
        private const int   MaxRiders   = 10;
        private const float RiseSeconds = 0.55f;
        private const float RiderSize   = 0.13f;   // cells

        /// <summary>The Demon's colours (the footprint outline is <see cref="Ice"/>; BuildingVisualizer tints it).</summary>
        public static readonly Color Ice  = EnergyMeshBuilder.Hex(0x9FE8E1);
        private static readonly Color Gold = EnergyMeshBuilder.Hex(0xF2E86D);
        private static readonly Color Warm = EnergyMeshBuilder.Hex(0xFFB347);
        private static readonly Color Hot  = EnergyMeshBuilder.Hex(0xFF6B35);
        private static readonly Color Cool = EnergyMeshBuilder.Hex(0x4DD8FF);
        private static readonly Color Rider = new Color(1.00f, 0.95f, 0.84f);   // the belt's warm white

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int PulseId     = Shader.PropertyToID("_Pulse");
        private static readonly int IntensityId = Shader.PropertyToID("_Intensity");
        private static readonly int BeltPhaseId = Shader.PropertyToID("_BeltPhase");
        private static readonly Dictionary<string, Mesh> s_Meshes = new();

        private struct RiderState
        {
            public bool      Active;
            public int       Inlet;      // -1 = no feed (a deposit by hand): appears at the gate
            public float     Cells;      // distance travelled along the feed, in cells
            public float     Rise;       // seconds since it reached the gate (< 0 while on the feed)
            public bool      ToWarm;
            public Transform T;
            public Material  Mat;
        }

        private readonly StructureParts _parts = new();
        private readonly RiderState[] _riders = new RiderState[MaxRiders];
        private readonly List<Material> _mats = new();
        private SinkFeeds _feeds;
        private Transform _gateCore;

        private World  _world;
        private Entity _entity;
        private bool   _hasEntity;
        private int    _lastBurned = -1;
        private int    _previewBurned;
        private bool   _previewFeeds;
        private int    _queued;
        private float  _spawnTimer, _pulse, _lastPhase = -1f;
        private bool   _nextWarm;
        // Burns whose item is riding a feed in (ItemIntakeAnimator): their orb rises when the item reaches the gate
        // (ItemArrived), so PollBurned must not spawn one for them too. Burns are held one frame before spawning an
        // orb, because the intake and the burn can be seen in either order within a frame.
        private int    _carried, _burnHeld;

        private static readonly Dictionary<Entity, EntropySinkStructure> s_ByEntity = new();

        /// <summary>The Demon drawn for building <paramref name="building"/>, or null.</summary>
        public static EntropySinkStructure ForEntity(Entity building) =>
            building != Entity.Null && s_ByEntity.TryGetValue(building, out var d) && d != null ? d : null;

        /// <summary>
        /// Builds the gate. Call once after the host has been positioned and scaled. <paramref name="feedMaterial"/> is
        /// the belt material (null: no feeds, e.g. icon renders). <paramref name="previewFeeds"/> shows feeds on a few
        /// ports without belts (dev preview scene).
        /// </summary>
        public void Initialize(Entity entity, Material feedMaterial = null, bool previewFeeds = false)
        {
            _entity       = entity;
            _world        = World.DefaultGameObjectInjectionWorld;
            _hasEntity    = entity != Entity.Null && _world != null && _world.IsCreated;
            _previewFeeds = previewFeeds;
            if (_hasEntity) s_ByEntity[entity] = this;

            var p = transform.localPosition;
            transform.localPosition = new Vector3(p.x, 0f, p.z);

            if (!BuildSigil()) return;
            BuildGate();
            BuildRiders();
            _feeds = new SinkFeeds(transform, entity, cellsAcross: 3, cellLocal: 1f / Cells, GateRadius, feedMaterial, _parts, previewFeeds);
        }

        // ── Pure helpers (tested) ───────────────────────────────────────────────

        private static Vector3 C(float x, float depth, float up) => new Vector3(x, up, depth) / Cells;
        private static float S(float cells) => cells / Cells;

        // ── Build ─────────────────────────────────────────────────────────────

        private Material NewMat(float intensity = 1.8f, float jitter = 0f, float breathe = 0f)
        {
            var shader = Shader.Find(GlowShader);
            if (shader == null) return null;
            var m = _parts.Own(new Material(shader) { renderQueue = Queue });
            m.SetFloat(IntensityId, intensity);
            m.SetFloat("_JitterAmp", jitter);
            m.SetFloat("_JitterFreq", 14f);
            m.SetFloat("_Breathe", breathe);
            m.SetFloat("_BreatheFreq", 0.6f);
            _mats.Add(m);
            return m;
        }

        private static Mesh Cached(string key, System.Action<EnergyMeshBuilder> build)
        {
            if (s_Meshes.TryGetValue(key, out var mesh) && mesh != null) return mesh;
            var b = new EnergyMeshBuilder();
            build(b);
            return s_Meshes[key] = b.ToMesh(key);
        }

        private bool BuildSigil()
        {
            var shader = Shader.Find(GlowShader);
            var renderer = GetComponent<MeshRenderer>();
            StructureParts.Plain(renderer);
            if (shader == null)
            {
                GameLogger.Warning($"[EntropySinkStructure] Shader '{GlowShader}' not found; the demon keeps the placeholder.");
                return false;
            }
            GetComponent<MeshFilter>().sharedMesh = Cached("demon_sigil", b =>
            {
                float h = 1.5f - 0.06f, r = 0.12f;
                var pts = new List<Vector3>();
                var corners = new[] { (h - r, h - r, 0f), (-h + r, h - r, 0.25f), (-h + r, -h + r, 0.5f), (h - r, -h + r, 0.75f) };
                foreach (var (cx, cz, q) in corners)
                    for (int k = 0; k <= 8; k++)
                    {
                        float a = (q + 0.25f * k / 8f) * 2f * Mathf.PI;
                        pts.Add(C(cx + r * Mathf.Cos(a), cz + r * Mathf.Sin(a), 0.006f));
                    }
                pts.Add(pts[0]);
                b.Path(pts, S(0.025f), Color.white, 0.1f, 0.1f, 0.3f, 0.3f, taper: false);
                b.GroundGlow(C(0f, 0f, 0.004f), S(2.7f), Color.white, 0.03f);
            });
            var mat = _parts.Own(new Material(shader) { renderQueue = Queue });
            mat.SetFloat(IntensityId, 1.6f);
            mat.SetColor(BaseColorId, Ice);   // PresenceReceiver's block overrides it per instance
            renderer.sharedMaterial = mat;
            _mats.Add(mat);
            return true;
        }

        private void BuildGate()
        {
            // The gate on the floor, the stem a sorted particle rises through, the membrane and the chambers.
            var still = Cached("demon_gate", b =>
            {
                b.Ring(C(0f, 0f, 0.02f), S(GateRadius), Vector3.up, Gold, S(0.05f), 0.5f, 1f);
                b.Ring(C(0f, 0f, 0.02f), S(GateRadius + 0.09f), Vector3.up, Gold, S(0.02f), 0.2f, 0.45f, arcFrom: 0.05f, arcTo: 0.95f);
                b.GroundGlow(C(0f, 0f, 0.01f), S(1.0f), Gold, 0.18f);
                b.Path(new[] { C(0f, 0f, 0.02f), C(0f, 0f, 0.3f) }, S(0.03f), Gold, 0.2f, 0.6f, 0.2f, 0.9f, taper: false);
                for (int k = 0; k < 7; k++)
                {
                    float z = 0.45f + k * 0.09f, a = 0.5f - 0.04f * k;
                    var line = EnergyMeshBuilder.Bezier(C(0f, -1.0f, z), C(0f, 0.2f, z + 0.06f), C(0f, 1.25f, z), 16);
                    b.Path(line, S(0.022f), Ice, 0.15f, 0.15f, a, a);
                }
                foreach (var (sx, col) in new[] { (-1f, Warm), (1f, Cool) })
                {
                    float cx = sx * 0.7f;
                    b.Ring(C(cx, 0.15f, 0.48f), S(0.62f), Vector3.up, col, S(0.03f), 0.2f, 0.75f);
                    b.Ring(C(cx, 0.15f, 0.62f), S(0.66f), Vector3.up, col, S(0.015f), 0.1f, 0.35f);
                    b.GroundGlow(C(cx, 0.15f, 0.47f), S(1.4f), col, 0.10f);
                    b.Path(EnergyMeshBuilder.Bezier(C(0f, 0f, 0.3f), C(cx * 0.4f, 0.05f, 0.42f), C(cx * 0.8f, 0.1f, 0.55f), 12),
                           S(0.025f), col, 0.3f, 0.3f, 0.6f, 0.2f);
                }
            });
            var stillMat = NewMat(1.8f, breathe: 0.15f);
            if (stillMat == null) return;
            StructureParts.AddMesh("Gate", transform, still, stillMat, Vector3.zero);

            BuildGas();

            // The gate's flash: a glow at the top of the stem that pulses as particles go through.
            var core = Cached("demon_core", b => b.Orb(Vector3.zero, S(0.12f), Color.white, 0.8f));
            _gateCore = StructureParts.AddMesh("GateCore", transform, core, NewMat(1.6f), C(0f, 0f, 0.3f));
        }

        // ── Chamber gas ───────────────────────────────────────────────────────

        private const float DishRadius = 0.5f;    // cells: particles roam inside the chamber rings (0.62)
        private const float DishY      = 0.55f;   // cells above the floor
        private static readonly Vector2 DishDepthOffset = new Vector2(0f, 0.15f);

        private struct GasParticle
        {
            public Transform T;
            public Vector2   P, V;     // cells, relative to the dish centre
            public float     Phase;
        }

        private sealed class Chamber
        {
            public bool          Hot;
            public Vector2       Centre;   // cells
            public float         Speed, Turn, KickRate, Bob;
            public GasParticle[] Gas;
        }

        private readonly Chamber[] _chambers = new Chamber[2];

        // Free particles in each dish: hot ones fast, swerving and knocking about; cold ones slow and drifting.
        private void BuildGas()
        {
            var mesh = Cached("demon_gas", b => b.Orb(Vector3.zero, S(0.06f), Color.white, 0.55f));
            _chambers[0] = MakeChamber(true,  new Vector2(-0.7f, 0f) + DishDepthOffset, Color.Lerp(Warm, Hot, 0.35f), 7, mesh, NewMat(2.1f, jitter: S(0.012f)));
            _chambers[1] = MakeChamber(false, new Vector2( 0.7f, 0f) + DishDepthOffset, Cool, 7, mesh, NewMat(1.8f));
        }

        private Chamber MakeChamber(bool hot, Vector2 centre, Color col, int count, Mesh mesh, Material mat)
        {
            var ch = new Chamber
            {
                Hot = hot, Centre = centre, Gas = new GasParticle[count],
                Speed = hot ? 1.1f : 0.16f, Turn = hot ? 7f : 0.35f, KickRate = hot ? 1.6f : 0.15f, Bob = hot ? 0.06f : 0.025f,
            };
            if (mat == null) return ch;
            mat.SetColor(BaseColorId, col);
            for (int i = 0; i < count; i++)
            {
                var t = StructureParts.AddMesh(hot ? "HotGas" : "ColdGas", transform, mesh, mat, Vector3.zero);
                ch.Gas[i] = new GasParticle
                {
                    T = t, P = Random.insideUnitCircle * DishRadius * 0.9f,
                    V = Random.insideUnitCircle.normalized * ch.Speed, Phase = Random.value * 10f,
                };
            }
            return ch;
        }

        /// <summary>
        /// One step of a gas particle in a round dish of <paramref name="radius"/>: a random swerve, now and then a
        /// knock in a new direction, speed eased back toward <paramref name="speed"/>, and a bounce off the rim.
        /// </summary>
        public static void StepGas(ref Vector2 p, ref Vector2 v, float dt, float speed, float turn, float kickRate,
                                   float radius, Vector2 swerve, Vector2 kickDir, float kickRoll)
        {
            v += swerve * (turn * dt);
            if (kickRoll < kickRate * dt) v = kickDir.normalized * speed * 1.3f;
            float mag = v.magnitude;
            if (mag > 1e-5f) v *= Mathf.Lerp(mag, speed, Mathf.Clamp01(dt * 2f)) / mag;
            else v = kickDir.normalized * speed;
            p += v * dt;
            float r = p.magnitude;
            if (r > radius)
            {
                var n = p / r;
                p = n * radius;
                float out_ = Vector2.Dot(v, n);
                if (out_ > 0f) v -= 2f * out_ * n;
            }
        }

        private void MoveGas(float dt)
        {
            float time = Time.time;
            foreach (var ch in _chambers)
            {
                if (ch?.Gas == null) continue;
                for (int i = 0; i < ch.Gas.Length; i++)
                {
                    ref var g = ref ch.Gas[i];
                    if (g.T == null) continue;
                    StepGas(ref g.P, ref g.V, dt, ch.Speed, ch.Turn, ch.KickRate, DishRadius,
                            Random.insideUnitCircle * ch.Speed, Random.insideUnitCircle, Random.value);
                    float y = DishY + ch.Bob * Mathf.Sin(time * (ch.Hot ? 5f : 0.9f) + g.Phase);
                    var at = ch.Centre + g.P;
                    g.T.localPosition = C(at.x, at.y, y);
                    if (ch.Hot && g.V.sqrMagnitude > 1e-6f)
                    {
                        // fast ones streak along their motion
                        g.T.localRotation = Quaternion.LookRotation(new Vector3(g.V.x, 0f, g.V.y));
                        g.T.localScale = new Vector3(0.8f, 0.8f, 1.8f);
                    }
                }
            }
        }

        private void BuildRiders()
        {
            var shader = Shader.Find(GlowShader);
            if (shader == null) return;
            var mesh = Cached("demon_rider", b => b.Orb(Vector3.zero, S(RiderSize), Color.white, 0.45f));
            for (int i = 0; i < MaxRiders; i++)
            {
                var m = _parts.Own(new Material(shader) { renderQueue = Queue });
                m.SetFloat(IntensityId, 2.0f);
                m.SetColor(BaseColorId, Rider);
                var t = StructureParts.AddMesh("Rider", transform, mesh, m, Vector3.zero);
                t.gameObject.SetActive(false);
                _riders[i] = new RiderState { T = t, Mat = m };
            }
        }

        // ── Per frame ─────────────────────────────────────────────────────────

        void Update() => Tick(Time.deltaTime);

        /// <summary>Advances the demon by <paramref name="dt"/> seconds (Update calls it; previews may too).</summary>
        public void Tick(float dt)
        {
            _feeds?.Tick(dt);

            int burned = PollBurned();
            int orbs = MatchBurns(ref _burnHeld, ref _carried, burned);
            if (orbs > 0) _queued = Mathf.Min(MaxRiders, _queued + orbs);
            _spawnTimer -= dt;
            if (_queued > 0 && _spawnTimer <= 0f && Spawn()) { _queued--; _spawnTimer = 0.15f; }

            MoveRiders(dt, BeltCells(dt));
            MoveGas(dt);

            _pulse = Mathf.Max(0f, _pulse - dt * 2.2f);
            foreach (var m in _mats) if (m != null) m.SetFloat(PulseId, _pulse);
            if (_gateCore != null) _gateCore.localScale = Vector3.one * (0.8f + 0.7f * _pulse);
        }

        // Cells the belts moved this frame: the change in the global _BeltPhase (wraps at 64), so riders keep belt speed.
        private float BeltCells(float dt)
        {
            float phase = Shader.GetGlobalFloat(BeltPhaseId);
            float d = _lastPhase < 0f ? dt : Mathf.Repeat(phase - _lastPhase, 64f);
            _lastPhase = phase;
            if (d <= 0f || d > 8f) d = dt;   // belts not running (previews): one cell a second
            return d;
        }

        /// <summary>
        /// Orbs to send up from the gate now for burns no carried item accounts for: burns held from last frame plus
        /// this frame's <paramref name="burned"/>, less the items riding feeds (<paramref name="carried"/>). This frame's
        /// unmatched burns are held one frame, since the intake that carries them may be seen after the burn.
        /// </summary>
        public static int MatchBurns(ref int held, ref int carried, int burned)
        {
            int match = Mathf.Min(carried, held);
            held -= match; carried -= match;
            int fresh = Mathf.Max(0, burned);
            match = Mathf.Min(carried, fresh);
            fresh -= match; carried -= match;
            int orbs = held;
            held = fresh;
            return orbs;
        }

        /// <summary>The feed a belt on <paramref name="beltCell"/> runs into (<see cref="SinkFeeds.TryGetFeed"/>).</summary>
        public bool TryGetFeed(Vector2Int beltCell, out int inlet, out float lengthCells)
        {
            inlet = -1;
            lengthCells = 0f;
            return _feeds != null && _feeds.TryGetFeed(beltCell, out inlet, out lengthCells);
        }

        /// <summary>World point <paramref name="cells"/> along feed <paramref name="inlet"/>, and the travel direction there.</summary>
        public Vector3 FeedPointWorld(int inlet, float cells, out Vector3 tangentWorld) => _feeds.PointWorld(inlet, cells, out tangentWorld);

        /// <summary>An item is on its way in along a feed (its burn should not raise an orb of its own).</summary>
        public void NotifyCarried() => _carried = Mathf.Min(_carried + 1, 64);

        /// <summary>A carried item reached the gate: flash, and its orb rises into a chamber.</summary>
        public void ItemArrived()
        {
            _pulse = 1f;
            Spawn(-1);
        }

        /// <summary>Preview without ECS (dev scene): burn <paramref name="items"/> this frame.</summary>
        public void PreviewBurn(int items) => _previewBurned += Mathf.Max(0, items);

        // Items burned since the last frame (0 on the first read, so a loaded save doesn't flare).
        private int PollBurned()
        {
            if (_previewBurned > 0) { int n = _previewBurned; _previewBurned = 0; return n; }
            if (!_hasEntity || !_world.IsCreated) return 0;
            var em = _world.EntityManager;
            if (!em.Exists(_entity) || !em.HasComponent<SinkActivity>(_entity)) return 0;
            int total = em.GetComponentData<SinkActivity>(_entity).Burned;
            int delta = _lastBurned < 0 ? 0 : Mathf.Max(0, total - _lastBurned);
            _lastBurned = total;
            return delta;
        }

        // A burn with no item riding in (a deposit by hand, or more intakes than the animator flies at once) rises
        // straight from the gate. Only the dev preview, which has no belt items, sends an orb down a feed.
        private bool Spawn() => Spawn(_previewFeeds && _feeds != null ? _feeds.RandomFed() : -1);

        private bool Spawn(int inlet)
        {
            int slot = -1;
            for (int i = 0; i < _riders.Length; i++)
                if (_riders[i].T != null && !_riders[i].Active) { slot = i; break; }
            if (slot < 0) { _pulse = 1f; return true; }   // all busy: still flash the gate

            ref var r = ref _riders[slot];
            r.Active = true;
            r.Inlet  = inlet;
            r.Cells  = 0f;
            r.Rise   = inlet < 0 ? 0f : -1f;
            r.ToWarm = _nextWarm;
            _nextWarm = !_nextWarm;
            r.Mat.SetColor(BaseColorId, Rider);
            r.T.gameObject.SetActive(true);
            return true;
        }

        private void MoveRiders(float dt, float beltCells)
        {
            for (int i = 0; i < _riders.Length; i++)
            {
                ref var r = ref _riders[i];
                if (!r.Active) continue;

                if (r.Rise < 0f)
                {
                    float length = _feeds.Length(r.Inlet);
                    r.Cells += beltCells;
                    if (r.Cells >= length) { r.Rise = 0f; _pulse = 1f; }
                    else
                    {
                        r.T.localPosition = _feeds.PointLocal(r.Inlet, r.Cells) + Vector3.up * S(0.08f);
                        r.T.localScale = Vector3.one * Mathf.Lerp(1f, 0.75f, r.Cells / length);
                        continue;
                    }
                }

                // Through the gate, up the stem, then across into the warm or cool chamber.
                r.Rise += dt;
                float t = Mathf.Clamp01(r.Rise / RiseSeconds);
                float cx = r.ToWarm ? -0.6f : 0.6f;
                var a = C(0f, 0f, 0.05f); var b = C(0f, 0f, 0.45f); var c = C(cx, 0.15f, 0.62f);
                r.T.localPosition = (1 - t) * (1 - t) * a + 2 * (1 - t) * t * b + t * t * c;
                var col = Color.Lerp(Rider, r.ToWarm ? Warm : Cool, t);
                col.a = 1f;
                r.Mat.SetColor(BaseColorId, col);
                r.T.localScale = Vector3.one * (0.75f * (1f - t * t));
                if (t >= 1f) { r.Active = false; r.T.gameObject.SetActive(false); }
            }
        }

        void OnDestroy()
        {
            if (_hasEntity && s_ByEntity.TryGetValue(_entity, out var d) && d == this) s_ByEntity.Remove(_entity);
            _parts.Dispose();
        }
    }
}
