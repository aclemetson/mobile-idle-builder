using System;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Building capacity upgrades (output and input buffers) under the Surplus Containment line (#641 lines,
    /// 2026-12-01): each level of the line opens one more capacity level, so Surplus Containment I opens level 2 and
    /// V opens level 6. Pure, for the inspector and tests.
    /// </summary>
    public static class CapacityRules
    {
        static readonly string[] Roman = { "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X" };

        /// <summary>Highest capacity level the research allows: 1 + the CapacityLevel effect total.</summary>
        public static int OpenLevel(float capacityEffect) => 1 + Math.Max(0, (int)Math.Round(capacityEffect));

        /// <summary>
        /// "Needs Surplus Containment III" when <paramref name="nextLevel"/> is above what the research opens, else
        /// null (it can be bought).
        /// </summary>
        public static string LockedText(int nextLevel, float capacityEffect)
        {
            if (nextLevel <= OpenLevel(capacityEffect)) return null;
            int need = nextLevel - 1;
            return need >= 1 && need <= Roman.Length ? $"Needs Surplus Containment {Roman[need - 1]}" : "Needs more Surplus Containment";
        }
    }
}
