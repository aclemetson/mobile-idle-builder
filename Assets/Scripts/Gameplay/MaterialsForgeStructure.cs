using Unity.Entities;
using UnityEngine;
using UnityEngine.Rendering;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The Materials Forge as Forge A, "crucible pour" (owner pick 2026-12-07, scripts/metal_items/mockup_metallurgy.py):
    /// an octagonal iron furnace with bolted bands, a firebrick lining and a crusted molten pool, a flue, and a graphite
    /// crucible on a yoke that tips and pours into a tray of three moulds.
    ///
    /// Follows the real craft (<see cref="CraftWatch"/>): the crucible heats in the furnace mouth, tips over the last
    /// quarter of the craft and pours (stream and sparks), and rights itself when the craft finishes; each finish fills
    /// the first mould white-hot and the ingots before it move down the tray, cooling. Idle, the melt dims. The baked
    /// meshes come from <see cref="MetalBodies"/> (<c>forge_*</c>); the front (the moulds) faces the output port.
    /// The forge also joins <see cref="MetalLook"/>'s cooling field, so its products leave it white-hot.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class MaterialsForgeStructure : MonoBehaviour
    {
        const float TipAngle  = 62f;     // degrees, toward the moulds
        const float TipStart  = 0.72f;   // craft progress where the crucible starts to tip
        const float TipFull   = 0.88f;
        const float RightTime = 0.45f;   // seconds to right itself after a craft
        const float IngotCool = 0.07f;   // heat lost per second by a poured ingot

        // The crucible's spout, relative to its axle (game units), from the mockup's crucible profile, and the top of the
        // baked pour stream (building space): the stream is moved and stretched to hang from the spout.
        static readonly Vector3 SpoutLocal = new(0f, 0.093f, -0.155f);
        static readonly Vector3 PourTop    = new(0.2875f, 0.48f, -0.3175f);

        static readonly int GlowId  = Shader.PropertyToID("_Glow");
        static readonly int PulseId = Shader.PropertyToID("_Pulse");
        static readonly int HeatId  = Shader.PropertyToID("_Heat");

        Material _mat;
        Transform _crucible, _pour;
        readonly MeshRenderer[] _ingots = new MeshRenderer[3];
        readonly float[] _ingotHeat = { 0f, 0f, 0f };
        MaterialPropertyBlock _block;
        CraftWatch _craft;
        float _tilt, _pulse, _sinceFinish = 99f, _glow = 1f;

        public void Initialize(Entity entity)
        {
            _craft = new CraftWatch(entity);
            var body = MetalBodies.Get("forge_body");
            _mat = MetalLook.NewMaterial("MaterialsForge", Color.white);
            if (body == null || _mat == null)
            {
                GameLogger.Warning("[MaterialsForgeStructure] MetalBodies or the MetalForge shader missing; keeps the placeholder.");
                return;
            }
            GetComponent<MeshFilter>().sharedMesh = body;
            var r = GetComponent<MeshRenderer>();
            r.sharedMaterial = _mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;

            var cru = MetalLook.AddPart("Crucible", transform, MetalBodies.Get("forge_crucible"), _mat, MetalBodies.Pivot("forge_crucible"));
            _crucible = cru.transform;
            var pour = MetalLook.AddPart("Pour", transform, MetalBodies.Get("forge_pour"), _mat, Vector3.zero);
            _pour = pour.transform;
            _pour.gameObject.SetActive(false);
            _block = new MaterialPropertyBlock();
            for (int k = 0; k < 3; k++)
            {
                string name = "forge_ingot" + k;
                _ingots[k] = MetalLook.AddPart("Ingot" + k, transform, MetalBodies.Get(name), _mat, MetalBodies.Pivot(name));
                _ingotHeat[k] = k == 2 ? 0f : 0.15f * (2 - k);
                _block.SetFloat(HeatId, _ingotHeat[k]);   // before the first Update (and for the Builder icon)
                _ingots[k].SetPropertyBlock(_block);
            }

            transform.localRotation = Quaternion.Euler(0f, FrontYaw(entity), 0f);
            MetalLook.AddForge(transform);
        }

        /// <summary>Yaw that turns the model's front (local -Z, the moulds) toward the building's output port.</summary>
        static float FrontYaw(Entity entity)
        {
            int dir = (int)OutputDirection.South;
            var world = World.DefaultGameObjectInjectionWorld;
            if (entity != Entity.Null && world != null && world.IsCreated)
            {
                var em = world.EntityManager;
                if (em.Exists(entity) && em.HasBuffer<PlacedPortData>(entity))
                {
                    var ports = em.GetBuffer<PlacedPortData>(entity);
                    for (int p = 0; p < ports.Length; p++)
                        if (ports[p].PortType == (int)PortType.Output) { dir = ports[p].Facing; break; }
                }
            }
            return YawFor(dir);
        }

        /// <summary>Model front is -Z (south): North = 180, East = 270, South = 0, West = 90 degrees.</summary>
        internal static float YawFor(int dir) => ((dir & 3) * 90f + 180f) % 360f;

        /// <summary>Preview without ECS: a craft at <paramref name="progress"/>.</summary>
        public void Preview(float progress, bool working) => _craft?.Set(progress, working);

        void Update()
        {
            if (_mat == null || _crucible == null) return;
            float dt = Time.deltaTime;
            if (_craft.Poll()) Finish();
            _sinceFinish += dt;

            // Tip over the end of the craft, right again after it finishes.
            float p = _craft.Progress;
            float want = _craft.Working ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(TipStart, TipFull, p)) : 0f;
            if (_sinceFinish < RightTime) want = 1f - _sinceFinish / RightTime;
            _tilt = Mathf.MoveTowards(_tilt, want, dt * 3f);
            _crucible.localRotation = Quaternion.Euler(-TipAngle * _tilt, 0f, 0f);

            bool pouring = _tilt > 0.7f;
            if (_pour.gameObject.activeSelf != pouring) _pour.gameObject.SetActive(pouring);
            if (pouring)
            {
                // The stream hangs from the spout wherever the crucible has got to.
                Vector3 spout = _crucible.localPosition + _crucible.localRotation * SpoutLocal;
                _pour.localPosition = new Vector3(spout.x - PourTop.x, 0f, spout.z - PourTop.z);
                _pour.localScale = new Vector3(1f, Mathf.Max(0.2f, spout.y / PourTop.y), 1f);
            }

            for (int k = 0; k < 3; k++)
            {
                _ingotHeat[k] = Mathf.Max(0f, _ingotHeat[k] - IngotCool * dt);
                _block.SetFloat(HeatId, _ingotHeat[k]);
                _ingots[k].SetPropertyBlock(_block);
            }

            _glow = Mathf.MoveTowards(_glow, _craft.Working ? 1f : 0.45f, dt);
            _pulse = Mathf.Max(0f, _pulse - dt * 2.5f);
            _mat.SetFloat(GlowId, _glow + 0.4f * _tilt);
            _mat.SetFloat(PulseId, _pulse);
        }

        void Finish()
        {
            _sinceFinish = 0f;
            _pulse = 0.8f;
            _ingotHeat[2] = _ingotHeat[1];
            _ingotHeat[1] = _ingotHeat[0];
            _ingotHeat[0] = 1f;
        }

        void OnDestroy()
        {
            MetalLook.RemoveForge(transform);
            if (_mat != null) Destroy(_mat);
        }
    }
}
