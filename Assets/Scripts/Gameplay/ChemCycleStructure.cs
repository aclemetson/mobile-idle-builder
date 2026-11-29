using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Placeholder structures for the Chemistry cycle buildings (docs/agents/tasks/feature-chem-cycles.md): each shows
    /// its process in the house language (rounded bodies, slow living motion, a flare on each craft) from the shared
    /// builders and the registered <c>MobileIdleBuilder/CollectorStructure</c> shader, so no new shader is needed.
    /// <list type="bullet">
    /// <item><b>Storage</b> (2x2): a wide holding tank with a slowly turning status ring, green while its loop runs a
    /// complete cycle, amber otherwise (<see cref="StorageStatus"/>).</item>
    /// <item><b>Combustor</b>: a squat iron burner with a flickering flame that flares on each burn.</item>
    /// <item><b>Electrolyzer</b>: a pale cell with two electrodes; bubbles rise while it works.</item>
    /// <item><b>Sabatier Reactor</b>: a copper drum wrapped in a catalyst coil that spins up on each craft.</item>
    /// <item><b>Photobioreactor</b>: three green glass algae tubes that brighten with the craft.</item>
    /// </list>
    /// Selected by <see cref="BuildingStructureKind"/>; production ticks are a DROP in <see cref="RecipeProcessData.Progress"/>.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class ChemCycleStructure : MonoBehaviour
    {
        private static readonly int PulseAmpId  = Shader.PropertyToID("_PulseAmp");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int TipColorId  = Shader.PropertyToID("_TipColor");

        public static readonly Color StorageBody      = new Color(0.36f, 0.48f, 0.58f);
        public static readonly Color CombustorBody    = new Color(0.30f, 0.30f, 0.33f);
        public static readonly Color ElectrolyzerBody = new Color(0.78f, 0.86f, 0.92f);
        public static readonly Color SabatierBody     = new Color(0.72f, 0.45f, 0.28f);
        public static readonly Color PhotoBody        = new Color(0.22f, 0.40f, 0.30f);

        private static readonly Color RingRunning = new Color(0.35f, 1.0f, 0.55f);
        private static readonly Color RingIdle    = new Color(1.0f, 0.70f, 0.25f);
        private static readonly Color Flame       = new Color(1.0f, 0.55f, 0.15f);
        private static readonly Color Bubble      = new Color(0.85f, 0.95f, 1.0f);
        private static readonly Color Algae       = new Color(0.35f, 0.95f, 0.45f);

        /// <summary>Body colour per kind (BuildingVisualizer uses it as the tint base).</summary>
        public static Color BodyColor(BuildingStructureKind kind) => kind switch
        {
            BuildingStructureKind.Storage         => StorageBody,
            BuildingStructureKind.Combustor       => CombustorBody,
            BuildingStructureKind.Electrolyzer    => ElectrolyzerBody,
            BuildingStructureKind.SabatierReactor => SabatierBody,
            BuildingStructureKind.Photobioreactor => PhotoBody,
            _                                     => Color.white,
        };

        public static bool Handles(BuildingStructureKind kind) =>
            kind == BuildingStructureKind.Storage || kind == BuildingStructureKind.Combustor ||
            kind == BuildingStructureKind.Electrolyzer || kind == BuildingStructureKind.SabatierReactor ||
            kind == BuildingStructureKind.Photobioreactor;

        private readonly StructureParts _parts = new();
        private BuildingStructureKind _kind;
        private Material  _bodyMat;
        private Material  _accentMat;
        private Transform _accent;      // flame, ring, coil or tube group
        private Transform[] _bubbles;
        private Vector3   _accentScale;

        private World  _world;
        private Entity _entity;
        private bool   _hasEntity;
        private float  _lastProgress = -1f;
        private float  _progress;
        private float  _pulseElapsed = Mathf.Infinity;
        private bool   _running;

        public void Initialize(Entity entity, BuildingStructureKind kind, int fw, int fh)
        {
            _entity    = entity;
            _kind      = kind;
            _world     = World.DefaultGameObjectInjectionWorld;
            _hasEntity = _world != null && _world.IsCreated;

            switch (kind)
            {
                case BuildingStructureKind.Storage:         BuildStorage(fw, fh); break;
                case BuildingStructureKind.Combustor:       BuildCombustor();     break;
                case BuildingStructureKind.Electrolyzer:    BuildElectrolyzer();  break;
                case BuildingStructureKind.SabatierReactor: BuildSabatier();      break;
                case BuildingStructureKind.Photobioreactor: BuildPhoto();         break;
            }
        }

        // ── Builders ──────────────────────────────────────────────────────────

        private void Body(float halfWidth, float halfDepth, float height, float roundness, Color color, Color tip)
        {
            var mesh = _parts.Own(RoundedBoxMeshBuilder.Build(28, 12, new RoundedBoxMeshBuilder.RoundedBoxProfile
            {
                HalfWidth = halfWidth, HalfDepth = halfDepth, Height = height, Roundness = roundness,
            }));
            GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = GetComponent<MeshRenderer>();
            StructureParts.Plain(renderer);
            var shader = Shader.Find("MobileIdleBuilder/CollectorStructure");
            if (shader == null) return;   // keeps the placeholder material
            _bodyMat = _parts.Own(new Material(shader));
            _bodyMat.SetColor(BaseColorId, color);
            _bodyMat.SetColor(TipColorId, tip);
            _bodyMat.SetFloat(PulseAmpId, 0f);
            renderer.material = _bodyMat;
        }

        private void BuildStorage(int fw, int fh)
        {
            float hw = 0.42f * Mathf.Max(1, fw), hd = 0.42f * Mathf.Max(1, fh);
            Body(hw, hd, 0.62f, 0.55f, StorageBody, new Color(0.6f, 0.8f, 1f));
            // A domed lid and a status ring around the tank's shoulder.
            _accentMat = _parts.Shaded(RingIdle, Color.white, 0.5f);
            var ringMesh = _parts.Own(TorusMeshBuilder.Build(40, 10, new TorusMeshBuilder.TorusProfile
            {
                MajorRadius = Mathf.Min(hw, hd) * 0.92f, MinorRadius = 0.045f,
            }));
            _accent = StructureParts.AddMesh("StatusRing", transform, ringMesh, _accentMat, new Vector3(0f, 0.5f, 0f));
            var lidMat = _parts.Shaded(StorageBody * 1.15f, Color.white, 0.4f);
            StructureParts.AddPrimitive(PrimitiveType.Sphere, "Lid", transform, lidMat,
                new Vector3(0f, 0.6f, 0f), new Vector3(hw * 0.9f, 0.18f, hd * 0.9f));
        }

        private void BuildCombustor()
        {
            Body(0.40f, 0.40f, 0.42f, 0.5f, CombustorBody, Flame);
            _accentMat = _parts.Shaded(Flame, new Color(1f, 0.95f, 0.6f), 0.9f);
            _accent = StructureParts.AddPrimitive(PrimitiveType.Sphere, "Flame", transform, _accentMat,
                new Vector3(0f, 0.55f, 0f), new Vector3(0.24f, 0.36f, 0.24f));
            _accentScale = _accent.localScale;
        }

        private void BuildElectrolyzer()
        {
            Body(0.40f, 0.34f, 0.46f, 0.4f, ElectrolyzerBody, new Color(0.5f, 0.8f, 1f));
            var anode   = _parts.Shaded(new Color(0.85f, 0.25f, 0.2f), Color.white, 0.4f);
            var cathode = _parts.Shaded(new Color(0.15f, 0.15f, 0.2f), Color.white, 0.4f);
            StructureParts.AddPrimitive(PrimitiveType.Cylinder, "Anode", transform, anode,
                new Vector3(-0.16f, 0.62f, 0f), new Vector3(0.07f, 0.16f, 0.07f));
            StructureParts.AddPrimitive(PrimitiveType.Cylinder, "Cathode", transform, cathode,
                new Vector3(0.16f, 0.62f, 0f), new Vector3(0.07f, 0.16f, 0.07f));
            _accentMat = _parts.Shaded(Bubble, Color.white, 0.6f);
            _bubbles = new Transform[4];
            for (int i = 0; i < _bubbles.Length; i++)
                _bubbles[i] = StructureParts.AddPrimitive(PrimitiveType.Sphere, "Bubble" + i, transform, _accentMat,
                    new Vector3(i < 2 ? -0.16f : 0.16f, 0.5f, 0f), Vector3.one * 0.06f);
        }

        private void BuildSabatier()
        {
            Body(0.30f, 0.30f, 0.70f, 0.75f, SabatierBody, new Color(1f, 0.8f, 0.5f));
            _accentMat = _parts.Shaded(new Color(0.75f, 0.75f, 0.8f), Color.white, 0.5f);
            var coil = _parts.Own(TorusMeshBuilder.Build(36, 8, new TorusMeshBuilder.TorusProfile
            {
                MajorRadius = 0.34f, MinorRadius = 0.035f,
            }));
            _accent = new GameObject("Coil").transform;
            _accent.SetParent(transform, worldPositionStays: false);
            for (int i = 0; i < 3; i++)
                StructureParts.AddMesh("CoilTurn" + i, _accent, coil, _accentMat, new Vector3(0f, 0.18f + 0.16f * i, 0f));
        }

        private void BuildPhoto()
        {
            Body(0.42f, 0.42f, 0.16f, 0.3f, PhotoBody, Algae);
            _accentMat = _parts.Shaded(Algae * 0.7f, new Color(0.8f, 1f, 0.8f), 0.6f);
            _accent = new GameObject("Tubes").transform;
            _accent.SetParent(transform, worldPositionStays: false);
            for (int i = 0; i < 3; i++)
            {
                float x = (i - 1) * 0.24f;
                StructureParts.AddPrimitive(PrimitiveType.Cylinder, "Tube" + i, _accent, _accentMat,
                    new Vector3(x, 0.45f, 0f), new Vector3(0.13f, 0.30f, 0.13f));
            }
        }

        // ── Motion ────────────────────────────────────────────────────────────

        void Update()
        {
            PollEntity();
            float dt = Time.deltaTime, t = Time.time;

            float pulse = 0f;
            if (!float.IsInfinity(_pulseElapsed))
            {
                _pulseElapsed += dt;
                pulse = WireBounce.Amplitude(_pulseElapsed, 0.6f, 3.5f);
                if (pulse <= 0.001f) { pulse = 0f; _pulseElapsed = Mathf.Infinity; }
            }
            if (_bodyMat != null) _bodyMat.SetFloat(PulseAmpId, pulse);

            switch (_kind)
            {
                case BuildingStructureKind.Storage:
                    if (_accent != null) _accent.localRotation = Quaternion.Euler(0f, t * 20f, 0f);
                    if (_accentMat != null) _accentMat.SetColor(BaseColorId, _running ? RingRunning : RingIdle);
                    break;
                case BuildingStructureKind.Combustor:
                    if (_accent != null)
                    {
                        float flicker = 1f + 0.12f * Mathf.Sin(t * 11f) + 0.08f * Mathf.Sin(t * 17.3f) + pulse;
                        _accent.localScale = new Vector3(_accentScale.x * (0.9f + 0.1f * flicker), _accentScale.y * flicker, _accentScale.z * (0.9f + 0.1f * flicker));
                    }
                    break;
                case BuildingStructureKind.Electrolyzer:
                    if (_bubbles != null)
                        for (int i = 0; i < _bubbles.Length; i++)
                        {
                            float f = Mathf.Repeat(t * (_progress > 0f ? 0.8f : 0.15f) + i * 0.27f, 1f);
                            var p = _bubbles[i].localPosition;
                            _bubbles[i].localPosition = new Vector3(p.x, 0.5f + 0.35f * f, 0.05f * Mathf.Sin(t * 3f + i));
                            _bubbles[i].localScale = Vector3.one * 0.06f * (1f - f * 0.5f);
                        }
                    break;
                case BuildingStructureKind.SabatierReactor:
                    if (_accent != null) _accent.localRotation = Quaternion.Euler(0f, t * (30f + 240f * pulse), 0f);
                    break;
                case BuildingStructureKind.Photobioreactor:
                    if (_accentMat != null)
                        _accentMat.SetColor(BaseColorId, Algae * (0.55f + 0.45f * Mathf.Clamp01(_progress) + pulse));
                    break;
            }
        }

        private void PollEntity()
        {
            if (!_hasEntity || !_world.IsCreated) return;
            var em = _world.EntityManager;
            if (!em.Exists(_entity)) return;

            if (em.HasComponent<StorageStatus>(_entity))
            {
                var st = em.GetComponentData<StorageStatus>(_entity);
                _running = st.Closed != 0 && st.Cycle > 0 && st.OverList == 0;
            }
            if (!em.HasComponent<RecipeProcessData>(_entity)) return;
            var rp = em.GetComponentData<RecipeProcessData>(_entity);
            if (rp.RecipeID < 0) return;
            float progress = rp.CraftTime > 0f ? rp.Progress / rp.CraftTime : rp.Progress;
            if (_lastProgress >= 0f && rp.Progress < _lastProgress - 0.0001f) _pulseElapsed = 0f;
            _lastProgress = rp.Progress;
            _progress = progress;
        }

        void OnDestroy() => _parts.Dispose();
    }
}
