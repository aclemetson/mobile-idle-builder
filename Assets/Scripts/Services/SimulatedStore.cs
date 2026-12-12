using System;
using System.Collections.Generic;
using System.Globalization;

namespace MobileIdleBuilder
{
    /// <summary>One simulated purchase (no money moved), kept in the save: it counts against the month's test budget
    /// and is taken back when the save reaches a production build.</summary>
    [Serializable]
    public class SimulatedPurchase
    {
        public string productId;
        public int    cents;      // the US dollar price shown
        public long   crystals;   // 0 for Ad-Free
        public string utc;        // ISO 8601 UTC
    }

    /// <summary>
    /// Rules for simulated purchases (<c>iap.mode</c> = simulated / simulated_budget, dev and QA builds only). Pure over
    /// the save. <see cref="IAPService"/> runs the flow; no store is involved and nobody is charged.
    /// </summary>
    public static class SimulatedStore
    {
        /// <summary>The product's US dollar price in cents, from the same texts the shop falls back to; 0 if unknown.</summary>
        public static int PriceCents(string productId)
        {
            if (productId == AdFree.ProductId) return ParseCents(AdFree.FallbackPrice);
            foreach (var t in PremiumShopCalculator.CrystalPackTiers)
                if (t.ProductId == productId) return ParseCents(t.DisplayPrice);
            return 0;
        }

        static int ParseCents(string price) =>
            decimal.TryParse((price ?? "").TrimStart('$'), NumberStyles.Number, CultureInfo.InvariantCulture, out var usd)
                ? (int)Math.Round(usd * 100m) : 0;

        public static string Format(int cents) =>
            "$" + (cents / 100m).ToString("0.00", CultureInfo.InvariantCulture);

        /// <summary>Cents spent in <paramref name="utcNow"/>'s UTC calendar month.</summary>
        public static int SpentThisMonth(SaveData save, DateTime utcNow)
        {
            int sum = 0;
            if (save?.simulatedPurchases == null) return sum;
            foreach (var p in save.simulatedPurchases)
                if (p != null && DateTime.TryParse(p.utc, CultureInfo.InvariantCulture,
                        DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at)
                    && at.Year == utcNow.Year && at.Month == utcNow.Month)
                    sum += p.cents;
            return sum;
        }

        /// <summary>Cents left this month of a <paramref name="budgetUsd"/> dollar budget; never below 0.</summary>
        public static int LeftThisMonth(SaveData save, int budgetUsd, DateTime utcNow) =>
            Math.Max(0, budgetUsd * 100 - SpentThisMonth(save, utcNow));

        /// <summary>Whether the purchase may go through: always without a budget, else only while the month's budget covers it.</summary>
        public static bool CanAfford(SaveData save, IapMode mode, int cents, int budgetUsd, DateTime utcNow) =>
            mode != IapMode.SimulatedBudget || cents <= LeftThisMonth(save, budgetUsd, utcNow);

        /// <summary>When the budget refills: the 1st of the next UTC month.</summary>
        public static DateTime ResetsOn(DateTime utcNow) =>
            new DateTime(utcNow.Year, utcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(1);

        public static void Record(SaveData save, string productId, long crystals, DateTime utcNow)
        {
            if (save == null) return;
            save.simulatedPurchases ??= new List<SimulatedPurchase>();
            save.simulatedPurchases.Add(new SimulatedPurchase
            {
                productId = productId, cents = PriceCents(productId), crystals = crystals,
                utc = utcNow.ToString("o", CultureInfo.InvariantCulture),
            });
        }

        /// <summary>
        /// Takes back what simulated purchases gave, once. All builds share one app id, so a beta tester who updates to
        /// the production build keeps the local save. Crystals already spent stay spent (the balance stops at 0). Does
        /// nothing in dev and QA builds. Returns whether the save changed.
        /// </summary>
        public static bool StripForProduction(SaveData save, bool isTestBuild)
        {
            if (isTestBuild || save?.simulatedPurchases == null || save.simulatedPurchases.Count == 0) return false;
            long crystals = 0;
            foreach (var p in save.simulatedPurchases)
            {
                if (p == null) continue;
                crystals += p.crystals;
                if (p.productId == AdFree.ProductId) save.adFree = false;   // a real one comes back from the store receipt
            }
            save.paidCurrency      = Math.Max(0, save.paidCurrency - crystals);
            save.crystalsPurchased = Math.Max(0, save.crystalsPurchased - crystals);
            GameLogger.Info($"[IAP] Removed {save.simulatedPurchases.Count} simulated beta purchase(s) ({crystals} crystals) from the save.");
            save.simulatedPurchases.Clear();
            return true;
        }
    }
}
