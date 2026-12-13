using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Dev builds only: boots the next launch straight into a dev scene (e.g. the crew device test) instead of the game.
    /// A dev-console command calls <see cref="Request"/> and closes the app; at the next launch the splash screen calls
    /// <see cref="TryConsume"/> before anything loads the save, so the save system never sees the dev scene. The request
    /// is one-shot: the launch after that is the normal game again.
    /// </summary>
    public static class DevBootScene
    {
        internal const string PrefKey = "dev.boot_scene";

        /// <summary>Set when this launch was booted into a dev scene by request (the scene can auto-run its test).</summary>
        public static bool BootedByRequest { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        internal static void ResetStatics() => BootedByRequest = false;

        public static void Request(string sceneName)
        {
            PlayerPrefs.SetString(PrefKey, sceneName);
            PlayerPrefs.Save();
        }

        public static void Cancel()
        {
            PlayerPrefs.DeleteKey(PrefKey);
            PlayerPrefs.Save();
        }

        public static string Pending => PlayerPrefs.GetString(PrefKey, "");

        /// <summary>Returns the requested scene once and clears the request. Always false in release builds.</summary>
        public static bool TryConsume(out string sceneName)
        {
            sceneName = null;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            string s = Pending;
            if (string.IsNullOrEmpty(s)) return false;
            Cancel();
            sceneName = s;
            BootedByRequest = true;
            return true;
#else
            return false;
#endif
        }
    }
}
