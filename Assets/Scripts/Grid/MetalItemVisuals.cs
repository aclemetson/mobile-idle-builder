using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Metallurgy's 16 items in the "Forge glow" look (owner pick 2026-12-07, scripts/metal_items/): ores as faceted rock
    /// with crystals glowing in their own colour, products as small real samples (an I-beam, a ribbed ingot, a coil of
    /// wire, a turbine blade, a wafer...). Meshes are <c>item_&lt;id&gt;</c> in <see cref="MetalBodies"/>, baked in the
    /// mockup camera's frame, so they face the camera (<see cref="BeltItemVisuals.Facing.Camera"/>) and always read as
    /// the approved render. Every copy shares one <c>MetalForge</c> material: the metal products glow white-hot beside a
    /// Materials Forge and cool to their metal along the belt in the shader (<see cref="MetalLook"/>), so pooled copies
    /// need no state. <see cref="BeltItemVisuals"/> routes these ids here (before the molecule look silica and iron oxide
    /// had).
    /// </summary>
    public static class MetalItemVisuals
    {
        const string Prefix = "item_";

        static HashSet<string> s_Ids;

        /// <summary>The item ids with a Metallurgy look.</summary>
        public static IEnumerable<string> Ids { get { Load(); return s_Ids; } }

        public static bool Has(string itemId) { Load(); return itemId != null && s_Ids.Contains(itemId); }

        /// <summary>True for the products that leave the forge hot.</summary>
        public static bool IsHot(string itemId) => Has(itemId) && MetalBodies.IsHot(Prefix + itemId);

        static void Load()
        {
            if (s_Ids != null) return;
            s_Ids = new HashSet<string>();
            foreach (var name in MetalBodies.Names)
                if (name.StartsWith(Prefix)) s_Ids.Add(name.Substring(Prefix.Length));
        }

        /// <summary>Builds the item under <paramref name="parent"/>, or null when its mesh or the shader is missing.</summary>
        public static GameObject TryCreate(string itemId, Transform parent)
        {
            if (!Has(itemId)) return null;
            var mesh = MetalBodies.Get(Prefix + itemId);
            var mat = MetalLook.Shared;
            if (mesh == null || mat == null)
            {
                if (mat == null) GameLogger.Warning($"[MetalItemVisuals] Shader '{MetalLook.ShaderName}' missing; '{itemId}' falls back to its icon tile.");
                return null;
            }
            var root = new GameObject($"MetalItem_{itemId}");
            root.transform.SetParent(parent, worldPositionStays: false);
            MetalLook.AddPart("Body", root.transform, mesh, mat, Vector3.zero);
            return root;
        }
    }
}
