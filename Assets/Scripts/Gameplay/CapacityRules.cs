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

        /// <summary>
        /// Expanded Vault (prestige shop, f4): +20% output and input buffer capacity per level, rounded, never below
        /// the base. <paramref name="vaultBonus"/> is the summed effect (0.2 per level).
        /// </summary>
        public static int WithVault(int capacity, float vaultBonus) =>
            vaultBonus <= 0f ? capacity : (int)Math.Round(capacity * (1.0 + vaultBonus), MidpointRounding.AwayFromZero);

        /// <summary>The Expanded Vault bonus from the prestige shop now (0 without the shop, as in baking and tests).</summary>
        public static float VaultBonusNow =>
            PersistentUpgradeService.Instance != null ? PersistentUpgradeService.Instance.GetEffect(UpgradeEffectType.VaultCapacity) : 0f;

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
            return need >= 1 && need <= Roman.Length ? Loc.Ui("Needs Surplus Containment {0}", Roman[need - 1]) : Loc.Ui("Needs more Surplus Containment");
        }
    }
}
