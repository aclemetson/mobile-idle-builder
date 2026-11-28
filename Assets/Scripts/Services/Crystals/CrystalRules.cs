using System;
using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Crystals on UGS Economy (docs/agents/tasks/feature-economy-crystals.md): rules and models shared by the
    /// client and the Cloud Code module (compiled into both, like PveRules). The server holds the balance;
    /// SaveData.paidCurrency is only the display cache while <c>economy.enabled</c> is on.
    /// </summary>
    public static class CrystalRules
    {
        /// <summary>The Economy currency id (dashboard: Economy > Currencies).</summary>
        public const string CurrencyId = "CRYSTALS";

        /// <summary>Protected Cloud Save player item: the client may read it, only the server writes it.</summary>
        public const string LedgerKey = "crystal_ledger";

        /// <summary>
        /// Most crystals the one-time migration carries over from a save: ten of the largest pack (20,000◆). Real
        /// balances are far below; an edited save can't mint more than this.
        /// </summary>
        public const long MigrationCap = 200_000;

        /// <summary>What the one-time migration credits for a save balance of <paramref name="localBalance"/>.</summary>
        public static long MigrationAmount(long localBalance) =>
            localBalance <= 0 ? 0 : Math.Min(localBalance, MigrationCap);

        /// <summary>
        /// Longest research remainder a skip is priced for (30 days). The client reports the remainder; the server
        /// can't see the timer, so a lower report only makes the player's own skip cheaper (accepted, see the spec).
        /// </summary>
        public const double MaxSkipSeconds = 30 * 24 * 3600;

        /// <summary>
        /// The crystal price of a spend, from the same tables the shop shows (PremiumShopCalculator is compiled into
        /// the module too). -1 = unknown sku or tier.
        /// </summary>
        public static long Price(string sku, int tier, double remainingSeconds = 0)
        {
            switch (sku)
            {
                case CrystalSku.SpeedUp:
                    return InRange(tier, PremiumShopCalculator.SpeedUpTiers.Length) ? PremiumShopCalculator.SpeedUpTiers[tier].CrystalCost : -1;
                case CrystalSku.Entropy:
                    return InRange(tier, PremiumShopCalculator.EntropyTiers.Length) ? PremiumShopCalculator.EntropyTiers[tier].CrystalCost : -1;
                case CrystalSku.PrestigeCurrency:
                    return InRange(tier, PremiumShopCalculator.PrestigeCurrencyTiers.Length) ? PremiumShopCalculator.PrestigeCurrencyTiers[tier].CrystalCost : -1;
                case CrystalSku.TimeWarp:
                    return InRange(tier, PremiumShopCalculator.TimeWarpTiers.Length) ? PremiumShopCalculator.TimeWarpTiers[tier].CrystalCost : -1;
                case CrystalSku.ResearchSkip:
                    if (double.IsNaN(remainingSeconds) || remainingSeconds <= 0) return -1;
                    return PremiumShopCalculator.CalcResearchSkipCost(Math.Min(remainingSeconds, MaxSkipSeconds));
                default:
                    return -1;
            }
        }

        static bool InRange(int i, int length) => i >= 0 && i < length;
    }

    /// <summary>What a crystal spend buys (CrystalSpend's <c>sku</c>).</summary>
    public static class CrystalSku
    {
        public const string SpeedUp          = "speedup";
        public const string Entropy          = "entropy";
        public const string PrestigeCurrency = "prestige_currency";
        public const string TimeWarp         = "time_warp";
        public const string ResearchSkip     = "research_skip";
    }

    /// <summary>CrystalSpend response: the balance after the charge (or the current one when refused).</summary>
    [Serializable]
    public class CrystalSpendResponse
    {
        public string error;            // null/"" = charged
        public long balance;
        public long price;
    }

    /// <summary>The server's per-player crystal record (Cloud Save protected item <see cref="CrystalRules.LedgerKey"/>).</summary>
    [Serializable]
    public class CrystalLedger
    {
        public bool migrated;           // the save balance was carried over (once per player)
        public long migratedAmount;
        public string migratedUtc;
    }

    /// <summary>CrystalWallet response: the server balance after any migration.</summary>
    [Serializable]
    public class CrystalWalletResponse
    {
        public string error;            // null/"" = ok; CrystalErrors or "network:..." / PveErrors.Suspended from the client
        public long balance;
        public bool migrated;
        public long migratedAmount;     // credited by THIS call (0 unless it ran the migration)
    }

    public static class CrystalErrors
    {
        public const string EconomyConfig = "economy_config";   // the CRYSTALS currency is not set up in this environment
        public const string BadSku        = "bad_sku";          // unknown spend or tier
        public const string Insufficient  = "insufficient";     // the server balance is below the price
    }
}
