using System;
using System.Collections.Generic;
using MobileIdleBuilder.Crew;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>A building's footprint on the grid (anchor cell, size in cells).</summary>
    public readonly struct CrewBox
    {
        public readonly int X, Y, W, H;
        public CrewBox(int x, int y, int w, int h) { X = x; Y = y; W = Math.Max(1, w); H = Math.Max(1, h); }
    }

    /// <summary>
    /// Where crew workers stand (C4a; docs/agents/tasks/archive/crew-c4a-workers-on-the-map.md), as pure functions so the rules are
    /// unit-tested without a scene. A <c>walkable</c> callback says whether a cell can be stood on (inside the unlocked
    /// area, under no building); it must return false off the map.
    /// <list type="bullet">
    /// <item><b>Work spot:</b> the first walkable cell touching the footprint, in a fixed order: the south side (left to
    /// right), then east (bottom to top), north (left to right), west (bottom to top), then the corners (south-west,
    /// south-east, north-east, north-west). None when every neighbour is blocked: a worker posted there is Confused.</item>
    /// <item><b>Home:</b> the work spot of the nearest crew quarters, else the spawn cell (or the walkable cell nearest it).</item>
    /// <item><b>At its post:</b> a worker counts only when its agent is Arrived at its own building's work spot.</item>
    /// </list>
    /// </summary>
    public static class CrewSpots
    {
        public static readonly string[] RoleIds =
        {
            CrewRules.Miner, CrewRules.Smelter, CrewRules.Forger, CrewRules.Operator,
            CrewRules.Transporter, CrewRules.Loader, CrewRules.Builder,
        };

        /// <summary>The role's index (the byte on <see cref="CrewWorkerRef"/>); 255 for an unknown role.</summary>
        public static byte RoleIndex(string role)
        {
            for (int i = 0; i < RoleIds.Length; i++) if (RoleIds[i] == role) return (byte)i;
            return 255;
        }

        /// <summary>The cells touching the footprint, in work-spot order.</summary>
        public static List<Vector2Int> NeighbourCells(CrewBox b)
        {
            var list = new List<Vector2Int>(2 * (b.W + b.H) + 4);
            for (int x = b.X; x < b.X + b.W; x++) list.Add(new Vector2Int(x, b.Y - 1));          // south
            for (int y = b.Y; y < b.Y + b.H; y++) list.Add(new Vector2Int(b.X + b.W, y));        // east
            for (int x = b.X; x < b.X + b.W; x++) list.Add(new Vector2Int(x, b.Y + b.H));        // north
            for (int y = b.Y; y < b.Y + b.H; y++) list.Add(new Vector2Int(b.X - 1, y));          // west
            list.Add(new Vector2Int(b.X - 1, b.Y - 1));                                          // corners
            list.Add(new Vector2Int(b.X + b.W, b.Y - 1));
            list.Add(new Vector2Int(b.X + b.W, b.Y + b.H));
            list.Add(new Vector2Int(b.X - 1, b.Y + b.H));
            return list;
        }

        /// <summary>The building's work spot; false when every neighbouring cell is blocked.</summary>
        public static bool WorkSpot(CrewBox b, Func<int, int, bool> walkable, out Vector2Int spot)
        {
            foreach (var c in NeighbourCells(b))
                if (walkable(c.x, c.y)) { spot = c; return true; }
            spot = default;
            return false;
        }

        /// <summary>The walkable cell nearest <paramref name="from"/> (itself when walkable), searching outward ring by ring.</summary>
        public static bool NearestWalkable(Vector2Int from, Func<int, int, bool> walkable, int maxRadius, out Vector2Int cell)
        {
            if (walkable(from.x, from.y)) { cell = from; return true; }
            for (int r = 1; r <= maxRadius; r++)
            {
                bool found = false;
                long best = long.MaxValue;
                cell = default;
                for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                    int x = from.x + dx, y = from.y + dy;
                    if (!walkable(x, y)) continue;
                    long d = (long)dx * dx + (long)dy * dy;
                    if (d < best) { best = d; cell = new Vector2Int(x, y); found = true; }
                }
                if (found) return true;
            }
            cell = default;
            return false;
        }

        /// <summary>
        /// Where an idle worker goes: the work spot of the crew quarters nearest <paramref name="from"/> (footprint centre
        /// to cell, ties keep the earlier quarters), else the spawn cell (moved to the nearest walkable cell if built over).
        /// False when there is nowhere at all.
        /// </summary>
        public static bool Home(IReadOnlyList<CrewBox> quarters, Vector2Int from, Func<int, int, bool> walkable,
                                Vector2Int spawn, bool hasSpawn, out Vector2Int home)
        {
            home = default;
            bool found = false;
            double best = double.MaxValue;
            if (quarters != null)
                foreach (var q in quarters)
                {
                    if (!WorkSpot(q, walkable, out var spot)) continue;
                    double cx = q.X + q.W * 0.5 - 0.5, cy = q.Y + q.H * 0.5 - 0.5;
                    double d = (cx - from.x) * (cx - from.x) + (cy - from.y) * (cy - from.y);
                    if (d < best) { best = d; home = spot; found = true; }
                }
            if (found) return true;
            return hasSpawn && NearestWalkable(spawn, walkable, 64, out home);
        }

        /// <summary>True when a worker is standing at its post: Arrived, and its destination is its building's work spot.</summary>
        public static bool IsAtPost(CrewAgentState state, int destinationCell, int workSpotCell) =>
            state == CrewAgentState.Arrived && workSpotCell >= 0 && destinationCell == workSpotCell;
    }
}
