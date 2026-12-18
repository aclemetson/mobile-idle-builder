using System;
using Unity.Entities;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The Cyclotron Kick minigame (docs/agents/tasks/archive/feature-cyclotron-kick.md): a drawer button, unlocked at
    /// the second prestige, opens a card with three steps:
    ///  - <b>intro</b>: the description, time until the next run, the boost running (if any), Start, and
    ///    the two Insight upgrades (Longer Boost, Faster Recharge);
    ///  - <b>play</b>: a 30 s <see cref="CyclotronRun"/> drawn by <see cref="CyclotronView"/>; tap the view
    ///    as the particle crosses the gap;
    ///  - <b>result</b>: the energy reached, the entropy boost and the Insight it pays; Collect starts the
    ///    boost and banks the Insight (<see cref="CyclotronProgress.Collect"/>).
    /// Closing mid-run ends the run and still pays for the energy reached; closing on the result collects.
    ///
    /// It also keeps the <see cref="EntropyIncomeBoost"/> ECS singleton in step with the save's boost, so the
    /// income systems apply it and drop it the moment it runs out.
    ///
    /// Added to the HUD GameObject by <see cref="HUDController"/> (GetComponent ?? AddComponent), so no
    /// scene wiring is needed.
    /// </summary>
    public class CyclotronController : MonoBehaviour
    {
        const float MaxStep = 1f / 120f;   // physics sub-step, so a gap window is never jumped over

        enum Step { Closed, Intro, Play, Result }

        HUDController _hud;
        Button        _drawerButton;
        VisualElement _modal, _intro, _play, _result, _energyFill;
        Label         _introText, _status, _energyLabel, _timerLabel, _feedback, _resultText;
        int           _energyShown = -1, _secondsShown = -1;   // what the two play labels say; -1 = write them again
        Label         _insightLabel, _boostUpText, _cooldownUpText;
        Button        _start, _boostUp, _cooldownUp;
        CyclotronView _view;
        CyclotronRun  _run;
        Step          _step = Step.Closed;
        float         _feedbackLeft, _nextStatus;
        readonly System.Random _rng = new System.Random();
        readonly object _modalOwner = new();
        EntityManager _em;
        EntityQuery   _boostQuery;
        bool          _ecsReady;
        float         _syncedBoost = -1f;

        public bool IsOpen => _step != Step.Closed;

        public const string IntroDialogueId = "intro_cyclotron";

        /// <summary>
        /// Pure rule for the one-shot unlock intro: once the Cyclotron is unlocked, the first time no other
        /// dialogue is on screen, unless the player has already used it (a save from before the intro existed).
        /// </summary>
        public static bool ShouldPlayIntro(SaveData save, bool dialogueBusy) =>
            save != null && !save.cyclotronIntroSeen && CyclotronProgress.IsUnlocked(save) &&
            string.IsNullOrEmpty(save.cyclotronLastRunUtc) && !dialogueBusy;

        DialogueController _dialogue;

        void TryPlayIntro(SaveData save)
        {
            if (save == null || save.cyclotronIntroSeen) return;
            if (!string.IsNullOrEmpty(save.cyclotronLastRunUtc)) { save.cyclotronIntroSeen = true; return; } // already played it
            if (ECSLoadBridge.Instance == null || !ECSLoadBridge.Instance.SaveApplied) return;
            _dialogue ??= FindAnyObjectByType<DialogueController>();
            if (_dialogue == null || !ShouldPlayIntro(save, _dialogue.IsPlaying)) return;
            var dialogue = Resources.Load<DialogueDatabaseSO>("DialogueDatabase")?.Get(IntroDialogueId);
            if (dialogue == null) return;
            save.cyclotronIntroSeen = true;
            SaveManager.Instance?.SaveLocal();
            _dialogue.PlayDialogue(dialogue);
        }

        public void Init(VisualElement root, HUDController hud)
        {
            _hud          = hud;
            _drawerButton = root?.Q<Button>("btn-cyclotron");
            _modal        = root?.Q("cyclotron-modal");
            if (_drawerButton == null || _modal == null)
            {
                GameLogger.Warning("[Cyclotron] btn-cyclotron / cyclotron-modal missing from GameHUD.uxml; minigame disabled.");
                return;
            }

            _intro       = _modal.Q("cyclotron__intro");
            _play        = _modal.Q("cyclotron__play");
            _result      = _modal.Q("cyclotron__result");
            _introText   = _modal.Q<Label>("cyclotron__intro-text");
            _status      = _modal.Q<Label>("cyclotron__status");
            _start       = _modal.Q<Button>("cyclotron__start");
            _energyLabel = _modal.Q<Label>("cyclotron__energy");
            _timerLabel  = _modal.Q<Label>("cyclotron__timer");
            _energyFill  = _modal.Q("cyclotron__energy-fill");
            _feedback    = _modal.Q<Label>("cyclotron__feedback");
            _resultText  = _modal.Q<Label>("cyclotron__result-text");
            _view        = _modal.Q<CyclotronView>("cyclotron__view");
            _insightLabel   = _modal.Q<Label>("cyclotron__insight");
            _boostUpText    = _modal.Q<Label>("cyclotron__boost-upgrade-text");
            _cooldownUpText = _modal.Q<Label>("cyclotron__cooldown-upgrade-text");
            _boostUp        = _modal.Q<Button>("cyclotron__boost-upgrade");
            _cooldownUp     = _modal.Q<Button>("cyclotron__cooldown-upgrade");
            if (_boostUp != null)    _boostUp.clicked    += () => BuyUpgrade(CyclotronProgress.Upgrade.Boost);
            if (_cooldownUp != null) _cooldownUp.clicked += () => BuyUpgrade(CyclotronProgress.Upgrade.Cooldown);

            _drawerButton.clicked += Open;
            if (_start != null) _start.clicked += StartRun;
            var collect = _modal.Q<Button>("cyclotron__collect");
            if (collect != null) collect.clicked += CollectAndClose;
            var close = _modal.Q<Button>("cyclotron__close");
            if (close != null) close.clicked += Close;
            // Taps anywhere on the machine kick the particle; PointerDown so a fast tap isn't lost to a click.
            _view?.RegisterCallback<PointerDownEvent>(_ => OnTap());

            HUDController.SetElementVisible(_modal, false);
            HUDController.SetElementVisible(_drawerButton, false);
        }

        internal static string IntroText =>
            Loc.Ui("Kick the particle each time it crosses the vertical gap. Every good kick adds energy and " +
            "widens its orbit. The energy you reach in 30 s sets an entropy boost (x1.5 to x3 on everything " +
            "your factory earns) and pays Insight, which upgrades the cyclotron below.");

        void Update()
        {
            if (_modal == null) return;
            var save = SaveManager.Instance?.Current;
            bool loaded = ECSLoadBridge.Instance != null && ECSLoadBridge.Instance.IsLoaded;
            bool unlocked = loaded && CyclotronProgress.IsUnlocked(save);
            HUDController.SetElementVisible(_drawerButton, unlocked);
            if (loaded) SyncBoost(CyclotronProgress.BoostMultiplier(save, GameClock.UtcNow));
            if (unlocked) TryPlayIntro(save);

            if (unlocked && Time.unscaledTime >= _nextStatus)
            {
                _nextStatus = Time.unscaledTime + 1f;
                var now = GameClock.UtcNow;
                DrawerTile.SetCaption(_drawerButton, DrawerLabel(CyclotronProgress.CooldownLeft(save, now),
                                                 CyclotronProgress.BoostMultiplier(save, now),
                                                 CyclotronProgress.BoostLeft(save, now)));
                if (_step == Step.Intro) RefreshIntro(save);
            }

            if (_step != Step.Play || _run == null) return;

            float dt = Time.unscaledDeltaTime;
            while (dt > 0f && !_run.Done)
            {
                float step = Mathf.Min(dt, MaxStep);
                _run.Tick(step);
                dt -= step;
            }
            _view?.Animate(Time.unscaledDeltaTime);
            if (_energyFill != null) _energyFill.style.scale = new Scale(new Vector2(_run.Energy, 1f));   // scale skips layout
            int energy = Mathf.RoundToInt(_run.Energy * 100f), seconds = Mathf.CeilToInt(_run.TimeLeft);
            if (energy != _energyShown && _energyLabel != null) _energyLabel.text = Loc.Ui("Energy {0}%", energy);
            if (seconds != _secondsShown && _timerLabel != null) _timerLabel.text = $"{seconds}s";
            _energyShown  = energy;
            _secondsShown = seconds;
            if (_feedbackLeft > 0f)
            {
                _feedbackLeft -= Time.unscaledDeltaTime;
                if (_feedbackLeft <= 0f && _feedback != null) _feedback.text = "";
            }
            if (_run.Done) ShowResult();
        }

        /// <summary>
        /// "Cyclotron (x2.4 4m)" while a boost runs, else "Cyclotron (ready)" or the cooldown rounded up to
        /// the minute, "Cyclotron (42m)".
        /// </summary>
        internal static string DrawerLabel(TimeSpan cooldownLeft, float boost = 1f, TimeSpan boostLeft = default)
        {
            if (boost > 1f && boostLeft > TimeSpan.Zero)
                return Loc.Ui("Cyclotron ({0} {1}m)", FormatMult(boost), CeilMinutes(boostLeft));
            return cooldownLeft <= TimeSpan.Zero ? Loc.Ui("Cyclotron (ready)") : Loc.Ui("Cyclotron ({0}m)", CeilMinutes(cooldownLeft));
        }

        static int CeilMinutes(TimeSpan t) => (int)Math.Ceiling(t.TotalMinutes);

        /// <summary>Countdown for the card: "42m 05s".</summary>
        internal static string FormatLeft(TimeSpan left) => $"{(int)left.TotalMinutes}m {left.Seconds:00}s";

        /// <summary>"x2.4"; whole multipliers drop the decimal: "x3".</summary>
        internal static string FormatMult(float m) =>
            "x" + m.ToString(Math.Abs(m - Mathf.Round(m)) < 0.05f ? "0" : "0.0", System.Globalization.CultureInfo.InvariantCulture);

        static string FormatMinutes(double minutes) => Loc.Ui("{0:0} min", minutes);

        void Open()
        {
            var save = SaveManager.Instance?.Current;
            if (!CyclotronProgress.IsUnlocked(save)) return;
            _hud?.CloseMenuDrawer();
            ShowStep(Step.Intro);
            RefreshIntro(save);
            HUDController.SetElementVisible(_modal, true);
            UIInputBlocker.SetModal(_modalOwner, true);
        }

        void RefreshIntro(SaveData save)
        {
            if (_introText != null) _introText.text = IntroText;
            if (save == null) return;
            var now  = GameClock.UtcNow;
            var left = CyclotronProgress.CooldownLeft(save, now);
            if (_status != null)
                _status.text = StatusText(left, CyclotronProgress.CooldownMinutes(save), CyclotronProgress.BoostMinutes(save),
                                          CyclotronProgress.BoostMultiplier(save, now), CyclotronProgress.BoostLeft(save, now));
            if (_start != null)
            {
                _start.SetEnabled(left <= TimeSpan.Zero);
                _start.text = left <= TimeSpan.Zero ? Loc.Ui("Start run") : Loc.Ui("Ready in {0}", FormatLeft(left));
            }
            if (_insightLabel != null) _insightLabel.text = Loc.Ui("Insight: {0}", save.cyclotronInsight);
            RefreshUpgrade(save, CyclotronProgress.Upgrade.Boost,    _boostUpText,    _boostUp);
            RefreshUpgrade(save, CyclotronProgress.Upgrade.Cooldown, _cooldownUpText, _cooldownUp);
        }

        void RefreshUpgrade(SaveData save, CyclotronProgress.Upgrade u, Label text, Button button)
        {
            int level = CyclotronProgress.Level(save, u);
            bool maxed = CyclotronProgress.IsMaxed(save, u);
            if (text != null) text.text = UpgradeText(u, level);
            if (button == null) return;
            button.text = maxed ? Loc.Ui("Maxed") : Loc.Ui("{0} Insight", CyclotronProgress.UpgradeCost(u, level));
            button.SetEnabled(CyclotronProgress.CanUpgrade(save, u));
        }

        /// <summary>"Longer Boost (Lv 2): boost lasts 7 min -> 8 min"; at the cap just the current value.</summary>
        internal static string UpgradeText(CyclotronProgress.Upgrade u, int level)
        {
            bool boost = u == CyclotronProgress.Upgrade.Boost;
            double cur = boost ? CyclotronProgress.BoostMinutes(level) : CyclotronProgress.CooldownMinutes(level);
            if (level >= CyclotronProgress.MaxLevel(u))
                return boost ? Loc.Ui("Longer Boost (Lv {0}, max): boost lasts {1}", level, FormatMinutes(cur))
                             : Loc.Ui("Faster Recharge (Lv {0}, max): one run every {1}", level, FormatMinutes(cur));
            double next = boost ? CyclotronProgress.BoostMinutes(level + 1) : CyclotronProgress.CooldownMinutes(level + 1);
            return boost ? Loc.Ui("Longer Boost (Lv {0}): boost lasts {1} -> {2}", level, FormatMinutes(cur), FormatMinutes(next))
                         : Loc.Ui("Faster Recharge (Lv {0}): one run every {1} -> {2}", level, FormatMinutes(cur), FormatMinutes(next));
        }

        internal static string StatusText(TimeSpan left, double cooldownMinutes, double boostMinutes,
                                          float boost = 1f, TimeSpan boostLeft = default)
        {
            string s = left <= TimeSpan.Zero ? Loc.Ui("Ready to run")
                                             : Loc.Ui("Next run in {0} (one run every {1})", FormatLeft(left), FormatMinutes(cooldownMinutes));
            s += boost > 1f && boostLeft > TimeSpan.Zero
                ? "\n" + Loc.Ui("Boost active: {0} entropy for {1}", FormatMult(boost), FormatLeft(boostLeft))
                : "\n" + Loc.Ui("A run's boost lasts {0}", FormatMinutes(boostMinutes));
            return s;
        }

        void BuyUpgrade(CyclotronProgress.Upgrade u)
        {
            var save = SaveManager.Instance?.Current;
            if (!CyclotronProgress.TryUpgrade(save, u)) return;
            SaveManager.Instance.SaveLocal();
            RefreshIntro(save);
        }

        /// <summary>
        /// Writes the live boost into the <see cref="EntropyIncomeBoost"/> singleton (creating it the first
        /// time) whenever it changes, so the income systems start and stop applying it on the same frame.
        /// </summary>
        void SyncBoost(float cyclotronMult)
        {
            // The singleton is the whole live income multiplier: the Cyclotron boost times the ad-free bonus (#503).
            float mult = AdFree.CombinedIncomeMultiplier(SaveManager.Instance?.Current, cyclotronMult);
            if (!_ecsReady)
            {
                var world = World.DefaultGameObjectInjectionWorld;
                if (world == null || !world.IsCreated) return;
                _em = world.EntityManager;
                _boostQuery = _em.CreateEntityQuery(ComponentType.ReadWrite<EntropyIncomeBoost>());
                _ecsReady = true;
            }
            if (_boostQuery.IsEmptyIgnoreFilter)
            {
                var e = _em.CreateEntity(typeof(EntropyIncomeBoost));
                _em.SetName(e, "EntropyIncomeBoost");
                _syncedBoost = -1f;
            }
            if (Mathf.Approximately(mult, _syncedBoost)) return;
            _boostQuery.SetSingleton(new EntropyIncomeBoost { Mult = mult });
            _syncedBoost = mult;
        }

        void StartRun()
        {
            var save = SaveManager.Instance?.Current;
            if (!CyclotronProgress.TryStartRun(save, GameClock.UtcNow)) { RefreshIntro(save); return; }
            SaveManager.Instance?.SaveLocal();
            _run = new CyclotronRun();
            _energyShown = _secondsShown = -1;
            if (_view != null) _view.Run = _run;
            if (_feedback != null) _feedback.text = Loc.Ui("Tap as it crosses the gap!");
            _feedbackLeft = 2f;
            ShowStep(Step.Play);
        }

        void OnTap()
        {
            if (_step != Step.Play || _run == null || _run.Done) return;
            var kick = _run.Tap();
            _view?.Flash(kick == CyclotronRun.Kick.Miss);
            if (kick == CyclotronRun.Kick.Miss) Sfx.Play(SfxId.Deny);
            else Sfx.Play(SfxId.Tap, pitch: kick == CyclotronRun.Kick.Perfect ? 1.25f + 0.05f * Mathf.Min(_run.Combo, 6) : 1f);
            if (_feedback != null)
            {
                _feedback.text = kick switch
                {
                    CyclotronRun.Kick.Perfect => _run.Combo > 1 ? Loc.Ui("Perfect! x{0}", _run.Combo) : Loc.Ui("Perfect!"),
                    CyclotronRun.Kick.Good    => Loc.Ui("Kick"),
                    _                         => Loc.Ui("Mistimed"),
                };
                _feedbackLeft = 0.8f;
            }
        }

        void ShowResult()
        {
            if (_run == null) return;
            ShowStep(Step.Result);
            // The charge-up and collision whoom, pitched by the boost tier it earned (x1.5 low .. x3 high).
            Sfx.Play(SfxId.CyclotronKick, pitch: CyclotronKickPitch(CyclotronProgress.MultiplierFor(_run.Energy)));
            if (_resultText != null)
                _resultText.text = ResultText(_run.Energy, _run.Kicks, _run.Perfects,
                                              CyclotronProgress.BoostMinutes(SaveManager.Instance?.Current));
        }

        /// <summary>Pitch of the result whoom: 0.9 at a x1.5 boost up to 1.2 at x3. Pure.</summary>
        internal static float CyclotronKickPitch(float multiplier) => 0.9f + 0.2f * Mathf.Clamp(multiplier - 1.5f, 0f, 1.5f);

        internal static string ResultText(float energy, int kicks, int perfects, double boostMinutes) =>
            Loc.Ui("Collision at {0}% energy ({1|# kick|# kicks}, {2} perfect).", Mathf.RoundToInt(energy * 100f), kicks, perfects) + "\n" +
            Loc.Ui("{0} entropy for {1} and +{2} Insight.", FormatMult(CyclotronProgress.MultiplierFor(energy)),
                   FormatMinutes(boostMinutes), CyclotronProgress.InsightFor(energy));

        void CollectAndClose()
        {
            var save = SaveManager.Instance?.Current;
            if (_run != null && save != null)
            {
                CyclotronProgress.Collect(save, _run.Energy, _rng.NextDouble(), GameClock.UtcNow,
                                          out float mult, out int insight, out int crystals);
                SaveManager.Instance.SaveLocal();
                SyncBoost(mult);
                TelemetryService.Instance?.RecordCyclotron(_run.Energy, _run.Kicks, _run.Perfects, mult, crystals);
                string boostText = FormatMinutes(CyclotronProgress.BoostMinutes(save));
                string msg = crystals > 0
                    ? Loc.Ui("Cyclotron: {0} entropy for {1}, +{2} Insight, +{3} crystals", FormatMult(mult), boostText, insight, crystals)
                    : Loc.Ui("Cyclotron: {0} entropy for {1}, +{2} Insight", FormatMult(mult), boostText, insight);
                _hud?.ShowNotification("⚛", msg);
            }
            _run = null;
            Hide();
        }

        /// <summary>X / Android back. Mid-run it ends the run (still paid); on the result it collects.</summary>
        public void Close()
        {
            switch (_step)
            {
                case Step.Play:   ShowResult(); break;          // ends early; the result step pays
                case Step.Result: CollectAndClose(); break;
                default:          Hide(); break;
            }
        }

        void Hide()
        {
            _step = Step.Closed;
            if (_view != null) _view.Run = null;
            HUDController.SetElementVisible(_modal, false);
            UIInputBlocker.SetModal(_modalOwner, false);
        }

        void ShowStep(Step step)
        {
            _step = step;
            HUDController.SetElementVisible(_intro,  step == Step.Intro);
            HUDController.SetElementVisible(_play,   step == Step.Play);
            HUDController.SetElementVisible(_result, step == Step.Result);
        }

        void OnDisable() => UIInputBlocker.SetModal(_modalOwner, false);
    }
}
