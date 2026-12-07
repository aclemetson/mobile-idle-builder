using UnityEngine;
using UnityEngine.Rendering;

namespace MobileIdleBuilder
{
    /// <summary>
    /// A Metallurgy ore field (<c>field_type</c> "Ore") as a seam (owner pick 2026-12-07, scripts/metal_items/): dark
    /// rock ground split by cracks glowing in the ore's colour along a vein, and a faceted rock studded with crystals in
    /// that colour. Replaces the wire grid on these fields (<see cref="FieldGenerator"/>). The cracks are drawn by the
    /// <c>MetalForge</c> shader in world space (part 5), so neighbouring seams join up; a tap flares them
    /// (<see cref="TriggerBounce"/>). The rock steps aside (hides) while a building stands on the seam.
    /// </summary>
    public class OreSeam : MonoBehaviour
    {
        const float SurfaceY = -0.465f;   // the field GO sits at y = 0.5; just above the tile (FieldWireMesh uses -0.47)
        static readonly Color Ground = new(0.16f, 0.11f, 0.08f);
        static readonly int PulseId = Shader.PropertyToID("_Pulse");
        static Mesh s_Quad;

        Material _mat;
        GameObject _rock;
        int _x, _y;
        float _pulse, _check;

        /// <summary>True for the fields drawn as seams.</summary>
        public static bool Handles(FieldSO field) => field != null && field.fieldType == "Ore" && MetalLook.Available;

        public void Initialize(FieldSO field, float cellSize, int x, int y)
        {
            _x = x;
            _y = y;
            _mat = MetalLook.NewMaterial("OreSeam", MetalLook.SeamGlow(field));
            if (_mat == null) return;

            var ground = MetalLook.AddPart("SeamGround", transform, Quad(), _mat, new Vector3(0f, SurfaceY, 0f));
            ground.transform.localScale = Vector3.one * cellSize;

            var rnd = new System.Random(x * 7919 + y * 104729);
            var mesh = MetalBodies.Get("seam_rock_" + rnd.Next(3));
            if (mesh != null)
            {
                var off = new Vector3((float)rnd.NextDouble() - 0.5f, 0f, (float)rnd.NextDouble() - 0.5f) * 0.45f * cellSize;
                var r = MetalLook.AddPart("SeamRock", transform, mesh, _mat, off + new Vector3(0f, SurfaceY, 0f));
                r.transform.localRotation = Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f);
                r.transform.localScale = Vector3.one * cellSize * 1.4f;
                _rock = r.gameObject;
            }
        }

        /// <summary>A tap or a harvest: the cracks and crystals flare.</summary>
        public void TriggerBounce() => _pulse = 1.2f;

        void Update()
        {
            if (_mat == null) return;
            if (_pulse > 0f)
            {
                _pulse = Mathf.Max(0f, _pulse - Time.deltaTime * 2.5f);
                _mat.SetFloat(PulseId, _pulse);
            }
            if ((_check -= Time.deltaTime) <= 0f && _rock != null)
            {
                _check = 0.5f;
                bool built = GridOccupancy.Instance != null && GridOccupancy.Instance.IsOccupied(_x, _y);
                if (_rock.activeSelf == built) _rock.SetActive(!built);
            }
        }

        void OnDestroy()
        {
            if (_mat != null) Destroy(_mat);
        }

        // A flat unit quad, part 5 (seam ground) in the ground colour; shared by every seam.
        static Mesh Quad()
        {
            if (s_Quad != null) return s_Quad;
            var c = (Color32)Ground;
            s_Quad = new Mesh { name = "OreSeamGround", hideFlags = HideFlags.DontSave };
            s_Quad.vertices = new[] { new Vector3(-0.5f, 0f, -0.5f), new Vector3(-0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, -0.5f) };
            s_Quad.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
            s_Quad.colors32 = new[] { c, c, c, c };
            var data = new Vector4(0.9f, 0f, 5f / 255f, 0f);
            s_Quad.SetUVs(0, new[] { Vector4.zero, Vector4.zero, Vector4.zero, Vector4.zero });
            s_Quad.SetUVs(1, new[] { data, data, data, data });
            s_Quad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            s_Quad.RecalculateBounds();
            return s_Quad;
        }
    }
}
