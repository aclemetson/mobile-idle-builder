using System.Collections.Generic;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Biology's buildings as living things that show what they make (approved Blender concepts in scripts/bio_buildings/):
    /// <list type="bullet">
    /// <item><b>Anemone</b> (Organic Harvester): its arms drink from the pool, and the clear crop on top fills up.</item>
    /// <item><b>Ribosome</b> (Biosynthesizer): a strand of instructions slides through while a chain grows bead by bead.</item>
    /// <item><b>LivingCell</b> (Cell Assembler): parts drift inside a clear skin, and a new cell buds off the side.</item>
    /// <item><b>TissueMound</b> (Tissue Culture): the top cell pulls itself in two.</item>
    /// <item><b>LifeEgg</b> (Bioreactor): a young animal grows in its egg, heart beating, then leaves.</item>
    /// </list>
    /// Swaying, gulping and wobbling run in the <c>SoftBody</c> shader; this class moves the larger parts with the craft's
    /// progress and sends the product off when it finishes. The host mesh is the body that touches the ground, so hover and
    /// selection tints land on it: its base colour is white (<see cref="BodyColor"/>).
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class BioOrganismStructure : MonoBehaviour
    {
        const string ShaderName = "MobileIdleBuilder/SoftBody";
        const float  LeaveSeconds = 0.9f;

        static readonly int AccentId = Shader.PropertyToID("_Accent"), BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int FlashId = Shader.PropertyToID("_Flash"), LifeId = Shader.PropertyToID("_Life");
        static readonly int GrowId = Shader.PropertyToID("_Grow"), PulseId = Shader.PropertyToID("_Pulse");

        public static readonly Color BodyColor = Color.white;

        public static bool Handles(BuildingStructureKind kind) => kind is BuildingStructureKind.Anemone
            or BuildingStructureKind.Ribosome or BuildingStructureKind.LivingCell or BuildingStructureKind.TissueMound
            or BuildingStructureKind.LifeEgg;

        readonly StructureParts _parts = new();
        readonly List<Material> _mats = new();
        BuildingStructureKind _kind;
        Shader    _shader;
        Transform _root;                    // everything but the host; squashes when a craft finishes
        Transform _product, _second, _fill; // product: what leaves when a craft finishes
        Vector3   _productHome;             // where it last sat; fast crafts leave from here, not from mid-air
        Material  _chain, _glow, _bodyMat, _fillMat;

        CraftWatch _craft;
        float _life = 1f;

        // Phagocyte (the Demon in Biology): the sink it watches, and the vacuoles that light up as it eats.
        Entity _sink;
        World  _world;
        int    _lastEaten = -1, _previewEaten, _nextVacuole;
        readonly List<Transform> _vacuoles = new();
        readonly List<Vector3>   _vacuoleHome = new();
        readonly List<float>     _vacuoleSize = new();
        readonly List<Material>  _vacuoleGlow = new();
        float[] _vacuolePulse = System.Array.Empty<float>();
        float  _since = Mathf.Infinity;     // seconds since a craft finished

        static Color Hex(int rgb) => EnergyMeshBuilder.Hex(rgb);

        public void Initialize(Entity entity, BuildingStructureKind kind, Color fieldColor)
        {
            _kind   = kind;
            _craft  = new CraftWatch(entity);
            _shader = Shader.Find(ShaderName);
            if (_shader == null) { GameLogger.Warning("[BioOrganism] SoftBody shader missing."); return; }

            _root = new GameObject("Organism").transform;
            _root.SetParent(transform, false);
            switch (kind)
            {
                case BuildingStructureKind.Anemone:     BuildAnemone();  break;
                case BuildingStructureKind.Ribosome:    BuildRibosome(); break;
                case BuildingStructureKind.LivingCell:  BuildCell();     break;
                case BuildingStructureKind.TissueMound: BuildTissue();   break;
                case BuildingStructureKind.LifeEgg:     BuildEgg();      break;
            }
            SetFieldColor(fieldColor);
            AddShadow(1.25f);
        }

        /// <summary>
        /// Maxwell's Demon in a living world: a <b>Phagocyte</b>, a giant clear cell that engulfs the spare items
        /// (approved concept A, scripts/bio_demon_concepts/). Its meshes are in footprint units, so the host is scaled by
        /// the whole footprint, not by one cell. It gulps and lights a vacuole each time the sink takes an item.
        /// </summary>
        public void InitializeSink(Entity entity)
        {
            _kind   = BuildingStructureKind.Phagocyte;
            _sink   = entity;
            _world  = entity == Entity.Null ? null : World.DefaultGameObjectInjectionWorld;
            _craft  = new CraftWatch(Entity.Null);
            _shader = Shader.Find(ShaderName);
            if (_shader == null) { GameLogger.Warning("[BioOrganism] SoftBody shader missing."); return; }

            _root = new GameObject("Organism").transform;
            _root.SetParent(transform, false);
            BuildPhagocyte();
            AddShadow(1.05f);
        }

        void AddShadow(float size)
        {
            var shadow = Material(("_Mode", 2f), ("_SrcBlend", 5f), ("_DstBlend", 10f), ("_ZWrite", 0f));   // alpha blend
            shadow.renderQueue = 3050;   // over the tiles
            var t = StructureParts.AddMesh("Shadow", transform, BioBodies.Get("shadow"), shadow, new Vector3(0.03f, 0.008f, -0.02f));
            t.localScale = Vector3.one * size;
        }

        /// <summary>Preview without ECS (dev scene): the Phagocyte eats <paramref name="items"/> this frame.</summary>
        public void PreviewEat(int items) => _previewEaten += Mathf.Max(0, items);

        /// <summary>The Organic Harvester takes its pool's colour (fields can spawn after the building on load).</summary>
        public void SetFieldColor(Color color)
        {
            if (_kind != BuildingStructureKind.Anemone || _bodyMat == null) return;
            _bodyMat.SetColor(AccentId, color);
            _fillMat.SetColor(AccentId, color);
            SetSkin(_skinMat, Color.Lerp(color, Color.white, 0.45f), color);
        }

        /// <summary>Preview without ECS (dev scene): craft progress 0..1, whether it is working, and whether a craft just finished.</summary>
        public void SetPreviewState(float progress, bool working, bool finished)
        {
            _craft.Set(progress, working);
            if (finished) _since = 0f;
        }

        // ── Parts ─────────────────────────────────────────────────────────────

        Material _skinMat;

        Material Material(params (string name, float value)[] set)
        {
            var m = _parts.Own(new Material(_shader));
            foreach (var (name, value) in set) m.SetFloat(name, value);
            _mats.Add(m);
            return m;
        }

        Material Host(string mesh, params (string, float)[] set)
        {
            GetComponent<MeshFilter>().sharedMesh = BioBodies.Get(mesh);
            var r = GetComponent<MeshRenderer>();
            StructureParts.Plain(r);
            return r.sharedMaterial = Material(set);
        }

        Transform Part(string mesh, Vector3 at, Material mat, Transform parent = null) =>
            StructureParts.AddMesh(mesh, parent != null ? parent : _root, BioBodies.Get(mesh), mat, at);

        static void SetSkin(Material m, Color edge, Color body)
        {
            m.SetColor("_Edge", edge);
            m.SetColor(BaseColorId, body);
        }

        // Drawn twice, depth first, so a clear skin never shows its own far side.
        Transform Skin(string mesh, Vector3 at, int edge, int body, float clear, float rim, float wobble = 0f, Transform parent = null)
        {
            var depth = Material(("_ColorMask", 0f), ("_Wobble", wobble));
            depth.renderQueue = 3140;
            _skinMat = Material(("_Mode", 1f), ("_SrcBlend", 5f), ("_DstBlend", 10f), ("_ZWrite", 0f), ("_Clear", clear), ("_Rim", rim), ("_Wobble", wobble));
            _skinMat.renderQueue = 3150;
            SetSkin(_skinMat, Hex(edge), Hex(body));
            var t = Part(mesh, at, depth, parent);
            t.GetComponent<MeshRenderer>().sharedMaterials = new[] { depth, _skinMat };
            return t;
        }

        void Glow(Vector3 at, float size, int color, float alpha, Transform parent = null)
        {
            var shader = Shader.Find("MobileIdleBuilder/EnergyGlow");
            if (shader == null) return;
            var b = new EnergyMeshBuilder();
            b.Card(Vector3.zero, size, Hex(color), alpha);
            _glow = _parts.Own(new Material(shader));
            StructureParts.AddMesh("Glow", parent != null ? parent : _root, _parts.Own(b.ToMesh("BioGlow")), _glow, at);
        }

        // ── The five organisms ────────────────────────────────────────────────

        void BuildAnemone()
        {
            _bodyMat = Host("anemone_body", ("_Sway", 0.05f), ("_Gulp", 0.75f));
            _fillMat = Material(("_Wobble", 0.01f));
            _fill = Part("anemone_nectar", new Vector3(0f, 0.57f, 0f), _fillMat);
            Skin("bubble", new Vector3(0f, 0.6f, 0f), 0xD8FF8A, 0xA6E83C, 0.08f, 0.8f, 0.006f).localScale = new Vector3(0.39f, 0.41f, 0.39f);
        }

        void BuildRibosome()
        {
            Host("ribosome_small", ("_Sway", 0.02f));
            _second = Part("ribosome_big", new Vector3(0f, 0.5f, 0f), Material(("_Wobble", 0.006f)));
            Part("ribosome_strand", Vector3.zero, Material(("_Bands", 13f)));
            _chain = Material();
            _product = Part("ribosome_chain", new Vector3(0f, 0.66f, 0f), _chain);
        }

        void BuildCell()
        {
            Host("cell_feet", ("_Sway", 0.06f), ("_SwaySpeed", 1f));
            Part("cell_core", new Vector3(0f, 0.42f, 0f), Material(("_Drift", 0.018f)));
            Part("cell_mito", new Vector3(0f, 0.42f, 0f), Material(("_Drift", 0.032f)));
            Glow(new Vector3(0.03f, 0.44f, 0f), 0.5f, 0x7B5BE0, 0.25f);
            Skin("cell_wall", new Vector3(0f, 0.41f, 0f), 0x8CFFF0, 0x23A79E, 0.07f, 0.85f, 0.016f);

            _product = new GameObject("Bud").transform;
            _product.SetParent(_root, false);
            _product.localPosition = new Vector3(0.29f, 0.62f, -0.1f);
            Skin("bubble", Vector3.zero, 0x8CFFF0, 0x23A79E, 0.12f, 0.9f, 0.01f, _product).localScale = Vector3.one * 0.3f;
            Part("bubble", Vector3.zero, Material(("_Flash", 0f)), _product).localScale = Vector3.one * 0.12f;
            _product.GetChild(1).GetComponent<MeshRenderer>().sharedMaterial.SetColor(BaseColorId, Hex(0x7B5BE0));
        }

        void BuildTissue()
        {
            Host("tissue_base", ("_Sway", 0.02f));
            Part("tissue_cores", Vector3.zero, Material(("_Drift", 0.008f)));
            Skin("tissue_skin", Vector3.zero, 0xFFC4D8, 0xFF5C94, 0.2f, 0.95f, 0.007f);
            _second  = TopCell("CellA");
            _product = TopCell("CellB");
        }

        Transform TopCell(string cellName)
        {
            var t = new GameObject(cellName).transform;
            t.SetParent(_root, false);
            t.localPosition = new Vector3(0f, 0.53f, 0f);
            Skin("bubble", Vector3.zero, 0xFFE9B0, 0xFF8A6C, 0.25f, 0.95f, 0.008f, t).localScale = Vector3.one * 0.26f;
            Part("tissue_thread", Vector3.zero, Material(), t).localRotation = Quaternion.Euler(0f, -50f, 0f);
            return t;
        }

        void BuildEgg()
        {
            Host("egg_petals", ("_Sway", 0.014f), ("_SwaySpeed", 1.1f));
            Glow(new Vector3(0f, 0.5f, 0f), 1.15f, 0xFFB040, 0.3f);
            _product = new GameObject("Young").transform;
            _product.SetParent(_root, false);
            _product.localPosition = new Vector3(0f, 0.54f, -0.02f);
            Part("egg_young", Vector3.zero, Material(("_Sway", 0.022f), ("_SwaySpeed", 2.6f)), _product);
            Glow(new Vector3(0.08f, 0.18f, -0.02f), 0.22f, 0xFF2E4A, 0.8f, _product);
            Skin("bubble", new Vector3(0f, 0.53f, 0f), 0xFFE9A8, 0xF2A93B, 0.12f, 0.85f, 0.003f).localScale = new Vector3(0.64f, 0.78f, 0.64f);
        }

        // Footprint units (1 = the whole footprint). Mesh heights match scripts/bio_buildings/build_meshes.py phagocyte().
        void BuildPhagocyte()
        {
            // No _Gulp: on a pad merged from many parts it throws the joins out into spikes.
            Host("phago_pad", ("_Sway", 0.012f), ("_SwaySpeed", 0.8f));
            Part("phago_core", new Vector3(0f, 0.19f, 0f), Material(("_Drift", 0.006f)));
            Part("phago_mito", new Vector3(0f, 0.15f, 0f), Material(("_Drift", 0.01f)));
            Glow(new Vector3(-0.09f, 0.2f, 0.075f), 0.32f, 0x7B5BE0, 0.22f);

            // Vacuoles: clear sacs holding what it ate, each in an item colour (glucose, protein, nucleic acid, membrane).
            (Vector3 at, float r, int edge, int body)[] vac =
            {
                (new Vector3(0.14f, 0.15f, -0.09f), 0.075f, 0xC9F78A, 0xA6E83C),
                (new Vector3(0.06f, 0.21f, 0.15f),  0.06f,  0xFFC49A, 0xFF9A5C),
                (new Vector3(-0.19f, 0.125f, -0.14f), 0.055f, 0xA8E4FF, 0x5CC8FF),
                (new Vector3(0.21f, 0.11f, 0.09f),  0.05f,  0xFFE79A, 0xFFD65C),
            };
            foreach (var (at, r, edge, body) in vac)
            {
                var v = new GameObject("Vacuole").transform;
                v.SetParent(_root, false);
                v.localPosition = at;
                var sac = Skin("bubble", Vector3.zero, edge, body, 0.12f, 0.7f, 0.004f, v);
                sac.localScale = Vector3.one * (2f * r);
                // Drawn before the cell wall: the wall's depth pass would hide them otherwise.
                var sacMats = sac.GetComponent<MeshRenderer>().sharedMaterials;
                sacMats[0].renderQueue = 3120;
                sacMats[1].renderQueue = 3130;
                Glow(Vector3.zero, 2.4f * r, body, 0.55f, v);
                _vacuoles.Add(v);
                _vacuoleHome.Add(at);
                _vacuoleSize.Add(1f);
                _vacuoleGlow.Add(_glow);
            }
            _vacuolePulse = new float[_vacuoles.Count];

            Skin("phago_wall", new Vector3(0f, 0.14f, 0f), 0xA8FFF0, 0x1FA894, 0.06f, 0.85f, 0.005f);
        }

        // Items the sink took since the last frame (0 on the first read, so a loaded save doesn't gulp).
        int PollEaten()
        {
            if (_previewEaten > 0) { int n = _previewEaten; _previewEaten = 0; return n; }
            if (_world == null || !_world.IsCreated) return 0;
            var em = _world.EntityManager;
            if (!em.Exists(_sink) || !em.HasComponent<SinkActivity>(_sink)) return 0;
            int total = em.GetComponentData<SinkActivity>(_sink).Burned;
            int delta = _lastEaten < 0 ? 0 : Mathf.Max(0, total - _lastEaten);
            _lastEaten = total;
            return delta;
        }

        void UpdatePhagocyte(float dt, float t)
        {
            int eaten = PollEaten();
            if (eaten > 0)
            {
                if (_since > 0.5f) _since = 0f;   // a gulp, not a stutter when many arrive at once
                for (int i = 0; i < Mathf.Min(eaten, _vacuoles.Count); i++)
                {
                    _vacuolePulse[_nextVacuole] = 1f;
                    _nextVacuole = (_nextVacuole + 1) % _vacuoles.Count;
                }
            }
            for (int i = 0; i < _vacuoles.Count; i++)
            {
                _vacuolePulse[i] *= Mathf.Exp(-dt / 0.6f);
                float p = _vacuolePulse[i];
                var bob = new Vector3(Mathf.Sin(t * 0.5f + i * 2.1f), Mathf.Sin(t * 0.37f + i * 1.3f) * 0.6f, Mathf.Cos(t * 0.43f + i * 1.7f)) * 0.012f;
                _vacuoles[i].localPosition = _vacuoleHome[i] + bob;
                _vacuoles[i].localScale = Vector3.one * (_vacuoleSize[i] * (1f + 0.3f * p));
                if (_vacuoleGlow[i] != null) _vacuoleGlow[i].SetFloat(PulseId, 1.4f * p);
            }
        }

        // ── Motion ────────────────────────────────────────────────────────────

        void Update()
        {
            if (_root == null) return;
            if (_kind == BuildingStructureKind.Phagocyte)
            {
                // Always alive (it never crafts); a gulp is a gentler squash than a finished craft.
                float dtp = Time.deltaTime, tp = Time.time;
                _since += dtp;
                UpdatePhagocyte(dtp, tp);
                float gulp = _since < 1.5f ? WireBounce.Amplitude(_since, 1f, 4f) : 0f;
                foreach (var m in _mats) { m.SetFloat(FlashId, gulp * 0.35f); m.SetFloat(LifeId, 1f); }
                float sq = 0.01f * Mathf.Sin(tp * 1.1f) - (_since < 1.5f ? 0.05f * gulp * Mathf.Cos(_since * 12f) : 0f);
                _root.localScale = new Vector3(1f - sq * 0.5f, 1f + sq, 1f - sq * 0.5f);
                return;
            }
            if (_craft.Poll()) _since = 0f;
            float progress = _craft.Progress;
            float dt = Time.deltaTime, t = Time.time + transform.position.x * 1.7f;
            _since += dt;
            _life = Mathf.MoveTowards(_life, _craft.Working ? 1f : 0f, dt * 1.5f);

            float pop = _since < 2f ? WireBounce.Amplitude(_since, 1f, 4f) : 0f;
            foreach (var m in _mats) { m.SetFloat(FlashId, pop * 0.6f); m.SetFloat(LifeId, _life); }

            // Breathing, and a squash that springs back when a craft finishes.
            float squash = 0.015f * Mathf.Sin(t * 1.8f) * (0.4f + 0.6f * _life) - (_since < 2f ? 0.14f * pop * Mathf.Cos(_since * 16f) : 0f);
            _root.localScale = new Vector3(1f - squash * 0.5f, 1f + squash, 1f - squash * 0.5f);

            float leave = Mathf.Clamp01(_since / LeaveSeconds);   // 1 = gone, the next one is growing
            switch (_kind)
            {
                case BuildingStructureKind.Anemone:
                    float full = leave < 0.35f ? 1f - leave / 0.35f : progress;
                    _fill.localScale = Vector3.one * Mathf.Lerp(0.35f, 1.1f, full);
                    _fill.localPosition = new Vector3(0f, Mathf.Lerp(0.49f, 0.57f, full), 0f);
                    break;

                case BuildingStructureKind.Ribosome:
                    _second.localPosition = new Vector3(0f, 0.5f + 0.014f * Mathf.Sin(t * 5f) * _life, 0f);   // clamps the strand
                    _chain.SetFloat(GrowId, leave < 1f ? 2f : progress * 1.06f - 0.03f);
                    Leave(leave, new Vector3(0f, 0.66f, 0f), 1f);
                    break;

                case BuildingStructureKind.LivingCell:
                    Leave(leave, new Vector3(0.29f, 0.62f, -0.1f) * Mathf.Lerp(0.8f, 1f, progress), Mathf.SmoothStep(0f, 1f, progress));
                    break;

                case BuildingStructureKind.TissueMound:
                    float apart = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.2f, 0.95f, progress));
                    if (leave < 1f) apart = 1f - Mathf.SmoothStep(0f, 1f, leave);
                    var dir = new Vector3(0.08f, -0.015f, -0.065f) * apart;
                    _second.localPosition = new Vector3(0f, 0.53f, 0f) - dir;
                    Leave(leave, new Vector3(0f, 0.53f, 0f) + (leave < 1f ? new Vector3(0.08f, -0.015f, -0.065f) : dir), apart < 0.02f ? 0.96f : 1f);
                    break;

                case BuildingStructureKind.LifeEgg:
                    float beat = Mathf.Repeat(t * 1.25f, 1f);
                    float thump = Mathf.Exp(-beat * 9f) + 0.6f * Mathf.Exp(-Mathf.Abs(beat - 0.28f) * 18f);
                    if (_glow != null) _glow.SetFloat(PulseId, thump * (0.4f + _life) - 0.4f);
                    Leave(leave, new Vector3(0f, 0.54f + 0.008f * Mathf.Sin(t * 1.3f), -0.02f), Mathf.Lerp(0.42f, 1f, progress) * (1f + 0.012f * thump));
                    _product.localRotation = Quaternion.Euler(0f, 6f * Mathf.Sin(t * 0.7f), 4f * Mathf.Sin(t * 0.9f));
                    break;
            }
        }

        // The finished product floats up and away; otherwise the part sits at home at its grown size.
        void Leave(float leave, Vector3 home, float grown)
        {
            if (leave >= 1f)
            {
                _product.localPosition = _productHome = home;
                _product.localScale = Vector3.one * Mathf.Max(0.001f, grown);
                return;
            }
            _product.localPosition = _productHome + new Vector3(0f, 0.75f * leave * leave, 0f);
            _product.localScale = Vector3.one * Mathf.Max(0.001f, 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.35f, 1f, leave)));
        }

        void OnDestroy() => _parts.Dispose();
    }
}
