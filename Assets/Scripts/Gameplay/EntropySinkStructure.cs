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
    /// (<see cref="FeedPath"/>). Its <c>uv.y</c> counts cells from the edge, so the wave packets carry on in phase.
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
        private const int   FeedSamples = 28;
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

        private struct Inlet
        {
            public Vector3    Edge;      // host-local point on the footprint edge where items arrive
            public Vector3    Dir;       // host-local travel direction (into the footprint)
            public Vector2Int FeedCell;  // the cell a belt would occupy to feed this port
            public bool       HasFeedCell;
            public int        TravelDir; // OutputDirection items travel in through this port (its Facing)
            public bool       Fed;       // a belt delivers here now (or a preview shows one)
            public List<Vector3> Path;   // host-local feed centreline, edge -> gate
            public float      Length;    // in cells
            public float[]    Cum;       // cells travelled at each path point
        }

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
        private readonly List<Inlet> _inlets = new();
        private readonly RiderState[] _riders = new RiderState[MaxRiders];
        private readonly List<Material> _mats = new();
        private Material _feedMat;
        private Transform _feeds;
        private Mesh _feedMesh;
        private Transform _gateCore;
        private float _cellLocal = 1f / Cells;    // one cell in host-local units
        private float _feedY;

        private World  _world;
        private Entity _entity;
        private bool   _hasEntity;
        private int    _lastBurned = -1;
        private int    _previewBurned;
        private bool   _previewFeeds;
        private int    _queued;
        private float  _spawnTimer, _feedCheck, _pulse, _lastPhase = -1f;
        private bool   _nextWarm;
        private int    _fedMask = -1;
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
            _feedMat      = feedMaterial;
            _previewFeeds = previewFeeds;
            if (_hasEntity) s_ByEntity[entity] = this;

            var p = transform.localPosition;
            transform.localPosition = new Vector3(p.x, 0f, p.z);

            if (!BuildSigil()) return;
            BuildGate();
            BuildRiders();
            FindInlets();
            RefreshFeeds(force: true);
        }

        // ── Pure helpers (tested) ───────────────────────────────────────────────

        /// <summary>
        /// A feed's centreline, in cells on the ground plane (x, z): from the port's edge point <paramref name="edge"/>
        /// travelling <paramref name="dir"/>, to the gate ring at <paramref name="gateRadius"/>. A cubic whose first
        /// tangent is the belt's heading (no kink at the edge) and whose last is radial (every feed meets the gate the
        /// same way, from any of the 12 edge cells).
        /// </summary>
        public static List<Vector2> FeedPath(Vector2 edge, Vector2 dir, float gateRadius, int samples = FeedSamples)
        {
            var radial = edge.sqrMagnitude > 1e-6f ? edge.normalized : -dir.normalized;
            var end    = radial * gateRadius;
            Vector2 p0 = edge, p1 = edge + dir.normalized * 0.55f, p2 = end + radial * 0.45f, p3 = end;
            var pts = new List<Vector2>(samples);
            for (int k = 0; k < samples; k++)
            {
                float t = k / (float)(samples - 1), u = 1f - t;
                pts.Add(p0 * (u * u * u) + p1 * (3f * u * u * t) + p2 * (3f * u * t * t) + p3 * (t * t * t));
            }
            return pts;
        }

        /// <summary>Feed width in cells at fraction <paramref name="s"/> along it: the belt's width at the edge, narrowing into the gate.</summary>
        public static float FeedWidth(float s) => Mathf.Lerp(ConveyorFlowMeshBuilder.WaterWidthFrac, 0.25f, Mathf.SmoothStep(0f, 1f, s));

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

        // The input ports, as host-local edge points and travel directions. Without an entity (previews, icons), the
        // 12 edge cells.
        private void FindInlets()
        {
            _inlets.Clear();
            if (_hasEntity && transform.parent != null)
            {
                var em = _world.EntityManager;
                if (em.Exists(_entity) && em.HasBuffer<PlacedPortData>(_entity))
                {
                    var grid = transform.parent.GetComponent<GridRenderer>();
                    float cs = grid != null ? grid.CellSize : 1f;
                    var ports = em.GetBuffer<PlacedPortData>(_entity);
                    for (int i = 0; i < ports.Length; i++)
                    {
                        if (ports[i].PortType != (int)PortType.Input) continue;
                        // An input's Facing is the way items travel, so they arrive from the opposite edge.
                        var travel = DirVector((OutputDirection)ports[i].Facing);
                        var from = -travel;
                        var edgeWorld = transform.parent.TransformPoint(new Vector3((ports[i].CellX + from.x * 0.5f) * cs, 0f, (ports[i].CellY + from.y * 0.5f) * cs));
                        var local = transform.InverseTransformPoint(edgeWorld);
                        var dirLocal = transform.InverseTransformDirection(new Vector3(travel.x, 0f, travel.y)).normalized;
                        _inlets.Add(new Inlet
                        {
                            Edge = new Vector3(local.x, 0f, local.z), Dir = new Vector3(dirLocal.x, 0f, dirLocal.z),
                            FeedCell = new Vector2Int(ports[i].CellX + from.x, ports[i].CellY + from.y), HasFeedCell = true,
                            TravelDir = ports[i].Facing,
                        });
                    }
                    if (cs > 0f && transform.lossyScale.x > 0f) _cellLocal = cs / transform.lossyScale.x;
                }
            }

            if (_inlets.Count == 0)
            {
                // previews: the 12 edge cells, half a footprint out from the centre
                foreach (var c in new[] { -1f, 0f, 1f })
                {
                    AddPreviewInlet(new Vector3(-1.5f, 0f, c), Vector3.right);
                    AddPreviewInlet(new Vector3(1.5f, 0f, c), Vector3.left);
                    AddPreviewInlet(new Vector3(c, 0f, -1.5f), Vector3.forward);
                    AddPreviewInlet(new Vector3(c, 0f, 1.5f), Vector3.back);
                }
            }

            _feedY = transform.lossyScale.y > 0f ? ConveyorFlowMeshBuilder.FlowY / transform.lossyScale.y : 0.02f;
            for (int i = 0; i < _inlets.Count; i++)
            {
                var inl = _inlets[i];
                var cellsPath = FeedPath(new Vector2(inl.Edge.x, inl.Edge.z) / _cellLocal, new Vector2(inl.Dir.x, inl.Dir.z), GateRadius);
                inl.Path = new List<Vector3>(cellsPath.Count);
                inl.Length = 0f;
                inl.Cum = new float[cellsPath.Count];
                for (int k = 0; k < cellsPath.Count; k++)
                {
                    inl.Path.Add(new Vector3(cellsPath[k].x * _cellLocal, _feedY, cellsPath[k].y * _cellLocal));
                    if (k > 0) inl.Length += (cellsPath[k] - cellsPath[k - 1]).magnitude;
                    inl.Cum[k] = inl.Length;
                }
                _inlets[i] = inl;
            }
        }

        private void AddPreviewInlet(Vector3 edgeCells, Vector3 dir) =>
            _inlets.Add(new Inlet { Edge = edgeCells / Cells, Dir = dir });

        private static Vector2Int DirVector(OutputDirection d) => d switch
        {
            OutputDirection.North => new Vector2Int(0, 1),
            OutputDirection.East  => new Vector2Int(1, 0),
            OutputDirection.South => new Vector2Int(0, -1),
            _                     => new Vector2Int(-1, 0),
        };

        // ── Feeds ──────────────────────────────────────────────────────────────

        /// <summary>
        /// Whether an inlet's feed shows (#814): only for a belt that delivers into it, the same rule ConveyorSystem
        /// uses. That is a tail (a belt that ends in front of the port) drawn exiting into the port
        /// (<paramref name="drawnExit"/>, from <see cref="ConveyorVisualizer.DrawnExit"/>), so the feed always
        /// continues the belt on screen. A belt that only runs past the Demon delivers nothing and draws no feed.
        /// </summary>
        public static bool FeedShows(bool hasBelt, bool isTail, int drawnExit, int travelDir) =>
            hasBelt && isTail && drawnExit == travelDir;

        private EntityQuery _segQuery, _portQuery;
        private bool _queriesMade;
        private readonly Dictionary<(int, int, int), bool> _inputPorts = new();
        private readonly bool[] _feedScratch = new bool[4], _sinkScratch = new bool[4];

        // Which inlets a belt delivers into. Previews feed a corner, a middle and the opposite corner.
        private int FedMask()
        {
            int mask = 0;
            if (_previewFeeds)
            {
                for (int i = 0; i < _inlets.Count; i++) if (i % 4 == 0 || i == 5) mask |= 1 << i;
                return mask;
            }
            var occ = GridOccupancy.Instance;
            if (occ == null) return 0;
            int withBelt = 0;
            for (int i = 0; i < _inlets.Count && i < 31; i++)
                if (_inlets[i].HasFeedCell && occ.IsConveyorCell(_inlets[i].FeedCell.x, _inlets[i].FeedCell.y)) withBelt |= 1 << i;
            if (withBelt == 0 || !_hasEntity || _world == null || !_world.IsCreated) return 0;

            // Only when a belt sits in front of an inlet: read the belts and ports (twice a second at most).
            var em = _world.EntityManager;
            if (!_queriesMade)
            {
                _segQuery  = em.CreateEntityQuery(ComponentType.ReadOnly<ConveyorSegmentData>());
                _portQuery = em.CreateEntityQuery(ComponentType.ReadOnly<PlacedPortData>());
                _queriesMade = true;
            }
            ConveyorVisualizer.FillInputPorts(em, _portQuery, _inputPorts);
            using var segs = _segQuery.ToComponentDataArray<ConveyorSegmentData>(Unity.Collections.Allocator.Temp);
            for (int s = 0; s < segs.Length; s++)
            {
                var seg = segs[s];
                for (int i = 0; i < _inlets.Count && i < 31; i++)
                {
                    if ((withBelt & (1 << i)) == 0) continue;
                    var feed = _inlets[i].FeedCell;
                    if (seg.Cell.x != feed.x || seg.Cell.y != feed.y) continue;
                    bool isTail = seg.NextSegment == Entity.Null;
                    int drawn = isTail ? ConveyorVisualizer.DrawnExit(seg, _inputPorts, _feedScratch, _sinkScratch) : seg.ExitDir;
                    if (FeedShows(true, isTail, drawn, _inlets[i].TravelDir)) mask |= 1 << i;
                }
            }
            return mask;
        }

        private void RefreshFeeds(bool force = false)
        {
            int mask = FedMask();
            if (!force && mask == _fedMask) return;
            _fedMask = mask;
            for (int i = 0; i < _inlets.Count; i++)
            {
                var inl = _inlets[i];
                inl.Fed = (mask & (1 << i)) != 0;
                _inlets[i] = inl;
            }
            if (_feedMat == null) return;

            if (_feeds == null)
            {
                var go = new GameObject("Feeds", typeof(MeshFilter), typeof(MeshRenderer));
                go.transform.SetParent(transform, worldPositionStays: false);
                var mr = go.GetComponent<MeshRenderer>();
                mr.sharedMaterial = _feedMat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                _feeds = go.transform;
                _feedMesh = _parts.Own(new Mesh { name = "DemonFeeds" });
                go.GetComponent<MeshFilter>().sharedMesh = _feedMesh;
            }
            BuildFeedMesh(_feedMesh);
        }

        // One ribbon per fed inlet, in the belt mesh's layout (ConveyorFlowMeshBuilder): uv.x across 0..1, uv.y in
        // cells from the edge (the belt ends at a whole cell, so packets continue in phase), uv1 = (main arm, length),
        // uv2 = no main axis, uv3 = flow direction for the world lattice.
        private void BuildFeedMesh(Mesh mesh)
        {
            var verts = new List<Vector3>(); var uv0 = new List<Vector2>(); var uv1 = new List<Vector2>();
            var uv2 = new List<Vector2>(); var uv3 = new List<Vector2>(); var tris = new List<int>();
            foreach (var inl in _inlets)
            {
                if (!inl.Fed || inl.Path == null) continue;
                int start = verts.Count, n = inl.Path.Count;
                float dist = 0f;
                for (int k = 0; k < n; k++)
                {
                    if (k > 0) dist += (inl.Path[k] - inl.Path[k - 1]).magnitude / _cellLocal;
                    var tan = inl.Path[Mathf.Min(n - 1, k + 1)] - inl.Path[Mathf.Max(0, k - 1)];
                    tan.y = 0f;
                    tan.Normalize();
                    var side = Vector3.Cross(Vector3.up, tan);
                    float hw = FeedWidth(k / (float)(n - 1)) * 0.5f * _cellLocal;
                    verts.Add(inl.Path[k] - side * hw);
                    verts.Add(inl.Path[k] + side * hw);
                    uv0.Add(new Vector2(0f, dist)); uv0.Add(new Vector2(1f, dist));
                    var flow = new Vector2(tan.x, tan.z);
                    for (int s = 0; s < 2; s++) { uv1.Add(new Vector2(0f, inl.Length)); uv2.Add(Vector2.zero); uv3.Add(flow); }
                }
                for (int k = 0; k < n - 1; k++)
                {
                    int a = start + 2 * k;
                    tris.Add(a); tris.Add(a + 2); tris.Add(a + 1);
                    tris.Add(a + 1); tris.Add(a + 2); tris.Add(a + 3);
                }
            }
            mesh.Clear();
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uv0); mesh.SetUVs(1, uv1); mesh.SetUVs(2, uv2); mesh.SetUVs(3, uv3);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
        }

        // ── Per frame ─────────────────────────────────────────────────────────

        void Update() => Tick(Time.deltaTime);

        /// <summary>Advances the demon by <paramref name="dt"/> seconds (Update calls it; previews may too).</summary>
        public void Tick(float dt)
        {
            _feedCheck -= dt;
            if (_feedCheck <= 0f) { _feedCheck = 0.5f; RefreshFeeds(); }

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

        /// <summary>
        /// The feed a belt on <paramref name="beltCell"/> runs into: its inlet and length in cells. False when no input
        /// port faces that cell (or there are no feed paths, e.g. a preview without an entity).
        /// </summary>
        public bool TryGetFeed(Vector2Int beltCell, out int inlet, out float lengthCells)
        {
            for (int i = 0; i < _inlets.Count; i++)
            {
                var inl = _inlets[i];
                if (!inl.HasFeedCell || inl.FeedCell != beltCell || inl.Path == null || inl.Path.Count < 2) continue;
                inlet = i;
                lengthCells = inl.Length;
                return true;
            }
            inlet = -1;
            lengthCells = 0f;
            return false;
        }

        /// <summary>World point <paramref name="cells"/> along feed <paramref name="inlet"/>, and the travel direction there.</summary>
        public Vector3 FeedPointWorld(int inlet, float cells, out Vector3 tangentWorld)
        {
            var inl = _inlets[inlet];
            var p = PointAt(inl, cells);
            var q = PointAt(inl, Mathf.Min(inl.Length, cells + 0.05f));
            if ((q - p).sqrMagnitude < 1e-10f) q = p + (p - PointAt(inl, Mathf.Max(0f, cells - 0.05f)));
            tangentWorld = transform.TransformDirection(q - p);
            return transform.TransformPoint(p);
        }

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
        private bool Spawn() => Spawn(_previewFeeds ? RandomFedInlet() : -1);

        private int RandomFedInlet()
        {
            int fed = 0;
            for (int i = 0; i < _inlets.Count; i++) if (_inlets[i].Fed && _inlets[i].Path != null) fed++;
            if (fed == 0) return -1;
            int pick = Random.Range(0, fed);
            for (int i = 0; i < _inlets.Count; i++)
                if (_inlets[i].Fed && _inlets[i].Path != null && pick-- == 0) return i;
            return -1;
        }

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
                    var inl = _inlets[r.Inlet];
                    r.Cells += beltCells;
                    if (r.Cells >= inl.Length) { r.Rise = 0f; _pulse = 1f; }
                    else
                    {
                        r.T.localPosition = PointAt(inl, r.Cells) + Vector3.up * (0.08f * _cellLocal);
                        r.T.localScale = Vector3.one * Mathf.Lerp(1f, 0.75f, r.Cells / inl.Length);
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

        private static Vector3 PointAt(Inlet inl, float cells)
        {
            int i = 0;
            while (i < inl.Cum.Length - 2 && inl.Cum[i + 1] < cells) i++;
            float span = inl.Cum[i + 1] - inl.Cum[i];
            return Vector3.Lerp(inl.Path[i], inl.Path[i + 1], span > 1e-5f ? (cells - inl.Cum[i]) / span : 0f);
        }

        void OnDestroy()
        {
            if (_hasEntity && s_ByEntity.TryGetValue(_entity, out var d) && d == this) s_ByEntity.Remove(_entity);
            _parts.Dispose();
        }
    }
}
