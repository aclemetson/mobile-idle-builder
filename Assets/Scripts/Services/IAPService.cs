// IAP integration requires com.unity.purchasing in Packages/manifest.json.
// Add the package and define UNITY_PURCHASING to activate this code.
// Product IDs must be registered identically in Google Play Console and App Store Connect.
#if UNITY_PURCHASING
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine.Purchasing;

namespace MobileIdleBuilder
{
    /// <summary>What a pending store purchase does (pure, so EditMode tests cover it without a store).</summary>
    public enum IapPendingAction
    {
        /// <summary>The ad-free non-consumable: grant it, then confirm.</summary>
        GrantAdFree,
        /// <summary>A crystal pack, economy.enabled off: add the crystals to the save, then confirm.</summary>
        GrantCrystalsLocally,
        /// <summary>A crystal pack, economy.enabled on: the server checks the receipt; confirm only on its answer.</summary>
        RedeemOnServer,
        /// <summary>Not one of ours: confirm so the store stops redelivering it.</summary>
        UnknownConfirm,
        /// <summary>No settled save to grant it to yet: leave it pending in the store and try again once there is one.</summary>
        Hold,
        /// <summary>This transaction's crystals are already in the save (the confirm was lost): only confirm it.</summary>
        AlreadyGranted,
    }

    /// <summary>
    /// Handles Unity IAP (v5 <see cref="StoreController"/> API, #536): consumable crystal packs and the ad-free
    /// non-consumable (#503). Persists across scenes (PremiumServicesBootstrap creates it). Product IDs must match
    /// entries in Google Play Console and App Store Connect.
    ///
    /// Flow: Connect, FetchProducts, then FetchPurchases (owned ad-free; unfinished purchases from an earlier session
    /// come back through OnPurchasePending, the v5 default). Every purchase arrives in <see cref="OnPurchasePending"/>
    /// and stays pending in the store until we call ConfirmPurchase, so a crash or a server error never costs the
    /// player a paid item: it is delivered again on the next launch.
    /// </summary>
    public class IAPService : SingletonMonoBehaviour<IAPService>
    {
        protected override bool PersistAcrossScenes => true;

        // ── Product IDs — must match store console entries ────────────────────
        public const string ProductCrystals600   = "crystals_tier1";
        public const string ProductCrystals3200  = "crystals_tier2";
        public const string ProductCrystals7500  = "crystals_tier3";
        public const string ProductCrystals20000 = "crystals_tier4";

        public static readonly Dictionary<string, long> CrystalAmounts = new()
        {
            { ProductCrystals600,   600   },
            { ProductCrystals3200,  3200  },
            { ProductCrystals7500,  7500  },
            { ProductCrystals20000, 20000 },
        };

        public event Action<string, bool> OnPurchaseComplete; // (productId, success)

        /// <summary>True when the store reports the ad-free purchase (#503) as owned on this account.</summary>
        public bool StoreOwnsAdFree =>
            IsInitialized && _controller != null && OwnsProduct(_controller.GetPurchases(), AdFree.ProductId);

        /// <summary>Purchases can start: the store answered, or they are simulated and need no store.</summary>
        public bool IsInitialized { get; private set; }

        IapMode? _mode;

        /// <summary>How purchases run (<c>iap.mode</c>), read once per launch so it can't change under an open shop.</summary>
        public IapMode Mode => _mode ??= FeatureFlags.IapMode;

        /// <summary>Test seam: sets <see cref="Mode"/> without Remote Config.</summary>
        internal void SetModeForTests(IapMode mode) => _mode = mode;

        /// <summary>Purchases are pretend: no store, no charge (dev and QA builds only).</summary>
        public bool IsSimulated => Mode == IapMode.Simulated || Mode == IapMode.SimulatedBudget;

        StoreController _controller;   // null while purchases are disabled or simulated

        protected override void Awake()
        {
            base.Awake();
            if (Instance != this) return;
        }

