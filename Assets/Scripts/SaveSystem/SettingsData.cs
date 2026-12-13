using System;

namespace MobileIdleBuilder
{
    [Serializable]
    public class SettingsData
    {
        public float masterVolume        = 1f;
        public float sfxVolume           = 1f;
        public float musicVolume         = 1f;
        public int   graphicsQuality     = 2;    // 0=Low 1=Medium 2=High
        public bool  notificationsEnabled = true;
        // Notification opt-in card ("Stay in the loop?"), see NotificationAskPolicy:
        public bool   notificationPromptShown = false; // asked at least once (either answer)
        public string notificationNextAskUtc  = "";    // ISO UTC: ask again on the first startup after this
        public bool   notificationNeverAsk    = false; // "Don't ask again" was ticked
        public bool   exactAlarmAsked         = false; // Android "Alarms & reminders" card shown once (either answer)
        public bool  showPowerConnections  = false; // map-wide power-connection overlay toggle
        public bool  showProgressBars      = true;  // progress bars above producing buildings (#211)

        // ── Camera ────────────────────────────────────────────────────────────
        public float panSensitivity = 1f;     // multiplier on map-drag speed (0.5 = slow .. 2 = fast)
        public bool  invertTilt      = false;  // flip the vertical (tilt/pitch) drag direction

        // ── Accessibility (p3) ────────────────────────────────────────────────
        public int   textSize        = TextSize.Normal;  // 0 Small, 1 Normal, 2 Large, 3 Extra large (TextSize)
        public bool  haptics         = true;   // vibrate at key moments (HapticMap)
        public bool  colorBlindMode  = false;  // item symbols on belts and fields + safe item colours (ColorBlindPalette)
        public int   textSpeed       = TextSpeed.Normal;  // dialogue reveal: 0 Slow, 1 Normal, 2 Fast, 3 Instant (TextSpeed, #809)
    }
}
