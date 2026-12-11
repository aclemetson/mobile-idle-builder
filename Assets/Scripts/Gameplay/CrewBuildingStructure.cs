using Unity.Entities;
using UnityEngine;
using UnityEngine.Rendering;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The crew world's (Engineering) buildings in the Forge glow look (owner picks 2026-12-09, option B for every production
    /// building, Forge B for the Blast Furnace; concepts in scripts/metal_items/mockup_crew_buildings.py). Each is a baked
    /// <c>crew_&lt;key&gt;_body</c> mesh in <see cref="MetalBodies"/>, drawn with the <c>MetalForge</c> shader like the forge
    /// and the drill, plus at most one moving piece: <c>_spin</c> turns about its pivot (the Roaster's rabble shaft, the
    /// Clean Room's fan, the Antimatter Lab's violet bunch) and <c>_slide</c> runs back and forth along x (the Assembly
    /// Line's gantry trolley).
    ///
    /// A production building follows its craft (<see cref="CraftWatch"/>): melts and fires glow full and pieces move while it
    /// works, dim to 0.4 when it stops, and flare when a craft finishes. Buildings with no craft (dock, lab, plant, quarters,
    /// piles, poles, the site) stay lit. A construction site (<see cref="UnderConstruction"/>) rises out of the ground as
    /// the builders work (the scaffold round it is <see cref="Crew.CrewAgentRenderer"/>'s).
    /// Meshes are in cells (1 = one cell); the visualizer scales the host by the cell size and centres it on the footprint.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class CrewBuildingStructure : MonoBehaviour
    {
        const float SpinSpeed  = 90f;     // degrees per second while working
        const float SlideReach = 0.12f;   // cells either side
        const float SlideSpeed = 0.6f;    // radians per second of the back-and-forth
        const float MinRise    = 0.12f;   // how tall a site starts

        static readonly int GlowId  = Shader.PropertyToID("_Glow");
        static readonly int PulseId = Shader.PropertyToID("_Pulse");

        Material  _mat;
        Transform _spin, _slide;
        Vector3   _slideHome, _scale;
        CraftWatch _craft;
        Entity    _entity;
        bool      _crafts;
        float     _angle, _phase, _pulse, _glow = 1f;

        public BuildingStructureKind Kind { get; private set; }

        public static bool Handles(BuildingStructureKind k) => k >= BuildingStructureKind.HearthRoaster && k <= BuildingStructureKind.MegaSite;

        /// <summary>The mesh key in MetalBodies (<c>crew_&lt;key&gt;_*</c>); matches CREW in bake_meshes.py.</summary>
        public static string Key(BuildingStructureKind k) => k switch
        {
            BuildingStructureKind.HearthRoaster    => "roaster",
            BuildingStructureKind.BlastFurnace     => "blast",
            BuildingStructureKind.RodMill          => "rodmill",
            BuildingStructureKind.HoodedCell       => "cell",
            BuildingStructureKind.DiffusionFurnace => "diffusion",
            BuildingStructureKind.Gantry           => "gantry",
            BuildingStructureKind.PressureDome     => "dome",
            BuildingStructureKind.StorageRing      => "ring",
            BuildingStructureKind.TruckDock        => "dock",
            BuildingStructureKind.CoalPlant        => "plant",
            BuildingStructureKind.CrewLab          => "lab",
            BuildingStructureKind.CrewQuarters     => "quarters",
            BuildingStructureKind.StoragePile      => "pile",
            BuildingStructureKind.PowerPole        => "pole",
            BuildingStructureKind.MegaSite         => "site",
            _ => null,
        };

        /// <returns>False when the mesh or the shader is missing (the host keeps its placeholder cube).</returns>
        public bool Initialize(Entity entity, BuildingStructureKind kind)
        {
            Kind = kind;
            _entity = entity;
            _scale = transform.localScale;
            string key = Key(kind);
            var body = key != null ? MetalBodies.Get($"crew_{key}_body") : null;
            _mat = MetalLook.NewMaterial("Crew_" + key, Color.white);
            if (body == null || _mat == null)
            {
                GameLogger.Warning($"[CrewBuildingStructure] '{key}' mesh or the MetalForge shader missing; keeps the placeholder.");
                if (_mat != null) { if (Application.isPlaying) Destroy(_mat); else DestroyImmediate(_mat); }   // edit mode (tests) refuses Destroy
                _mat = null;
                return false;
            }
            GetComponent<MeshFilter>().sharedMesh = body;
            var r = GetComponent<MeshRenderer>();
            r.sharedMaterial = _mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;

            var spin = MetalBodies.Get($"crew_{key}_spin");
            if (spin != null) _spin = MetalLook.AddPart("Spin", transform, spin, _mat, MetalBodies.Pivot($"crew_{key}_spin")).transform;
            var slide = MetalBodies.Get($"crew_{key}_slide");
            if (slide != null)
            {
                _slideHome = MetalBodies.Pivot($"crew_{key}_slide");
                _slide = MetalLook.AddPart("Slide", transform, slide, _mat, _slideHome).transform;
            }

            _craft = new CraftWatch(entity);
            var world = World.DefaultGameObjectInjectionWorld;
            _crafts = entity != Entity.Null && world != null && world.IsCreated && world.EntityManager.Exists(entity)
                      && (world.EntityManager.HasComponent<RecipeProcessData>(entity) || world.EntityManager.HasComponent<CollectorData>(entity));
            ApplyRise();
            return true;
        }

        /// <summary>Preview without ECS: a craft at <paramref name="progress"/>.</summary>
        public void Preview(float progress, bool working)
        {
            _crafts = true;
            _craft?.Set(progress, working);
        }

        /// <summary>How far up a site is, 0..1 (1 = built, or not a site).</summary>
        public float Built
        {
            get
            {
                var world = World.DefaultGameObjectInjectionWorld;
                if (_entity == Entity.Null || world == null || !world.IsCreated) return 1f;
                var em = world.EntityManager;
                if (!em.Exists(_entity) || !em.HasComponent<UnderConstruction>(_entity)) return 1f;
                var uc = em.GetComponentData<UnderConstruction>(_entity);
                return uc.Total > 0f ? Mathf.Clamp01(1f - uc.WorkLeft / uc.Total) : 0f;
            }
        }

        void ApplyRise()
        {
            float built = Built;
            float y = built >= 1f ? 1f : Mathf.Lerp(MinRise, 1f, built);
            transform.localScale = new Vector3(_scale.x, _scale.y * y, _scale.z);
        }

        void Update()
        {
            if (_mat == null) return;
            float dt = Time.deltaTime;
            ApplyRise();
            bool site = Built < 1f;

            bool working;
            if (_crafts)
            {
                if (_craft.Poll()) _pulse = 1f;
                working = _craft.Working && !site;
            }
            else working = !site;

            if (working)
            {
                _angle = (_angle + SpinSpeed * dt) % 360f;
                _phase += SlideSpeed * dt;
            }
            if (_spin != null) _spin.localRotation = Quaternion.Euler(0f, _angle, 0f);
            if (_slide != null) _slide.localPosition = _slideHome + new Vector3(SlideReach * Mathf.Sin(_phase), 0f, 0f);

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
