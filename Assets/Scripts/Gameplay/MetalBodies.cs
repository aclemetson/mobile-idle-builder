using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Metallurgy's baked meshes (2026-12-07, "Forge glow"): the 16 items (<c>item_&lt;id&gt;</c>), the Materials Forge
    /// (<c>forge_*</c>), the Metal Harvester's drill (<c>drill_*</c>) and the ore seams' rocks (<c>seam_rock_*</c>), for the
    /// <c>MetalForge</c> shader. Baked into Resources/MetalBodies.bytes by scripts/metal_items/bake_meshes.py (run in
    /// Blender; the file header documents the format). Loaded once and shared.
    /// </summary>
    public static class MetalBodies
    {
        const float PosUnit  = 1f / 16000f;
        const float EmitUnit = 1f / 4000f;

        static Dictionary<string, Mesh>    s_Meshes;
        static Dictionary<string, Vector3> s_Pivots;
        static HashSet<string>             s_Hot;

        /// <summary>Null when the data has no such mesh.</summary>
        public static Mesh Get(string name)
        {
            // The meshes die with the scene objects in the Editor, the dictionary doesn't.
            if (s_Meshes == null || (s_Meshes.TryGetValue(name, out var old) && old == null)) Load();
            return s_Meshes.TryGetValue(name, out var mesh) ? mesh : null;
        }

        /// <summary>Where a piece hangs in its building (game units, building space); zero when it has none.</summary>
        public static Vector3 Pivot(string name)
        {
            if (s_Pivots == null) Load();
            return s_Pivots.TryGetValue(name, out var p) ? p : Vector3.zero;
        }

        /// <summary>True when part of the mesh glows with heat near a forge (the metal products).</summary>
        public static bool IsHot(string name)
        {
            if (s_Hot == null) Load();
            return s_Hot.Contains(name);
        }

        public static IEnumerable<string> Names
        {
            get { if (s_Meshes == null) Load(); return s_Meshes.Keys; }
        }

        static void Load()
        {
            s_Meshes = new Dictionary<string, Mesh>();
            s_Pivots = new Dictionary<string, Vector3>();
            s_Hot    = new HashSet<string>();
            ReadFile("MetalBodies", s_Meshes, s_Pivots, s_Hot);
        }

        /// <summary>
        /// Reads a baked mesh file in this format (Resources/<paramref name="resource"/>.bytes) into the dictionaries.
        /// Also used for the crew workers (<see cref="CrewBodies"/>). <paramref name="readable"/> false frees the CPU copy.
        /// </summary>
        internal static void ReadFile(string resource, Dictionary<string, Mesh> meshes, Dictionary<string, Vector3> pivots,
                                      HashSet<string> hotOut, bool readable = true)
        {
            var asset = Resources.Load<TextAsset>(resource);
            if (asset == null) { GameLogger.Warning($"[MetalBodies] Resources/{resource}.bytes not found."); return; }
            using var r = new BinaryReader(new MemoryStream(asset.bytes));
            for (int left = r.ReadInt32(); left > 0; left--)
            {
                string name = Encoding.ASCII.GetString(r.ReadBytes(r.ReadByte()));
                pivots[name] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                int count = r.ReadInt32(), indices = r.ReadInt32();
                bool big = r.ReadByte() != 0;
                var pos  = new Vector3[count];
                var nrm  = new Vector3[count];
                var col  = new Color32[count];
                var emit = new Vector4[count];
                var data = new Vector4[count];
                for (int i = 0; i < count; i++) pos[i] = new Vector3(r.ReadInt16(), r.ReadInt16(), r.ReadInt16()) * PosUnit;
                for (int i = 0; i < count; i++) nrm[i] = new Vector3(r.ReadSByte(), r.ReadSByte(), r.ReadSByte()) / 127f;
                for (int i = 0; i < count; i++) col[i] = new Color32(r.ReadByte(), r.ReadByte(), r.ReadByte(), r.ReadByte());
                for (int i = 0; i < count; i++) emit[i] = new Vector4(r.ReadInt16(), r.ReadInt16(), r.ReadInt16(), 0f) * EmitUnit;
                bool hot = false;
                for (int i = 0; i < count; i++)
                {
                    data[i] = new Vector4(r.ReadByte() / 255f, r.ReadByte() / 255f, r.ReadByte() / 255f, r.ReadByte() / 255f);
                    hot |= data[i].y > 0.5f;
                }
                var tris = new int[indices];
                for (int i = 0; i < indices; i++) tris[i] = big ? r.ReadInt32() : r.ReadUInt16();

                var mesh = new Mesh { name = "Metal_" + name, hideFlags = HideFlags.DontSave };
                if (big) mesh.indexFormat = IndexFormat.UInt32;
                mesh.vertices = pos;
                mesh.normals = nrm;
                mesh.colors32 = col;
                mesh.SetUVs(0, emit);
                mesh.SetUVs(1, data);
                mesh.triangles = tris;
                var b = mesh.bounds;
                b.Expand(0.05f);   // the shader floats the superconductor's magnet
                mesh.bounds = b;
                mesh.UploadMeshData(markNoLongerReadable: !readable);
                meshes[name] = mesh;
                if (hot) hotOut.Add(name);
            }
            Resources.UnloadAsset(asset);
        }
    }
}
