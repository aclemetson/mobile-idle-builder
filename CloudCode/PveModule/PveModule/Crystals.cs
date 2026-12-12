using System;
using System.Threading.Tasks;
using Unity.Services.CloudCode.Apis;
using Microsoft.Extensions.Logging;
using Unity.Services.CloudCode.Core;

namespace MobileIdleBuilder.PveModule
{
    /// <summary>
    /// Server-held Crystals (docs/agents/tasks/feature-economy-crystals.md). UGS Economy closed to new projects
    /// (2026-09-08), so the balance lives in the protected Cloud Save player item <c>crystal_ledger</c>, which
    /// players can read but only this module writes. Every change is one read-modify-write under the item's write
    /// lock (PveStore.WithRetry), so concurrent calls can't double-spend or double-pay: the migration, a spend and a
    /// grant each land in a single write together with their ledger record. Rules are shared with the client
    /// (CrystalRules.cs). Lives in PveModule so it shares the deploy and the tournament Claim can pay crystals.
    /// </summary>
    public class Crystals
    {
        readonly IGameApiClient _api;
        readonly ILogger<Crystals> _log;

        /// <summary>Cloud Code injects both: the game API client and a UGS logger (CallLog, one line per call).</summary>
        public Crystals(IGameApiClient api, ILogger<Crystals> log)
        {
            _api = api;
            _log = log;
        }

        string Done<T>(IExecutionContext ctx, T response, [System.Runtime.CompilerServices.CallerMemberName] string function = "") =>
            CallLog.Done(_log, ctx, response, function);

        /// <summary>
        /// The caller's balance. The first call for a player also carries over the save's balance once
        /// (<paramref name="localBalance"/>, capped by CrystalRules.MigrationCap), in the same write that marks the
        /// ledger migrated, so a second device or a retry never credits it again.
        /// </summary>
        [CloudCodeFunction("CrystalWallet")]
        public async Task<string> CrystalWallet(IExecutionContext ctx, long localBalance = 0)
        {
            var store = new PveStore(_api, ctx);
            long credited = 0;
            var ledger = await PveStore.WithRetry(
                () => store.GetLedger(ctx.PlayerId),
                l =>
                {
                    credited = 0;
                    l ??= new CrystalLedger();
                    if (l.migrated) return null;   // nothing to write
                    credited = CrystalRules.MigrationAmount(localBalance);
                    l.migrated = true;
                    l.migratedAmount = credited;
                    l.migratedUtc = PveRules.Iso(DateTime.UtcNow);
                    l.balance += credited;
                    return l;
                },
                (l, lk) => store.SetLedger(ctx.PlayerId, l, lk));
            return Done(ctx, new CrystalWalletResponse
            {
                balance = ledger?.balance ?? 0, migrated = ledger?.migrated ?? false, migratedAmount = credited,
            });
        }

        /// <summary>
        /// Pays an earned grant the server can check (CrystalRules.DecideGrant): an achievement once per its period
        /// (amount from achievements.json), the login calendar once per UTC day (the server's own calendar position,
        /// seeded once from <paramref name="loginIndex"/>), and the Cyclotron / ad crystals up to a daily cap. The
        /// record and the credit are one write, so a retry is a duplicate rather than a second payment.
        /// </summary>
        [CloudCodeFunction("CrystalGrant")]
        public async Task<string> CrystalGrant(IExecutionContext ctx, string source, string id = "", int loginIndex = -1)
        {
            var tables = CrystalGrantTables.Embedded;
            long reward = 0;
            string category = null;
            if (source == CrystalSource.Achievement && !string.IsNullOrEmpty(id) && tables.Achievements.TryGetValue(id, out var a))
            {
                reward = a.Reward;
                category = a.Category;
            }

            var store = new PveStore(_api, ctx);
            var now = DateTime.UtcNow;
            long amount = 0;
            bool duplicate = false;
            string error = null;
            var ledger = await PveStore.WithRetry(
                () => store.GetLedger(ctx.PlayerId),
                l =>
                {
                    l ??= new CrystalLedger();
                    amount = CrystalRules.DecideGrant(l, source, id, now, reward, category, tables.LoginRewards, loginIndex,
                                                      out duplicate, out error);
                    if (amount <= 0) return null;   // nothing to pay: write nothing
                    l.balance += amount;
                    CrystalRules.PruneClaims(l, now);
                    return l;
                },
                (l, lk) => store.SetLedger(ctx.PlayerId, l, lk));

            long balance = ledger?.balance ?? 0;
            if (!string.IsNullOrEmpty(error)) return Done(ctx, new CrystalGrantResponse { error = error, balance = balance });
            if (amount <= 0) return Done(ctx, new CrystalGrantResponse { duplicate = duplicate, balance = balance });
            return Done(ctx, new CrystalGrantResponse { balance = balance, amount = amount });
        }

        /// <summary>
        /// Charges the caller for a shop purchase or research skip, priced by the server (CrystalRules.Price). The
        /// client applies the effect only after this succeeds. Refused (nothing charged) when the price is unknown or
        /// the balance is short.
        /// </summary>
        [CloudCodeFunction("CrystalSpend")]
        public async Task<string> CrystalSpend(IExecutionContext ctx, string sku, int tier = 0, double remainingSeconds = 0)
        {
            long price = CrystalRules.Price(sku, tier, remainingSeconds);
            if (price <= 0) return Done(ctx, new CrystalSpendResponse { error = CrystalErrors.BadSku });

            var store = new PveStore(_api, ctx);
            bool charged = false;
            long seen = 0;
            await PveStore.WithRetry(
                () => store.GetLedger(ctx.PlayerId),
                l =>
                {
                    l ??= new CrystalLedger();
                    seen = l.balance;
                    charged = CrystalRules.TrySpend(l, price);
                    return charged ? l : null;
                },
                (l, lk) => store.SetLedger(ctx.PlayerId, l, lk));
            return Done(ctx, charged
                ? new CrystalSpendResponse { balance = seen - price, price = price }
                : new CrystalSpendResponse { error = CrystalErrors.Insufficient, balance = seen, price = price });
        }

