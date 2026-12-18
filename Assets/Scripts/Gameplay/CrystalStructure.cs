using System.Collections.Generic;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Chemistry's buildings as growing crystals (picked 2026-12-04, concepts in scripts/chem_matter/): each is a different
    /// mineral doing its own reaction. Light climbs the crystals as a craft goes on, and the finished product, drawn as on
    /// the streams, floats off. The host mesh is the crystal that touches the ground, so hover and selection tints land on
    /// it: its base colour is white (<see cref="BodyColor"/>).
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class CrystalStructure : MonoBehaviour
    {
        const float LeaveSeconds = 0.9f;

        static readonly int ChargeId = Shader.PropertyToID("_Charge"), FlashId = Shader.PropertyToID("_Flash");
        static readonly int LifeId = Shader.PropertyToID("_Life"), PulseId = Shader.PropertyToID("_Pulse");
        static readonly int TintId = Shader.PropertyToID("_BaseColor");
        static readonly Dictionary<string, Mesh> s_Meshes = new();
        static readonly Color LoopRunning = Hex(0x7CFF9A), LoopIdle = Hex(0xFFB340);   // Storage's ring
        const float FlareGap = 0.35f, HeatFollow = 1.5f, ProductCheckSeconds = 0.5f;

        public static readonly Color BodyColor = Color.white;

        public static bool Handles(BuildingStructureKind kind) => kind is BuildingStructureKind.Spring
            or BuildingStructureKind.Extractor or BuildingStructureKind.ReactionFlask or BuildingStructureKind.Electrolyzer
            or BuildingStructureKind.Combustor or BuildingStructureKind.SabatierReactor or BuildingStructureKind.Photobioreactor
            or BuildingStructureKind.SaltCubes or BuildingStructureKind.Honeycomb or BuildingStructureKind.CarbonRing
            or BuildingStructureKind.Storage or BuildingStructureKind.Calorimeter;

        sealed class Product
        {
            public Transform Anchor;
            public Vector3   Home;
            public float     From;    // craft progress at which it starts to form
        }

        readonly StructureParts   _parts = new();
        readonly List<Material>   _mats = new();
        readonly List<Product>    _products = new();
        readonly List<GameObject> _arcs = new();
        BuildingStructureKind _kind;
        Shader     _shader;
        CraftWatch _craft;
        Material   _glow;
        Transform  _mover, _orbit, _fieldGlow;
        FieldEnergyAccent _energy;
        Color _field;
        float _life = 1f, _charge, _since = Mathf.Infinity;

        World    _world;
        Entity   _entity;
        Material _water;
        SinkFeeds _feeds;
        int _partedFor;
        int      _burned = -1, _productA = -1, _productB = -1;
        float    _burnRate, _nextProductCheck;

        /// <summary><paramref name="outputDir"/>: the side a Spring's stream leaves by (0 N, 1 E, 2 S, 3 W), and
        /// <paramref name="water"/> the streams' own material, so a Spring's water runs on into them and the streams a
        /// Calorimeter takes run on into its fire.</summary>
        public void Initialize(Entity entity, BuildingStructureKind kind, Color fieldColor, int outputDir = 2, Material water = null)
        {
            _entity = entity;
            _world  = entity == Entity.Null ? null : World.DefaultGameObjectInjectionWorld;
            _water  = water;
            _kind   = kind;
            _field  = fieldColor;
            _craft  = new CraftWatch(entity);
            _shader = Shader.Find("MobileIdleBuilder/Crystal");
            if (_shader == null) { GameLogger.Warning("[Crystal] Shader missing."); return; }
            switch (kind)
            {
                case BuildingStructureKind.Spring:          BuildSpring(outputDir); break;
                case BuildingStructureKind.Extractor:       BuildExtractor();       break;
                case BuildingStructureKind.ReactionFlask:   BuildSynthesizer();     break;
                case BuildingStructureKind.Electrolyzer:    BuildElectrolyzer();    break;
                case BuildingStructureKind.Combustor:       BuildCombustor();       break;
                case BuildingStructureKind.SabatierReactor: BuildSabatier();        break;
                case BuildingStructureKind.Photobioreactor: BuildFan();             break;
                case BuildingStructureKind.SaltCubes:       BuildCubes();           break;
                case BuildingStructureKind.Honeycomb:       BuildHoneycomb();       break;
                case BuildingStructureKind.CarbonRing:      BuildCarbonRing();      break;
                case BuildingStructureKind.Storage:         BuildStorage();         break;
                case BuildingStructureKind.Calorimeter:     BuildCalorimeter();     break;
            }
        }

        /// <summary>What it makes: one item, or two for a building that splits things.</summary>
        public void SetProducts(params ItemSO[] items)
        {
            for (int i = 0; i < _products.Count; i++)
            {
                var anchor = _products[i].Anchor;
                for (int c = anchor.childCount - 1; c >= 0; c--) Destroy(anchor.GetChild(c).gameObject);
                if (i < items.Length && items[i] != null) BeltItemVisuals.TryCreate(items[i], anchor);
            }
        }

        /// <summary>Preview without ECS (dev scene): craft progress 0..1, whether it is working, and whether a craft just finished.</summary>
        public void SetPreviewState(float progress, bool working, bool finished)
        {
            _craft.Set(progress, working);
            if (finished) Finish();
        }

        /// <summary>An Extractor placed before its field had spawned takes the field's colour late.</summary>
        public void SetFieldColor(Color color)
        {
            if (_kind != BuildingStructureKind.Extractor) return;
            _field = color;
            _energy?.SetColor(color);
            if (_fieldGlow != null) Destroy(_fieldGlow.gameObject);
            _fieldGlow = FieldGlow();
        }

        // ── The real building ─────────────────────────────────────────────────

        void Watch(float dt)
        {
            if (_world == null || !_world.IsCreated || !_world.EntityManager.Exists(_entity)) return;   // dev scene: SetPreviewState
            var em = _world.EntityManager;
            switch (_kind)
            {
                case BuildingStructureKind.Spring:      _craft.Set(1f, true);  break;
                case BuildingStructureKind.Storage:     WatchLoop(em);         break;
                case BuildingStructureKind.Calorimeter: WatchBurning(em, dt);  break;
                default:
                    if (_craft.Poll()) Finish();
                    WatchProducts(em);
                    break;
            }
        }

        // Storage fills with light as its loop fills; the ring is green while the loop runs a complete cycle.
        void WatchLoop(EntityManager em)
        {
            if (!em.HasComponent<StorageStatus>(_entity)) return;
            var status = em.GetComponentData<StorageStatus>(_entity);
            int have = 0, want = 0;
            if (em.HasBuffer<StorageLoopCount>(_entity))
                foreach (var row in em.GetBuffer<StorageLoopCount>(_entity, true))
                {
                    have += Mathf.Min(row.Have, row.Want);
                    want += row.Want;
                }
            _craft.Set(LoopFill(have, want), status.Closed != 0);
            bool running = status.Closed != 0 && status.Cycle > 0 && status.OverList == 0;
            if (_glow != null) _glow.SetColor(TintId, running ? LoopRunning : LoopIdle);
        }

        public static float LoopFill(int have, int want) => want <= 0 ? 0f : Mathf.Clamp01((float)have / want);

        // The Calorimeter heats up with its burn rate and flares as it burns.
        void WatchBurning(EntityManager em, float dt)
        {
            if (dt <= 0f || !em.HasComponent<SinkActivity>(_entity)) return;
            int burned = em.GetComponentData<SinkActivity>(_entity).Burned;
            int now = _burned < 0 ? 0 : Mathf.Max(0, burned - _burned);   // a loaded save doesn't flare
            _burned = burned;
            _burnRate = Mathf.Lerp(_burnRate, now / dt, 1f - Mathf.Exp(-HeatFollow * dt));
            float heat = CalorimeterStructure.HeatFromRate(_burnRate);
            _craft.Set(heat, heat > 0.02f);
            if (now > 0 && _since > FlareGap) Finish();
        }

        void WatchProducts(EntityManager em)
        {
            if (_products.Count == 0 || Time.time < _nextProductCheck) return;
            _nextProductCheck = Time.time + ProductCheckSeconds;
            if (!em.HasBuffer<RecipeOutputSlot>(_entity)) return;
            var made = em.GetBuffer<RecipeOutputSlot>(_entity, true);
            int a = made.Length > 0 ? made[0].ItemID : -1, b = made.Length > 1 ? made[1].ItemID : -1;
            if (a == _productA && b == _productB) return;
            _productA = a;
            _productB = b;
            SetProducts(ItemDatabase.GetStatic(a), ItemDatabase.GetStatic(b));
        }

        void Finish()
        {
            _since = 0f;
            _energy?.Pop();
            // The crystal flashes a growth stage: a glassy tink, shared by every crystal (rate-limited, SfxCatalog).
            if (_kind != BuildingStructureKind.Calorimeter) Sfx.Play(SfxId.CrystalGrow);
        }

        // ── Parts ─────────────────────────────────────────────────────────────

        static Mesh Shared(string key, int seed, System.Action<CrystalMeshBuilder> build)
        {
            if (s_Meshes.TryGetValue(key, out var m) && m != null) return m;
            var b = new CrystalMeshBuilder(seed);
            build(b);
            m = b.ToMesh("Crystal_" + key);
            m.hideFlags = HideFlags.DontSave;
            return s_Meshes[key] = m;
        }

        Material Stone(params (string name, float value)[] set)
        {
            var m = _parts.Own(new Material(_shader));
            foreach (var (name, value) in set) m.SetFloat(name, value);
            _mats.Add(m);
            return m;
        }

        void Host(int seed, System.Action<CrystalMeshBuilder> build, params (string, float)[] set)
        {
            GetComponent<MeshFilter>().sharedMesh = Shared(_kind.ToString(), seed, build);
            var r = GetComponent<MeshRenderer>();
            StructureParts.Plain(r);
            r.sharedMaterial = Stone(set);
        }

        Transform Part(string part, int seed, Vector3 at, System.Action<CrystalMeshBuilder> build) =>
            StructureParts.AddMesh(part, transform, Shared(_kind + part, seed, build), Stone(), at);

        Transform Light(string part, System.Action<EnergyMeshBuilder> build, Vector3 at = default)
        {
            var shader = Shader.Find("MobileIdleBuilder/EnergyGlow");
            if (shader == null) return null;
            var b = new EnergyMeshBuilder();
            build(b);
            if (_glow == null) { _glow = _parts.Own(new Material(shader)); _glow.SetFloat("_Breathe", 0.08f); }
            return StructureParts.AddMesh(part, transform, _parts.Own(b.ToMesh(part)), _glow, at);
        }

        void AddProduct(float x, float y, float z, float from = 0.1f)
        {
            var t = new GameObject("Product").transform;
            t.SetParent(transform, false);
            t.localPosition = new Vector3(x, y, z);
            t.localScale = Vector3.zero;
            _products.Add(new Product { Anchor = t, Home = t.localPosition, From = from });
        }

        static Color Hex(int rgb) => EnergyMeshBuilder.Hex(rgb);
        static Vector3 V(float x, float y, float z) => new(x, y, z);
        static Vector3[] Ring(float radius, float y, int count, float turn) => CrystalMeshBuilder.Ring(radius, y, count, turn);

        // ── The twelve buildings ──────────────────────────────────────────────

        void BuildSpring(int outputDir)
        {
            // Built for a stream leaving by the south side, then turned.
            transform.localRotation = Quaternion.Euler(0f, (outputDir - 2) * 90f, 0f);
            Host(11, b =>
            {
                b.Bed(0x0B4A63, 0x8CF2EE, 0.4f, gap: -Mathf.PI / 2f);
                foreach (var p in Ring(0.41f, 0f, 9, 0.35f))
                    if (p.z > -0.2f)
                        b.Shard(p, V(p.x * 0.7f, 1f, p.z * 0.7f), 0.28f + 0.3f * (p.z + 0.2f) + b.Range(-0.05f, 0.08f), 0.08f, 0x0B4A63, 0x8CF2EE);
            });
            Light("Glow", b => b.GroundGlow(V(0f, 0.01f, 0f), 1.3f, Hex(0x57C8F2), 0.2f));
            // The water is the Spring's own, as it already runs into the streams; its stones stay hidden.
            var mat = _water;
            if (mat == null)
            {
                var water = Shader.Find("MobileIdleBuilder/StreamWater");
                if (water == null) return;
                mat = _parts.Own(new Material(water));
                mat.SetFloat("_CellSize", 1f);
            }
            var pool = new GameObject("Water", typeof(MeshFilter), typeof(MeshRenderer));
            pool.transform.SetParent(transform, false);
            pool.AddComponent<SpringStructure>().Initialize(2, Color.white, mat);
            pool.GetComponent<MeshRenderer>().enabled = false;
        }

        void BuildExtractor()
        {
            Host(12, b => b.Bed(0x123A44, 0x4FC7B0));
            _mover = Part("Drill", 3, V(0f, 0.66f, 0f), b =>
            {
                b.Shard(Vector3.zero, Vector3.up, 0.34f, 0.12f, 0x1F8C74, 0xE6FFF4, 6, 0.6f);
                b.Shard(Vector3.zero, Vector3.down, 0.5f, 0.12f, 0x1F8C74, 0xB8FFE2, 6, 0.85f);
            });
            _orbit = Part("Bits", 5, V(0f, 0.3f, 0f), b =>
            {
                for (int i = 0; i < 4; i++)
                {
                    float a = i * 1.7f;
                    b.Gem(V(0.27f * Mathf.Cos(a), 0.09f * i, 0.27f * Mathf.Sin(a)), 0.035f, 0.055f, 0x0F5A50, 0x8CFFD0, 4);
                }
            });
            _fieldGlow = FieldGlow();
            _energy = FieldEnergyAccent.Create(_parts, transform, FieldVisualStyle.Fountain, _field, V(0f, 0.13f, 0f), 0.7f);
            AddProduct(0f, 0.3f, -0.3f, 0.5f);
        }

        Transform FieldGlow() => Light("Glow", b =>
        {
            b.Card(V(0f, 0.2f, -0.04f), 0.28f, _field, 0.8f);
            b.GroundGlow(V(0f, 0.01f, 0f), 1.4f, _field, 0.35f);
        });

        void BuildSynthesizer()
        {
            Host(13, b =>
            {
                b.Bed(0x173E9C, 0x9BE4FF);
                foreach (var p in Ring(0.25f, 0.03f, 6, 0.52f))
                    b.Shard(p, V(p.x * 0.95f, 1f, p.z * 0.95f), p.z < -0.05f ? b.Range(0.2f, 0.26f) : b.Range(0.55f, 0.7f), 0.075f, 0x173E9C, 0x9BE4FF);
            }, ("_Grow", 0.25f));
            Light("Glow", b =>
            {
                b.Card(V(0f, 0.5f, 0.06f), 0.7f, Hex(0x6FD9FF), 0.22f);
                b.GroundGlow(V(0f, 0.01f, 0f), 1.4f, Hex(0x57B8F2), 0.35f);
            });
            AddProduct(0f, 0.52f, -0.03f);
        }

        void BuildElectrolyzer()
        {
            Host(14, b =>
            {
                b.Bed(0x173E9C, 0x7FC8FF);
                for (int x = -1; x <= 1; x += 2)
                {
                    float s = x < 0 ? 1f : 0.72f;
                    int lo = x < 0 ? 0x5A78C8 : 0x8C1830, hi = x < 0 ? 0xFFFFFF : 0xFF7466;   // hydrogen, oxygen
                    b.Shard(V(x * 0.2f, 0.02f, 0.03f), V(x * 0.16f, 1f, 0f), 0.88f * s, 0.11f, lo, hi);
                    b.Shard(V(x * 0.31f, 0.02f, -0.04f), V(x * 0.5f, 1f, -0.1f), 0.46f * s, 0.07f, lo, hi);
                    b.Shard(V(x * 0.22f, 0.02f, 0.17f), V(x * 0.4f, 1f, 0.2f), 0.55f * s, 0.07f, lo, hi);
                }
            }, ("_Grow", 0.12f));
            Light("Glow", b =>
            {
                b.Card(V(0f, 0.35f, 0f), 0.45f, Hex(0x6FD9FF), 0.25f);
                b.GroundGlow(V(0f, 0.01f, 0f), 1.4f, Hex(0x6FD9FF), 0.3f);
            });
            var rng = new System.Random(4);
            for (int i = 0; i < 4; i++)
            {
                var arc = Light("Arc", b =>
                {
                    for (int line = 0; line < 2; line++)
                    {
                        var pts = new List<Vector3>();
                        for (int k = 0; k <= 8; k++)
                        {
                            float jag = k is 0 or 8 ? 0f : 0.14f * ((float)rng.NextDouble() - 0.5f);
                            pts.Add(V(Mathf.Lerp(-0.14f, 0.14f, k / 8f), 0.28f + 0.17f * line + jag, -0.07f));
                        }
                        b.Path(pts, 0.035f, Hex(0x8FDFFF), 0.7f, 0.7f, 1f, 1f, taper: false);
                    }
                });
                if (arc != null) _arcs.Add(arc.gameObject);
            }
            AddProduct(-0.34f, 1f, 0f, 0.3f);
            AddProduct(0.33f, 0.8f, 0f, 0.3f);
        }

        void BuildCombustor()
        {
            Host(15, b =>
            {
                b.Bed(0x1A1018, 0x7A3A34);
                foreach (var p in Ring(0.17f, 0.03f, 7, 0.3f))
                    b.Shard(p, V(p.x * 1.5f, 1f, p.z * 1.5f), b.Range(0.42f, 0.62f) - (p.z < -0.05f ? 0.16f : 0f), 0.075f, 0xB3140F, 0xFFB63A, 6, 0.5f);
                b.Shard(V(0f, 0.03f, 0.02f), V(0.04f, 1f, 0f), 0.86f, 0.12f, 0xD82A12, 0xFFE88A, 6, 0.5f);
            }, ("_Grow", 0.2f), ("_Wave", 0.02f));
            Light("Glow", b =>
            {
                b.Card(V(0f, 0.42f, 0.06f), 0.95f, Hex(0xFF6A1F), 0.3f);
                b.GroundGlow(V(0f, 0.01f, 0f), 1.6f, Hex(0xFF6A1F), 0.6f);
            });
            _energy = FieldEnergyAccent.Create(_parts, transform, FieldVisualStyle.Updraft, Hex(0xFF8A3A), V(0f, 0.35f, 0f), 0.75f);
            AddProduct(0f, 1.02f, 0f, 0.7f);
        }

        void BuildSabatier()
        {
            Host(16, b =>
            {
                b.Bed(0x6B2410, 0xFFB48A);
                for (int x = -1; x <= 1; x += 2)
                {
                    b.Shard(V(x * 0.33f, 0.02f, 0.04f), V(-x * 0.16f, 1f, 0f), 0.5f, 0.09f, 0x6B2410, 0xFFB48A, flat: true);
                    b.Shard(V(x * 0.27f, 0.44f, 0.04f), V(-x * 0.85f, 1f, 0f), 0.37f, 0.085f, 0xB85A30, 0xFFE0C8);
                    b.Shard(V(x * 0.3f, 0.02f, 0.2f), V(x * 0.1f, 1f, 0.2f), 0.4f, 0.07f, 0x6B2410, 0xFFB48A);
                }
            });
            Light("Glow", b =>
            {
                b.Card(V(0f, 0.38f, 0f), 0.6f, Hex(0xFFB070), 0.3f);
                b.GroundGlow(V(0f, 0.01f, 0f), 1.4f, Hex(0xFF9A5C), 0.35f);
            });
            AddProduct(0f, 0.38f, -0.06f);
        }

        void BuildFan()
        {
            Host(17, b =>
            {
                b.Bed(0x0B4A2A, 0xA6FF9A);
                for (int i = 0; i < 9; i++)
                {
                    float a = Mathf.Lerp(-1.15f, 1.15f, i / 8f);
                    b.Shard(V(0.1f * Mathf.Sin(a), 0.03f, 0.08f), V(Mathf.Sin(a), Mathf.Cos(a) * 0.95f + 0.12f, 0.12f),
                            0.74f - 0.14f * Mathf.Abs(a), 0.07f, 0x0B4A2A, 0xA6FF9A, 5, 0.22f);
                }
                for (int i = 0; i < 5; i++)
                {
                    float a = Mathf.Lerp(-0.9f, 0.9f, i / 4f);
                    b.Shard(V(0.1f * Mathf.Sin(a), 0.03f, -0.07f), V(Mathf.Sin(a), Mathf.Cos(a), -0.35f), 0.4f, 0.06f, 0x0B4A2A, 0xD8FF9A, 5, 0.22f);
                }
            }, ("_Fan", 0.07f), ("_Grow", 0.1f));
            Light("Glow", b => b.GroundGlow(V(0f, 0.01f, 0f), 1.4f, Hex(0x6FE07A), 0.4f));
            _energy = FieldEnergyAccent.Create(_parts, transform, FieldVisualStyle.Updraft, Hex(0xC8FF8A), V(0f, 0.3f, 0f), 0.7f);
            AddProduct(0f, 1f, 0f, 0.2f);
        }

        void BuildCubes()
        {
            Host(18, b =>
            {
                b.Bed(0x4B2490, 0xE0B8FF);
                foreach (var (x, z, y, s, turn) in new[]
                         {
                             (-0.12f, 0.08f, 0.2f, 0.17f, 14f), (0.16f, 0.04f, 0.17f, 0.14f, 40f), (-0.02f, -0.17f, 0.13f, 0.11f, 6f),
                             (0.04f, 0.12f, 0.42f, 0.13f, 28f), (-0.24f, -0.1f, 0.12f, 0.08f, 34f), (0.2f, -0.16f, 0.1f, 0.075f, 51f),
                             (-0.16f, 0f, 0.42f, 0.07f, 57f), (0.2f, 0.06f, 0.36f, 0.06f, 11f), (0.07f, -0.02f, 0.3f, 0.07f, 68f), (-0.1f, -0.24f, 0.08f, 0.055f, 46f),
                         })
                    b.Cube(V(x, y, z), s, Quaternion.Euler(5f, turn, -4f), 0x4B2490, 0xE0B8FF);
            });
            _mover = Part("Next", 2, V(0.04f, 0.9f, 0.1f), b => b.Cube(Vector3.zero, 0.085f, Quaternion.identity, 0xB8902A, 0xFFF0A8));
            Light("Glow", b => b.GroundGlow(V(0f, 0.01f, 0f), 1.4f, Hex(0xB88CFF), 0.4f));
            AddProduct(0.04f, 0.8f, 0.05f, 0.88f);
        }

        void BuildHoneycomb()
        {
            Host(19, b =>
            {
                b.Bed(0x7A4A08, 0xFFE08A, 0.38f);
                for (int q = -2; q <= 2; q++)
                for (int s = -2; s <= 2; s++)
                {
                    if (Mathf.Abs(q + s) > 2 || (q == 0 && s == 0)) continue;
                    float x = 0.148f * (q + s * 0.5f), z = 0.128f * s;
                    float h = 0.65f - Mathf.Sqrt(x * x + z * z) * 1.2f + b.Range(-0.05f, 0.07f) - (z < -0.05f ? 0.1f : 0f);
                    b.Shard(V(x, -0.03f, z), Vector3.up, Mathf.Max(0.14f, h), 0.07f, 0x7A4A08, 0xFFE08A, flat: true);
                }
            }, ("_Wave", 0.028f));
            Light("Glow", b =>
            {
                b.Card(V(0f, 0.5f, -0.02f), 0.42f, Hex(0xFF8A2F), 0.8f);
                b.GroundGlow(V(0f, 0.01f, 0f), 1.4f, Hex(0xFFB84D), 0.4f);
            });
            _energy = FieldEnergyAccent.Create(_parts, transform, FieldVisualStyle.Updraft, Hex(0xFF9A4A), V(0f, 0.4f, 0f), 0.45f);
            AddProduct(0f, 0.78f, -0.02f, 0.4f);
        }

        void BuildCarbonRing()
        {
            Host(20, b =>
            {
                b.Bed(0x7A1450, 0xFF9AD0);
                int i = 0;
                foreach (var p in Ring(0.25f, 0.03f, 6, Mathf.PI / 6f))
                    b.Shard(p, V(p.x * 0.45f, 1f, p.z * 0.45f), (p.z < -0.05f ? 0.34f : 0.6f) + 0.05f * (i++ % 2), 0.1f, 0x7A1450, 0xFF9AD0, 6, 0.35f);
            }, ("_Grow", 0.15f));
            Light("Glow", b => b.GroundGlow(V(0f, 0.01f, 0f), 1.4f, Hex(0xFF7ABF), 0.4f));
            _orbit = Light("Electrons", b =>
            {
                b.Ring(Vector3.zero, 0.21f, Vector3.up, Hex(0xFFB8E0), 0.03f, 0.3f, 0.7f);
                foreach (var p in Ring(0.21f, 0f, 3, 0.4f)) b.Orb(p, 0.06f, Hex(0xFFE0F2), 0.6f);
            }, V(0f, 0.66f, 0f));
            AddProduct(0f, 0.88f, 0f, 0.2f);
        }

        void BuildStorage()
        {
            Host(21, b => b.Bed(0x26408C, 0xC8D8FF, count: 9, size: 1.25f));
            _mover = Part("Gem", 4, V(0f, 0.58f, 0f), b =>
            {
                b.Gem(Vector3.zero, 0.2f, 0.36f, 0x0F4F9C, 0x9CE8FF);
                for (int i = 0; i < 5; i++)   // what it holds, kept close
                {
                    float a = i * 1.257f;
                    b.Gem(V(0.29f * Mathf.Cos(a), 0.08f * Mathf.Sin(i * 2.4f), 0.29f * Mathf.Sin(a)), 0.05f, 0.1f, 0x0F4F9C, 0x9CE8FF, 4);
                }
            });
            _orbit = Light("Ring", b => b.Ring(Vector3.zero, 0.4f, Vector3.up, Color.white, 0.03f, 0.3f, 0.8f, 64, flowSpeed: 0.4f, flowWaves: 3f), V(0f, 0.5f, 0f));
            Light("Glow", b => b.GroundGlow(V(0f, 0.01f, 0f), 1.4f, Color.white, 0.3f));
            if (_glow != null) _glow.SetColor(TintId, LoopRunning);
        }

        // Where the streams' water ends: under the fire ring, inside the dark crystals. Cells from the centre.
        public const float CalorimeterFireRadius = 0.36f;
        const float StreamBank = -0.04f;   // a crystal may stand this far into the water's edge

        void BuildCalorimeter()
        {
            Host(22, b => CalorimeterCrystals(b, 0), ("_Wave", 0.015f));
            Light("Glow", b =>
            {
                b.Card(V(0f, 0.3f, 0f), 1.3f, Hex(0xFF7A1F), 0.4f);
                b.Card(V(0f, 0.2f, 0f), 0.6f, Hex(0xFFD070), 0.6f);
                b.GroundGlow(V(0f, 0.01f, 0f), 2.6f, Hex(0xFF6A1F), 0.4f);
            });
            _energy = FieldEnergyAccent.Create(_parts, transform, FieldVisualStyle.Vortex, Hex(0xFF8A3D), V(0f, 0.15f, 0f), 1.5f,
                                               _parts.Own(FieldEnergyMeshBuilder.BuildChimneyVortex(0.6f, 0.45f)));
            if (_water != null)
                _feeds = new SinkFeeds(transform, _entity, cellsAcross: 2, cellLocal: 1f, CalorimeterFireRadius, _water, _parts);
            PartForStreams();
        }

        // The two rings of dark crystals: count, radius, height, width.
        static readonly (int n, float r, float h, float w)[] CalorimeterRings = { (17, 0.8f, 0.34f, 0.14f), (13, 0.58f, 0.62f, 0.14f) };

        // parted: which dark crystals are left out, one bit each.
        static void CalorimeterCrystals(CrystalMeshBuilder b, int parted)
        {
            int i = 0;
            foreach (var (n, r, h, w) in CalorimeterRings)
                foreach (var p in Ring(r, -0.02f, n, r))
                {
                    b.Hidden = (parted & (1 << i++)) != 0;
                    b.Shard(p, V(p.x * 0.45f, 1f, p.z * 0.45f), h * b.Range(0.75f, 1.2f) * (p.z < -0.2f ? 0.62f : 1.1f), w, 0x120C1C, 0x6A5488);
                }
            b.Hidden = false;
            foreach (var p in Ring(CalorimeterFireRadius, 0f, 9, 0.2f))
                b.Shard(p, V(p.x * 0.3f, 1f, p.z * 0.3f), 0.36f * b.Range(0.8f, 1.25f) * (p.z < -0.1f ? 0.75f : 1f), 0.1f, 0xA81408, 0xFFB03A, 6, 0.5f);
            b.Shard(V(0f, -0.1f, 0f), Vector3.up, 0.2f, 0.4f, 0xFF5A10, 0xFFC050, 8, flat: true);
        }

        /// <summary>The dark crystals standing in the water of <paramref name="feeds"/>, one bit each.</summary>
        public static int PartedCrystals(SinkFeeds feeds)
        {
            int parted = 0, i = 0;
            foreach (var (n, r, _, _) in CalorimeterRings)
                foreach (var p in Ring(r, 0f, n, r))
                {
                    if (feeds.Covers(p, StreamBank)) parted |= 1 << i;
                    i++;
                }
            return parted;
        }

        // The dark crystals part where a stream comes in, so its water is seen reaching the fire, and close again when the
        // stream goes. The shared mesh is named by the crystals left out, not by the ports: a turned building has its
        // ports in another order.
        void PartForStreams()
        {
            if (_feeds == null || _feeds.Fed == _partedFor) return;
            _partedFor = _feeds.Fed;
            int parted = PartedCrystals(_feeds);
            GetComponent<MeshFilter>().sharedMesh = Shared(parted == 0 ? _kind.ToString() : $"{_kind}_{parted}", 22,
                                                           b => CalorimeterCrystals(b, parted));
        }

        // ── Motion ────────────────────────────────────────────────────────────

        void Update()
        {
            if (_shader == null || _craft == null) return;
            float dt = Time.deltaTime;
            Watch(dt);
            if (_feeds != null) { _feeds.Tick(dt); PartForStreams(); }
            float t = Time.time + transform.position.x * 1.7f, progress = _craft.Progress;
            _since += dt;
            _life = Mathf.MoveTowards(_life, _craft.Working ? 1f : 0f, dt * 1.5f);
            _charge = progress < _charge ? Mathf.MoveTowards(_charge, progress, dt * 3f) : progress;   // the light drains, never jumps

            float pop = _since < 2f ? WireBounce.Amplitude(_since, 1f, 4f) : 0f;
            foreach (var m in _mats)
            {
                m.SetFloat(ChargeId, _charge);
                m.SetFloat(LifeId, _life);
                m.SetFloat(FlashId, pop * 0.7f);
            }
            if (_glow != null) _glow.SetFloat(PulseId, pop - 0.6f * (1f - _life));
            _energy?.Tick(dt, 0.2f + 0.8f * _life, 0.15f + 0.85f * _life);
            if (_orbit != null) _orbit.Rotate(0f, dt * (15f + 75f * _life), 0f);

            for (int i = 0; i < _arcs.Count; i++)   // one arc at a time, with gaps
                _arcs[i].SetActive(_life > 0.5f && (int)(Mathf.PerlinNoise(t * 9f, 0.3f) * 7f) == i + 1);

            switch (_kind)
            {
                case BuildingStructureKind.Extractor:
                    _mover.Rotate(0f, dt * 420f * _life, 0f);
                    _mover.localPosition = V(0f, 0.66f - 0.07f * Mathf.Abs(Mathf.Sin(t * 3.2f)) * _life, 0f);
                    break;
                case BuildingStructureKind.SaltCubes:   // the next cube turns as it comes down, locks, and sinks into the stack
                    float fall = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(progress / 0.8f)), sink = Mathf.InverseLerp(0.82f, 1f, progress);
                    _mover.localPosition = V(0.04f, Mathf.Lerp(1.05f, 0.62f, fall) - 0.17f * sink, 0.1f);
                    _mover.localRotation = Quaternion.Euler((1f - fall) * 200f + 5f, (1f - fall) * 320f + 28f, -4f);
                    _mover.localScale = Vector3.one * Mathf.Clamp01(progress * 8f);
                    break;
                case BuildingStructureKind.Storage:
                    _mover.Rotate(0f, dt * 20f, 0f);
                    _mover.localPosition = V(0f, 0.58f + 0.03f * Mathf.Sin(t * 1.4f), 0f);
                    break;
            }

            float leave = Mathf.Clamp01(_since / LeaveSeconds);
            var cam = _products.Count > 0 ? Camera.main : null;
            foreach (var p in _products)
            {
                float size = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(p.From, 1f, progress));
                p.Anchor.localPosition = p.Home + V(0f, 0.015f * Mathf.Sin(t * 2f), 0f);
                if (leave < 1f)
                {
                    p.Anchor.localPosition = p.Home + V(0f, 0.7f * leave * leave, 0f);
                    size = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.4f, 1f, leave));
                }
                p.Anchor.localScale = Vector3.one * (size * 1.15f);
                if (cam != null) p.Anchor.rotation = cam.transform.rotation;   // belt items face the camera
            }
        }

        void OnDestroy() => _parts.Dispose();
    }
}
