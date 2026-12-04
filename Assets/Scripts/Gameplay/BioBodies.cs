using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The soft-body meshes of Biology's living buildings, by name ("cell_wall"), for the <c>SoftBody</c> shader.
    /// Baked into Resources/BioBodies.bytes by scripts/bio_buildings/build_meshes.py. Loaded once and shared.
    /// </summary>
    public static class BioBodies
    {
        const float Unit = 1f / 16000f;
        static Dictionary<string, Mesh> s_Meshes;

        /// <summary>Null when the data has no such mesh.</summary>
        public static Mesh Get(string name)
        {
            // The meshes die with the scene objects in the Editor, the dictionary doesn't.
            if (s_Meshes == null || (s_Meshes.TryGetValue(name, out var old) && old == null)) Load();
            return s_Meshes.TryGetValue(name, out var mesh) ? mesh : null;
        }

        public static IEnumerable<string> Names
        {
            get { if (s_Meshes == null) Load(); return s_Meshes.Keys; }
        }

        static void Load()
        {
            s_Meshes = new Dictionary<string, Mesh>();
            var asset = Resources.Load<TextAsset>("BioBodies");
            if (asset == null) { GameLogger.Warning("[BioBodies] Resources/BioBodies.bytes not found."); return; }
            using var r = new BinaryReader(new MemoryStream(asset.bytes));
            for (int left = r.ReadInt32(); left > 0; left--)
            {
                string name = Encoding.ASCII.GetString(r.ReadBytes(r.ReadByte()));
                int count = r.ReadInt32(), indices = r.ReadInt32();
                var pos = new Vector3[count];
                var nrm = new Vector3[count];
                var col = new Color32[count];
                var axis = new Vector4[count];
                var anim = new Vector4[count];
                for (int i = 0; i < count; i++) pos[i] = new Vector3(r.ReadInt16(), r.ReadInt16(), r.ReadInt16()) * Unit;
                for (int i = 0; i < count; i++) nrm[i] = new Vector3(r.ReadSByte(), r.ReadSByte(), r.ReadSByte()) / 127f;
                for (int i = 0; i < count; i++) col[i] = new Color32(r.ReadByte(), r.ReadByte(), r.ReadByte(), r.ReadByte());
                for (int i = 0; i < count; i++) axis[i] = new Vector3(r.ReadInt16(), r.ReadInt16(), r.ReadInt16()) * Unit;
                for (int i = 0; i < count; i++)
                {
                    axis[i].w = r.ReadByte() / 255f;
                    anim[i] = new Vector4(r.ReadByte() / 255f, r.ReadByte() / 255f, r.ReadByte() / 255f, 0f);
                }
                var tris = new int[indices];
                for (int i = 0; i < indices; i++) tris[i] = r.ReadUInt16();

                var mesh = new Mesh { name = "Bio_" + name, hideFlags = HideFlags.DontSave };
                mesh.vertices = pos;
                mesh.normals = nrm;
                mesh.colors32 = col;
                mesh.SetUVs(0, axis);
                mesh.SetUVs(1, anim);
                mesh.triangles = tris;
                var b = mesh.bounds;
                b.Expand(0.2f);   // the shader moves vertices
                mesh.bounds = b;
                mesh.UploadMeshData(markNoLongerReadable: false);
                s_Meshes[name] = mesh;
            }
        }
    }
}
