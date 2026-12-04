using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace MobileIdleBuilder.Editor
{
    /// <summary>
    /// Renders menu icons from the energy-construct belt visuals (<see cref="BeltItemVisuals"/>), so the Recipes /
    /// codex / pickers show what rides the belts: the nine Physics particles (approved 2026-11-29), and every molecule
    /// and Chemistry feedstock (2026-11-29, replacing the Blender ball-and-stick and text-tile icons; their ids go in
    /// <c>Assets/Art/Icons/rendered_icons.txt</c>), and since 2026-12-01 every element and isotope as its belt atom,
    /// so the Recipes panel's Elements tab shows what the player sees on screen instead of a periodic-table tile.
    /// <see cref="ElementIconGenerator"/> skips every id in that list; it still draws the tiles for everything else.
    /// <para>
    /// The visuals are additive light, so each is drawn on black and the glow becomes the alpha: a transparent PNG at
    /// Assets/Art/Icons/Elements/{id}.png, imported as a sprite. Run MobileIdleBuilder/Import Game Data afterwards so
    /// the items pick them up (the importer's convention fallback).
    /// </para>
    /// </summary>
    public static class ParticleIconRenderer
    {
        /// <summary>The items whose menu icon is a render of their belt visual.</summary>
        public static readonly string[] Ids =
        {
            "up_quark", "down_quark", "electron", "proton", "neutron",
            "alpha_particle", "beta_particle", "neutrino", "gamma_photon",
        };

        private const int Size = 256;
        private const int Supersample = 2;
        private const int Layer = 31;

        [MenuItem("MobileIdleBuilder/Generate Particle Icons")]
        public static void GenerateAll() => Generate(Ids, "particle");

        /// <summary>Every item drawn as an energy molecule or a Chemistry feedstock on the belt.</summary>
        public static List<string> MoleculeIds()
        {
            var ids = new List<string>();
            foreach (var so in Resources.LoadAll<ItemSO>("Items"))
                if (so != null && !BeltItemVisuals.Has(so.id) && (BeltItemVisuals.IsMolecule(so) || BeltItemVisuals.IsFeedstock(so)))
                    ids.Add(so.id);
            ids.Sort(System.StringComparer.Ordinal);
            return ids;
        }

        [MenuItem("MobileIdleBuilder/Generate Molecule Icons")]
        public static void GenerateMolecules()
        {
            var ids = MoleculeIds();
            Generate(ids, "molecule");
            ProtectFromTiles(ids);
        }

        /// <summary>Every element and isotope: drawn on the belt as an energy atom (<see cref="BeltItemVisuals.IsAtom"/>).</summary>
        public static List<string> AtomIds()
        {
            var ids = new List<string>();
            foreach (var so in Resources.LoadAll<ItemSO>("Items"))
                if (so != null && !BeltItemVisuals.Has(so.id) && BeltItemVisuals.IsAtom(so))
                    ids.Add(so.id);
            ids.Sort(System.StringComparer.Ordinal);
            return ids;
        }

        [MenuItem("MobileIdleBuilder/Generate Atom Icons")]
        public static void GenerateAtoms()
        {
            var ids = AtomIds();
            Generate(ids, "atom");
            ProtectFromTiles(ids);
        }

        /// <summary>Adds <paramref name="ids"/> to rendered_icons.txt so ElementIconGenerator never overwrites them with tiles.</summary>
        private static void ProtectFromTiles(IEnumerable<string> ids)
        {
            var listed = new SortedSet<string>(System.StringComparer.Ordinal);
            if (File.Exists(ElementIconGenerator.RenderedIconsListPath))
                foreach (var line in File.ReadAllLines(ElementIconGenerator.RenderedIconsListPath))
                    if (line.Trim().Length > 0) listed.Add(line.Trim());
            foreach (var id in ids) listed.Add(id);
            File.WriteAllText(ElementIconGenerator.RenderedIconsListPath, string.Join("\n", listed) + "\n");
        }

        private static void Generate(IEnumerable<string> ids, string kind)
        {
            Directory.CreateDirectory(GameDataImporter.GeneratedIconsDir);
            var written = new List<string>();
            foreach (var id in ids)
            {
                var path = $"{GameDataImporter.GeneratedIconsDir}/{GameDataImporter.Sanitize(id)}.png";
                var tex = Render(id);
                if (tex == null) { Debug.LogWarning($"[ParticleIconRenderer] No visual for '{id}'."); continue; }
                File.WriteAllBytes(path, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                written.Add(path);
            }
            AssetDatabase.Refresh();
            foreach (var path in written) ConfigureAsSprite(path);
            AssetDatabase.SaveAssets();
            Debug.Log($"[ParticleIconRenderer] Rendered {written.Count} {kind} icons. Run 'MobileIdleBuilder/Import Game Data' to assign them.");
        }

        /// <summary>Renders one item's belt visual to a transparent <see cref="Size"/>-square texture (null if it has none).</summary>
        public static Texture2D Render(string id)
        {
            var root = new GameObject("~ParticleIconRig") { hideFlags = HideFlags.HideAndDontSave };
            var camGo = new GameObject("~ParticleIconCam") { hideFlags = HideFlags.HideAndDontSave };
            RenderTexture rt = null;
            try
            {
                var visual = BeltItemVisuals.Has(id)
                    ? BeltItemVisuals.TryCreate(id, root.transform)
                    : BeltItemVisuals.TryCreate(Resources.Load<ItemSO>($"Items/{id}"), root.transform);
                if (visual == null) return null;
                // Beta and gamma point along their travel (+Z): show them side-on, travelling right.
                var probe = Item(id);
                bool along = BeltItemVisuals.FacingOf(probe) == BeltItemVisuals.Facing.AlongBelt;
                Object.DestroyImmediate(probe);
                if (along) visual.transform.rotation = Quaternion.LookRotation(Vector3.right, Vector3.up);
                foreach (var t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = Layer;

                var cam = camGo.AddComponent<Camera>();
                cam.cullingMask = 1 << Layer;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
                cam.orthographic = true;
                cam.orthographicSize = 0.21f;
                cam.nearClipPlane = 0.01f;
                cam.farClipPlane = 10f;
                cam.transform.position = new Vector3(0f, 0f, -3f);   // looking down +Z at the visual's camera side
                cam.transform.rotation = Quaternion.identity;
                cam.aspect = 1f;

                int px = Size * Supersample;
                rt = new RenderTexture(px, px, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                cam.targetTexture = rt;
                var request = new RenderPipeline.StandardRequest { destination = rt };
                if (RenderPipeline.SupportsRenderRequest(cam, request)) RenderPipeline.SubmitRenderRequest(cam, request);
                else cam.Render();

                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                var big = new Texture2D(px, px, TextureFormat.RGBA32, false);
                big.ReadPixels(new Rect(0, 0, px, px), 0, 0);
                big.Apply();
                RenderTexture.active = prev;
                cam.targetTexture = null;

                var icon = GlowToAlpha(big, Supersample);
                Object.DestroyImmediate(big);
                return icon;
            }
            finally
            {
                if (rt != null) { rt.Release(); Object.DestroyImmediate(rt); }
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(camGo);
            }
        }

        /// <summary>
        /// Light drawn on black to a transparent sprite: alpha = the brightest channel, colour = un-premultiplied, with
        /// a box downsample by <paramref name="factor"/>. Pure, so it can be tested without rendering.
        /// </summary>
        public static Texture2D GlowToAlpha(Texture2D src, int factor)
        {
            int w = src.width / factor, h = src.height / factor;
            var input = src.GetPixels();
            var output = new Color[w * h];
            float inv = 1f / (factor * factor);
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float r = 0f, g = 0f, b = 0f;
                for (int dy = 0; dy < factor; dy++)
                for (int dx = 0; dx < factor; dx++)
                {
                    var c = input[(y * factor + dy) * src.width + (x * factor + dx)];
                    r += c.r; g += c.g; b += c.b;
                }
                r *= inv; g *= inv; b *= inv;
                float a = Mathf.Max(r, Mathf.Max(g, b));
                output[y * w + x] = a > 1e-4f ? new Color(r / a, g / a, b / a, a) : new Color(0f, 0f, 0f, 0f);
            }
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.SetPixels(output);
            tex.Apply();
            return tex;
        }

        private static ItemSO Item(string id)
        {
            var so = ScriptableObject.CreateInstance<ItemSO>();
            so.id = id;
            so.hideFlags = HideFlags.HideAndDontSave;
            return so;
        }

        private static void ConfigureAsSprite(string path)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) return;
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.maxTextureSize = 256;
            importer.SaveAndReimport();
        }
    }
}
