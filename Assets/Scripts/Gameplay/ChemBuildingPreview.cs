using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Dev-only showroom for the Chemistry real-equipment buildings (scene Assets/Scenes/Dev/ChemBuildingPreview.unity,
    /// built by MobileIdleBuilder/Dev/Chem Building Preview Scene). Spawns each structure on a small grid the same way
    /// BuildingVisualizer does (cube host + PresenceReceiver + structure, cell size 1) but with no ECS entity, then
    /// fakes the activity the structures react to: craft progress and a flare on each finished craft, harvests for the
    /// Extractor, and bursts of burns with lulls for the Calorimeter (so its heat climbs and cools). Maxwell's Demon
    /// (the Physics whirlpool sink) sits off to the right, the Physics energy constructs further right; tick Demon View or
    /// Physics View on the component to frame them.
    /// Nothing here touches the save: the scene has no SaveManager or bootstrap.
    /// </summary>
    public class ChemBuildingPreview : MonoBehaviour
    {
        [SerializeField] private float craftSeconds = 3f;
        [SerializeField] private Color extractorFieldColor = new Color(0.31f, 0.80f, 0.77f);
        [SerializeField] private bool  showLabels = true;
        [Tooltip("Frame Maxwell's Demon (whirlpool) instead of the Chemistry buildings. Toggle during Play.")]
        [SerializeField] private bool  demonView;
        [Tooltip("Frame the Physics energy-construct buildings. Toggle during Play.")]
        [SerializeField] private bool  physicsView;

        private struct Entry
        {
            public ChemEquipmentStructure Equipment;
            public float Period;
            public float Phase;
        }

        private Entry[] _entries;
        private CalorimeterStructure _calorimeter;
        private float _burnTimer;
        private EntropySinkStructure _demon;
        private float _demonTimer = 1f;
        private bool  _appliedDemonView;
        private Vector3 _camPos;
        private Quaternion _camRot;
        private bool  _camSaved;

        // Maxwell's Demon (3x3) sits off to the right on its own patch of ground; demonView frames it.
        private static readonly Vector3 DemonCentre = new Vector3(9f, 0f, -0.5f);

        // The Physics energy constructs on a 4-wide grid further right (cell origin; footprints in cells).
        private static readonly Vector3 PhysicsOrigin = new Vector3(15f, 0f, 3f);
        private static readonly (BuildingStructureKind kind, string name, int fw, int fh)[] PhysicsLayout =
        {
            (BuildingStructureKind.Harvester, "Harvester", 1, 1),
            (BuildingStructureKind.NucleonHarvester, "Nucleon Harvester", 2, 1),
            (BuildingStructureKind.StrongForceCombiner, "Strong Force Combiner", 2, 1),
            (BuildingStructureKind.BasicGenerator, "Basic Generator", 1, 1),
            (BuildingStructureKind.PowerRelay, "Power Relay", 1, 2),
            (BuildingStructureKind.AtomGenerator, "Atom Generator", 2, 1),
            (BuildingStructureKind.IsotopicManipulator, "Isotopic Manipulator", 1, 1),
            (BuildingStructureKind.FusionReactor, "Fusion Reactor", 1, 1),
            (BuildingStructureKind.SpallationChamber, "Spallation Chamber", 1, 1),
            (BuildingStructureKind.RadioactiveContainment, "Decay Chamber", 2, 2),
            (BuildingStructureKind.FissionReactor, "Fission Reactor", 1, 1),
        };
        private EnergyConstructStructure[] _physics;
        private bool _appliedPhysicsView;

        private static readonly (BuildingStructureKind kind, string name, Vector2Int cell, float period)[] Layout =
        {
            // Portrait layout (the Game view is a phone): two columns three cells apart, so plumes clear the labels
            // above them, and the Calorimeter (2x2) across the bottom.
            (BuildingStructureKind.ReactionFlask,   "Molecular Synthesizer", new Vector2Int(-1, 4),  1.0f),
            (BuildingStructureKind.Extractor,       "Extractor",             new Vector2Int(1, 4),   0.7f),
            (BuildingStructureKind.Electrolyzer,    "Electrolyzer",          new Vector2Int(-1, 1),  1.6f),
            (BuildingStructureKind.Combustor,       "Combustor",             new Vector2Int(1, 1),   1.2f),
            (BuildingStructureKind.SabatierReactor, "Sabatier Reactor",      new Vector2Int(-1, -2), 1.4f),
        };

        void Start()
        {
            BuildGround();
            _entries = new Entry[Layout.Length];
            for (int i = 0; i < Layout.Length; i++)
            {
                var (kind, name, cell, period) = Layout[i];
                var host = Host(name, new Vector3(cell.x, 0f, cell.y), ChemEquipmentStructure.BodyColor(kind));
                var eq = host.AddComponent<ChemEquipmentStructure>();
                eq.Initialize(Entity.Null, kind, extractorFieldColor);
                _entries[i] = new Entry { Equipment = eq, Period = period, Phase = i * 0.21f };
                Label(name, new Vector3(cell.x, 0.02f, cell.y - 0.62f));
            }

            // Calorimeter (2x2): footprint centre between its four cells.
            var cal = Host("Calorimeter", new Vector3(0.5f, 0f, -4.5f), CalorimeterStructure.BodyIron);
            _calorimeter = cal.AddComponent<CalorimeterStructure>();
            _calorimeter.Initialize(Entity.Null);
            Label("Calorimeter", new Vector3(0.5f, 0.02f, -5.62f));

            // Maxwell's Demon, built like BuildingVisualizer does for a 3x3 sink (cell size 1, small gap).
            var patch = GameObject.CreatePrimitive(PrimitiveType.Quad);
            patch.name = "DemonGround";
            Destroy(patch.GetComponent<Collider>());
            patch.transform.SetParent(transform, false);
            patch.transform.localPosition = DemonCentre + new Vector3(0f, -0.001f, 0f);
            patch.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            patch.transform.localScale = new Vector3(6f, 6f, 1f);
            var opaque = RenderingMaterials.Instance != null ? RenderingMaterials.Instance.Opaque : null;
            if (opaque != null)
            {
                var m = new Material(opaque);
                m.SetColor("_BaseColor", new Color(0.086f, 0.106f, 0.133f));
                patch.GetComponent<MeshRenderer>().sharedMaterial = m;
            }
            var demon = Host("Maxwell's Demon", DemonCentre, BuildingVisualizer.BaseColorFor(BuildingStructureKind.None, true));
            demon.transform.localScale = new Vector3(3f - 0.05f, 3f - 0.05f, 3f - 0.05f);
            _demon = demon.AddComponent<EntropySinkStructure>();
            _demon.Initialize(Entity.Null);
            Label("Maxwell's Demon", DemonCentre + new Vector3(0f, 0.02f, -1.75f));

            BuildPhysics();
        }

        private void BuildPhysics()
        {
            var patch = GameObject.CreatePrimitive(PrimitiveType.Quad);
            patch.name = "PhysicsGround";
            Destroy(patch.GetComponent<Collider>());
            patch.transform.SetParent(transform, false);
            patch.transform.localPosition = PhysicsOrigin + new Vector3(3.2f, -0.001f, -5f);
            patch.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            patch.transform.localScale = new Vector3(11f, 15f, 1f);
            var opaque = RenderingMaterials.Instance != null ? RenderingMaterials.Instance.Opaque : null;
            if (opaque != null)
            {
                var m = new Material(opaque);
                m.SetColor("_BaseColor", new Color(0.05f, 0.06f, 0.09f));
                patch.GetComponent<MeshRenderer>().sharedMaterial = m;
            }
            _physics = new EnergyConstructStructure[PhysicsLayout.Length];
            for (int i = 0; i < PhysicsLayout.Length; i++)
            {
                var (kind, name, fw, fh) = PhysicsLayout[i];
                var at = PhysicsOrigin + new Vector3((i % 3) * 3f + (fw - 1) * 0.5f, 0f, -(i / 3) * 3.2f - (fh - 1) * 0.5f);
                var host = Host(name, at, EnergyConstructStructure.SigilColor(kind));
                _physics[i] = host.AddComponent<EnergyConstructStructure>();
                _physics[i].Initialize(Entity.Null, kind, fw, fh, BeltItemVisuals.UpQuark);
                Label(name, at + new Vector3(0f, 0.02f, -fh * 0.5f - 0.35f));
            }
        }

        void Update()
        {
            float t = Time.time;
            if (_entries != null)
                for (int i = 0; i < _entries.Length; i++)
                {
                    var e = _entries[i];
                    if (e.Equipment == null) continue;
                    float cycle = craftSeconds * e.Period;
                    float prev = Mathf.Repeat(t - Time.deltaTime + e.Phase * cycle, cycle) / cycle;
                    float now  = Mathf.Repeat(t + e.Phase * cycle, cycle) / cycle;
                    e.Equipment.SetPreviewState(now, true);
                    if (now < prev) e.Equipment.PreviewFlare();   // wrapped: a craft (or harvest) finished
                }

            // Calorimeter: 8 s of steady burning (rate rising), then 5 s idle, so the heat level climbs and falls.
            if (_calorimeter != null)
            {
                float phase = Mathf.Repeat(t, 13f);
                if (phase < 8f)
                {
                    float interval = Mathf.Lerp(0.7f, 0.15f, phase / 8f);
                    _burnTimer += Time.deltaTime;
                    if (_burnTimer >= interval) { _burnTimer = 0f; _calorimeter.PreviewBurn(1 + (int)(phase / 3f)); }
                }
            }
        }

        // Demon: items arrive every 0.4-1.6 s, sometimes three at once, so warm dye overlaps and then cools off.
        private void LateUpdate()
        {
            if (_demon != null)
            {
                _demonTimer -= Time.deltaTime;
                if (_demonTimer <= 0f)
                {
                    _demon.PreviewBurn(Random.value < 0.2f ? 3 : 1);
                    _demonTimer = Random.Range(0.4f, 1.6f);
                }
            }

            // Physics constructs: each crafts on its own cycle and flares when it wraps.
            if (_physics != null)
                for (int i = 0; i < _physics.Length; i++)
                {
                    if (_physics[i] == null) continue;
                    float cycle = 2.5f + 0.4f * i;
                    float prev = Mathf.Repeat(Time.time - Time.deltaTime + i * 0.37f, cycle) / cycle;
                    float now  = Mathf.Repeat(Time.time + i * 0.37f, cycle) / cycle;
                    _physics[i].SetPreviewState(now, now < prev);
                }

            if (demonView == _appliedDemonView && physicsView == _appliedPhysicsView) return;
            var cam = Camera.main;
            if (cam == null) return;
            if (!_camSaved) { _camPos = cam.transform.position; _camRot = cam.transform.rotation; _camSaved = true; }
            if (physicsView != _appliedPhysicsView && physicsView) demonView = false;
            if (demonView != _appliedDemonView && demonView) physicsView = false;
            _appliedDemonView = demonView;
            _appliedPhysicsView = physicsView;
            if (physicsView)
            {
                var pivot = transform.TransformPoint(PhysicsOrigin + new Vector3(3.2f, 0f, -5f));
                cam.transform.position = pivot + new Vector3(0f, 16f, -12f);
                cam.transform.LookAt(pivot);
            }
            else if (demonView)
            {
                var pivot = transform.TransformPoint(DemonCentre);
                cam.transform.position = pivot + new Vector3(0f, 6.2f, -4.65f);   // the game's 53 degrees, closer
                cam.transform.LookAt(pivot);
            }
            else
            {
                cam.transform.SetPositionAndRotation(_camPos, _camRot);
            }
        }

        // ── Scene pieces ──────────────────────────────────────────────────────

        private GameObject Host(string name, Vector3 position, Color baseColor)
        {
            var host = GameObject.CreatePrimitive(PrimitiveType.Cube);
            host.name = name;
            var col = host.GetComponent<Collider>();
            if (col != null) Destroy(col);
            host.transform.SetParent(transform, worldPositionStays: false);
            host.transform.localPosition = position;
            host.transform.localScale = Vector3.one;
            var mr = host.GetComponent<MeshRenderer>();
            if (RenderingMaterials.Instance != null && RenderingMaterials.Instance.Opaque != null)
                mr.sharedMaterial = RenderingMaterials.Instance.Opaque;
            host.AddComponent<PresenceReceiver>().SetBaseColor(baseColor);
            return host;
        }

        private void BuildGround()
        {
            var opaque = RenderingMaterials.Instance != null ? RenderingMaterials.Instance.Opaque : null;
            var ground = GameObject.CreatePrimitive(PrimitiveType.Quad);
            ground.name = "Ground";
            Destroy(ground.GetComponent<Collider>());
            ground.transform.SetParent(transform, false);
            ground.transform.localPosition = new Vector3(0f, -0.001f, -0.5f);
            ground.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            ground.transform.localScale = new Vector3(8f, 14f, 1f);
            if (opaque != null)
            {
                var m = new Material(opaque);
                m.SetColor("_BaseColor", new Color(0.086f, 0.106f, 0.133f));
                ground.GetComponent<MeshRenderer>().sharedMaterial = m;
            }

            // Tile seams on the half-cell lines, like the game grid.
            Material seam = null;
            if (opaque != null)
            {
                seam = new Material(opaque);
                seam.SetColor("_BaseColor", new Color(0.15f, 0.18f, 0.21f));
            }
            for (int x = -4; x <= 3; x++) Seam(new Vector3(x + 0.5f, 0f, -0.5f), new Vector3(0.02f, 0.002f, 14f), seam);
            for (int z = -8; z <= 6; z++) Seam(new Vector3(0f, 0f, z + 0.5f), new Vector3(8f, 0.002f, 0.02f), seam);
        }

        private void Seam(Vector3 pos, Vector3 scale, Material mat)
        {
            var s = GameObject.CreatePrimitive(PrimitiveType.Cube);
            s.name = "Seam";
            Destroy(s.GetComponent<Collider>());
            s.transform.SetParent(transform, false);
            s.transform.localPosition = pos;
            s.transform.localScale = scale;
            if (mat != null) s.GetComponent<MeshRenderer>().sharedMaterial = mat;
        }

        private void Label(string text, Vector3 pos)
        {
            if (!showLabels) return;
            var go = new GameObject("Label_" + text);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(53f, 0f, 0f);
            var tm = go.AddComponent<TextMesh>();
            tm.text = text;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.characterSize = 0.05f;
            tm.fontSize = 48;
            tm.color = new Color(0.55f, 0.58f, 0.62f);
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (font != null)
            {
                tm.font = font;
                go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            }
        }
    }
}
