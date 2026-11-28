using System;
using System.Threading.Tasks;
using Unity.Services.CloudCode.Apis;
using Unity.Services.CloudCode.Core;
using Unity.Services.CloudCode.Shared;

namespace MobileIdleBuilder.PveModule
{
    /// <summary>
    /// Crystals on UGS Economy (docs/agents/tasks/feature-economy-crystals.md). Lives in this module so it shares the
    /// deploy and the tournament Claim can pay crystals directly. Every Economy call uses the service token: an Access
    /// Control policy denies players any Economy write, so only these functions change a balance. Rules and models are
    /// shared with the client (CrystalRules.cs).
    /// </summary>
    public class Crystals
    {
        readonly IGameApiClient _api;

        public Crystals(IGameApiClient api) => _api = api;

        static string Ser<T>(T v) => PveStore.Serialize(v);

        /// <summary>
        /// The caller's balance. The first call for a player also carries over the save's balance once
        /// (<paramref name="localBalance"/>, capped by CrystalRules.MigrationCap); the ledger records it, so a second
        /// device or a retry never credits it again.
        /// </summary>
        [CloudCodeFunction("CrystalWallet")]
        public async Task<string> CrystalWallet(IExecutionContext ctx, long localBalance = 0)
        {
            var store = new PveStore(_api, ctx);
            long? balance = await store.GetCrystals(ctx.PlayerId);
            if (balance == null) return Ser(new CrystalWalletResponse { error = CrystalErrors.EconomyConfig });

            var read = await store.GetLedger(ctx.PlayerId);
            var ledger = read.Value ?? new CrystalLedger();
            if (ledger.migrated)
                return Ser(new CrystalWalletResponse { balance = balance.Value, migrated = true });

            long amount = CrystalRules.MigrationAmount(localBalance);
            ledger.migrated = true;
            ledger.migratedAmount = amount;
            ledger.migratedUtc = PveRules.Iso(DateTime.UtcNow);
            try
            {
                // The write lock makes this the only migration: a concurrent call (second device) fails here.
                await store.SetLedger(ctx.PlayerId, ledger, read.WriteLock);
            }
            catch (Exception e) when (PveStore.IsLockConflict(e))
            {
                return Ser(new CrystalWalletResponse { balance = await store.GetCrystals(ctx.PlayerId) ?? 0, migrated = true });
            }

            if (amount > 0)
            {
                try
                {
                    balance = await store.IncrementCrystals(ctx.PlayerId, amount);
                }
                catch
                {
                    // Undo the ledger so the next call retries the migration instead of losing the crystals.
                    try { await store.SetLedger(ctx.PlayerId, new CrystalLedger(), null); } catch { /* best effort */ }
                    throw;
                }
            }
            return Ser(new CrystalWalletResponse { balance = balance.Value, migrated = true, migratedAmount = amount });
        }

        /// <summary>
        /// Pays an earned grant the server can check (CrystalRules.DecideGrant): an achievement once per its period
        /// (amount from achievements.json), the login calendar once per UTC day (the server's own calendar position,
        /// seeded once from <paramref name="loginIndex"/>), and the Cyclotron / ad crystals up to a daily cap. The ledger
        /// records the grant before Economy is credited, so a retry is a duplicate rather than a second payment.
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
            long? balance = await store.GetCrystals(ctx.PlayerId);
            if (balance == null) return Ser(new CrystalGrantResponse { error = CrystalErrors.EconomyConfig });

            var now = DateTime.UtcNow;
            long amount = 0;
            bool duplicate = false;
            string error = null, before = null;
            await PveStore.WithRetry(
                () => store.GetLedger(ctx.PlayerId),
                l =>
                {
                    l ??= new CrystalLedger();
                    before = PveStore.Serialize(l);
                    amount = CrystalRules.DecideGrant(l, source, id, now, reward, category, tables.LoginRewards, loginIndex,
                                                      out duplicate, out error);
                    if (amount <= 0) return null;   // nothing to pay: write nothing
                    CrystalRules.PruneClaims(l, now);
                    return l;
                },
                (l, lk) => store.SetLedger(ctx.PlayerId, l, lk));

            if (!string.IsNullOrEmpty(error)) return Ser(new CrystalGrantResponse { error = error, balance = balance.Value });
            if (amount <= 0) return Ser(new CrystalGrantResponse { duplicate = duplicate, balance = balance.Value });

