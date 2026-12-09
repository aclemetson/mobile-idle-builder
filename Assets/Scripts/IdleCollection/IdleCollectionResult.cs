using System;
using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>The offline wear one site's crew buildings took: the anchor keys, the points an hour and the hours away.</summary>
    public sealed class CrewWearApplied
    {
        public int       Site;
        public List<int> Keys = new();
        public float     LossPerHour;
        public float     Hours;
    }

    /// <summary>
    /// Result of a single offline idle collection calculation.
    /// Passed from OfflineCollectionService to IdleReturnSubController for display.
    /// </summary>
    public class IdleCollectionResult
    {
        public float ElapsedSeconds;
        public float CappedSeconds;
        public float MaxSeconds;
        public Dictionary<int, int> ItemsEarned = new();
        public long  EntropyEarned;
        public double MoneyEarned;                              // crew world $, net of payroll (C9); paid through MoneyWallet.Earn
        public double MoneyGross;                               // C10b: the same money before wages (orders + spot); lifetime money counts this
        public Dictionary<int, long> LifeFormsMade  = new(); // Biology: generations gained (Evolution)
        public Dictionary<int, long> DemonDelivered = new(); // items the Demon consumed (world delivery tasks)
        // Offline wear applied to crew buildings on return (C9): the resume path writes it to the live buildings too.
        public List<CrewWearApplied> CrewWearOffline = new();

        /// <summary>C10b: what lifetime money gains beyond the net paid into the wallet (the wages the crew was owed while away).</summary>
        public double LifetimeExtra => MoneyGross > MoneyEarned ? MoneyGross - MoneyEarned : 0d;

        public bool HasAnyOutput =>
            EntropyEarned > 0 || MoneyEarned >= 1d || (ItemsEarned != null && ItemsEarned.Count > 0);

        public string FormatElapsed() => FormatDuration(ElapsedSeconds);
        public string FormatCapped()  => FormatDuration(CappedSeconds);
        public string FormatMax()     => FormatDuration(MaxSeconds);

        private static string FormatDuration(float seconds)
        {
            var ts = TimeSpan.FromSeconds(seconds);
            if (ts.TotalHours >= 1)
                return $"{(int)ts.TotalHours}h {ts.Minutes}m";
            if (ts.TotalMinutes >= 1)
                return $"{ts.Minutes}m {ts.Seconds}s";
            return $"{ts.Seconds}s";
        }
    }
}
