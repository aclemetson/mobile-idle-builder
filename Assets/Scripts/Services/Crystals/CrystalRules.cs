using System;
using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Server-held Crystals (docs/agents/tasks/feature-economy-crystals.md): rules and models shared by the client and
    /// the Cloud Code module (compiled into both, like PveRules). The balance lives in the protected Cloud Save item
    /// <see cref="LedgerKey"/> (UGS Economy closed to new projects in 2026); SaveData.paidCurrency is only the display
    /// cache while <c>economy.enabled</c> is on.
    /// </summary>
    public static class CrystalRules
    {
        /// <summary>Protected Cloud Save player item holding the balance and its records: the client may read it, only
        /// the server writes it.</summary>
        public const string LedgerKey = "crystal_ledger";

        /// <summary>Custom item (made by hand in the dashboard) with the receipt-check settings: <see cref="CrystalSettings"/>.</summary>
        public const string SettingsId  = "crystal_settings";
        public const string SettingsKey = "settings";

        /// <summary>Private custom item with one key per redeemed store order, project-wide (<see cref="OrderKey"/>).</summary>
        public const string OrdersId = "crystal_orders";

        /// <summary>The receipt store name of a simulated pack purchase (iap.mode, dev and QA builds).</summary>
        public const string SimulatedStoreName = "Simulated";

        /// <summary>
        /// Whether the server pays simulated packs in this UGS environment. A list of test environments, not "anything
        /// but production": a simulated purchase has no receipt to check, so an unknown environment must refuse it.
        /// </summary>
        public static bool AllowsSimulated(string environmentName) =>
            environmentName == "development" || environmentName == "qa";

        /// <summary>Spends <paramref name="price"/> from the ledger balance; false (nothing changed) when it's short.</summary>
        public static bool TrySpend(CrystalLedger ledger, long price)
        {
            if (ledger == null || price <= 0 || ledger.balance < price) return false;
            ledger.balance -= price;
            return true;
        }

        /// <summary>A Cloud Save key for a store order: prefix + 40 hex of SHA-256(id), within the 50-char key limit.</summary>
        public static string OrderKey(string prefix, string orderId)
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            var hash = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(orderId ?? ""));
            var sb = new System.Text.StringBuilder(prefix + "_", 44);
            for (int i = 0; i < 20; i++) sb.Append(hash[i].ToString("x2"));
            return sb.ToString();
        }

        /// <summary>Records an order in the player's ledger; false when it was already paid there.</summary>
        public static bool RecordOrder(CrystalLedger ledger, string orderKey)
        {
            ledger.orders ??= new List<string>();
            if (ledger.orders.Contains(orderKey)) return false;
            ledger.orders.Add(orderKey);
            return true;
        }

        /// <summary>
        /// Most crystals the one-time migration carries over from a save: ten of the largest pack (20,000◆). Real
        /// balances are far below; an edited save can't mint more than this.
        /// </summary>
        public const long MigrationCap = 200_000;

        /// <summary>
        /// The ledger after a tester wipe: no balance or claims, still marked migrated so an old save's balance is not
        /// carried over again, and paid store orders kept so none pays twice. Null (nothing to write) when there is none.
        /// </summary>
        public static CrystalLedger Emptied(CrystalLedger ledger, string nowUtc) =>
            ledger == null ? null : new CrystalLedger { migrated = true, migratedUtc = nowUtc, orders = ledger.orders };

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

        // ── Grants (phase 3) ─────────────────────────────────────────────────

        /// <summary>Fixed-amount grants: crystals per grant and grants per UTC day. Mirrors the client constants
        /// (CyclotronProgress.BonusCrystals, AdRewardCalculator's Crystal Drop and Entropy Surge); a test keeps them equal.</summary>
        public const long CyclotronAmount = 5;
        public const int  CyclotronDailyCap = 6;
        public const long AdDropAmount = 25;
        public const int  AdDropDailyCap = 1;
        public const long AdSurgeAmount = 10;
        public const int  AdSurgeDailyCap = 24;

        // ── Purchases (phase 4) ──────────────────────────────────────────────

        /// <summary>Crystals a crystal pack store product grants; 0 for a product that isn't a crystal pack.</summary>
        public static long PackAmount(string productId)
        {
            foreach (var t in PremiumShopCalculator.CrystalPackTiers)
                if (t.ProductId == productId) return t.CrystalAmount;
            return 0;
        }

        /// <summary>Ledger claims older than this many days are dropped (one-time "once" claims are kept).</summary>
        public const int ClaimRetentionDays = 40;

        public static string Day(DateTime utc) => utc.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>
        /// The period an achievement's reward belongs to, in server time: Daily = the UTC day, Weekly = the ISO week
        /// (Monday start, as AchievementService resets), Monthly = the UTC month, anything else (Progression) = once.
        /// </summary>
        public static string PeriodKey(string category, DateTime utc)
        {
            switch ((category ?? "").ToLowerInvariant())
            {
                case "daily":   return "d:" + Day(utc);
                case "weekly":
                    int back = ((int)utc.DayOfWeek + 6) % 7;   // days since Monday
                    return "w:" + Day(utc.Date.AddDays(-back));
                case "monthly": return "m:" + utc.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);
                default:        return "once";
            }
        }

        /// <summary>The fixed amount and daily cap of a capped source; false for other sources.</summary>
        public static bool CappedSource(string source, out long amount, out int dailyCap)
        {
            switch (source)
            {
                case CrystalSource.Cyclotron: amount = CyclotronAmount; dailyCap = CyclotronDailyCap; return true;
                case CrystalSource.AdDrop:    amount = AdDropAmount;    dailyCap = AdDropDailyCap;    return true;
                case CrystalSource.AdSurge:   amount = AdSurgeAmount;   dailyCap = AdSurgeDailyCap;   return true;
                default: amount = 0; dailyCap = 0; return false;
            }
        }

        /// <summary>Drops day-stamped claims older than <see cref="ClaimRetentionDays"/>; "once" claims (no day) stay.</summary>
        public static void PruneClaims(CrystalLedger ledger, DateTime utc)
        {
            if (ledger?.claims == null) return;
            string cutoff = Day(utc.AddDays(-ClaimRetentionDays));
            ledger.claims.RemoveAll(c => c == null || (!string.IsNullOrEmpty(c.day) && string.CompareOrdinal(c.day, cutoff) < 0));
        }

        /// <summary>
        /// Decides a grant against the ledger and records it there (the caller writes the ledger, then credits the
        /// amount). <paramref name="achievementReward"/>/<paramref name="achievementCategory"/> come from the server's
        /// achievement table; <paramref name="loginRewards"/> is the 28-day calendar's crystals; <paramref name="clientLoginIndex"/>
        /// seeds the server's calendar position on its first login grant. Returns the amount (0 = nothing to pay) and an
        /// error code for a request that can never be paid.
        /// </summary>
        public static long DecideGrant(CrystalLedger ledger, string source, string id, DateTime utc,
            long achievementReward, string achievementCategory, IReadOnlyList<long> loginRewards, int clientLoginIndex,
            out bool duplicate, out string error)
        {
            duplicate = false; error = null;
            ledger.claims ??= new List<CrystalClaim>();
            string day = Day(utc);
            switch (source)
            {
                case CrystalSource.Achievement:
                {
                    if (string.IsNullOrEmpty(id) || achievementReward <= 0) { error = CrystalErrors.BadGrant; return 0; }
                    string period = PeriodKey(achievementCategory, utc);
                    string key = $"a:{id}:{period}";
                    if (ledger.claims.Exists(c => c.key == key)) { duplicate = true; return 0; }
                    ledger.claims.Add(new CrystalClaim { key = key, day = period == "once" ? "" : day, count = 1 });
                    return achievementReward;
                }
                case CrystalSource.Login:
                {
                    if (loginRewards == null || loginRewards.Count == 0) { error = CrystalErrors.BadGrant; return 0; }
                    if (ledger.lastLoginDay == day) { duplicate = true; return 0; }
                    if (ledger.loginIndex < 0) ledger.loginIndex = Math.Max(0, clientLoginIndex) % loginRewards.Count;
                    long amount = loginRewards[ledger.loginIndex % loginRewards.Count];
                    ledger.loginIndex = (ledger.loginIndex + 1) % loginRewards.Count;
                    ledger.lastLoginDay = day;
                    return Math.Max(0, amount);
                }
                default:
                {
                    if (!CappedSource(source, out long amount, out int cap)) { error = CrystalErrors.BadGrant; return 0; }
                    string key = $"{source}:{day}";
                    var claim = ledger.claims.Find(c => c.key == key);
                    if (claim == null) { claim = new CrystalClaim { key = key, day = day }; ledger.claims.Add(claim); }
                    if (claim.count >= cap) { duplicate = true; return 0; }
                    claim.count++;
                    return amount;
                }
            }
        }
    }

    /// <summary>Where a crystal grant comes from (CrystalGrant's <c>source</c>).</summary>
    public static class CrystalSource
    {
        public const string Achievement = "achievement";   // id = achievement id
        public const string Login       = "login";         // 28-day calendar
        public const string Cyclotron   = "cyclotron";     // Cyclotron Kick bonus
        public const string AdDrop      = "ad_drop";       // Crystal Drop rewarded ad
        public const string AdSurge     = "ad_surge";      // Entropy Surge ad's crystal roll
        // Season track tier (id = "<season>:<tier>"). Version 1 pays on the client; with economy.enabled the server
        // refuses this source until phase 2 adds season_claim, so seasons stay in environments with economy off.
        public const string Season      = "season";
    }

    /// <summary>A one-per-period grant or a per-day counter in the ledger.</summary>
    [Serializable]
    public class CrystalClaim
    {
        public string key;
        public string day;      // UTC day it was recorded; "" = keep forever (one-time achievements)
        public int count;
    }

    /// <summary>CrystalGrant response.</summary>
    [Serializable]
    public class CrystalGrantResponse
    {
        public string error;
        public long balance;
        public long amount;     // credited by this call
        public bool duplicate;  // already paid this period / cap reached: nothing credited, and that's final
    }

    /// <summary>CrystalRedeem outcomes (<see cref="CrystalRules.RedeemOutcome"/>).</summary>
    public static class CrystalRedeemOutcome
    {
        public const string Paid      = "paid";
        public const string Duplicate = "duplicate";
        public const string Invalid   = "invalid";
        public const string Retry     = "retry";
    }

    /// <summary>CrystalRedeem response.</summary>
    [Serializable]
    public class CrystalRedeemResponse
    {
        public string error;
        public string outcome;      // CrystalRedeemOutcome; empty with an error = retry
        public string status;       // what the receipt check found, for the log
        public long balance;
    }

    /// <summary>A grant made while the server couldn't be reached (or not yet sent), kept in the save until it is.</summary>
    [Serializable]
    public class PendingCrystalGrant
    {
        public string source;
        public string id;
        public long amount;      // what the cache already shows for it
        public int loginIndex = -1;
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
        public long balance;            // THE crystal balance (server-held); edit it here to grant or refund (support runbook)
        public int loginIndex = -1;     // next 28-day calendar position the server pays; -1 = not seeded yet
        public string lastLoginDay;     // UTC day of the last paid login reward
        public List<CrystalClaim> claims = new List<CrystalClaim>();
        public List<string> orders = new List<string>();   // store orders paid to this player (OrderKey)
    }

    /// <summary>Receipt-check settings (custom item crystal_settings / settings, made by hand per environment).</summary>
    [Serializable]
    public class CrystalSettings
    {
        public string googlePlayPublicKey;   // Play Console > Monetize > Monetization setup > Licensing (base64)
        public string packageName;           // com.clemtek.mobileidlebuilder; blank = not checked
    }

    /// <summary>A redeemed store order (crystal_orders / OrderKey), project-wide.</summary>
    [Serializable]
    public class CrystalOrder
    {
        public string playerId;
        public string productId;
        public string store;
        public string utc;
        public int localCost;
        public string localCurrency;
        public bool paid;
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
        public const string NotConfigured = "not_configured";   // crystal_settings is missing its receipt key here
        public const string BadSku        = "bad_sku";          // unknown spend or tier
        public const string Insufficient  = "insufficient";     // the server balance is below the price
        public const string BadGrant      = "bad_grant";        // unknown source / achievement, or nothing to pay for it
    }
}
