using System;
using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>
    /// One season (docs/agents/tasks/feature-live-events.md): two weeks, two weekly chapters of staged tasks, three
    /// daily tasks a day, and a 20-tier reward track. Plain data read with JsonUtility from the Remote Config key
    /// <c>season.def</c> or the build's copy in <c>Resources/Seasons/&lt;id&gt;.json</c>, so a new season is data, not a
    /// build. Version 1 (2026-12-22) is the free track only, counted and paid on the client; the server
    /// (season_status / season_claim) takes over points and payouts in phase 2.
    /// </summary>
    [Serializable]
    public class SeasonDefinition
    {
        public string id = "";
        public string name = "";
        /// <summary>First day, 00:00 UTC, "yyyy-MM-dd". A Monday, so the weeks line up with the weekly achievements.</summary>
        public string startUtc = "";
        public int    days = 14;
        /// <summary>Points to clear one tier; tier n (1-based) is reached at n x tierPoints.</summary>
        public int    tierPoints = 100;
        public SeasonTier[] tiers = Array.Empty<SeasonTier>();
        /// <summary>Chapter tasks: week 1, week 2, or 0 for the whole season.</summary>
        public SeasonTask[] tasks = Array.Empty<SeasonTask>();
        /// <summary>The daily pool; <see cref="dailyCount"/> of them are picked each UTC day.</summary>
        public SeasonTask[] daily = Array.Empty<SeasonTask>();
        public int dailyCount = 3;
    }

    [Serializable]
    public class SeasonTier
    {
        public int tier;
        public SeasonReward free = new();
        public SeasonReward premium = new();
    }

    /// <summary>A reward. Several kinds may be set at once (the last tier pays a bundle).</summary>
    [Serializable]
    public class SeasonReward
    {
        public int crystals;
        /// <summary>Entropy worth this many minutes of the player's full current production (as the login calendar).</summary>
        public int entropyMinutes;
        /// <summary>The least entropy the reward pays (a fresh run or the crew world has no production to price; #1047).</summary>
        public long entropy;
        public int prestigeCurrency;

        public bool IsEmpty => crystals <= 0 && entropyMinutes <= 0 && entropy <= 0 && prestigeCurrency <= 0;
    }

    /// <summary>
    /// A staged task: count an achievement trigger (<see cref="AchievementTrigger"/> by name) and pay points at
    /// each stage. A daily task has one stage.
    /// </summary>
    [Serializable]
    public class SeasonTask
    {
        public string id = "";
        /// <summary>An <see cref="AchievementTrigger"/> name: CraftItem, PlaceBuilding, CompleteResearch, Prestige, Login.</summary>
        public string trigger = "";
        /// <summary>Only this item / building / research id counts; empty = any.</summary>
        public string target = "";
        /// <summary>0 = all season, 1 or 2 = that week's chapter (open from the chapter's first day to the season's end).</summary>
        public int    week;
        /// <summary>English text with {0} for the stage's count; localised through Loc.Data.</summary>
        public string text = "";
        public long[] stages = Array.Empty<long>();
        public int[]  points = Array.Empty<int>();
        /// <summary>
        /// Phase 2 bands: other targets for players further in (band 0 Physics, 1 Chemistry, 2 Biology, 3 Engineering,
        /// 4 after the Dyson Sphere). A player uses the entry with the highest band at or below theirs, else
        /// <see cref="stages"/>. Same stage count; the points stay per stage.
        /// </summary>
        public SeasonBand[] bands = Array.Empty<SeasonBand>();
    }

    [Serializable]
    public class SeasonBand
    {
        public int    band;
        public long[] stages = Array.Empty<long>();
    }

    /// <summary>The player's state in one season. Account-wide: a prestige keeps it.</summary>
    [Serializable]
    public class SeasonSaveData
    {
        /// <summary>The season this state belongs to; a different id starts fresh.</summary>
        public string id = "";
        public int    points;
        public List<SeasonCount> progress = new();
        /// <summary>Stages done per task (a task's points are paid once per stage).</summary>
        public List<SeasonCount> stagesDone = new();
        public List<int> claimed = new();
        /// <summary>The UTC day the daily progress belongs to ("yyyy-MM-dd"); a new day starts the dailies over.</summary>
        public string dailyDay = "";
        /// <summary>Login tasks count days, not sessions: the last UTC day a login counted.</summary>
        public string lastLoginDay = "";
        /// <summary>Dev console only: the season starts on this day instead of the definition's ("" = the definition's).</summary>
        public string devStartUtc = "";
        /// <summary>The season_ended event went out for this season (telemetry sends it once).</summary>
        public bool endReported;
        /// <summary>Phase 2: finished stages not yet accepted by the server (SeasonReport); kept across launches.</summary>
        public List<SeasonStageReport> pendingReports = new();
        /// <summary>Phase 2: the stages and claims this save had before the server kept them were sent once.</summary>
        public bool serverSeeded;
        /// <summary>Tiers this save paid before the server kept claims. They stay claimed whatever the server's list says,
        /// so a tier the server would not record (its points came out lower) is never paid twice (#1058).</summary>
        public List<int> paidBeforeServer = new();
        /// <summary>The progress band this season (-1 = not fixed yet); the server keeps the first one it is given.</summary>
        public int band = -1;
        /// <summary>The results card for this season was shown (at the first login after it ended).</summary>
        public bool resultsShown;
    }

    [Serializable]
    public class SeasonCount
    {
        public string id = "";
        public long   count;
    }
}
