using System;
using System.Collections;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Keeps a changed phone clock from paying. On launch and on resume the game asks for server time first, and
    /// offline earnings, research and crafting wait for the answer (<see cref="IsSettled"/>) for at most
    /// <see cref="MaxWaitSeconds"/>. With no connection the phone's UTC is used, so the game still works offline;
    /// time paid that way is remembered (<see cref="SaveData.offlinePaidThroughUtc"/>) and not paid again.
    /// </summary>
    public static class ClockGuard
    {
        public const float MaxWaitSeconds = 5f;

        /// <summary>The most offline time a wrong clock can leave owed, so a fixed clock recovers within a day.</summary>
        public static readonly TimeSpan MaxOwed = TimeSpan.FromHours(24);

        // A deadline rather than a flag: a scene reload can stop the coroutine that would clear it.
        static float s_waitUntil = -1f;

        /// <summary>False while the clock is being checked; timers must not pay out meanwhile.</summary>
        public static bool IsSettled => Time.realtimeSinceStartup >= s_waitUntil;

        /// <summary>
        /// Checks the clock against the server. <paramref name="resumed"/> forgets the last answer, because the phone
        /// may have slept or had its date changed since. Does nothing when server time is known already.
        /// </summary>
        public static void Check(MonoBehaviour host, bool resumed)
        {
            if (!Application.isPlaying || ServerClock.TestNowOverride != null) return;
            if (resumed) ServerClock.Invalidate();
            else if (ServerClock.Measured.HasValue) return;

            s_waitUntil = Time.realtimeSinceStartup + MaxWaitSeconds;
            ServerClock.StartSync(host, ok =>
            {
                s_waitUntil = -1f;
                if (ok) ClampTimers(SaveManager.Instance?.Current, GameClock.UtcNow);
            });
        }

        public static IEnumerator WaitUntilSettled()
        {
            while (!IsSettled) yield return null;
        }

        /// <summary>
        /// Pulls back stamps that lie further ahead than the timer can last, which only happens when the clock ran
        /// ahead and was put right: a boost would run for days, and a cooldown would lock for days. Running timers
        /// never get shorter than their full length. Research clamps its own (ResearchService).
        /// </summary>
        public static void ClampTimers(SaveData save, DateTime now)
        {
            if (save == null) return;
            Clamp(ref save.speedBoostExpiryUtc, now + LongestSpeedBoost);
            Clamp(ref save.adsIdleBoostExpiryUtc, now + LongestIdleBoost);
            Clamp(ref save.cyclotronBoostExpiryUtc, now.AddMinutes(CyclotronProgress.BoostMinutes(save)));
            Clamp(ref save.cyclotronLastRunUtc, now);
            Clamp(ref save.adWatchResetUtc, now.Date.AddDays(1));

            var queue = save.currentRun?.craftQueue;
            if (!CraftQueue.IsEmpty(queue))
                Clamp(ref queue.activeCompleteUtc, now.AddSeconds(queue.entries[0].unitSeconds));
        }

        internal static readonly TimeSpan LongestSpeedBoost = TimeSpan.FromHours(24);   // Hyperdrive
        internal static readonly TimeSpan LongestIdleBoost  = TimeSpan.FromHours(4);    // IdleRateBoost ad

        static void Clamp(ref string stamp, DateTime latest)
        {
            if (TimeStamps.TryParseUtc(stamp, out var t) && t > latest) stamp = latest.ToString("o");
        }

        /// <summary>
        /// Where offline pay starts: the time the player left, or the end of what was already paid when a clock that
        /// ran ahead was paid for time that had not happened yet.
        /// </summary>
        public static DateTime PayFrom(SaveData save, DateTime left, DateTime now)
        {
            if (!TimeStamps.TryParseUtc(save?.offlinePaidThroughUtc, out var paid)) return left;
            if (paid > now + MaxOwed)
            {
                paid = now + MaxOwed;
                save.offlinePaidThroughUtc = paid.ToString("o");
            }
            return paid > left ? paid : left;
        }

        /// <summary>Remembers what was paid. The dev console's time shift is taken out: it ends with the session.</summary>
        public static void RecordPaid(SaveData save, DateTime from, double seconds)
        {
            if (save == null) return;
            var through = from.AddSeconds(seconds) - GameClock.Offset;
            if (!TimeStamps.TryParseUtc(save.offlinePaidThroughUtc, out var before) || through > before)
                save.offlinePaidThroughUtc = through.ToString("o");
        }

#if UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => s_waitUntil = -1f;
#endif
    }
}
