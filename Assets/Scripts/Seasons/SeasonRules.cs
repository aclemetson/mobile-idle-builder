using System;
using System.Collections.Generic;
using System.Globalization;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The season's rules, pure and clock-free (the caller passes "now"), so they are tested without a scene:
    /// dates, which tasks are open, counting an event, the tier reached and what can be claimed.
    /// </summary>
    public static class SeasonRules
    {
        public const string DailyPrefix = "d:";

        // ── Dates ─────────────────────────────────────────────────────────────

        public static bool TryParseDay(string day, out DateTime utc) =>
            DateTime.TryParseExact(day ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out utc);

        public static string DayKey(DateTime utc) => utc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        /// <summary>The season's first day: the dev start when set, else the definition's.</summary>
        public static bool TryStart(SeasonDefinition def, SeasonSaveData state, out DateTime start)
        {
            start = default;
            if (def == null) return false;
            if (state != null && !string.IsNullOrEmpty(state.devStartUtc) && TryParseDay(state.devStartUtc, out start)) return true;
            return TryParseDay(def.startUtc, out start);
        }

        public static DateTime End(DateTime start, SeasonDefinition def) => start.AddDays(Math.Max(1, def?.days ?? 14));

        public static bool IsLive(SeasonDefinition def, SeasonSaveData state, DateTime now) =>
            TryStart(def, state, out var start) && now >= start && now < End(start, def);

        /// <summary>1-based day of the season (1 on the first day).</summary>
        public static int Day(DateTime start, DateTime now) => (int)Math.Floor((now - start).TotalDays) + 1;

        /// <summary>The current week's chapter, 1 or 2.</summary>
        public static int Week(DateTime start, DateTime now) => Math.Max(1, (Day(start, now) - 1) / 7 + 1);

        // ── Tasks ─────────────────────────────────────────────────────────────

        /// <summary>A chapter task is open from its week's first day to the season's end; week 0 is open all season.</summary>
        public static bool IsOpen(SeasonTask task, int week) => task != null && (task.week <= 0 || task.week <= week);

        /// <summary>The daily tasks for a UTC day: a fixed pick from the pool, the same on every device.</summary>
        public static List<SeasonTask> DailyFor(SeasonDefinition def, DateTime day)
        {
            var result = new List<SeasonTask>();
            var pool = def?.daily;
            if (pool == null || pool.Length == 0) return result;
            int count = Math.Min(Math.Max(0, def.dailyCount), pool.Length);
            // The day number slides a window along the pool, so the set changes every day and repeats in a cycle.
            int dayNumber = (int)(day.Date - new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalDays;
            int offset = (dayNumber % pool.Length + pool.Length) % pool.Length;
            for (int i = 0; i < count; i++) result.Add(pool[(offset + i) % pool.Length]);
            return result;
        }

        public static long Get(List<SeasonCount> list, string id)
        {
            if (list == null) return 0;
            foreach (var c in list) if (c != null && c.id == id) return c.count;
            return 0;
        }

        static void Set(List<SeasonCount> list, string id, long value)
        {
            foreach (var c in list)
                if (c != null && c.id == id) { c.count = value; return; }
            list.Add(new SeasonCount { id = id, count = value });
        }

        /// <summary>Starts the state over when it belongs to another season (keeping a dev start), and the dailies on a new day.</summary>
        public static void Prepare(SeasonSaveData state, SeasonDefinition def, DateTime now)
        {
            if (state == null || def == null) return;
            if (state.id != def.id)
            {
                string devStart = state.devStartUtc;
                state.id = def.id;
                state.points = 0;
                state.progress.Clear();
                state.stagesDone.Clear();
                state.claimed.Clear();
                state.dailyDay = "";
                state.lastLoginDay = "";
                state.devStartUtc = devStart;
                state.endReported = false;
            }
            string today = DayKey(now);
            if (state.dailyDay != today)
            {
                state.progress.RemoveAll(c => c == null || c.id.StartsWith(DailyPrefix, StringComparison.Ordinal));
                state.stagesDone.RemoveAll(c => c == null || c.id.StartsWith(DailyPrefix, StringComparison.Ordinal));
                state.dailyDay = today;
            }
        }

        /// <summary>What <see cref="Roll"/> found for telemetry: a played day that closed, a season that ended.</summary>
        public struct Rollover
        {
            public bool   dayClosed;
            public int    closedDay;     // 1-based season day
            public int    dailiesDone;
            public int    dailiesTotal;
            public bool   ended;
            public string endedId;
            public int    endedTier;
            public int    endedPoints;
            public int    endedClaimed;
        }

        /// <summary>
        /// <see cref="Prepare"/>, reporting what it closes: the last played day's daily count (that day inside the
        /// season) and a season the player took part in (points or claims) that ended, once: a new season id
        /// replacing it, or this season's end passing (marked in <see cref="SeasonSaveData.endReported"/>).
        /// </summary>
        public static Rollover Roll(SeasonSaveData state, SeasonDefinition def, DateTime now)
        {
            var r = new Rollover();
            if (state == null || def == null) return r;
            bool took = state.points > 0 || state.claimed.Count > 0;
            if (!string.IsNullOrEmpty(state.id) && state.id != def.id)
            {
                if (took && !state.endReported) Ended(ref r, state, def);
            }
            else if (!string.IsNullOrEmpty(state.dailyDay) && state.dailyDay != DayKey(now)
                     && TryParseDay(state.dailyDay, out var played) && TryStart(def, state, out var start)
                     && played >= start && played < End(start, def))
            {
                r.dayClosed    = true;
                r.closedDay    = Day(start, played);
                r.dailiesDone  = DailiesDone(state, def);
                r.dailiesTotal = Math.Max(0, def.dailyCount);
            }
            Prepare(state, def, now);
            if (state.id == def.id && !state.endReported && (state.points > 0 || state.claimed.Count > 0)
                && TryStart(def, state, out var s0) && now >= End(s0, def))
            {
                Ended(ref r, state, def);
                state.endReported = true;
            }
            return r;
        }

        static void Ended(ref Rollover r, SeasonSaveData state, SeasonDefinition def)
        {
            r.ended        = true;
            r.endedId      = state.id;
            r.endedPoints  = state.points;
            r.endedTier    = TierReached(def, state.points);
            r.endedClaimed = state.claimed.Count;
        }

        /// <summary>Daily tasks of the state's day with every stage done.</summary>
        public static int DailiesDone(SeasonSaveData state, SeasonDefinition def)
        {
            int n = 0;
            if (state?.stagesDone == null || def?.daily == null) return 0;
            foreach (var c in state.stagesDone)
            {
                if (c == null || !c.id.StartsWith(DailyPrefix, StringComparison.Ordinal)) continue;
                string id = c.id.Substring(DailyPrefix.Length);
                foreach (var t in def.daily)
                    if (t != null && t.id == id && c.count >= Math.Max(1, t.stages?.Length ?? 1)) { n++; break; }
            }
            return n;
        }

        /// <summary>Time constant of the craft-rate average: about the last half hour of play.</summary>
        public const double CraftRateWindowSeconds = 1800d;

        /// <summary>
        /// Folds <paramref name="crafted"/> items made over <paramref name="seconds"/> of play into the moving
        /// average (the first sample sets it). A sample with no time is ignored.
        /// </summary>
        public static double UpdateCraftRate(double rate, long crafted, double seconds)
        {
            if (seconds <= 0d) return rate;
            double sample = Math.Max(0L, crafted) / seconds;
            if (rate <= 0d) return sample;
            double alpha = 1d - Math.Exp(-seconds / CraftRateWindowSeconds);
            return rate + (sample - rate) * alpha;
        }

        public static double RateOf(List<SeasonRate> rates, int site)
        {
            if (rates != null) foreach (var r in rates) if (r != null && r.site == site) return r.rate;
            return 0d;
        }

        public static void SetRate(List<SeasonRate> rates, int site, double rate)
        {
            if (rates == null) return;
            foreach (var r in rates) if (r != null && r.site == site) { r.rate = rate; return; }
            rates.Add(new SeasonRate { site = site, rate = rate });
        }

        /// <summary>The summed rate of <paramref name="sites"/> (a site with no measured rate adds nothing).</summary>
        public static double TotalRate(List<SeasonRate> rates, IEnumerable<int> sites)
        {
            double total = 0d;
            if (sites != null) foreach (int s in sites) total += RateOf(rates, s);
            return total;
        }

        /// <summary>
        /// Items idle time counts toward the "make items" tasks: the live craft rate x the capped time away x the
        /// idle collection rate (the same cap and rate the idle payout uses).
        /// </summary>
        public static long IdleCrafts(double craftRate, double cappedSeconds, double collectionRate)
        {
            if (craftRate <= 0d || cappedSeconds <= 0d || collectionRate <= 0d) return 0;
            return (long)Math.Floor(craftRate * cappedSeconds * collectionRate);
        }

        /// <summary>A task completed a stage this event.</summary>
        public struct StageDone
        {
            public SeasonTask task;
            public int stage;    // 1-based
            public int points;
            public bool daily;
        }

        /// <summary>
        /// Counts one achievement event against every open task (chapter and today's dailies) and pays the points of
        /// each stage it completes. Login counts once per UTC day. Returns the stages completed, empty if none.
        /// </summary>
        public static List<StageDone> Count(SeasonDefinition def, SeasonSaveData state, DateTime now,
                                            AchievementTrigger trigger, string targetId, long delta, bool absolute)
        {
            var done = new List<StageDone>();
            if (def == null || state == null || !IsLive(def, state, now) || delta <= 0) return done;
            Prepare(state, def, now);
            TryStart(def, state, out var start);
            int week = Week(start, now);

            if (trigger == AchievementTrigger.Login)
            {
                string today = DayKey(now);
                if (state.lastLoginDay == today) return done;
                state.lastLoginDay = today;
                delta = 1;
                absolute = false;
            }

            string name = trigger.ToString();
            if (def.tasks != null)
                foreach (var task in def.tasks)
                    if (IsOpen(task, week)) CountTask(task, task.id, false, name, targetId, delta, absolute, state, done);
            foreach (var task in DailyFor(def, now))
                CountTask(task, DailyPrefix + task.id, true, name, targetId, delta, absolute, state, done);
            return done;
        }

        static void CountTask(SeasonTask task, string key, bool daily, string trigger, string targetId, long delta, bool absolute,
                              SeasonSaveData state, List<StageDone> done)
        {
            if (task == null || task.trigger != trigger || task.stages == null || task.stages.Length == 0) return;
            if (!string.IsNullOrEmpty(task.target) && task.target != targetId) return;
            int stagesDone = (int)Get(state.stagesDone, key);
            if (stagesDone >= task.stages.Length) return;

            long current = Get(state.progress, key);
            long updated = absolute ? Math.Max(current, delta) : SafeAdd(current, delta);
            Set(state.progress, key, updated);

            while (stagesDone < task.stages.Length && updated >= task.stages[stagesDone])
            {
                int pts = task.points != null && stagesDone < task.points.Length ? Math.Max(0, task.points[stagesDone]) : 0;
                stagesDone++;
                state.points = (int)Math.Min(int.MaxValue, (long)state.points + pts);
                done.Add(new StageDone { task = task, stage = stagesDone, points = pts, daily = daily });
            }
            Set(state.stagesDone, key, stagesDone);
        }

        static long SafeAdd(long a, long b) => b > 0 && a > long.MaxValue - b ? long.MaxValue : a + b;

        // ── Track ─────────────────────────────────────────────────────────────

        public static int TierCount(SeasonDefinition def) => def?.tiers?.Length ?? 0;

        /// <summary>Tiers reached (0 to the tier count).</summary>
        public static int TierReached(SeasonDefinition def, int points)
        {
            if (def == null || def.tierPoints <= 0) return 0;
            return Math.Min(TierCount(def), Math.Max(0, points) / def.tierPoints);
        }

        public static SeasonTier TierAt(SeasonDefinition def, int tier)
        {
            if (def?.tiers == null) return null;
            foreach (var t in def.tiers) if (t != null && t.tier == tier) return t;
            return null;
        }

        /// <summary>The free reward of a reached, unclaimed tier with something on its free row.</summary>
        public static bool CanClaim(SeasonDefinition def, SeasonSaveData state, int tier)
        {
            if (def == null || state == null || state.id != def.id) return false;
            if (tier < 1 || tier > TierReached(def, state.points) || state.claimed.Contains(tier)) return false;
            var t = TierAt(def, tier);
            return t != null && t.free != null && !t.free.IsEmpty;
        }

        public static int ClaimableCount(SeasonDefinition def, SeasonSaveData state)
        {
            int n = 0;
            for (int tier = 1; tier <= TierCount(def); tier++) if (CanClaim(def, state, tier)) n++;
            return n;
        }

        /// <summary>Marks a tier claimed and returns its free reward, or null when it can't be claimed.</summary>
        public static SeasonReward Claim(SeasonDefinition def, SeasonSaveData state, int tier)
        {
            if (!CanClaim(def, state, tier)) return null;
            state.claimed.Add(tier);
            return TierAt(def, tier).free;
        }

        /// <summary>Points still needed for the next tier, or 0 when the track is done.</summary>
        public static int PointsToNext(SeasonDefinition def, int points)
        {
            if (def == null || def.tierPoints <= 0 || TierReached(def, points) >= TierCount(def)) return 0;
            return def.tierPoints - Math.Max(0, points) % def.tierPoints;
        }

        /// <summary>
        /// Checks a definition: a tier per number from 1, known triggers, stages rising with a points value each.
        /// Returns the problems found (empty = fine); the service refuses a definition with problems.
        /// </summary>
        public static List<string> Validate(SeasonDefinition def)
        {
            var errors = new List<string>();
            if (def == null) { errors.Add("no definition"); return errors; }
            if (string.IsNullOrEmpty(def.id)) errors.Add("id is empty");
            if (!TryParseDay(def.startUtc, out _)) errors.Add($"startUtc '{def.startUtc}' is not yyyy-MM-dd");
            if (def.days < 1) errors.Add("days must be at least 1");
            if (def.tierPoints < 1) errors.Add("tierPoints must be at least 1");
            for (int i = 0; i < TierCount(def); i++)
                if (def.tiers[i] == null || def.tiers[i].tier != i + 1) errors.Add($"tier {i + 1} is missing or out of order");
            var ids = new HashSet<string>();
            void CheckTask(SeasonTask t, string where)
            {
                if (t == null) { errors.Add($"{where}: empty task"); return; }
                if (string.IsNullOrEmpty(t.id) || !ids.Add(where + t.id)) errors.Add($"{where}: task id '{t.id}' empty or repeated");
                if (!Enum.TryParse<AchievementTrigger>(t.trigger, out _)) errors.Add($"{where} {t.id}: unknown trigger '{t.trigger}'");
                if (t.stages == null || t.stages.Length == 0) errors.Add($"{where} {t.id}: no stages");
                else
                {
                    if (t.points == null || t.points.Length != t.stages.Length) errors.Add($"{where} {t.id}: one points value per stage");
                    for (int s = 1; s < t.stages.Length; s++)
                        if (t.stages[s] <= t.stages[s - 1]) errors.Add($"{where} {t.id}: stages must rise");
                }
            }
            if (def.tasks != null) foreach (var t in def.tasks) CheckTask(t, "task");
            if (def.daily != null) foreach (var t in def.daily) CheckTask(t, "daily");
            return errors;
        }

        /// <summary>Points on offer all season: chapter and season tasks plus every day's dailies (for the pace check).</summary>
        public static int PointsOnOffer(SeasonDefinition def)
        {
            if (def == null) return 0;
            long sum = 0;
            if (def.tasks != null) foreach (var t in def.tasks) if (t?.points != null) foreach (int p in t.points) sum += p;
            if (TryParseDay(def.startUtc, out var start))
                for (int d = 0; d < def.days; d++)
                    foreach (var t in DailyFor(def, start.AddDays(d))) if (t?.points != null) foreach (int p in t.points) sum += p;
            return (int)Math.Min(int.MaxValue, sum);
        }
    }
}
