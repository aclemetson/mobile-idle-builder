using System;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Scheduled reset of internal testers (Discord <c>/wipe</c>, docs/runbooks/dev-broadcast.md). Remote Config
    /// <c>wipe.atUtc</c> holds the time. Every save created before it is replaced by a new game once it passes:
    /// on the device, because the local save would otherwise be uploaded again after a server-side delete.
    ///
    /// The flag cache keeps the time on disk, so a device that saw the schedule resets even when offline.
    /// Deciding by the save's own creation time (<see cref="SaveData.createdUtc"/>) makes it happen once per save,
    /// and covers old copies in the cloud or on a second device. Only internal device builds act on it: never the
    /// Editor (working saves, playtest fixtures), QA or production. <see cref="SaveManager"/> does the reset.
    /// </summary>
    public static class TesterWipe
    {
        /// <summary>The replaced save, kept on the device. Nothing loads it automatically.</summary>
        internal const string BackupFile = "save.before-wipe.json";

        /// <summary>PlayerPrefs: the save was reset but the server data (tournament, crystals) was not yet.</summary>
        internal const string ServerResetPendingKey = "tester_wipe_server_pending";

        internal static bool?     EnabledOverrideForTests;
        internal static string    AtUtcOverrideForTests;

        public static bool Enabled => EnabledOverrideForTests ??
#if DEV_ENVIRONMENT && !UNITY_EDITOR
            true;
#else
            false;
#endif

        static string AtUtc => AtUtcOverrideForTests ?? FeatureFlags.WipeAtUtc;

        /// <summary>
        /// Real time: the server clock when synced, else the device's. <see cref="GameClock.Offset"/> is taken out,
        /// so fast-forwarding a playtest can't bring the wipe forward.
        /// </summary>
        public static DateTime NowUtc
        {
            get
            {
                var server = ServerClock.UtcNow;
                return server.HasValue ? server.Value - GameClock.Offset : DateTime.UtcNow;
            }
        }

        /// <summary>The value for <see cref="SaveData.createdUtc"/> of a save made now.</summary>
        public static string CreatedStamp() => NowUtc.ToString("o");

        /// <summary>True when <paramref name="save"/> has to be replaced by a new game now.</summary>
        public static bool IsDue(SaveData save) =>
            Enabled && save != null && IsDue(AtUtc, save.createdUtc, NowUtc);

        /// <summary>Pure rule. A blank or unreadable creation time is a save from before the stamp existed: old.</summary>
        public static bool IsDue(string wipeAtUtc, string createdUtc, DateTime nowUtc)
        {
            if (!MaintenancePollSchedule.TryParseUtc(wipeAtUtc, out var at) || nowUtc < at) return false;
            return !MaintenancePollSchedule.TryParseUtc(createdUtc, out var created) || created < at;
        }
    }
}
