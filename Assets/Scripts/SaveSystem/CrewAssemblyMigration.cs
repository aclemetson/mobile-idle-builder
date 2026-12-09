using System;
using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// C11c (2026-12-08): the Component Fabricator (building id 10) split into the Assembly Line, the Clean Room and the Antimatter Lab and was
    /// removed from the data. Only testers ever played the crew world, so a saved Fabricator is converted in place on load
    /// (<see cref="ECSLoadBridge"/>), before the grid is rebuilt:
    /// <list type="bullet">
    /// <item><b>It becomes an Assembly Line at the same cell and rotation</b> when that fits (its footprint clears every other saved building).
    /// Level, input and storage levels, build progress and wear are kept; so are its posted workers (posts are keyed by the cell). Its recipe is
    /// kept when the Assembly Line makes it, else cleared (the Clean Room's and the Antimatter Lab's recipes are not the line's).</item>
    /// <item><b>Else it is removed and its price refunded</b> as money ($30,000), and its workers lose their post.</item>
    /// </list>
    /// Idempotent: it looks for the old id, which is gone afterwards. Keep the id out of any future building (see <c>game_data.json</c> building_id).
    /// </summary>
    public static class CrewAssemblyMigration
    {
        /// <summary>The retired Component Fabricator's building id.</summary>
        public const int FabricatorBuildingId = 10;
        /// <summary>What the Fabricator cost in money (the Assembly Line's price): what a removed one refunds.</summary>
        public const double FabricatorPrice = 30000d;

        /// <summary>What the migration did.</summary>
        public struct Result
        {
            public int    Replaced;     // Fabricators turned into Assembly Lines
            public int    Refunded;     // Fabricators removed with a refund
            public double RefundMoney;  // the money given back
            public bool   Changed => Replaced > 0 || Refunded > 0;
        }

        /// <summary>
        /// Converts every saved Fabricator in the run's grids. <paramref name="assemblyBuildingId"/> is the Assembly Line's building id,
        /// <paramref name="footprintOf"/> a building id's footprint (null or unknown = 1x1), <paramref name="assemblyRecipeIds"/> the recipe ids the
        /// Assembly Line makes.
        /// </summary>
        public static Result Migrate(SaveData save, int assemblyBuildingId, Vector2Int assemblyFootprint, Func<int, Vector2Int> footprintOf,
                                     ICollection<int> assemblyRecipeIds)
        {
            var result = new Result();
            var run = save?.currentRun;
            if (run == null) return result;
            if (run.grids != null)
                foreach (var g in run.grids) Convert(run, g, assemblyBuildingId, assemblyFootprint, footprintOf, assemblyRecipeIds, ref result);
            // The legacy single-grid mirror holds the first site's grid (aliased with grids[0] when it exists): never a crew-world grid, but be safe.
            if (run.grid != null && (run.grids == null || run.grids.Count == 0 || !ReferenceEquals(run.grids[0], run.grid)))
                Convert(run, run.grid, assemblyBuildingId, assemblyFootprint, footprintOf, assemblyRecipeIds, ref result);
            if (result.RefundMoney > 0d) run.money += result.RefundMoney;
            if (result.Changed)
                GameLogger.Info($"[CrewAssemblyMigration] Component Fabricator retired: {result.Replaced} became an Assembly Line, {result.Refunded} removed and refunded ${result.RefundMoney:0}.");
            return result;
        }

        static void Convert(CurrentRunData run, GridSaveData grid, int assemblyId, Vector2Int assemblyFootprint, Func<int, Vector2Int> footprintOf,
                            ICollection<int> assemblyRecipeIds, ref Result result)
        {
            if (grid?.buildings == null) return;
            for (int i = grid.buildings.Count - 1; i >= 0; i--)
            {
                var b = grid.buildings[i];
                if (b == null || b.buildingId != FabricatorBuildingId || b.position == null || b.position.Length < 2) continue;
                if (Fits(grid, b, assemblyFootprint, footprintOf))
                {
                    b.buildingId = assemblyId;
                    if (b.recipeId >= 0 && (assemblyRecipeIds == null || !assemblyRecipeIds.Contains(b.recipeId))) b.recipeId = -1;
                    b.stackHeight = 0; b.stackLevel = 0; b.storageTargets = null;
                    result.Replaced++;
                }
                else
                {
                    int key = CrewRules.PosKey(b.position[0], b.position[1]);
                    grid.buildings.RemoveAt(i);
                    if (run.crew != null) foreach (var w in run.crew) if (w != null && w.postPosKey == key) w.postPosKey = CrewRules.NoPost;
                    if (run.crewPriorities != null) run.crewPriorities.RemoveAll(p => p != null && p.posKey == key);
                    result.Refunded++;
                    result.RefundMoney += FabricatorPrice;
                }
            }
        }

        // The replacement fits when its cells (rotated like the old building) overlap no other saved building's cells.
        static bool Fits(GridSaveData grid, BuildingSaveData old, Vector2Int assemblyFootprint, Func<int, Vector2Int> footprintOf)
        {
            var mine = Cells(old.position[0], old.position[1], assemblyFootprint, old.rotation);
            foreach (var other in grid.buildings)
            {
                if (other == null || ReferenceEquals(other, old) || other.position == null || other.position.Length < 2) continue;
                var fp = footprintOf != null ? footprintOf(other.buildingId) : Vector2Int.one;
                foreach (var c in Cells(other.position[0], other.position[1], fp, other.rotation))
                    if (mine.Contains(c)) return false;
            }
            return true;
        }

        static HashSet<Vector2Int> Cells(int x, int y, Vector2Int footprint, int rotation)
        {
            var fp = PortUtils.RotatedFootprint(new Vector2Int(Mathf.Max(1, footprint.x), Mathf.Max(1, footprint.y)), rotation);
            var set = new HashSet<Vector2Int>();
            for (int dx = 0; dx < fp.x; dx++)
                for (int dy = 0; dy < fp.y; dy++) set.Add(new Vector2Int(x + dx, y + dy));
            return set;
        }
    }
}
