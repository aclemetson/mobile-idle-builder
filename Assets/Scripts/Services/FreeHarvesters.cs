using System;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Turnkey Builder (prestige shop, f4): the first N harvesters placed each run cost nothing, N = its level. Any
    /// world's harvester counts (Harvester, Nucleon Harvester, Extractor, Metal and Organic Harvesters). The count is
    /// run state (<see cref="CurrentRunData.freeHarvestersUsed"/>, cleared by prestige) and removing a building does
    /// not give a free placement back, so place-and-remove can never pay out more than N harvesters a run.
    /// The rules are pure; the live helpers read the save and the prestige shop.
    /// </summary>
    public static class FreeHarvesters
    {
        public static bool IsHarvester(BuildingSO so) =>
            so != null && !string.IsNullOrEmpty(so.id) && (so.id == "harvester" || so.id.EndsWith("_harvester", StringComparison.Ordinal));

        /// <summary>Free placements still left this run.</summary>
        public static int Left(int granted, int used) => Math.Max(0, granted - Math.Max(0, used));

        /// <summary>The price to place <paramref name="so"/>: 0 for a harvester while free placements are left.</summary>
        public static long Price(BuildingSO so, long reducedCost, int left) =>
            IsHarvester(so) && left > 0 ? 0 : reducedCost;

        // ── Live ─────────────────────────────────────────────────────────────

        /// <summary>Free placements the prestige shop grants per run (Turnkey Builder level).</summary>
        public static int Granted() =>
            (int)Math.Round(PersistentUpgradeService.Instance?.GetEffect(UpgradeEffectType.BuildingStartPrePlaced) ?? 0f);

        public static int LeftNow()
        {
            var run = SaveManager.Instance?.Current?.currentRun;
            return run == null ? 0 : Left(Granted(), run.freeHarvestersUsed);
        }

        /// <summary>The price to place <paramref name="so"/> now, after the prestige discount.</summary>
        public static long PriceNow(BuildingSO so, long reducedCost) => Price(so, reducedCost, LeftNow());

        /// <summary>
        /// Uses a free placement for <paramref name="so"/> when one is left: returns true (charge nothing) and counts it.
        /// </summary>
        public static bool TryUse(BuildingSO so)
        {
            if (!IsHarvester(so) || LeftNow() <= 0) return false;
            SaveManager.Instance.Current.currentRun.freeHarvestersUsed++;
            return true;
        }
    }
}
