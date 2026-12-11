using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MobileIdleBuilder.Crew
{
    /// <summary>
    /// The crew world's power lines (owner 2026-12-10, concept B "service pole", scripts/metal_items/mockup_power_lines.py): the coal plant
    /// carries a main H-frame with three transformer drums at its front-right corner, every building that draws power has a short iron
    /// service pole with a meter box at its back-right corner (the meter lamp lit while its network makes power), and a sagging wire runs
    /// from the pole that feeds it (<see cref="CrewPower.Wires"/>). Poles chain to the plant the same way. A wire carrying power runs arc-blue
    /// beads toward the building; a building out of range has its pole but no wire.
    ///
    /// Synced twice a second from <see cref="CrewService.GetPowerLines"/>; poles and beads are drawn instanced with the crew's flat-colour
    /// shader (<c>MobileIdleBuilder/CrewInstanced</c>, always included), wires are pooled <see cref="LineRenderer"/>s. Hidden whenever the
    /// crew world is not live. <see cref="CrewService"/> adds it next to the <see cref="CrewAgentRenderer"/>.
    /// </summary>
    public class CrewPowerLines : MonoBehaviour
    {
        // Heights and offsets in cells (the mockup's 4 units = 1 cell).
        public const float ServiceTop = 0.9f;      // a service pole's wire point
        public const float MainTop    = 1.5f;      // the plant's H-frame
        public const float RelayTop   = 0.98f;     // a Power Pole building's crossarm (its own baked mesh)
        public const float ServiceInset = 0.14f;   // from the footprint's back-right corner
        public const float MainInset    = 0.32f;   // from the plant's front-right corner
        const float Sag = 0.06f;                    // sag per unit of wire length
        const int   WireSegments = 12;
        const float WireWidth = 0.018f;
        const float BeadSpeed = 1.4f;               // cells a second
        const float BeadGap   = 0.9f;               // cells between beads
        const float SyncInterval = 0.5f;

        static readonly Color Iron  = new Color(0.16f, 0.15f, 0.14f);
        static readonly Color Paint = new Color(0.85f, 0.55f, 0.08f);
        static readonly Color Ins   = new Color(0.2f, 0.45f, 0.35f);
        static readonly Color Drum  = new Color(0.25f, 0.3f, 0.27f);
        static readonly Color LampOn  = new Color(1f, 0.75f, 0.4f);
        static readonly Color LampOff = new Color(0.08f, 0.08f, 0.08f);
        static readonly Color Arc   = new Color(0.55f, 0.75f, 1f);
        static readonly Color Wire  = new Color(0.05f, 0.05f, 0.06f);

        enum Part { Iron, Paint, Ins, Drum, LampOn, LampOff, ArcOn, Bead, Count }

        readonly List<CrewService.PowerPoleView> _poles = new();
        readonly List<CrewService.PowerWireView> _wires = new();
        readonly Dictionary<int, Vector3> _top = new();          // pole key -> wire point (grid local, world units)
        readonly List<Vector3[]> _livePaths = new();             // world points of each live wire
        readonly List<float> _liveLengths = new();
        readonly List<LineRenderer> _pool = new();
        readonly List<Matrix4x4>[] _matrices = new List<Matrix4x4>[(int)Part.Count];
        readonly MaterialPropertyBlock[] _blocks = new MaterialPropertyBlock[(int)Part.Count];
        Mesh _svcIron, _svcPaint, _svcIns, _svcLamp, _mainIron, _mainPaint, _mainIns, _mainDrum, _mainArc, _bead;
        // Each part list holds (mesh, matrix) pairs: the mesh differs between the service pole and the H-frame.
        readonly List<(Mesh mesh, Part part, Matrix4x4 m)> _static = new();
        Material _material, _wireMaterial;
        GridRenderer _grid;
        float _syncIn;
        int _activeWires;

        /// <summary>Lines drawn at the last sync (tests and the perf HUD).</summary>
        public int WireCount => _activeWires;

        /// <summary>A pole's wire point in grid cells (x, height, y): see the constants for where each kind stands.</summary>
        public static Vector3 TopCell(CrewService.PowerPoleView p)
        {
            switch (p.Kind)
            {
                case CrewService.PowerPoleView.Main:
                    return new Vector3(p.MaxX + 0.5f - MainInset, MainTop, p.MinY - 0.5f + MainInset);
                case CrewService.PowerPoleView.Relay:
                    return new Vector3((p.MinX + p.MaxX) * 0.5f, RelayTop, (p.MinY + p.MaxY) * 0.5f);
                default:
                    return new Vector3(p.MaxX + 0.5f - ServiceInset, ServiceTop, p.MaxY + 0.5f - ServiceInset);
            }
        }

        /// <summary>A sagging wire from <paramref name="a"/> to <paramref name="b"/>: <paramref name="segments"/> + 1 points, lowest mid-span.</summary>
        public static Vector3[] Catenary(Vector3 a, Vector3 b, int segments, float sagPerLength)
        {
            var pts = new Vector3[segments + 1];
            float sag = sagPerLength * Vector3.Distance(a, b);
            for (int i = 0; i <= segments; i++)
            {
                float t = i / (float)segments;
                pts[i] = Vector3.Lerp(a, b, t) - Vector3.up * (sag * 4f * t * (1f - t));
            }
            return pts;
        }

        void Update()
        {
            var crew = CrewService.Instance;
            bool live = crew != null && crew.IsLive && CrewNavHost.IsActive;
            if (!live) { if (_activeWires > 0 || _static.Count > 0) Clear(); return; }
            if (_grid == null) _grid = FindAnyObjectByType<GridRenderer>();
            if (_grid == null || !EnsureResources()) return;
            _syncIn -= Time.unscaledDeltaTime;
            if (_syncIn <= 0f)
            {
                _syncIn = SyncInterval;
                Sync(crew);
            }
            Draw();
        }

        void OnDisable() => Clear();

        void OnDestroy()
        {
            Clear();
            foreach (var lr in _pool) if (lr != null) Destroy(lr.gameObject);
            if (_material != null) Destroy(_material);
            if (_wireMaterial != null) Destroy(_wireMaterial);
            foreach (var m in new[] { _svcIron, _svcPaint, _svcIns, _svcLamp, _mainIron, _mainPaint, _mainIns, _mainDrum, _mainArc, _bead })
                if (m != null) Destroy(m);
        }

        void Clear()
        {
            _static.Clear();
            _livePaths.Clear();
            _liveLengths.Clear();
            for (int i = 0; i < _pool.Count; i++) if (_pool[i] != null) _pool[i].gameObject.SetActive(false);
            _activeWires = 0;
        }

        bool EnsureResources()
        {
            if (_material != null) return true;
            var shader = Shader.Find("MobileIdleBuilder/CrewInstanced");
            if (shader == null) return false;
            _material = new Material(shader) { enableInstancing = true, name = "CrewPowerLines" };
            if (_material.HasProperty("_VertexColor")) _material.SetFloat("_VertexColor", 0f);
            _wireMaterial = new Material(Shader.Find("Sprites/Default")) { name = "CrewPowerWire" };
            Color[] colors = { Iron, Paint, Ins, Drum, LampOn, LampOff, Arc, Arc };
            float[] ambient = { 0.45f, 0.5f, 0.6f, 0.45f, 1f, 0.45f, 1f, 1f };
            for (int i = 0; i < (int)Part.Count; i++)
            {
                _matrices[i] = new List<Matrix4x4>();
                _blocks[i] = new MaterialPropertyBlock();
                _blocks[i].SetColor("_BaseColor", colors[i]);
                _blocks[i].SetFloat("_Ambient", ambient[i]);
            }
            BuildMeshes();
            return true;
        }

        // The concept's two poles at 1 cell = 1 unit, split by colour so each draws with one property block.
        void BuildMeshes()
        {
            var b = new CrewMeshes.Builder();
            b.Cylinder(Vector3.zero, 0.025f, 0.02f, ServiceTop - 0.04f, 10);
            b.Box(new Vector3(0f, 0.33f, -0.045f), new Vector3(0.1f, 0.14f, 0.055f));                 // meter box
            b.Limb(new Vector3(0f, 0.26f, -0.045f), new Vector3(0f, 0.03f, -0.07f), 0.009f, 0.009f, 6);   // conduit into the building
            _svcIron = b.ToMesh("CrewServicePole_Iron");
            b = new CrewMeshes.Builder();
            b.Box(new Vector3(0f, ServiceTop - 0.06f, 0f), new Vector3(0.18f, 0.025f, 0.025f));
            _svcPaint = b.ToMesh("CrewServicePole_Arm");
            b = new CrewMeshes.Builder();
            foreach (float x in new[] { -0.065f, 0.065f }) b.Cylinder(new Vector3(x, ServiceTop - 0.05f, 0f), 0.02f, 0.01f, 0.06f, 8);
            _svcIns = b.ToMesh("CrewServicePole_Ins");
            b = new CrewMeshes.Builder();
            b.Box(new Vector3(0f, 0.36f, -0.075f), new Vector3(0.055f, 0.03f, 0.01f));
            _svcLamp = b.ToMesh("CrewServicePole_Lamp");

            b = new CrewMeshes.Builder();
            foreach (float x in new[] { -0.2f, 0.2f }) b.Cylinder(new Vector3(x, 0f, 0f), 0.035f, 0.028f, MainTop - 0.02f, 12);
            b.Limb(new Vector3(-0.2f, 0.62f, 0f), new Vector3(0.2f, MainTop - 0.22f, 0f), 0.01f, 0.01f, 6);
            b.Limb(new Vector3(0.2f, 0.62f, 0f), new Vector3(-0.2f, MainTop - 0.22f, 0f), 0.01f, 0.01f, 6);
            b.Box(new Vector3(0f, 0.75f, -0.025f), new Vector3(0.5f, 0.025f, 0.18f));                  // drum platform
            _mainIron = b.ToMesh("CrewMainPole_Iron");
            b = new CrewMeshes.Builder();
            b.Box(new Vector3(0f, MainTop - 0.03f, 0f), new Vector3(0.7f, 0.04f, 0.04f));
            b.Box(new Vector3(0f, MainTop - 0.2f, 0f), new Vector3(0.7f, 0.04f, 0.04f));
            _mainPaint = b.ToMesh("CrewMainPole_Arms");
            b = new CrewMeshes.Builder();
            foreach (float x in new[] { -0.3f, 0f, 0.3f }) b.Cylinder(new Vector3(x, MainTop - 0.01f, 0f), 0.025f, 0.012f, 0.07f, 8);
            _mainIns = b.ToMesh("CrewMainPole_Ins");
            b = new CrewMeshes.Builder();
            foreach (float x in new[] { -0.15f, 0f, 0.15f }) b.Cylinder(new Vector3(x, 0.76f, -0.025f), 0.055f, 0.055f, 0.2f, 14);
            _mainDrum = b.ToMesh("CrewMainPole_Drums");
            b = new CrewMeshes.Builder();
            foreach (float x in new[] { -0.15f, 0f, 0.15f }) b.Sphere(new Vector3(x, 0.98f, -0.025f), 0.014f, 8, 5);
            _mainArc = b.ToMesh("CrewMainPole_Arcs");
            b = new CrewMeshes.Builder();
            b.Sphere(Vector3.zero, 0.022f, 8, 5);
            _bead = b.ToMesh("CrewPowerBead");
        }

        void Sync(CrewService crew)
        {
            crew.GetPowerLines(_poles, _wires);
            float cs = _grid.CellSize;
            var tr = _grid.transform;
            _static.Clear();
            _top.Clear();
            foreach (var p in _poles)
            {
                var top = TopCell(p);
                _top[p.Key] = tr.TransformPoint(new Vector3(top.x * cs, top.y * cs, top.z * cs));
                if (p.Kind == CrewService.PowerPoleView.Relay) continue;   // a Power Pole is its own building
                var m = Matrix4x4.TRS(tr.TransformPoint(new Vector3(top.x * cs, 0f, top.z * cs)), tr.rotation, Vector3.one * cs);
                if (p.Kind == CrewService.PowerPoleView.Main)
                {
                    _static.Add((_mainIron, Part.Iron, m));
                    _static.Add((_mainPaint, Part.Paint, m));
                    _static.Add((_mainIns, Part.Ins, m));
                    _static.Add((_mainDrum, Part.Drum, m));
                    if (p.Lit) _static.Add((_mainArc, Part.ArcOn, m));
                }
                else
                {
                    _static.Add((_svcIron, Part.Iron, m));
                    _static.Add((_svcPaint, Part.Paint, m));
                    _static.Add((_svcIns, Part.Ins, m));
                    _static.Add((_svcLamp, p.Lit ? Part.LampOn : Part.LampOff, m));
                }
            }

            _livePaths.Clear();
            _liveLengths.Clear();
            _activeWires = 0;
            foreach (var w in _wires)
            {
                if (!_top.TryGetValue(w.From, out var a) || !_top.TryGetValue(w.To, out var b)) continue;
                var pts = Catenary(a, b, WireSegments, Sag);
                var lr = Line(_activeWires++);
                lr.positionCount = pts.Length;
                lr.SetPositions(pts);
                lr.widthMultiplier = WireWidth * cs;
                lr.gameObject.SetActive(true);
                if (!w.Live) continue;
                _livePaths.Add(pts);
                float len = 0f;
                for (int i = 1; i < pts.Length; i++) len += Vector3.Distance(pts[i - 1], pts[i]);
                _liveLengths.Add(len);
            }
            for (int i = _activeWires; i < _pool.Count; i++) if (_pool[i] != null) _pool[i].gameObject.SetActive(false);
        }

        LineRenderer Line(int i)
        {
            while (_pool.Count <= i)
            {
                var go = new GameObject("CrewPowerWire_" + _pool.Count);
                go.transform.SetParent(transform, false);
                var lr = go.AddComponent<LineRenderer>();
                lr.useWorldSpace = true;
                lr.sharedMaterial = _wireMaterial;
                lr.startColor = lr.endColor = Wire;
                lr.numCapVertices = 0;
                lr.shadowCastingMode = ShadowCastingMode.Off;
                lr.receiveShadows = false;
                lr.alignment = LineAlignment.View;
                _pool.Add(lr);
            }
            return _pool[i];
        }

        void Draw()
        {
            for (int i = 0; i < (int)Part.Count; i++) _matrices[i].Clear();
            var bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f);
            // The static parts: one instanced call per (mesh, colour).
            DrawStatic(_svcIron, Part.Iron, bounds); DrawStatic(_svcPaint, Part.Paint, bounds); DrawStatic(_svcIns, Part.Ins, bounds);
            DrawStatic(_svcLamp, Part.LampOn, bounds); DrawStatic(_svcLamp, Part.LampOff, bounds);
            DrawStatic(_mainIron, Part.Iron, bounds); DrawStatic(_mainPaint, Part.Paint, bounds); DrawStatic(_mainIns, Part.Ins, bounds);
            DrawStatic(_mainDrum, Part.Drum, bounds); DrawStatic(_mainArc, Part.ArcOn, bounds);

            // Beads ride every live wire toward the building, one every BeadGap cells.
            float cs = _grid.CellSize;
            var beads = _matrices[(int)Part.Bead];
            beads.Clear();
            float travel = Time.time * BeadSpeed * cs, gap = BeadGap * cs;
            var scale = Vector3.one * cs;
            for (int w = 0; w < _livePaths.Count; w++)
            {
                float len = _liveLengths[w];
                if (len <= 1e-4f) continue;
                for (float d = travel % gap; d < len; d += gap) beads.Add(Matrix4x4.TRS(PointAt(_livePaths[w], d), Quaternion.identity, scale));
            }
            Render(_bead, Part.Bead, beads, bounds);
        }

        void DrawStatic(Mesh mesh, Part part, Bounds bounds)
        {
            var list = _matrices[(int)part];
            list.Clear();
            foreach (var s in _static) if (s.mesh == mesh && s.part == part) list.Add(s.m);
            Render(mesh, part, list, bounds);
        }

        void Render(Mesh mesh, Part part, List<Matrix4x4> list, Bounds bounds)
        {
            if (mesh == null || list.Count == 0) return;
            var rp = new RenderParams(_material)
            {
                matProps = _blocks[(int)part], worldBounds = bounds,
                shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false,
            };
            const int Batch = 1023;
            for (int start = 0; start < list.Count; start += Batch)
                Graphics.RenderMeshInstanced(rp, mesh, 0, list, Mathf.Min(Batch, list.Count - start), start);
        }

        static Vector3 PointAt(Vector3[] pts, float d)
        {
            for (int i = 1; i < pts.Length; i++)
            {
                float seg = Vector3.Distance(pts[i - 1], pts[i]);
                if (d <= seg) return Vector3.Lerp(pts[i - 1], pts[i], seg > 0f ? d / seg : 0f);
                d -= seg;
            }
            return pts[pts.Length - 1];
        }
    }
}
