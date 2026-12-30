using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Owns all premium-shop purchase logic and the active speed-boost state.
    /// Persists across scenes; wire up in SplashScene or GameScene alongside SaveManager.
    /// </summary>
    public class PremiumShopService : SingletonMonoBehaviour<PremiumShopService>
    {
        protected override bool PersistAcrossScenes => true;

        // ── Public read-only helpers ──────────────────────────────────────────

        public bool IsSpeedBoostActive()
            => PremiumShopCalculator.IsBoostActive(SaveManager.Instance?.Current?.speedBoostExpiryUtc);

        public float GetSpeedBoostMultiplier()
            => PremiumShopCalculator.GetSpeedBoostMultiplier(SaveManager.Instance?.Current?.speedBoostExpiryUtc);

        // ── Purchase methods ──────────────────────────────────────────────────
        // economy.enabled (CrystalWallet): the server is charged first and the effect applied after it succeeds,
        // so these return Pending and report the outcome through PurchaseFinished. Off: the save is charged at once.

        /// <summary>A server-charged purchase finished (economy.enabled): its sku and whether it went through.</summary>
        public event System.Action<string, bool> PurchaseFinished;

        public PurchaseResult TryBuySpeedUp(int tierIndex) =>
            CrystalWallet.Enabled ? ServerCheckout(CrystalSku.SpeedUp, tierIndex, null, () => TryBuySpeedUpLocal(tierIndex))
                                  : TryBuySpeedUpLocal(tierIndex);

        public PurchaseResult TryBuyEntropy(int tierIndex) =>
            CrystalWallet.Enabled ? ServerCheckout(CrystalSku.Entropy, tierIndex, null, () => TryBuyEntropyLocal(tierIndex))
                                  : TryBuyEntropyLocal(tierIndex);

        public PurchaseResult TryBuyPrestigeCurrency(int tierIndex) =>
            CrystalWallet.Enabled ? ServerCheckout(CrystalSku.PrestigeCurrency, tierIndex, null, () => TryBuyPrestigeCurrencyLocal(tierIndex))
                                  : TryBuyPrestigeCurrencyLocal(tierIndex);

        public PurchaseResult TryBuyTimeWarp(int tierIndex) =>
            CrystalWallet.Enabled ? ServerCheckout(CrystalSku.TimeWarp, tierIndex, TimeWarpHasOutput, () => TryBuyTimeWarpLocal(tierIndex))
                                  : TryBuyTimeWarpLocal(tierIndex);

        /// <summary>
        /// The checks the local purchase makes, without charging (tier, boost lock, balance, and an optional extra
        /// such as Time Warp's "something to collect"), then the server charge. The local purchase runs only once the
        /// server has charged, with the cached balance set so its own deduction lands on the server's balance.
        /// </summary>
        PurchaseResult ServerCheckout(string sku, int tierIndex, System.Func<int, PurchaseResult> extraCheck,
                                      System.Func<PurchaseResult> buyLocal)
        {
            long price = CrystalRules.Price(sku, tierIndex);
            var save = SaveManager.Instance?.Current;
            if (price < 0 || save == null) return PurchaseResult.InvalidTier;
            if (BoostLock.IsLocked(save, GameClock.UtcNow)) return PurchaseResult.BoostActive;
            if (save.paidCurrency < price) return PurchaseResult.InsufficientCrystals;
            var extra = extraCheck?.Invoke(tierIndex) ?? PurchaseResult.Success;
            if (extra != PurchaseResult.Success) return extra;
            if (CrystalWallet.Busy) return PurchaseResult.Pending;
            if (!CrystalWallet.CanSpend) { CrystalWallet.ReportCannotSpend(); return PurchaseResult.Offline; }

            _ = Checkout(sku, tierIndex, buyLocal);
            return PurchaseResult.Pending;
        }

        async System.Threading.Tasks.Task Checkout(string sku, int tierIndex, System.Func<PurchaseResult> buyLocal)
        {
            bool ok = await CrystalWallet.ChargeThenApply(sku, tierIndex, 0, _ => buyLocal() == PurchaseResult.Success);
            if (ok) Sfx.Play(SfxId.BigPurchase);
            try { PurchaseFinished?.Invoke(sku, ok); }
            catch (System.Exception e) { GameLogger.Error($"[Shop] A PurchaseFinished handler failed: {e}"); }
        }

        /// <summary>Time Warp's pre-charge check: refuse when nothing is producing (the local purchase does the same).</summary>
        PurchaseResult TimeWarpHasOutput(int tierIndex)
        {
            var save = SaveManager.Instance?.Current;
            float hours = PremiumShopCalculator.TimeWarpTiers[tierIndex].Hours;
            var result = OfflineCollectionService.ComputeForDuration(save, GameBootstrap.Instance?.gameConfig,
                PersistentUpgradeService.Instance, hours * 3600f);
            return result == null || !result.HasAnyOutput ? PurchaseResult.NothingToCollect : PurchaseResult.Success;
        }

        // ── Local purchases (the save is the balance; also the effect step of a server checkout) ──
        // Every boost purchase below refuses while a timed boost runs (BoostLock: one boost at a time).
        // Crystal packs (AwardCrystals) are currency, not a boost, and stay available.

        PurchaseResult TryBuySpeedUpLocal(int tierIndex)
        {
            var save = SaveManager.Instance?.Current;
            if (save == null) return PurchaseResult.InvalidTier;
            if (BoostLock.IsLocked(save, GameClock.UtcNow)) return PurchaseResult.BoostActive;

            var result = PremiumShopCalculator.TryBuySpeedUp(
                tierIndex,
                save.paidCurrency,
                save.speedBoostExpiryUtc,
                out long newCrystals,
                out string newExpiry);

            if (result != PurchaseResult.Success) return result;

            TelemetryService.Instance?.RecordCrystals(newCrystals - save.paidCurrency, "shop", $"speed_up_{tierIndex}", newCrystals);
            save.paidCurrency        = newCrystals;
            save.speedBoostExpiryUtc = newExpiry;
            SaveManager.Instance.SaveLocal();
            return PurchaseResult.Success;
        }

        PurchaseResult TryBuyEntropyLocal(int tierIndex)
        {
            var save = SaveManager.Instance?.Current;
            if (save == null) return PurchaseResult.InvalidTier;
            if (BoostLock.IsLocked(save, GameClock.UtcNow)) return PurchaseResult.BoostActive;

            var result = PremiumShopCalculator.TryBuyEntropy(
                tierIndex,
                save.paidCurrency,
                save.lastKnownNetWorth,
                out long newCrystals,
                out long entropyGranted);

            if (result != PurchaseResult.Success) return result;

            TelemetryService.Instance?.RecordCrystals(newCrystals - save.paidCurrency, "shop", $"entropy_{tierIndex}", newCrystals);
            save.paidCurrency             = newCrystals;
            save.currentRun.baseCurrency += entropyGranted;

            // If ECS is live (game scene), write through to the ECS singleton
            ApplyEntropyToECS(entropyGranted);

            SaveManager.Instance.SaveLocal();
            return PurchaseResult.Success;
        }

        PurchaseResult TryBuyPrestigeCurrencyLocal(int tierIndex)
        {
            var save = SaveManager.Instance?.Current;
            if (save == null) return PurchaseResult.InvalidTier;
            if (BoostLock.IsLocked(save, GameClock.UtcNow)) return PurchaseResult.BoostActive;

            var result = PremiumShopCalculator.TryBuyPrestigeCurrency(
                tierIndex,
                save.paidCurrency,
                out long newCrystals,
                out long pcGranted);

            if (result != PurchaseResult.Success) return result;

            TelemetryService.Instance?.RecordCrystals(newCrystals - save.paidCurrency, "shop", $"prestige_currency_{tierIndex}", newCrystals);
            save.paidCurrency      = newCrystals;
            save.prestigeCurrency += pcGranted;

            // Write through to ECS if live
            ApplyPrestigeCurrencyToECS(pcGranted);

            SaveManager.Instance.SaveLocal();
            return PurchaseResult.Success;
        }

        /// <summary>
        /// Buys a Time Warp: instantly banks N hours of offline production at the current rate.
        /// Refreshes the snapshot from live state, computes the payout, charges crystals only if
        /// there is something to collect, then applies it to the live ECS world.
        /// </summary>
        PurchaseResult TryBuyTimeWarpLocal(int tierIndex)
        {
            var save = SaveManager.Instance?.Current;
            if (save == null) return PurchaseResult.InvalidTier;
            if (BoostLock.IsLocked(save, GameClock.UtcNow)) return PurchaseResult.BoostActive;

            // Validate affordability first (cheap) before doing any save/snapshot work.
            var validate = PremiumShopCalculator.TryBuyTimeWarp(
                tierIndex, save.paidCurrency, out long newCrystals, out float hours);
            if (validate != PurchaseResult.Success) return validate;

            // Refresh idle snapshot + currentRun from the live ECS world so the payout reflects
            // current production, then compute what `hours` of offline collection would yield.
            SaveManager.Instance.SaveLocal();

            var config   = GameBootstrap.Instance?.gameConfig;
            var upgrades = PersistentUpgradeService.Instance;
            var result   = OfflineCollectionService.ComputeForDuration(save, config, upgrades, hours * 3600f);

            // Nothing producing — don't charge the player.
            if (result == null || !result.HasAnyOutput) return PurchaseResult.NothingToCollect;

            TelemetryService.Instance?.RecordCrystals(newCrystals - save.paidCurrency, "shop", $"time_warp_{tierIndex}", newCrystals);
            save.paidCurrency = newCrystals;

            var bridge = ECSLoadBridge.Instance;
            if (bridge != null && bridge.IsLoaded)
            {
                ApplyEntropyToECS(result.EntropyEarned);
                bridge.AddMoney(result.MoneyEarned, result.LifetimeExtra);   // crew world (C9); lifetime counts gross (C10b)
                bridge.AddInventoryItems(result.ItemsEarned);
                LastTimeWarpTaskItems = OfflineCollectionService.CreditDemonDeliveries(save, result, "time warp (shop)");
            }
            else
            {
                LastTimeWarpTaskItems = OfflineCollectionService.ApplyResultToSave(save, result);
            }
            LastTimeWarpHours = hours;

            SaveManager.Instance.SaveLocal();
            return PurchaseResult.Success;
        }

        /// <summary>Task items the last successful Time Warp counted, and its length (for the shop's toast, #535).</summary>
        public long  LastTimeWarpTaskItems { get; private set; }
        public float LastTimeWarpHours     { get; private set; }

        const int MaxGrantedPurchases = 100;

        /// <summary>
        /// Called by IAPService for a crystal purchase. False when there is no save to add the crystals to: the purchase
        /// must then stay pending in the store. <paramref name="transactionId"/> is written in the same save, so the
        /// same purchase delivered again can be recognised (<see cref="WasGranted"/>).
        /// </summary>
        public bool AwardCrystals(long amount, string productId = "", string transactionId = null)
        {
            var save = SaveManager.Instance?.Current;
            if (save == null) return false;

            save.paidCurrency     += amount;
            save.crystalsPurchased += amount;
            if (!string.IsNullOrEmpty(transactionId))
            {
                save.grantedPurchases ??= new System.Collections.Generic.List<string>();
                save.grantedPurchases.Add(transactionId);
                if (save.grantedPurchases.Count > MaxGrantedPurchases) save.grantedPurchases.RemoveAt(0);
            }
            TelemetryService.Instance?.RecordCrystals(amount, "iap", productId, save.paidCurrency);
            SaveManager.Instance.SaveLocal();
            return true;
        }

        /// <summary>True when the crystals of this store transaction are already in <paramref name="save"/>.</summary>
        public static bool WasGranted(SaveData save, string transactionId) =>
            !string.IsNullOrEmpty(transactionId) && save?.grantedPurchases != null && save.grantedPurchases.Contains(transactionId);

        // ── ECS write-through (optional — only applies if ECS world is loaded) ──

        private void ApplyEntropyToECS(long amount)
        {
            var bridge = ECSLoadBridge.Instance;
            if (bridge == null || !bridge.IsLoaded) return;
            bridge.AddEntropy(amount);
        }

        private void ApplyPrestigeCurrencyToECS(long amount)
        {
            var bridge = ECSLoadBridge.Instance;
            if (bridge == null || !bridge.IsLoaded) return;
            bridge.AddPrestigeCurrency(amount);
        }
    }
}
