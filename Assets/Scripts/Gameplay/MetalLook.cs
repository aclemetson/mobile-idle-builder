using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Shared pieces of Metallurgy's "Forge glow" look (2026-12-07): the <c>MetalForge</c> shader's materials, the seam
    /// glow colours, and the forge positions the shader cools the products by (a product is white-hot beside a Materials
    /// Forge and its own metal a few tiles away, so no item keeps any state).
    /// </summary>
    public static class MetalLook
    {
        public const string ShaderName = "MobileIdleBuilder/MetalForge";
        const int MaxForges = 16;

        static readonly int TintId        = Shader.PropertyToID("_Tint");
        static readonly int ForgePosId    = Shader.PropertyToID("_ForgePos");
        static readonly int ForgeCountId  = Shader.PropertyToID("_ForgeCount");

        static Material s_Shared;
        static readonly List<Transform> s_Forges = new();
        static readonly Vector4[] s_ForgePos = new Vector4[MaxForges];

        /// <summary>
        /// Crack and crystal glow by field id: the ores' own colours from the approved mockup (a field's
        /// <c>field_color</c> is its tile colour, too dark to glow for coal or rutile).
        /// </summary>
        static readonly Dictionary<string, Color> SeamGlows = new()
        {
            { "hematite_field",     new Color(1.00f, 0.08f, 0.04f) },
            { "coal_field",         new Color(1.00f, 0.35f, 0.05f) },
            { "bauxite_field",      new Color(1.00f, 0.45f, 0.15f) },
            { "chalcopyrite_field", new Color(0.20f, 1.00f, 0.50f) },
            { "rutile_field",       new Color(0.95f, 0.65f, 0.15f) },
            { "quartz_sand_field",  new Color(0.70f, 0.85f, 1.00f) },
        };

        /// <summary>True when the shader is in the build (it is always included; tests and fallbacks check it).</summary>
        public static bool Available => Shader.Find(ShaderName) != null;

        /// <summary>The glow colour for a seam: the ore's own colour, else the field colour brightened.</summary>
        public static Color SeamGlow(FieldSO field)
        {
            if (field == null) return new Color(1f, 0.45f, 0.1f);
            if (field.id != null && SeamGlows.TryGetValue(field.id, out var c)) return c;
            var f = field.fieldColor;
            float m = Mathf.Max(f.r, Mathf.Max(f.g, Mathf.Max(f.b, 0.05f)));
            return new Color(f.r / m, f.g / m, f.b / m);
        }

        /// <summary>One material shared by every item (items carry no per-copy state).</summary>
        public static Material Shared
        {
            get
            {
                if (s_Shared != null) return s_Shared;
                var shader = Shader.Find(ShaderName);
                if (shader == null) return null;
                s_Shared = new Material(shader) { name = "MetalItems", hideFlags = HideFlags.DontSave };
                return s_Shared;
            }
        }

        /// <summary>A material of its own (a building's parts: tints, pulses and glow differ per building).</summary>
        public static Material NewMaterial(string name, Color tint)
        {
            var shader = Shader.Find(ShaderName);
            if (shader == null) return null;
            var m = new Material(shader) { name = name };
            m.SetColor(TintId, tint);
            return m;
        }

        /// <summary>Adds a child drawing <paramref name="mesh"/> (no collider, shadows or probes).</summary>
        public static MeshRenderer AddPart(string name, Transform parent, Mesh mesh, Material mat, Vector3 localPos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, worldPositionStays: false);
            go.transform.localPosition = localPos;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return r;
        }

        /// <summary>A Materials Forge joins the cooling field (its products glow beside it).</summary>
        public static void AddForge(Transform t)
        {
            if (t != null && !s_Forges.Contains(t)) s_Forges.Add(t);
            PushForges();
        }

        public static void RemoveForge(Transform t)
        {
            s_Forges.Remove(t);
            PushForges();
        }

        /// <summary>Writes the forge positions to the shader globals (forges never move once placed).</summary>
        public static void PushForges()
        {
            s_Forges.RemoveAll(f => f == null);
            int n = Mathf.Min(s_Forges.Count, MaxForges);
            for (int i = 0; i < n; i++) s_ForgePos[i] = s_Forges[i].position;
            Shader.SetGlobalVectorArray(ForgePosId, s_ForgePos);
            Shader.SetGlobalFloat(ForgeCountId, n);
        }

        internal static int ForgeCount { get { s_Forges.RemoveAll(f => f == null); return s_Forges.Count; } }
    }
}
