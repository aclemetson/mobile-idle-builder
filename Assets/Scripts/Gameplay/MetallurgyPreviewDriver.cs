using System.Collections.Generic;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Dev showroom for Metallurgy's Forge glow look (like BioBuildingPreview): open Assets/Scenes/Dev/MetallurgyPreview.unity
    /// and press Play (dev scenes play on their own, without the game or the save; see StartSceneDefaults). Builds a Materials Forge cycling crafts, a Metal Harvester drilling a hematite seam, the six
    /// ore seams, steel riding out of the forge and cooling, and all 16 items on a display row (out of the forge's heat).
    /// </summary>
    public class MetallurgyPreviewDriver : MonoBehaviour
    {
        public float forgeCraftSeconds = 6f;
        public float drillHarvestSeconds = 3f;
        public float beltSpeed = 0.6f;
        public float spawnEvery = 1.4f;
        public float beltLength = 4.6f;
        public float seamFlareEvery = 5f;

        static readonly string[] Ores = { "hematite_field", "coal_field", "bauxite_field", "chalcopyrite_field", "rutile_field", "quartz_sand_field" };

        MaterialsForgeStructure _forge;
        MetalDrillStructure _drill;
        readonly List<OreSeam> _seams = new();
        readonly List<Transform> _belt = new();
        readonly List<Transform> _facing = new();
        Vector3 _beltStart;
        float _t, _spawn, _flare;

        void Start()
        {
            _forge = Host("Materials Forge", new Vector3(0f, 0f, 0f)).AddComponent<MaterialsForgeStructure>();
            _forge.Initialize(Entity.Null);

            var hematite = Field(Ores[0]);
            Seam(hematite, new Vector3(-2.5f, 0f, 0f), 50, 50);
            _drill = Host("Metal Harvester", new Vector3(-2.5f, 0f, 0f)).AddComponent<MetalDrillStructure>();
            _drill.Initialize(Entity.Null, hematite);

            for (int k = 0; k < Ores.Length; k++)
                _seams.Add(Seam(Field(Ores[k]), new Vector3(-2.5f + k, 0f, -2.2f), 100 + k, 7));

            // A dark strip for the belt, running east from the forge's moulds (front is -Z).
            _beltStart = new Vector3(0.6f, 0.3f, -0.6f);
            Strip(new Vector3(_beltStart.x + beltLength * 0.5f, 0.02f, _beltStart.z), new Vector2(beltLength, 0.5f));

            // Every item, far enough from the forge to show its cool colour.
            int i = 0;
            foreach (var id in MetalItemVisuals.Ids)
            {
                var item = MetalItemVisuals.TryCreate(id, transform);
                if (item == null) continue;
                // Two rows of 8, enlarged so they read from the camera; 3.5+ units from the forge, so cool.
                item.transform.position = new Vector3(-3.9f + (i % 8) * 1.1f, 0.3f, 2.9f + (i / 8) * 1.0f);
                item.transform.localScale = Vector3.one * 1.8f;
                _facing.Add(item.transform);
                i++;
            }
        }

        void Update()
        {
            float dt = Time.deltaTime;
            _t += dt;
            _forge.Preview((_t % forgeCraftSeconds) / forgeCraftSeconds, true);
            _drill.Preview((_t % drillHarvestSeconds) / drillHarvestSeconds, true);

            if ((_spawn -= dt) <= 0f)
            {
                _spawn = spawnEvery;
                var steel = MetalItemVisuals.TryCreate("steel", transform);
                if (steel != null) { steel.transform.position = _beltStart; _belt.Add(steel.transform); }
            }
            for (int k = _belt.Count - 1; k >= 0; k--)
            {
                _belt[k].position += Vector3.right * beltSpeed * dt;
                if (_belt[k].position.x > _beltStart.x + beltLength) { Destroy(_belt[k].gameObject); _belt.RemoveAt(k); }
            }

            if ((_flare -= dt) <= 0f)
            {
                _flare = seamFlareEvery;
                foreach (var s in _seams) s.TriggerBounce();
            }

            // Items are baked in the game camera's frame: turn them to face it, as BeltItemVisuals does.
            var cam = Camera.main;
            if (cam == null) return;
            foreach (var t in _belt) Face(t, cam);
            foreach (var t in _facing) Face(t, cam);
        }

        static void Face(Transform t, Camera cam) => t.rotation = Quaternion.LookRotation(t.position - cam.transform.position, Vector3.up);

        GameObject Host(string name, Vector3 pos)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(transform, false);
            go.transform.position = pos;
            return go;
        }

        static FieldSO Field(string id)
        {
            var f = ScriptableObject.CreateInstance<FieldSO>();
            f.id = id;
            f.fieldType = "Ore";
            return f;
        }

        OreSeam Seam(FieldSO field, Vector3 pos, int x, int y)
        {
            // Field objects sit at y = 0.5 in the game; the seam draws itself just above the tile from there.
            var go = new GameObject($"Seam {field.id}");
            go.transform.SetParent(transform, false);
            go.transform.position = pos + Vector3.up * 0.5f;
            var seam = go.AddComponent<OreSeam>();
            seam.Initialize(field, 1f, x, y);
            return seam;
        }

        void Strip(Vector3 centre, Vector2 size)
        {
            var mat = MetalLook.NewMaterial("PreviewBelt", Color.white);
            if (mat == null) return;
            var c = new Color32(38, 36, 40, 255);
            var data = new Vector4(0.5f, 0f, 0f, 0f);   // rough, heat mask, part 0 (solid)
            var mesh = new Mesh { name = "PreviewBelt" };
            mesh.vertices = new[] { new Vector3(-0.5f, 0f, -0.5f), new Vector3(-0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, -0.5f) };
            mesh.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
            mesh.colors32 = new[] { c, c, c, c };
            mesh.SetUVs(0, new[] { Vector4.zero, Vector4.zero, Vector4.zero, Vector4.zero });
            mesh.SetUVs(1, new[] { data, data, data, data });
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            var part = MetalLook.AddPart("Belt", transform, mesh, mat, centre);
            part.transform.localScale = new Vector3(size.x, 1f, size.y);
        }
    }
}
