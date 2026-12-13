using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// A field building that needs a set pattern of fields under it (the Deuterium Extractor: two rows of quark
    /// fields and a row of lepton fields, physics lattice L2). <see cref="BuildingSO.fieldLayout"/> holds one row per
    /// local y, south first, each a comma-separated list of field types for x = 0..width-1. The pattern turns and
    /// mirrors with the building, using the same cell rule as <see cref="PortUtils.TransformPort"/>. Pure so
    /// placement is testable without a scene.
    /// </summary>
    public static class FieldLayout
    {
        /// <summary>
        /// The field type the building needs under <paramref name="placedCell"/> (a cell of the placed, turned
        /// footprint, relative to its anchor), or null when it has no layout or the layout leaves that tile open.
        /// </summary>
        public static string RequiredAt(string[] layout, Vector2Int baseFootprint, bool flipped, int rotation,
                                        Vector2Int placedCell)
        {
            if (layout == null || layout.Length == 0) return null;
            for (int y = 0; y < baseFootprint.y && y < layout.Length; y++)
            {
                if (string.IsNullOrEmpty(layout[y])) continue;
                var row = layout[y].Split(',');
                for (int x = 0; x < baseFootprint.x && x < row.Length; x++)
                {
                    if (Place(new Vector2Int(x, y), baseFootprint, flipped, rotation) != placedCell) continue;
                    var type = row[x].Trim();
                    return type.Length == 0 ? null : type;
                }
            }
            return null;
        }

        /// <summary>Where a local cell lands once the building is mirrored, then turned (90° CW steps).</summary>
        public static Vector2Int Place(Vector2Int local, Vector2Int baseFootprint, bool flipped, int rotation)
        {
            int x = local.x, y = local.y, w = baseFootprint.x, h = baseFootprint.y;
            if (flipped) x = (w - 1) - x;
            for (int i = 0; i < ((rotation % 4) + 4) % 4; i++)
            {
                int nx = y;
                int ny = (w - 1) - x;
                x = nx;
                y = ny;
                (w, h) = (h, w);
            }
            return new Vector2Int(x, y);
        }

        /// <summary>
        /// True when every tile of the placed footprint stands on the field type the layout asks for there.
        /// <paramref name="fieldTypeAt"/> gives the field type at a placed cell (null for bare ground).
        /// Buildings without a layout always fit.
        /// </summary>
        public static bool Fits(string[] layout, Vector2Int baseFootprint, bool flipped, int rotation,
                                System.Func<Vector2Int, string> fieldTypeAt)
        {
            if (layout == null || layout.Length == 0) return true;
            var placed = PortUtils.RotatedFootprint(baseFootprint, rotation);
            for (int dx = 0; dx < placed.x; dx++)
                for (int dy = 0; dy < placed.y; dy++)
                {
                    var cell = new Vector2Int(dx, dy);
                    var need = RequiredAt(layout, baseFootprint, flipped, rotation, cell);
                    if (need != null && need != fieldTypeAt?.Invoke(cell)) return false;
                }
            return true;
        }
    }
}
