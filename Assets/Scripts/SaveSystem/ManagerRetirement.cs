using System;
using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Managers retired (C1, 2026-12): the hireable building managers are gone from every world. A save is
    /// migrated once on load (<see cref="ECSLoadBridge"/>, before the prestige currency is copied into ECS):
    /// every ✦ spent on managers, hires and stars, is refunded by lowering
    /// <see cref="SaveData.prestigeCurrencySpent"/>. Held ✦ is earned minus spent, so the player gets it back
    /// while lifetime earned (and Ascension's <c>prestigeCurrency = prestigeCurrencySpent</c>) stays correct.
    /// The three legacy lists are then cleared, which makes it run once, and the amount waits in
    /// <see cref="SaveData.managerRefundPending"/> for the one-time notice (HudChromeSubController).
    /// <para>
    /// The cost table is copied here because the manager data (ManagerSO, game_data.json <c>managers</c>) is
    /// deleted in the same change. Remove this class with the legacy save fields after global launch.
    /// </para>
    /// </summary>
    public static class ManagerRetirement
    {
        /// <summary>
        /// ✦ costs from game_data.json <c>managers</c> (2026-12-08): <c>hire_cost_prestige</c> and
        /// <c>star_costs</c> (index k = the cost to reach star k + 1; index 0, star 1, is the hired state).
        /// </summary>
        internal static readonly Dictionary<string, (int hire, int[] starCosts)> Costs = new()
        {
            ["mgr_tinker"]       = (10,  new[] { 0, 20, 30, 40, 50 }),
            ["mgr_stoker"]       = (10,  new[] { 0, 20, 30, 40, 50 }),
            ["mgr_packrat"]      = (25,  new[] { 0, 50, 75, 100, 125 }),
            ["mgr_overclocker"]  = (40,  new[] { 0, 80, 120, 160, 200 }),
            ["mgr_conductor"]    = (60,  new[] { 0, 120, 180, 240, 300 }),
            ["mgr_duplicator"]   = (150, new[] { 0, 300, 450, 600, 750 }),
            ["mgr_chronomancer"] = (300, new[] { 0, 600, 900, 1200, 1500 }),
            ["mgr_demiurge"]     = (800, new[] { 0, 1600, 2400, 3200, 4000 }),
        };

        /// <summary>What one migration gave back.</summary>
        public readonly struct Result
        {
            /// <summary>✦ actually credited (the drop in <see cref="SaveData.prestigeCurrencySpent"/>).</summary>
            public readonly long Refunded;
            /// <summary>Distinct known managers that were hired.</summary>
            public readonly int Hires;
            public Result(long refunded, int hires) { Refunded = refunded; Hires = hires; }
        }

        /// <summary>Refunds and clears the save's managers; a save with none (or already migrated) is untouched.</summary>
        public static Result Migrate(SaveData save)
        {
            if (save == null) return default;
            bool any = (save.hiredManagers?.Count ?? 0) > 0 || (save.managerStars?.Count ?? 0) > 0 ||
                       (save.managerAssignments?.Count ?? 0) > 0;
            if (!any) return default;

            long owed = 0;
            int hires = 0;
            var seen = new HashSet<string>();
            if (save.hiredManagers != null)
                foreach (var id in save.hiredManagers)
                {
                    if (string.IsNullOrEmpty(id) || !seen.Add(id) || !Costs.TryGetValue(id, out var c)) continue;
                    hires++;
                    owed += c.hire + StarsPaid(c.starCosts, StarsOf(save, id));
                }

            long before = save.prestigeCurrencySpent;
            save.prestigeCurrencySpent = Math.Max(0, before - owed);
            long refunded = before - save.prestigeCurrencySpent;
            save.managerRefundPending += refunded;

            save.hiredManagers?.Clear();
            save.managerStars?.Clear();
            save.managerAssignments?.Clear();

            if (owed != refunded)
                GameLogger.Warning($"[ManagerRetirement] Owed {owed:N0}✦ but only {before:N0}✦ was recorded as spent; refunded {refunded:N0}✦.");
            GameLogger.Info($"[ManagerRetirement] Managers retired: {hires} hired, refunded {refunded:N0}✦.");
            return new Result(refunded, hires);
        }

        /// <summary>The save's star tier for <paramref name="managerId"/> (no entry = 1, the hired base).</summary>
        internal static int StarsOf(SaveData save, string managerId)
        {
            int stars = 1;
            if (save?.managerStars == null) return stars;
            foreach (var e in save.managerStars)
                if (e != null && e.managerId == managerId && e.stars > stars) stars = e.stars;
            return stars;
        }

        /// <summary>✦ paid to go from star 1 to <paramref name="stars"/> (clamped to the table).</summary>
        internal static long StarsPaid(int[] starCosts, int stars)
        {
            if (starCosts == null) return 0;
            stars = Math.Max(1, Math.Min(stars, starCosts.Length));
            long paid = 0;
            for (int k = 1; k < stars; k++) paid += Math.Max(0, starCosts[k]);
            return paid;
        }
    }
}
