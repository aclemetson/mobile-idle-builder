using System;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_IOS && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace MobileIdleBuilder
{
    /// <summary>How strong a vibration is. The values are what the iOS plugin (<c>Plugins/iOS/Haptics.mm</c>) takes.</summary>
    public enum HapticKind
    {
        None    = 0,
        /// <summary>A short tick: a building or belt placed, an upgrade.</summary>
        Light   = 1,
        /// <summary>A firm bump: research done, a reward claimed, an achievement.</summary>
        Medium  = 2,
        /// <summary>A heavy thump: prestige, Ascension.</summary>
        Heavy   = 3,
        /// <summary>The system "success" pattern: a milestone (first Carbon, a world unlocked, a tournament result).</summary>
        Success = 4,
    }

    /// <summary>
    /// Which sound effects also vibrate (p3, owner's choice 2026-12-05: key moments only, never every button). Game code
    /// already plays a sound at each of these moments, so <see cref="Sfx.Play"/> asks this table and no other call site
    /// changes. Pure, tested (<c>HapticsTests</c>).
    /// </summary>
    public static class HapticMap
    {
        static readonly Dictionary<SfxId, HapticKind> s_Map = new()
        {
            // Building and placement
            [SfxId.PlacePhysics]   = HapticKind.Light,
            [SfxId.PlaceChemistry] = HapticKind.Light,
            [SfxId.PlaceBiology]   = HapticKind.Light,
            [SfxId.BeltPlaced]     = HapticKind.Light,
            [SfxId.Remove]         = HapticKind.Light,
            [SfxId.Upgrade]        = HapticKind.Light,
            // Economy and rewards
            [SfxId.BigPurchase]     = HapticKind.Medium,
            [SfxId.Purchase]        = HapticKind.Light,
            [SfxId.OfflineEarnings] = HapticKind.Medium,
            [SfxId.DailyReward]     = HapticKind.Medium,
            [SfxId.Achievement]     = HapticKind.Medium,
            [SfxId.Crystals]        = HapticKind.Medium,
            // Progression
            [SfxId.ResearchDone]  = HapticKind.Medium,
            [SfxId.Discover]      = HapticKind.Medium,
            [SfxId.CyclotronKick] = HapticKind.Medium,
            [SfxId.Expand]        = HapticKind.Medium,
            [SfxId.DysonSegment]  = HapticKind.Medium,
            [SfxId.FirstCarbon]   = HapticKind.Success,
            [SfxId.WorldUnlock]   = HapticKind.Success,
            // Meta
            [SfxId.TournamentResult] = HapticKind.Success,
        };

        /// <summary>The vibration that goes with <paramref name="id"/>; None for interface and production sounds.</summary>
        public static HapticKind For(SfxId id) => s_Map.TryGetValue(id, out var k) ? k : HapticKind.None;
    }

    /// <summary>
    /// Vibration (p3). <c>Haptics.Play(HapticKind.Medium)</c>; does nothing when Settings > Haptics is off, in the
    /// Editor, or when the same strength played under <see cref="MinInterval"/> ago (a burst of claims is one buzz).
    /// Android: <c>VibrationEffect</c> predefined effects (API 29+), else a short one-shot (26+), else
    /// <c>Handheld.Vibrate</c>; that call also makes Unity add the VIBRATE permission to the manifest. iOS: the
    /// UIKit feedback generators through <c>Plugins/iOS/Haptics.mm</c>.
    /// </summary>
    public static class Haptics
    {
        /// <summary>Seconds before the same strength may vibrate again.</summary>
        public const float MinInterval = 0.08f;

        /// <summary>Tests swap the device call for a recorder; null means the platform bridge.</summary>
        internal static Action<HapticKind> Sink;
        /// <summary>Tests set the clock; null means <c>Time.unscaledTime</c>.</summary>
        internal static Func<float> Clock;

        static readonly Dictionary<HapticKind, float> s_Last = new();

        /// <summary>Settings > Haptics (on by default; on when settings are not loaded yet).</summary>
        public static bool Enabled => SettingsService.Instance?.Current?.haptics ?? true;

        public static void Play(HapticKind kind) => Play(kind, Enabled);

        /// <summary><see cref="Play(HapticKind)"/> with the setting passed in (tests).</summary>
        internal static bool Play(HapticKind kind, bool enabled)
        {
            if (kind == HapticKind.None || !enabled) return false;
            float now = Clock != null ? Clock() : Time.unscaledTime;
            if (s_Last.TryGetValue(kind, out var last) && now - last < MinInterval && now >= last) return false;
            s_Last[kind] = now;
            if (Sink != null) { Sink(kind); return true; }
            Native(kind);
            return true;
        }

        /// <summary>The vibration that goes with a sound effect (<see cref="HapticMap"/>).</summary>
        public static void ForSfx(SfxId id) => Play(HapticMap.For(id));

        internal static void ResetForTests()
        {
            s_Last.Clear();
            Sink = null;
            Clock = null;
        }

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void MIB_Haptic(int kind);

        static void Native(HapticKind kind)
        {
            try { MIB_Haptic((int)kind); }
            catch (Exception e) { GameLogger.Warning($"[Haptics] iOS haptic failed: {e.Message}"); }
        }
#elif UNITY_ANDROID && !UNITY_EDITOR
        // android.os.VibrationEffect predefined effect ids (API 29+).
        const int EffectClick = 0, EffectDoubleClick = 1, EffectTick = 2, EffectHeavyClick = 5;

        static AndroidJavaObject s_Vibrator;
        static int s_Sdk = -1;
        static bool s_Failed;

        static void Native(HapticKind kind)
        {
            if (s_Failed) return;
            try
            {
                if (s_Sdk < 0)
                    using (var version = new AndroidJavaClass("android.os.Build$VERSION"))
                        s_Sdk = version.GetStatic<int>("SDK_INT");
                if (s_Vibrator == null)
                {
                    using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                    using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                    s_Vibrator = activity.Call<AndroidJavaObject>("getSystemService", "vibrator");
                }
                if (s_Vibrator == null || !s_Vibrator.Call<bool>("hasVibrator")) { s_Failed = true; return; }

                using var effects = new AndroidJavaClass("android.os.VibrationEffect");
                if (s_Sdk >= 29)
                {
                    int id = kind switch
                    {
                        HapticKind.Light   => EffectTick,
                        HapticKind.Medium  => EffectClick,
                        HapticKind.Heavy   => EffectHeavyClick,
                        _                  => EffectDoubleClick,
                    };
                    using var effect = effects.CallStatic<AndroidJavaObject>("createPredefined", id);
                    s_Vibrator.Call("vibrate", effect);
                }
                else if (s_Sdk >= 26)
                {
                    var (ms, amp) = kind switch
                    {
                        HapticKind.Light  => (12L, 80),
                        HapticKind.Medium => (22L, 160),
                        HapticKind.Heavy  => (40L, 255),
                        _                 => (30L, 200),
                    };
                    using var effect = effects.CallStatic<AndroidJavaObject>("createOneShot", ms, amp);
                    s_Vibrator.Call("vibrate", effect);
                }
                else
                {
                    Handheld.Vibrate();
                }
            }
            catch (Exception e)
            {
                s_Failed = true;   // don't keep throwing every placement
                GameLogger.Warning($"[Haptics] Android vibration failed, haptics off for this session: {e.Message}");
            }
        }
#else
        static void Native(HapticKind kind) { }
#endif
    }
}
