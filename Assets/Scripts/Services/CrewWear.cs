using System;
using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>A building a builder could maintain, as the pick sees it: its anchor key, the cell a builder stands on and its condition (0-100).</summary>
    public struct CrewWearTarget
    {
        public int   Key;
        public int   SpotX, SpotY;
        public float Condition;
    }

    /// <summary>
    /// The crew world's wear and maintenance rules (C6c; docs/agents/tasks/archive/crew-c6c-wear-maintenance.md) as plain static functions, no Unity,
    /// unit-tested. They mirror the crew sim's <c>wearRate</c>, <c>maintainRate</c> and condition step. <see cref="CrewService"/> ticks the
    /// wear, <see cref="CrewHauler"/> drives the builders with these.
    /// <list type="bullet">
    /// <item><b>Wear.</b> A built building that <see cref="Wears"/> loses <c>crew_wear_rate</c> % an hour x (1 - the research's wear reduction).</item>
    /// <item><b>Effect.</b> 50% or more: full speed. Below 50%: speed x condition / 50. At 0 it is broken and stops (<see cref="Factor"/>).</item>
    /// <item><b>Maintain.</b> A builder on Maintain walks to the lowest-condition wearing building that has any wear (ties go to the nearest) and
    /// repairs <c>crew_maintain_rate</c> % a minute x its level multiplier while it stands there, up to 100; then on to the next lowest (owner
    /// 2026-12-10: one stood at a building it had finished). A Build builder with no site open does the same for buildings below 90%.</item>
    /// </list>
    /// </summary>
    public static class CrewWear
    {
        /// <summary>A builder's mode (<see cref="CrewWorkerSaveData.buildMode"/>): the sites first (default), or keep the buildings up.</summary>
        public const int ModeBuild = 0, ModeMaintain = 1;

        public const float Full = 100f;            // as new
        public const float FullSpeedAt = 50f;      // at or above this the building runs at full speed
        public const float MaintainBelow = 90f;    // builders only pick a building below this; the look draws nothing at or above it
        public const float WarnBelow = 50f;        // the look turns amber below this (and red at 0)

        /// <summary>
        /// True when the crew building <paramref name="buildingId"/> wears once built: the harvesters, the production buildings, the plants and the
        /// dock. Not the poles, piles, quarters or the lab (veins are not buildings, and a construction site wears nothing: the caller checks that).
        /// </summary>
        public static bool Wears(string buildingId) =>
            !string.IsNullOrEmpty(buildingId) && buildingId != CrewService.QuartersId && buildingId != CrewService.PoleId
            && buildingId != CrewService.PileId && buildingId != CrewService.LabId && buildingId != CrewService.SiteId;   // no crew role and no power class: they relay, store, house or take goods

        /// <summary>The wear reduction a research total gives, kept to 0..1 (three steps of 0.2 add to 0.6, not compounded).</summary>
        public static float Reduction(float researchTotal) => Math.Min(1f, Math.Max(0f, researchTotal));

        /// <summary>Condition points lost an hour: <c>crew_wear_rate</c> x (1 - the reduction).</summary>
        public static float WearPerHour(CrewConfig cfg, float reduction) => Math.Max(0f, cfg.WearRate) * (1f - Reduction(reduction));

        /// <summary>The condition after <paramref name="dt"/> factory seconds of wear (never below 0).</summary>
        public static float Worn(CrewConfig cfg, float condition, float reduction, float dt) =>
            dt <= 0f ? Clamp(condition) : Clamp(condition - WearPerHour(cfg, reduction) * dt / 3600f);

        /// <summary>Condition points one builder repairs a second: <c>crew_maintain_rate</c> % a minute x its level multiplier.</summary>
        public static float RepairPerSecond(CrewConfig cfg, int level) => Math.Max(0f, cfg.MaintainRate) / 60f * CrewRules.Units(cfg, level);

        /// <summary>The condition after one builder stood at the building for <paramref name="dt"/> seconds (0 when it is not there or on strike), capped at 100.</summary>
        public static float Repaired(CrewConfig cfg, float condition, int level, float dt, bool atBuilding, bool striking) =>
            atBuilding && !striking && dt > 0f ? Clamp(condition + RepairPerSecond(cfg, level) * dt) : Clamp(condition);

        /// <summary>The speed factor of a condition: 1 from 50 up, condition / 50 below it, 0 at 0 (broken).</summary>
        public static float Factor(float condition) =>
            condition <= 0f ? 0f : condition >= FullSpeedAt ? 1f : condition / FullSpeedAt;

        /// <summary>True when the building is broken: it stops and the inspector says so.</summary>
        public static bool IsBroken(float condition) => condition <= 0f;

        /// <summary>True when the world should draw the building's condition bar: below 90%.</summary>
        public static bool ShowsBar(float condition) => condition < MaintainBelow;

        /// <summary>The bar's colour class: 0 worn (50 to 90), 1 amber (below 50), 2 red (broken).</summary>
        public static int BarKind(float condition) => condition <= 0f ? 2 : condition < WarnBelow ? 1 : 0;

        /// <summary>The percentage the inspector shows, 0 to 100 (rounded down so "100%" means as new; a part-worn building never reads 100).</summary>
        public static int Percent(float condition) => (int)Math.Floor(Clamp(condition) + 1e-4f);

        /// <summary>
        /// The condition below which a builder in <paramref name="mode"/> will pick a building: any wear for a Maintain builder (it keeps going
        /// from one building to the next lowest), below 90% for a Build builder keeping buildings up while no site is open.
        /// </summary>
        public static float PickBelow(int mode) => mode == ModeMaintain ? Full : MaintainBelow;

        /// <summary>Does a builder in <paramref name="mode"/> keep buildings up now: a Maintain builder always does, a Build builder only when no site is open.</summary>
        public static bool Maintains(int mode, bool anySiteOpen) => mode == ModeMaintain || !anySiteOpen;

        /// <summary>
        /// The building a builder at (<paramref name="fromX"/>, <paramref name="fromY"/>) walks to: the lowest condition below
        /// <paramref name="below"/> (default 90%; <see cref="PickBelow"/> per mode). Ties go to the nearest by <paramref name="dist"/>, default
        /// Manhattan; an unreachable one is skipped. A building in <paramref name="taken"/> (another builder is on it) is passed over while any
        /// other qualifies; with none left a second builder may share it. -1 = none.
        /// </summary>
        public static int PickTarget(IReadOnlyList<CrewWearTarget> targets, int fromX, int fromY, ICollection<int> taken, Func<int, int, int, int, int> dist = null,
                                     float below = MaintainBelow)
        {
            dist ??= CrewJobBoard.Manhattan;
            if (targets == null) return -1;
            int best = Pick(targets, fromX, fromY, taken, dist, below);
            return best >= 0 || taken == null || taken.Count == 0 ? best : Pick(targets, fromX, fromY, null, dist, below);
        }

        static int Pick(IReadOnlyList<CrewWearTarget> targets, int fromX, int fromY, ICollection<int> taken, Func<int, int, int, int, int> dist, float below)
        {
            int best = -1, bd = int.MaxValue;
            for (int i = 0; i < targets.Count; i++)
            {
                var t = targets[i];
                if (t.Condition >= below || t.Condition >= Full - 1e-3f) continue;   // as new: nothing to repair
                if (taken != null && taken.Contains(t.Key)) continue;
                int d = dist(fromX, fromY, t.SpotX, t.SpotY);
                if (d == CrewJobBoard.Unreachable) continue;
                if (best < 0) { best = i; bd = d; continue; }
                float diff = t.Condition - targets[best].Condition;
                if (diff < -1e-4f || (Math.Abs(diff) <= 1e-4f && d < bd)) { best = i; bd = d; }
            }
            return best;
        }

        static float Clamp(float c) => c < 0f ? 0f : c > Full ? Full : c;
    }
}
