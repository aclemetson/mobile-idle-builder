using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>
    /// C2a (2026-12-08): Metallurgy was folded into Engineering, one crew world from ore to the Dyson Sphere. Only
    /// testers ever played either world, so their progress there is reset instead of migrated (owner decision). Runs
    /// once per save (<see cref="SaveData.crewWorldVersion"/>), on load in <see cref="ECSLoadBridge"/>, before idle
    /// earnings and before research is copied into ECS.
    ///
    /// <para><b>What it resets:</b> the crew world's research (main line, improvements and the old Metallurgy Grid
    /// Expansion ids), its research in progress, its tutorial and intro, its map and idle snapshot, and the
    /// megastructure stage and contributions. Megastructure material and expansions are Ascension currency and are
    /// kept.</para>
    ///
    /// <para><b>What it keeps:</b> a player who finished Biology's "Path to Metallurgy" keeps the world open, now as
    /// Engineering (it is the same path, renamed). The old "Path to Engineering" (delivered in Metallurgy) is gone.</para>
    ///
    /// <para><b>Version 2 (C4b, 2026-12-08):</b> the crew world has no belts, transporters carry every item. A save at version 1
    /// (or a fresh version 0 one, whose Foundry grid the version 1 reset just emptied) has every belt on the Foundry grid
    /// removed once, with no refund (belts cost nothing there to refund), together with the dead-end marks and splits that
    /// belong to them.</para>
    ///
    /// <para><b>Indices:</b> the world list lost <c>world_metallurgy</c> (index 3), so Engineering moved from 4 to 3,
    /// and the site list lost its last entry, <c>site_assembly</c> (index 7). A player standing in either crew world is
    /// moved to Physics (world 0, site 0). Grid and snapshot lists are cut to the site count.</para>
    /// </summary>
    public static class CrewWorldReset
    {
        public const int Version = 2;
        public const string OldMetallurgy = "world_metallurgy";
        public const string OldAssemblySite = "site_assembly";
        const int OldCrewWorldIndexFirst = 3;   // world_metallurgy was 3, world_engineering 4

        static readonly string[] OldGridLine =
            { "grid_expansion_metallurgy_1", "grid_expansion_metallurgy_2", "grid_expansion_metallurgy_3", "grid_expansion_metallurgy_4" };

        /// <summary>Applies the reset once. <paramref name="crewResearch"/> = every research id of the crew world
        /// (tab or required world Engineering); <paramref name="foundryIndex"/> = the crew world's site index;
        /// <paramref name="siteCount"/> = sites in the database. Returns true when the save was changed.</summary>
        public static bool Migrate(SaveData save, ICollection<string> crewResearch, int foundryIndex, int siteCount)
        {
            if (save == null || save.crewWorldVersion >= Version) return false;
            bool touched = false;
            if (save.crewWorldVersion < 1) touched |= FoldIntoEngineering(save, crewResearch, foundryIndex, siteCount);
            if (save.crewWorldVersion < 2) touched |= RemoveFoundryBelts(save, foundryIndex);
            save.crewWorldVersion = Version;
            return touched;
        }

        /// <summary>Version 2: removes every belt (and its dead-end marks and splits) from the Foundry grid. Returns true when anything went.</summary>
        public static bool RemoveFoundryBelts(SaveData save, int foundryIndex)
        {
            var grids = save?.currentRun?.grids;
            if (grids == null || foundryIndex < 0 || foundryIndex >= grids.Count || grids[foundryIndex] == null) return false;
            var g = grids[foundryIndex];
            bool had = (g.conveyors?.Count ?? 0) > 0 || (g.blockedOutputs?.Length ?? 0) > 0 || (g.splits?.Length ?? 0) > 0;
            g.conveyors?.Clear();
            g.blockedOutputs = null;
            g.splits = null;
            if (had) GameLogger.Info("[CrewWorldReset] the crew world has no belts: the Foundry's belts were removed.");
            return had;
        }

        static bool FoldIntoEngineering(SaveData save, ICollection<string> crewResearch, int foundryIndex, int siteCount)
        {
            bool hadOld = save.unlockedWorlds != null && save.unlockedWorlds.Remove(OldMetallurgy);
            bool hadEng = save.unlockedWorlds != null && save.unlockedWorlds.Remove(WorldGate.Engineering);
            bool touched = hadOld || hadEng;
            // Biology's path was "Path to Metallurgy"; finishing it now opens Engineering.
            if (hadOld && save.unlockedWorlds != null) save.unlockedWorlds.Add(WorldGate.Engineering);

            touched |= save.unlockedSites != null && save.unlockedSites.Remove(OldAssemblySite);

            if (save.worldTaskSets != null)
            {
                // the old Path to Engineering went; the Biology path keeps its progress under the new world id
                touched |= save.worldTaskSets.RemoveAll(t => t != null && t.worldId == WorldGate.Engineering) > 0;
                foreach (var t in save.worldTaskSets)
                    if (t != null && t.worldId == OldMetallurgy) { t.worldId = WorldGate.Engineering; touched = true; }
            }

            touched |= save.worldTutorials != null &&
                       save.worldTutorials.RemoveAll(t => t != null && IsCrew(t.worldId)) > 0;
            touched |= save.worldsIntroSeen != null && save.worldsIntroSeen.RemoveAll(IsCrew) > 0;

            if (save.megastructureStage > 0 || (save.megastructureContribKeys?.Count ?? 0) > 0) touched = true;
            save.megastructureStage = 0;
            save.megastructureContribKeys?.Clear();
            save.megastructureContribValues?.Clear();

            var run = save.currentRun;
            if (run != null)
            {
                bool Crew(string id) => !string.IsNullOrEmpty(id) &&
                                        ((crewResearch != null && crewResearch.Contains(id)) ||
                                         System.Array.IndexOf(OldGridLine, id) >= 0);
                touched |= save.unlockedResearch != null && save.unlockedResearch.RemoveAll(Crew) > 0;
                if (Crew(save.activeResearchId)) { save.activeResearchId = null; save.activeResearchCompleteUtc = null; touched = true; }
                touched |= run.moreActiveResearch != null && run.moreActiveResearch.RemoveAll(e => e != null && Crew(e.id)) > 0;
                if (run.researchProgressKeys != null && run.researchProgressValues != null)
                    for (int i = run.researchProgressKeys.Count - 1; i >= 0; i--)
                        if (Crew(run.researchProgressKeys[i]))
                        {
                            run.researchProgressKeys.RemoveAt(i);
                            if (i < run.researchProgressValues.Count) run.researchProgressValues.RemoveAt(i);
                            touched = true;
                        }

                if (run.grids != null)
                {
                    if (foundryIndex > 0 && foundryIndex < run.grids.Count) { run.grids[foundryIndex] = new GridSaveData(); touched = true; }
                    if (siteCount > 0 && run.grids.Count > siteCount) { run.grids.RemoveRange(siteCount, run.grids.Count - siteCount); touched = true; }
                }
                if (run.activeWorldIndex >= OldCrewWorldIndexFirst || run.activeSiteIndex == foundryIndex ||
                    (siteCount > 0 && run.activeSiteIndex >= siteCount))
                {
                    if (run.activeWorldIndex != 0 || run.activeSiteIndex != 0) touched = true;
                    run.activeWorldIndex = 0;
                    run.activeSiteIndex  = 0;
                }
            }

            if (save.siteSnapshots != null)
            {
                if (foundryIndex > 0 && foundryIndex < save.siteSnapshots.Count) { save.siteSnapshots[foundryIndex] = new IdleCollectionSnapshot(); touched = true; }
                if (siteCount > 0 && save.siteSnapshots.Count > siteCount)
                { save.siteSnapshots.RemoveRange(siteCount, save.siteSnapshots.Count - siteCount); touched = true; }
            }

            if (touched) GameLogger.Info("[CrewWorldReset] Metallurgy folded into Engineering: crew-world progress reset.");
            return touched;
        }

        static bool IsCrew(string worldId) => worldId == OldMetallurgy || worldId == WorldGate.Engineering;
    }
}
