using System;
using System.Collections;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>Outcome of an attempt to show a rewarded ad.</summary>
    public enum AdShowOutcome
    {
        Granted,           // ad watched and reward applied
        AtDailyCap,        // this placement's daily limit is reached
        Disabled,          // ads.enabled flag is off
        NotReady,          // no ad cached / provider not ready
        Declined,          // user dismissed the ad without earning the reward
        NoSave,            // SaveManager not ready
        NothingToCollect,  // reward would have been empty (e.g. TimeWarp with no production)
        OnCooldown,        // this placement's cooldown has not run out yet (Entropy Surge)
        BoostActive,       // a timed boost is running; no other boost may start (BoostLock)
    }

    /// <summary>Result handed back to the UI after a show attempt.</summary>
    public struct AdShowResult
    {
        public AdShowOutcome Outcome;
        public AdPlacement   Placement;
        public string        Message;     // human-friendly summary for a toast
        public bool Granted => Outcome == AdShowOutcome.Granted;
    }

    /// <summary>
    /// Owns rewarded-ad presentation and reward granting. Talks to an <see cref="IAdProvider"/> (real
    /// LevelPlay on device, <see cref="MockAdProvider"/> in Editor/CI), enforces per-placement daily caps
    /// via <see cref="AdRewardCalculator"/>, and grants rewards through the same infrastructure the
    /// premium shop uses (ECSLoadBridge / SaveData), so no new currency plumbing is introduced.
    ///
    /// Created by <see cref="PremiumServicesBootstrap"/>; persists across scenes alongside the other
    /// premium-economy singletons. Gated by the <c>ads.enabled</c> remote kill-switch.
    /// </summary>
    public class AdService : SingletonMonoBehaviour<AdService>
    {
        protected override bool PersistAcrossScenes => true;

        IAdProvider _provider;
        bool        _initStarted;

        /// <summary>Exposed for tests so reward/limit logic can run against the mock without a device.</summary>
        public IAdProvider Provider => _provider;

        // ── Lifecycle ─────────────────────────────────────────────────────────

        IEnumerator Start()
        {
            while (SplashScreenController.LogoPlaying) yield return null;   // SDK init makes the logo video stutter

            if (!FeatureFlags.AdsEnabled)
            {
                GameLogger.Info("[Ads] Disabled by feature flag — provider not initialised.");
                yield break;
            }
            EnsureProvider();
        }

        void EnsureProvider()
        {
            if (_initStarted) return;
            _initStarted = true;

            _provider = CreateProvider(FeatureFlags.AdsMode);
            _ = InitProviderAsync();
        }

        /// <summary>
        /// Picks the ad provider once, at startup, from <c>ads.mode</c>. Empty and simulated (dev and QA builds only)
        /// never touch an ad network. Real: a device build with the LevelPlay SDK shows real ads, and the
        /// Editor/CI use the instant mock. Changing the flag takes effect on the next launch.
        /// </summary>
        internal static IAdProvider CreateProvider(AdsMode mode)
        {
            if (mode == AdsMode.Empty)     return new TestAdProvider();
            if (mode == AdsMode.Simulated) return new SimulatedAdProvider(FeatureFlags.AdsSimulatedSeconds);
#if LEVELPLAY_ADS && !UNITY_EDITOR
            return new LevelPlayAdProvider();
#else
            return new MockAdProvider();
#endif
        }

        /// <summary>True when no ad network is running (empty or simulated ads). The UI labels them as such.</summary>
        public bool IsTestMode => _provider is TestAdProvider || IsSimulated;

        /// <summary>True when ads are the simulated countdown.</summary>
        public bool IsSimulated => _provider is SimulatedAdProvider;

        /// <summary>
        /// Asks for iOS App Tracking Transparency consent (no-op elsewhere). A seam so tests can see the order.
        /// </summary>
        internal static Func<System.Threading.Tasks.Task> RequestTrackingConsent = AdConsent.RequestIfNeededAsync;

        /// <summary>
        /// Waits for the player's privacy answer (f2). AdService can start while the first-launch card is still
        /// open on the loading screen; without this wait LevelPlay would init on the "undecided" default and the
        /// iOS tracking prompt would be skipped for the whole session.
        /// </summary>
        internal static Func<System.Threading.Tasks.Task> WaitForPrivacyChoice = PrivacyConsent.WhenSettledAsync;

        System.Threading.Tasks.Task InitProviderAsync()
            => InitProviderAsync(_provider, RequestTrackingConsent, WaitForPrivacyChoice);

        /// <summary>
        /// Asks for tracking consent, then starts <paramref name="provider"/> and caches the first ad. Consent is
        /// asked here for every provider, not only inside LevelPlay's init: TestFlight builds run the development
        /// environment with empty ads (TestAdProvider), so the prompt never appeared there and could not be
        /// checked before release (#176). Asking first also keeps LevelPlay's rule (consent before SDK init); its
        /// own call then returns at once because the status is no longer undetermined.
        /// </summary>
        internal static async System.Threading.Tasks.Task InitProviderAsync(IAdProvider provider,
                                                                          Func<System.Threading.Tasks.Task> requestConsent,
                                                                          Func<System.Threading.Tasks.Task> waitForPrivacy = null)
        {
            // The privacy answer first: it decides whether the tracking prompt is shown at all (AdConsent).
            if (waitForPrivacy != null) await waitForPrivacy();

            try
            {
                if (requestConsent != null) await requestConsent();
            }
            catch (Exception e)
            {
                GameLogger.Warning($"[Ads] Tracking consent request failed: {e.Message}");
            }

            try
            {
                await provider.InitializeAsync();
                provider.LoadRewarded();
            }
            catch (Exception e)
            {
                GameLogger.Warning($"[Ads] Provider init failed: {e.Message}");
            }
        }

        /// <summary>Test seam: inject a provider directly (e.g. a configured MockAdProvider).</summary>
        public void SetProviderForTest(IAdProvider provider)
        {
            _provider    = provider;
            _initStarted = true;
        }

        /// <summary>
        /// Opens the ad network's integration Test Suite (dev builds only: the provider enables it under
        /// FeatureFlags.IsDevBuild). Use it on a device to load/show test rewarded ads and
        /// verify mediation without registering advertising IDs.
        /// </summary>
        public void LaunchTestSuite()
        {
            EnsureProvider();
            _provider?.LaunchTestSuite();
        }

        // ── Public query API (for the UI) ─────────────────────────────────────

        /// <summary>True when ads are enabled and a rewarded ad can currently be shown.</summary>
        public bool IsReady => SkipsAds || (EnsureProviderIfEnabled() && _provider != null && _provider.IsRewardedReady);

        /// <summary>
        /// The player owns the ad-free purchase (#503): every reward is granted without playing an ad, so neither
        /// the ads flag nor a loaded ad is needed.
        /// </summary>
        public bool SkipsAds => AdFree.Owned(SaveManager.Instance?.Current);

        /// <summary>
        /// Start() only sees the flag value cached from the previous launch; the fresh Remote Config fetch
        /// lands seconds later. Without this, switching ads on in the dashboard took two launches to work.
        /// Every query path calls it, so the provider starts the first time the flag reads true.
        /// </summary>
        bool EnsureProviderIfEnabled()
        {
            if (!FeatureFlags.AdsEnabled) return false;
            EnsureProvider();
            return true;
        }

        public int Remaining(AdPlacement p)
        {
            var save = SaveManager.Instance?.Current;
            if (save == null) return 0;
            AdRewardCalculator.ApplyDailyReset(save, GameClock.UtcNow);
            return AdRewardCalculator.Remaining(save, p);
        }

        /// <summary>True if the player may watch this placement right now (enabled, ready, under cap, cooled down).</summary>
        public bool CanWatch(AdPlacement p)
        {
            if (!IsReady) return false;
            if (CooldownRemaining(p) > TimeSpan.Zero) return false;
            if (BoostLockRemaining(p) > TimeSpan.Zero) return false;
            return Remaining(p) > 0;
        }

        /// <summary>Time left on the placement's cooldown (zero when ready or the placement has none).</summary>
        public TimeSpan CooldownRemaining(AdPlacement p)
        {
            var save = SaveManager.Instance?.Current;
            return save == null ? TimeSpan.Zero : AdRewardCalculator.CooldownRemaining(save, p, GameClock.UtcNow);
        }

        /// <summary>Time until the one-boost-at-a-time lock lifts for this placement; zero when it may be watched.</summary>
        public TimeSpan BoostLockRemaining(AdPlacement p)
        {
            var save = SaveManager.Instance?.Current;
            var now  = GameClock.UtcNow;
            return BoostLock.BlocksAd(save, p, now) ? BoostLock.Remaining(save, now) : TimeSpan.Zero;
        }

        /// <summary>
        /// The player turned down the offer ("No thanks"): restart the placement's cooldown so it is offered
        /// again one cooldown later. Does not use up a daily watch. Saved so a relaunch does not re-offer.
        /// </summary>
        public void DeclineOffer(AdPlacement p)
        {
            var save = SaveManager.Instance?.Current;
            if (save == null) return;
            AdRewardCalculator.RestartCooldown(save, p, GameClock.UtcNow);
            SaveManager.Instance.SaveLocal();
        }

        /// <summary>
        /// What the Entropy Surge's entropy roll would pay right now: 10% of the live net worth (the save's
        /// snapshot only refreshes on save, so it lags and the preview would not match the grant).
        /// </summary>
        public long PreviewEntropyReward() =>
            AdRewardCalculator.CalcEntropyReward(
                ECSLoadBridge.Instance?.LiveNetWorth ?? SaveManager.Instance?.Current?.lastKnownNetWorth ?? 0f);

        /// <summary>
        /// C9: in the crew world entropy buys nothing, so the Entropy Surge and the entropy ad pay money there. Owner 2026-12-10: the share
        /// is of the crew world's own worth, its lifetime money this run, not of the whole net worth (every world's entropy converted at
        /// <c>crew_prestige_conv</c> paid $10M against a far smaller crew world).
        /// </summary>
        public bool SurgePaysMoney => WorldGate.IsCrewWorld(WorldGate.ActiveWorldId());

        /// <summary>The amount the surge's entropy roll would pay now, in the live world's currency (money in the crew world).</summary>
        public long PreviewSurgeAmount() => SurgePaysMoney ? CrewSurgeMoney(LifetimeMoney()) : PreviewEntropyReward();

        /// <summary>
        /// The $ the surge pays in the crew world: the surge's net-worth share (10%) of <paramref name="lifetimeMoney"/>, the money the
        /// crew world has earned this run, rounded up, at least $1.
        /// </summary>
        internal static long CrewSurgeMoney(double lifetimeMoney)
        {
            // The fraction is a float (0.1f = 0.100000001): round it so 10% of $100,000 is $10,000, not $10,001 after the ceiling.
            double fraction = Math.Round((double)AdRewardCalculator.Def(AdPlacement.EntropySurge).NetWorthFraction, 6);
            double share = Math.Max(0d, lifetimeMoney) * fraction;
            return double.IsNaN(share) ? 1L : Math.Max(1L, (long)Math.Ceiling(Math.Min(share, long.MaxValue / 2d)));
        }

        /// <summary>The crew world's lifetime money this run: live from ECS, else from the save.</summary>
        static double LifetimeMoney() =>
            ECSLoadBridge.Instance?.LiveLifetimeMoney ?? SaveManager.Instance?.Current?.currentRun?.lifetimeMoney ?? 0d;

        /// <summary>Pays crew money into the live wallet, or into the save while ECS is not up (C9).</summary>
        static void PayMoney(SaveData save, double amount)
        {
            var bridge = ECSLoadBridge.Instance;
            if (bridge != null && bridge.IsLoaded) bridge.AddMoney(amount);
            else OfflineCollectionService.AddMoney(save, amount);
        }

        // ── Show / grant ──────────────────────────────────────────────────────

        /// <summary>
        /// Shows a rewarded ad for a standard placement (everything except DoubleOffline, which needs the
        /// pending idle result — use <see cref="ShowDoubleOffline"/>). On reward, applies the grant,
        /// increments the daily counter, and saves. <paramref name="onDone"/> always fires exactly once.
        /// </summary>
        public void Show(AdPlacement p, Action<AdShowResult> onDone)
        {
            if (p == AdPlacement.DoubleOffline)
            {
                GameLogger.Warning("[Ads] DoubleOffline must be shown via ShowDoubleOffline().");
                Finish(onDone, new AdShowResult { Outcome = AdShowOutcome.NothingToCollect, Placement = p });
                return;
            }
            ShowInternal(p, null, onDone);
        }

        /// <summary>Shows the "double your offline earnings" ad, re-granting <paramref name="pending"/>.</summary>
        public void ShowDoubleOffline(IdleCollectionResult pending, Action<AdShowResult> onDone)
        {
            if (pending == null || !pending.HasAnyOutput)
            {
                Finish(onDone, new AdShowResult
                {
                    Outcome = AdShowOutcome.NothingToCollect, Placement = AdPlacement.DoubleOffline,
                    Message = Loc.Ui("Nothing to double."),
                });
                return;
            }
            ShowInternal(AdPlacement.DoubleOffline, pending, onDone);
        }

        void ShowInternal(AdPlacement p, IdleCollectionResult doubleOfflineResult, Action<AdShowResult> onDone)
        {
            var save = SaveManager.Instance?.Current;
            if (save == null) { Finish(onDone, Fail(p, AdShowOutcome.NoSave, Loc.Ui("Save not ready."))); return; }

            bool skipAd = SkipsAds;
            if (!skipAd && !EnsureProviderIfEnabled()) { Finish(onDone, Fail(p, AdShowOutcome.Disabled, Loc.Ui("Ads are disabled."))); return; }

            AdRewardCalculator.ApplyDailyReset(save, GameClock.UtcNow);
            if (AdRewardCalculator.IsAtCap(save, p))
            {
                Finish(onDone, Fail(p, AdShowOutcome.AtDailyCap, Loc.Ui("Daily limit reached — come back tomorrow.")));
                return;
            }
            var cooldown = AdRewardCalculator.CooldownRemaining(save, p, GameClock.UtcNow);
            if (cooldown > TimeSpan.Zero)
            {
                Finish(onDone, Fail(p, AdShowOutcome.OnCooldown, Loc.Ui("Ready again in {0}.", FormatCooldown(cooldown))));
                return;
            }
            if (BoostLock.BlocksAd(save, p, GameClock.UtcNow))
            {
                Finish(onDone, Fail(p, AdShowOutcome.BoostActive, BoostLock.Message(save, GameClock.UtcNow) + "."));
                return;
            }
            if (!skipAd && (_provider == null || !_provider.IsRewardedReady))
            {
                Finish(onDone, Fail(p, AdShowOutcome.NotReady, Loc.Ui("No ad available right now.")));
                return;
            }

            // The surge is priced now, before the ad, so the player gets the amount the card showed (in $ in the crew world).
            long quoted = AdRewardCalculator.Def(p).Kind == AdRewardKind.SurgeRoll ? PreviewSurgeAmount() : 0;

            void OnAdFinished(bool earned)
            {
                if (!earned)
                {
                    _provider?.LoadRewarded();
                    TelemetryService.Instance?.RecordAdReward(p.ToString(), granted: false, adFree: skipAd);
                    Finish(onDone, Fail(p, AdShowOutcome.Declined, Loc.Ui("Ad skipped — no reward.")));
                    return;
                }

                bool granted = GrantReward(save, p, doubleOfflineResult, quoted, out string message);
                if (!skipAd) _provider?.LoadRewarded();
                TelemetryService.Instance?.RecordAdReward(p.ToString(), granted, adFree: skipAd);

                if (!granted)
                {
                    Finish(onDone, Fail(p, AdShowOutcome.NothingToCollect, message ?? Loc.Ui("Nothing to collect.")));
                    return;
                }

                AdRewardCalculator.IncrementWatch(save, p);
                AdRewardCalculator.RecordWatch(save, p, GameClock.UtcNow);
                SaveManager.Instance.SaveLocal();
                Sfx.Play(SfxId.AdBoostOn);   // every ad reward is a power-up; its end sounds via SfxWatchers
                Finish(onDone, new AdShowResult { Outcome = AdShowOutcome.Granted, Placement = p, Message = message });
            }

            // Ad-free (#503): the reward without the ad. Cooldowns and caps still apply.
            if (skipAd) OnAdFinished(true);
            else        ShowMuted(_provider, OnAdFinished);
        }

        /// <summary>
        /// Shows an ad with the game's own sound off, from the tap until the ad closes or fails. iOS draws the ad over
        /// the game, and the SDK's pause stops the game loop but not the music.
        /// </summary>
        internal static void ShowMuted(IAdProvider provider, Action<bool> onClosed)
        {
            AudioListener.pause = true;
            try
            {
                provider.ShowRewarded(earned =>
                {
                    AudioListener.pause = false;   // before the callback: the reward plays a sound
                    onClosed(earned);
                });
            }
            catch
            {
                AudioListener.pause = false;
                throw;
            }
        }

        /// <summary>
        /// Applies a placement's reward to the live game state, reusing the premium-shop grant paths.
        /// Returns false (with no mutation that counts) when there is nothing to grant — e.g. a Time Warp
        /// while nothing is producing. Out <paramref name="message"/> is a toast-ready summary.
        /// </summary>
        bool GrantReward(SaveData save, AdPlacement p, IdleCollectionResult doubleOfflineResult, long quotedEntropy, out string message)
        {
            var def = AdRewardCalculator.Def(p);
            switch (def.Kind)
            {
                case AdRewardKind.Entropy:
                {
                    if (SurgePaysMoney)
                    {
                        long dollars = PreviewSurgeAmount();
                        PayMoney(save, dollars);
                        message = Loc.Ui("+${0:N0}", dollars);
                        return true;
                    }
                    long amount = PreviewEntropyReward();
                    save.currentRun.baseCurrency += amount;
                    ApplyEntropyToECS(amount);
                    message = Loc.Ui("+{0:N0} entropy", amount);
                    return true;
                }
                case AdRewardKind.SurgeRoll:
                {
                    if (AdRewardCalculator.SurgeRollsCrystals(UnityEngine.Random.value, save))
                    {
                        CrystalWallet.Credit(save, CrystalSource.AdSurge, "", def.CrystalAmount);
                        message = Loc.Ui("+{0} crystals", def.CrystalAmount);
                        return true;
                    }
                    if (SurgePaysMoney)
                    {
                        long dollars = quotedEntropy;   // already in $: PreviewSurgeAmount priced it in the crew world
                        PayMoney(save, dollars);
                        message = Loc.Ui("+${0:N0}", dollars);
                        return true;
                    }
                    save.currentRun.baseCurrency += quotedEntropy;
                    ApplyEntropyToECS(quotedEntropy);
                    message = Loc.Ui("+{0:N0} entropy", quotedEntropy);
                    return true;
                }
                case AdRewardKind.Crystals:
                {
                    CrystalWallet.Credit(save, CrystalSource.AdDrop, "", def.CrystalAmount);
                    message = Loc.Ui("+{0} crystals", def.CrystalAmount);
                    return true;
                }
                case AdRewardKind.SpeedBoost:
                {
                    save.speedBoostExpiryUtc = PremiumShopCalculator.CalcSpeedBoostExpiry(
                        save.speedBoostExpiryUtc, AdRewardCalculator.SpeedBoostDuration);
                    message = Loc.Ui("2x production for {0:F0} min", AdRewardCalculator.SpeedBoostDuration.TotalMinutes);
                    return true;
                }
                case AdRewardKind.IdleRateBoost:
                {
                    save.adsIdleBoostExpiryUtc = PremiumShopCalculator.CalcSpeedBoostExpiry(
                        save.adsIdleBoostExpiryUtc, TimeSpan.FromHours(def.DurationHours));
                    message = Loc.Ui("+50% idle collection for {0:F0}h", def.DurationHours);
                    return true;
                }
                case AdRewardKind.TimeWarp:
                {
                    return GrantTimeWarp(save, def.DurationHours, out message);
                }
                case AdRewardKind.DoubleOffline:
                {
                    return GrantDoubleOffline(save, doubleOfflineResult, out message);
                }
                default:
                    message = null;
                    return false;
            }
        }

        bool GrantTimeWarp(SaveData save, float hours, out string message)
        {
            // Refresh snapshot + currentRun from the live world, then compute what `hours` would yield.
            SaveManager.Instance.SaveLocal();
            var config   = GameBootstrap.Instance?.gameConfig;
            var upgrades = PersistentUpgradeService.Instance;
            var result   = OfflineCollectionService.ComputeForDuration(save, config, upgrades, hours * 3600f);

            if (result == null || !result.HasAnyOutput) { message = Loc.Ui("Nothing producing to bank."); return false; }

            long counted = ApplyCollectionResult(save, result, "time warp (ad)");
            message = Loc.Ui("Banked {0:F0}h of production", hours) + TaskSuffix(counted, OfflineCollectionService.TasksActiveHere(save));
            return true;
        }

        bool GrantDoubleOffline(SaveData save, IdleCollectionResult result, out string message)
        {
            if (result == null || !result.HasAnyOutput) { message = Loc.Ui("Nothing to double."); return false; }
            long counted = ApplyCollectionResult(save, result, "double offline");
            message = Loc.Ui("Offline earnings doubled!") + TaskSuffix(counted, OfflineCollectionService.TasksActiveHere(save));
            return true;
        }

        /// <summary>
        /// " (+40 task items)" when a reward counted toward the world tasks. While a task list is active here it
        /// also shows " (+0 task items)", so a reward that counted nothing says so (#535); otherwise empty.
        /// </summary>
        internal static string TaskSuffix(long counted, bool tasksActive = false) =>
            counted > 0 || tasksActive ? " " + Loc.Ui("(+{0:N0} task items)", Math.Max(0, counted)) : "";

        // ── ECS write-through helpers (mirror PremiumShopService) ──────────────

        void ApplyEntropyToECS(long amount)
        {
            var bridge = ECSLoadBridge.Instance;
            if (bridge == null || !bridge.IsLoaded) return;
            bridge.AddEntropy(amount);
        }

        /// <summary>Applies an idle-style result and returns how many items counted toward the world tasks.</summary>
        long ApplyCollectionResult(SaveData save, IdleCollectionResult result, string source)
        {
            var bridge = ECSLoadBridge.Instance;
            if (bridge != null && bridge.IsLoaded)
            {
                ApplyEntropyToECS(result.EntropyEarned);
                bridge.AddMoney(result.MoneyEarned, result.LifetimeExtra);   // crew world (C9); lifetime counts gross (C10b)
                bridge.AddInventoryItems(result.ItemsEarned);
                return OfflineCollectionService.CreditDemonDeliveries(save, result, source);
            }
            return OfflineCollectionService.ApplyResultToSave(save, result);
        }

        // ── Internals ─────────────────────────────────────────────────────────

        static AdShowResult Fail(AdPlacement p, AdShowOutcome outcome, string message)
            => new AdShowResult { Outcome = outcome, Placement = p, Message = message };

        static void Finish(Action<AdShowResult> onDone, AdShowResult result) => onDone?.Invoke(result);

        /// <summary>"12:05" for minutes:seconds left on a cooldown.</summary>
        public static string FormatCooldown(TimeSpan left)
        {
            if (left < TimeSpan.Zero) left = TimeSpan.Zero;
            int secs = (int)Math.Ceiling(left.TotalSeconds);
            return $"{secs / 60}:{secs % 60:00}";
        }
    }
}
