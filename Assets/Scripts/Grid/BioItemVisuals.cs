using System;
using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Biology's 19 products (Protein to Early Humans) as small soft, wet living things (2026-12-06, look A from
    /// scripts/bio_items/). The meshes are baked into <c>BioBodies.bytes</c> as <c>item_&lt;id&gt;</c> (and
    /// <c>item_&lt;id&gt;_skin</c> for a clear skin); how each one moves and faces is in <c>Resources/BioItems.json</c>.
    /// Both come from <c>scripts/bio_buildings/build_meshes.py</c>, so change a shape in scripts/bio_items/items.py and
    /// re-run it. They are drawn with the buildings' <c>SoftBody</c> shader, which does all the motion (sway, wobble,
    /// spin, breathing, a heartbeat). Each copy gets its own clock offset (<c>_Seed</c>, a property block), so items in
    /// flight never move in step; <c>_Roam</c> keeps that clock from jumping as they cross tiles.
    /// <see cref="BeltItemVisuals"/> routes these ids here.
    /// </summary>
    public static class BioItemVisuals
    {
        private const string ShaderName = "MobileIdleBuilder/SoftBody";
        private const string GlowShader = "MobileIdleBuilder/EnergyGlow";

        [Serializable] private class SkinData { public float[] edge; public float[] body; public float clear; public float rim; }
        [Serializable] private class GlowData { public float[] at; public float size; public float[] color; public float alpha; }

        [Serializable]
        private class ItemData
        {
            public string id;
            public string facing;
            public float sway, swaySpeed, wobble, drift, bands, spin, breathe, beat, beatSpeed;
            public float[] shape;
            public SkinData skin;
            public GlowData[] glows;
        }

        [Serializable] private class FileData { public float scale; public ItemData[] items; }

        private class Look { public ItemData data; public Material body, depth, skin, glow; public Mesh glowMesh; }

        private static Dictionary<string, ItemData> s_Data;
        private static readonly Dictionary<string, Look> s_Looks = new();
        private static MaterialPropertyBlock s_Block;
        private static readonly int SeedId = Shader.PropertyToID("_Seed");

        /// <summary>The ids that have a soft-body look.</summary>
        public static IEnumerable<string> Ids { get { Load(); return s_Data.Keys; } }

        /// <summary>True for one of the Biology products with a soft-body look.</summary>
        public static bool Has(string itemId) { Load(); return itemId != null && s_Data.ContainsKey(itemId); }

        /// <summary>Animals swim head first (<see cref="BeltItemVisuals.Facing.AlongBelt"/>); the rest face the camera.</summary>
        public static BeltItemVisuals.Facing FacingOf(string itemId)
        {
            Load();
            return itemId != null && s_Data.TryGetValue(itemId, out var d) && d.facing == "along"
                ? BeltItemVisuals.Facing.AlongBelt : BeltItemVisuals.Facing.Camera;
        }

        /// <summary>Clear-skin ids (drawn with a depth pass first), for tests.</summary>
        internal static bool HasSkin(string itemId) { Load(); return s_Data.TryGetValue(itemId, out var d) && HasSkin(d); }

        private static bool HasSkin(ItemData d) => d.skin != null && d.skin.edge != null && d.skin.edge.Length == 3;

        private static void Load()
        {
            if (s_Data != null) return;
            s_Data = new Dictionary<string, ItemData>();
            var asset = Resources.Load<TextAsset>("BioItems");
            if (asset == null) { GameLogger.Warning("[BioItemVisuals] Resources/BioItems.json not found."); return; }
            var file = JsonUtility.FromJson<FileData>(asset.text);
            if (file?.items == null) return;
            foreach (var d in file.items)
                if (!string.IsNullOrEmpty(d.id)) s_Data[d.id] = d;
        }

        /// <summary>
        /// Builds the item under <paramref name="parent"/>, or null when it has no look, its mesh is missing or the shader
        /// is missing (the caller then uses the icon tile).
        /// </summary>
        public static GameObject TryCreate(string itemId, Transform parent)
        {
            if (!Has(itemId)) return null;
            var mesh = BioBodies.Get("item_" + itemId);
            var look = LookFor(itemId);
            if (mesh == null || look == null) return null;

            var root = new GameObject($"BioItem_{itemId}");
            root.transform.SetParent(parent, worldPositionStays: false);
            s_Block ??= new MaterialPropertyBlock();
            s_Block.SetFloat(SeedId, UnityEngine.Random.Range(0f, 40f));   // its own clock, for as long as it is pooled

            var body = StructureParts.AddMesh("Body", root.transform, mesh, look.body, Vector3.zero);
            body.GetComponent<MeshRenderer>().SetPropertyBlock(s_Block);
            var skinMesh = look.skin != null ? BioBodies.Get($"item_{itemId}_skin") : null;
            if (skinMesh != null)
            {
                var skin = StructureParts.AddMesh("Skin", root.transform, skinMesh, look.depth, Vector3.zero);
                var r = skin.GetComponent<MeshRenderer>();
                r.sharedMaterials = new[] { look.depth, look.skin };
                r.SetPropertyBlock(s_Block);
            }
            if (look.glowMesh != null) StructureParts.AddMesh("Glow", root.transform, look.glowMesh, look.glow, Vector3.zero);
            return root;
        }

        /// <summary>
        /// Holds a built item in its rest pose (the baked mesh exactly): the icon renderer uses it, since the clock in an
        /// Editor render is wherever <c>_Time</c> happens to be.
        /// </summary>
        public static void HoldStill(GameObject visual)
        {
            if (visual == null) return;
            var block = new MaterialPropertyBlock();
            foreach (var name in new[] { "_Sway", "_Wobble", "_Drift", "_Bands", "_Spin", "_Breathe", "_Beat" }) block.SetFloat(name, 0f);
            foreach (var r in visual.GetComponentsInChildren<MeshRenderer>(true))
                if (r.sharedMaterial != null && r.sharedMaterial.shader != null && r.sharedMaterial.shader.name == ShaderName)
                    r.SetPropertyBlock(block);
        }

        // One set of materials (and the glow mesh) per item id, shared by every copy.
        private static Look LookFor(string id)
        {
            // The Editor can unload the materials (a test's scene reset): build them again when they are gone.
            if (s_Looks.TryGetValue(id, out var look) && look.body != null && (look.data.skin == null || !HasSkin(look.data) || look.skin != null))
                return look;
            var shader = Shader.Find(ShaderName);
            if (shader == null)
            {
                GameLogger.Warning($"[BioItemVisuals] Shader '{ShaderName}' missing; '{id}' falls back to its icon tile.");
                return null;
            }
            var d = s_Data[id];
            look = new Look { data = d, body = Motion(Own(new Material(shader) { name = $"BioItem_{id}" }), d) };
            if (HasSkin(d))
            {
                look.depth = Motion(Own(new Material(shader) { name = $"BioItem_{id}_depth", renderQueue = 3140 }), d);
                look.depth.SetFloat("_ColorMask", 0f);
                look.skin = Motion(Own(new Material(shader) { name = $"BioItem_{id}_skin", renderQueue = 3150 }), d);
                look.skin.SetFloat("_Mode", 1f);
                look.skin.SetFloat("_SrcBlend", 5f);
                look.skin.SetFloat("_DstBlend", 10f);
                look.skin.SetFloat("_ZWrite", 0f);
                look.skin.SetFloat("_Clear", d.skin.clear);
                look.skin.SetFloat("_Rim", d.skin.rim);
                look.skin.SetColor("_Edge", Rgb(d.skin.edge));
                look.skin.SetColor("_BaseColor", Rgb(d.skin.body));
            }
            if (d.glows != null && d.glows.Length > 0 && Shader.Find(GlowShader) != null)
            {
                var b = new EnergyMeshBuilder();
                foreach (var gl in d.glows) b.Card(new Vector3(gl.at[0], gl.at[1], gl.at[2]), gl.size, Rgb(gl.color), gl.alpha);
                look.glowMesh = b.ToMesh($"BioItemGlow_{id}");
                look.glowMesh.hideFlags = HideFlags.DontSave;
                look.glow = Own(new Material(Shader.Find(GlowShader)) { name = $"BioItem_{id}_glow", renderQueue = 3160 });
                look.glow.SetFloat("_Breathe", 0.18f);       // the fire (Early Humans) flickers
                look.glow.SetFloat("_BreatheFreq", 3.1f);
            }
            s_Looks[id] = look;
            return look;
        }

        // Shared by every copy for the whole session, like BioBodies' meshes.
        private static Material Own(Material m) { m.hideFlags = HideFlags.DontSave; return m; }

        private static Material Motion(Material m, ItemData d)
        {
            m.SetFloat("_Roam", 1f);
            m.SetFloat("_Sway", d.sway);
            m.SetFloat("_SwaySpeed", d.swaySpeed);
            m.SetFloat("_Wobble", d.wobble);
            m.SetFloat("_Drift", d.drift);
            m.SetFloat("_Bands", d.bands);
            m.SetFloat("_Spin", d.spin);
            m.SetFloat("_Breathe", d.breathe);
            m.SetFloat("_Beat", d.beat);
            m.SetFloat("_BeatSpeed", d.beatSpeed);
            m.SetFloat("_RippleScale", RippleScale);
            if (d.shape != null && d.shape.Length == 3) m.SetVector("_SwayShape", new Vector4(d.shape[0], d.shape[1], d.shape[2], 0f));
            return m;
        }

        /// <summary>Items are small: the wobble ripple is drawn tighter so it shows across one (motion.py RIPPLE).</summary>
        internal const float RippleScale = 2.6f;

        private static Color Rgb(float[] c) => c != null && c.Length >= 3 ? new Color(c[0], c[1], c[2]) : Color.white;
    }
}
