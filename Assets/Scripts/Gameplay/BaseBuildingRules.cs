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

        /// <summary>
        /// C6a: true when the building anchored at (<paramref name="x"/>, <paramref name="y"/>) is the one the site gives for free: a
        /// <paramref name="wanted"/> entry of the same building at that very cell. A coal power plant is buildable too, so only the plant
        /// standing on the base cell is the base one; extras can be moved and demolished.
        /// </summary>
        public static bool IsBaseInstance(BuildingSO building, int x, int y, IReadOnlyList<SiteBaseBuilding> wanted)
        {
            if (building == null || wanted == null) return false;
            foreach (var w in wanted)
                if (w != null && w.buildingId == building.id && w.x == x && w.y == y) return true;
            return false;
        }

        /// <summary>Demolishing: refused for a base-only building and for the base instance of a buildable one (the first power plant).</summary>
        public static bool CanRemoveAt(BuildingSO building, int x, int y, IReadOnlyList<SiteBaseBuilding> wanted) =>
            CanRemove(building) && !IsBaseInstance(building, x, y, wanted) && !StageLocked(building);

        /// <summary>Moving: refused for a base-only building and for the base instance of a buildable one (the first power plant).</summary>
        public static bool CanMoveAt(BuildingSO building, int x, int y, IReadOnlyList<SiteBaseBuilding> wanted) =>
            CanMove(building) && !IsBaseInstance(building, x, y, wanted) && !StageLocked(building);

        /// <summary>C11d: the megastructure site can't be moved or demolished once a stage of the Dyson Sphere is up (<see cref="CrewMegasite.Locked"/>).</summary>
        public static bool StageLocked(BuildingSO building) =>
            building != null && CrewMegasite.Locked(building.id, MegastructureService.Instance != null ? MegastructureService.Instance.CompletedStages : 0);

        /// <summary>The active site's base buildings (empty when there is none).</summary>
        public static IReadOnlyList<SiteBaseBuilding> ActiveSiteBase()
        {
            var svc = SiteService.Instance;
            var site = svc != null ? svc.GetSite(svc.ActiveIndex) : null;
            return site?.baseBuildings;
        }

        /// <summary>The refusal shown when the player tries to move or demolish a base building.</summary>
        public static string RefusalText(BuildingSO building = null) =>
            building != null && building.id == CrewMegasite.SiteId ? Loc.Ui("The megastructure site can't be moved or removed once a stage is up.")
          : building != null && building.id == CrewService.LabId ? Loc.Ui("The research lab can't be moved or removed.")
          : building != null && building.id == CrewService.PlantId ? Loc.Ui("The first coal power plant can't be moved or removed.")
                                                                   : Loc.Ui("The truck dock can't be moved or removed.");
    }
}
