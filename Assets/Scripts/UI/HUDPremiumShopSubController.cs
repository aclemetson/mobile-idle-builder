using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Drives the premium shop panel inside the game HUD.
    /// Port of MainMenuShopController adapted for the in-game slide-panel pattern.
    /// Wire-up: attach as a sibling MonoBehaviour to HUDController on the same GameObject.
    /// </summary>
    [RequireComponent(typeof(HUDController))]
    public class HUDPremiumShopSubController : MonoBehaviour
    {
        private enum ShopTab { SpeedUps, TimeWarp, Entropy, PrestigeCurrency, Crystals }

        private VisualElement _panel;
        private Label         _crystalBalance;
        private Label         _contextLabel;
        private ScrollView    _tierList;

        private Button _tabSpeedUps;
        private Button _tabTimeWarp;
        private Button _tabEntropy;
        private Button _tabPrestige;
        private Button _tabCrystals;
        private Button _btnClose;

        private ShopTab _activeTab = ShopTab.SpeedUps;

        // ── Lifecycle ─────────────────────────────────────────────────────────

        public void Initialize(VisualElement root)
        {
            Cleanup();
            _lockTicker = null; // the UI was rebuilt; schedule on the new panel
            QueryElements(root);
            BindButtons();
            SubscribeToPurchases();
            // IAP kill-switch: hide the real-money Crystals tab. Other tabs spend crystals the player
            // already owns, so they stay available. Default tab is SpeedUps, so nothing breaks.
            if (_tabCrystals != null && Mode == IapMode.Disabled)
                HUDController.SetElementVisible(_tabCrystals, false);
            HUDController.SetElementVisible(_panel, false);
        }

        public void Cleanup()
        {
            if (_btnClose    != null) _btnClose.clicked    -= Close;
            if (_tabSpeedUps != null) _tabSpeedUps.clicked -= OnTabSpeedUps;
            if (_tabTimeWarp != null) _tabTimeWarp.clicked -= OnTabTimeWarp;
            if (_tabEntropy  != null) _tabEntropy.clicked  -= OnTabEntropy;
            if (_tabPrestige != null) _tabPrestige.clicked -= OnTabPrestige;
            if (_tabCrystals != null) _tabCrystals.clicked -= OnTabCrystals;
            UnsubscribeFromPurchases();
        }

        private void OnDisable() => Cleanup();

        // ── Public API ────────────────────────────────────────────────────────

        public void Open()
        {
            RefreshBalanceLabel();
            Refresh();
            TelemetryService.Instance?.RecordShopOpened(_activeTab.ToString(), "hud");
            HUDController.SetElementVisible(_panel, true);
            // Keep the boost-lock countdown live, and unlock the cards the moment the boost ends.
            if (_lockTicker == null && _panel != null) _lockTicker = _panel.schedule.Execute(OnLockTick).Every(1000);
            else _lockTicker?.Resume();
        }

        private IVisualElementScheduledItem _lockTicker;

        private void OnLockTick()
        {
            if (_panel == null || _panel.resolvedStyle.display == DisplayStyle.None) { _lockTicker?.Pause(); return; }
            string now = _activeTab == ShopTab.Crystals ? null : BoostLock.Message(SaveManager.Instance?.Current, GameClock.UtcNow);
            if ((now == null) != (_lockMessage == null)) Refresh();          // lock started or ended: rebuild cards
            else if (now != null && _contextLabel != null) _contextLabel.text = Loc.Ui("{0}. One boost at a time.", now);
        }

        public void Close()
            => HUDController.SetElementVisible(_panel, false);

        // ── Internal ──────────────────────────────────────────────────────────

        private void QueryElements(VisualElement root)
        {
            _panel          = root.Q("shop-panel");
            _crystalBalance = root.Q<Label>("shop-crystal-balance");
            _contextLabel   = root.Q<Label>("shop-context-label");
            _tierList       = root.Q<ScrollView>("shop-tier-list");
            _btnClose       = root.Q<Button>("btn-close-shop");
            _tabSpeedUps    = root.Q<Button>("shop-tab-speedups");
            _tabTimeWarp    = root.Q<Button>("shop-tab-timewarp");
            _tabEntropy     = root.Q<Button>("shop-tab-entropy");
            _tabPrestige    = root.Q<Button>("shop-tab-prestige");
            _tabCrystals    = root.Q<Button>("shop-tab-crystals");
        }

        private void BindButtons()
        {
            if (_btnClose    != null) _btnClose.clicked    += Close;
            if (_tabSpeedUps != null) _tabSpeedUps.clicked += OnTabSpeedUps;
            if (_tabTimeWarp != null) _tabTimeWarp.clicked += OnTabTimeWarp;
            if (_tabEntropy  != null) _tabEntropy.clicked  += OnTabEntropy;
            if (_tabPrestige != null) _tabPrestige.clicked += OnTabPrestige;
            if (_tabCrystals != null) _tabCrystals.clicked += OnTabCrystals;
        }

        private void OnTabSpeedUps()  => PickTab(ShopTab.SpeedUps);
        private void OnTabTimeWarp()  => PickTab(ShopTab.TimeWarp);
        private void OnTabEntropy()   => PickTab(ShopTab.Entropy);
        private void OnTabPrestige()  => PickTab(ShopTab.PrestigeCurrency);
        private void OnTabCrystals()  => PickTab(ShopTab.Crystals);

        private void PickTab(ShopTab tab)
        {
            if (tab != _activeTab) TelemetryService.Instance?.RecordShopOpened(tab.ToString(), "tab");
            _activeTab = tab;
            UpdateTabStyles();
            Refresh();
        }

        private void UpdateTabStyles()
        {
            SetTabActive(_tabSpeedUps, _activeTab == ShopTab.SpeedUps);
            SetTabActive(_tabTimeWarp, _activeTab == ShopTab.TimeWarp);
            SetTabActive(_tabEntropy,  _activeTab == ShopTab.Entropy);
            SetTabActive(_tabPrestige, _activeTab == ShopTab.PrestigeCurrency);
            SetTabActive(_tabCrystals, _activeTab == ShopTab.Crystals);
        }

        private static void SetTabActive(Button btn, bool active)
        {
            if (btn == null) return;
            if (active) btn.AddToClassList("shop-tab--active");
            else        btn.RemoveFromClassList("shop-tab--active");
        }

        private void RefreshBalanceLabel()
        {
            if (_crystalBalance == null) return;
            long crystals = SaveManager.Instance?.Current?.paidCurrency ?? 0;
            _crystalBalance.text = $"♦ {crystals:N0}";
        }

        private string _lockMessage;

        private void Refresh()
        {
            if (_tierList == null) return;
            _tierList.Clear();
            RefreshBalanceLabel();
            // One boost at a time: while a timed boost runs, every boost card is locked (crystal packs are not).
            _lockMessage = _activeTab == ShopTab.Crystals
                ? null
                : BoostLock.Message(SaveManager.Instance?.Current, GameClock.UtcNow);

            switch (_activeTab)
            {
                case ShopTab.SpeedUps:         BuildSpeedUpCards();          break;
                case ShopTab.TimeWarp:         BuildTimeWarpCards();         break;
                case ShopTab.Entropy:          BuildEntropyCards();          break;
                case ShopTab.PrestigeCurrency: BuildPrestigeCurrencyCards(); break;
                case ShopTab.Crystals:         BuildCrystalPackCards();      break;
            }
            if (_lockMessage != null && _contextLabel != null)
                _contextLabel.text = Loc.Ui("{0}. One boost at a time.", _lockMessage);
        }

        // ── Time Warp cards (instant offline collection) ──────────────────────

        private void BuildTimeWarpCards()
        {
            _contextLabel.text = Loc.Ui("Instantly collect offline production at your current rate");

            long crystals = SaveManager.Instance?.Current?.paidCurrency ?? 0;
            for (int i = 0; i < PremiumShopCalculator.TimeWarpTiers.Length; i++)
            {
                int captured = i;
                var tier      = PremiumShopCalculator.TimeWarpTiers[i];
                bool canAfford = crystals >= tier.CrystalCost;

                var card = MakeTierCard(
                    Loc.Data(tier.Name),
                    Loc.Data(tier.Description),
                    $"♦ {tier.CrystalCost:N0}",
                    canAfford,
                    false,
                    null,
                    () =>
                    {
                        var result = PremiumShopService.Instance?.TryBuyTimeWarp(captured) ?? PurchaseResult.InvalidTier;
                        if (result == PurchaseResult.Pending) { Refresh(); return; }   // server checkout: OnServerPurchaseFinished
                        if (result != PurchaseResult.Success) return;
                        Refresh();
                        ShowTimeWarpToast();
                    });

                _tierList.Add(card);
            }
        }

        // ── Speed Up cards ────────────────────────────────────────────────────

        private void BuildSpeedUpCards()
        {
            bool boostActive = PremiumShopService.Instance?.IsSpeedBoostActive() ?? false;
            string expiryUtc = SaveManager.Instance?.Current?.speedBoostExpiryUtc;

            if (boostActive && !string.IsNullOrEmpty(expiryUtc))
            {
                var expiry    = DateTime.Parse(expiryUtc, null, System.Globalization.DateTimeStyles.RoundtripKind);
                var remaining = expiry - GameClock.UtcNow;
                _contextLabel.text = Loc.Ui("ACTIVE: {0} remaining", FormatDuration(remaining));
            }
            else
            {
                _contextLabel.text = Loc.Ui("Your whole factory runs at 2x speed, online and offline");
            }

            long crystals = SaveManager.Instance?.Current?.paidCurrency ?? 0;
            for (int i = 0; i < PremiumShopCalculator.SpeedUpTiers.Length; i++)
            {
                int captured = i;
                var tier     = PremiumShopCalculator.SpeedUpTiers[i];
                bool canAfford = crystals >= tier.CrystalCost;

                var card = MakeTierCard(
                    Loc.Data(tier.Name),
                    Loc.Data(tier.Description),
                    $"♦ {tier.CrystalCost:N0}",
                    canAfford,
                    boostActive,
                    boostActive ? Loc.Ui("⚡ Active") : null,
                    () =>
                    {
                        var result = PremiumShopService.Instance?.TryBuySpeedUp(captured) ?? PurchaseResult.InvalidTier;
                        if (result == PurchaseResult.Success || result == PurchaseResult.Pending) Refresh();
                    });

                _tierList.Add(card);
            }
        }

        // ── Entropy cards ─────────────────────────────────────────────────────

        private void BuildEntropyCards()
        {
            double netWorth = SaveManager.Instance?.Current?.lastKnownNetWorth ?? 0d;
            _contextLabel.text = netWorth > 0f
                ? Loc.Ui("Based on last net worth: {0:N0}◈", netWorth)
                : Loc.Ui("Based on last run's net worth (start a run first)");

            long crystals = SaveManager.Instance?.Current?.paidCurrency ?? 0;
            for (int i = 0; i < PremiumShopCalculator.EntropyTiers.Length; i++)
            {
                int captured = i;
                var tier     = PremiumShopCalculator.EntropyTiers[i];
                long amount  = PremiumShopCalculator.CalcEntropyAmount(i, netWorth);
                bool canAfford = crystals >= tier.CrystalCost;

                var card = MakeTierCard(
                    Loc.Data(tier.Name),
                    $"{amount:N0}◈ ({Loc.Data(tier.Description)})",
                    $"♦ {tier.CrystalCost:N0}",
                    canAfford,
                    false,
                    null,
                    () =>
                    {
                        var result = PremiumShopService.Instance?.TryBuyEntropy(captured) ?? PurchaseResult.InvalidTier;
                        if (result == PurchaseResult.Success || result == PurchaseResult.Pending) Refresh();
                    });

                _tierList.Add(card);
            }
        }

        // ── Prestige Currency cards ───────────────────────────────────────────

        private void BuildPrestigeCurrencyCards()
        {
            _contextLabel.text = Loc.Ui("Adds directly to your prestige currency balance");

            long crystals = SaveManager.Instance?.Current?.paidCurrency ?? 0;
            for (int i = 0; i < PremiumShopCalculator.PrestigeCurrencyTiers.Length; i++)
            {
                int captured = i;
                var tier     = PremiumShopCalculator.PrestigeCurrencyTiers[i];
                bool canAfford = crystals >= tier.CrystalCost;

                var card = MakeTierCard(
                    Loc.Data(tier.Name),
                    Loc.Ui("+{0:N0}✦ prestige currency", tier.PrestigeCurrencyAmount),
                    $"♦ {tier.CrystalCost:N0}",
                    canAfford,
                    false,
                    null,
                    () =>
                    {
                        var result = PremiumShopService.Instance?.TryBuyPrestigeCurrency(captured) ?? PurchaseResult.InvalidTier;
                        if (result == PurchaseResult.Success || result == PurchaseResult.Pending) Refresh();
                    });

                _tierList.Add(card);
            }
        }

        // ── Crystal Pack cards (IAP) ──────────────────────────────────────────

        private void BuildCrystalPackCards()
        {
            // Defense-in-depth: the Crystals tab is hidden when IAP is disabled, but guard the
            // build path too in case it is reached (e.g. flag flipped mid-session).
            if (Mode == IapMode.Disabled)
            {
                _contextLabel.text = Loc.Ui("Crystal purchases are currently unavailable.");
                return;
            }

            _contextLabel.text = Loc.Ui("Purchase crystals with real money");
#if UNITY_PURCHASING
            if (IAPService.Instance != null && IAPService.Instance.IsSimulated)
                _contextLabel.text = IAPService.Instance.BudgetText ?? Loc.Ui("Simulated purchases: you will not be charged");
#endif

            BuildAdFreeCard();

            for (int i = 0; i < PremiumShopCalculator.CrystalPackTiers.Length; i++)
            {
                int captured = i;
                var tier     = PremiumShopCalculator.CrystalPackTiers[i];

                string price =
#if UNITY_PURCHASING
                    IAPService.Instance?.GetLocalizedPrice(tier.ProductId) ??
#endif
                    tier.DisplayPrice;

                var card = MakeIAPTierCard(
                    Loc.Data(tier.Name),
                    Loc.Ui("+{0:N0}♦ crystals", tier.CrystalAmount),
                    price,
                    () => OnIAPBuyPressed(tier.ProductId));

                _tierList.Add(card);
            }
        }

        // Ad-free (#503): one-time purchase. Owned shows as such; iOS also gets the Restore Purchases button the
        // App Store requires for non-consumables (Google redelivers owned purchases at store init).
        private void BuildAdFreeCard()
        {
            bool owned = AdFree.Owned(SaveManager.Instance?.Current);
            string price =
#if UNITY_PURCHASING
                IAPService.Instance?.GetLocalizedPrice(AdFree.ProductId) ??
#endif
                AdFree.FallbackPrice;

            var card = MakeIAPTierCard(AdFree.ShopName, AdFree.ShopDescription, owned ? Loc.Ui("Owned") : price,
                                       () => OnIAPBuyPressed(AdFree.ProductId));
            card.AddToClassList("shop-tier-card--featured");
            if (owned)
                foreach (var b in card.Query<Button>().ToList()) { b.text = Loc.Ui("Owned"); b.SetEnabled(false); }
            _tierList.Add(card);

#if UNITY_PURCHASING && UNITY_IOS
            if (!owned && !(IAPService.Instance?.IsSimulated ?? false))   // simulated: no store to restore from
            {
                var restore = new Button(() => IAPService.Instance?.RestorePurchases(_ => Refresh())) { text = Loc.Ui("Restore Purchases") };
                restore.AddToClassList("craft-btn");
                restore.AddToClassList("shop-restore-btn");
                _tierList.Add(restore);
            }
#endif
        }

        // The mode the purchase service started with (the flag itself can change on a mid-session fetch).
        private static IapMode Mode =>
#if UNITY_PURCHASING
            IAPService.Instance?.Mode ??
#endif
            FeatureFlags.IapMode;

        private void OnIAPBuyPressed(string productId)
        {
#if UNITY_PURCHASING
            IAPService.Instance?.BuyProduct(productId);
#else
            GameLogger.Debug($"[Shop] IAP not available — product: {productId}");
#endif
        }

        // ── IAP purchase callbacks ────────────────────────────────────────────
        // The store completes purchases asynchronously, so the panel must refresh
        // its crystal balance when the award lands rather than only on open/tab.

        private void SubscribeToPurchases()
        {
            if (PremiumShopService.Instance != null)
                PremiumShopService.Instance.PurchaseFinished += OnServerPurchaseFinished;
#if UNITY_PURCHASING
            if (IAPService.Instance != null)
                IAPService.Instance.OnPurchaseComplete += OnPurchaseComplete;
#endif
        }

        private void UnsubscribeFromPurchases()
        {
            if (PremiumShopService.Instance != null)
                PremiumShopService.Instance.PurchaseFinished -= OnServerPurchaseFinished;
#if UNITY_PURCHASING
            if (IAPService.Instance != null)
                IAPService.Instance.OnPurchaseComplete -= OnPurchaseComplete;
#endif
        }

#if UNITY_PURCHASING
        private void OnPurchaseComplete(string productId, bool success)
        {
            if (!success) return;
            RefreshBalanceLabel();
            Refresh();
        }
#endif

        // Same toast as the ad's Time Warp, task count included (#535).
        private void ShowTimeWarpToast()
        {
            var shop = PremiumShopService.Instance;
            if (shop == null) return;
            GetComponent<HUDController>()?.ShowNotification("▶",
                Loc.Ui("Banked {0:F0}h of production", shop.LastTimeWarpHours) + AdService.TaskSuffix(
                    shop.LastTimeWarpTaskItems,
                    OfflineCollectionService.TasksActiveHere(SaveManager.Instance?.Current)));
        }

        // economy.enabled: a purchase charged on the server finished (failures already showed a toast).
        private void OnServerPurchaseFinished(string sku, bool ok)
        {
            if (this == null) return;
            RefreshBalanceLabel();
            Refresh();
            if (ok && sku == CrystalSku.TimeWarp) ShowTimeWarpToast();
        }

        // ── Card factory helpers ──────────────────────────────────────────────

        private VisualElement MakeTierCard(
            string name,
            string desc,
            string costText,
            bool canAfford,
            bool highlightActive,
            string badgeText,
            Action onBuy)
        {
            var card = new VisualElement();
            card.AddToClassList("shop-tier-card");
            if (highlightActive)
                card.AddToClassList("shop-tier-card--boost-active");

            var header = new VisualElement();
            header.AddToClassList("shop-tier-card__header");

            var nameLabel = new Label(name);
            nameLabel.AddToClassList("shop-tier-card__name");
            header.Add(nameLabel);

            if (!string.IsNullOrEmpty(badgeText))
            {
                var badge = new Label(badgeText);
                badge.AddToClassList("shop-tier-card__badge");
                header.Add(badge);
            }

            card.Add(header);

            var descLabel = new Label(desc);
            descLabel.AddToClassList("shop-tier-card__desc");
            card.Add(descLabel);

            var footer = new VisualElement();
            footer.AddToClassList("shop-tier-card__footer");

            var costLabel = new Label(costText);
            costLabel.AddToClassList("shop-tier-card__cost");
            if (!canAfford)
                costLabel.AddToClassList("shop-tier-card__cost--unaffordable");
            footer.Add(costLabel);

            var buyBtn = new Button(onBuy) { text = _lockMessage != null ? Loc.Ui("Locked") : Loc.Ui("Buy") };
            buyBtn.AddToClassList("shop-buy-btn");
            if (!canAfford || _lockMessage != null || CrystalWallet.Busy)   // Busy: a server charge is in flight
            {
                buyBtn.SetEnabled(false);
                buyBtn.AddToClassList("shop-buy-btn--disabled");
            }
            footer.Add(buyBtn);

            card.Add(footer);
            return card;
        }

        private VisualElement MakeIAPTierCard(
            string name,
            string desc,
            string priceText,
            Action onBuy)
        {
            var card = new VisualElement();
            card.AddToClassList("shop-tier-card");

            var header = new VisualElement();
            header.AddToClassList("shop-tier-card__header");

            var nameLabel = new Label(name);
            nameLabel.AddToClassList("shop-tier-card__name");
            header.Add(nameLabel);
            card.Add(header);

            var descLabel = new Label(desc);
            descLabel.AddToClassList("shop-tier-card__desc");
            card.Add(descLabel);

            var footer = new VisualElement();
            footer.AddToClassList("shop-tier-card__footer");

            var costLabel = new Label(priceText);
            costLabel.AddToClassList("shop-tier-card__cost");
            footer.Add(costLabel);

#if UNITY_PURCHASING
            bool iapReady = IAPService.Instance?.IsInitialized ?? false;
            var buyBtn = new Button(onBuy) { text = iapReady ? Loc.Ui("Buy") : "..." };
            buyBtn.AddToClassList("shop-buy-btn");
            buyBtn.AddToClassList("shop-buy-btn--iap");
            if (!iapReady)
            {
                buyBtn.SetEnabled(false);
                buyBtn.AddToClassList("shop-buy-btn--disabled");
            }
            footer.Add(buyBtn);
#else
            var comingSoon = new Label(Loc.Ui("Coming Soon"));
            comingSoon.AddToClassList("shop-tier-card__cost");
            comingSoon.style.color = new UnityEngine.UIElements.StyleColor(new UnityEngine.Color(0.5f, 0.5f, 0.5f));
            footer.Add(comingSoon);
#endif

            card.Add(footer);
            return card;
        }

        // ── Utilities ─────────────────────────────────────────────────────────

        private static string FormatDuration(TimeSpan ts)
        {
            if (ts.TotalHours >= 1)
                return $"{(int)ts.TotalHours}h {ts.Minutes}m";
            return $"{ts.Minutes}m {ts.Seconds}s";
        }
    }
}
