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
            IsInitialized && OwnsProduct(_controller.GetPurchases(), AdFree.ProductId);

        public bool IsInitialized { get; private set; }

        StoreController _controller;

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
            if (!FeatureFlags.IapEnabled)
            {
                GameLogger.Info("[IAP] Disabled by feature flag — store not initialized.");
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
            if (!IsInitialized) return GetFallbackPrice(productId);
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
            if (!IsInitialized) { onDone?.Invoke(false); return; }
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

        void OnPurchasePending(PendingOrder order)
        {
            string id = ProductIds(order).FirstOrDefault();
            var meta = id != null ? _controller.GetProductById(id)?.metadata : null;
            var action = DecidePending(id, CrystalWallet.Enabled);

            if (action != IapPendingAction.UnknownConfirm)
                TelemetryService.Instance?.RecordIapPurchase(id, meta != null ? (double)meta.localizedPrice : 0d,
                                                            meta?.isoCurrencyCode ?? "");
            switch (action)
            {
                case IapPendingAction.GrantAdFree:
                    AdFree.Grant(SaveManager.Instance?.Current);
                    SaveManager.Instance?.SaveLocal();
                    GameLogger.Info("[IAP] Ad-free purchased.");
                    Confirm(order);
                    Sfx.Play(SfxId.Purchase);
                    OnPurchaseComplete?.Invoke(id, true);
                    break;

                case IapPendingAction.GrantCrystalsLocally:
                    long amount = CrystalAmounts[id];
                    PremiumShopService.Instance?.AwardCrystals(amount);
                    GameLogger.Info($"[IAP] Purchase complete: {id} → +{amount}◆");
                    Confirm(order);
                    Sfx.PlayInstead(SfxId.Purchase, SfxId.Crystals);
                    OnPurchaseComplete?.Invoke(id, true);
                    break;

                case IapPendingAction.RedeemOnServer:
                    // economy.enabled: the server checks the receipt and grants the pack; the purchase stays pending
                    // in the store until it answers, so an error never costs the player a paid pack.
                    _ = RedeemPack(order, id, CrystalAmounts[id]);
                    break;

                default:
                    GameLogger.Warning($"[IAP] Unknown product: {id ?? "(empty cart)"}");
                    Confirm(order);
                    break;
            }
        }

        void OnPurchaseFailed(FailedOrder order)
        {
            string id = ProductIds(order).FirstOrDefault() ?? "";
            GameLogger.Warning($"[IAP] Purchase failed: {id} — {order?.FailureReason} ({order?.Details})");
            OnPurchaseComplete?.Invoke(id, false);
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
