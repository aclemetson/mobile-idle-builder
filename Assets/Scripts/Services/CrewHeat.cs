using System;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The crew world's heat rules (C7; docs/agents/tasks/archive/crew-c7-heat.md), pure and unit-tested. Metal leaves the Blast Furnace hot and the
    /// Rolling Mill only works it while it is hot. Heat lives <b>only on a transporter's load</b>: a hot item picked up at a furnace starts
    /// with <c>crew_heat_seconds</c> of heat, which counts down while it is carried; one picked up at a pile or the dock is cold. Items in a
    /// furnace's output, and in a hot-input building's input, stay hot (nothing tracks them). A hot-input building refuses a cold load of a hot item.
    /// </summary>
    public static class CrewHeat
    {
        /// <summary>Colour steps of a glowing load box (1 = nearly out, <see cref="GlowSteps"/> = just picked up); 0 = no glow.</summary>
        public const int GlowSteps = 5;

        /// <summary>A load's heat in seconds at pickup: the full <c>crew_heat_seconds</c> for a hot item taken at a furnace, else 0 (cold).</summary>
        public static float StartHeat(CrewConfig c, bool itemHot, bool fromFurnace) =>
            itemHot && fromFurnace ? Math.Max(0f, (c ?? CrewConfig.Default).HeatSeconds) : 0f;

        /// <summary>The heat left after <paramref name="dt"/> seconds of carrying (never below 0).</summary>
        public static float Cool(float heat, float dt) => Math.Max(0f, heat - Math.Max(0f, dt));

        /// <summary>
        /// True when a building takes the load: a building that needs a hot item hot (<paramref name="hotInput"/>) takes a hot item only while
        /// it still has heat; anything else takes anything (a cold load of a hot item is a normal item for a pile, the dock or a normal consumer).
        /// </summary>
        public static bool Accepts(bool hotInput, bool itemHot, float heat) => !(hotInput && itemHot) || heat > 0f;

        /// <summary>The walk-speed multiplier of a transporter of <paramref name="level"/>: 1 + <c>crew_walk_bonus_per_level</c> per level above 1 (L1 1.0x, L2 1.25x, L3 1.5x).</summary>
        public static float WalkFactor(CrewConfig c, int level) => 1f + Math.Max(0f, (c ?? CrewConfig.Default).WalkBonusPerLevel) * Math.Max(0, level - 1);

        /// <summary>Tiles a second a transporter of <paramref name="level"/> walks: <c>crew_haul_speed</c> x <see cref="WalkFactor"/> (a promotion speeds the walk a little; the cart grows with the level units).</summary>
        public static float WalkSpeed(CrewConfig c, int level) => (c ?? CrewConfig.Default).HaulSpeed * WalkFactor(c, level);

        /// <summary>Seconds a transporter of <paramref name="level"/> needs to walk <paramref name="tiles"/> tiles (infinite when it cannot move).</summary>
        public static float WalkSeconds(CrewConfig c, int level, float tiles)
        {
            float v = WalkSpeed(c, level);
            return v > 0f ? Math.Max(0f, tiles) / v : float.PositiveInfinity;
        }

        /// <summary>Tiles a transporter of <paramref name="level"/> can walk loaded before a fresh hot load runs out of heat.</summary>
        public static float HotRange(CrewConfig c, int level) => WalkSpeed(c, level) * (c ?? CrewConfig.Default).HeatSeconds;

        /// <summary>True when a fresh hot load still has heat on arrival after walking <paramref name="tiles"/> tiles.</summary>
        public static bool ArrivesHot(CrewConfig c, int level, float tiles) => tiles < HotRange(c, level);

        /// <summary>The glow step of a load (0 = cold, 1..<see cref="GlowSteps"/>); the renderer fades from orange to the item's tint as it falls.</summary>
        public static int Glow(float heat, float total)
        {
            if (heat <= 0f || total <= 0f) return 0;
            int step = (int)Math.Ceiling(Math.Min(1f, heat / total) * GlowSteps);
            return Math.Max(1, Math.Min(GlowSteps, step));
        }
    }
}
