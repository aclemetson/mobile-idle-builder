using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Per-world income for the Statistics panel's world tabs (#782). Only the world the player is in runs live; the
    /// others earn while the player is away, from the layout snapshot each site saves (<see cref="IdleCollectionSnapshot"/>,
    /// paid by <see cref="OfflineCollectionService"/>). So a world's rate is the live 60 s average for the world the
    /// player is in and its layout's rate for the others. Pure; the databases are passed in.
    /// </summary>
    public static class WorldStats
    {
        /// <summary>
        /// Entropy per second a site's layout pays at the full rate (before the idle collection cut): every chain that
        /// ends at an entropy sink, at its sell value. Chains that end as items pay no entropy.
        /// </summary>
        public static double LayoutRate(IdleCollectionSnapshot snap)
        {
            if (snap?.chains == null) return 0d;
            double rate = 0d;
            foreach (var chain in snap.chains)
                if (chain != null && chain.endsAtEntropySink)
                    rate += (double)chain.itemsPerSecond * chain.baseSellValue;
            return rate;
        }

        /// <summary>
        /// <see cref="LayoutRate(IdleCollectionSnapshot)"/> summed over the sites of world <paramref name="worldIndex"/>.
        /// A save with no per-site list has only the active site's snapshot (<c>idleSnapshot</c>).
        /// </summary>
        public static double LayoutRate(SaveData save, WorldDatabaseSO worlds, SiteDatabaseSO sites, int worldIndex)
        {
            if (save == null) return 0d;
            var snaps = save.siteSnapshots;
            if (snaps == null || snaps.Count == 0)
            {
                int active = save.currentRun?.activeWorldIndex ?? 0;
                return active == worldIndex ? LayoutRate(save.idleSnapshot) : 0d;
            }
            double rate = 0d;
            for (int i = 0; i < snaps.Count; i++)
                if (WorldLayout.WorldIndexForSiteIndex(worlds, sites, i) == worldIndex)
                    rate += LayoutRate(snaps[i]);
            return rate;
        }

        /// <summary>
        /// The crew world's layout income, in $ a second (owner 2026-12-10): the sites' saved <c>moneyPerSecond</c> (net of wages, what the
        /// time away pays). Entropy chains pay nothing there, so <see cref="LayoutRate(SaveData, WorldDatabaseSO, SiteDatabaseSO, int)"/> is 0 for it.
        /// </summary>
        public static double LayoutMoneyRate(SaveData save, WorldDatabaseSO worlds, SiteDatabaseSO sites, int worldIndex)
        {
            if (save == null) return 0d;
            var snaps = save.siteSnapshots;
            if (snaps == null || snaps.Count == 0)
            {
                int active = save.currentRun?.activeWorldIndex ?? 0;
                return active == worldIndex ? (save.idleSnapshot?.moneyPerSecond ?? 0d) : 0d;
            }
            double rate = 0d;
            for (int i = 0; i < snaps.Count; i++)
                if (snaps[i] != null && WorldLayout.WorldIndexForSiteIndex(worlds, sites, i) == worldIndex)
                    rate += snaps[i].moneyPerSecond;
            return rate;
        }

        /// <summary>
        /// The income a world tab shows: the live rate (<paramref name="live"/>) for the world the player is in, its
        /// layout's rate for any other.
        /// </summary>
        public static double Income(bool inThisWorld, double live, double layout) => inThisWorld ? live : layout;

        /// <summary>
        /// Income the idle projection starts from on the All tab: the live rate of the world the player is in plus the
        /// layout rate of every other unlocked world, since time away pays every world (<paramref name="otherWorlds"/>).
        /// </summary>
        public static double AllWorldsIncome(double live, IEnumerable<double> otherWorlds)
        {
            double total = live;
            if (otherWorlds != null) foreach (var r in otherWorlds) total += r;
            return total;
        }

        /// <summary>The tabs to show: none with fewer than two unlocked worlds, else "All" then each unlocked world.</summary>
        public static bool ShowTabs(int unlockedWorlds) => unlockedWorlds >= 2;
    }
}
