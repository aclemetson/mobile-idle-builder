using System;
using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Base buildings (C5a): buildings a site always has at a fixed cell (<see cref="SiteSO.baseBuildings"/>, game_data
    /// <c>base_buildings</c>), today the crew world's truck dock and research lab. They are free, are not in the build menu
    /// (<see cref="BuildingSO.baseOnly"/>), are added on every grid load when missing, and can't be moved or demolished. Pure rules, so the
    /// tests need no scene; <see cref="GridSaveService"/> places them and the deconstruct and move controllers refuse them.
    /// </summary>
    public static class BaseBuildingRules
    {
        /// <summary>A base building that is missing and should be placed.</summary>
        public struct Spot
        {
            public string     BuildingId;
            public Vector2Int Cell;
        }

        /// <summary>
        /// The base buildings still to add: skips an empty id, a repeated cell, one that is already placed (anywhere: it can't be
        /// moved, so a copy elsewhere is the same building) and one whose cell is not free.
        /// </summary>
        public static List<Spot> Missing(IReadOnlyList<SiteBaseBuilding> wanted, Func<string, bool> isPlaced, Func<SiteBaseBuilding, bool> isFree)
        {
            var result = new List<Spot>();
            if (wanted == null) return result;
            var seen = new HashSet<Vector2Int>();
            foreach (var w in wanted)
            {
                if (w == null || string.IsNullOrEmpty(w.buildingId)) continue;
                var cell = new Vector2Int(w.x, w.y);
                if (!seen.Add(cell)) continue;
                if (isPlaced != null && isPlaced(w.buildingId)) continue;
                if (isFree != null && !isFree(w)) continue;
                result.Add(new Spot { BuildingId = w.buildingId, Cell = cell });
            }
            return result;
        }

        /// <summary>A base building is never demolished (or refunded); every other building may be.</summary>
        public static bool CanRemove(BuildingSO building) => building == null || !building.baseOnly;

        /// <summary>A base building stays at its fixed cell.</summary>
        public static bool CanMove(BuildingSO building) => building == null || !building.baseOnly;

        /// <summary>The refusal shown when the player tries to move or demolish a base building.</summary>
        public static string RefusalText(BuildingSO building = null) =>
            building != null && building.id == CrewService.LabId ? Loc.Ui("The research lab can't be moved or removed.")
                                                                 : Loc.Ui("The truck dock can't be moved or removed.");
    }
}