        private IEnumerator Start()
        {
            while (SplashScreenController.LogoPlaying) yield return null;   // store init makes the logo video stutter

            // Remote kill-switch: skip store initialization so purchases are impossible without a rebuild.
            // BuyProduct already no-ops while IsInitialized is false.
            if (Mode == IapMode.Disabled)
            {
                GameLogger.Info("[IAP] Disabled by iap.mode — store not initialized.");
                yield break;
            }
            if (IsSimulated)
            {
                GameLogger.Info($"[IAP] Simulated purchases ({Mode}): the store is not used and nobody is charged.");
                IsInitialized = true;
                yield break;
            }
            _ = InitializePurchasingAsync();
        }

        /// <summary>The products we sell, as the store fetches them.</summary>
        internal static List<ProductDefinition> ProductDefinitions()
        {
            var list = CrystalAmounts.Keys.Select(id => new ProductDefinition(id, ProductType.Consumable)).ToList();
            list.Add(new ProductDefinition(AdFree.ProductId, ProductType.NonConsumable));
            return list;
        }

        async Task InitializePurchasingAsync()
        {
            _controller = UnityIAPServices.StoreController();
            _controller.OnStoreConnected       += () => GameLogger.Info("[IAP] Store connected.");
            _controller.OnStoreDisconnected    += d => GameLogger.Warning($"[IAP] Store disconnected: {d?.Message}");
            _controller.OnProductsFetched      += OnProductsFetched;
            _controller.OnProductsFetchFailed  += f => GameLogger.Warning($"[IAP] Init failed: products not fetched — {f?.FailureReason}");
            _controller.OnPurchasesFetched     += _ => RestoreAdFreeFromReceipt();
            _controller.OnPurchasesFetchFailed += f => GameLogger.Warning($"[IAP] Owned purchases not fetched: {f?.FailureReason} ({f?.Message})");
            _controller.OnPurchasePending      += OnPurchasePending;
            _controller.OnPurchaseConfirmed    += o => GameLogger.Info($"[IAP] Purchase confirmed: {string.Join(",", ProductIds(o))}");
            _controller.OnPurchaseFailed       += OnPurchaseFailed;
            _controller.OnPurchaseDeferred     += o => GameLogger.Info(
                $"[IAP] Purchase deferred (awaiting approval or payment): {string.Join(",", ProductIds(o))}. " +
                "It is granted when the store completes it.");
            _controller.OnCheckEntitlement     += _ => { };

            try
            {
                await _controller.Connect();
            }
            catch (Exception e)
            {
                GameLogger.Warning($"[IAP] Init failed: could not connect to the store — {e.Message}");
                return;
            }
            _controller.FetchProducts(ProductDefinitions());
        }

        void OnProductsFetched(List<Product> products)
        {
            IsInitialized = true;
            GameLogger.Info($"[IAP] Store initialized ({products?.Count ?? 0} product(s)).");
            // Owned ad-free (reinstall, new device) and purchases left unfinished by an earlier session.
            _controller.FetchPurchases();
        }

        public void BuyProduct(string productId)
        {
            if (!IsInitialized)
            {
                GameLogger.Warning("[IAP] Store not initialized — cannot buy.");
                return;
            }
            if (IsSimulated) { BuySimulated(productId); return; }

            // Ad-free is bought once per store account (#503). Already owned here or on the store (bought on
            // another device, cloud save not synced yet): restore it instead of starting a second purchase.
            if (productId == AdFree.ProductId && !AdFree.CanBuy(SaveManager.Instance?.Current, StoreOwnsAdFree))
            {
                GameLogger.Info("[IAP] Ad-free already owned: restoring instead of buying.");
                RestoreAdFreeFromReceipt();
                OnPurchaseComplete?.Invoke(productId, AdFree.Owned(SaveManager.Instance?.Current));
                return;
            }
            var product = _controller.GetProductById(productId);
            if (product == null || !product.availableToPurchase)
            {
                GameLogger.Warning($"[IAP] {productId} is not available from the store.");
                OnPurchaseComplete?.Invoke(productId, false);
                return;
            }
            _controller.PurchaseProduct(product);
        }

