using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The buildable area of a world's map (#641 lines; 2026-12-02: 22x22 map, 14x14 start). A run starts on the
    /// 14x14 at x/y 3..16, one row and column past the old 12x12 on each side of the Demon's area, and each Grid
    /// Expansion level adds a ring of one tile per side (16, 18, 20); the fourth opens the whole map. Buildings, belts
    /// and bought fields need buildable cells; what already stands outside keeps working.
    /// <para>
    /// Per world: a world's area grows only with its own Grid Expansion research (research tagged with that world),
    /// and a world with no such line builds on its whole map. Since P6 (2026-12-02) every world has one
    /// (scripts/research_tracks.py), so every world starts on the 14x14. Pure, for the grid, placement and tests.
    /// </para>
    /// </summary>
    public static class BuildAreaRules
    {
        public const int StartSize = 14;
        /// <summary>Lowest buildable x and y at the start (the starting area's corner).</summary>
        public const int StartMin  = 3;
        /// <summary>Tiles a level adds across the area: one on each side.</summary>
        public const int RingWidth = 2;
        /// <summary>Levels in a Grid Expansion line; the last one opens the whole map.</summary>
        public const int MaxRings  = 4;

        /// <summary>The buildable rectangle for <paramref name="rings"/> Grid Expansion levels on a w x h grid.</summary>
        public static RectInt Area(int rings, int width, int height)
        {
            rings = Mathf.Max(0, rings);
            if (rings >= MaxRings) return new RectInt(0, 0, width, height);
            int min  = StartMin - rings * (RingWidth / 2);
            int size = StartSize + RingWidth * rings;
            int x0 = Mathf.Clamp(min, 0, width),  x1 = Mathf.Clamp(min + size, 0, width);
            int y0 = Mathf.Clamp(min, 0, height), y1 = Mathf.Clamp(min + size, 0, height);
            return new RectInt(x0, y0, x1 - x0, y1 - y0);
        }

        public static bool Contains(int x, int y, int rings, int width, int height) =>
            Area(rings, width, height).Contains(new Vector2Int(x, y));

        /// <summary>The world a research or save belongs to: an empty id is Physics.</summary>
        public static string WorldKey(string worldId) => string.IsNullOrEmpty(worldId) ? WorldGate.Physics : worldId;

        /// <summary>
        /// Fallback when research data isn't loaded: only the Physics world has a Grid Expansion line. With data, use
        /// <see cref="HasLine"/>.
        /// </summary>
        public static bool AppliesTo(string worldId) => WorldKey(worldId) == WorldGate.Physics;

        /// <summary>True when <paramref name="worldId"/> has its own Grid Expansion research, so it starts small.</summary>
        public static bool HasLine(IEnumerable<ResearchSO> all, string worldId)
        {
            if (all == null) return AppliesTo(worldId);
            string key = WorldKey(worldId);
            foreach (var r in all)
                if (r != null && WorldKey(r.world) == key && Grows(r)) return true;
            return false;
        }

        /// <summary>Grid Expansion levels owned in <paramref name="worldId"/>: only that world's own research counts.</summary>
        public static int RingsIn(IEnumerable<ResearchSO> unlocked, string worldId)
        {
            if (unlocked == null) return 0;
            string key = WorldKey(worldId);
            var mine = new List<ResearchSO>();
            foreach (var r in unlocked)
                if (r != null && WorldKey(r.world) == key) mine.Add(r);
            return Mathf.RoundToInt(ResearchService.SumEffect(mine, ResearchEffectType.BuildArea));
        }

        /// <summary>True when <paramref name="r"/> grows a world's build area (a Grid Expansion level).</summary>
        public static bool Grows(ResearchSO r)
        {
            if (r.effects == null) return false;
            foreach (var e in r.effects)
                if (e.type == ResearchEffectType.BuildArea) return true;
            return false;
        }
    }
}
