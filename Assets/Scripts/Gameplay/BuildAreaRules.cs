using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The buildable area of the Physics map (#641 lines, 2026-12-01): a run starts on the centre 12x12 of the 20x20
    /// grid and each Grid Expansion level adds a ring of 2 tiles (14, 16, 18, then the whole map). Buildings, belts
    /// and bought fields need buildable cells; what already stands outside keeps working. Other worlds build on
    /// their whole map. Pure, for the grid, placement and tests.
    /// </summary>
    public static class BuildAreaRules
    {
        public const int StartSize = 12;
        public const int RingWidth = 2;

        /// <summary>The buildable rectangle for <paramref name="rings"/> Grid Expansion levels on a w x h grid.</summary>
        public static RectInt Area(int rings, int width, int height)
        {
            int grow = StartSize + RingWidth * Mathf.Max(0, rings);
            int sx = Mathf.Min(width, grow), sy = Mathf.Min(height, grow);
            return new RectInt((width - sx) / 2, (height - sy) / 2, sx, sy);
        }

        public static bool Contains(int x, int y, int rings, int width, int height) =>
            Area(rings, width, height).Contains(new Vector2Int(x, y));

        /// <summary>Only the Physics world starts small; worlds after it build on their whole map.</summary>
        public static bool AppliesTo(string worldId) => string.IsNullOrEmpty(worldId) || worldId == WorldGate.Physics;
    }
}
