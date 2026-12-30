using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The Season panel (#642, owner 2026-12-23: its own menu, not a tab of Achievements): the drawer button
    /// <c>btn-season</c> (shown while <see cref="FeatureFlags.SeasonEnabled"/>), the panel <c>season-panel</c> with
    /// its list built by <see cref="SeasonPanelView"/>, Claim All, the red dot and the "task done" toast.
    /// While open, progress bars, counts and countdowns update in place twice a second; the list is rebuilt
    /// (scroll position kept) only when a stage completes, a tier is claimed or the day changes.
    /// Sits beside HUDController, which adds it, opens it and closes it with the other panels.
    /// </summary>
    [RequireComponent(typeof(HUDController))]
    public class SeasonPanelSubController : MonoBehaviour
    {
        const float TickSeconds = 0.5f;

        HUDController _hud;
        VisualElement _panel;
        ScrollView    _list;
        Button        _button, _claimAll, _close;
        SeasonService _hooked;
        List<Action>  _live = new();
        bool          _dirty;
        string        _builtDay = "";
        bool          _builtLive;
        float         _nextTick;

        public bool IsOpen => _panel != null && !_panel.ClassListContains("hidden");

        public void Init(VisualElement root, HUDController hud)
        {
            Cleanup();
            _hud      = hud;
            _panel    = root.Q("season-panel");
            _list     = root.Q<ScrollView>("season-list");
            _button   = root.Q<Button>("btn-season");
            _claimAll = root.Q<Button>("season-claim-all-btn");
            _close    = root.Q<Button>("btn-close-season");
            if (_claimAll != null) _claimAll.clicked += OnClaimAll;
            if (_close    != null) _close.clicked    += Close;
            UpdateButton();
        }

        void Cleanup()
        {
            if (_claimAll != null) _claimAll.clicked -= OnClaimAll;
            if (_close    != null) _close.clicked    -= Close;
            Unhook();
        }

        void OnDestroy() => Cleanup();

        static bool Shown => FeatureFlags.SeasonEnabled && SeasonService.Instance != null;

        static bool TutorialActive => SaveManager.Instance?.Current?.tutorial?.isActive ?? false;

        /// <summary>A tier is ready to claim (the red dot on the drawer row and the ≡ handle).</summary>
        public static bool RewardWaiting => Shown && !TutorialActive && SeasonService.Instance.ClaimableCount > 0;

        public void RegisterReminders(MenuReminderController reminders) =>
            reminders?.Register("btn-season", () => RewardWaiting, menuRow: true);

        /// <summary>Shows the panel (the caller closes other panels first).</summary>
        public void Open()
        {
            if (!Shown) return;
            Rebuild(keepScroll: false);
            HUDController.SetElementVisible(_panel, true);
            var svc = SeasonService.Instance;
            var def = svc.Definition;
            if (def != null && svc.State != null)
                TelemetryService.Instance?.RecordSeasonOpened(def.id, svc.IsLive ? svc.Day : 0, svc.IsLive ? svc.Week : 0,
                    SeasonRules.TierReached(def, svc.State.points), svc.State.points, svc.ClaimableCount, SeasonService.ItemRate(SaveManager.Instance?.Current));
        }

        void Close() => HUDController.SetElementVisible(_panel, false);

        void OnClaimAll()
        {
            SeasonService.Instance?.ClaimAll();
            Rebuild(keepScroll: true);
        }

        void Update()
        {
            if (Time.unscaledTime < _nextTick) return;
            _nextTick = Time.unscaledTime + TickSeconds;
            UpdateButton();
            ShowResultsIfDue();
            if (!IsOpen) return;
            if (!Shown) { Close(); return; }
            var svc = SeasonService.Instance;
            string today = SeasonRules.DayKey(GameClock.UtcNow);
            if (_dirty || today != _builtDay || svc.IsLive != _builtLive) { Rebuild(keepScroll: true); return; }
            foreach (var update in _live) update();
        }

        /// <summary>The drawer button follows the flag (the dev console can turn it on mid-session); hooks the service.</summary>
        void UpdateButton()
        {
            HUDController.SetElementVisible(_button, Shown);
            var svc = SeasonService.Instance;
            if (svc == null || svc == _hooked) return;
            Unhook();
            svc.OnChanged   += OnChanged;
            svc.OnStageDone += OnStageDone;
            svc.OnMessage += OnMessage;
            _hooked = svc;
        }

        void Unhook()
        {
            if (_hooked == null) return;
            _hooked.OnChanged   -= OnChanged;
            _hooked.OnStageDone -= OnStageDone;
            _hooked.OnMessage -= OnMessage;
            _hooked = null;
        }

        // A stage, a claim or a new definition changes the cards themselves: rebuild on the next tick.
        void OnChanged() => _dirty = true;

        void OnStageDone(SeasonRules.StageDone d)
        {
            if (TutorialActive) return;
            _hud?.ShowNotification("★", Loc.Ui("Season task done: +{0} points", d.points));
        }

        void OnMessage(string text) => _hud?.ShowNotification("★", text);

        /// <summary>
        /// The results card (#642 phase 2): at the first look after a season ends, where the player finished and what is
        /// still waiting on the track, with Claim all (the server pays; tiers stay claimable for 28 days after the end).
        /// </summary>
        void ShowResultsIfDue()
        {
            var svc = SeasonService.Instance;
            if (!Shown || TutorialActive || ConfirmPrompt.IsOpen || svc == null || !svc.ResultsDue) return;
            var def = svc.Definition;
            var st = svc.State;
            int tier = SeasonRules.TierReached(def, st.points);
            int waiting = svc.ClaimableCount;
            svc.MarkResultsShown();
            // The season's name goes in the message: the prompt's title is one short line.
            string message = Loc.Ui("{0} has ended", Loc.Data(def.name)) + ". "
                           + Loc.Ui("You reached tier {0} of {1} with {2} points.", tier, SeasonRules.TierCount(def), st.points.ToString("N0"));
            if (waiting > 0)
            {
                message += " " + Loc.Ui("{0} rewards are still waiting on the track.", waiting);
                ConfirmPrompt.Show(Loc.Ui("Season results"), message, Loc.Ui("Claim All"),
                    () => svc.ClaimAll(), cancelLabel: Loc.Ui("Later"), destructive: false);
            }
            else
            {
                ConfirmPrompt.Show(Loc.Ui("Season results"), message + " " + Loc.Ui("Thanks for playing it!"),
                    Loc.Ui("OK"), null, cancelLabel: Loc.Ui("Close"), destructive: false);
            }
        }

        void Rebuild(bool keepScroll)
        {
            if (_list == null) return;
            var offset = _list.scrollOffset;
            _list.Clear();
            _dirty = false;
            _builtDay = SeasonRules.DayKey(GameClock.UtcNow);
            _builtLive = SeasonService.Instance?.IsLive ?? false;
            var svc = SeasonService.Instance;
            _live = SeasonPanelView.Build(_list, svc, () => Rebuild(keepScroll: true));
            HUDController.SetElementVisible(_claimAll, svc != null && svc.ClaimableCount > 0);
            if (keepScroll) _list.schedule.Execute(() => _list.scrollOffset = offset);
        }
    }
}
