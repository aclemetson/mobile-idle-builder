namespace MobileIdleBuilder
{
    /// <summary>
    /// Foreground play time of the current run, across sessions (#767). A run starts at a prestige, when
    /// <see cref="PrestigeRunReset.ResetRun"/> stamps <see cref="CurrentRunData.playtimeStartSec"/> with the lifetime
    /// <see cref="SaveData.playtimeSec"/>; the run's time is the lifetime total since then. Pure, for
    /// TelemetryService and tests.
    /// </summary>
    public static class RunPlaytime
    {
        /// <summary>
        /// Seconds played this run. The first run (no prestige yet) is the whole lifetime. A later run that began
        /// before the stamp existed has no start, so <paramref name="sessionFallbackSec"/> (this session's run time) is
        /// used until the next prestige stamps one.
        /// </summary>
        public static long Seconds(SaveData save, long sessionFallbackSec)
        {
            if (save == null) return sessionFallbackSec;
            long start = save.currentRun?.playtimeStartSec ?? -1;
            if (start < 0 && save.prestigeCount == 0) start = 0;
            if (start < 0) return sessionFallbackSec;
            return System.Math.Max(0L, save.playtimeSec - start);
        }
    }
}
