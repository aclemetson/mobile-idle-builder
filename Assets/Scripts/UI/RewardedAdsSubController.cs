using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// View layer for the "Free Rewards" panel: one row per rewarded-ad placement (DoubleOffline is
    /// excluded here — it is offered inline on the idle-return modal). Sits as a sibling component on the
    /// HUD GameObject and is driven via Init/Refresh like the other HUD sub-controllers. All reward and
    /// limit logic lives in AdService; this controller only renders and forwards clicks.
    /// </summary>
    public class RewardedAdsSubController : MonoBehaviour
    {
        // Placements surfaced in the panel, in display order (DoubleOffline handled by the idle modal).
        static readonly AdPlacement[] PanelPlacements =
        {
            AdPlacement.EntropySurge,
            AdPlacement.IdleRateBoostShort,
            AdPlacement.IdleRateBoost,
            AdPlacement.SpeedBoost,
            AdPlacement.TimeWarp,
            AdPlacement.Crystals,
        };

        HUDController _hud;
        VisualElement _panel;
        VisualElement _rows;
        Label         _info;

        // Rows whose text changes while the panel is open (cooldown countdown, reward preview).
        readonly System.Collections.Generic.List<(AdPlacement placement, Label desc, Button btn)> _liveRows = new();

        public void Init(VisualElement root, HUDController hud)
        {
            _hud   = hud;
            _panel = root.Q("rewards-panel");
            _rows  = root.Q("rewards-rows");
            _info  = root.Q<Label>("rewards-info");

            if (_panel == null)
                GameLogger.Warning("[Ads] rewards-panel not found in GameHUD.uxml — Free Rewards panel will not display.");

            // Once a second: tick the cooldown countdowns and the entropy reward previews (income and net worth move).
            _rows?.schedule.Execute(UpdateLiveRows).Every(1000);
        }

        /// <summary>Rebuilds the panel rows from current AdService state.</summary>
        public void Refresh()
        {
            if (_rows == null) return;
            _rows.Clear();
            _liveRows.Clear();

            var ads = AdService.Instance;
            bool testMode = ads != null && ads.IsTestMode;

            // Dev builds only: open the LevelPlay Test Suite to verify mediation on a device without
            // registering advertising IDs. Not compiled into production builds, and hidden in ad test
            // mode (no ad network is running then).
            if (FeatureFlags.IsDevBuild && !testMode)
            {
                var testBtn = new Button { text = "🧪 Launch Ad Test Suite" };   // loc:dev
                testBtn.AddToClassList("craft-btn");
                testBtn.clicked += () => AdService.Instance?.LaunchTestSuite();
                _rows.Add(testBtn);
            }

            if (_info != null)
            {
                _info.text = (ads != null && FeatureFlags.AdsEnabled)
                    ? (ads.IsSimulated
                        ? Loc.Ui("SIMULATED ADS: a countdown stands in for each ad. Limited per day.")
                        : testMode
                        ? Loc.Ui("TEST ADS: no real ads are shown. Limited per day.")
                        : Loc.Ui("Watch a short ad for a bonus. Limited per day."))
                    : Loc.Ui("Free rewards are currently unavailable.");
                string lockMsg = BoostLock.Message(SaveManager.Instance?.Current, GameClock.UtcNow);
                if (lockMsg != null) _info.text += "\n" + Loc.Ui("{0}. One boost at a time.", lockMsg);
            }

            foreach (var placement in PanelPlacements)
            {
                var def      = AdRewardCalculator.Def(placement);
                int remaining = ads?.Remaining(placement) ?? 0;
                bool canWatch = ads != null && ads.CanWatch(placement);

                var row = new VisualElement();
                row.AddToClassList("upgrade-row");
                if (remaining <= 0) row.AddToClassList("upgrade-row--maxed");

                var nameLabel = new Label(Loc.Data(def.Name));
                nameLabel.AddToClassList("recipe-name");
                row.Add(nameLabel);

                var descLabel = new Label(Loc.Ui("{0}   ({1}/{2} left today)", Loc.Data(def.Description), remaining, def.DailyCap));
                descLabel.AddToClassList("recipe-inputs");
                row.Add(descLabel);

                var watchBtn = new Button { text = remaining > 0 ? Loc.Ui("▶ Watch") : Loc.Ui("Maxed") };
                watchBtn.AddToClassList("craft-btn");
                watchBtn.SetEnabled(canWatch);

                // Every row is live: cooldowns, income previews and the boost-lock countdown tick.
                _liveRows.Add((placement, descLabel, watchBtn));
                ApplyLiveText(placement, descLabel, watchBtn);

                var captured = placement;
                watchBtn.clicked += () => OnWatchPressed(captured);
                row.Add(watchBtn);

                _rows.Add(row);
            }
        }

        void UpdateLiveRows()
        {
            if (_panel == null || _panel.resolvedStyle.display == DisplayStyle.None) return;
            foreach (var (placement, desc, btn) in _liveRows)
                ApplyLiveText(placement, desc, btn);
        }

        static string SurgeRowText(long entropy, long crystals, float crystalChance)
        {
            int pct = Mathf.RoundToInt(crystalChance * 100f);
            return Loc.Ui("+{0} entropy ({1}%) or {2} crystals ({3}%)", NumberFormat.Compact(entropy), 100 - pct, crystals, pct);
        }

        static void ApplyLiveText(AdPlacement placement, Label desc, Button btn)
        {
            var ads = AdService.Instance;
            var def = AdRewardCalculator.Def(placement);
            int remaining = ads?.Remaining(placement) ?? 0;
            var cooldown  = ads?.CooldownRemaining(placement) ?? System.TimeSpan.Zero;
            var locked    = ads?.BoostLockRemaining(placement) ?? System.TimeSpan.Zero;

            string reward = def.Kind switch
            {
                AdRewardKind.SurgeRoll when ads != null && ads.SurgePaysMoney =>   // the crew world pays dollars (C9)
                    Loc.Ui("+${0} ({1}%) or {2} crystals ({3}%)", NumberFormat.Compact(ads.PreviewSurgeAmount()),
                           100 - Mathf.RoundToInt(AdRewardCalculator.SurgeCrystalChance(SaveManager.Instance?.Current) * 100f), def.CrystalAmount,
                           Mathf.RoundToInt(AdRewardCalculator.SurgeCrystalChance(SaveManager.Instance?.Current) * 100f)),
                AdRewardKind.Entropy when ads != null && ads.SurgePaysMoney =>
                    Loc.Ui("+${0} ({1:0}% of this run's earnings)", NumberFormat.Compact(ads.PreviewSurgeAmount()), def.NetWorthFraction * 100f),
                AdRewardKind.SurgeRoll when ads != null =>
                    SurgeRowText(ads.PreviewEntropyReward(), def.CrystalAmount,
                                 AdRewardCalculator.SurgeCrystalChance(SaveManager.Instance?.Current)),
                AdRewardKind.Entropy when ads != null =>
                    Loc.Ui("+{0} entropy ({1:0}% of net worth, min {2})", NumberFormat.Compact(ads.PreviewEntropyReward()), def.NetWorthFraction * 100f, NumberFormat.Compact(def.MinimumFloor)),
                _ => Loc.Data(def.Description),
            };
            bool capped = AdRewardCalculator.HasDailyCap(placement);
            desc.text = capped ? Loc.Ui("{0}   ({1}/{2} left today)", reward, remaining, def.DailyCap) : reward;

            if (capped && remaining <= 0)        btn.text = Loc.Ui("Maxed");
            else if (locked > System.TimeSpan.Zero)   btn.text = Loc.Ui("Boost active {0}", BoostLock.FormatLeft(locked));
            else if (cooldown > System.TimeSpan.Zero) btn.text = Loc.Ui("Ready in {0}", AdService.FormatCooldown(cooldown));
            else                                 btn.text = ads != null && ads.SkipsAds ? Loc.Ui("Claim") : Loc.Ui("▶ Watch");
            btn.SetEnabled(ads != null && ads.CanWatch(placement));
        }

        void OnWatchPressed(AdPlacement placement)
        {
            var ads = AdService.Instance;
            if (ads == null) return;

            ads.Show(placement, result =>
            {
                if (result.Granted)
                    _hud?.ShowNotification("🎬", Loc.Ui("Reward: {0}", result.Message));
                else if (!string.IsNullOrEmpty(result.Message))
                    _hud?.ShowNotification("▶", result.Message);
                Refresh();
            });
        }
    }
}
