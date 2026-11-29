using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Chemistry's Calorimeter (2x2 placed entropy sink), concept B "furnace stack" (2026-11-29,
    /// scripts/calorimeter_concepts/mockup_calorimeter.py). Chemistry is macroscopic, so the building is a machine:
    /// a riveted iron firebox on a brick course, a grated mouth of glowing coals facing the camera, a side pressure
    /// gauge and a tall chimney with brass bands. The heat it releases is drawn in the field-skin language: a
    /// <see cref="FieldEnergyMeshBuilder.BuildChimneyVortex"/> plume on the <c>FieldEnergy</c> shader (Vortex style)
    /// spinning out of the chimney.
    ///
    /// Reacts to what it burns through <see cref="SinkActivity"/>: the burn rate sets a smoothed heat level (vortex
    /// speed and brightness, coal glow, gauge needle) and each burn fires a flare (vortex pop, body pulse).
    /// Concepts A (bomb calorimeter), C (steam engine) and D (dial drum) are kept as future unlockable skins.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class CalorimeterStructure : MonoBehaviour
    {
        private static readonly int PulseAmpId  = Shader.PropertyToID("_PulseAmp");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int TipColorId  = Shader.PropertyToID("_TipColor");
        private static readonly int TipGlowId   = Shader.PropertyToID("_TipGlow");
        private static readonly int StyleId     = Shader.PropertyToID("_Style");
        private static readonly int FlowTimeId  = Shader.PropertyToID("_FlowTime");
        private static readonly int PulseId     = Shader.PropertyToID("_Pulse");
        private static readonly int PulseAgeId  = Shader.PropertyToID("_PulseAge");
        private static readonly int EmissionId  = Shader.PropertyToID("_Emission");

        public static readonly Color BodyIron = new Color(0.29f, 0.31f, 0.35f);
        private static readonly Color Brick   = new Color(0.55f, 0.29f, 0.21f);
        private static readonly Color DarkIron = new Color(0.16f, 0.17f, 0.20f);
        private static readonly Color Brass   = new Color(0.78f, 0.63f, 0.29f);
        private static readonly Color Coals   = new Color(1.0f, 0.42f, 0.12f);
        private static readonly Color Heat    = new Color(1.0f, 0.54f, 0.24f);   // field-skin heat colour

        // Layout (host-local, one unit = one cell; the host sits at the 2x2 footprint centre on the ground).
        private const float BodyHalfW = 0.66f, BodyHalfD = 0.58f, BodyH = 0.62f;
        private static readonly Vector3 ChimneyBase = new Vector3(0.15f, 0f, 0.22f);
        private const float ChimneyTop = 1.48f;

        // How fast the heat level follows the burn rate, and the burn rate (items/s) that reads as "hot".
        private const float HeatFollow = 1.5f;
        private const float HotRate    = 4f;
        private const float MinFlareGap = 0.35f;

        private readonly StructureParts _parts = new();
        private Material _bodyMat;
        private Material _coalMat;
        private Material _vortexMat;
        private Transform _needle;

        private World  _world;
        private Entity _entity;
        private bool   _hasEntity;
        private int    _lastBurned = -1;
        private float  _rate;          // smoothed items/s
        private float  _heat;          // 0..1
        private float  _flowTime;
        private float  _pulseElapsed = Mathf.Infinity;

        /// <summary>Burn rate (items/s) to heat level 0..1; saturates smoothly.</summary>
        public static float HeatFromRate(float itemsPerSecond) =>
            itemsPerSecond <= 0f ? 0f : 1f - Mathf.Exp(-itemsPerSecond / HotRate);

        public void Initialize(Entity entity)
        {
            _entity    = entity;
            _world     = World.DefaultGameObjectInjectionWorld;
            _hasEntity = _world != null && _world.IsCreated;

            BuildBody();
            BuildChimney();
            BuildMouth();
            BuildGauge();
            BuildVortex();
        }

        // ── Builders ──────────────────────────────────────────────────────────

        private void BuildBody()
        {
            var mesh = _parts.Own(RoundedBoxMeshBuilder.Build(28, 12, new RoundedBoxMeshBuilder.RoundedBoxProfile
            {
                HalfWidth = BodyHalfW, HalfDepth = BodyHalfD, Height = BodyH, Roundness = 0.22f,
            }));
            GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = GetComponent<MeshRenderer>();
            StructureParts.Plain(renderer);
            var shader = Shader.Find("MobileIdleBuilder/CollectorStructure");
            if (shader != null)
            {
                _bodyMat = _parts.Own(new Material(shader));
                _bodyMat.SetColor(BaseColorId, BodyIron);
                // A faint warm crown, not the shader's default white-hot tip: the firebox reads as iron and the burn
                // flare (which multiplies the tip) warms it up instead of washing it white.
                _bodyMat.SetColor(TipColorId, new Color(1f, 0.55f, 0.25f));
                _bodyMat.SetFloat(TipGlowId, 0.25f);
                _bodyMat.SetFloat(PulseAmpId, 0f);
                renderer.material = _bodyMat;
            }

            // Brick course the firebox stands in.
            var brick = _parts.Shaded(Brick, new Color(0.85f, 0.55f, 0.4f), 0.3f);
            StructureParts.AddPrimitive(PrimitiveType.Cube, "BrickCourse", transform, brick,
                new Vector3(0f, 0.08f, 0f), new Vector3(1.62f, 0.16f, 1.5f));

            // A row of brass rivets along the front seam.
            var brass = _parts.Shaded(Brass, new Color(1f, 0.92f, 0.6f), 0.7f);
            for (int i = 0; i < 8; i++)
                StructureParts.AddPrimitive(PrimitiveType.Sphere, "Rivet" + i, transform, brass,
                    new Vector3(-0.56f + i * 0.16f, 0.5f, -BodyHalfD + 0.03f), Vector3.one * 0.04f);
        }

        private void BuildChimney()
        {
            var dark  = _parts.Shaded(DarkIron, new Color(0.55f, 0.55f, 0.6f), 0.5f);
            var brass = _parts.Shaded(Brass, new Color(1f, 0.92f, 0.6f), 0.7f);

            var shoulder = _parts.Own(RevolveMeshBuilder.Build(new[]
            {
                new Vector2(0.48f, 0.48f), new Vector2(0.44f, 0.58f), new Vector2(0.32f, 0.68f), new Vector2(0.2f, 0.73f),
            }, 32));
            StructureParts.AddMesh("Shoulder", transform, shoulder, dark, ChimneyBase);

            var stack = _parts.Own(RevolveMeshBuilder.Build(new[]
            {
                new Vector2(0.19f, 0.70f), new Vector2(0.17f, 0.76f), new Vector2(0.15f, ChimneyTop - 0.08f),
                new Vector2(0.19f, ChimneyTop - 0.05f), new Vector2(0.19f, ChimneyTop), new Vector2(0.13f, ChimneyTop),
            }, 32));
            StructureParts.AddMesh("Chimney", transform, stack, dark, ChimneyBase);

            foreach (float y in new[] { 0.95f, 1.2f })
            {
                float r = Mathf.Lerp(0.17f, 0.15f, Mathf.InverseLerp(0.76f, ChimneyTop - 0.08f, y));
                var ring = _parts.Own(TorusMeshBuilder.Build(32, 8, new TorusMeshBuilder.TorusProfile
                {
                    MajorRadius = r + 0.005f, MinorRadius = 0.02f,
                }));
                StructureParts.AddMesh("Band" + y, transform, ring, brass, ChimneyBase + new Vector3(0f, y, 0f));
            }
        }

        private void BuildMouth()
        {
            // Grated furnace mouth on the front (camera) face: brass frame, glowing coals, iron bars.
            var brass = _parts.Shaded(Brass, new Color(1f, 0.92f, 0.6f), 0.7f);
            var dark  = _parts.Shaded(DarkIron, new Color(0.55f, 0.55f, 0.6f), 0.4f);
            _coalMat  = _parts.Flat(Coals);
            const float x = -0.25f, y = 0.3f, z = -BodyHalfD;
            StructureParts.AddPrimitive(PrimitiveType.Cube, "MouthFrame", transform, brass,
                new Vector3(x, y, z - 0.005f), new Vector3(0.62f, 0.34f, 0.05f));
            if (_coalMat != null)
                StructureParts.AddPrimitive(PrimitiveType.Cube, "Coals", transform, _coalMat,
                    new Vector3(x, y, z - 0.035f), new Vector3(0.52f, 0.25f, 0.01f));
            for (int i = 0; i < 5; i++)
                StructureParts.AddPrimitive(PrimitiveType.Cylinder, "Bar" + i, transform, dark,
                    new Vector3(x - 0.2f + i * 0.1f, y, z - 0.05f), new Vector3(0.025f, 0.135f, 0.025f));
        }

        private void BuildGauge()
        {
            // Pressure gauge on the east face; its needle follows the heat level.
            var brass = _parts.Shaded(Brass, new Color(1f, 0.92f, 0.6f), 0.7f);
            var face  = _parts.Flat(new Color(0.93f, 0.9f, 0.82f));
            var ink   = _parts.Flat(new Color(0.12f, 0.12f, 0.14f));
            var c = new Vector3(BodyHalfW - 0.01f, 0.36f, -0.18f);
            var bezel = StructureParts.AddPrimitive(PrimitiveType.Cylinder, "GaugeBezel", transform, brass,
                c, new Vector3(0.22f, 0.02f, 0.22f));
            bezel.localRotation = Quaternion.Euler(0f, 0f, 90f);
            if (face != null)
            {
                var f = StructureParts.AddPrimitive(PrimitiveType.Cylinder, "GaugeFace", transform, face,
                    c + new Vector3(0.012f, 0f, 0f), new Vector3(0.18f, 0.02f, 0.18f));
                f.localRotation = Quaternion.Euler(0f, 0f, 90f);
            }
            var pivot = new GameObject("GaugePivot").transform;
            pivot.SetParent(transform, worldPositionStays: false);
            pivot.localPosition = c + new Vector3(0.035f, 0f, 0f);
            if (ink != null)
                StructureParts.AddPrimitive(PrimitiveType.Cube, "Needle", pivot, ink,
                    new Vector3(0f, 0.04f, 0f), new Vector3(0.008f, 0.08f, 0.012f));
            _needle = pivot;
        }

        private void BuildVortex()
        {
            var shader = Shader.Find("MobileIdleBuilder/FieldEnergy");
            if (shader == null)
            {
                GameLogger.Warning("[CalorimeterStructure] Shader 'MobileIdleBuilder/FieldEnergy' not found; no chimney plume.");
                return;
            }
            _vortexMat = _parts.Own(new Material(shader));
            _vortexMat.SetColor(BaseColorId, Heat);
            _vortexMat.SetFloat(StyleId, (float)FieldVisualStyle.Vortex);
            _vortexMat.SetFloat(FlowTimeId, 0f);
            _vortexMat.SetFloat(PulseId, 0f);
            _vortexMat.SetFloat(PulseAgeId, 10f);
            _vortexMat.SetFloat(EmissionId, 1f);
            var mesh = _parts.Own(FieldEnergyMeshBuilder.BuildChimneyVortex(0.6f, 0.45f));
            StructureParts.AddMesh("ChimneyVortex", transform, mesh, _vortexMat,
                ChimneyBase + new Vector3(0f, ChimneyTop + 0.005f, 0f));
        }

        // ── Motion ────────────────────────────────────────────────────────────

        void Update()
        {
            float dt = Time.deltaTime, t = Time.time;
            int burnedNow = PollBurned();

            float instRate = dt > 0f ? burnedNow / dt : 0f;
            _rate = Mathf.Lerp(_rate, instRate, 1f - Mathf.Exp(-HeatFollow * dt));
            _heat = HeatFromRate(_rate);

            if (burnedNow > 0 && _pulseElapsed > MinFlareGap) _pulseElapsed = 0f;
            float pulse = 0f;
            if (!float.IsInfinity(_pulseElapsed))
            {
                _pulseElapsed += dt;
                pulse = WireBounce.Amplitude(_pulseElapsed, 0.6f, 3.5f);
                if (pulse <= 0.001f && _pulseElapsed > MinFlareGap) { pulse = 0f; _pulseElapsed = Mathf.Infinity; }
            }

            if (_bodyMat != null) _bodyMat.SetFloat(PulseAmpId, pulse * 0.6f);

            if (_coalMat != null)
            {
                float flicker = 0.08f * Mathf.Sin(t * 9f) + 0.05f * Mathf.Sin(t * 15.7f);
                _coalMat.SetColor(BaseColorId, Coals * (0.55f + 0.45f * _heat + flicker + 0.5f * pulse));
            }

            if (_needle != null)
            {
                float angle = Mathf.Lerp(60f, -60f, _heat) + 2f * Mathf.Sin(t * 7f) * _heat;
                _needle.localRotation = Quaternion.Euler(angle, 0f, 0f);
            }

            if (_vortexMat != null)
            {
                _flowTime += dt * (0.5f + 1.5f * _heat + 2.5f * pulse);
                _vortexMat.SetFloat(FlowTimeId, _flowTime);
                _vortexMat.SetFloat(PulseId, pulse);
                _vortexMat.SetFloat(PulseAgeId, float.IsInfinity(_pulseElapsed) ? 10f : _pulseElapsed);
                _vortexMat.SetFloat(EmissionId, 0.7f + 1.1f * _heat);
            }
        }

        private int _previewBurned;

        /// <summary>Preview without ECS (dev scene): burn <paramref name="items"/> this frame.</summary>
        public void PreviewBurn(int items) => _previewBurned += Mathf.Max(0, items);

        // Items burned since the last frame (0 on the first read, so a loaded save doesn't flare).
        private int PollBurned()
        {
            if (_previewBurned > 0) { int n = _previewBurned; _previewBurned = 0; return n; }
            if (!_hasEntity || !_world.IsCreated) return 0;
            var em = _world.EntityManager;
            if (!em.Exists(_entity) || !em.HasComponent<SinkActivity>(_entity)) return 0;
            int burned = em.GetComponentData<SinkActivity>(_entity).Burned;
            int delta = _lastBurned < 0 ? 0 : Mathf.Max(0, burned - _lastBurned);
            _lastBurned = burned;
            return delta;
        }

        void OnDestroy() => _parts.Dispose();
    }
}
