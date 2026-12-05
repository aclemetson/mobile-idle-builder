using System.Collections.Generic;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The Physics buildings as energy constructs (approved 2026-11-29, Blender mockups
    /// scripts/physics_energy/mockup_physics_energy.py): no solid body, just a small collection of light that shows
    /// the process the building runs, in the colours of the particles it handles (<see cref="BeltItemVisuals"/>).
    /// One class switching on <see cref="BuildingStructureKind"/>, like <see cref="ChemEquipmentStructure"/>.
    /// <para>
    /// The host mesh is the faint footprint outline + ground glow, drawn with <c>EnergyGlow</c> whose
    /// <c>_BaseColor</c> <see cref="PresenceReceiver"/> writes, so hover / unpowered / presence tints still show.
    /// Everything else is cached static meshes (<see cref="EnergyMeshBuilder"/>) plus a few children moved on the
    /// CPU (spins, orbits, a flying proton, decay flashes). A finished craft (a DROP in
    /// <see cref="RecipeProcessData.Progress"/>) or harvest (a drop in <see cref="CollectorData.Timer"/>) pulses
    /// every part. Ports get ground arrows rather than door holes (BuildingVisualizer Pass 3).
    /// </para>
    /// Mockup coordinates are (x, depth, up); <see cref="V"/> maps them to Unity (x, up, depth). 2x1 / 1x2 builds
    /// are authored along local X and turned when the footprint runs the other way.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class EnergyConstructStructure : MonoBehaviour
    {
        private const string Shader = "MobileIdleBuilder/EnergyGlow";
        private const int    Queue  = 3100;   // after the belt lattice, like the belt items

        // particle palette (BeltItemVisuals) and building accents (the mockup's colours)
        private static readonly Color UpQ = BeltItemVisuals.UpQuark, DownQ = BeltItemVisuals.DownQuark;
        private static readonly Color ElectronC = BeltItemVisuals.Electron, ProtonC = BeltItemVisuals.Proton;
        private static readonly Color NeutronC = BeltItemVisuals.Neutron, GluonC = BeltItemVisuals.Gluon;
        private static readonly Color ShellC = BeltItemVisuals.ShellRing, DecayC = BeltItemVisuals.DecaySpark;
        private static readonly Color GammaC = BeltItemVisuals.GammaWave;
        private static readonly Color GenCyan = EnergyMeshBuilder.Hex(0x4DD8FF), RelayAmber = EnergyMeshBuilder.Hex(0xFFB347);
        private static readonly Color Heavy = EnergyMeshBuilder.Hex(0xE3B341), Uranium = EnergyMeshBuilder.Hex(0x7CFF6B);
        private static readonly Color Cherenkov = EnergyMeshBuilder.Hex(0x3D8BFF), Plasma = EnergyMeshBuilder.Hex(0xFF5FD2);
        private static readonly Color ColourR = EnergyMeshBuilder.Hex(0xFF4D4D), ColourG = EnergyMeshBuilder.Hex(0x4DFF88);
        private static readonly Color ColourB = EnergyMeshBuilder.Hex(0x4D8BFF), Bolt = EnergyMeshBuilder.Hex(0xDDF6FF);
        private static readonly Color Spark = EnergyMeshBuilder.Hex(0xDDE6FF), CoilBlue = EnergyMeshBuilder.Hex(0x7FB2FF);
        private static readonly Color Bridge = EnergyMeshBuilder.Hex(0xFFE2A8), NucleusGreen = EnergyMeshBuilder.Hex(0x7EE787);

        /// <summary>True for the Physics kinds drawn as energy constructs.</summary>
        public static bool Handles(BuildingStructureKind kind) => kind is BuildingStructureKind.Harvester
            or BuildingStructureKind.NucleonHarvester or BuildingStructureKind.StrongForceCombiner
            or BuildingStructureKind.BasicGenerator or BuildingStructureKind.PowerRelay
            or BuildingStructureKind.AtomGenerator or BuildingStructureKind.IsotopicManipulator
            or BuildingStructureKind.FusionReactor or BuildingStructureKind.SpallationChamber
            or BuildingStructureKind.RadioactiveContainment or BuildingStructureKind.FissionReactor
            or BuildingStructureKind.DeuteriumExtractor;

        /// <summary>The footprint outline's colour (the host base colour; tints restore to it). The Harvester uses its field's.</summary>
        public static Color SigilColor(BuildingStructureKind kind) => kind switch
        {
            BuildingStructureKind.NucleonHarvester       => ProtonC,
            BuildingStructureKind.StrongForceCombiner    => GluonC,
            BuildingStructureKind.BasicGenerator         => GenCyan,
            BuildingStructureKind.PowerRelay             => RelayAmber,
            BuildingStructureKind.AtomGenerator          => ShellC,
            BuildingStructureKind.IsotopicManipulator    => Uranium,
            BuildingStructureKind.FusionReactor          => Plasma,
            BuildingStructureKind.SpallationChamber      => Heavy,
            BuildingStructureKind.RadioactiveContainment => DecayC,
            BuildingStructureKind.FissionReactor         => Cherenkov,
            BuildingStructureKind.DeuteriumExtractor     => NeutronC,
            _                                            => UpQ,
        };

        private static readonly Dictionary<string, Mesh> s_Meshes = new();

        private readonly StructureParts _parts = new();
        private readonly List<Material> _mats = new();
        private BuildingStructureKind _kind;
        private int    _fw = 1, _fh = 1;
        private Color  _field;
        private Transform _construct;

        private World  _world;
        private Entity _entity;
        private bool   _hasEntity;
        private float  _lastProgress = -1f, _lastTimer = -1f, _progress;
        private bool   _working = true;
        private float  _pulse;

        // animated pieces (whichever the kind uses)
        private Transform _spinA, _spinB;
        private float     _spinASpeed, _spinBSpeed;
        private Transform[] _orbits;
        private Transform _flyer, _nucA, _nucB, _star;
        private Vector3   _flyFrom, _flyVia, _flyTo;
        private Material  _flashMat;
        private float     _flash, _nextDecay;
        private Transform[] _rings;
        private Material[] _ringMats;

        /// <summary>
        /// Builds the construct for <paramref name="kind"/> on a <paramref name="fw"/> x <paramref name="fh"/> footprint
        /// (host at the footprint centre, one unit = one cell). <paramref name="fieldColor"/> colours the Harvester.
        /// </summary>
        public void Initialize(Entity entity, BuildingStructureKind kind, int fw, int fh, Color fieldColor)
        {
            _entity = entity;
            _world = World.DefaultGameObjectInjectionWorld;
            _hasEntity = entity != Entity.Null && _world != null && _world.IsCreated;
            _kind = kind;
            _fw = Mathf.Max(1, fw);
            _fh = Mathf.Max(1, fh);
            _field = fieldColor.a > 0f ? fieldColor : UpQ;

            var p = transform.localPosition;
            transform.localPosition = new Vector3(p.x, 0f, p.z);

            if (!BuildSigil()) return;
            var construct = new GameObject("Construct");
            construct.transform.SetParent(transform, worldPositionStays: false);
            _construct = construct.transform;
            // 2-long builds are authored along X; turn them when the footprint runs along Z (the relay's 1x2).
            if (_fh > _fw) _construct.localRotation = Quaternion.Euler(0f, 90f, 0f);
            BuildConstruct();
        }

        /// <summary>The Harvester's field arrived after placement (load ordering): recolour its streams.</summary>
        public void SetFieldColor(Color color)
        {
            if (_kind != BuildingStructureKind.Harvester || color == _field || _construct == null) return;
            _field = color;
            if (_sigilMat != null) _sigilMat.SetColor("_BaseColor", color);
            for (int i = _construct.childCount - 1; i >= 0; i--) Destroy(_construct.GetChild(i).gameObject);
            _mats.RemoveAll(m => m == null);
            BuildConstruct();
        }

        // ── Pieces ─────────────────────────────────────────────────────────────

        private static Vector3 V(float x, float depth, float up) => new Vector3(x, up, depth);

        private Material NewMat(float intensity = 1.8f, float jitter = 0f, float jitterFreq = 20f, float breathe = 0f,
                                float breatheFreq = 0.8f, float flicker = 0f, float flickerOpen = 0.3f, float spin = 0f)
        {
            var shader = UnityEngine.Shader.Find(Shader);
            if (shader == null) return null;
            var m = _parts.Own(new Material(shader) { renderQueue = Queue });
            m.SetFloat("_Intensity", intensity);
            m.SetFloat("_JitterAmp", jitter);
            m.SetFloat("_JitterFreq", jitterFreq);
            m.SetFloat("_Breathe", breathe);
            m.SetFloat("_BreatheFreq", breatheFreq);
            m.SetFloat("_FlickerPeriod", flicker);
            m.SetFloat("_FlickerOpen", flickerOpen);
            m.SetFloat("_SpinSpeed", spin);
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

        private Transform Part(string name, Transform parent, Mesh mesh, Material mat, Vector3 at = default)
        {
            if (mat == null) return null;
            return StructureParts.AddMesh(name, parent, mesh, mat, at);
        }

        private Transform Pivot(string name, Vector3 at, Quaternion? rotation = null)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_construct, worldPositionStays: false);
            go.transform.localPosition = at;
            go.transform.localRotation = rotation ?? Quaternion.identity;
            return go.transform;
        }

        private bool BuildSigil()
        {
            var shader = UnityEngine.Shader.Find(Shader);
            var renderer = GetComponent<MeshRenderer>();
            StructureParts.Plain(renderer);
            if (shader == null)
            {
                GameLogger.Warning($"[EnergyConstructStructure] Shader '{Shader}' not found; '{_kind}' keeps the placeholder cube.");
                return false;
            }
            GetComponent<MeshFilter>().sharedMesh = Cached($"sigil_{_fw}x{_fh}", b =>
            {
                float hw = _fw * 0.5f - 0.06f, hd = _fh * 0.5f - 0.06f, r = 0.12f;
                var pts = new List<Vector3>();
                var corners = new[] { (hw - r, hd - r, 0f), (-hw + r, hd - r, 0.25f), (-hw + r, -hd + r, 0.5f), (hw - r, -hd + r, 0.75f) };
                foreach (var (cx, cz, q) in corners)
                    for (int k = 0; k <= 8; k++)
                    {
                        float a = (q + 0.25f * k / 8f) * 2f * Mathf.PI;
                        pts.Add(new Vector3(cx + r * Mathf.Cos(a), 0.006f, cz + r * Mathf.Sin(a)));
                    }
                pts.Add(pts[0]);
                b.Path(pts, 0.025f, Color.white, 0.1f, 0.1f, 0.3f, 0.3f, taper: false);
                b.GroundGlow(new Vector3(0f, 0.004f, 0f), Mathf.Min(_fw, _fh) * 0.9f, Color.white, 0.08f / Mathf.Min(_fw, _fh));
            });
            var mat = _parts.Own(new Material(shader) { renderQueue = Queue });
            mat.SetFloat("_Intensity", 1.6f);
            // PresenceReceiver's block overrides this per instance; the Harvester's own colour is its field's.
            mat.SetColor("_BaseColor", _kind == BuildingStructureKind.Harvester ? _field : SigilColor(_kind));
            _sigilMat = mat;
            renderer.sharedMaterial = mat;
            _mats.Add(mat);
            return true;
        }

        private static void Cluster(EnergyMeshBuilder b, Vector3 c, int count, float radius, Color[] colours,
                                    float size = 0.07f, float heat = 0.3f, int seed = 1)
        {
            for (int i = 0; i < count; i++)
            {
                float y = 1f - 2f * (i + 0.5f) / count;
                float r = Mathf.Sqrt(Mathf.Max(0f, 1f - y * y));
                float th = i * 2.39996f;
                float jitter = 0.75f + 0.25f * AtomStructure.Hash01(seed * 101 + i);
                var p = c + new Vector3(r * Mathf.Cos(th), y, r * Mathf.Sin(th)) * (radius * jitter);
                b.Orb(p, size, colours[i % colours.Length], heat, 1.8f);
            }
            b.Card(c, radius * 4.2f, EnergyMeshBuilder.Heat(colours[0], 0.2f), 0.22f);
        }

        private static List<Vector3> Jagged(Vector3 a, Vector3 b, int n, float amp, int seed)
        {
            var pts = new List<Vector3>(n);
            for (int k = 0; k < n; k++)
            {
                var p = Vector3.Lerp(a, b, k / (float)(n - 1));
                if (k > 0 && k < n - 1)
                    p += new Vector3((AtomStructure.Hash01(seed + k * 3) * 2f - 1f) * amp,
                                     (AtomStructure.Hash01(seed + k * 3 + 1) * 2f - 1f) * amp * 0.5f,
                                     (AtomStructure.Hash01(seed + k * 3 + 2) * 2f - 1f) * amp);
                pts.Add(p);
            }
            return pts;
        }

        private void BuildConstruct()
        {
            switch (_kind)
            {
                case BuildingStructureKind.Harvester:              BuildHarvester(); break;
                case BuildingStructureKind.NucleonHarvester:       BuildNucleonHarvester(); break;
                case BuildingStructureKind.StrongForceCombiner:    BuildCombiner(); break;
                case BuildingStructureKind.BasicGenerator:         BuildGenerator(); break;
                case BuildingStructureKind.PowerRelay:             BuildRelay(); break;
                case BuildingStructureKind.AtomGenerator:          BuildAtomGenerator(); break;
                case BuildingStructureKind.IsotopicManipulator:    BuildIsotopic(); break;
                case BuildingStructureKind.FusionReactor:          BuildFusion(); break;
                case BuildingStructureKind.SpallationChamber:      BuildSpallation(); break;
                case BuildingStructureKind.RadioactiveContainment: BuildDecay(); break;
                case BuildingStructureKind.FissionReactor:         BuildFission(); break;
                case BuildingStructureKind.DeuteriumExtractor:     BuildDeuteriumExtractor(); break;
            }
        }

        // ── 1. Harvester: the field drawn up out of the ground into one particle ──
        private void BuildHarvester()
        {
            var f = _field;
            string key = $"harvester_{ColorUtility.ToHtmlStringRGB(f)}";
            _spinA = Pivot("Vortex", Vector3.zero);
            _spinASpeed = 0.5f;
            Part("Streams", _spinA, Cached(key, b =>
            {
                for (int a = 0; a < 6; a++)
                {
                    var pts = new List<Vector3>(40);
                    for (int k = 0; k < 40; k++)
                    {
                        float s = k / 39f;
                        float ang = a * Mathf.PI / 3f + s * 2f * Mathf.PI * 0.9f;
                        float r = 0.42f * Mathf.Pow(1f - s, 1.4f) + 0.02f;
                        pts.Add(V(r * Mathf.Cos(ang), r * Mathf.Sin(ang), 0.03f + 0.75f * Mathf.Pow(s, 0.8f)));
                    }
                    b.Path(pts, 0.05f, f, 0.05f, 0.8f, 0.25f, 0.95f, flowSpeed: 0.8f, flowWaves: 2f);
                }
                for (int k = 0; k < 7; k++)
                {
                    float ang = AtomStructure.Hash01(k * 11 + 3) * 2f * Mathf.PI;
                    float z = 0.15f + 0.45f * AtomStructure.Hash01(k * 11 + 4);
                    float r = 0.3f * (1f - z / 0.8f);
                    b.Orb(V(r * Mathf.Cos(ang), r * Mathf.Sin(ang), z), 0.03f, f, 0.5f, 2f, 0.8f);
                }
            }), NewMat());
            Part("Apex", _construct, Cached(key + "_apex", b => b.Orb(V(0f, 0f, 0.78f), 0.14f, f, 0.55f)),
                 NewMat(breathe: 0.15f, breatheFreq: 0.7f));
        }

        // ── 2. Nucleon Harvester: two field wells braid into a nucleon between them ──
        private void BuildNucleonHarvester()
        {
            var top = V(0f, 0f, 0.95f);
            _spinA = Pivot("WellUp", V(-0.5f, 0f, 0f));
            _spinB = Pivot("WellDown", V(0.5f, 0f, 0f));
            _spinASpeed = 0.7f;
            _spinBSpeed = -0.7f;
            Part("Streams", _spinA, Cached("nh_well_up", b => Well(b, UpQ, 1f)), NewMat());
            Part("Streams", _spinB, Cached("nh_well_down", b => Well(b, DownQ, -1f)), NewMat());
            Part("Bridges", _construct, Cached("nh_body", b =>
            {
                foreach (var (x, c) in new[] { (-0.5f, UpQ), (0.5f, DownQ) })
                {
                    var wellTop = V(x, 0f, 0.53f);
                    b.Orb(wellTop, 0.07f, c, 0.5f);
                    for (int j = 0; j < 2; j++)
                    {
                        var mid = (wellTop + top) * 0.5f + V(0f, 0.04f * (j * 2 - 1), 0.25f);
                        b.Path(EnergyMeshBuilder.Bezier(wellTop, mid, top), 0.035f, c, 0.4f, 0.8f, 0.9f, 0.9f,
                               flowSpeed: 1f, flowWaves: 2f);
                    }
                }
            }), NewMat());
            Part("Nucleon", _construct, Cached("nh_nucleon", b =>
            {
                var cols = new[] { UpQ, UpQ, DownQ };
                for (int k = 0; k < 3; k++)
                {
                    float a = k * 2f * Mathf.PI / 3f + 0.4f;
                    b.Orb(top + V(0.07f * Mathf.Cos(a), 0f, 0.07f * Mathf.Sin(a)), 0.05f, cols[k], 0.5f, 1.6f);
                }
                b.Card(top, 0.42f, EnergyMeshBuilder.Heat(ProtonC, 0.3f), 0.55f);
            }), NewMat(breathe: 0.12f, breatheFreq: 1f));
        }

        // ── 2b. Deuterium Extractor: an up and a down quark well feed a proton + neutron, an electron orbits them ──
        private void BuildDeuteriumExtractor()
        {
            var top = V(0f, 0f, 0.9f);
            _spinA = Pivot("WellUp", V(-1f, 0f, 0f));
            _spinB = Pivot("WellDown", V(1f, 0f, 0f));
            _spinASpeed = 0.7f;
            _spinBSpeed = -0.7f;
            Part("Streams", _spinA, Cached("nh_well_up", b => Well(b, UpQ, 1f)), NewMat());
            Part("Streams", _spinB, Cached("nh_well_down", b => Well(b, DownQ, -1f)), NewMat());
            Part("Bridges", _construct, Cached("de_body", b =>
            {
                foreach (var (x, c) in new[] { (-1f, UpQ), (1f, DownQ) })
                {
                    var wellTop = V(x, 0f, 0.53f);
                    b.Orb(wellTop, 0.07f, c, 0.5f);
                    var mid = (wellTop + top) * 0.5f + V(0f, 0f, 0.3f);
                    b.Path(EnergyMeshBuilder.Bezier(wellTop, mid, top), 0.035f, c, 0.4f, 0.8f, 0.9f, 0.9f,
                           flowSpeed: 1f, flowWaves: 2f);
                }
            }), NewMat());
            Part("Nucleus", _construct, Cached("de_nucleus", b =>
            {
                b.Orb(top + V(-0.06f, 0f, 0f), 0.07f, ProtonC, 0.5f, 1.6f);
                b.Orb(top + V(0.06f, 0f, 0f), 0.07f, NeutronC, 0.5f, 1.6f);
                b.Card(top, 0.5f, EnergyMeshBuilder.Heat(ProtonC, 0.3f), 0.55f);
            }), NewMat(breathe: 0.12f, breatheFreq: 1f));
            var orbit = Pivot("Orbit", top, Quaternion.Euler(20f, 0f, 15f));
            _orbits = new[] { orbit };
            Part("Orbit", orbit, Cached("de_orbit", b =>
            {
                var pts = new List<Vector3>(49);
                for (int k = 0; k <= 48; k++)
                {
                    float a = k / 48f * 2f * Mathf.PI;
                    pts.Add(new Vector3(0.34f * Mathf.Cos(a), 0f, 0.34f * Mathf.Sin(a)));
                }
                b.Path(pts, 0.02f, ElectronC, 0.3f, 0.3f, 0.6f, 0.6f, taper: false);
                b.Orb(new Vector3(0.34f, 0f, 0f), 0.05f, ElectronC, 0.5f, 1.8f);
            }), NewMat());
        }

        private static void Well(EnergyMeshBuilder b, Color c, float dir)
        {
            for (int a = 0; a < 4; a++)
            {
                var pts = new List<Vector3>(32);
                for (int k = 0; k < 32; k++)
                {
                    float s = k / 31f;
                    float ang = a * Mathf.PI / 2f + s * 2f * Mathf.PI * 0.8f * dir;
                    float r = 0.36f * Mathf.Pow(1f - s, 1.3f) + 0.02f;
                    pts.Add(V(r * Mathf.Cos(ang), r * Mathf.Sin(ang), 0.03f + 0.5f * s));
                }
                b.Path(pts, 0.045f, c, 0.05f, 0.6f, 0.25f, 0.9f, flowSpeed: 0.8f, flowWaves: 2f);
            }
        }

        // ── 3. Strong Force Combiner: three colour charges held by twisting gluon flux tubes ──
        private void BuildCombiner()
        {
            var c = V(0f, 0f, 0.62f);
            _spinA = Pivot("Knot", c);
            Part("Knot", _spinA, Cached("sfc_knot", b =>
            {
                var pos = new Vector3[3];
                for (int k = 0; k < 3; k++)
                {
                    float ang = k * 2f * Mathf.PI / 3f + 0.3f;
                    pos[k] = V(0.34f * Mathf.Cos(ang), 0.12f * Mathf.Sin(ang), 0.3f * Mathf.Sin(ang));
                }
                for (int i = 0; i < 3; i++)
                {
                    var a = pos[i];
                    var e = pos[(i + 1) % 3];
                    EnergyMeshBuilder.Basis(e - a, out var u, out var v);
                    for (int strand = 0; strand < 2; strand++)
                    {
                        var pts = new List<Vector3>(36);
                        for (int k = 0; k < 36; k++)
                        {
                            float s = k / 35f;
                            float tw = strand * Mathf.PI + s * 2f * Mathf.PI * 2.5f;
                            float pinch = Mathf.Sin(Mathf.PI * s);
                            pts.Add(Vector3.Lerp(a, e, s) + (u * Mathf.Cos(tw) + v * Mathf.Sin(tw)) * (0.035f * pinch));
                        }
                        b.Path(pts, 0.03f, GluonC, 0.3f, 0.3f, 0.85f, 0.85f, taper: false, flowSpeed: 1.5f, flowWaves: 3f);
                    }
                }
                var charges = new[] { ColourR, ColourG, ColourB };
                for (int k = 0; k < 3; k++) b.Orb(pos[k], 0.11f, charges[k], 0.4f);
                b.Card(Vector3.zero, 0.5f, Color.white, 0.25f);
                b.Orb(Vector3.zero, 0.05f, Color.white, 0f, 3f, 0.8f);
            }), NewMat(jitter: 0.004f, jitterFreq: 26f));
            Part("Inflow", _construct, Cached("sfc_inflow", b =>
            {
                foreach (var (x, col) in new[] { (-0.9f, UpQ), (0.9f, DownQ) })
                {
                    var p0 = V(x, 0f, 0.05f);
                    var via = V(x * 0.7f, 0f, 0.55f);
                    b.Path(EnergyMeshBuilder.Bezier(p0, via, c), 0.03f, col, 0.1f, 0.6f, 0.2f, 0.8f, flowSpeed: 1f, flowWaves: 3f);
                    var pts = EnergyMeshBuilder.Bezier(p0, via, c, 9);
                    for (int k = 2; k <= 6; k += 2) b.Orb(pts[k], 0.035f, col, 0.5f, 1.8f, 0.9f);
                }
            }), NewMat());
        }

        // ── 4. Basic Generator: a coil of light up to a charged point that arcs to the ground ──
        private void BuildGenerator()
        {
            Part("Coil", _construct, Cached("gen_coil", b =>
            {
                for (int ph = 0; ph < 2; ph++)
                {
                    var pts = new List<Vector3>(60);
                    for (int k = 0; k < 60; k++)
                    {
                        float s = k / 59f;
                        float a = ph * Mathf.PI + 2f * Mathf.PI * 3.2f * s;
                        pts.Add(V(0.15f * Mathf.Cos(a), 0.15f * Mathf.Sin(a), 0.05f + 0.73f * s));
                    }
                    b.Path(pts, 0.03f, GenCyan, 0.1f, 0.6f, 0.6f, 0.95f, taper: false, flowSpeed: 1.2f, flowWaves: 3f);
                }
                b.Ring(V(0f, 0f, 0.01f), 0.36f, Vector3.up, GenCyan, 0.025f, 0.2f, 0.7f, 56, flowSpeed: 0.3f, flowWaves: 3f);
                b.Ring(V(0f, 0f, 0.01f), 0.47f, Vector3.up, GenCyan, 0.025f, 0.2f, 0.4f, 64, flowSpeed: -0.25f, flowWaves: 4f);
            }), NewMat());
            Part("Top", _construct, Cached("gen_top", b => b.Orb(V(0f, 0f, 0.86f), 0.15f, GenCyan, 0.6f)),
                 NewMat(breathe: 0.2f, breatheFreq: 0.67f));
            // Lightning strikes on a ~1.5 s heartbeat; the bolts turn so each strike lands somewhere new.
            _spinA = Pivot("Bolts", Vector3.zero);
            _spinASpeed = 0.9f;
            Part("Bolts", _spinA, Cached("gen_bolts", b =>
            {
                var top = V(0f, 0f, 0.86f);
                for (int k = 0; k < 3; k++)
                {
                    float ang = k * 2f * Mathf.PI / 3f + 0.5f;
                    var end = V(0.42f * Mathf.Cos(ang), 0.42f * Mathf.Sin(ang), 0.01f);
                    b.Path(Jagged(top, end, 10, 0.06f, 40 + k * 17), 0.022f, Bolt, 0.6f, 0.4f, 1f, 0.7f, taper: false);
                    b.Orb(end, 0.05f, GenCyan, 0.5f, 2.2f, 0.8f);
                }
            }), NewMat(intensity: 2.2f, flicker: 1.5f, flickerOpen: 0.18f));
        }

        // ── 5. Power Relay: two masts of light, an arc between them, wide slow broadcast rings ──
        private void BuildRelay()
        {
            // Authored along X here (the mockup's masts were along depth): turned by Initialize for a 1x2 footprint.
            Part("Masts", _construct, Cached("relay_body", b =>
            {
                var tops = new Vector3[2];
                for (int i = 0; i < 2; i++)
                {
                    float x = i == 0 ? -0.5f : 0.5f;
                    b.Path(new[] { V(x, 0f, 0.02f), V(x, 0f, 0.4f), V(x, 0f, 0.75f) }, 0.04f, RelayAmber, 0.1f, 0.5f, 0.5f, 0.95f,
                           taper: false, flowSpeed: 1f, flowWaves: 2f);
                    tops[i] = V(x, 0f, 0.8f);
                    b.Ring(tops[i], 0.13f, Vector3.up, RelayAmber, 0.03f, 0.35f, 0.95f, 40);
                    b.Orb(tops[i], 0.08f, RelayAmber, 0.6f);
                }
                var mid = (tops[0] + tops[1]) * 0.5f + V(0f, 0f, 0.35f);
                b.Path(EnergyMeshBuilder.Bezier(tops[0], mid, tops[1]), 0.04f, Bridge, 0.4f, 0.4f, 0.95f, 0.95f,
                       flowSpeed: 1.2f, flowWaves: 2f);
                b.Orb(EnergyMeshBuilder.Bezier(tops[0], mid, tops[1], 11)[6], 0.06f, Bridge, 0.6f);
            }), NewMat());
            var ringMesh = Cached("relay_ring", b => b.Ring(Vector3.zero, 1f, Vector3.up, RelayAmber, 0.03f, 0.15f, 1f, 64));
            _rings = new Transform[3];
            _ringMats = new Material[3];
            for (int k = 0; k < 3; k++)
            {
                _ringMats[k] = NewMat(intensity: 0f);
                _rings[k] = Part($"Broadcast{k}", _construct, ringMesh, _ringMats[k], V(0f, 0f, 0.45f));
            }
        }

        // ── 6. Atom Generator: nucleons stream in one side, electrons the other, settling into shells ──
        private void BuildAtomGenerator()
        {
            var c = V(0f, 0f, 0.6f);
            Part("Nucleus", _construct, Cached("ag_nucleus", b => Cluster(b, c, 6, 0.08f, new[] { ProtonC, NeutronC }, 0.07f, 0.3f, 6)),
                 NewMat(breathe: 0.1f, breatheFreq: 0.9f, jitter: 0.003f));
            var shells = new[] { (0f, 0.32f), (1f, 0.36f), (-1f, 0.36f) };
            var normals = new Vector3[3];
            for (int k = 0; k < 3; k++)
                normals[k] = V(Mathf.Sin(shells[k].Item1) * 0.7f, -0.35f, Mathf.Cos(shells[k].Item1)).normalized;
            Part("Shells", _construct, Cached("ag_shells", b =>
            {
                for (int k = 0; k < 3; k++) b.Ring(c, shells[k].Item2, normals[k], ShellC, 0.022f, 0.25f, 0.8f, 64);
            }), NewMat());
            _orbits = new Transform[3];
            var electron = Cached("ag_electron", b => b.Orb(Vector3.zero, 0.06f, ElectronC, 0.6f));
            var orbitMat = NewMat();
            for (int k = 0; k < 3; k++)
            {
                _orbits[k] = Pivot($"Orbit{k}", c, Quaternion.FromToRotation(Vector3.up, normals[k]));
                float a = k * 2.1f + 0.6f;
                Part("Electron", _orbits[k], electron, orbitMat,
                     new Vector3(shells[k].Item2 * Mathf.Cos(a), 0f, shells[k].Item2 * Mathf.Sin(a)));
            }
            Part("Inflow", _construct, Cached("ag_inflow", b =>
            {
                foreach (var (x, col, s) in new[] { (-0.9f, ProtonC, 1f), (0.9f, ElectronC, -1f) })
                {
                    var p0 = V(x, 0f, 0.05f);
                    var mid = V(x * 0.55f, 0.18f * s, 0.75f);
                    b.Path(EnergyMeshBuilder.Bezier(p0, mid, c), 0.035f, col, 0.1f, 0.5f, 0.2f, 0.8f, flowSpeed: 1f, flowWaves: 3f);
                    var pts = EnergyMeshBuilder.Bezier(p0, mid, c, 9);
                    foreach (int k in new[] { 2, 4, 6 }) b.Orb(pts[k], 0.04f, col, 0.4f, 1.8f, 0.85f);
                }
            }), NewMat());
        }

        // ── 7. Isotopic Manipulator: a nucleus breathing in a green cage, neutrons sliding along its rails ──
        private void BuildIsotopic()
        {
            var c = V(0f, 0f, 0.52f);
            Part("Nucleus", _construct, Cached("iso_nucleus", b =>
                Cluster(b, c, 9, 0.1f, new[] { NucleusGreen, NeutronC, ProtonC }, 0.065f, 0.3f, 9)),
                NewMat(breathe: 0.25f, breatheFreq: 0.35f));
            _spinA = Pivot("Cage", c);
            _spinASpeed = 0.3f;
            Part("Cage", _spinA, Cached("iso_cage", b =>
            {
                foreach (var n in new[] { V(0f, 0f, 1f), V(1f, 0f, 0.3f), V(-0.5f, 0.86f, 0.3f) })
                    b.Ring(Vector3.zero, 0.34f, n, Uranium, 0.02f, 0.2f, 0.55f, 56, wobble: 0.04f);
            }), NewMat());
            Part("Rails", _construct, Cached("iso_rails", b =>
            {
                for (int k = 0; k < 6; k++)
                {
                    float ang = k * Mathf.PI / 3f + 0.3f;
                    float el = 0.5f * Mathf.Sin(k * 1.7f);
                    var dir = V(Mathf.Cos(ang) * Mathf.Cos(el), Mathf.Sin(ang) * Mathf.Cos(el), Mathf.Sin(el));
                    var p0 = c + dir * 0.16f;
                    var p1 = c + dir * 0.46f;
                    // a neutron sliding in on half the rails and out on the others: flow pulses in opposite directions
                    b.Path(new[] { p0, Vector3.Lerp(p0, p1, 0.5f), p1 }, 0.012f, Uranium, 0.1f, 0.1f, 0.5f, 0.15f, taper: false);
                    b.Path(new[] { p0, Vector3.Lerp(p0, p1, 0.5f), p1 }, 0.032f, NeutronC, 0.45f, 0.45f, 0.9f, 0.9f, taper: false,
                           flowSpeed: k % 2 == 0 ? 0.35f : -0.35f, flowWaves: 0.6f, flowPhase: k * 0.17f, brightness: 0.45f);
                }
            }), NewMat());
        }

        // ── 8. Fusion Reactor: a star in a magnetic bottle ──
        private void BuildFusion()
        {
            var c = V(0f, 0f, 0.42f);
            Part("Plasma", _construct, Cached("fus_plasma", b =>
            {
                for (int k = 0; k < 5; k++)
                    b.Ring(c, 0.26f + 0.012f * k, Vector3.up, Plasma, 0.05f, 0.2f + 0.12f * k, 0.55f, 64,
                           wobble: 0.03f * (k % 2), flowSpeed: 1.2f + 0.2f * k, flowWaves: 3f);
            }), NewMat(spin: 2f));
            Part("Coils", _construct, Cached("fus_coils", b =>
            {
                for (int k = 0; k < 8; k++)
                {
                    float ang = k * Mathf.PI / 4f;
                    var tang = new Vector3(-Mathf.Sin(ang), 0f, Mathf.Cos(ang));
                    b.Ring(c + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * 0.27f, 0.11f, tang, CoilBlue, 0.02f, 0.2f, 0.75f, 32);
                }
            }), NewMat());
            _star = Part("Star", _construct, Cached("fus_star", b => b.Card(Vector3.zero, 0.6f, EnergyMeshBuilder.Heat(GammaC, 0.4f), 0.45f)),
                         NewMat(breathe: 0.12f, breatheFreq: 1.3f), c);
            _nucA = Part("NucleusA", _construct, Cached("fus_nuc_a", b => b.Orb(Vector3.zero, 0.07f, GammaC, 0.7f, 2f)), NewMat(), c);
            _nucB = Part("NucleusB", _construct, Cached("fus_nuc_b", b => b.Orb(Vector3.zero, 0.07f, ProtonC, 0.6f, 2f)), NewMat(), c);
        }

        /// <summary>Height of one stacked layer per cell of footprint (Physics lattice L3).</summary>
        public const float LayerRise = 0.4f;

        /// <summary>How far one layer of a <paramref name="fw"/> x <paramref name="fh"/> stack rises, in cells.</summary>
        public static float Rise(int fw, int fh) => LayerRise * Mathf.Max(1, Mathf.Max(fw, fh));

        private int       _stackHeight = 1;
        private Transform _layers;

        public int StackHeight => _stackHeight;

        /// <summary>
        /// Physics lattice L3/L4: a stack of <paramref name="height"/> lifts the live construct to the top layer and fills
        /// the layers under it with still copies of its glowing parts (not the moving nuclei or the flying particle).
        /// </summary>
        public void SetStackHeight(int height)
        {
            height = Mathf.Max(1, height);
            if (height == _stackHeight || _construct == null) return;
            _stackHeight = height;
            if (_layers != null)
            {
                if (Application.isPlaying) Destroy(_layers.gameObject); else DestroyImmediate(_layers.gameObject);
            }
            _layers = null;
            float rise = Rise(_fw, _fh);
            _construct.localPosition = Vector3.up * (rise * (height - 1));
            if (height <= 1) return;

            var go = new GameObject("Layers");
            go.transform.SetParent(transform, worldPositionStays: false);
            go.transform.localRotation = _construct.localRotation;
            _layers = go.transform;
            var moving = new HashSet<Transform> { _star, _nucA, _nucB, _flyer };
            var toConstruct = _construct.worldToLocalMatrix;
            foreach (var mf in _construct.GetComponentsInChildren<MeshFilter>())
            {
                if (mf.sharedMesh == null || Moving(mf.transform, moving)) continue;
                var mr = mf.GetComponent<MeshRenderer>();
                if (mr == null || mr.sharedMaterial == null) continue;
                var m = toConstruct * mf.transform.localToWorldMatrix;
                for (int i = 0; i < height - 1; i++)
                {
                    var t = StructureParts.AddMesh($"{mf.name}{i}", _layers, mf.sharedMesh, mr.sharedMaterial,
                                                   (Vector3)m.GetColumn(3) + Vector3.up * (rise * i));
                    t.localRotation = m.rotation;
                    t.localScale    = m.lossyScale;
                }
            }
        }

        private bool Moving(Transform t, HashSet<Transform> moving)
        {
            for (var c = t; c != null && c != _construct; c = c.parent)
                if (moving.Contains(c)) return true;
            return false;
        }

        // ── 9. Spallation Chamber: a neutron beam chips a proton off a heavy nucleus ──
        private void BuildSpallation()
        {
            var c = V(0.05f, 0f, 0.5f);
            Part("Nucleus", _construct, Cached("spal_nucleus", b =>
                Cluster(b, c, 16, 0.12f, new[] { Heavy, NeutronC, ProtonC }, 0.06f, 0.2f, 16)),
                NewMat(jitter: 0.006f, jitterFreq: 22f));
            Part("Beam", _construct, Cached("spal_beam", b =>
            {
                b.Ring(c, 0.27f, Vector3.right, Heavy, 0.02f, 0.1f, 0.5f, 48);
                b.Ring(c, 0.32f, Vector3.right, Heavy, 0.015f, 0.1f, 0.3f, 48);
                var src = V(-0.45f, 0f, 0.5f);
                var hit = c - V(0.12f, 0f, 0f);
                b.Path(new[] { src, Vector3.Lerp(src, hit, 0.5f), hit }, 0.025f, Spark, 0.3f, 0.7f, 0.4f, 0.95f, taper: false);
                b.Path(new[] { src, Vector3.Lerp(src, hit, 0.5f), hit }, 0.06f, NeutronC, 0.6f, 0.6f, 0.9f, 0.9f, taper: false,
                       flowSpeed: 2.5f, flowWaves: 2.5f, brightness: 0.8f);   // neutrons streaming in
            }), NewMat());
            Part("Impact", _construct, Cached("spal_impact", b =>
            {
                var hit = c - V(0.12f, 0f, 0f);
                for (int k = 0; k < 7; k++)
                {
                    float ang = AtomStructure.Hash01(k * 13 + 2) * 2f * Mathf.PI;
                    var tip = hit + V(-Mathf.Abs(Mathf.Cos(ang)) * 0.12f, Mathf.Sin(ang) * 0.1f, Mathf.Sin(ang * 1.3f) * 0.1f);
                    b.Path(new[] { hit, tip }, 0.018f, GammaC, 0.8f, 0.4f, 1f, 0.1f, taper: false);
                }
            }), NewMat(intensity: 2.2f, flicker: 0.4f, flickerOpen: 0.45f));
            _flyFrom = c + V(0.12f, 0f, 0f);
            _flyVia = c + V(0.28f, 0f, 0.02f);
            _flyTo = c + V(0.42f, 0.05f, 0.18f);
            _flyer = Part("Proton", _construct, Cached("spal_proton", b => b.Orb(Vector3.zero, 0.07f, ProtonC, 0.5f)), NewMat(), _flyFrom);
        }

        // ── 10. Decay Chamber: a field dome holding an unstable nucleus; decays curl away as bubble-chamber tracks ──
        private void BuildDecay()
        {
            var c = V(0f, 0f, 0.45f);
            Part("Dome", _construct, Cached("decay_dome", b =>
            {
                for (int k = 0; k < 10; k++)
                {
                    float ang = k * Mathf.PI / 5f;
                    var pts = new List<Vector3>(25);
                    for (int j = 0; j <= 24; j++)
                    {
                        float t = Mathf.PI / 2f * (1f - j / 24f);
                        pts.Add(V(0.85f * Mathf.Cos(ang) * Mathf.Sin(t), 0.85f * Mathf.Sin(ang) * Mathf.Sin(t), 0.02f + 0.9f * Mathf.Cos(t)));
                    }
                    b.Path(pts, 0.012f, DecayC, 0.1f, 0.1f, 0.22f, 0.06f, taper: false);
                }
                foreach (var (z, r) in new[] { (0.02f, 0.85f), (0.33f, 0.79f), (0.6f, 0.6f), (0.8f, 0.36f) })
                    b.Ring(V(0f, 0f, z), r, Vector3.up, DecayC, 0.012f, 0.1f, 0.18f, 64);
            }), NewMat());
            Part("Nucleus", _construct, Cached("decay_nucleus", b =>
                Cluster(b, c, 12, 0.11f, new[] { Uranium, NeutronC, ProtonC }, 0.06f, 0.3f, 12)),
                NewMat(jitter: 0.005f, jitterFreq: 25f));
            _spinA = Pivot("Tracks", c);
            _flashMat = NewMat(intensity: 0.6f);
            Part("Tracks", _spinA, Cached("decay_tracks", b =>
            {
                for (int k = 0; k < 3; k++)
                {
                    float ang = k * 2f * Mathf.PI / 3f + 0.4f;
                    var pts = new List<Vector3>(60);
                    for (int j = 0; j < 60; j++)
                    {
                        float s = j / 59f;
                        float rad = 0.12f + 0.5f * s;
                        float curl = ang + s * 1.4f + Mathf.Pow(s, 3f) * 9f * (k % 2 == 1 ? 1f : -1f);
                        float rr = rad * (1f - 0.55f * Mathf.Pow(s, 2.5f));
                        pts.Add(V(rr * Mathf.Cos(curl), rr * Mathf.Sin(curl), -0.25f * s));
                    }
                    b.Path(pts, 0.022f, ElectronC, 0.6f, 0.2f, 0.95f, 0.4f, taper: false);
                }
                for (int k = 0; k < 2; k++)
                {
                    float ang = k * Mathf.PI + 1.2f;
                    var tip = V(0.32f * Mathf.Cos(ang), 0.32f * Mathf.Sin(ang), -0.1f);
                    b.Path(new[] { Vector3.zero, tip }, 0.05f, DecayC, 0.5f, 0.3f, 0.95f, 0.5f, taper: false);
                    b.Orb(tip, 0.06f, DecayC, 0.5f);
                }
                var gamma = new List<Vector3>(41);
                for (int j = 0; j <= 40; j++) gamma.Add(V(0.04f * Mathf.Sin(j * 0.9f), 0f, 0.12f + 0.6f * j / 40f));
                b.Path(gamma, 0.02f, GammaC, 0.7f, 0.3f, 0.95f, 0.1f, taper: false);
            }), _flashMat);
            _nextDecay = Time.time + Random.Range(0.6f, 2f);
        }

        // ── 11. Fission Reactor: neutrons branch outward from a uranium core over a pool of Cherenkov blue ──
        private void BuildFission()
        {
            var c = V(0f, 0f, 0.5f);
            Part("Vessel", _construct, Cached("fis_vessel", b =>
            {
                b.GroundGlow(V(0f, 0f, 0.01f), 0.95f, EnergyMeshBuilder.Heat(Cherenkov, 0.25f), 0.6f);
                foreach (float z in new[] { 0.1f, 0.45f, 0.8f })
                    b.Ring(V(0f, 0f, z), 0.36f, Vector3.up, Cherenkov, 0.018f, 0.2f, 0.45f, 56);
            }), NewMat(breathe: 0.15f, breatheFreq: 0.5f));
            Part("Core", _construct, Cached("fis_core", b => Cluster(b, c, 10, 0.1f, new[] { Uranium, NeutronC }, 0.065f, 0.35f, 10)),
                 NewMat(jitter: 0.003f, jitterFreq: 20f, breathe: 0.1f));
            _spinA = Pivot("Chain", c);
            _spinASpeed = 0.2f;
            Part("Chain", _spinA, Cached("fis_chain", b =>
            {
                int seed = 300;
                void Branch(Vector3 p, Vector3 dir, int depth)
                {
                    if (depth == 0) return;
                    float len = 0.17f * Mathf.Pow(0.85f, 3 - depth);
                    var q = p + dir.normalized * len;
                    b.Path(Jagged(p, q, 5, 0.015f, seed += 7), 0.018f, Spark, 0.5f, 0.2f, 0.9f, 0.6f, taper: false,
                           flowSpeed: 1.2f, flowWaves: 1f, flowPhase: -0.3f * (3 - depth));
                    b.Orb(q, 0.03f, NeutronC, 0.6f, 2.2f, 0.9f);
                    b.Card(q, 0.1f, EnergyMeshBuilder.Heat(GammaC, 0.6f), 0.6f);
                    foreach (float sgn in new[] { -1f, 1f })
                    {
                        float a = 0.55f * sgn;
                        var rot = new Vector3(dir.x * Mathf.Cos(a) - dir.z * Mathf.Sin(a),
                                              dir.y + (AtomStructure.Hash01(seed += 3) - 0.5f) * 0.5f,
                                              dir.x * Mathf.Sin(a) + dir.z * Mathf.Cos(a));
                        Branch(q, rot, depth - 1);
                    }
                }
                for (int k = 0; k < 3; k++)
                {
                    float ang = k * 2f * Mathf.PI / 3f + 0.2f;
                    var dir = new Vector3(Mathf.Cos(ang), (AtomStructure.Hash01(k * 5 + 1) - 0.4f) * 0.5f, Mathf.Sin(ang));
                    Branch(dir.normalized * 0.12f, dir, 3);
                }
            }), NewMat());
        }

        // ── Per frame ──────────────────────────────────────────────────────────

        void Update()
        {
            float dt = Time.deltaTime;
            PollEntity();
            _pulse = Mathf.Max(0f, _pulse - dt * 1.8f);
            float idle = _working ? 1f : 0.75f;

            if (_spinA != null && _spinASpeed != 0f) _spinA.Rotate(Vector3.up, _spinASpeed * idle * Mathf.Rad2Deg * dt, Space.Self);
            if (_spinB != null && _spinBSpeed != 0f) _spinB.Rotate(Vector3.up, _spinBSpeed * idle * Mathf.Rad2Deg * dt, Space.Self);

            switch (_kind)
            {
                case BuildingStructureKind.StrongForceCombiner when _spinA != null:
                    // spins up and pulls tighter as the nucleon forms
                    _spinA.Rotate(Vector3.up, (0.6f + 2.5f * _progress) * Mathf.Rad2Deg * dt, Space.Self);
                    _spinA.localScale = Vector3.one * (1f - 0.25f * _progress);
                    break;
                case BuildingStructureKind.DeuteriumExtractor when _orbits != null:
                case BuildingStructureKind.AtomGenerator when _orbits != null:
                    for (int k = 0; k < _orbits.Length; k++)
                        _orbits[k].Rotate(Vector3.up, (1.4f + 0.3f * k) * Mathf.Rad2Deg * dt, Space.Self);
                    break;
                case BuildingStructureKind.PowerRelay when _rings != null:
                    for (int k = 0; k < _rings.Length; k++)
                    {
                        float p = Mathf.Repeat(Time.time / 3f + k / 3f, 1f);
                        _rings[k].localScale = Vector3.one * Mathf.Lerp(0.3f, 0.85f, p);
                        _ringMats[k].SetFloat("_Intensity", 1.2f * (1f - p) * Mathf.Clamp01(p * 6f));
                    }
                    break;
                case BuildingStructureKind.FusionReactor when _nucA != null:
                {
                    float sep = Mathf.Lerp(0.12f, 0.02f, _progress);
                    var c = V(0f, 0f, 0.42f);
                    float a = Time.time * 1.7f;
                    var off = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * sep;
                    _nucA.localPosition = c + off;
                    _nucB.localPosition = c - off;
                    _star.localScale = Vector3.one * (0.8f + 0.5f * _progress + 0.6f * _pulse);
                    break;
                }
                case BuildingStructureKind.SpallationChamber when _flyer != null:
                {
                    float t = _progress;
                    var p = (1 - t) * (1 - t) * _flyFrom + 2 * (1 - t) * t * _flyVia + t * t * _flyTo;
                    _flyer.localPosition = p;
                    _flyer.localScale = Vector3.one * Mathf.Lerp(0.6f, 1f, t);
                    break;
                }
                case BuildingStructureKind.RadioactiveContainment when _flashMat != null:
                    if (Time.time >= _nextDecay) Decay();
                    _flash = Mathf.Max(0f, _flash - dt * 1.4f);
                    _flashMat.SetFloat("_Intensity", 0.35f + 2.2f * _flash);
                    break;
            }

            if (_pulse > 0f || _pulseWasOn)
            {
                foreach (var m in _mats) if (m != null) m.SetFloat("_Pulse", _pulse * 1.2f);
                _pulseWasOn = _pulse > 0f;
            }
        }

        private bool _pulseWasOn;
        private Material _sigilMat;

        private void Decay()
        {
            _flash = 1f;
            if (_spinA != null) _spinA.localRotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
            _nextDecay = Time.time + Random.Range(0.8f, 2.5f);
        }

        private void Flare()
        {
            _pulse = 1f;
            if (_kind == BuildingStructureKind.RadioactiveContainment) Decay();
        }

        private float _previewProgress = -1f;

        /// <summary>Preview without ECS (icons, dev scenes): set craft progress 0..1 and optionally flare.</summary>
        public void SetPreviewState(float progress, bool flare = false)
        {
            _previewProgress = Mathf.Clamp01(progress);
            if (flare) Flare();
        }

        private void PollEntity()
        {
            if (_previewProgress >= 0f) { _progress = _previewProgress; _working = true; return; }
            if (!_hasEntity || !_world.IsCreated) { _progress = Mathf.Repeat(Time.time / 4f, 1f); return; }
            var em = _world.EntityManager;
            if (!em.Exists(_entity)) return;
            if (em.HasComponent<BuildingStack>(_entity)) SetStackHeight(em.GetComponentData<BuildingStack>(_entity).Height);

            if (em.HasComponent<CollectorData>(_entity))
            {
                var col = em.GetComponentData<CollectorData>(_entity);
                if (_lastTimer >= 0f && col.Timer < _lastTimer - 0.0001f) Flare();
                _lastTimer = col.Timer;
                _progress = Mathf.Clamp01(col.Timer * col.OutputRate);
                _working = col.OutputRate > 0f;
                return;
            }
            if (!em.HasComponent<RecipeProcessData>(_entity)) return;   // generator, relay: time-driven
            var rp = em.GetComponentData<RecipeProcessData>(_entity);
            if (rp.RecipeID < 0) { _working = false; return; }
            if (_lastProgress >= 0f && rp.Progress < _lastProgress - 0.0001f) Flare();
            _working = rp.Progress != _lastProgress;
            _lastProgress = rp.Progress;
            _progress = Mathf.Clamp01(rp.CraftTime > 0f ? rp.Progress / rp.CraftTime : rp.Progress);
        }

        void OnDestroy() => _parts.Dispose();
    }
}
