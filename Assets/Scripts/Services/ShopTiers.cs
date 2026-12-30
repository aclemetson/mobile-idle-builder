using System.Collections.Generic;
using System.Linq;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Prestige shop tiers (#645, r1 prestige roadmap). Every <see cref="UpgradeDef"/> names a tier; a tier's rows show
    /// locked, with the milestone that opens them, until the player first reaches it. The tier reached is sticky
    /// (<see cref="SaveData.prestigeShopTier"/>): prestige resets the research that proved it, the shop stays open.
    /// Tier 0 = hidden (an upgrade whose effect is not wired yet). Levels already bought always keep working.
    /// </summary>
    public static class ShopTiers
    {
        public const int Max = 6;

        /// <summary>The research whose prerequisites mark the first wall: the player can see Oxygen's research.</summary>
        public const string OxygenWallResearch = "cno_cycle";

        /// <summary>What opens each tier, shown on its locked rows (index = tier).</summary>
        // loc:begin
        public static readonly string[] OpensAt =
        {
            "",
            "Start",
            "Reach the Oxygen wall",
            "Unlock Chemistry",
            "Unlock Biology",
            "Unlock Engineering",
            "Your first Ascension",
        };
        // loc:end

        /// <summary>
        /// The tier the save shows right now, without the sticky field: the furthest milestone in this run's research,
        /// the unlocked worlds and the Ascension count. <paramref name="oxygenWallPrereqs"/> are the ids
        /// <see cref="OxygenWallResearch"/> needs (null = unknown, so tier 2 only counts once it is researched).
        /// </summary>
        public static int Derived(SaveData save, IEnumerable<string> oxygenWallPrereqs)
        {
            if (save == null) return 1;
            if (save.ascensionCount > 0) return 6;
            var have = new HashSet<string>(save.unlockedResearch ?? new List<string>());
            // Tiers 4 and 5 hold Biology's and Engineering's own tracks. They opened at Iron Convergence and Ecosystems until
            // 2026-12-17, when both moved to the end of an Engineering run.
            if (save.unlockedWorlds != null)
            {
                if (save.unlockedWorlds.Contains(WorldGate.Engineering)) return 5;
                if (save.unlockedWorlds.Contains(WorldGate.Biology))     return 4;
                if (save.unlockedWorlds.Contains(WorldGate.Chemistry))   return 3;
            }
            if (have.Contains(OxygenWallResearch)) return 2;
            if (oxygenWallPrereqs != null)
            {
                var reqs = oxygenWallPrereqs.ToList();
                if (reqs.Count > 0 && reqs.All(have.Contains)) return 2;
            }
            return 1;
        }

        /// <summary>The highest tier among upgrades the player already owns (older saves bought them before tiers).</summary>
        public static int OwnedTier(PersistentUpgradeService svc)
        {
            if (svc == null) return 1;
            int t = 1;
            foreach (var def in PersistentUpgradeService.All)
                if (def.tier > t && svc.GetLevel(def.id) > 0) t = def.tier;
            return t;
        }

        /// <summary>Raises the sticky tier to what the save and owned levels prove, and returns it.</summary>
        public static int Update(SaveData save, IEnumerable<string> oxygenWallPrereqs, PersistentUpgradeService svc)
        {
            if (save == null) return 1;
            int t = System.Math.Max(save.prestigeShopTier, System.Math.Max(Derived(save, oxygenWallPrereqs), OwnedTier(svc)));
            t = System.Math.Min(System.Math.Max(t, 1), Max);
            if (t > save.prestigeShopTier) save.prestigeShopTier = t;
            return t;
        }

        /// <summary><see cref="Update(SaveData, IEnumerable{string}, PersistentUpgradeService)"/> on the live save and services.</summary>
        public static int UpdateLive()
        {
            var save = SaveManager.Instance?.Current;
            return Update(save, OxygenWallPrereqs(), PersistentUpgradeService.Instance);
        }

        /// <summary>The live research tree's prerequisites of <see cref="OxygenWallResearch"/>, or null without one.</summary>
        public static IEnumerable<string> OxygenWallPrereqs()
        {
            var all = ResearchService.Instance?.AllResearch;
            if (all == null) return null;
            foreach (var r in all)
                if (r != null && r.id == OxygenWallResearch)
                    return r.prerequisites?.Where(p => p != null).Select(p => p.id).ToList();
            return null;
        }

        /// <summary>True when <paramref name="def"/> is listed in the shop at all (tier 0 stays hidden).</summary>
        public static bool Listed(UpgradeDef def) => Listed(def, FeatureFlags.EngineeringEnabled);

        /// <summary>Pure rule behind <see cref="Listed(UpgradeDef)"/>: also unlisted when its world track is hidden (c13).</summary>
        public static bool Listed(UpgradeDef def, bool crewEnabled) =>
            def != null && def.tier > 0 && !WorldGate.IsHidden(def.world, crewEnabled);

        /// <summary>True when <paramref name="def"/>'s tier is open at <paramref name="tier"/>.</summary>
        public static bool IsOpen(UpgradeDef def, int tier) => Listed(def) && def.tier <= tier;
    }
}