        /// <summary>
        /// Returns the store's localised price string, falling back to our hardcoded price.
        /// In the Editor the Unity IAP fake store reports a placeholder "$0.01" for every product,
        /// so we always use the fallback there; on a real device the live Google Play / App Store
        /// price is used (and we still fall back if it is missing/empty).
        /// </summary>
        public string GetLocalizedPrice(string productId)
        {
#if UNITY_EDITOR
            return GetFallbackPrice(productId);
#else
            if (!IsInitialized || _controller == null) return GetFallbackPrice(productId);
            var price = _controller.GetProductById(productId)?.metadata?.localizedPriceString;
            return string.IsNullOrEmpty(price) ? GetFallbackPrice(productId) : price;
#endif
        }

        // ── Order helpers (pure) ──────────────────────────────────────────────

        /// <summary>The product ids in an order's cart (one per order for us; v5 carts can hold more).</summary>
        internal static IEnumerable<string> ProductIds(Order order)
        {
            var items = order?.CartOrdered?.Items();
            if (items == null) yield break;
            foreach (var item in items)
            {
                string id = item?.Product?.definition?.id;
                if (!string.IsNullOrEmpty(id)) yield return id;
            }
        }

        /// <summary>True when a confirmed or pending order holds <paramref name="productId"/>.</summary>
        internal static bool OwnsProduct(IEnumerable<Order> orders, string productId)
            => orders != null && orders.Where(o => o is ConfirmedOrder || o is PendingOrder)
                                       .SelectMany(ProductIds).Contains(productId);

        /// <summary>What to do with a pending purchase of <paramref name="productId"/>.</summary>
        internal static IapPendingAction DecidePending(string productId, bool serverChecked)
        {
            if (productId == AdFree.ProductId) return IapPendingAction.GrantAdFree;
            if (productId != null && CrystalAmounts.ContainsKey(productId))
                return serverChecked ? IapPendingAction.RedeemOnServer : IapPendingAction.GrantCrystalsLocally;
            return IapPendingAction.UnknownConfirm;
        }

        /// <summary>
        /// <see cref="DecidePending(string, bool)"/> against the save the purchase goes to (#970). <paramref name="save"/>
        /// is null until it has settled (<see cref="SettledSave"/>): confirming then would use up a pack nobody received.
        /// </summary>
        internal static IapPendingAction DecidePending(string productId, bool serverChecked, SaveData save, string transactionId)
        {
            var action = DecidePending(productId, serverChecked);
            if (action == IapPendingAction.UnknownConfirm) return action;
            if (save == null) return IapPendingAction.Hold;
            return action != IapPendingAction.GrantAdFree && PremiumShopService.WasGranted(save, transactionId)
                ? IapPendingAction.AlreadyGranted : action;
        }

        /// <summary>
        /// The save a purchase may be granted to, or null while there is none, or while the cloud save may still replace
        /// it (startup reconcile, or the "which save?" question is open): the crystals would go with the replaced save.
        /// </summary>
        internal static SaveData SettledSave(SaveManager saves) =>
            saves != null && saves.CloudReconcileDone && !saves.AwaitingSaveChoice ? saves.Current : null;

        // ── Purchases ─────────────────────────────────────────────────────────

        /// <summary>
        /// A reinstall or a new device: the store still holds the ad-free purchase, so the save gets it back.
        /// FetchPurchases reports owned non-consumables on both stores; iOS also has <see cref="RestorePurchases"/>.
        /// </summary>
        void RestoreAdFreeFromReceipt()
        {
            var save = SaveManager.Instance?.Current;
            if (!StoreOwnsAdFree || !AdFree.Grant(save)) return;
            SaveManager.Instance.SaveLocal();
            GameLogger.Info("[IAP] Ad-free restored from the store.");
            OnPurchaseComplete?.Invoke(AdFree.ProductId, true);
        }

        /// <summary>iOS "Restore Purchases" (App Store requirement for non-consumables). Elsewhere re-reads the store.</summary>
        public void RestorePurchases(Action<bool> onDone = null)
        {
            if (!IsInitialized || _controller == null) { onDone?.Invoke(false); return; }
#if UNITY_IOS
            _controller.RestoreTransactions((ok, error) =>
            {
                if (!ok) GameLogger.Warning($"[IAP] Restore failed: {error}");
                RestoreAdFreeFromReceipt();
                _controller.FetchPurchases();   // anything the restore brought back is applied when this lands
                onDone?.Invoke(ok);
            });
#else
            RestoreAdFreeFromReceipt();
            _controller.FetchPurchases();
            onDone?.Invoke(true);
#endif
        }

