using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Chemistry buildings as the real equipment they stand for (2026-11-29, concepts in
    /// scripts/chem_buildings/mockup_chem_buildings.py). Chemistry is macroscopic, so each is a machine (steel, brass,
    /// copper, glass), and the energy of its process is drawn in the field-skin language with a
    /// <see cref="FieldEnergyAccent"/> (the <c>FieldEnergy</c> shader on a shared field-concept mesh):
    /// <list type="bullet">
    /// <item><b>ReactionFlask</b> (Molecular Synthesizer): a round-bottom flask clamped on a ring stand, fed by two
    /// copper gas lines; a teal Vortex mixes inside the bulb.</item>
    /// <item><b>Extractor</b>: a yellow drilling derrick over a turning drill string, gearbox and ore hopper; sparks
    /// Fountain up where the bit meets the deposit, in the field's colour, on every harvest.</item>
    /// <item><b>Electrolyzer</b>: a Hofmann apparatus, three glass columns over red and black electrodes wired to a
    /// power box; bubbles rise and the gas columns fill with the craft, hydrogen twice as fast as oxygen.</item>
    /// <item><b>Combustor</b>: a cast-iron gas burner with a blue flame in a porthole and a flue; heat rises off the
    /// flue as an Updraft.</item>
    /// <item><b>Sabatier Reactor</b>: a horizontal copper vessel on saddles in glowing coolant coils that run with the
    /// craft; a pale methane Updraft vents from the outlet.</item>
    /// </list>
    /// Crafting buildings flare on a DROP in <see cref="RecipeProcessData.Progress"/>; the Extractor on a DROP in
    /// <see cref="CollectorData.Timer"/>. The host mesh is each building's main body, so hover/selection tints land on it.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class ChemEquipmentStructure : MonoBehaviour
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int TipColorId  = Shader.PropertyToID("_TipColor");
        private static readonly int PulseAmpId  = Shader.PropertyToID("_PulseAmp");

        private static readonly Color Iron     = new Color(0.17f, 0.18f, 0.21f);
        private static readonly Color Steel    = new Color(0.62f, 0.66f, 0.71f);
        private static readonly Color Brass    = new Color(0.78f, 0.63f, 0.29f);
        private static readonly Color Copper   = new Color(0.72f, 0.45f, 0.20f);
        private static readonly Color RigYellow = new Color(0.88f, 0.65f, 0.15f);
        private static readonly Color BurnerRed = new Color(0.48f, 0.18f, 0.14f);
        private static readonly Color GlassTint = new Color(0.80f, 0.91f, 1.0f, 0.28f);
        private static readonly Color Teal     = new Color(0.50f, 0.89f, 0.85f);
        private static readonly Color Heat     = new Color(1.0f, 0.54f, 0.24f);
        private static readonly Color BlueFlame = new Color(0.35f, 0.66f, 1.0f);
        private static readonly Color H2Gas    = new Color(0.86f, 0.91f, 1.0f);
        private static readonly Color O2Gas    = new Color(1.0f, 0.69f, 0.69f);
        private static readonly Color Methane  = new Color(0.81f, 0.89f, 1.0f);

        public static bool Handles(BuildingStructureKind kind) =>
            kind == BuildingStructureKind.ReactionFlask || kind == BuildingStructureKind.Extractor ||
            kind == BuildingStructureKind.Electrolyzer || kind == BuildingStructureKind.Combustor ||
            kind == BuildingStructureKind.SabatierReactor;

        /// <summary>Host body colour per kind (BuildingVisualizer's tint base).</summary>
        public static Color BodyColor(BuildingStructureKind kind) => kind switch
        {
            BuildingStructureKind.Combustor => BurnerRed,
            BuildingStructureKind.Extractor => Iron,
            _                               => new Color(0.23f, 0.26f, 0.30f),
        };

        /// <summary>Gas column fill (0..1 of each tube) for an Electrolyzer at craft progress p: 2 H2O -> 2 H2 + O2,
        /// so hydrogen fills twice as fast as oxygen.</summary>
        public static void ElectrolysisFill(float progress, out float h2, out float o2)
        {
            float p = Mathf.Clamp01(progress);
            h2 = p;
            o2 = p * 0.5f;
        }

        private readonly StructureParts _parts = new();
        private BuildingStructureKind _kind;
        private Material _bodyMat;
        private FieldEnergyAccent _accent;
        private FieldEnergyAccent _accent2;

        // kind-specific moving parts
        private Transform _spin;                       // extractor kelly / gearbox
        private Transform _drill;
        private Transform[] _bubbles;
        private Transform _h2Fill, _o2Fill;
        private Material _flameMat, _ledMat;
        private Material[] _coilMats;
        private Transform _flame;

        private World  _world;
        private Entity _entity;
        private bool   _hasEntity;
        private float  _lastProgress = -1f;
        private float  _lastTimer = -1f;
        private float  _progress;
        private bool   _working;
        private float  _pulseElapsed = Mathf.Infinity;

        public void Initialize(Entity entity, BuildingStructureKind kind, Color fieldColor)
        {
            _entity    = entity;
            _kind      = kind;
            _world     = World.DefaultGameObjectInjectionWorld;
            _hasEntity = _world != null && _world.IsCreated;

            switch (kind)
            {
                case BuildingStructureKind.ReactionFlask:   BuildFlask();               break;
                case BuildingStructureKind.Extractor:       BuildExtractor(fieldColor); break;
                case BuildingStructureKind.Electrolyzer:    BuildElectrolyzer();        break;
                case BuildingStructureKind.Combustor:       BuildCombustor();           break;
                case BuildingStructureKind.SabatierReactor: BuildSabatier();            break;
            }
        }

        /// <summary>Preview without ECS (dev scene): set craft progress 0..1 and whether it is working.</summary>
        public void SetPreviewState(float progress01, bool working)
        {
            _progress = Mathf.Clamp01(progress01);
            _working  = working;
        }

        /// <summary>Preview without ECS: fire the craft / harvest flare.</summary>
        public void PreviewFlare() => Flare();

        /// <summary>The Extractor's sparks take the deposit's colour (fields can spawn after the building on load).</summary>
        public void SetFieldColor(Color fieldColor)
        {
            if (_kind == BuildingStructureKind.Extractor) _accent?.SetColor(fieldColor);
        }

        // ── Part helpers ──────────────────────────────────────────────────────

        private void HostBody(float hw, float hd, float h, float roundness, Color color, Color tip)
        {
            var mesh = _parts.Own(RoundedBoxMeshBuilder.Build(28, 10, new RoundedBoxMeshBuilder.RoundedBoxProfile
            {
                HalfWidth = hw, HalfDepth = hd, Height = h, Roundness = roundness,
            }));
            GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = GetComponent<MeshRenderer>();
            StructureParts.Plain(renderer);
            var shader = Shader.Find("MobileIdleBuilder/CollectorStructure");
            if (shader == null) return;
            _bodyMat = _parts.Own(new Material(shader));
            _bodyMat.SetColor(BaseColorId, color);
            _bodyMat.SetColor(TipColorId, tip);
            _bodyMat.SetFloat(PulseAmpId, 0f);
            renderer.material = _bodyMat;
        }

        private Material Metal(Color c) => _parts.Shaded(c, Color.Lerp(c, Color.white, 0.6f), 0.6f);

        // Flat colour; falls back to the registered structure shader where the scene's URP materials aren't available
        // (the editor icon renderer), so nothing renders magenta.
        private Material Solid(Color c) => _parts.Flat(c) ?? _parts.Shaded(c, c, 0f);

        private Material Glass()
        {
            var transparent = RenderingMaterials.Instance != null ? RenderingMaterials.Instance.Transparent : null;
            if (transparent == null) return _parts.Shaded(new Color(0.55f, 0.68f, 0.78f), new Color(0.9f, 0.96f, 1f), 0.5f);
            var mat = _parts.Own(new Material(transparent));
            mat.SetColor(BaseColorId, GlassTint);
            return mat;
        }

        private Transform Prim(PrimitiveType type, string name, Material mat, Vector3 pos, Vector3 scale, Transform parent = null) =>
            StructureParts.AddPrimitive(type, name, parent != null ? parent : transform, mat, pos, scale);

        // A pipe (cylinder primitive) between two local points.
        private Transform Pipe(string name, Material mat, Vector3 a, Vector3 b, float diameter, Transform parent = null)
        {
            var t = Prim(PrimitiveType.Cylinder, name, mat, Vector3.zero, Vector3.one, parent);
            StructureParts.StretchBetween(t, a, b, diameter);
            return t;
        }

        private void PipeRun(string name, Material mat, float diameter, params Vector3[] pts)
        {
            for (int i = 0; i + 1 < pts.Length; i++) Pipe(name + i, mat, pts[i], pts[i + 1], diameter);
        }

        private Transform Ring(string name, Material mat, float major, float minor, Vector3 pos, Quaternion rot)
        {
            var mesh = _parts.Own(TorusMeshBuilder.Build(32, 8, new TorusMeshBuilder.TorusProfile
            {
                MajorRadius = major, MinorRadius = minor,
            }));
            var t = StructureParts.AddMesh(name, transform, mesh, mat, pos);
            t.localRotation = rot;
            return t;
        }

        // ── Builders ──────────────────────────────────────────────────────────

        private void BuildFlask()
        {
            HostBody(0.32f, 0.24f, 0.07f, 0.2f, BodyColor(_kind), new Color(0.32f, 0.35f, 0.4f));
            var steel = Metal(Steel);
            var copper = Metal(Copper);
            var brass = Metal(Brass);
            var glass = Glass();

            // Ring stand: rod at the back right, a ring under the bulb and a clamp at the neck.
            Prim(PrimitiveType.Cylinder, "StandRod", steel, new Vector3(0.26f, 0.6f, 0.2f), new Vector3(0.04f, 0.55f, 0.04f));
            Ring("StandRing", steel, 0.17f, 0.018f, new Vector3(0f, 0.3f, 0f), Quaternion.identity);
            Pipe("RingArm", steel, new Vector3(0.26f, 0.3f, 0.2f), new Vector3(0.12f, 0.3f, 0.09f), 0.025f);
            Pipe("ClampArm", steel, new Vector3(0.26f, 0.95f, 0.2f), new Vector3(0.05f, 0.95f, 0.04f), 0.025f);

            // Flask: bulb + neck. The vortex sits inside the bulb.
            Prim(PrimitiveType.Sphere, "Bulb", glass, new Vector3(0f, 0.55f, 0f), Vector3.one * 0.52f);
            Prim(PrimitiveType.Cylinder, "Neck", glass, new Vector3(0f, 0.92f, 0f), new Vector3(0.12f, 0.14f, 0.12f));
            _accent = FieldEnergyAccent.Create(_parts, transform, FieldVisualStyle.Vortex, Teal,
                new Vector3(0f, 0.5f, 0f), 0.44f);

            // Two gas lines up the back with brass valves, then straight forward into the side of the neck (they stay
            // below the neck's lip, so from the game camera they don't stick up over the flask).
            for (int i = 0; i < 2; i++)
            {
                float x = i == 0 ? -0.3f : -0.17f;
                float y = i == 0 ? 0.96f : 0.88f;
                PipeRun("Gas" + i + "_", copper, 0.03f,
                    new Vector3(x, 0.05f, 0.36f), new Vector3(x, y, 0.36f), new Vector3(-0.05f, y, 0.03f));
                var valve = Prim(PrimitiveType.Cylinder, "Valve" + i, brass, new Vector3(x, 0.5f, 0.36f),
                    new Vector3(0.08f, 0.03f, 0.08f));
                valve.localRotation = Quaternion.Euler(90f, 0f, 0f);
            }
        }

        private void BuildExtractor(Color fieldColor)
        {
            HostBody(0.44f, 0.44f, 0.08f, 0.12f, BodyColor(_kind), new Color(0.26f, 0.27f, 0.3f));
            var yellow = Metal(RigYellow);
            var steel = Metal(Steel);
            var iron = Metal(Iron);

            // Four-legged lattice tower tapering to a crown block.
            var apex = new Vector3(0f, 1.12f, 0.05f);
            var feet = new Vector3[4];
            for (int k = 0; k < 4; k++)
            {
                float a = (k + 0.5f) / 4f * Mathf.PI * 2f;
                feet[k] = new Vector3(0.36f * Mathf.Cos(a), 0.08f, 0.05f + 0.36f * Mathf.Sin(a));
                Pipe("Leg" + k, yellow, feet[k], apex, 0.045f);
            }
            foreach (float f in new[] { 0.35f, 0.68f })
                for (int k = 0; k < 4; k++)
                    Pipe($"Brace{f}_{k}", yellow, Vector3.Lerp(feet[k], apex, f), Vector3.Lerp(feet[(k + 1) % 4], apex, f), 0.028f);
            Prim(PrimitiveType.Cylinder, "Crown", iron, apex, new Vector3(0.13f, 0.03f, 0.13f));

            // Drill string (bobs with the harvest), turning gearbox, ore hopper.
            _drill = Prim(PrimitiveType.Cylinder, "DrillPipe", steel, new Vector3(0f, 0.55f, 0.05f), new Vector3(0.07f, 0.5f, 0.07f));
            _spin = Prim(PrimitiveType.Cube, "Gearbox", iron, new Vector3(0f, 0.88f, 0.05f), new Vector3(0.18f, 0.12f, 0.18f));
            var hopper = _parts.Own(RevolveMeshBuilder.Build(new[]
            {
                new Vector2(0.05f, 0.08f), new Vector2(0.14f, 0.28f), new Vector2(0.15f, 0.3f),
            }, 24));
            StructureParts.AddMesh("Hopper", transform, hopper, steel, new Vector3(0.27f, 0f, -0.25f));

            // Sparks where the bit meets the deposit.
            _accent = FieldEnergyAccent.Create(_parts, transform, FieldVisualStyle.Fountain, fieldColor,
                new Vector3(0f, 0.07f, 0.05f), 0.55f);
        }

        private void BuildElectrolyzer()
        {
            HostBody(0.34f, 0.14f, 0.1f, 0.25f, BodyColor(_kind), new Color(0.32f, 0.35f, 0.4f));
            var glass = Glass();
            var dark = Metal(Iron);

            // Three glass columns over a bridge: the outer two collect gas, the middle one is the reservoir.
            float z = -0.06f;
            float[] xs = { -0.22f, 0f, 0.22f };
            Prim(PrimitiveType.Cylinder, "TubeH2", glass, new Vector3(xs[0], 0.56f, z), new Vector3(0.12f, 0.44f, 0.12f));
            Prim(PrimitiveType.Cylinder, "TubeMid", glass, new Vector3(xs[1], 0.47f, z), new Vector3(0.08f, 0.35f, 0.08f));
            Prim(PrimitiveType.Cylinder, "TubeO2", glass, new Vector3(xs[2], 0.56f, z), new Vector3(0.12f, 0.44f, 0.12f));
            Prim(PrimitiveType.Sphere, "Reservoir", glass, new Vector3(xs[1], 0.88f, z), Vector3.one * 0.18f);
            Pipe("Bridge", glass, new Vector3(xs[0], 0.17f, z), new Vector3(xs[2], 0.17f, z), 0.06f);

            // Gas headspace at the top of each outer tube (grows down with the craft).
            var h2 = Solid(H2Gas);
            var o2 = Solid(O2Gas);
            if (h2 != null) _h2Fill = Prim(PrimitiveType.Cylinder, "H2", h2, new Vector3(xs[0], 0.95f, z), new Vector3(0.09f, 0f, 0.09f));
            if (o2 != null) _o2Fill = Prim(PrimitiveType.Cylinder, "O2", o2, new Vector3(xs[2], 0.95f, z), new Vector3(0.09f, 0f, 0.09f));

            // Electrodes, wires and the DC power box with a status LED.
            var red = _parts.Shaded(new Color(0.8f, 0.22f, 0.18f), Color.white, 0.4f);
            Prim(PrimitiveType.Cylinder, "Cathode", dark, new Vector3(xs[0], 0.25f, z), new Vector3(0.035f, 0.07f, 0.035f));
            Prim(PrimitiveType.Cylinder, "Anode", red, new Vector3(xs[2], 0.25f, z), new Vector3(0.035f, 0.07f, 0.035f));
            Prim(PrimitiveType.Cube, "PowerBox", _parts.Shaded(new Color(0.23f, 0.27f, 0.33f), Color.white, 0.3f),
                new Vector3(0.28f, 0.1f, 0.3f), new Vector3(0.26f, 0.18f, 0.18f));
            _ledMat = Solid(new Color(0.36f, 1f, 0.54f));
            if (_ledMat != null) Prim(PrimitiveType.Sphere, "Led", _ledMat, new Vector3(0.2f, 0.14f, 0.21f), Vector3.one * 0.035f);
            PipeRun("WireRed", red, 0.018f, new Vector3(xs[2], 0.1f, z), new Vector3(0.3f, 0.06f, 0.1f), new Vector3(0.3f, 0.12f, 0.21f));
            PipeRun("WireBlk", dark, 0.018f, new Vector3(xs[0], 0.1f, z), new Vector3(0.05f, 0.05f, 0.2f), new Vector3(0.24f, 0.12f, 0.21f));

            // Bubbles: four in the hydrogen column, two in the oxygen column.
            var bubble = Solid(new Color(0.9f, 0.97f, 1f));
            _bubbles = new Transform[6];
            for (int i = 0; i < _bubbles.Length; i++)
                _bubbles[i] = Prim(PrimitiveType.Sphere, "Bubble" + i, bubble,
                    new Vector3(i < 4 ? xs[0] : xs[2], 0.3f, z), Vector3.one * 0.035f);

            // Teal sparks fizzing at the electrodes.
            _accent  = FieldEnergyAccent.Create(_parts, transform, FieldVisualStyle.Fountain, Teal, new Vector3(xs[0], 0.22f, z - 0.02f), 0.16f);
            _accent2 = FieldEnergyAccent.Create(_parts, transform, FieldVisualStyle.Fountain, Teal, new Vector3(xs[2], 0.22f, z - 0.02f), 0.12f);
        }

        private void BuildCombustor()
        {
            HostBody(0.31f, 0.27f, 0.5f, 0.28f, BodyColor(_kind), new Color(0.85f, 0.45f, 0.35f));
            var brass = Metal(Brass);
            var copper = Metal(Copper);
            var iron = Metal(Iron);

            // Porthole on the front with a blue burner flame behind it.
            Ring("Porthole", brass, 0.12f, 0.025f, new Vector3(0f, 0.27f, -0.27f), Quaternion.Euler(90f, 0f, 0f));
            _flameMat = Solid(BlueFlame);
            if (_flameMat != null)
                _flame = Prim(PrimitiveType.Sphere, "Flame", _flameMat, new Vector3(0f, 0.27f, -0.265f), new Vector3(0.2f, 0.2f, 0.03f));

            // Flue at the back right, fuel line with a regulator at the front left.
            var flueBase = new Vector3(0.12f, 0f, 0.1f);
            Prim(PrimitiveType.Cylinder, "Flue", iron, flueBase + new Vector3(0f, 0.72f, 0f), new Vector3(0.16f, 0.26f, 0.16f));
            Ring("FlueLip", iron, 0.085f, 0.02f, flueBase + new Vector3(0f, 0.98f, 0f), Quaternion.identity);
            PipeRun("Fuel", copper, 0.04f, new Vector3(-0.42f, 0.06f, -0.38f), new Vector3(-0.42f, 0.06f, -0.12f),
                new Vector3(-0.29f, 0.2f, -0.12f));
            var reg = Prim(PrimitiveType.Cylinder, "Regulator", brass, new Vector3(-0.42f, 0.06f, -0.26f), new Vector3(0.09f, 0.04f, 0.09f));
            reg.localRotation = Quaternion.Euler(90f, 0f, 0f);

            _accent = FieldEnergyAccent.Create(_parts, transform, FieldVisualStyle.Updraft, Heat,
                flueBase + new Vector3(0f, 0.99f, 0f), 0.45f);
        }

        private void BuildSabatier()
        {
            HostBody(0.4f, 0.2f, 0.06f, 0.15f, BodyColor(_kind), new Color(0.32f, 0.35f, 0.4f));
            var copper = Metal(Copper);
            var steel = Metal(Steel);
            var iron = Metal(Iron);
            var brass = Metal(Brass);
            const float cy = 0.36f;

            // Horizontal shell: a revolved vessel turned onto its side (axis along X).
            var shell = _parts.Own(RevolveMeshBuilder.Build(new[]
            {
                new Vector2(0f, -0.38f), new Vector2(0.12f, -0.38f), new Vector2(0.18f, -0.34f), new Vector2(0.2f, -0.3f),
                new Vector2(0.2f, 0.3f), new Vector2(0.18f, 0.34f), new Vector2(0.12f, 0.38f), new Vector2(0f, 0.38f),
            }, 32));
            var shellT = StructureParts.AddMesh("Shell", transform, shell, copper, new Vector3(0f, cy, 0f));
            shellT.localRotation = Quaternion.Euler(0f, 0f, 90f);
            foreach (float x in new[] { -0.3f, 0.3f })
            {
                Ring("Flange" + x, steel, 0.205f, 0.025f, new Vector3(x, cy, 0f), Quaternion.Euler(0f, 0f, 90f));
                Prim(PrimitiveType.Cube, "Saddle" + x, iron, new Vector3(x * 0.8f, 0.12f, 0f), new Vector3(0.08f, 0.18f, 0.34f));
            }

            // Coolant coils that light up in a wave along the vessel as it works.
            _coilMats = new Material[5];
            for (int i = 0; i < _coilMats.Length; i++)
            {
                _coilMats[i] = Solid(Heat * 0.5f);
                if (_coilMats[i] == null) continue;
                float x = -0.22f + i * 0.11f;
                Ring("Coil" + i, _coilMats[i], 0.215f, 0.014f, new Vector3(x, cy, 0f), Quaternion.Euler(0f, 0f, 90f));
            }

            // Pressure gauge on top, coolant line in, product line out.
            Prim(PrimitiveType.Cylinder, "GaugeStem", brass, new Vector3(0.05f, cy + 0.24f, 0f), new Vector3(0.03f, 0.05f, 0.03f));
            var gauge = Prim(PrimitiveType.Cylinder, "Gauge", brass, new Vector3(0.05f, cy + 0.32f, -0.02f), new Vector3(0.14f, 0.015f, 0.14f));
            gauge.localRotation = Quaternion.Euler(-70f, 0f, 0f);
            PipeRun("Coolant", steel, 0.05f, new Vector3(-0.38f, cy, 0f), new Vector3(-0.44f, cy, 0f), new Vector3(-0.44f, 0.05f, 0.3f));
            PipeRun("Outlet", steel, 0.05f, new Vector3(0.38f, cy, 0f), new Vector3(0.44f, cy, 0f), new Vector3(0.44f, 0.72f, 0f));

            _accent = FieldEnergyAccent.Create(_parts, transform, FieldVisualStyle.Updraft, Methane,
                new Vector3(0.44f, 0.73f, 0f), 0.3f);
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
            if (_bodyMat != null) _bodyMat.SetFloat(PulseAmpId, pulse * 0.6f);

            float work = _working ? 1f : 0.25f;
            _accent?.Tick(dt, work, 0.7f + 0.6f * work);
            _accent2?.Tick(dt, work, 0.7f + 0.6f * work);

            switch (_kind)
            {
                case BuildingStructureKind.Extractor:
                    if (_spin != null) _spin.localRotation = Quaternion.Euler(0f, t * (60f + 400f * pulse), 0f);
                    if (_drill != null)
                    {
                        var p = _drill.localPosition;
                        _drill.localPosition = new Vector3(p.x, 0.55f - 0.04f * _progress, p.z);
                    }
                    break;
                case BuildingStructureKind.Electrolyzer:
                    AnimateElectrolyzer(t);
                    break;
                case BuildingStructureKind.Combustor:
                    if (_flame != null)
                    {
                        float f = 1f + 0.1f * Mathf.Sin(t * 13f) + 0.07f * Mathf.Sin(t * 21.7f) + 0.4f * pulse;
                        _flame.localScale = new Vector3(0.2f * f, 0.2f * f, 0.03f);
                    }
                    if (_flameMat != null) _flameMat.SetColor(BaseColorId, BlueFlame * (0.75f + 0.25f * work + 0.5f * pulse));
                    break;
                case BuildingStructureKind.SabatierReactor:
                    if (_coilMats != null)
                        for (int i = 0; i < _coilMats.Length; i++)
                        {
                            if (_coilMats[i] == null) continue;
                            float wave = 0.5f + 0.5f * Mathf.Sin(t * 3f * work - i * 1.1f);
                            _coilMats[i].SetColor(BaseColorId, Heat * (0.35f + 0.65f * wave * work + 0.6f * pulse));
                        }
                    break;
            }
        }

        private void AnimateElectrolyzer(float t)
        {
            ElectrolysisFill(_progress, out float h2, out float o2);
            SetFill(_h2Fill, h2);
            SetFill(_o2Fill, o2);
            if (_ledMat != null) _ledMat.SetColor(BaseColorId, _working ? new Color(0.36f, 1f, 0.54f) : new Color(0.15f, 0.35f, 0.2f));
            if (_bubbles == null) return;
            float speed = _working ? 0.9f : 0.12f;
            for (int i = 0; i < _bubbles.Length; i++)
            {
                if (_bubbles[i] == null) continue;
                float f = Mathf.Repeat(t * speed + i * 0.37f, 1f);
                float top = 0.95f - 0.36f * (i < 4 ? h2 : o2);   // bubbles stop at the gas they feed
                var p = _bubbles[i].localPosition;
                _bubbles[i].localPosition = new Vector3(p.x, Mathf.Lerp(0.3f, top, f), p.z);
                _bubbles[i].localScale = Vector3.one * 0.035f * (1f - 0.4f * f);
            }
        }

        // Gas collects at the top of a column: the fill grows down from the column's top (y 0.95).
        private static void SetFill(Transform fill, float amount)
        {
            if (fill == null) return;
            float len = 0.36f * Mathf.Clamp01(amount);
            fill.localScale = new Vector3(0.09f, len * 0.5f, 0.09f);
            var p = fill.localPosition;
            fill.localPosition = new Vector3(p.x, 0.95f - len * 0.5f, p.z);
            fill.gameObject.SetActive(len > 0.002f);
        }

        private void PollEntity()
        {
            if (!_hasEntity || !_world.IsCreated) return;
            var em = _world.EntityManager;
            if (!em.Exists(_entity)) return;

            if (_kind == BuildingStructureKind.Extractor)
            {
                if (!em.HasComponent<CollectorData>(_entity)) return;
                var c = em.GetComponentData<CollectorData>(_entity);
                if (_lastTimer >= 0f && c.Timer < _lastTimer - 0.0001f) Flare();
                _lastTimer = c.Timer;
                _progress = Mathf.Clamp01(c.Timer * c.OutputRate);
                _working = c.OutputRate > 0f;
                return;
            }

            if (!em.HasComponent<RecipeProcessData>(_entity)) return;
            var rp = em.GetComponentData<RecipeProcessData>(_entity);
            if (rp.RecipeID < 0) { _working = false; return; }
            if (_lastProgress >= 0f && rp.Progress < _lastProgress - 0.0001f) Flare();
            _working = rp.Progress != _lastProgress;
            _lastProgress = rp.Progress;
            _progress = rp.CraftTime > 0f ? rp.Progress / rp.CraftTime : rp.Progress;
        }

        private void Flare()
        {
            _pulseElapsed = 0f;
            _accent?.Pop();
            _accent2?.Pop();
        }

        void OnDestroy() => _parts.Dispose();
    }

    /// <summary>
    /// A small "flowing energy" effect on a building: one of the shared field-concept meshes
    /// (<see cref="FieldEnergyMeshBuilder.GetShared"/>) under its own <c>FieldEnergy</c> material, scaled and placed as a
    /// child. Owns its flow clock and pop envelope, as <c>FieldWireMesh</c> does for a field tile.
    /// </summary>
    public sealed class FieldEnergyAccent
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int StyleId     = Shader.PropertyToID("_Style");
        private static readonly int FlowTimeId  = Shader.PropertyToID("_FlowTime");
        private static readonly int PulseId     = Shader.PropertyToID("_Pulse");
        private static readonly int PulseAgeId  = Shader.PropertyToID("_PulseAge");
        private static readonly int EmissionId  = Shader.PropertyToID("_Emission");

        private readonly Material _mat;
        private float _flow;
        private float _popElapsed = Mathf.Infinity;

        private FieldEnergyAccent(Material mat) { _mat = mat; }

        /// <summary>Null when the shader is missing (the building simply has no accent).</summary>
        public static FieldEnergyAccent Create(StructureParts parts, Transform parent, FieldVisualStyle style, Color color,
                                               Vector3 localPosition, float scale, Mesh mesh = null)
        {
            var shader = Shader.Find("MobileIdleBuilder/FieldEnergy");
            if (shader == null || style == FieldVisualStyle.WireGrid) return null;
            var mat = parts.Own(new Material(shader));
            mat.SetColor(BaseColorId, color);
            mat.SetFloat(StyleId, (float)style);
            mat.SetFloat(FlowTimeId, 0f);
            mat.SetFloat(PulseId, 0f);
            mat.SetFloat(PulseAgeId, 10f);
            mat.SetFloat(EmissionId, 1f);
            var t = StructureParts.AddMesh("Energy_" + style, parent, mesh != null ? mesh : FieldEnergyMeshBuilder.GetShared(style), mat, localPosition);
            t.localScale = Vector3.one * scale;
            return new FieldEnergyAccent(mat);
        }

        public void SetColor(Color c) => _mat.SetColor(BaseColorId, c);

        public void Pop() => _popElapsed = 0f;

        /// <summary>Advance the idle clock at <paramref name="speed"/> (1 = the field's pace), surging during a pop.</summary>
        public void Tick(float dt, float speed, float emission)
        {
            float pulse = 0f;
            if (!float.IsInfinity(_popElapsed))
            {
                _popElapsed += dt;
                pulse = WireBounce.Amplitude(_popElapsed, 1f, 3f);
                if (pulse <= 0.001f) { pulse = 0f; _popElapsed = Mathf.Infinity; }
            }
            _flow += dt * (speed + 2.5f * pulse);
            _mat.SetFloat(FlowTimeId, _flow);
            _mat.SetFloat(PulseId, pulse);
            _mat.SetFloat(PulseAgeId, float.IsInfinity(_popElapsed) ? 10f : _popElapsed);
            _mat.SetFloat(EmissionId, emission);
        }
    }
}
