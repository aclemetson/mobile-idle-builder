using Unity.Entities;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Dev-only showroom for Biology's living buildings (scene Assets/Scenes/Dev/BioBuildingPreview.unity, built by
    /// MobileIdleBuilder/Dev/Biology Building Preview Scene): each stands on Biology's own tiles over the underwater sky and
    /// works through a fake craft. Space rests or wakes them all; see <see cref="Showroom"/> for the camera. No save, no ECS.
    /// </summary>
    public class BioBuildingPreview : MonoBehaviour
    {
        [SerializeField] float craftSeconds = 5f;
        [Tooltip("Off: every building rests, as it does without food or ATP. Space toggles it during Play.")]
        [SerializeField] bool working = true;

        static readonly Color Tile = new(0.09f, 0.188f, 0.11f, 0.702f);   // Biology's tile_color, #17301cb3
        static readonly Color Sugar = new(0.545f, 0.765f, 0.29f), Atp = new(0.949f, 0.757f, 0.306f);

        static readonly (BuildingStructureKind kind, string name, int x, int z, Color field)[] Layout =
        {
            (BuildingStructureKind.Anemone,     "Organic Harvester\n(Sugar Pool)", 1, 6, Sugar),
            (BuildingStructureKind.Anemone,     "Organic Harvester\n(ATP Spring)", 3, 6, Atp),
            (BuildingStructureKind.Ribosome,    "Biosynthesizer",                  1, 4, Sugar),
            (BuildingStructureKind.LivingCell,  "Cell Assembler",                  3, 4, Sugar),
            (BuildingStructureKind.TissueMound, "Tissue Culture",                  1, 2, Sugar),
            (BuildingStructureKind.LifeEgg,     "Bioreactor",                      3, 2, Sugar),
        };

        BioOrganismStructure[] _organisms;
        float _clock;

        void Start()
        {
            var room = gameObject.AddComponent<Showroom>();
            room.Sky(SpaceBackdrop.BiologyBackdropId);
            room.Tiles(Vector3.zero, 5, 8, Tile);

            _organisms = new BioOrganismStructure[Layout.Length];
            for (int i = 0; i < Layout.Length; i++)
            {
                var (kind, label, x, z, field) = Layout[i];
                var at = new Vector3(x, 0f, z);
                if (kind == BuildingStructureKind.Anemone)
                {
                    var pool = new GameObject("Pool").transform;
                    pool.SetParent(transform, false);
                    pool.localPosition = at + Vector3.up * 0.5f;   // where FieldGenerator puts a field
                    pool.gameObject.AddComponent<FieldWireMesh>().Initialize(field, 1f, i);
                }
                _organisms[i] = room.Host(label, at, BioOrganismStructure.BodyColor).AddComponent<BioOrganismStructure>();
                _organisms[i].Initialize(Entity.Null, kind, field);
            }
            room.Frame(new Vector3(2f, 0.2f, 3.9f), 9f);
        }

        void Update()
        {
            if (Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame) working = !working;
            float before = _clock;
            if (working) _clock += Time.deltaTime / Mathf.Max(0.5f, craftSeconds);
            for (int i = 0; i < _organisms.Length; i++)
            {
                float phase = i * 0.37f;
                _organisms[i].SetPreviewState(Mathf.Repeat(_clock + phase, 1f), working, Mathf.Floor(_clock + phase) > Mathf.Floor(before + phase));
            }
        }
    }
}
