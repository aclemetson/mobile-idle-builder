using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Manages the settings slide-panel in the game HUD.
    /// Reads initial values from SettingsService on Open() and writes back on change.
    /// Wire-up: attach as a sibling MonoBehaviour to HUDController on the same GameObject.
    /// </summary>
    [RequireComponent(typeof(HUDController))]
    public class HUDSettingsSubController : MonoBehaviour
    {
        private VisualElement _panel;

        // Tabs (menu rethink 2026-12-10): General / Audio / Accessibility / Account, MenuTabs naming.
        internal const string TabPrefix = "settings";
        internal static readonly string[] Tabs = { "general", "audio", "accessibility", "account" };
        // Plus the one TelemetryCheckPanel adds in dev and QA builds; absent elsewhere, so lookups must allow null.
        private static readonly string[] AllTabs = { "general", "audio", "accessibility", "account", TelemetryCheckPanel.Tab };
        private VisualElement _tabBar;
        private readonly System.Collections.Generic.Dictionary<string, VisualElement> _pages = new();
        private string _tab = "general";

        private Slider _sliderMaster;
        private Slider _sliderSFX;
        private Slider _sliderMusic;

        private Button _btnQualityLow;
        private Button _btnQualityMedium;
        private Button _btnQualityHigh;

        private Toggle _toggleNotifications;

        private Slider _sliderPanSensitivity;
        private Toggle _toggleInvertTilt;
        private Toggle _toggleProgressBars;

        // Accessibility (p3)
        private VisualElement _root;
        private readonly Button[] _btnTextSize = new Button[TextSize.Steps];
        private readonly Action[] _onTextSize  = new Action[TextSize.Steps];
        private readonly Button[] _btnTextSpeed = new Button[TextSpeed.Steps];
        private readonly Action[] _onTextSpeed  = new Action[TextSpeed.Steps];
        private Label _textSpeedSample;
        private readonly TextReveal _sampleReveal = new();
        private IVisualElementScheduledItem _sampleTick;
        private Toggle _toggleHaptics;
        private Toggle _toggleColorBlind;

        private Toggle _togglePersonalisedAds;   // PrivacyConsent (f2)
        private Toggle _toggleAnalytics;
        private VisualElement _languageBtns;     // f7: one button per shipped language
        private Label _languageTitle;
        private Label _languageNote;

        private Button _btnSendFeedback;
        private Button _btnPrivacyPolicy;
        private Button _btnDiscord;
        private Button _btnReportBug;
        private Button _btnTesterPage;
        private Label  _versionLabel;

        private Label  _accountLabel;
        private Button _btnGoogleSignIn;
        private Button _btnAppleSignIn;
        private Button _btnPlayerName;
        private Button _btnSignOut;
        private Button _btnDeleteAccount;
        private bool   _deleting;
        private bool   _signingIn;
        private bool   _signingOut;
        private string _accountStatus;   // result of the last Settings sign-in, shown under the account

        // Redeem Code (#569)
        private Label         _redeemNote;
        private VisualElement _redeemRow;
        private TextField     _redeemInput;
        private Button        _btnRedeem;
        private Label         _redeemResult;
        private string        _redeemStatus;

        private Button _btnClose;

        // ── Lifecycle ─────────────────────────────────────────────────────────

        public void Initialize(VisualElement root)
        {
            Cleanup();
            _root = root;
            QueryElements(root);
            BindControls();
            HUDController.SetElementVisible(_panel, false);
            ApplyTextSize(SettingsService.Instance?.Current?.textSize ?? TextSize.Normal);
            ApplyTextSpeed(SettingsService.Instance?.Current?.textSpeed ?? TextSpeed.Normal);
        }

        public void Cleanup()
        {
            for (int i = 0; i < TextSpeed.Steps; i++)
                if (_btnTextSpeed[i] != null && _onTextSpeed[i] != null) _btnTextSpeed[i].clicked -= _onTextSpeed[i];
            _sampleTick?.Pause();
            if (_btnClose            != null) _btnClose.clicked                -= Close;
            if (_sliderMaster        != null) _sliderMaster.UnregisterValueChangedCallback(OnMasterVolumeChanged);
            if (_sliderSFX           != null) _sliderSFX.UnregisterValueChangedCallback(OnSFXVolumeChanged);
            if (_sliderMusic         != null) _sliderMusic.UnregisterValueChangedCallback(OnMusicVolumeChanged);
            if (_btnQualityLow       != null) _btnQualityLow.clicked           -= OnQualityLow;
            if (_btnQualityMedium    != null) _btnQualityMedium.clicked        -= OnQualityMedium;
            if (_btnQualityHigh      != null) _btnQualityHigh.clicked          -= OnQualityHigh;
            if (_toggleNotifications != null) _toggleNotifications.UnregisterValueChangedCallback(OnNotificationsChanged);
            if (_sliderPanSensitivity != null) _sliderPanSensitivity.UnregisterValueChangedCallback(OnPanSensitivityChanged);
            if (_toggleInvertTilt    != null) _toggleInvertTilt.UnregisterValueChangedCallback(OnInvertTiltChanged);
            if (_toggleProgressBars  != null) _toggleProgressBars.UnregisterValueChangedCallback(OnProgressBarsChanged);
            for (int i = 0; i < TextSize.Steps; i++)
                if (_btnTextSize[i] != null && _onTextSize[i] != null) _btnTextSize[i].clicked -= _onTextSize[i];
            if (_toggleHaptics       != null) _toggleHaptics.UnregisterValueChangedCallback(OnHapticsChanged);
            if (_toggleColorBlind    != null) _toggleColorBlind.UnregisterValueChangedCallback(OnColorBlindChanged);
            SettingsService.AccessibilityChanged -= OnAccessibilityChanged;
            if (_togglePersonalisedAds != null) _togglePersonalisedAds.UnregisterValueChangedCallback(OnPrivacyChanged);
            if (_toggleAnalytics     != null) _toggleAnalytics.UnregisterValueChangedCallback(OnPrivacyChanged);
            if (_btnSendFeedback     != null) _btnSendFeedback.clicked         -= OnSendFeedback;
            if (_btnPrivacyPolicy    != null) _btnPrivacyPolicy.clicked        -= OnPrivacyPolicy;
            if (_btnDiscord          != null) _btnDiscord.clicked              -= OnDiscord;
            if (_btnReportBug        != null) _btnReportBug.clicked            -= OnReportBug;
            if (_btnTesterPage       != null) _btnTesterPage.clicked           -= OnTesterPage;
            if (_btnGoogleSignIn     != null) _btnGoogleSignIn.clicked         -= OnGoogleSignIn;
            if (_btnAppleSignIn      != null) _btnAppleSignIn.clicked          -= OnAppleSignIn;
            if (_btnPlayerName       != null) _btnPlayerName.clicked           -= OnPlayerName;
            if (_btnSignOut          != null) _btnSignOut.clicked              -= OnSignOut;
            if (_btnDeleteAccount    != null) _btnDeleteAccount.clicked        -= OnDeleteAccount;
            if (_btnRedeem           != null) _btnRedeem.clicked               -= OnRedeem;
            PlayerNameService.OnNameChanged -= OnNameChanged;
            Loc.Changed -= LabelTabs;
        }

        private void OnDisable() => Cleanup();

        // ── Public API ────────────────────────────────────────────────────────

        public void Open()
        {
            SyncFromSettings();
            RefreshAccount();
            // Remote Config may have published the invite since the last open.
            _btnDiscord?.EnableInClassList("hidden", !IsDiscordInvite(FeatureFlags.DiscordUrl));
            ShowTab(_tab);   // the tab last used this session
            HUDController.SetElementVisible(_panel, true);
        }

        public void Close()
            => HUDController.SetElementVisible(_panel, false);

        // ── Internal ──────────────────────────────────────────────────────────

        private void QueryElements(VisualElement root)
        {
            _panel                = root.Q("settings-panel");
            _btnClose             = root.Q<Button>("btn-close-settings");
            _sliderMaster         = root.Q<Slider>("slider-master-volume");
            _sliderSFX            = root.Q<Slider>("slider-sfx-volume");
            _sliderMusic          = root.Q<Slider>("slider-music-volume");
            _btnQualityLow        = root.Q<Button>("btn-quality-low");
            _btnQualityMedium     = root.Q<Button>("btn-quality-medium");
            _btnQualityHigh       = root.Q<Button>("btn-quality-high");
            _toggleNotifications  = root.Q<Toggle>("toggle-notifications");
            _sliderPanSensitivity = root.Q<Slider>("slider-pan-sensitivity");
            _toggleInvertTilt     = root.Q<Toggle>("toggle-invert-tilt");
            _toggleProgressBars   = root.Q<Toggle>("toggle-progress-bars");
            for (int i = 0; i < TextSize.Steps; i++)
                _btnTextSize[i]   = root.Q<Button>("btn-text-size-" + i);
            for (int i = 0; i < TextSpeed.Steps; i++)
                _btnTextSpeed[i]  = root.Q<Button>("btn-text-speed-" + i);
            _textSpeedSample      = root.Q<Label>("settings-text-speed-sample");
            _toggleHaptics        = root.Q<Toggle>("toggle-haptics");
            _toggleColorBlind     = root.Q<Toggle>("toggle-color-blind");
            _togglePersonalisedAds = root.Q<Toggle>("toggle-personalised-ads");
            _toggleAnalytics      = root.Q<Toggle>("toggle-analytics");
            _languageBtns         = root.Q<VisualElement>("settings-language-btns");
            _languageTitle        = root.Q<Label>("settings-language-title");
            _languageNote         = root.Q<Label>("settings-language-note");
            _btnSendFeedback      = root.Q<Button>("btn-send-feedback");
            _btnPrivacyPolicy     = root.Q<Button>("btn-privacy-policy");
            _btnDiscord           = root.Q<Button>("btn-discord");
            _btnReportBug         = root.Q<Button>("btn-report-bug");
            _btnReportBug?.EnableInClassList("hidden", !FeatureFlags.IsQaBuild);
            _btnTesterPage        = root.Q<Button>("btn-tester-page");
            _btnTesterPage?.EnableInClassList("hidden", !TesterPage.Available(FeatureFlags.IsTestBuild, FeatureFlags.TesterLinkUrl));
            _versionLabel         = root.Q<Label>("settings-version");
            _accountLabel         = root.Q<Label>("settings-account");
            _btnGoogleSignIn      = root.Q<Button>("btn-google-sign-in");
            _btnAppleSignIn       = root.Q<Button>("btn-apple-sign-in");
            SignInButtonStyle.Apply(_btnGoogleSignIn, AccountProvider.Google);
            SignInButtonStyle.Apply(_btnAppleSignIn, AccountProvider.Apple);
            _btnPlayerName        = root.Q<Button>("btn-player-name");
            _btnSignOut           = root.Q<Button>("btn-sign-out");
            _btnDeleteAccount     = root.Q<Button>("btn-delete-account");
            _redeemNote           = root.Q<Label>("redeem-note");
            _redeemRow            = root.Q<VisualElement>("redeem-row");
            _redeemInput          = root.Q<TextField>("redeem-input");
            _btnRedeem            = root.Q<Button>("btn-redeem");
            _redeemResult         = root.Q<Label>("redeem-result");

            if (_versionLabel != null) _versionLabel.text = VersionLabel.Format();

            _tabBar = root.Q("settings-tabs");
            _pages.Clear();
            if (FeatureFlags.IsTestBuild)   // dev and QA only: players never get the tab
                TelemetryCheckPanel.AddTo(root, new TelemetryCheck(new UnityWebStudioTransport(),
                    FeatureFlags.AnalyticsStudioUrl, TelemetryService.PlayerToken));
            foreach (var t in AllTabs)
            {
                var page = root.Q(MenuTabs.PageName(TabPrefix, t));
                if (page != null) _pages[t] = page;
                var btn = root.Q<Button>(MenuTabs.TabButtonName(TabPrefix, t));
                if (btn == null) continue;
                string tab = t;
                btn.clicked += () => ShowTab(tab);
            }
            LabelTabs();
            Loc.Changed -= LabelTabs;
            Loc.Changed += LabelTabs;   // a language picked on the General tab relabels the bar at once
        }

        internal static string TabLabel(string tab) => tab switch
        {
            "audio"         => Loc.Ui("Audio"),
            "accessibility" => Loc.Ui("Accessibility"),
            "account"       => Loc.Ui("Account"),
            TelemetryCheckPanel.Tab => "Telemetry",   // test builds only, not translated
            _               => Loc.Ui("General"),
        };

        private void LabelTabs()
        {
            if (_tabBar == null) return;
            foreach (var t in AllTabs)
            {
                var btn = _tabBar.Q<Button>(MenuTabs.TabButtonName(TabPrefix, t));
                if (btn != null) btn.text = TabLabel(t);
            }
        }

        private void ShowTab(string tab)
        {
            _tab = tab;
            if (_tabBar != null && _pages.Count > 0) MenuTabs.ShowTab(TabPrefix, _tabBar, _pages, tab);
        }

        private void BindControls()
        {
            if (_btnClose            != null) _btnClose.clicked                += Close;
            if (_sliderMaster        != null) _sliderMaster.RegisterValueChangedCallback(OnMasterVolumeChanged);
            if (_sliderSFX           != null) _sliderSFX.RegisterValueChangedCallback(OnSFXVolumeChanged);
            if (_sliderMusic         != null) _sliderMusic.RegisterValueChangedCallback(OnMusicVolumeChanged);
            if (_btnQualityLow       != null) _btnQualityLow.clicked           += OnQualityLow;
            if (_btnQualityMedium    != null) _btnQualityMedium.clicked        += OnQualityMedium;
            if (_btnQualityHigh      != null) _btnQualityHigh.clicked          += OnQualityHigh;
            if (_toggleNotifications != null) _toggleNotifications.RegisterValueChangedCallback(OnNotificationsChanged);
            if (_sliderPanSensitivity != null) _sliderPanSensitivity.RegisterValueChangedCallback(OnPanSensitivityChanged);
            if (_toggleInvertTilt    != null) _toggleInvertTilt.RegisterValueChangedCallback(OnInvertTiltChanged);
            if (_toggleProgressBars  != null) _toggleProgressBars.RegisterValueChangedCallback(OnProgressBarsChanged);
            for (int i = 0; i < TextSize.Steps; i++)
            {
                int step = i;
                _onTextSize[i] = () => OnTextSizePicked(step);
                if (_btnTextSize[i] != null) _btnTextSize[i].clicked += _onTextSize[i];
            }
            for (int i = 0; i < TextSpeed.Steps; i++)
            {
                int step = i;
                _onTextSpeed[i] = () => OnTextSpeedPicked(step);
                if (_btnTextSpeed[i] != null) _btnTextSpeed[i].clicked += _onTextSpeed[i];
            }
            if (_toggleHaptics       != null) _toggleHaptics.RegisterValueChangedCallback(OnHapticsChanged);
            if (_toggleColorBlind    != null) _toggleColorBlind.RegisterValueChangedCallback(OnColorBlindChanged);
            SettingsService.AccessibilityChanged += OnAccessibilityChanged;
            if (_togglePersonalisedAds != null) _togglePersonalisedAds.RegisterValueChangedCallback(OnPrivacyChanged);
            if (_toggleAnalytics     != null) _toggleAnalytics.RegisterValueChangedCallback(OnPrivacyChanged);
            if (_btnSendFeedback     != null) _btnSendFeedback.clicked         += OnSendFeedback;
            if (_btnPrivacyPolicy    != null) _btnPrivacyPolicy.clicked        += OnPrivacyPolicy;
            if (_btnDiscord          != null) _btnDiscord.clicked              += OnDiscord;
            if (_btnReportBug        != null) _btnReportBug.clicked            += OnReportBug;
            if (_btnTesterPage       != null) _btnTesterPage.clicked           += OnTesterPage;
            if (_btnGoogleSignIn     != null) _btnGoogleSignIn.clicked         += OnGoogleSignIn;
            if (_btnAppleSignIn      != null) _btnAppleSignIn.clicked          += OnAppleSignIn;
            if (_btnPlayerName       != null) _btnPlayerName.clicked           += OnPlayerName;
            if (_btnSignOut          != null) _btnSignOut.clicked              += OnSignOut;
            if (_btnDeleteAccount    != null) _btnDeleteAccount.clicked        += OnDeleteAccount;
            if (_btnRedeem           != null) _btnRedeem.clicked               += OnRedeem;
            PlayerNameService.OnNameChanged += OnNameChanged;
            BuildLanguageButtons();
        }

        // ── Language (f7) ────────────────────────────────────────────────────

        /// <summary>One flag per language, the same buttons as the first-launch window (LanguageFlags).</summary>
        private void BuildLanguageButtons()
        {
            if (_languageBtns == null) return;
            _languageBtns.Clear();
            foreach (var lang in Loc.Available)
                _languageBtns.Add(LanguageFlags.Create(lang, () => OnLanguagePicked(lang.code)));
            RefreshLanguage();
        }

        private void OnLanguagePicked(string code)
        {
            Loc.SetLanguage(code);
            RefreshLanguage();
        }

        private void RefreshLanguage()
        {
            if (_languageBtns != null)
                foreach (var child in _languageBtns.Children())
                    if (child is Button b)
                    {
                        bool on = b.name == "btn-language-" + Loc.Language;
                        if (b.ClassListContains("language-flag")) LanguageFlags.SetActive(b, on); else SetQualityActive(b, on);
                    }
            if (_languageTitle != null) _languageTitle.text = Loc.T("settings.section.language");
            if (_languageNote != null)
            {
                bool partial = Loc.Language != Loc.English && Loc.Language != Loc.Pseudo;
                _languageNote.text = partial ? Loc.T("settings.language.partial") : "";
                _languageNote.style.display = partial ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        private void SyncFromSettings()
        {
            // Per device (PlayerPrefs), not in SettingsService: shown even before the save has loaded.
            _togglePersonalisedAds?.SetValueWithoutNotify(PrivacyConsent.PersonalisedAds);
            _toggleAnalytics?.SetValueWithoutNotify(PrivacyConsent.Analytics);

            var s = SettingsService.Instance?.Current;
            if (s == null) return;

            if (_sliderMaster != null) _sliderMaster.SetValueWithoutNotify(s.masterVolume);
            if (_sliderSFX    != null) _sliderSFX.SetValueWithoutNotify(s.sfxVolume);
            if (_sliderMusic  != null) _sliderMusic.SetValueWithoutNotify(s.musicVolume);

            if (_toggleNotifications != null)
                _toggleNotifications.SetValueWithoutNotify(NotificationService.Instance != null
                    ? NotificationService.Instance.IsActive
                    : s.notificationsEnabled);

            if (_sliderPanSensitivity != null)
                _sliderPanSensitivity.SetValueWithoutNotify(s.panSensitivity);
            if (_toggleInvertTilt != null)
                _toggleInvertTilt.SetValueWithoutNotify(s.invertTilt);
            if (_toggleProgressBars != null)
                _toggleProgressBars.SetValueWithoutNotify(s.showProgressBars);

            ApplyQualityButtonStyles(s.graphicsQuality);

            _toggleHaptics?.SetValueWithoutNotify(s.haptics);
            _toggleColorBlind?.SetValueWithoutNotify(s.colorBlindMode);
            ApplyTextSize(s.textSize);
            ApplyTextSpeed(s.textSpeed);
        }

        // ── Accessibility (p3) ───────────────────────────────────────────────

        private void OnTextSizePicked(int step)
        {
            if (SettingsService.Instance != null) SettingsService.Instance.SetTextSize(step);
            else ApplyTextSize(step);
        }

        private void OnTextSpeedPicked(int step)
        {
            if (SettingsService.Instance != null) SettingsService.Instance.SetTextSpeed(step);
            else ApplyTextSpeed(step);
            PlayTextSpeedSample(step);   // so the player sees the speed they picked
        }

        /// <summary>Lights the matching Text speed button.</summary>
        private void ApplyTextSpeed(int step)
        {
            int s = TextSpeed.Clamp(step);
            for (int i = 0; i < TextSpeed.Steps; i++) SetQualityActive(_btnTextSpeed[i], i == s);
        }

        /// <summary>Replays the sample line under the Text speed row at <paramref name="step"/>, like a dialogue line.</summary>
        private void PlayTextSpeedSample(int step)
        {
            if (_textSpeedSample == null) return;
            _sampleReveal.Reset(Loc.Ui("Dialogue appears one letter at a time, at this speed."));
            float cps = TextSpeed.For(step, Loc.RevealScale);
            if (cps <= 0f) _sampleReveal.Complete();
            _textSpeedSample.text = _sampleReveal.Markup();
            if (_sampleReveal.IsComplete) { _sampleTick?.Pause(); return; }

            int shown = _sampleReveal.Visible;
            _sampleTick?.Pause();
            _sampleTick = _textSpeedSample.schedule.Execute(() =>
            {
                if (_sampleReveal.Advance(Time.unscaledDeltaTime, cps) != shown)
                {
                    shown = _sampleReveal.Visible;
                    _textSpeedSample.text = _sampleReveal.Markup();
                }
                if (_sampleReveal.IsComplete) _sampleTick?.Pause();
            }).Every(0);
        }

        private void OnHapticsChanged(ChangeEvent<bool> evt)
        {
            SettingsService.Instance?.SetHaptics(evt.newValue);
            if (evt.newValue) Haptics.Play(HapticKind.Medium);   // a sample, so the player feels what they turned on
        }

        private void OnColorBlindChanged(ChangeEvent<bool> evt)
            => SettingsService.Instance?.SetColorBlindMode(evt.newValue);

        // Also runs after a settings reset (save wipe), so the HUD never keeps an old text size.
        private void OnAccessibilityChanged(SettingsData s)
        {
            if (this == null || s == null) return;
            ApplyTextSize(s.textSize);
            ApplyTextSpeed(s.textSpeed);
            _toggleHaptics?.SetValueWithoutNotify(s.haptics);
            _toggleColorBlind?.SetValueWithoutNotify(s.colorBlindMode);
        }

        /// <summary>Puts the text-size class on the HUD root and lights the matching "Aa" button.</summary>
        private void ApplyTextSize(int step)
        {
            int s = TextSize.Clamp(step);
            TextSize.Apply(_root, s);
            for (int i = 0; i < TextSize.Steps; i++) SetQualityActive(_btnTextSize[i], i == s);
        }

        private void OnMasterVolumeChanged(ChangeEvent<float> evt)
            => SettingsService.Instance?.SetMasterVolume(evt.newValue);

        private void OnSFXVolumeChanged(ChangeEvent<float> evt)
            => SettingsService.Instance?.SetSFXVolume(evt.newValue);

        private void OnMusicVolumeChanged(ChangeEvent<float> evt)
            => SettingsService.Instance?.SetMusicVolume(evt.newValue);

        private void OnQualityLow()    => SetQuality(0);
        private void OnQualityMedium() => SetQuality(1);
        private void OnQualityHigh()   => SetQuality(2);

        private void SetQuality(int level)
        {
            SettingsService.Instance?.SetGraphicsQuality(level);
            ApplyQualityButtonStyles(level);
        }

        private void ApplyQualityButtonStyles(int level)
        {
            SetQualityActive(_btnQualityLow,    level == 0);
            SetQualityActive(_btnQualityMedium, level == 1);
            SetQualityActive(_btnQualityHigh,   level == 2);
        }

        internal static void SetQualityActive(Button btn, bool active)
        {
            if (btn == null) return;
            if (active) btn.AddToClassList("quality-btn--active");
            else        btn.RemoveFromClassList("quality-btn--active");
        }

        // Turning notifications on may need the OS permission: NotificationService asks for it, or opens the
        // OS settings page when the player denied it before. The toggle shows what will actually happen.
        private void OnNotificationsChanged(ChangeEvent<bool> evt)
        {
            var service = NotificationService.Instance;
            if (service == null) { SettingsService.Instance?.SetNotifications(evt.newValue); return; }
            service.SetEnabledFromSettings(evt.newValue, active =>
            {
                if (_toggleNotifications != null) _toggleNotifications.SetValueWithoutNotify(active);
            });
        }

        private void OnPanSensitivityChanged(ChangeEvent<float> evt)
            => SettingsService.Instance?.SetPanSensitivity(evt.newValue);

        private void OnInvertTiltChanged(ChangeEvent<bool> evt)
            => SettingsService.Instance?.SetInvertTilt(evt.newValue);

        private void OnProgressBarsChanged(ChangeEvent<bool> evt)
            => SettingsService.Instance?.SetShowProgressBars(evt.newValue);

        // Either privacy toggle records both, so the stored answer always matches what Settings shows. Takes
        // effect at once: TelemetryService stops or starts, LevelPlay and Unity's consent signal update.
        private void OnPrivacyChanged(ChangeEvent<bool> evt)
            => PrivacyConsent.Set(_togglePersonalisedAds?.value ?? PrivacyConsent.PersonalisedAds,
                                  _toggleAnalytics?.value ?? PrivacyConsent.Analytics);

        // ── Account (cross-device saves) ──────────────────────────────────────

        private void RefreshAccount()
        {
            var cloud = SaveManager.Instance?.Cloud;
            var kind  = cloud?.AccountKind ?? CloudAccountKind.None;
            bool apple = cloud?.AppleSignInAvailable ?? false;
            if (_accountLabel != null)
                _accountLabel.text = AccountText(kind, cloud?.AccountEmail, cloud?.AccountPlayerId,
                                                 kind == CloudAccountKind.Guest ? cloud?.LastSignInError : null,
                                                 _accountStatus ?? (AccountSuspension.IsSuspended ? SuspendedLine : null),
                                                 apple);
            if (_btnGoogleSignIn != null)
            {
                HUDController.SetElementVisible(_btnGoogleSignIn, kind == CloudAccountKind.Guest && !AccountSuspension.IsSuspended);
                _btnGoogleSignIn.SetEnabled(!_signingIn);
                SignInButtonStyle.SetText(_btnGoogleSignIn, _signingIn ? Loc.Ui("Signing in...") : SignInButtonStyle.Title(AccountProvider.Google));
            }
            if (_btnAppleSignIn != null)
            {
                // iOS only (Sign in with Apple, App Review guideline 4.8), for guests like the Google button.
                HUDController.SetElementVisible(_btnAppleSignIn, apple && kind == CloudAccountKind.Guest && !AccountSuspension.IsSuspended);
                _btnAppleSignIn.SetEnabled(!_signingIn);
                SignInButtonStyle.SetText(_btnAppleSignIn, _signingIn ? Loc.Ui("Signing in...") : SignInButtonStyle.Title(AccountProvider.Apple));
            }
            if (_btnPlayerName != null) _btnPlayerName.text = PlayerNameButtonText(PlayerNameService.Current);
            if (_btnSignOut != null)
            {
                HUDController.SetElementVisible(_btnSignOut, CanSignOut(kind, AccountSuspension.IsSuspended));
                _btnSignOut.SetEnabled(!_signingOut && !_deleting && !_signingIn);
                _btnSignOut.text = _signingOut ? Loc.Ui("Signing out...") : Loc.Ui("Sign out");
            }
            if (_btnDeleteAccount != null)
            {
                _btnDeleteAccount.SetEnabled(!_deleting && !_signingIn && !_signingOut);
                _btnDeleteAccount.text = _deleting ? Loc.Ui("Deleting account...") : Loc.Ui("Delete account");
            }
            RefreshRedeem(kind);
        }

        // ── Redeem Code (#569) ────────────────────────────────────────────────

        /// <summary>Signed-in accounts get the code field; a guest gets the sign-in line (the buttons are just above).</summary>
        private void RefreshRedeem(CloudAccountKind kind)
        {
            bool can = RedeemCodeService.CanRedeem(kind);
            HUDController.SetElementVisible(_redeemRow, can);
            if (_redeemNote != null)
            {
                _redeemNote.text = AccountSuspension.IsSuspended
                    ? Loc.Ui("Your account is suspended, so codes can't be redeemed.")
                    : RedeemCodeService.SignInLine;
                HUDController.SetElementVisible(_redeemNote, !can);
            }
            if (_btnRedeem != null)
            {
                _btnRedeem.SetEnabled(can && !RedeemCodeService.Busy && !_signingIn && !_deleting && !_signingOut);
                _btnRedeem.text = RedeemCodeService.Busy ? Loc.Ui("Checking...") : Loc.Ui("Redeem");
            }
            if (_redeemResult != null)
            {
                _redeemResult.text = _redeemStatus ?? "";
                HUDController.SetElementVisible(_redeemResult, can && !string.IsNullOrEmpty(_redeemStatus));
            }
        }

        private async void OnRedeem()
        {
            if (RedeemCodeService.Busy || _redeemInput == null) return;
            string code = _redeemInput.value;
            if (string.IsNullOrWhiteSpace(code)) return;
            _redeemStatus = null;
            var task = RedeemCodeService.RedeemAsync(code);
            RefreshAccount();   // shows "Checking..." while the call runs
            string line = await task;
            if (this == null) return;
            if (line != null) _redeemStatus = line;
            if (line != null && RedeemCodeService.LastSucceeded) _redeemInput.SetValueWithoutNotify("");
            RefreshAccount();
        }

        /// <summary>The account row's status line while the account is suspended (AccountSuspension).</summary>
        internal static string SuspendedLine => Loc.Ui("Account suspended: cloud saves and tournaments are off. Progress is saved on this device.");

        // ── Sign out ──────────────────────────────────────────────────────────

        /// <summary>
        /// Not for guests: nothing could bring a guest's save back. Not while suspended: the save can't reach the cloud.
        /// </summary>
        internal static bool CanSignOut(CloudAccountKind kind, bool suspended) =>
            SaveSync.IsSignedInAccount(kind) && !suspended;

        internal static string SignOutMessage =>
            Loc.Ui("Your progress is saved to your account and removed from this device. Sign in with the same account to get it back.");

        private void OnSignOut()
        {
            if (_signingOut || _deleting || _signingIn) return;
            ConfirmPrompt.Show(Loc.Ui("Sign out?"), SignOutMessage, Loc.Ui("Sign out"), RunSignOut, destructive: false);
        }

        private void RunSignOut()
        {
            if (SaveManager.Instance == null) return;
            _signingOut = true;
            _accountStatus = null;
            RefreshAccount();
            SaveManager.Instance.StartCoroutine(SaveManager.Instance.SignOutFromSettings(error =>
            {
                _signingOut = false;
                _accountStatus = error;
                if (this != null) RefreshAccount();
            }));
        }

        // ── Delete account (store requirement) ───────────────────────────────

        internal static string DeleteAccountMessage =>
            Loc.Ui("This permanently deletes your progress, crystals, league standings and player name, on every device " +
            "signed in to this account. It can't be undone.\n\nStore purchases are not refunded. Ad-free can be " +
            "restored from the Shop afterwards.");

        internal static string DeleteAccountCheckbox => Loc.Ui("I understand this can't be undone");

        private void OnDeleteAccount()
        {
            if (_deleting) return;
            ConfirmPrompt.Show(Loc.Ui("Delete account?"), DeleteAccountMessage, Loc.Ui("Delete forever"),
                onConfirm: () =>
                {
                    if (!ConfirmPrompt.CheckboxChecked)
                    {
                        _accountStatus = Loc.Ui("Account not deleted: tick the box to confirm.");
                        RefreshAccount();
                        return;
                    }
                    RunAccountDeletion();
                },
                checkboxLabel: DeleteAccountCheckbox);
        }

        private async void RunAccountDeletion()
        {
            _deleting = true;
            _accountStatus = Loc.Ui("Deleting your account...");
            RefreshAccount();
            try
            {
                var (failure, error) = await AccountDeletion.RunAsync(new UgsAccountDeletionBackend());
                if (failure == AccountDeletionFailure.None)
                {
                    _accountStatus = null;
                    await AccountDeletion.ResetLocalGameAsync();   // reloads the scene as a new game
                    return;
                }
                _accountStatus = AccountDeletion.FailureMessage(failure, error);
            }
            catch (Exception e)
            {
                GameLogger.Error($"[Settings] Account deletion failed: {e}");
                _accountStatus = AccountDeletion.FailureMessage(AccountDeletionFailure.ServerData, e.Message);
            }
            _deleting = false;
            if (this != null) RefreshAccount();
        }

        /// <summary>The Settings name row: the current public name (with its UGS tag), or an invitation to pick one.</summary>
        internal static string PlayerNameButtonText(string fullName) =>
            string.IsNullOrEmpty(fullName)
                ? Loc.Ui("Choose a player name")
                : Loc.Ui("Player name: {0} {1}", PlayerNameRules.WithoutTag(fullName), PlayerNameRules.Tag(fullName)).TrimEnd();

        private void OnPlayerName() => GetComponent<PlayerNamePromptController>()?.OpenFromSettings();

        private void OnNameChanged(string _) { if (this != null) RefreshAccount(); }

        /// <summary>
        /// The account row: who the save belongs to and a short player id, so two devices can be checked
        /// against each other (same id = same save).
        /// </summary>
        internal static string AccountText(CloudAccountKind kind, string email, string playerId,
                                           string signInError, string status, bool appleAvailable = false)
        {
            string text = kind switch
            {
                CloudAccountKind.Google => string.IsNullOrEmpty(email) ? Loc.Ui("Signed in with Google") : Loc.Ui("Google: {0}", email),
                CloudAccountKind.Apple  => string.IsNullOrEmpty(email) ? Loc.Ui("Signed in with Apple") : Loc.Ui("Apple: {0}", email),
                CloudAccountKind.Guest  => appleAvailable
                    ? Loc.Ui("Guest: progress is saved for this device only. Sign in with Apple or Google to play it on your other devices.")
                    : Loc.Ui("Guest: progress is saved for this device only. Sign in with Google to play it on your other devices."),
                CloudAccountKind.Other  => Loc.Ui("Signed in (test account)"),
                _                       => Loc.Ui("Offline: progress is saved on this device."),
            };
            if (kind != CloudAccountKind.None && !string.IsNullOrEmpty(playerId))
                text += "\n" + Loc.Ui("Player ID {0}", ShortId(playerId));
            if (!string.IsNullOrEmpty(status))
                text += $"\n{status}";
            else if (!string.IsNullOrEmpty(signInError))
                text += "\n" + Loc.Ui("Last sign-in failed: {0}", signInError);
            return text;
        }

        internal static string ShortId(string playerId) =>
            playerId.Length <= 8 ? playerId : playerId.Substring(0, 8);

        private void OnGoogleSignIn()
        {
            if (_signingIn || SaveManager.Instance == null) return;
            _signingIn = true;
            _accountStatus = null;
            RefreshAccount();
            SaveManager.Instance.StartCoroutine(SaveManager.Instance.SignInFromSettings(AccountProvider.Google, msg =>
            {
                _signingIn = false;
                _accountStatus = msg;
                if (this != null) RefreshAccount();
            }));
        }

        private void OnAppleSignIn()
        {
            if (_signingIn || SaveManager.Instance == null) return;
            _signingIn = true;
            _accountStatus = null;
            RefreshAccount();
            SaveManager.Instance.StartCoroutine(SaveManager.Instance.SignInFromSettings(AccountProvider.Apple, msg =>
            {
                _signingIn = false;
                _accountStatus = msg;
                if (this != null) RefreshAccount();
            }));
        }

        // ── Support links ─────────────────────────────────────────────────────

        private void OnSendFeedback()
        {
            string playerId = SaveManager.Instance?.Current?.playerId;
            string device   = $"{SystemInfo.deviceModel} / {SystemInfo.operatingSystem}";
            Application.OpenURL(BuildFeedbackMailto(FeatureFlags.FeedbackEmail, Application.version, playerId, device,
                                                    UgsEnvironment.Name));
            TelemetryService.Instance?.RecordFeedbackOpened("settings_email");
        }

        /// <summary>
        /// Test builds: the tester page on the studio site (checklist, bug, idea and survey forms), opened at the
        /// checklist. Without an answer from the site it falls back to the bug forum.
        /// </summary>
        private void OnTesterPage()
        {
            TesterPage.Open(TesterPage.Checklist, SaveManager.Instance?.Current?.createdUtc, ReportBugInForum);
            TelemetryService.Instance?.RecordFeedbackOpened("settings_tester_page");
        }

        /// <summary>
        /// QA builds (f6): the bug form on the tester page, which already knows the build, player and device. When the
        /// site can't be reached (or test builds have no tester link), the testers' bug forum as before.
        /// </summary>
        private void OnReportBug()
        {
            TelemetryService.Instance?.RecordFeedbackOpened("settings_bug_report");
            if (TesterPage.Available(FeatureFlags.IsTestBuild, FeatureFlags.TesterLinkUrl))
                TesterPage.Open(TesterPage.Bug, SaveManager.Instance?.Current?.createdUtc, ReportBugInForum);
            else
                ReportBugInForum();
        }

        /// <summary>
        /// Copies the build details to the clipboard, then opens the testers' bug forum (<c>links.bugReportUrl</c>) so
        /// the tester pastes them into the report.
        /// </summary>
        private void ReportBugInForum()
        {
            string playerId = SaveManager.Instance?.Current?.playerId;
            string device   = $"{SystemInfo.deviceModel} / {SystemInfo.operatingSystem}";
            GUIUtility.systemCopyBuffer = BugReportDetails(Application.version, UgsEnvironment.Name, playerId, device);
            Application.OpenURL(FeatureFlags.BugReportUrl);
        }

        /// <summary>The build details a QA bug report starts with (pasted from the clipboard).</summary>
        public static string BugReportDetails(string version, string environment, string playerId, string device) =>
            $"Version: {version}\n" +
            $"Environment: {environment}\n" +
            $"Player ID: {(string.IsNullOrEmpty(playerId) ? "unknown" : playerId)}\n" +
            $"Device: {device}\n" +
            "Steps:\n\nExpected:\n\nActual:\n";

        private void OnPrivacyPolicy() => Application.OpenURL(FeatureFlags.PrivacyPolicyUrl);

        private void OnDiscord()
        {
            string url = FeatureFlags.DiscordUrl;
            if (!IsDiscordInvite(url)) return;
            Application.OpenURL(url.Trim());
            TelemetryService.Instance?.RecordFeedbackOpened("settings_discord");
        }

        /// <summary>
        /// True for an https Discord invite (discord.gg/... or discord.com/invite/...). Anything else, including
        /// a blank or mistyped Remote Config value, keeps the Settings button hidden.
        /// </summary>
        public static bool IsDiscordInvite(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return false;
            string host = uri.Host.ToLowerInvariant();
            string path = uri.AbsolutePath.Trim('/');
            if (host == "discord.gg") return path.Length > 0;
            if (host == "discord.com" || host == "www.discord.com")
                return path.StartsWith("invite/", StringComparison.OrdinalIgnoreCase) && path.Length > "invite/".Length;
            return false;
        }

        /// <summary>
        /// Builds the Send Feedback <c>mailto:</c> link. The body is prefilled with the build version,
        /// player id and device so a tester's report can be traced to their save and analytics.
        /// </summary>
        public static string BuildFeedbackMailto(string email, string version, string playerId, string device,
                                                 string environment = null)
        {
            string subject = $"Feedback {version}";
            string body    = Loc.Ui("Describe the issue or idea:") + "\n\n\n" +
                             "----\n" +
                             $"Version: {version}\n" +
                             $"Player ID: {(string.IsNullOrEmpty(playerId) ? "unknown" : playerId)}\n" +
                             $"Device: {device}\n" +
                             (string.IsNullOrEmpty(environment) || environment == UgsEnvironment.Production
                                 ? "" : $"Environment: {environment}\n");
            return $"mailto:{email}?subject={Uri.EscapeDataString(subject)}&body={Uri.EscapeDataString(body)}";
        }
    }
}