        // Purchases waiting for a settled save. Still pending in the store, so a restart delivers them again.
        readonly List<PendingOrder> _held = new();

        void Hold(PendingOrder order, string id)
        {
            if (_held.Contains(order)) return;
            _held.Add(order);
            GameLogger.Info($"[IAP] {id} is waiting for the save to load; it stays pending in the store.");
        }

        void Update()
        {
            if (_held.Count == 0 || PremiumShopService.Instance == null || SettledSave(SaveManager.Instance) == null) return;
            var orders = _held.ToArray();
            _held.Clear();
            foreach (var order in orders) OnPurchasePending(order);
        }

        void OnPurchasePending(PendingOrder order)
        {
            string id = ProductIds(order).FirstOrDefault();
            string transactionId = order?.Info?.TransactionID;
            var save   = SettledSave(SaveManager.Instance);
            var action = DecidePending(id, CrystalWallet.Enabled, save, transactionId);

            switch (action)
            {
                case IapPendingAction.Hold:
                    Hold(order, id);
                    break;

                case IapPendingAction.AlreadyGranted:
                    GameLogger.Info($"[IAP] {id} was already added to this save: confirming it only.");
                    Confirm(order);
                    OnPurchaseComplete?.Invoke(id, true);
                    break;

                case IapPendingAction.GrantAdFree:
                    RecordPurchase(id);
                    AdFree.Grant(save);   // false = this save already has it (a restore): still confirm
                    SaveManager.Instance.SaveLocal();
                    GameLogger.Info("[IAP] Ad-free purchased.");
                    Confirm(order);
                    Sfx.Play(SfxId.Purchase);
                    OnPurchaseComplete?.Invoke(id, true);
                    break;

                case IapPendingAction.GrantCrystalsLocally:
                    long amount = CrystalAmounts[id];
                    var shop = PremiumShopService.Instance;
                    if (shop == null || !shop.AwardCrystals(amount, id, transactionId)) { Hold(order, id); break; }
                    RecordPurchase(id);
                    GameLogger.Info($"[IAP] Purchase complete: {id} → +{amount}◆");
                    Confirm(order);
                    Sfx.PlayInstead(SfxId.Purchase, SfxId.Crystals);
                    OnPurchaseComplete?.Invoke(id, true);
                    break;

                case IapPendingAction.RedeemOnServer:
                    // economy.enabled: the server checks the receipt and grants the pack; the purchase stays pending
                    // in the store until it answers, so an error never costs the player a paid pack.
                    RecordPurchase(id);
                    _ = RedeemPack(order, id, CrystalAmounts[id]);
                    break;

                default:
                    GameLogger.Warning($"[IAP] Unknown product: {id ?? "(empty cart)"}");
                    Confirm(order);
                    break;
            }
        }

        void RecordPurchase(string id)
        {
            var meta = _controller?.GetProductById(id)?.metadata;
            TelemetryService.Instance?.RecordIapPurchase(id, meta != null ? (double)meta.localizedPrice : 0d,
                                                        meta?.isoCurrencyCode ?? "");
        }

        void OnPurchaseFailed(FailedOrder order)
        {
            string id = ProductIds(order).FirstOrDefault() ?? "";
            GameLogger.Warning($"[IAP] Purchase failed: {id} — {order?.FailureReason} ({order?.Details})");
            OnPurchaseComplete?.Invoke(id, false);
        }

        // ── Simulated purchases (iap.mode = simulated / simulated_budget) ─────────

        bool _simulating;   // a confirmed purchase is waiting for the server

        /// <summary>
        /// The time simulated purchases are stamped with: the server's when known, so moving the phone's date doesn't
        /// refill the budget.
        /// </summary>
        static DateTime StoreNow => ServerClock.UtcNow ?? GameClock.UtcNow;

