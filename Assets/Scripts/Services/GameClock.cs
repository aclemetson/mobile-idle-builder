using System;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The UTC "now" for gameplay timers: research, field cooldowns, speed boosts, offline
    /// earnings, daily/weekly resets. Use it instead of DateTime.UtcNow for anything a player
    /// waits on. It follows server time (<see cref="ServerClock"/>) whenever that is known, so changing the
    /// phone's date moves nothing while online; without a connection it is the phone's UTC, corrected by the
    /// last measured error. Always UTC: time zones and daylight saving never matter. Editor and dev builds can shift it
    /// so AI playtests can freeze timers while the agent thinks and fast-forward a player's
    /// absence (Playtests/README.md). Auth and telemetry timestamps stay on the wall clock.
    /// </summary>
    public static class GameClock
    {
        private static TimeSpan s_Offset = TimeSpan.Zero;

        public static DateTime UtcNow => RealUtcNow + s_Offset;

        /// <summary>The same clock without the editor/dev shift: for stamps that must survive a restart (save times).</summary>
        public static DateTime RealUtcNow => ServerClock.Measured ?? DateTime.UtcNow - ServerClock.LastSkew;

        /// <summary>How far gameplay time is ahead of (positive) or behind real time.</summary>
        public static TimeSpan Offset => s_Offset;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        /// <summary>Moves gameplay time by <paramref name="delta"/> (negative holds timers back).</summary>
        public static void DevShift(TimeSpan delta) => s_Offset += delta;

        public static void DevReset() => s_Offset = TimeSpan.Zero;
#endif
    }
}
