using System.Collections.Generic;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The FEEDS of a building that takes belts in from its edges (Maxwell's Demon, the Calorimeter): for every input
    /// port a belt or stream delivers into, a ribbon in the belt's own material that leaves the footprint edge on the
    /// belt's heading and curves in to a ring round the centre (<see cref="FeedPath"/>). Its <c>uv.y</c> counts cells
    /// from the edge, so the wave packets or caustics carry on in phase. One mesh per building, rebuilt only when the
    /// set of fed ports changes (checked within half a second of a belt change, and every few seconds in case one was missed).
    /// </summary>
    public sealed class SinkFeeds
    {
        private const int   FeedSamples  = 28;
        private const float FullRun      = 1.2f;   // cells from edge to ring at which the curve has its full handles (the Demon)
        private const float CheckSeconds = 0.5f;
        internal const int  IdleChecks   = 10;     // with no belt change, look again only every this many checks (5 s)

        private struct Inlet
        {
            public Vector3    Edge;      // host-local point on the footprint edge where items arrive
            public Vector3    Dir;       // host-local travel direction (into the footprint)
            public Vector2Int FeedCell;  // the cell a belt would occupy to feed this port
            public bool       HasFeedCell;
            public int        TravelDir; // OutputDirection items travel in through this port (its Facing)
            public bool       Fed;       // a belt delivers here now (or a preview shows one)
            public List<Vector3> Path;   // host-local feed centreline, edge -> ring
            public float      Length;    // in cells
            public float[]    Cum;       // cells travelled at each path point
        }

        private readonly Transform _host;
        private readonly World     _world;
        private readonly Entity    _entity;
        private readonly bool      _hasEntity, _previewFeeds;
        private readonly int       _cellsAcross;
        private readonly float     _endRadius;
        private readonly Material  _feedMat;
        private readonly StructureParts _parts;
        private readonly List<Inlet> _inlets = new();
        private float _cellLocal, _feedY, _check;
        private bool  _drawn;
        private Mesh  _feedMesh;
        private int   _fedMask = -1;
        private int   _beltsVersion, _idleChecks;

        /// <summary>
        /// Finds the host's input ports and draws the fed ones. <paramref name="cellLocal"/> is one cell in host-local
        /// units (measured again from the grid on a real building), <paramref name="endRadius"/> in cells.
        /// <paramref name="material"/> null draws nothing (icon renders). <paramref name="previewFeeds"/> shows feeds
        /// on a few ports without belts (dev preview scene).
        /// </summary>
        public SinkFeeds(Transform host, Entity entity, int cellsAcross, float cellLocal, float endRadius,
                         Material material, StructureParts parts, bool previewFeeds = false)
        {
            _host         = host;
            _entity       = entity;
            _world        = World.DefaultGameObjectInjectionWorld;
            _hasEntity    = entity != Entity.Null && _world != null && _world.IsCreated;
            _cellsAcross  = cellsAcross;
            _cellLocal    = cellLocal;
            _endRadius    = endRadius;
            _feedMat      = material;
            _parts        = parts;
            _previewFeeds = previewFeeds;
            _check        = CheckSeconds;
            _beltsVersion = ConveyorVisualizer.BeltsVersion;
            FindInlets();
            Refresh(force: true);
        }

        /// <summary>Checks the belts again when due. Call every frame.</summary>
        public void Tick(float dt)
        {
            _check -= dt;
            if (_check > 0f) return;
            _check = CheckSeconds;
            if (!CheckDue(ConveyorVisualizer.BeltsVersion, ref _beltsVersion, ref _idleChecks)) return;
            Refresh();
        }

        /// <summary>
        /// Whether to read the belts again: they changed since the last look, or <see cref="IdleChecks"/> checks went by.
        /// Reading them walks every port and belt on the grid.
        /// </summary>
        internal static bool CheckDue(int version, ref int seen, ref int idleChecks)
        {
            if (version == seen && ++idleChecks < IdleChecks) return false;
            seen = version;
            idleChecks = 0;
            return true;
        }

        // ── Pure helpers (tested) ───────────────────────────────────────────────

        /// <summary>
        /// A feed's centreline, in cells on the ground plane (x, z): from the port's edge point <paramref name="edge"/>
        /// travelling <paramref name="dir"/>, to a ring of <paramref name="endRadius"/> round the centre. A cubic whose first
        /// tangent is the belt's heading (no kink at the edge) and whose last is radial (every feed meets the ring the
        /// same way, from any edge cell). On a footprint smaller than the Demon's 3x3 the curve's handles shrink with the
        /// run, so a short feed never doubles back.
        /// </summary>
        public static List<Vector2> FeedPath(Vector2 edge, Vector2 dir, float endRadius, int samples = FeedSamples)
        {
            var radial = edge.sqrMagnitude > 1e-6f ? edge.normalized : -dir.normalized;
            var end    = radial * endRadius;
            float reach = Mathf.Clamp01((edge.magnitude - endRadius) / FullRun);
            Vector2 p0 = edge, p1 = edge + dir.normalized * (0.55f * reach), p2 = end + radial * (0.45f * reach), p3 = end;
            var pts = new List<Vector2>(samples);
            for (int k = 0; k < samples; k++)
            {
                float t = k / (float)(samples - 1), u = 1f - t;
                pts.Add(p0 * (u * u * u) + p1 * (3f * u * u * t) + p2 * (3f * u * t * t) + p3 * (t * t * t));
            }
            return pts;
        }

        /// <summary>Feed width in cells at fraction <paramref name="s"/> along it: the belt's width at the edge, narrowing inward.</summary>
        public static float FeedWidth(float s) => Mathf.Lerp(ConveyorFlowMeshBuilder.WaterWidthFrac, 0.25f, Mathf.SmoothStep(0f, 1f, s));

        // The input ports, as host-local edge points and travel directions. Without an entity (previews), every
        // edge cell.
        private void FindInlets()
        {
            _inlets.Clear();
            if (_hasEntity && _host.parent != null)
            {
                var em = _world.EntityManager;
                if (em.Exists(_entity) && em.HasBuffer<PlacedPortData>(_entity))
                {
                    var grid = _host.parent.GetComponent<GridRenderer>();
                    float cs = grid != null ? grid.CellSize : 1f;
                    var ports = em.GetBuffer<PlacedPortData>(_entity);
                    for (int i = 0; i < ports.Length; i++)
                    {
                        if (ports[i].PortType != (int)PortType.Input) continue;
                        // An input's Facing is the way items travel, so they arrive from the opposite edge.
                        var travel = DirVector((OutputDirection)ports[i].Facing);
                        var from = -travel;
                        var edgeWorld = _host.parent.TransformPoint(new Vector3((ports[i].CellX + from.x * 0.5f) * cs, 0f, (ports[i].CellY + from.y * 0.5f) * cs));
                        var local = _host.InverseTransformPoint(edgeWorld);
                        var dirLocal = _host.InverseTransformDirection(new Vector3(travel.x, 0f, travel.y)).normalized;
                        _inlets.Add(new Inlet
                        {
                            Edge = new Vector3(local.x, 0f, local.z), Dir = new Vector3(dirLocal.x, 0f, dirLocal.z),
                            FeedCell = new Vector2Int(ports[i].CellX + from.x, ports[i].CellY + from.y), HasFeedCell = true,
                            TravelDir = ports[i].Facing,
                        });
                    }
                    if (cs > 0f && _host.lossyScale.x > 0f) _cellLocal = cs / _host.lossyScale.x;
                }
            }

            if (_inlets.Count == 0)
            {
                // previews: every edge cell, half a footprint out from the centre
                float half = _cellsAcross * 0.5f;
                for (int i = 0; i < _cellsAcross; i++)
                {
                    float c = i + 0.5f - half;
                    AddPreviewInlet(new Vector3(-half, 0f, c), Vector3.right);
                    AddPreviewInlet(new Vector3(half, 0f, c), Vector3.left);
                    AddPreviewInlet(new Vector3(c, 0f, -half), Vector3.forward);
                    AddPreviewInlet(new Vector3(c, 0f, half), Vector3.back);
                }
            }

            _feedY = _host.lossyScale.y > 0f ? ConveyorFlowMeshBuilder.FlowY / _host.lossyScale.y : 0.02f;
            for (int i = 0; i < _inlets.Count; i++)
            {
                var inl = _inlets[i];
                var cellsPath = FeedPath(new Vector2(inl.Edge.x, inl.Edge.z) / _cellLocal, new Vector2(inl.Dir.x, inl.Dir.z), _endRadius);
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
            _inlets.Add(new Inlet { Edge = edgeCells * _cellLocal, Dir = dir });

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
        /// continues the belt on screen. A belt that only runs past the building delivers nothing and draws no feed.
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

            // Only when a belt sits in front of an inlet: read the belts and ports.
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

        private void Refresh(bool force = false)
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

            if (!_drawn)
            {
                var go = new GameObject("Feeds", typeof(MeshFilter), typeof(MeshRenderer));
                go.transform.SetParent(_host, worldPositionStays: false);
                var mr = go.GetComponent<MeshRenderer>();
                mr.sharedMaterial = _feedMat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                _drawn = true;
                _feedMesh = _parts.Own(new Mesh { name = "SinkFeeds" });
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

        // ── Riding a feed ──────────────────────────────────────────────────────

        /// <summary>Which inlets have a belt delivering into them, one bit each. Changes when the drawn feeds do.</summary>
        public int Fed => _fedMask;

        /// <summary>Whether a fed ribbon runs within <paramref name="margin"/> cells of host-local point
        /// <paramref name="local"/> on the ground, so a building can keep its parts out of the water.</summary>
        public bool Covers(Vector3 local, float margin)
        {
            foreach (var inl in _inlets)
            {
                if (!inl.Fed || inl.Path == null) continue;
                for (int k = 0; k < inl.Path.Count; k++)
                {
                    float reach = (FeedWidth(k / (float)(inl.Path.Count - 1)) * 0.5f + margin) * _cellLocal;
                    float dx = inl.Path[k].x - local.x, dz = inl.Path[k].z - local.z;
                    if (dx * dx + dz * dz < reach * reach) return true;
                }
            }
            return false;
        }

        /// <summary>Length of feed <paramref name="inlet"/>, in cells.</summary>
        public float Length(int inlet) => _inlets[inlet].Length;

        /// <summary>Host-local point <paramref name="cells"/> along feed <paramref name="inlet"/>.</summary>
        public Vector3 PointLocal(int inlet, float cells) => PointAt(_inlets[inlet], cells);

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
        public Vector3 PointWorld(int inlet, float cells, out Vector3 tangentWorld)
        {
            var inl = _inlets[inlet];
            var p = PointAt(inl, cells);
            var q = PointAt(inl, Mathf.Min(inl.Length, cells + 0.05f));
            if ((q - p).sqrMagnitude < 1e-10f) q = p + (p - PointAt(inl, Mathf.Max(0f, cells - 0.05f)));
            tangentWorld = _host.TransformDirection(q - p);
            return _host.TransformPoint(p);
        }

        /// <summary>A random inlet with a belt delivering into it, or -1 (previews).</summary>
        public int RandomFed()
        {
            int fed = 0;
            for (int i = 0; i < _inlets.Count; i++) if (_inlets[i].Fed && _inlets[i].Path != null) fed++;
            if (fed == 0) return -1;
            int pick = Random.Range(0, fed);
            for (int i = 0; i < _inlets.Count; i++)
                if (_inlets[i].Fed && _inlets[i].Path != null && pick-- == 0) return i;
            return -1;
        }

        private static Vector3 PointAt(Inlet inl, float cells)
        {
            int i = 0;
            while (i < inl.Cum.Length - 2 && inl.Cum[i + 1] < cells) i++;
            float span = inl.Cum[i + 1] - inl.Cum[i];
            return Vector3.Lerp(inl.Path[i], inl.Path[i + 1], span > 1e-5f ? (cells - inl.Cum[i]) / span : 0f);
        }
    }
}