        /// <summary>"Test budget: $10.01 of $20.00 left this month", or null without a budget.</summary>
        public string BudgetText => Mode != IapMode.SimulatedBudget ? null
            : Loc.Ui("Test budget: {0} of {1} left this month",
                     SimulatedStore.Format(SimulatedStore.LeftThisMonth(SaveManager.Instance?.Current, FeatureFlags.IapBudgetUsd, StoreNow)),
                     SimulatedStore.Format(FeatureFlags.IapBudgetUsd * 100));

        void BuySimulated(string productId)
        {
            var save  = SaveManager.Instance?.Current;
            int cents = SimulatedStore.PriceCents(productId);
            if (save == null || cents <= 0 || _simulating) return;
            if (productId == AdFree.ProductId && AdFree.Owned(save)) return;

            string name = ProductName(productId);
            int budget  = FeatureFlags.IapBudgetUsd;
            int left    = SimulatedStore.LeftThisMonth(save, budget, StoreNow);
            if (!SimulatedStore.CanAfford(save, Mode, cents, budget, StoreNow))
            {
                GameLogger.Info($"[IAP] Simulated {productId} refused: {cents} cents, {left} left this month.");
                ConfirmPrompt.Show(Loc.Ui("Over your test budget"),
                    Loc.Ui("{0} costs {1} and you have {2} left this month. Your budget resets on {3}.", name,
                           SimulatedStore.Format(cents), SimulatedStore.Format(left),
                           SimulatedStore.ResetsOn(StoreNow).ToString("M", Loc.Culture)),
                    Loc.Ui("OK"), onConfirm: null, cancelLabel: Loc.Ui("Close"), destructive: false);
                return;
            }

            string message = Loc.Ui("{0} for {1}. Simulated purchase: you will not be charged.", name, SimulatedStore.Format(cents));
            if (Mode == IapMode.SimulatedBudget)
                message += "\n" + Loc.Ui("Test budget left this month: {0}. After this: {1}.",
                                         SimulatedStore.Format(left), SimulatedStore.Format(left - cents));
            ConfirmPrompt.Show(Loc.Ui("Confirm purchase"), message, Loc.Ui("Buy"),
                               () => _ = CompleteSimulated(productId, cents), destructive: false);
        }

        static string ProductName(string productId)
        {
            foreach (var t in PremiumShopCalculator.CrystalPackTiers)
                if (t.ProductId == productId) return Loc.Data(t.Name);
            return AdFree.ShopName;
        }

        /// <summary>Grants a confirmed simulated purchase the way a store purchase is granted, and records it against the budget.</summary>
        async Task CompleteSimulated(string productId, int cents)
        {
            var save = SaveManager.Instance?.Current;
            if (_simulating || save == null || !SimulatedStore.CanAfford(save, Mode, cents, FeatureFlags.IapBudgetUsd, StoreNow)) return;
            _simulating = true;
            try
            {
                CrystalAmounts.TryGetValue(productId, out long crystals);
                if (productId == AdFree.ProductId)
                {
                    if (!AdFree.Grant(save)) return;
                }
                else if (CrystalWallet.Enabled)
                {
                    // The server holds the balance: it pays simulated packs in test environments (CrystalRules.AllowsSimulated).
                    string receipt = $"{{\"Store\":\"{CrystalRules.SimulatedStoreName}\",\"TransactionID\":\"{Guid.NewGuid():N}\"}}";
                    if (await CrystalWallet.RedeemAsync(productId, receipt, cents / 100m, "USD") != CrystalRedeemOutcome.Paid)
                    {
                        CrystalWallet.RaiseNotice(Loc.Ui("That purchase didn't go through. Try again."));
                        OnPurchaseComplete?.Invoke(productId, false);
                        return;
                    }
                    save = SaveManager.Instance?.Current ?? save;   // the cloud save may have replaced it meanwhile
                    save.crystalsPurchased += crystals;
                }
                else
                {
                    // Never charge the budget for nothing.
                    if (PremiumShopService.Instance == null || !PremiumShopService.Instance.AwardCrystals(crystals, productId)) return;
                }

                SimulatedStore.Record(save, productId, crystals, StoreNow);
                SaveManager.Instance?.SaveLocal();
                TelemetryService.Instance?.RecordIapPurchase(productId, cents / 100d, "USD");
                GameLogger.Info($"[IAP] Simulated purchase: {productId} ({SimulatedStore.Format(cents)}).");
                if (crystals > 0) Sfx.PlayInstead(SfxId.Purchase, SfxId.Crystals);
                else              Sfx.Play(SfxId.Purchase);
                OnPurchaseComplete?.Invoke(productId, true);
            }
            catch (Exception e)
            {
                GameLogger.Error($"[IAP] Simulated purchase {productId} failed: {e}");
            }
            finally
            {
                _simulating = false;
            }
        }