            try
            {
                balance = await store.IncrementCrystals(ctx.PlayerId, amount);
            }
            catch
            {
                // Put the ledger back so the client's retry pays it instead of reading it as a duplicate.
                try { await store.SetLedger(ctx.PlayerId, PveStore.Deserialize<CrystalLedger>(before), null); } catch { /* best effort */ }
                throw;
            }
            return Ser(new CrystalGrantResponse { balance = balance.Value, amount = amount });
        }

        /// <summary>
        /// Redeems a crystal pack store purchase: Economy checks the receipt with the store and, when valid, grants the
        /// purchase's reward (the Real Money Purchase CRYSTALS_TIERn) itself. <paramref name="store"/> is Unity IAP's
        /// receipt Store ("GooglePlay" / "AppleAppStore"). Any exception is reported as an error, which the client
        /// treats as "retry later" so the purchase stays pending in the store and is delivered again.
        /// </summary>
        [CloudCodeFunction("CrystalRedeem")]
        public async Task<string> CrystalRedeem(IExecutionContext ctx, string store, string productId,
            string purchaseData = "", string signature = "", string receipt = "", int localCost = 0, string localCurrency = "")
        {
            string purchaseId = CrystalRules.PurchaseIdFor(productId);
            if (purchaseId == null) return Ser(new CrystalRedeemResponse { error = CrystalErrors.BadSku });

            string status;
            if (store == "GooglePlay")
            {
                var res = await _api.EconomyPurchases.RedeemGooglePlayPurchaseAsync(ctx, ctx.ServiceToken, ctx.ProjectId,
                    ctx.PlayerId, new Unity.Services.Economy.Model.PlayerPurchaseGoogleplaystoreRequest(
                        purchaseId, purchaseData ?? "", signature ?? "", localCost, localCurrency ?? ""));
                status = res.Data?.Verification?.Status.ToString();
            }
            else if (store == "AppleAppStore")
            {
                var res = await _api.EconomyPurchases.RedeemAppleAppStorePurchaseAsync(ctx, ctx.ServiceToken, ctx.ProjectId,
                    ctx.PlayerId, new Unity.Services.Economy.Model.PlayerPurchaseAppleappstoreRequest(
                        purchaseId, receipt ?? "", localCost, localCurrency ?? ""));
                status = res.Data?.Verification?.Status.ToString();
            }
            else
            {
                return Ser(new CrystalRedeemResponse { error = CrystalErrors.BadSku });
            }

            var balance = await new PveStore(_api, ctx).GetCrystals(ctx.PlayerId) ?? 0;
            return Ser(new CrystalRedeemResponse { outcome = CrystalRules.RedeemOutcome(status), status = status, balance = balance });
        }

        /// <summary>
        /// Charges the caller for a shop purchase or research skip, priced by the server (CrystalRules.Price). The
        /// client applies the effect only after this succeeds. Refused (nothing charged) when the price is unknown or
        /// the balance is short; Economy itself also refuses to go below zero.
        /// </summary>
        [CloudCodeFunction("CrystalSpend")]
        public async Task<string> CrystalSpend(IExecutionContext ctx, string sku, int tier = 0, double remainingSeconds = 0)
        {
            long price = CrystalRules.Price(sku, tier, remainingSeconds);
            if (price <= 0) return Ser(new CrystalSpendResponse { error = CrystalErrors.BadSku });

            var store = new PveStore(_api, ctx);
            long? balance = await store.GetCrystals(ctx.PlayerId);
            if (balance == null) return Ser(new CrystalSpendResponse { error = CrystalErrors.EconomyConfig });
            if (balance.Value < price)
                return Ser(new CrystalSpendResponse { error = CrystalErrors.Insufficient, balance = balance.Value, price = price });

            try
            {
                long after = await store.DecrementCrystals(ctx.PlayerId, price);
                return Ser(new CrystalSpendResponse { balance = after, price = price });
            }
            catch (ApiException e) when (e.Response != null && (int)e.Response.StatusCode >= 400 && (int)e.Response.StatusCode < 500
                                         && !PveStore.IsNotFound(e))
            {
                // Lost a race with another spend: Economy refused to go negative.
                return Ser(new CrystalSpendResponse { error = CrystalErrors.Insufficient,
                    balance = await store.GetCrystals(ctx.PlayerId) ?? 0, price = price });
            }
        }
    }
}
