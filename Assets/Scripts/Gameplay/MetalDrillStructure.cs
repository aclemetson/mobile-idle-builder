using Unity.Entities;
using UnityEngine;
using UnityEngine.Rendering;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The Metal Harvester as Harvester A, "screw drill" (owner pick 2026-12-07, scripts/metal_items/mockup_metallurgy.py):
    /// a yellow lattice derrick with a finned motor and gearbox, driving an auger with a carbide tip into a glowing hole
    /// in the seam, ore chunks lying round it. The hole and the chunks' crystals glow in the seam's ore colour
    /// (<see cref="MetalLook.SeamGlow"/>).
    ///
    /// Follows the harvest (<see cref="CraftWatch"/>): the auger turns while it works and bores down as the harvest
    /// fills, then lifts and the hole flares when an ore comes up. Meshes are <c>drill_*</c> in <see cref="MetalBodies"/>;
    /// structure kind <see cref="BuildingStructureKind.ScrewDrill"/>.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class MetalDrillStructure : MonoBehaviour
    {
        const float Spin   = 300f;    // degrees per second while working
        const float Bore   = 0.05f;   // how far the auger sinks over a harvest (game units)

        static readonly int TintId  = Shader.PropertyToID("_Tint");
        static readonly int GlowId  = Shader.PropertyToID("_Glow");
        static readonly int PulseId = Shader.PropertyToID("_Pulse");

        Material _mat;
        Transform _auger;
        CraftWatch _craft;
        float _angle, _pulse, _lift, _glow = 1f;

        public void Initialize(Entity entity, FieldSO field)
        {
            _craft = new CraftWatch(entity);
            var body = MetalBodies.Get("drill_body");
            _mat = MetalLook.NewMaterial("MetalDrill", MetalLook.SeamGlow(field));
            if (body == null || _mat == null)
            {
                GameLogger.Warning("[MetalDrillStructure] MetalBodies or the MetalForge shader missing; keeps the placeholder.");
                return;
            }
            GetComponent<MeshFilter>().sharedMesh = body;
            var r = GetComponent<MeshRenderer>();
            r.sharedMaterial = _mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;

            _auger = MetalLook.AddPart("Auger", transform, MetalBodies.Get("drill_auger"), _mat, Vector3.zero).transform;
            MetalLook.AddPart("Hole", transform, MetalBodies.Get("drill_hole"), _mat, Vector3.zero);
            MetalLook.AddPart("Chunks", transform, MetalBodies.Get("drill_chunks"), _mat, Vector3.zero);

            int dir = (int)OutputDirection.South;
            var world = World.DefaultGameObjectInjectionWorld;
            if (entity != Entity.Null && world != null && world.IsCreated && world.EntityManager.Exists(entity)
                && world.EntityManager.HasComponent<OutputDirectionData>(entity))
            {
                int d = world.EntityManager.GetComponentData<OutputDirectionData>(entity).Direction;
                if (d >= 0 && d <= 3) dir = d;
            }
            transform.localRotation = Quaternion.Euler(0f, MaterialsForgeStructure.YawFor(dir), 0f);
        }

        /// <summary>The seam under it spawned late (load order): take its ore colour.</summary>
        public void SetField(FieldSO field)
        {
            if (_mat != null) _mat.SetColor(TintId, MetalLook.SeamGlow(field));
        }

        /// <summary>Preview without ECS: a harvest at <paramref name="progress"/>.</summary>
        public void Preview(float progress, bool working) => _craft?.Set(progress, working);

        void Update()
        {
            if (_mat == null || _auger == null) return;
            float dt = Time.deltaTime;
            if (_craft.Poll()) { _pulse = 1f; _lift = 1f; }

            bool working = _craft.Working;
            if (working) _angle = (_angle + Spin * dt) % 360f;
            _lift = Mathf.Max(0f, _lift - dt * 3f);
            float sink = working ? Bore * _craft.Progress : 0f;
            _auger.localPosition = new Vector3(0f, -sink + 0.03f * _lift, 0f);
            _auger.localRotation = Quaternion.Euler(0f, _angle, 0f);

            _glow = Mathf.MoveTowards(_glow, working ? 1f : 0.4f, dt);
            _pulse = Mathf.Max(0f, _pulse - dt * 2.5f);
            _mat.SetFloat(GlowId, _glow);
            _mat.SetFloat(PulseId, _pulse);
        }

        void OnDestroy()
        {
            if (_mat != null) { if (Application.isPlaying) Destroy(_mat); else DestroyImmediate(_mat); }   // edit mode (tests) refuses Destroy
        }
    }
}
