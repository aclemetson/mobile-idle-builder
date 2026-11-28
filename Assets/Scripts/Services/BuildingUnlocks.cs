using System;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Whether a building can be built yet. Its <see cref="BuildingSO.requiredResearch"/> opens it, and so does any
    /// other research that lists it in <see cref="ResearchSO.unlocksBuildings"/>: the shared Storage opens from
    /// Surplus Containment in Physics and from Water Cycle in Chemistry (chem cycles).
    /// </summary>
    public static class BuildingUnlocks
    {
        public static bool IsUnlocked(BuildingSO building, Func<string, bool> isResearchUnlocked,
                                      System.Collections.Generic.IEnumerable<ResearchSO> allResearch)
        {
            if (building == null || building.availableFromStart || building.requiredResearch == null) return true;
            if (isResearchUnlocked == null) return false;
            if (isResearchUnlocked(building.requiredResearch.id)) return true;
            if (allResearch == null) return false;
            foreach (var r in allResearch)
                if (r != null && r.unlocksBuildings != null && Array.IndexOf(r.unlocksBuildings, building) >= 0
                    && isResearchUnlocked(r.id))
                    return true;
            return false;
        }

        public static bool IsUnlocked(BuildingSO building, ResearchService research) =>
            IsUnlocked(building, research != null ? research.IsUnlocked : null, research?.AllResearch);
    }
}
