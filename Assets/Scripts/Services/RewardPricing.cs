using System;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Prices an entropy reward the one way every reward track pays it (the login calendar, the season track):
    /// <c>minutes</c> of full current production (the idle snapshot, as Time Warp prices it), never less than the flat
    /// <c>floor</c>. A fresh run or the crew world has no production chains, so without the floor such a claim paid 0
    /// (#1047). Call <see cref="Refresh"/> first when paying, so the price is today's factory, not the last autosave.
    /// </summary>
    public static class RewardPricing
    {
        /// <summary>Entropy a reward pays right now: the larger of <paramref name="floor"/> and <paramref name="minutes"/> of production.</summary>
        public static long EntropyFor(long floor, int minutes, SaveData save)
        {
            long scaled = 0;
            if (minutes > 0 && save != null)
                scaled = OfflineCollectionService.ComputeForDuration(save, GameBootstrap.Instance?.gameConfig,
                    PersistentUpgradeService.Instance, minutes * 60f)?.EntropyEarned ?? 0;
            return ScaledEntropy(floor, scaled);
        }

        /// <summary>The larger of the flat floor and the production-scaled amount, never negative (pure, for tests).</summary>
        public static long ScaledEntropy(long floor, long scaled) => Math.Max(Math.Max(floor, scaled), 0);

        static int s_refreshedFrame = -1;

        /// <summary>
        /// Rebuilds the idle snapshot from the live factory (a local save) so the next <see cref="EntropyFor"/> prices
        /// what the player has now. At most once a frame, so claiming every tier at once saves once.
        /// </summary>
        public static void Refresh()
        {
            int frame = UnityEngine.Time.frameCount;
            if (frame == s_refreshedFrame) return;
            s_refreshedFrame = frame;
            SaveManager.Instance?.SaveLocal();
        }
    }
}
