using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Tints a placement ghost's model: cyan where it can go, red where it can't, amber when it would sit
    /// outside power, pulsing gently. Parts drawn with a stock URP shader (including parts its structure adds
    /// later) get one see-through material; parts drawn with the game's own shaders keep them and take the
    /// tint through <c>_BaseColor</c>. Particles are hidden.
    /// </summary>
    public class PlacementGhostTint : MonoBehaviour
    {
        public static readonly Color ValidColor     = new(0.35f, 0.90f, 1.00f, 0.45f);
        public static readonly Color BlockedColor   = new(1.00f, 0.32f, 0.30f, 0.45f);
        public static readonly Color UnpoweredColor = new(1.00f, 0.72f, 0.25f, 0.45f);

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        /// <summary>The ghost's colour for a placement state (the same three states as the tile tint).</summary>
        public static Color ColorFor(bool valid, bool powered) =>
            !valid ? BlockedColor : powered ? ValidColor : UnpoweredColor;

        /// <summary>The pulsing alpha: between 70% and 100% of <paramref name="baseAlpha"/>, about once a second.</summary>
        public static float PulseAlpha(float baseAlpha, float time) =>
            baseAlpha * (0.85f + 0.15f * Mathf.Sin(time * 6f));

        Material              _mat;
        MaterialPropertyBlock _mpb;
        Color                 _color = ValidColor;
        readonly List<Renderer> _renderers = new();

        public Color Color => _color;

        public void SetColor(Color c)
        {
            _color = c;
            Apply();
        }

        void Awake()
        {
            _mpb = new MaterialPropertyBlock();
            var src = RenderingMaterials.Instance != null ? RenderingMaterials.Instance.Transparent : null;
            if (src == null) return;
            _mat = new Material(src) { name = "PlacementGhost" };
            _mat.renderQueue = 3150;   // after the see-through floor tiles, so the tiles never sort over it
        }

        void LateUpdate() => Apply();

        void Apply()
        {
            if (_mpb == null) return;
            var c = _color;
            c.a = PulseAlpha(_color.a, Time.time);

            // Structures may add parts or set their own blocks each frame: this runs after them and wins.
            GetComponentsInChildren(true, _renderers);
            foreach (var r in _renderers)
            {
                if (r == null) continue;
                if (r is ParticleSystemRenderer) { r.enabled = false; continue; }
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

                var shared = r.sharedMaterial;
                if (_mat != null && shared != null && shared != _mat && UsesStockShader(shared))
                {
                    int n = Mathf.Max(1, r.sharedMaterials.Length);
                    var mats = new Material[n];
                    for (int i = 0; i < n; i++) mats[i] = _mat;
                    r.sharedMaterials = mats;
                    shared = _mat;
                }

                // Our own shaders build their shapes in the vertex stage (glow ribbons, crystals), so those parts
                // keep their material and take the tint through _BaseColor, as hover and power tints do.
                // Their other per-part values are kept.
                r.GetPropertyBlock(_mpb);
                _mpb.SetColor(BaseColorId, shared == _mat ? c : Tinted(c));
                r.SetPropertyBlock(_mpb);
            }
        }

        /// <summary>A stock URP shader draws the mesh as it is, so the flat see-through material can replace it.</summary>
        internal static bool UsesStockShader(Material m) =>
            m != null && m.shader != null && m.shader.name.StartsWith("Universal Render Pipeline/");

        /// <summary>The tint for a part that keeps its own shader: its colour washed toward the ghost colour, brighter.</summary>
        internal static Color Tinted(Color ghost) =>
            new(Mathf.Lerp(1f, ghost.r, 0.7f) * 1.3f, Mathf.Lerp(1f, ghost.g, 0.7f) * 1.3f,
                Mathf.Lerp(1f, ghost.b, 0.7f) * 1.3f, Mathf.Clamp01(ghost.a + 0.25f));

        void OnDestroy()
        {
            if (_mat != null) Destroy(_mat);
        }
    }
}
