using System;
using System.Collections.Generic;
using System.Globalization;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The season rules the server enforces (#642 phase 2, docs/agents/tasks/feature-live-events.md "Server"). Pure C#,
    /// compiled into both the game and the Cloud Code module (CloudCode/PveModule links this file and SeasonDefinition.cs),
    /// so the client and the server agree on dates, the daily picks, points and claims.
    /// <para>
    /// The client counts task progress (as achievements do) and reports each stage it finishes; the server keeps the
    /// points and pays the track, so editing the save can't buy rewards. A report is accepted only when it fits the
    /// season's structure and clock: the task exists, its chapter has opened, a daily belongs to the day it names (today
    /// or yesterday, for a late sync), a "play on N days" stage not before day N. Each stage pays its points once.
    /// </para>
    /// </summary>
    public static class SeasonServerRules
    {
        /// <summary>Reports from the season's last day still land this long after it ends (a phone that was offline).</summary>
        public const int ReportGraceHours = 24;
        /// <summary>Reached tiers can be claimed this long after the season ends (the results card claims them).</summary>
        public const int ClaimGraceDays = 28;
        /// <summary>Progress bands: 0 Physics, 1 Chemistry, 2 Biology, 3 Engineering, 4 after the Dyson Sphere.</summary>
        public const int BandCount = 5;
        public const string DailyPrefix = "d:";

        // ── Dates ─────────────────────────────────────────────────────────────

        public static bool TryParseDay(string day, out DateTime utc) =>
            DateTime.TryParseExact(day ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture,
                                   DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out utc);

        public static string DayKey(DateTime utc) => utc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        public static bool TryStart(SeasonDefinition def, out DateTime start)
        {
            start = default;
            return def != null && TryParseDay(def.startUtc, out start);
        }

        public static DateTime End(DateTime start, SeasonDefinition def) => start.AddDays(Math.Max(1, def?.days ?? 14));

        /// <summary>1-based day of the season.</summary>
        public static int Day(DateTime start, DateTime now) => (int)Math.Floor((now - start).TotalDays) + 1;

        /// <summary>The daily tasks for a UTC day: a fixed pick from the pool, the same on every device and the server.</summary>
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

        // ── Bands ─────────────────────────────────────────────────────────────

        /// <summary>Everything wrong with a definition (empty = usable). Shared with the server module, whose tests check every
        /// file in live-ops/seasons before the Publish Season workflow writes one.</summary>
        public static List<string> Validate(SeasonDefinition def)
        {
            var errors = new List<string>();
            if (def == null) { errors.Add("no definition"); return errors; }
            if (string.IsNullOrEmpty(def.id)) errors.Add("id is empty");
            if (!TryParseDay(def.startUtc, out _)) errors.Add($"startUtc '{def.startUtc}' is not yyyy-MM-dd");
            if (def.days < 1) errors.Add("days must be at least 1");
            if (def.tierPoints < 1) errors.Add("tierPoints must be at least 1");
            for (int i = 0; i < (def.tiers?.Length ?? 0); i++)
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
                    if (t.bands != null)
                        foreach (var b in t.bands)
                        {
                            if (b == null) continue;
                            if (b.band < 1 || b.band >= BandCount) errors.Add($"{where} {t.id}: band {b.band} is not 1-{BandCount - 1}");
                            if (b.stages == null || b.stages.Length != t.stages.Length) { errors.Add($"{where} {t.id}: band {b.band} needs {t.stages.Length} stages"); continue; }
                            for (int s = 1; s < b.stages.Length; s++)
                                if (b.stages[s] <= b.stages[s - 1]) errors.Add($"{where} {t.id}: band {b.band} stages must rise");
                        }
                }
            }
            if (def.tasks != null) foreach (var t in def.tasks) CheckTask(t, "task");
            if (def.daily != null) foreach (var t in def.daily) CheckTask(t, "daily");
            CheckBudget(def, errors);
            return errors;
        }

        // ── Reward budget (#1058) ─────────────────────────────────────────────
        // A season file goes live through Publish Season without a build, and the server pays its crystals into the
        // ledger, where they can't be taken back. These caps stop a typo ("crystals": 15000) before it reaches players.
        // Season 0 and 1 pay 625 crystals + 190 prestige currency on the free track; the premium row's budget is the
        // design's per-season cap (tasks/feature-live-events.md). Raise a cap here, in review, to pay more.

        public const int FreeTrackCrystalsMax    = 700;
        public const int FreeTrackPrestigeMax    = 200;
        public const int PremiumCrystalsMax      = 1500;
        public const int PremiumPrestigeMax      = 400;
        public const int TierCrystalsMax         = 200;
        public const int TierPrestigeMax         = 60;
        public const int TierEntropyMinutesMax   = 8 * 60;
        public const long TierEntropyFloorMax    = 100_000;

        static void CheckBudget(SeasonDefinition def, List<string> errors)
        {
            if (def.tiers == null) return;
            long freeC = 0, freeP = 0, premC = 0, premP = 0;
            foreach (var t in def.tiers)
            {
                if (t == null) continue;
                CheckReward(t.free, $"tier {t.tier} free", errors);
                CheckReward(t.premium, $"tier {t.tier} premium", errors);
                freeC += Math.Max(0, t.free?.crystals ?? 0);
                freeP += Math.Max(0, t.free?.prestigeCurrency ?? 0);
                premC += Math.Max(0, t.premium?.crystals ?? 0);
                premP += Math.Max(0, t.premium?.prestigeCurrency ?? 0);
            }
            if (freeC > FreeTrackCrystalsMax) errors.Add($"free track pays {freeC} crystals (cap {FreeTrackCrystalsMax})");
            if (freeP > FreeTrackPrestigeMax) errors.Add($"free track pays {freeP} prestige currency (cap {FreeTrackPrestigeMax})");
            if (premC > PremiumCrystalsMax) errors.Add($"premium track pays {premC} crystals (cap {PremiumCrystalsMax})");
            if (premP > PremiumPrestigeMax) errors.Add($"premium track pays {premP} prestige currency (cap {PremiumPrestigeMax})");
        }

        static void CheckReward(SeasonReward r, string where, List<string> errors)
        {
            if (r == null) return;
            if (r.crystals < 0 || r.prestigeCurrency < 0 || r.entropyMinutes < 0 || r.entropy < 0) errors.Add($"{where}: negative reward");
            if (r.crystals > TierCrystalsMax) errors.Add($"{where}: {r.crystals} crystals (cap {TierCrystalsMax} a tier)");
            if (r.prestigeCurrency > TierPrestigeMax) errors.Add($"{where}: {r.prestigeCurrency} prestige currency (cap {TierPrestigeMax} a tier)");
            if (r.entropyMinutes > TierEntropyMinutesMax) errors.Add($"{where}: {r.entropyMinutes} entropy minutes (cap {TierEntropyMinutesMax} a tier)");
            if (r.entropy > TierEntropyFloorMax) errors.Add($"{where}: {r.entropy} flat entropy (cap {TierEntropyFloorMax} a tier)");
        }

        public static int ClampBand(int band) => Math.Max(0, Math.Min(BandCount - 1, band));

        /// <summary>A task's stage targets for a band: the entry with the highest band at or below it, else the task's own.</summary>
        public static long[] StagesFor(SeasonTask task, int band)
        {
            if (task == null) return Array.Empty<long>();
            long[] best = task.stages ?? Array.Empty<long>();
            int bestBand = -1;
            if (task.bands != null)
                foreach (var b in task.bands)
                    if (b?.stages != null && b.stages.Length == best.Length && b.band <= band && b.band > bestBand)
                    {
                        best = b.stages;
                        bestBand = b.band;
                    }
            return best;
        }

        /// <summary>Fixes the player's band the first time the server hears one; later calls can't change it.</summary>
        public static bool FixBand(SeasonServerState state, int band)
        {
            if (state == null || state.band >= 0 || band < 0) return false;
            state.band = ClampBand(band);
            return true;
        }

        // ── Reports ───────────────────────────────────────────────────────────

        /// <summary>The key a stage is stored under: the task id for chapter tasks, "d:&lt;day&gt;:&lt;id&gt;" for a daily.</summary>
        public static string Key(SeasonStageReport r) =>
            string.IsNullOrEmpty(r?.day) ? r?.task ?? "" : DailyPrefix + r.day + ":" + r.task;

        /// <summary>
        /// Applies one reported stage: adds the points of every stage from the last recorded one up to
        /// <see cref="SeasonStageReport.stage"/> and records it. Returns the points added (0 for a repeat or a refusal,
        /// with <paramref name="error"/> set for a refusal).
        /// </summary>
        public static int Report(SeasonDefinition def, SeasonServerState state, DateTime now, SeasonStageReport report, out string error)
        {
            error = null;
            if (def == null || state == null || report == null) { error = SeasonErrors.BadReport; return 0; }
            if (!TryStart(def, out var start)) { error = SeasonErrors.NoSeason; return 0; }
            var end = End(start, def);
            if (now < start) { error = SeasonErrors.NotStarted; return 0; }
            if (now >= end.AddHours(ReportGraceHours)) { error = SeasonErrors.Ended; return 0; }

            SeasonTask task;
            if (string.IsNullOrEmpty(report.day))
            {
                task = Find(def.tasks, report.task);
                if (task == null) { error = SeasonErrors.UnknownTask; return 0; }
                // A chapter opens on its week's first day.
                if (task.week > 0 && now < start.AddDays(7 * (task.week - 1))) { error = SeasonErrors.NotOpen; return 0; }
            }
            else
            {
                if (!TryParseDay(report.day, out var day) || day < start || day >= end) { error = SeasonErrors.BadDay; return 0; }
                // Today's dailies, or yesterday's from a phone that synced late; never a future day.
                if (day > now.Date || day < now.Date.AddDays(-1)) { error = SeasonErrors.BadDay; return 0; }
                task = Find(DailyFor(def, day).ToArray(), report.task);
                if (task == null) { error = SeasonErrors.UnknownTask; return 0; }
            }

            var targets = StagesFor(task, state.band);
            if (report.stage < 1 || report.stage > targets.Length) { error = SeasonErrors.BadStage; return 0; }
            // "Play on N days" can't reach N before the season's day N.
            if (task.trigger == "Login" && targets[report.stage - 1] > Day(start, now)) { error = SeasonErrors.TooSoon; return 0; }

            string key = Key(report);
            int done = (int)Get(state.stages, key);
            if (report.stage <= done) return 0;   // already counted: a repeat is fine
            int points = 0;
            for (int s = done; s < report.stage; s++)
                points += task.points != null && s < task.points.Length ? Math.Max(0, task.points[s]) : 0;
            Set(state.stages, key, report.stage);
            state.points = (int)Math.Min(int.MaxValue, (long)state.points + points);
            return points;
        }

        // ── Claims ────────────────────────────────────────────────────────────

        /// <summary>
        /// Marks a reached tier claimed and returns its free reward, or null with <paramref name="error"/> set. Open from
        /// the season's start until <see cref="ClaimGraceDays"/> after its end.
        /// </summary>
        public static SeasonReward Claim(SeasonDefinition def, SeasonServerState state, DateTime now, int tier, out string error)
        {
            error = null;
            if (def == null || state == null) { error = SeasonErrors.NoSeason; return null; }
            if (!TryStart(def, out var start)) { error = SeasonErrors.NoSeason; return null; }
            if (now < start) { error = SeasonErrors.NotStarted; return null; }
            if (now >= End(start, def).AddDays(ClaimGraceDays)) { error = SeasonErrors.Ended; return null; }
            SeasonTier t = null;
            if (def.tiers != null) foreach (var x in def.tiers) if (x != null && x.tier == tier) t = x;
            if (t == null || t.free == null || t.free.IsEmpty) { error = SeasonErrors.BadTier; return null; }
            if (def.tierPoints <= 0 || state.points < (long)tier * def.tierPoints) { error = SeasonErrors.NotReached; return null; }
            if (state.claimed.Contains(tier)) { error = SeasonErrors.Claimed; return null; }
            state.claimed.Add(tier);
            return t.free;
        }

        /// <summary>
        /// Records a tier a version 1 save paid on the client before the server kept claims: marks it claimed with no
        /// points check (the server may have heard fewer of the save's stages: past days' dailies are gone) and pays
        /// nothing. Null with <paramref name="error"/> set when the tier doesn't exist or is already claimed (#1058).
        /// </summary>
        public static SeasonReward Record(SeasonDefinition def, SeasonServerState state, int tier, out string error)
        {
            error = null;
            if (def == null || state == null) { error = SeasonErrors.NoSeason; return null; }
            SeasonTier t = null;
            if (def.tiers != null) foreach (var x in def.tiers) if (x != null && x.tier == tier) t = x;
            if (t == null || t.free == null || t.free.IsEmpty) { error = SeasonErrors.BadTier; return null; }
            if (state.claimed.Contains(tier)) { error = SeasonErrors.Claimed; return null; }
            state.claimed.Add(tier);
            return t.free;
        }

        /// <summary>Puts a claim back (the crystal payment failed), so the next claim pays it.</summary>
        public static void Unclaim(SeasonServerState state, int tier) => state?.claimed.Remove(tier);

        // ── Helpers ───────────────────────────────────────────────────────────

        static SeasonTask Find(SeasonTask[] tasks, string id)
        {
            if (tasks == null || string.IsNullOrEmpty(id)) return null;
            foreach (var t in tasks) if (t != null && t.id == id) return t;
            return null;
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
    }

    /// <summary>The server's record of a player's season (protected player data <c>season_&lt;id&gt;</c>).</summary>
    [Serializable]
    public class SeasonServerState
    {
        public string id = "";
        public int    points;
        /// <summary>The progress band, fixed by the first call that sends one (-1 = not yet).</summary>
        public int    band = -1;
        /// <summary>Stages recorded per key (<see cref="SeasonServerRules.Key"/>).</summary>
        public List<SeasonCount> stages = new List<SeasonCount>();
        public List<int> claimed = new List<int>();
    }

    /// <summary>One finished stage the client reports. <c>day</c> ("yyyy-MM-dd") only for a daily task.</summary>
    [Serializable]
    public class SeasonStageReport
    {
        public string task = "";
        public string day = "";
        public int    stage;
    }

    [Serializable]
    public class SeasonReportRequest
    {
        public List<SeasonStageReport> reports = new List<SeasonStageReport>();
    }

    /// <summary>season_settings / settings (custom item, made by hand per environment). Missing = on, any season.</summary>
    [Serializable]
    public class SeasonSettings
    {
        public bool enabled = true;
        /// <summary>Seasons this environment runs; empty = any season the server has a definition for.</summary>
        public List<string> seasons = new List<string>();
    }

    /// <summary>What SeasonStatus, SeasonReport and SeasonClaim return.</summary>
    [Serializable]
    public class SeasonServerResponse
    {
        public string error;
        public string serverNowUtc;
        public string seasonId;
        public int    points;
        public int    band = -1;
        public List<int> claimed = new List<int>();
        /// <summary>SeasonReport: points the reports added; and each refused report as "key: error".</summary>
        public int    added;
        public List<string> refused = new List<string>();
        /// <summary>SeasonClaim: the tier's free reward; crystalsPaid = the server put its crystals in the ledger.</summary>
        public int    tier;
        public SeasonReward reward;
        public bool   crystalsPaid;
    }

    public static class SeasonErrors
    {
        public const string Disabled    = "disabled";      // season_settings switched seasons off here
        public const string NoSeason    = "no_season";     // the server has no definition for that id
        public const string NotStarted  = "not_started";
        public const string Ended       = "ended";
        public const string BadReport   = "bad_report";
        public const string UnknownTask = "unknown_task";
        public const string NotOpen     = "not_open";      // the chapter's week hasn't started
        public const string BadDay      = "bad_day";       // a daily for a day that isn't today or yesterday
        public const string BadStage    = "bad_stage";
        public const string TooSoon     = "too_soon";      // "play on N days" before day N
        public const string BadTier     = "bad_tier";
        public const string NotReached  = "not_reached";
        public const string Claimed     = "claimed";
    }
}
