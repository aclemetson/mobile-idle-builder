using System;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The prestige currency (Higgs Bosons) a net worth is worth. The one formula for the award
    /// (<see cref="PrestigeSystem"/>) and the preview (<see cref="HudText.CalculatePrestigePreview"/>), so they can't
    /// disagree (#972).
    /// </summary>
    public static class PrestigeMath
    {
        /// <summary>What prestiging at <paramref name="netWorth"/> pays right now: live config, shop upgrades and megastructure.</summary>
        public static long EarnedNow(double netWorth)
        {
            var cfg = GameBootstrap.Instance?.gameConfig;
            return Earned(netWorth,
                          cfg != null ? cfg.prestigeBaseValue     : 5000f,
                          cfg != null ? cfg.prestigeCurrencyScale : 50f,
                          PersistentUpgradeService.Instance?.GetEffect(UpgradeEffectType.PrestigeGainMultiplier) ?? 0f,
                          MegastructureService.Instance?.GetPrestigeGainBonus() ?? 0f);
        }

        /// <summary>
        /// floor(max(0, log10(netWorth / baseValue) x scale)), then x (1 + shop bonus), then x (1 + megastructure bonus),
        /// rounded down after each. 0 for a net worth that isn't a finite positive number: a corrupt value must never
        /// reach the prestige balance, which is permanent (#975).
        /// </summary>
        public static long Earned(double netWorth, float baseValue, float scale, float shopBonus, float megaBonus)
        {
            if (!(netWorth > 0d) || double.IsInfinity(netWorth) || !(baseValue > 0f)) return 0L;
            double raw = Math.Floor(Math.Log10(netWorth / baseValue) * scale);
            if (!(raw > 0d) || double.IsInfinity(raw)) return 0L;
            return WithBonus(WithBonus((long)raw, shopBonus), megaBonus);
        }

        // Decimal, so +15% on 100 is 115 (in double, 100 x 1.15 is 114.99...).
        static long WithBonus(long earned, float bonus) =>
            bonus > 0f && !float.IsInfinity(bonus) ? (long)(earned * (1m + (decimal)bonus)) : earned;
    }
}
