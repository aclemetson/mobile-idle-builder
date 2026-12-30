using System;
using UnityEngine;
#if UNITY_IOS && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace MobileIdleBuilder
{
    /// <summary>
    /// What the phone says about itself for the beta performance figures (session_end, game_loaded): heat, battery and the
    /// managed heap. Unity has no heat API, so iOS asks NSProcessInfo (Plugins/iOS/Thermal.mm) and Android asks
    /// PowerManager (API 29+). Every read is cheap and safe to call every few seconds; anything unknown is -1.
    /// </summary>
    public static class DevicePerf
    {
        /// <summary>
        /// The phone's heat on one scale for both stores: 0 normal, 1 warm, 2 hot (the OS starts slowing things down),
        /// 3 very hot or worse; -1 unknown (the Editor, Android before 10).
        /// </summary>
        public static int ThermalLevel()
        {
#if UNITY_IOS && !UNITY_EDITOR
            try { return FromIos(MIB_ThermalState()); }
            catch (Exception) { return -1; }
#elif UNITY_ANDROID && !UNITY_EDITOR
            return FromAndroid(AndroidThermalStatus());
#else
            return -1;
#endif
        }

        /// <summary>NSProcessInfoThermalState: 0 nominal, 1 fair, 2 serious, 3 critical.</summary>
        internal static int FromIos(int state) => state < 0 ? -1 : Math.Min(state, 3);

        /// <summary>PowerManager.THERMAL_STATUS_*: 0 none, 1 light, 2 moderate, 3 severe, 4 critical, 5 emergency, 6 shutdown.</summary>
        internal static int FromAndroid(int status) => status < 0 ? -1 : Math.Min(status, 3);

        /// <summary>Battery as a whole percent, or -1 when the phone doesn't say (the Editor, a desktop).</summary>
        public static int BatteryPercent()
        {
            float level = SystemInfo.batteryLevel;
            return level < 0f ? -1 : Mathf.RoundToInt(level * 100f);
        }

        /// <summary>On a charger (charging or full): a session's battery drain means nothing then.</summary>
        public static bool OnCharger()
        {
            var s = SystemInfo.batteryStatus;
            return s == BatteryStatus.Charging || s == BatteryStatus.Full;
        }

        /// <summary>The managed heap in MB (the part our C# allocates; the readout's "heap").</summary>
        public static double HeapMb() => GC.GetTotalMemory(false) / (1024d * 1024d);

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern int MIB_ThermalState();
#elif UNITY_ANDROID && !UNITY_EDITOR
        static AndroidJavaObject s_Power;
        static bool s_NoThermal;

        static int AndroidThermalStatus()
        {
            if (s_NoThermal) return -1;
            try
            {
                if (s_Power == null)
                {
                    using var version = new AndroidJavaClass("android.os.Build$VERSION");
                    if (version.GetStatic<int>("SDK_INT") < 29) { s_NoThermal = true; return -1; }
                    using var player   = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                    using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                    s_Power = activity.Call<AndroidJavaObject>("getSystemService", "power");
                    if (s_Power == null) { s_NoThermal = true; return -1; }
                }
                return s_Power.Call<int>("getCurrentThermalStatus");
            }
            catch (Exception e)
            {
                s_NoThermal = true;   // don't retry a JNI call that throws every few seconds
                GameLogger.Debug($"[DevicePerf] thermal status unavailable: {e.Message}");
                return -1;
            }
        }
#endif
    }
}
