using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Client side of server-held Crystals (docs/agents/tasks/feature-economy-crystals.md; the balance is the Cloud Save
    /// crystal_ledger, UGS Economy having closed to new projects). While
    /// <c>economy.enabled</c> is on, the server holds the balance and <see cref="SaveData.paidCurrency"/> is only the
    /// cached copy the HUD shows (and shows offline). Off: nothing here runs and the save is the balance, as shipped.
    ///
    /// Phase 1 (this): read the balance, running the one-time migration of the save's balance on the first call.
    /// Spends and grants move here in phases 2-4.
    /// </summary>
    public static class CrystalWallet
    {
        public static bool Enabled => EnabledOverrideForTests ?? FeatureFlags.EconomyEnabled;

        /// <summary>Test seam: forces <see cref="Enabled"/> without Remote Config.</summary>
        internal static bool? EnabledOverrideForTests;

        /// <summary>The server balance has been read this session (spends need it, phase 2).</summary>
        public static bool HasServerBalance { get; private set; }

        /// <summary>Raised after the cached balance changed to the server's value.</summary>
        public static event Action BalanceChanged;

        static Task<bool> s_refresh;

        /// <summary>
        /// Reads the server balance into the save cache. The first call for a player also carries the save's balance
        /// over to the server once (capped). Concurrent callers share one request. False when off, offline,
        /// suspended or on error (the cache keeps its last value).
        /// </summary>
        public static Task<bool> RefreshAsync()
        {
            if (!Enabled) return Task.FromResult(false);
            if (s_refresh != null && !s_refresh.IsCompleted) return s_refresh;
            return s_refresh = RefreshCore();
        }

        static async Task<bool> RefreshCore()
        {
            var sm = SaveManager.Instance;
            // The first call migrates the save's balance, so wait until the "which save?" choice has settled
            // which save this is.
            while (sm != null && sm.AwaitingSaveChoice) await Task.Delay(500);
            var save = CurrentSave();
            if (save == null) return false;
            // Earned-while-offline grants first, so the balance read includes them. Not before the first read: that
            // one runs the migration, and the cache must not take a server balance that doesn't hold the save's yet.
            if (HasServerBalance) await FlushGrantsAsync();
            // The migration carries the save's own balance: never the optimistic amounts still waiting to be sent.
            var r = await CrystalApi.Wallet(save.paidCurrency - PendingSum(save));
            if (!string.IsNullOrEmpty(r.error))
            {
                GameLogger.Warning($"[Crystals] Wallet refresh failed: {r.error}");
                return false;
            }
            if (r.migratedAmount > 0)
                GameLogger.Info($"[Crystals] Moved {r.migratedAmount}◆ from the save to the server (one time).");
            ApplyServerBalance(CurrentSave() ?? save, r.balance);
            HasServerBalance = true;
            if (PendingSum(save) > 0) await FlushGrantsAsync();
            return true;
        }

        /// <summary>
        /// Writes the server's balance into the save cache (saved with the next autosave), plus the grants still
        /// waiting to reach the server: the player already saw those crystals arrive.
        /// </summary>
        internal static void ApplyServerBalance(SaveData save, long balance)
        {
            if (save == null) return;
            long shown = balance + PendingSum(save);
            if (save.paidCurrency != shown)
            {
                GameLogger.Info($"[Crystals] Balance {save.paidCurrency}◆ -> {shown}◆ (server {balance}◆).");
                save.paidCurrency = shown;
            }
            try { BalanceChanged?.Invoke(); }
            catch (Exception e) { GameLogger.Error($"[Crystals] A BalanceChanged handler failed: {e}"); }
        }

        // ── Spends (phase 2) ─────────────────────────────────────────────────

        /// <summary>A charge is in flight; the shop disables its buttons meanwhile.</summary>
        public static bool Busy { get; private set; }

        /// <summary>Short player-facing messages (offline, refused, ...) the HUD shows as a toast.</summary>
        public static event Action<string> Notice;

        /// <summary>Online, not suspended, and the server balance is known: a spend can be charged now.</summary>
        public static bool CanSpend =>
            Enabled && HasServerBalance && !AccountSuspension.IsSuspended && IsOnlineCheck();

        /// <summary>Test seam for the network check (Application.internetReachability in the game).</summary>
        internal static Func<bool> IsOnlineCheck = () =>
            UnityEngine.Application.internetReachability != UnityEngine.NetworkReachability.NotReachable;

        public static string OfflineText   => Loc.Ui("Connect to the internet to spend crystals.");
        public static string SuspendedText => Loc.Ui("Your account is suspended, so crystals can't be spent.");

        /// <summary>Why a spend can't start right now (toast), and a balance refresh so the next try can.</summary>
        public static void ReportCannotSpend()
        {
            RaiseNotice(AccountSuspension.IsSuspended ? SuspendedText : OfflineText);
            if (!AccountSuspension.IsSuspended) _ = RefreshAsync();
        }

        /// <summary>
        /// Charges the server for <paramref name="sku"/>, then runs <paramref name="applyLocal"/> with the charged
        /// price. Before it runs, the cached balance is set to the server's new balance PLUS the price, so the existing
        /// local purchase code can deduct the price as it always has and end at the server's balance. Returns whether
        /// the purchase went through; failures are reported through <see cref="Notice"/>.
        /// </summary>
        public static async Task<bool> ChargeThenApply(string sku, int tier, double remainingSeconds, Func<long, bool> applyLocal)
        {
            if (Busy) return false;
            Busy = true;
            try
            {
                var r = await CrystalApi.Spend(sku, tier, remainingSeconds);
                var save = CurrentSave();
                if (!string.IsNullOrEmpty(r.error))
                {
                    if (r.error == CrystalErrors.Insufficient && save != null) ApplyServerBalance(save, r.balance);
                    RaiseNotice(SpendErrorText(r.error));
                    GameLogger.Warning($"[Crystals] Spend {sku}#{tier} refused: {r.error}");
                    return false;
                }
                if (save == null) return false;
                save.paidCurrency = r.balance + PendingSum(save) + r.price;
                bool applied;
                try { applied = applyLocal(r.price); }
                catch (Exception e) { GameLogger.Error($"[Crystals] Applying {sku} failed after the charge: {e}"); applied = false; }
                if (!applied)
                    GameLogger.Error($"[Crystals] {sku}#{tier} was charged {r.price}◆ but could not be applied (state changed). " +
                                     "Refund it in Player Management > State > crystal_ledger.balance if the player reports it.");
                ApplyServerBalance(save, r.balance);
                GameLogger.Info($"[Crystals] Spent {r.price}◆ on {sku}#{tier}; balance {r.balance}◆.");
                return applied;
            }
            finally
            {
                Busy = false;
            }
        }

        internal static string SpendErrorText(string error)
        {
            if (string.IsNullOrEmpty(error)) return null;
            if (error == PveErrors.Suspended) return SuspendedText;
            if (error.StartsWith("network:")) return OfflineText;
            return error switch
            {
                CrystalErrors.Insufficient  => Loc.Ui("Not enough crystals."),
                CrystalErrors.NotConfigured => Loc.Ui("Crystal purchases are unavailable right now."),
                _                           => Loc.Ui("That purchase didn't go through. Try again."),
            };
        }

        internal static void RaiseNotice(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            try { Notice?.Invoke(message); }
            catch (Exception e) { GameLogger.Error($"[Crystals] A Notice handler failed: {e}"); }
        }

        // ── Purchases (phase 4) ──────────────────────────────────────────────

        /// <summary>
        /// Redeems a crystal pack store purchase on the server (Cloud Code checks the receipt and grants the pack).
        /// Returns a CrystalRedeemOutcome: Paid / Duplicate (the player has the crystals: confirm the purchase),
        /// Invalid (confirm it, no crystals), Retry (leave it pending; the store delivers it again).
        /// </summary>
        public static async Task<string> RedeemAsync(string productId, string unityReceipt, decimal localPrice, string currency)
        {
            if (!Enabled) return CrystalRedeemOutcome.Retry;
            var receipt = CrystalReceipt.Parse(unityReceipt);
            if (!receipt.Redeemable)
            {
                GameLogger.Warning($"[Crystals] {productId}: receipt from store '{receipt.Store}' can't be checked on the " +
                                   "server (the Editor's fake store?); confirming it without crystals.");
                return CrystalRedeemOutcome.Invalid;
            }
            // The first balance read runs the migration; a pack credited before it would be counted twice.
            if (!HasServerBalance && !await RefreshAsync()) return CrystalRedeemOutcome.Retry;

            int localCost = (int)Math.Round(localPrice * 100m);   // minor units (cents), kept on the server's order record
            var r = await CrystalApi.Redeem(receipt, productId, localCost, currency ?? "");
            if (!string.IsNullOrEmpty(r.error) || string.IsNullOrEmpty(r.outcome))
            {
                GameLogger.Warning($"[Crystals] Redeeming {productId} failed ({r.error}); it stays pending and is retried.");
                return CrystalRedeemOutcome.Retry;
            }
            GameLogger.Info($"[Crystals] Redeemed {productId}: {r.outcome} ({r.status}), balance {r.balance}◆.");
            if (r.outcome == CrystalRedeemOutcome.Paid || r.outcome == CrystalRedeemOutcome.Duplicate)
            {
                var save = CurrentSave();
                long before = save?.paidCurrency ?? 0;
                ApplyServerBalance(save, r.balance);
                if (save != null && r.outcome == CrystalRedeemOutcome.Paid)
                    TelemetryService.Instance?.RecordCrystals(save.paidCurrency - before, "iap", productId, save.paidCurrency);
            }
            return r.outcome;
        }

        // ── Grants (phase 3) ─────────────────────────────────────────────────

        /// <summary>
        /// Adds earned crystals. Off: straight into the save, as before. On: shown at once (added to the cache) and
        /// queued in the save for the server (CrystalGrant), which checks and pays it; sent now if online, else on
        /// the next refresh. A grant the server refuses (already paid this period, daily cap) leaves the queue and the
        /// cache falls back to the server balance.
        /// </summary>
        public static void Credit(SaveData save, string source, string id, long amount, int loginIndex = -1)
        {
            if (save == null || amount <= 0) return;
            save.paidCurrency += amount;
            TelemetryService.Instance?.RecordCrystals(amount, source, id, save.paidCurrency);
            if (!Enabled) return;
            save.pendingCrystalGrants ??= new List<PendingCrystalGrant>();
            save.pendingCrystalGrants.Add(new PendingCrystalGrant { source = source, id = id ?? "", amount = amount, loginIndex = loginIndex });
            _ = FlushGrantsAsync();
        }

        static Task s_flush;

        /// <summary>Sends the queued grants, oldest first; stops at the first one that couldn't reach the server.</summary>
        public static Task FlushGrantsAsync()
        {
            if (s_flush != null && !s_flush.IsCompleted) return s_flush;
            return s_flush = FlushCore();
        }

        static async Task FlushCore()
        {
            var save = CurrentSave();
            if (!HasServerBalance) return;   // the first refresh (the migration) sends them afterwards
            while (Enabled && save?.pendingCrystalGrants != null && save.pendingCrystalGrants.Count > 0)
            {
                var g = save.pendingCrystalGrants[0];
                var r = await CrystalApi.Grant(g.source, g.id, g.loginIndex);
                if (IsTransient(r.error)) return;   // offline / suspended / config: keep it for later
                save.pendingCrystalGrants.Remove(g);
                if (!string.IsNullOrEmpty(r.error) || r.duplicate)
                    GameLogger.Warning($"[Crystals] Grant {g.source}:{g.id} ({g.amount}◆) not paid: {(r.duplicate ? "already paid / cap" : r.error)}.");
                else
                    GameLogger.Info($"[Crystals] Grant {g.source}:{g.id} paid {r.amount}◆.");
                ApplyServerBalance(save, r.balance);
            }
        }

        /// <summary>An error that says nothing about the grant itself, so it stays queued.</summary>
        internal static bool IsTransient(string error) =>
            !string.IsNullOrEmpty(error) &&
            (error.StartsWith("network:") || error == PveErrors.Suspended || error == CrystalErrors.NotConfigured);

        internal static long PendingSum(SaveData save)
        {
            long sum = 0;
            if (save?.pendingCrystalGrants != null)
                foreach (var g in save.pendingCrystalGrants) if (g != null) sum += g.amount;
            return sum;
        }

        static SaveData CurrentSave() => SaveOverrideForTests ?? SaveManager.Instance?.Current;

        /// <summary>Test seam: the save to read and cache into, instead of SaveManager's.</summary>
        internal static SaveData SaveOverrideForTests;

        /// <summary>The player signed out: the next player's balance has to be read before anything is spent or granted.</summary>
        public static void ResetForNewAccount() => HasServerBalance = false;

        /// <summary>Test seam.</summary>
        internal static void ResetForTests()
        {
            HasServerBalance = false; s_refresh = null; EnabledOverrideForTests = null; SaveOverrideForTests = null;
            Busy = false; IsOnlineCheck = () => true; s_flush = null;
        }
    }

    /// <summary>Crystal functions in the Cloud Code module (CloudCode/PveModule/PveModule/Crystals.cs).</summary>
    public static class CrystalApi
    {
        public static Task<CrystalWalletResponse> Wallet(long localBalance) =>
            PveApi.Send<CrystalWalletResponse>("CrystalWallet",
                new Dictionary<string, object> { { "localBalance", localBalance } });

        public static Task<CrystalRedeemResponse> Redeem(CrystalReceipt receipt, string productId, int localCost, string currency) =>
            PveApi.Send<CrystalRedeemResponse>("CrystalRedeem", new Dictionary<string, object>
            {
                { "store", receipt.Store }, { "productId", productId },
                { "purchaseData", receipt.PurchaseData ?? "" }, { "signature", receipt.Signature ?? "" },
                { "receipt", receipt.AppleReceipt ?? "" }, { "transactionId", receipt.TransactionId ?? "" },
                { "localCost", localCost }, { "localCurrency", currency ?? "" },
            });

        public static Task<CrystalGrantResponse> Grant(string source, string id, int loginIndex) =>
            PveApi.Send<CrystalGrantResponse>("CrystalGrant", new Dictionary<string, object>
                { { "source", source }, { "id", id ?? "" }, { "loginIndex", loginIndex } });

        public static Task<CrystalSpendResponse> Spend(string sku, int tier, double remainingSeconds) =>
            PveApi.Send<CrystalSpendResponse>("CrystalSpend", new Dictionary<string, object>
                { { "sku", sku }, { "tier", tier }, { "remainingSeconds", remainingSeconds } });
    }
}
