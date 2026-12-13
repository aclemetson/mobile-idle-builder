using System.Collections.Generic;
using Unity.Entities;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Dev-only showroom (scene Assets/Scenes/Dev/ChemBuildingPreview.unity, built by MobileIdleBuilder/Dev/Chem Building
    /// Preview Scene). Press 1-4 or set <see cref="view"/>: Chemistry's crystal buildings round a running stream, the Physics
    /// energy constructs, Maxwell's Demon, and every energy molecule. Space rests or wakes the buildings; see
    /// <see cref="Showroom"/> for the camera. Everything runs on fake crafts. No save, no ECS.
    /// </summary>
    public class ChemBuildingPreview : MonoBehaviour
    {
        enum View { Chemistry, Physics, Demon, Molecules }

        [SerializeField] View  view = View.Chemistry;
        [SerializeField] float craftSeconds = 5f;
        [SerializeField] bool  working = true;

        static readonly Color ChemTile = new(0.071f, 0.188f, 0.224f, 0.702f);     // #123039b3
        static readonly Color PhysicsTile = new(0.118f, 0.133f, 0.2f, 0.702f);    // #1e2233b3
        static readonly Color Deposit = new(0.31f, 0.80f, 0.72f);

        // Six cells wide, to fit a phone: a stream loops through x 1..4, z 2..11, with buildings on both sides of it.
        static readonly (BuildingStructureKind kind, string name, float x, float z, string products)[] Chemistry =
        {
            (BuildingStructureKind.Spring, "Spring", 2f, 12f, ""),
            (BuildingStructureKind.Extractor, "Extractor", 0f, 10f, "hydrogen_gas"),
            (BuildingStructureKind.ReactionFlask, "Molecular\nSynthesizer", 2f, 9f, "water"),
            (BuildingStructureKind.Electrolyzer, "Electrolyzer", 5f, 10f, "hydrogen_gas,oxygen_gas"),
            (BuildingStructureKind.Combustor, "Combustor", 0f, 8f, "carbon_dioxide"),
            (BuildingStructureKind.SabatierReactor, "Sabatier\nReactor", 3f, 7f, "methane"),
            (BuildingStructureKind.Photobioreactor, "Photobioreactor", 5f, 8f, "glucose"),
            (BuildingStructureKind.SaltCubes, "Compound\nSynthesizer", 0f, 6f, "sulfuric_acid"),
            (BuildingStructureKind.Honeycomb, "Catalytic\nReactor", 5f, 6f, "methanol"),
            (BuildingStructureKind.CarbonRing, "Organic\nSynthesizer", 0f, 4f, "glycine"),
            (BuildingStructureKind.Storage, "Cycle\nFilter", 5f, 4f, ""),
            (BuildingStructureKind.Calorimeter, "Calorimeter", 2.5f, 4.5f, ""),
        };

        static readonly Vector3 PhysicsOrigin = new(30f, 0f, 0f), DemonCentre = new(60f, 0f, 0f), ItemsOrigin = new(90f, 0.4f, 0f);
        static readonly (BuildingStructureKind kind, string name, int fw, int fh)[] Physics =
        {
            (BuildingStructureKind.Harvester, "Harvester", 1, 1),
            (BuildingStructureKind.NucleonHarvester, "Nucleon\nHarvester", 2, 1),
            (BuildingStructureKind.DeuteriumExtractor, "Deuterium\nExtractor", 2, 3),
            (BuildingStructureKind.StrongForceCombiner, "Strong Force\nCombiner", 2, 1),
            (BuildingStructureKind.BasicGenerator, "Basic\nGenerator", 1, 1),
            (BuildingStructureKind.PowerRelay, "Power Relay", 1, 2),
            (BuildingStructureKind.AtomGenerator, "Atom Generator", 2, 1),
            (BuildingStructureKind.IsotopicManipulator, "Isotopic\nManipulator", 1, 1),
            (BuildingStructureKind.FusionReactor, "Fusion Reactor", 1, 1),
            (BuildingStructureKind.SpallationChamber, "Spallation\nChamber", 1, 1),
            (BuildingStructureKind.RadioactiveContainment, "Decay Chamber", 2, 2),
            (BuildingStructureKind.FissionReactor, "Fission Reactor", 1, 1),
        };
        const int ItemColumns = 5;

        static readonly int BeltPhaseId = Shader.PropertyToID("_BeltPhase");

        readonly List<Vector2Int> _loop = new();                // stream cells, in flow order (closed)
        readonly List<Transform>  _streamItems = new(), _items = new();
        CrystalStructure[] _crystals;
        EnergyConstructStructure[] _constructs;
        EntropySinkStructure _demon;
        Showroom _room;
        View  _shown = (View)(-1);
        float _clock, _stream, _demonTimer = 1f;

        void Start()
        {
            _room = gameObject.AddComponent<Showroom>();
            BuildChemistry();
            BuildPhysics();
            _room.Tiles(DemonCentre - new Vector3(2f, 0f, 2f), 5, 5, PhysicsTile);
            var demon = _room.Host("Maxwell's Demon", DemonCentre, BuildingVisualizer.BaseColorFor(BuildingStructureKind.None, true), 3f);
            demon.transform.localScale = Vector3.one * 2.95f;   // 3x3 with the game's gap
            _demon = demon.AddComponent<EntropySinkStructure>();
            var belts = FindAnyObjectByType<ConveyorVisualizer>();
            _demon.Initialize(Entity.Null, belts != null ? belts.GetFlowMaterial() : null, previewFeeds: true);
        }

        // ── Scene pieces ──────────────────────────────────────────────────────

        void BuildChemistry()
        {
            _room.Tiles(Vector3.zero, 6, 13, ChemTile);
            var items = new Dictionary<string, ItemSO>();
            foreach (var so in Resources.LoadAll<ItemSO>("Items"))
                if (so != null) items[so.id] = so;

            _crystals = new CrystalStructure[Chemistry.Length];
            for (int i = 0; i < Chemistry.Length; i++)
            {
                var (kind, label, x, z, products) = Chemistry[i];
                var host = _room.Host(label, new Vector3(x, 0f, z), CrystalStructure.BodyColor, kind == BuildingStructureKind.Calorimeter ? 2f : 1f);
                _crystals[i] = host.AddComponent<CrystalStructure>();
                _crystals[i].Initialize(Entity.Null, kind, Deposit);
                _crystals[i].SetProducts(System.Array.ConvertAll(products.Split(','), id => items.TryGetValue(id, out var so) ? so : null));
            }
            BuildStream();

            // Every feedstock and energy molecule: on the stream, and in the gallery from simple to complex.
            var chem = new List<ItemSO>();
            foreach (var so in items.Values)
                if (BeltItemVisuals.IsFeedstock(so) || BeltItemVisuals.IsMolecule(so)) chem.Add(so);
            chem.Sort((a, b) =>
            {
                int fa = BeltItemVisuals.IsFeedstock(a) ? 0 : 1, fb = BeltItemVisuals.IsFeedstock(b) ? 0 : 1;
                if (fa != fb) return fa.CompareTo(fb);
                int na = BeltMoleculeData.Get(a.id)?.positions.Length ?? 0, nb = BeltMoleculeData.Get(b.id)?.positions.Length ?? 0;
                return na != nb ? na.CompareTo(nb) : string.CompareOrdinal(a.id, b.id);
            });
            for (int k = 0; k < _loop.Count * 2 && chem.Count > 0; k++)
            {
                var item = Item(chem[k % chem.Count], Vector3.zero, 1f);
                if (item != null) _streamItems.Add(item);
            }
            for (int i = 0; i < chem.Count; i++)
                Item(chem[i], ItemsOrigin + new Vector3(i % ItemColumns * 1.15f, 0f, -(i / ItemColumns) * 1.15f), 2.2f);
        }

        Transform Item(ItemSO so, Vector3 at, float scale)
        {
            var anchor = new GameObject(so.id).transform;
            anchor.SetParent(transform, false);
            anchor.localPosition = at;
            anchor.localScale = Vector3.one * scale;
            if (BeltItemVisuals.TryCreate(so, anchor) == null) { Destroy(anchor.gameObject); return null; }
            _items.Add(anchor);
            return anchor;
        }

        void BuildStream()
        {
            for (int z = 2; z <= 11; z++) _loop.Add(new Vector2Int(1, z));
            for (int x = 2; x <= 4; x++) _loop.Add(new Vector2Int(x, 11));
            for (int z = 10; z >= 2; z--) _loop.Add(new Vector2Int(4, z));
            for (int x = 3; x >= 2; x--) _loop.Add(new Vector2Int(x, 2));

            var water = Shader.Find("MobileIdleBuilder/StreamWater");
            if (water == null) return;
            var mat = new Material(water);
            mat.SetFloat("_CellSize", 1f);
            for (int i = 0; i < _loop.Count; i++)
            {
                var (from, to) = Edges(i);
                bool underSpring = _loop[i] == new Vector2Int(2, 11);
                var mesh = ConveyorFlowMeshBuilder.Build(1f, (from + 2) % 4, to, underSpring ? new[] { from, 0 } : new[] { from });
                StructureParts.AddMesh("Stream", transform, mesh, mat, new Vector3(_loop[i].x, 0f, _loop[i].y));
            }
        }

        /// <summary>The edge stream cell <paramref name="i"/> is entered from, and the one it leaves by (0 N, 1 E, 2 S, 3 W).</summary>
        (int from, int to) Edges(int i) => (Side(_loop[i], _loop[(i + _loop.Count - 1) % _loop.Count]), Side(_loop[i], _loop[(i + 1) % _loop.Count]));

        static int Side(Vector2Int cell, Vector2Int next)
        {
            var d = next - cell;
            return d.y > 0 ? 0 : d.x > 0 ? 1 : d.y < 0 ? 2 : 3;
        }

        void BuildPhysics()
        {
            _room.Tiles(PhysicsOrigin, 9, 13, PhysicsTile);
            _constructs = new EnergyConstructStructure[Physics.Length];
            for (int i = 0; i < Physics.Length; i++)
            {
                var (kind, label, fw, fh) = Physics[i];
                var at = PhysicsOrigin + new Vector3(1f + i % 3 * 3f + (fw - 1) * 0.5f, 0f, 11f - i / 3 * 3f - (fh - 1) * 0.5f);
                _constructs[i] = _room.Host(label, at, EnergyConstructStructure.SigilColor(kind), Mathf.Max(fw, fh)).AddComponent<EnergyConstructStructure>();
                _constructs[i].Initialize(Entity.Null, kind, fw, fh, BeltItemVisuals.UpQuark);
            }
        }

        // ── Running it ────────────────────────────────────────────────────────

        void Update()
        {
            var keys = Keyboard.current;
            if (keys != null)
            {
                if (keys.spaceKey.wasPressedThisFrame)  working = !working;
                if (keys.digit1Key.wasPressedThisFrame) view = View.Chemistry;
                if (keys.digit2Key.wasPressedThisFrame) view = View.Physics;
                if (keys.digit3Key.wasPressedThisFrame) view = View.Demon;
                if (keys.digit4Key.wasPressedThisFrame) view = View.Molecules;
            }
            if (view != _shown) Show(view);

            float before = _clock;
            if (working) _clock += Time.deltaTime / Mathf.Max(0.5f, craftSeconds);
            for (int i = 0; i < _crystals.Length; i++)
            {
                float phase = i * 0.37f;
                _crystals[i].SetPreviewState(Mathf.Repeat(_clock + phase, 1f), working, Mathf.Floor(_clock + phase) > Mathf.Floor(before + phase));
            }
            for (int i = 0; i < _constructs.Length; i++)
            {
                float cycle = 2.5f + 0.4f * i, now = Mathf.Repeat(Time.time + i * 0.37f, cycle);
                _constructs[i].SetPreviewState(now / cycle, now < Time.deltaTime);
            }
            _demonTimer -= Time.deltaTime;
            if (_demonTimer <= 0f)
            {
                _demon.PreviewBurn(Random.value < 0.2f ? 3 : 1);
                _demonTimer = Random.Range(0.4f, 1.6f);
            }

            // The stream: 1 cell/s, two items to a cell, the water scrolling with them.
            _stream = Mathf.Repeat(_stream + Time.deltaTime, _loop.Count);
            Shader.SetGlobalFloat(BeltPhaseId, _stream);
            for (int k = 0; k < _streamItems.Count; k++)
            {
                float s = Mathf.Repeat(_stream + k * 0.5f, _loop.Count);
                int i = Mathf.Min((int)s, _loop.Count - 1);
                var (from, to) = Edges(i);
                _streamItems[k].localPosition = new Vector3(_loop[i].x, 0.2f, _loop[i].y) + ConveyorFlowMeshBuilder.CenterlinePoint(1f, from, to, s - i);
            }
            var cam = Camera.main;
            if (cam != null)
                foreach (var item in _items) item.rotation = cam.transform.rotation;   // as ConveyorVisualizer turns them
        }

        void Show(View which)
        {
            _shown = which;
            _room.Sky(which is View.Chemistry or View.Molecules ? SpaceBackdrop.ChemistryBackdropId : SpaceBackdrop.BackdropId);
            switch (which)
            {
                case View.Chemistry: _room.Frame(new Vector3(2.5f, 0f, 7.2f), 16.8f); break;
                case View.Physics:   _room.Frame(PhysicsOrigin + new Vector3(4.2f, 0f, 6f), 22f); break;
                case View.Demon:     _room.Frame(DemonCentre, 8f); break;
                case View.Molecules: _room.Frame(ItemsOrigin + new Vector3(2.3f, 0f, -5.2f), 17f); break;
            }
        }
    }
}
