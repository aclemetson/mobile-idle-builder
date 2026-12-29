using System;
using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>A construction site as the builders see it: its anchor key, the cell a builder stands on and the work left.</summary>
    public struct CrewSite
    {
        public int   Key;
        public int   SpotX, SpotY;
        public float WorkLeft;
    }

    /// <summary>
    /// The crew world's construction rules (C6b; docs/agents/tasks/archive/crew-c6b-construction.md) as plain static functions, no Unity: when a
    /// placement is a site, which site a builder walks to, how much work it removes and when the building is done. Mirrors EngSim's
    /// <c>BuilderJob</c> and the builder branch of <c>Arrive</c>. <see cref="CrewHauler"/> drives the builders with these on the main thread.
    /// </summary>
    public static class CrewBuild
    {
        /// <summary>
        /// The work a new building starts with: <c>crew_build_work</c> for a building the player places in the live crew world, else 0 (built at
        /// once). A base building (the dock, the lab, the first plant) is never a site, and neither is anything placed while the world's
        /// tutorial runs (it could stall: nobody has been hired to build yet).
        /// </summary>
        public static float WorkForPlacement(CrewConfig cfg, bool crewWorldLive, bool crewBuilding, bool baseBuilding, bool tutorialActive) =>
            crewWorldLive && crewBuilding && !baseBuilding && !tutorialActive ? Math.Max(0f, cfg.BuildWork) : 0f;

        /// <summary>True when a tutorial step lets the player's placements be construction sites (its <c>crew_sites</c> flag, C10a). No step = no.</summary>
        public static bool SitesAllowed(TutorialStepDef step) => step != null && step.crewSites;

        /// <summary>The role a building needs now: none (null) while it is a site, else its own. A site is staffed by nobody, so it works at 0.</summary>
        public static string Role(string role, bool underConstruction) => underConstruction ? null : role;

        /// <summary>How many of the buildings count (beds of quarters, bays of a dock): the ones that are not sites.</summary>
        public static int CountBuilt(IEnumerable<bool> underConstruction)
        {
            int n = 0;
            if (underConstruction != null) foreach (bool site in underConstruction) if (!site) n++;
            return n;
        }

        /// <summary>True while <paramref name="workLeft"/> says the building is not up yet.</summary>
        public static bool IsSite(float workLeft) => workLeft > 0f;

        /// <summary>
        /// The site a builder at (<paramref name="fromX"/>, <paramref name="fromY"/>) walks to: the nearest by <paramref name="dist"/> (default
        /// Manhattan; <see cref="CrewJobBoard.Unreachable"/> skips a site it can't walk to). Ties keep the earlier one. -1 = none.
        /// </summary>
        public static int Nearest(IReadOnlyList<CrewSite> sites, int fromX, int fromY, Func<int, int, int, int, int> dist = null)
        {
            dist ??= CrewJobBoard.Manhattan;
            int best = -1, bd = int.MaxValue;
            if (sites == null) return best;
            for (int i = 0; i < sites.Count; i++)
            {
                if (!IsSite(sites[i].WorkLeft)) continue;
                int d = dist(fromX, fromY, sites[i].SpotX, sites[i].SpotY);
                if (d == CrewJobBoard.Unreachable) continue;
                if (d < bd) { bd = d; best = i; }
            }
            return best;
        }

        /// <summary>
        /// The work one builder removes in <paramref name="dt"/> factory seconds: dt x the level multiplier while it stands at the site and is
        /// not on strike, else 0.
        /// </summary>
        public static float WorkDone(CrewConfig cfg, int level, float dt, bool atSite, bool striking) =>
            atSite && !striking && dt > 0f ? dt * CrewRules.Units(cfg, level) : 0f;

        /// <summary>The work left after <paramref name="done"/> is removed (never below 0).</summary>
        public static float Apply(float workLeft, float done) => Math.Max(0f, workLeft - Math.Max(0f, done));

        /// <summary>True when the work left says the building is built.</summary>
        public static bool IsDone(float workLeft) => workLeft <= 0f;

        /// <summary>How much of the building is up, 0 to 1 (the progress bar and the inspector's percentage).</summary>
        public static float Fraction(float workLeft, float total) =>
            total <= 0f ? 1f : Math.Min(1f, Math.Max(0f, 1f - workLeft / total));

        /// <summary>The percentage the inspector shows, 0 to 100, rounded down so "100%" means finished.</summary>
        public static int Percent(float workLeft, float total) => (int)Math.Floor(Fraction(workLeft, total) * 100f + 1e-4f);

        /// <summary>
        /// The total a site started with, for its progress bar: the larger of the configured work and what is left (a save from before a
        /// retune can hold more than today's figure).
        /// </summary>
        public static float TotalFor(CrewConfig cfg, float workLeft) => Math.Max(Math.Max(1f, cfg.BuildWork), workLeft);

        /// <summary>The builders' combined work a second on a site: the sum of their level multipliers (those standing there, not on strike).</summary>
        public static float Rate(CrewConfig cfg, IEnumerable<int> levelsAtSite)
        {
            float sum = 0f;
            if (levelsAtSite != null) foreach (int l in levelsAtSite) sum += CrewRules.Units(cfg, l);
            return sum;
        }

        /// <summary>Seconds the given builders need to finish <paramref name="workLeft"/> (infinity with no builder at work).</summary>
        public static float SecondsLeft(float workLeft, float ratePerSecond) =>
            workLeft <= 0f ? 0f : ratePerSecond <= 0f ? float.PositiveInfinity : workLeft / ratePerSecond;
    }
}
