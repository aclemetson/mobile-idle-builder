using System;
using System.IO;
using UnityEngine;

namespace MobileIdleBuilder
{
    [DefaultExecutionOrder(-80)]
    public class SettingsService : SingletonMonoBehaviour<SettingsService>
    {
        protected override bool PersistAcrossScenes => true;

        internal const string FileName = "settings.json";

        string       _filePath;
        SettingsData _current;

        public SettingsData Current => _current;

        // Not placed in any scene: without this the service never existed in builds, so every setting
        // (volumes, notifications toggle, ...) was ignored and NotificationService/RemotePushService
        // read "toggle off". BeforeSceneLoad so it is ready before scene objects ask for it.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Bootstrap()
        {
            if (Instance != null) return;
            new GameObject(nameof(SettingsService)).AddComponent<SettingsService>();
        }

        protected override void Awake()
        {
            base.Awake();
            if (Instance != this) return;

            _filePath = Path.Combine(LocalSaveService.SaveDirectory, FileName);
            _current  = Load() ?? new SettingsData();
            Apply();
        }

        // ── Public setters ────────────────────────────────────────────────

        public void SetMasterVolume(float v)         { _current.masterVolume        = v; Apply(); Save(); }
        public void SetSFXVolume(float v)            { _current.sfxVolume           = v; Apply(); Save(); }
        public void SetMusicVolume(float v)          { _current.musicVolume         = v; Apply(); Save(); }
        public void SetGraphicsQuality(int quality)  { _current.graphicsQuality     = quality; Apply(); Save(); }
        public void SetNotifications(bool enabled)   { _current.notificationsEnabled = enabled; Save(); }
        public void SetNotificationPromptShown(bool shown) { _current.notificationPromptShown = shown; Save(); }

        /// <summary>Records an answer to the notification opt-in card (see <see cref="NotificationAskPolicy"/>).</summary>
        public void RecordNotificationAsk(DateTime nowUtc, bool neverAskAgain)
        {
            NotificationAskPolicy.RecordAsked(_current, nowUtc, neverAskAgain);
            Save();
        }

        /// <summary>The on-time reminders (exact alarms) card was shown; it is never shown again.</summary>
        public void MarkExactAlarmAsked() { _current.exactAlarmAsked = true; Save(); }

        /// <summary>Dev console: forget every answer so the card is shown again.</summary>
        public void ResetNotificationAsk()
        {
            NotificationAskPolicy.Reset(_current);
            Save();
        }
        public void SetShowPowerConnections(bool on) { _current.showPowerConnections = on; Save(); }
        public void SetPanSensitivity(float v)       { _current.panSensitivity = v; Save(); }
        public void SetInvertTilt(bool on)           { _current.invertTilt = on; Save(); }
        public void SetShowProgressBars(bool on)     { _current.showProgressBars = on; Save(); }

        // ── Accessibility (p3) ────────────────────────────────────────────

        /// <summary>
        /// Raised after a text-size, text-speed, haptics or colour-blind change (and after <see cref="ResetToDefaults"/>), so the
        /// HUD, belts and fields can redraw. Static so a listener can subscribe before the service exists.
        /// </summary>
        public static event Action<SettingsData> AccessibilityChanged;

        public void SetTextSize(int step)            { _current.textSize = TextSize.Clamp(step); Save(); RaiseAccessibility(); }
        public void SetTextSpeed(int step)           { _current.textSpeed = TextSpeed.Clamp(step); Save(); RaiseAccessibility(); }
        public void SetHaptics(bool on)              { _current.haptics = on; Save(); RaiseAccessibility(); }
        public void SetColorBlindMode(bool on)       { _current.colorBlindMode = on; Apply(); Save(); RaiseAccessibility(); }

        void RaiseAccessibility() => AccessibilityChanged?.Invoke(_current);

        /// <summary>
        /// Drops every setting back to its default and applies it. This service survives scene loads,
        /// so a save wipe must reset it explicitly — otherwise the old preferences stay in memory and
        /// the next setter writes settings.json straight back out.
        /// </summary>
        public void ResetToDefaults()
        {
            _current = new SettingsData();
            Apply();
            RaiseAccessibility();
        }

        // ── Internal ──────────────────────────────────────────────────────

        void Apply()
        {
            AudioListener.volume = _current.masterVolume;
            ColorBlindPalette.Enabled = _current.colorBlindMode;
            ApplyGraphicsQuality(_current.graphicsQuality);
        }

        /// <summary>
        /// The phone quality level (Project Settings > Quality) behind each step of Settings > Graphics: 0 Low, 1 Medium, 2 High.
        /// Found by name, because the index depends on which levels a platform's build includes.
        /// </summary>
        internal static readonly string[] GraphicsLevels = { "Mobile Low", "Mobile Medium", "Mobile" };

        static void ApplyGraphicsQuality(int step)
        {
            if (step < 0 || step >= GraphicsLevels.Length) return;
            int level = Array.IndexOf(QualitySettings.names, GraphicsLevels[step]);
            // A desktop build has none of the phone levels: it keeps its own.
            if (level >= 0 && level != QualitySettings.GetQualityLevel())
                QualitySettings.SetQualityLevel(level, applyExpensiveChanges: false);
        }

        void Save()
        {
            File.WriteAllText(_filePath, JsonUtility.ToJson(_current, prettyPrint: false));
        }

        SettingsData Load()
        {
            if (!File.Exists(_filePath)) return null;
            return JsonUtility.FromJson<SettingsData>(File.ReadAllText(_filePath));
        }
    }
}