        // ── Crystal packs, server-checked (economy.enabled) ──────────────────────

        readonly List<PendingOrder> _pendingRedeem = new();
        readonly HashSet<string> _redeeming = new();

        async Task RedeemPack(PendingOrder order, string id, long amount)
        {
            if (order == null) return;
            string key = id + ":" + order.Info?.TransactionID;
            if (!_redeeming.Add(key)) return;   // already being redeemed
            try
            {
                var meta = _controller.GetProductById(id)?.metadata;
                // Info.Receipt is the same unified receipt (Store, TransactionID, Payload) v4 gave as product.receipt,
                // so the Cloud Code check is unchanged.
                string outcome = await CrystalWallet.RedeemAsync(id, order.Info?.Receipt, meta?.localizedPrice ?? 0m,
                                                                 meta?.isoCurrencyCode);
                switch (outcome)
                {
                    case CrystalRedeemOutcome.Paid:
                    case CrystalRedeemOutcome.Duplicate:
                        if (outcome == CrystalRedeemOutcome.Paid)
                        {
                            var save = SaveManager.Instance?.Current;
                            if (save != null) save.crystalsPurchased += amount;   // audit trail, as AwardCrystals kept it
                            SaveManager.Instance?.SaveLocal();
                        }
                        Confirm(order);
                        if (outcome == CrystalRedeemOutcome.Paid) Sfx.PlayInstead(SfxId.Purchase, SfxId.Crystals);
                        OnPurchaseComplete?.Invoke(id, true);
                        break;
                    case CrystalRedeemOutcome.Invalid:
                        Confirm(order);
                        OnPurchaseComplete?.Invoke(id, false);
                        break;
                    default:
                        if (!_pendingRedeem.Contains(order)) _pendingRedeem.Add(order);
                        CrystalWallet.RaiseNotice(Loc.Ui("Your purchase is being confirmed. The crystals arrive as soon as it is."));
                        break;
                }
            }
            catch (Exception e)
            {
                GameLogger.Error($"[IAP] Redeeming {id} failed: {e}. It stays pending.");
                if (!_pendingRedeem.Contains(order)) _pendingRedeem.Add(order);
            }
            finally
            {
                _redeeming.Remove(key);
            }
        }

        void Confirm(PendingOrder order)
        {
            _pendingRedeem.Remove(order);
            if (IsInitialized) _controller.ConfirmPurchase(order);
        }

        // Back from the background (often from the store's own purchase sheet): retry packs still waiting.
        void OnApplicationPause(bool paused)
        {
            if (paused || _pendingRedeem.Count == 0 || !CrystalWallet.Enabled) return;
            foreach (var order in _pendingRedeem.ToArray())
            {
                string id = ProductIds(order).FirstOrDefault();
                if (id != null && CrystalAmounts.TryGetValue(id, out long amount)) _ = RedeemPack(order, id, amount);
            }
        }

        // ── Fallback prices (shown before store initialises) ──────────────────
        private static string GetFallbackPrice(string productId) => productId switch
        {
            ProductCrystals600   => "$0.99",
            ProductCrystals3200  => "$4.99",
            ProductCrystals7500  => "$9.99",
            ProductCrystals20000 => "$19.99",
            AdFree.ProductId     => AdFree.FallbackPrice,
            _                    => "—",
        };
    }
}
#endif