        /// <summary>
        /// Redeems a crystal pack store purchase. Google Play: the receipt's signature is checked against the app's
        /// license key (crystal_settings.googlePlayPublicKey), and the package, product and state must match. App
        /// Store: not verified yet (accepted risk until App Store Server API checks are added); the transaction id
        /// still prevents a second redemption. Each order is recorded once project-wide (a private custom item), so a
        /// receipt can't be redeemed twice or by another player. Any exception is reported as an error, which the
        /// client treats as "retry later": the purchase stays pending in the store and is delivered again.
        /// </summary>
        [CloudCodeFunction("CrystalRedeem")]
        public async Task<string> CrystalRedeem(IExecutionContext ctx, string store, string productId,
            string purchaseData = "", string signature = "", string receipt = "", string transactionId = "",
            int localCost = 0, string localCurrency = "")
        {
            long amount = CrystalRules.PackAmount(productId);
            if (amount <= 0) return Done(ctx, new CrystalRedeemResponse { error = CrystalErrors.BadSku });
            var cs = new PveStore(_api, ctx);

            string orderKey, status;
            if (store == "GooglePlay")
            {
                var settings = await cs.GetCustomAnyClass<CrystalSettings>(CrystalRules.SettingsId, CrystalRules.SettingsKey);
                if (string.IsNullOrEmpty(settings?.googlePlayPublicKey))
                    return Done(ctx, new CrystalRedeemResponse { error = CrystalErrors.NotConfigured });   // retry once configured
                var check = GooglePlayReceipt.Check(purchaseData, signature, settings.googlePlayPublicKey,
                                                    settings.packageName, productId, out string token);
                if (check != GooglePlayReceipt.Result.Valid)
                    return Done(ctx, new CrystalRedeemResponse { outcome = CrystalRedeemOutcome.Invalid, status = check.ToString(),
                                                           balance = (await cs.GetLedger(ctx.PlayerId)).Value?.balance ?? 0 });
                orderKey = CrystalRules.OrderKey("gp", token);
                status = "VALID";
            }
            else if (store == "AppleAppStore")
            {
                if (string.IsNullOrEmpty(transactionId)) return Done(ctx, new CrystalRedeemResponse { error = CrystalErrors.BadSku });
                orderKey = CrystalRules.OrderKey("as", transactionId);
                status = "UNVERIFIED";
            }
            else if (store == CrystalRules.SimulatedStoreName && CrystalRules.AllowsSimulated(ctx.EnvironmentName))
            {
                if (string.IsNullOrEmpty(transactionId)) return Done(ctx, new CrystalRedeemResponse { error = CrystalErrors.BadSku });
                orderKey = CrystalRules.OrderKey("sim", transactionId);   // beta test purchase (iap.mode): nothing to verify
                status = "SIMULATED";
            }
            else
            {
                return Done(ctx, new CrystalRedeemResponse { error = CrystalErrors.BadSku });
            }

            // One record per order, project-wide. Written before the credit: a crash between the two leaves an order
            // marked but unpaid for THIS player, which the next delivery of the same purchase pays (paid == false).
            var order = (await cs.GetCustom<CrystalOrder>(CrystalRules.OrdersId, orderKey)).Value;
            if (order != null && order.playerId != ctx.PlayerId)
                return Done(ctx, new CrystalRedeemResponse { outcome = CrystalRedeemOutcome.Invalid, status = "OTHER_PLAYER",
                                                       balance = (await cs.GetLedger(ctx.PlayerId)).Value?.balance ?? 0 });
            if (order != null && order.paid)
                return Done(ctx, new CrystalRedeemResponse { outcome = CrystalRedeemOutcome.Duplicate, status = "ALREADY_REDEEMED",
                                                       balance = (await cs.GetLedger(ctx.PlayerId)).Value?.balance ?? 0 });
            order ??= new CrystalOrder { playerId = ctx.PlayerId, productId = productId, store = store,
                                         utc = PveRules.Iso(DateTime.UtcNow), localCost = localCost, localCurrency = localCurrency };
            await cs.SetCustom(CrystalRules.OrdersId, orderKey, order, null);

            bool credited = false;
            var ledger = await PveStore.WithRetry(
                () => cs.GetLedger(ctx.PlayerId),
                l =>
                {
                    l ??= new CrystalLedger();
                    credited = CrystalRules.RecordOrder(l, orderKey);
                    if (!credited) return null;   // this player's ledger already paid it
                    l.balance += amount;
                    return l;
                },
                (l, lk) => cs.SetLedger(ctx.PlayerId, l, lk));

            order.paid = true;
            await cs.SetCustom(CrystalRules.OrdersId, orderKey, order, null);
            return Done(ctx, new CrystalRedeemResponse
            {
                outcome = credited ? CrystalRedeemOutcome.Paid : CrystalRedeemOutcome.Duplicate,
                status = status, balance = ledger?.balance ?? 0,
            });
        }
    }
}
