namespace MobileIdleBuilder
{
    /// <summary>The value type a feature flag carries. Used by the fetch path to read the
    /// type-appropriate value from Remote Config and store its invariant string form.</summary>
    public enum FlagType { Bool, Float, Int, String }

    /// <summary>One registered flag: its remote key and value type.</summary>
    public readonly struct FlagDef
    {
        public readonly string   Key;
        public readonly FlagType Type;
        public FlagDef(string key, FlagType type) { Key = key; Type = type; }
    }

    /// <summary>How rewarded ads run (<c>ads.mode</c>). Production builds are always <see cref="Real"/>.</summary>
    public enum AdsMode
    {
        /// <summary>No ad: a card with Finish / Skip that closes at once (internal testing).</summary>
        Empty,
        /// <summary>No ad network: a countdown as long as a real ad (beta testers).</summary>
        Simulated,
        /// <summary>The ad network (LevelPlay); in the Editor the instant mock.</summary>
        Real,
    }

    /// <summary>How real-money purchases run (<c>iap.mode</c>). Production builds are <see cref="Disabled"/> or <see cref="Real"/>.</summary>
    public enum IapMode
    {
        /// <summary>No purchases: the shop hides the Crystals tab.</summary>
        Disabled,
        /// <summary>In-game pretend purchases, no limit.</summary>
        Simulated,
        /// <summary>In-game pretend purchases out of a monthly test budget (beta testers).</summary>
        SimulatedBudget,
        /// <summary>The store. Store test accounts (license testers, sandbox) are not charged.</summary>
        Real,
    }

    /// <summary>
    /// Single source of truth for every feature flag: keys, default values, and typed accessors.
    /// Accessors are null-safe — if <see cref="FeatureFlagService"/> is not yet in the scene or has
    /// not resolved values, they return the compile-time default (the always-safe shipped state).
    ///
    /// Adding a flag: add a key constant + accessor here, add it to <see cref="All"/>, create the key
    /// in the Unity Remote Config dashboard for each environment, then wire the gate. Keep
    /// docs/agents/feature-flags.md in sync.
    /// </summary>
    public static class FeatureFlags
    {
        // ── Keys ──────────────────────────────────────────────────────────────
        public const string PveEnabledKey         = "pve.enabled";
        public const string EngineeringEnabledKey = "engineering.enabled";
        public const string IapModeKey            = "iap.mode";
        public const string IapBudgetUsdKey       = "iap.simulated_budget_usd";
        public const string EconomyEnabledKey     = "economy.enabled";
        public const string AdsEnabledKey         = "ads.enabled";
        public const string AdsModeKey            = "ads.mode";
        public const string AdsSimulatedSecondsKey = "ads.simulated_seconds";
        public const string CloudSaveEnabledKey   = "cloudsave.enabled";
        public const string DailyEventsEnabledKey = "dailyevents.enabled";
        // Seasons (#642, docs/agents/tasks/feature-live-events.md): off everywhere until an environment turns it on.
        public const string SeasonEnabledKey = "season.enabled";
        public const string SeasonIdKey      = "season.id";
        public const string SeasonDefKey     = "season.def";
        public const string NotificationsEnabledKey = "notifications.enabled";
        public const string PushEnabledKey          = "push.enabled";
        public const string MaintenanceEnabledKey = "maintenance.enabled";
        public const string MaintenanceMessageKey = "maintenance.message";
        public const string MaintenanceUntilUtcKey = "maintenance.untilUtc";
        public const string MaintenanceStartsUtcKey = "maintenance.startsUtc";
        public const string MaintenancePollSecondsKey = "maintenance.pollSeconds";
        public const string AnalyticsEnabledKey    = "analytics.enabled";
        public const string AnalyticsPhaseKey      = "analytics.phase";
        public const string AnalyticsStudioEnabledKey = "analytics.studio.enabled";   // our own event store (#864)
        public const string AnalyticsStudioUrlKey     = "analytics.studio.url";
        public const string GameDataUpdatedUtcKey  = "gamedata.updatedUtc";
        public const string GameDataVersionKey     = "gamedata.version";
        public const string GameDataNoticeTitleKey = "gamedata.noticeTitle";
        public const string GameDataNoticeMessageKey = "gamedata.noticeMessage";
        public const string GameDataOverridesKey   = "gamedata.overrides";
        public const string GameDataPackKey        = "gamedata.pack";          // which data pack each build runs (#765)
        public const string GameDataPackEnabledKey = "gamedata.pack.enabled";
        public const string GameDataNoticePackKey  = "gamedata.noticePack";    // sha256 of the pack the notice is about (#766)
        public const string WhatsNewVersionKey     = "whatsnew.version";   // written by CI with the notes (#502)
        public const string WhatsNewNotesKey       = "whatsnew.notes";
        public const string BroadcastIdKey         = "broadcast.id";   // dev broadcast (#661), written by dev-broadcast.yml
        public const string BroadcastTitleKey      = "broadcast.title";
        public const string BroadcastMessageKey    = "broadcast.message";
        public const string BroadcastUntilUtcKey   = "broadcast.untilUtc";
        public const string BroadcastMinVersionKey = "broadcast.minVersion";
        public const string WipeAtUtcKey           = "wipe.atUtc";   // scheduled tester reset (TesterWipe), written by dev-wipe.yml
        public const string FeedbackEmailKey       = "links.feedbackEmail";
        public const string PrivacyPolicyUrlKey    = "links.privacyPolicyUrl";
        public const string DiscordUrlKey          = "links.discordUrl";
        public const string BugReportUrlKey        = "links.bugReportUrl";   // QA builds: Settings > Report a bug (f6)
        public const string TesterLinkUrlKey       = "links.testerLinkUrl";  // test builds: Settings > Tester page
        public const string UpdateEnabledKey       = "update.enabled";
        public const string UpdateLatestAndroidKey = "update.latest.android";
        public const string UpdateLatestIosKey     = "update.latest.ios";
        public const string UpdateMinimumAndroidKey = "update.minimum.android";
        public const string UpdateMinimumIosKey    = "update.minimum.ios";
        public const string UpdateUrlAndroidKey    = "update.url.android";
        public const string UpdateUrlIosKey        = "update.url.ios";
        public const string UpdateMessageKey       = "update.message";

        // ── Defaults ──────────────────────────────────────────────────────────
        // Chosen so a total fetch failure leaves the game in its current shipped behavior.
        public const bool PveEnabledDefault         = true;  // weekly PvE tournaments (kill-switch; backend: docs/runbooks/pve-backend-setup.md)
        // ads.mode and iap.mode default per build (ResolveAdsMode / ResolveIapMode), so a QA build is right even when
        // the qa Remote Config fetch fails. Blank = use that default.
        public const string ModeDefault             = "";
        public const int  IapBudgetUsdDefault       = 20;    // simulated_budget: US dollars per UTC calendar month
        public const int  AdsSimulatedSecondsDefault = 30;   // a usual rewarded-ad length; clamped to 5-120
        // Engineering (the one crew world, tasks c13 and C2a). Hidden until the crew world lands for the soft launch;
        // the development environment sets it true. Default off so a fetch failure never shows an unfinished world.
        public const bool EngineeringEnabledDefault = false;
        // Server-held Crystals (docs/agents/tasks/feature-economy-crystals.md). Off = the save holds the balance (shipped behaviour).
        public const bool EconomyEnabledDefault     = false;
        public const bool AdsEnabledDefault         = true;  // rewarded-ad placements + Free Rewards panel
        public const bool CloudSaveEnabledDefault   = true;
        public const bool DailyEventsEnabledDefault = true;
        public const bool SeasonEnabledDefault = false;
        public const bool NotificationsEnabledDefault = true;  // local OS notifications (storage full, research done, ...)
        public const bool PushEnabledDefault          = true;  // remote push registration (UGS Push); also needs analytics.enabled
        public const bool MaintenanceEnabledDefault = false; // default off => fail-open (never locks players out)
        public const string MaintenanceMessageDefault = "We're performing scheduled maintenance. Please check back soon."; // loc:text
        public const string MaintenanceUntilUtcDefault = ""; // ISO-8601 UTC; blank => no time line shown
        public const string MaintenanceStartsUtcDefault = ""; // ISO-8601 UTC; blank => maintenance.enabled applies at once (#224)
        public const int    MaintenancePollSecondsDefault = 300; // mid-session re-fetch interval, clamped by MaintenancePollSchedule
        public const bool   AnalyticsEnabledDefault  = false;     // opt-in: telemetry stays off until a collection phase is opened
        public const string AnalyticsPhaseDefault    = "default"; // label stamped on every event so phases are segmentable
        public const bool   AnalyticsStudioEnabledDefault = false;   // on once the privacy policy covers it, per environment
        public const string AnalyticsStudioUrlDefault     = "https://clemteksoftworks.com/api/telemetry";
        // Game-data update notice. updatedUtc drives the once-per-publish popup (blank => never show);
        // version is the human-facing label / low-cardinality telemetry dimension. Defaults keep a fresh
        // install (or any fetch failure) silent until the dashboard publishes a stamp.
        public const string GameDataUpdatedUtcDefault  = "";              // ISO-8601 UTC; blank => no notice
        public const int    GameDataVersionDefault     = 0;
        public const string GameDataNoticeTitleDefault = "Game Updated"; // loc:text
        public const string GameDataNoticeMessageDefault = "We've adjusted some game values to improve balance. Tap to continue."; // loc:text
        // Curated scalar overrides applied onto the baked ScriptableObjects at boot (config/items/research).
        // JSON blob; default empty => no overrides, the build runs its baked baseline. See GameDataOverrides.
        public const string GameDataOverridesDefault = "{}";
        // Live-ops data pack (GameDataPackService, #765): blank => every build runs its own numbers. The switch takes all
        // packs off at the next launch without touching the pointer.
        public const string GameDataPackDefault        = "";
        public const bool   GameDataPackEnabledDefault = true;
        // The publish workflow writes the announced pack's sha256 here with the notice (#766): the card then waits until
        // that pack is the one running, and a build the pack is not for never shows it. Blank => show at once.
        public const string GameDataNoticePackDefault  = "";
        // What's-new notes (#502): CI writes both from docs/whats-new.md on each release. Blank => no notice.
        public const string WhatsNewDefault = "";
        // Dev broadcast (#661): blank id or message => no notice. All broadcast.* keys default blank.
        public const string BroadcastDefault = "";
        // Settings > Support links. Remote so the inbox / policy host can move without a release.
        public const string FeedbackEmailDefault    = "support@clemteksoftworks.com";
        public const string PrivacyPolicyUrlDefault = "https://clemteksoftworks.com/privacy/";
        // Community invite (#533): the server's permanent invite. Remote Config can swap it; blank hides the button.
        public const string DiscordUrlDefault       = "https://discord.gg/aVt8Z9ntkC";
        // QA builds (f6): where Report a bug opens. Point it at the testers' bug forum in the qa environment.
        public const string BugReportUrlDefault     = DiscordUrlDefault;
        // Test builds: the studio site hands out a personal tester page link (site src/tester.js). Blank hides the
        // Tester page button and Report a bug goes straight to links.bugReportUrl again.
        public const string TesterLinkUrlDefault    = "https://clemteksoftworks.com/api/tester/link";
        // App update prompt on the splash (AppUpdateCheck). Off by default so a fetch failure never prompts;
        // blank versions never prompt. CI writes update.latest.* after each store upload
        // (scripts/set-remote-config.ps1); update.minimum.* is set by hand to force an update.
        public const bool   UpdateEnabledDefault = false;
        public const string UpdateVersionDefault = "";   // latest / minimum, both platforms
        public const string UpdateMessageDefault = "A new version of Quantum Foundry is available."; // loc:text

        /// <summary>Every registered flag — drives the fetch loop. Keep in sync with the accessors.</summary>
        public static readonly FlagDef[] All =
        {
            new FlagDef(PveEnabledKey,         FlagType.Bool),
            new FlagDef(IapModeKey,            FlagType.String),
            new FlagDef(IapBudgetUsdKey,       FlagType.Int),
            new FlagDef(EngineeringEnabledKey, FlagType.Bool),
            new FlagDef(EconomyEnabledKey,     FlagType.Bool),
            new FlagDef(AdsEnabledKey,         FlagType.Bool),
            new FlagDef(AdsModeKey,            FlagType.String),
            new FlagDef(AdsSimulatedSecondsKey, FlagType.Int),
            new FlagDef(CloudSaveEnabledKey,   FlagType.Bool),
            new FlagDef(DailyEventsEnabledKey, FlagType.Bool),
            new FlagDef(SeasonEnabledKey, FlagType.Bool),
            new FlagDef(SeasonIdKey,      FlagType.String),
            new FlagDef(SeasonDefKey,     FlagType.String),
            new FlagDef(NotificationsEnabledKey, FlagType.Bool),
            new FlagDef(PushEnabledKey,          FlagType.Bool),
            new FlagDef(MaintenanceEnabledKey, FlagType.Bool),
            new FlagDef(MaintenanceMessageKey, FlagType.String),
            new FlagDef(MaintenanceUntilUtcKey, FlagType.String),
            new FlagDef(MaintenanceStartsUtcKey, FlagType.String),
            new FlagDef(MaintenancePollSecondsKey, FlagType.Int),
            new FlagDef(AnalyticsEnabledKey,   FlagType.Bool),
            new FlagDef(AnalyticsPhaseKey,     FlagType.String),
            new FlagDef(AnalyticsStudioEnabledKey, FlagType.Bool),
            new FlagDef(AnalyticsStudioUrlKey,     FlagType.String),
            new FlagDef(GameDataUpdatedUtcKey,    FlagType.String),
            new FlagDef(GameDataVersionKey,       FlagType.Int),
            new FlagDef(GameDataNoticeTitleKey,   FlagType.String),
            new FlagDef(GameDataNoticeMessageKey, FlagType.String),
            new FlagDef(GameDataOverridesKey,     FlagType.String),
            new FlagDef(GameDataPackKey,          FlagType.String),
            new FlagDef(GameDataPackEnabledKey,   FlagType.Bool),
            new FlagDef(GameDataNoticePackKey,    FlagType.String),
            new FlagDef(WhatsNewVersionKey,       FlagType.String),
            new FlagDef(WhatsNewNotesKey,         FlagType.String),
            new FlagDef(BroadcastIdKey,           FlagType.String),
            new FlagDef(BroadcastTitleKey,        FlagType.String),
            new FlagDef(BroadcastMessageKey,      FlagType.String),
            new FlagDef(BroadcastUntilUtcKey,     FlagType.String),
            new FlagDef(BroadcastMinVersionKey,   FlagType.String),
            new FlagDef(WipeAtUtcKey,             FlagType.String),
            new FlagDef(FeedbackEmailKey,         FlagType.String),
            new FlagDef(PrivacyPolicyUrlKey,      FlagType.String),
            new FlagDef(DiscordUrlKey,            FlagType.String),
            new FlagDef(BugReportUrlKey,          FlagType.String),
            new FlagDef(TesterLinkUrlKey,         FlagType.String),
            new FlagDef(UpdateEnabledKey,         FlagType.Bool),
            new FlagDef(UpdateLatestAndroidKey,   FlagType.String),
            new FlagDef(UpdateLatestIosKey,       FlagType.String),
            new FlagDef(UpdateMinimumAndroidKey,  FlagType.String),
            new FlagDef(UpdateMinimumIosKey,      FlagType.String),
            new FlagDef(UpdateUrlAndroidKey,      FlagType.String),
            new FlagDef(UpdateUrlIosKey,          FlagType.String),
            new FlagDef(UpdateMessageKey,         FlagType.String),
        };

        // ── Typed accessors ───────────────────────────────────────────────────
        public static bool PveEnabled         => GetBool(PveEnabledKey,         PveEnabledDefault);

        /// <summary>How purchases run. IAPService reads it once per launch; UI should ask <c>IAPService.Mode</c>.</summary>
        public static IapMode IapMode => ResolveIapMode(GetString(IapModeKey, ModeDefault), IsDevBuild, IsQaBuild);

        /// <summary>The monthly test budget in US dollars (<see cref="IapMode.SimulatedBudget"/>).</summary>
        public static int IapBudgetUsd => System.Math.Max(0, GetInt(IapBudgetUsdKey, IapBudgetUsdDefault));

        /// <summary>
        /// Pure rule behind <see cref="IapMode"/>: a missing or unknown value is the build's default (QA: simulated with a
        /// budget, else the store), and a production build never simulates, whatever the dashboard or a flag cache left
        /// by a QA build on the same phone says.
        /// </summary>
        public static IapMode ResolveIapMode(string value, bool isDev, bool isQa)
        {
            IapMode mode;
            switch ((value ?? "").Trim().ToLowerInvariant())
            {
                case "disabled":         mode = IapMode.Disabled;        break;
                case "simulated":        mode = IapMode.Simulated;       break;
                case "simulated_budget": mode = IapMode.SimulatedBudget; break;
                case "real":             mode = IapMode.Real;            break;
                default:                 mode = isQa ? IapMode.SimulatedBudget : IapMode.Real; break;
            }
            bool simulated = mode == IapMode.Simulated || mode == IapMode.SimulatedBudget;
            return simulated && !isDev && !isQa ? IapMode.Real : mode;
        }

        /// <summary>Test hook: forces <see cref="EngineeringEnabled"/> (null = read the flag).</summary>
        internal static bool? EngineeringEnabledOverride;

        /// <summary>
        /// The Engineering crew world is visible (see <see cref="WorldGate.IsHidden(string)"/>). The Unity Editor
        /// always sees them, as if the flag were on, so the crew world can be built while every environment keeps
        /// it off for devices (owner, 2026-12-08). Tests pin it with <see cref="EngineeringEnabledOverride"/>.
        /// </summary>
        public static bool EngineeringEnabled
        {
            get
            {
                if (EngineeringEnabledOverride.HasValue) return EngineeringEnabledOverride.Value;
#if UNITY_EDITOR
                return true;
#else
                return GetBool(EngineeringEnabledKey, EngineeringEnabledDefault);
#endif
            }
        }
        public static bool EconomyEnabled     => GetBool(EconomyEnabledKey,     EconomyEnabledDefault);
        public static bool AdsEnabled         => GetBool(AdsEnabledKey,         AdsEnabledDefault);

        /// <summary>
        /// True in the Editor and in builds compiled with DEV_ENVIRONMENT (the ones that talk to the UGS
        /// "development" environment, see UgsEnvironment). Production builds compile this to false.
        /// </summary>
#if UNITY_EDITOR || DEV_ENVIRONMENT
        public const bool IsDevBuild = true;
#else
        public const bool IsDevBuild = false;
#endif

        /// <summary>
        /// True in external-tester builds (QA_ENVIRONMENT, f6: UGS "qa" environment, Play closed track, external
        /// TestFlight group). Store-like: no dev console. Shows the build badge and Settings > Report a bug.
        /// </summary>
#if QA_ENVIRONMENT && !UNITY_EDITOR
        public const bool IsQaBuild = true;
#else
        public const bool IsQaBuild = false;
#endif

        /// <summary>A build installed from a testing track (dev or QA): test ads allowed, TestFlight update link.</summary>
        public static bool IsTestBuild => IsDevBuild || IsQaBuild;

        /// <summary>How rewarded ads run. AdService reads it once per launch.</summary>
        public static AdsMode AdsMode => ResolveAdsMode(GetString(AdsModeKey, ModeDefault), IsDevBuild, IsQaBuild);

        /// <summary>Length of a simulated ad in seconds.</summary>
        public static int AdsSimulatedSeconds =>
            ClampAdSeconds(GetInt(AdsSimulatedSecondsKey, AdsSimulatedSecondsDefault));

        internal static int ClampAdSeconds(int seconds) => System.Math.Min(120, System.Math.Max(5, seconds));

        /// <summary>
        /// Pure rule behind <see cref="AdsMode"/>: production builds always run real ads (so a dashboard mistake can't
        /// hand out free rewards); a missing or unknown value is the build's default, never real ads (dev: the empty
        /// card, QA: the countdown).
        /// </summary>
        public static AdsMode ResolveAdsMode(string value, bool isDev, bool isQa)
        {
            if (!isDev && !isQa) return AdsMode.Real;
            switch ((value ?? "").Trim().ToLowerInvariant())
            {
                case "empty":     return AdsMode.Empty;
                case "simulated": return AdsMode.Simulated;
                case "real":      return AdsMode.Real;
                default:          return isQa ? AdsMode.Simulated : AdsMode.Empty;
            }
        }
        public static bool CloudSaveEnabled   => !LocalOnlySaveInEditor && GetBool(CloudSaveEnabledKey, CloudSaveEnabledDefault);

        /// <summary>EditorPrefs key of the Editor's "local save only" switch (MobileIdleBuilder/Dev menu).</summary>
        public const string LocalOnlySavePref = "QF.LocalOnlySave";

        /// <summary>
        /// Editor only: the cloud save is off for this machine, so Play sessions read and write the local save alone
        /// and never pull or overwrite the account's cloud save (testing on a hand-edited save while a phone plays the
        /// real one). Play mode only, so the EditMode suite's cloud tests are untouched. Always false in a build.
        /// </summary>
        public static bool LocalOnlySaveInEditor =>
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying && UnityEditor.EditorPrefs.GetBool(LocalOnlySavePref, false);
#else
            false;
#endif
        public static bool DailyEventsEnabled => GetBool(DailyEventsEnabledKey, DailyEventsEnabledDefault);

        /// <summary>Test and dev-console hook: forces <see cref="SeasonEnabled"/> (null = read the flag).</summary>
        internal static bool? SeasonEnabledOverride;
        /// <summary>Seasons are on in this environment (HUD tab, task counting, claims).</summary>
        public static bool SeasonEnabled => SeasonEnabledOverride ?? GetBool(SeasonEnabledKey, SeasonEnabledDefault);
        /// <summary>The season to show: its id in Resources/Seasons ("" = the build's default, season_0).</summary>
        public static string SeasonId  => GetString(SeasonIdKey,  "");
        /// <summary>A whole season definition as JSON, which wins over the build's copy ("" = use the build's).</summary>
        public static string SeasonDef => GetString(SeasonDefKey, "");
        public static bool NotificationsEnabled => GetBool(NotificationsEnabledKey, NotificationsEnabledDefault);
        public static bool PushEnabled          => GetBool(PushEnabledKey,          PushEnabledDefault);
        public static bool   MaintenanceEnabled  => GetBool(MaintenanceEnabledKey,  MaintenanceEnabledDefault);
        public static string MaintenanceMessage  => Loc.Data(GetString(MaintenanceMessageKey,  MaintenanceMessageDefault));
        public static string MaintenanceUntilUtc => GetString(MaintenanceUntilUtcKey, MaintenanceUntilUtcDefault);
        public static string MaintenanceStartsUtc => GetString(MaintenanceStartsUtcKey, MaintenanceStartsUtcDefault);
        public static int    MaintenancePollSeconds => GetInt(MaintenancePollSecondsKey, MaintenancePollSecondsDefault);
        public static bool   AnalyticsEnabled => GetBool(AnalyticsEnabledKey, AnalyticsEnabledDefault);
        public static string AnalyticsPhase   => GetString(AnalyticsPhaseKey,  AnalyticsPhaseDefault);
        public static bool   AnalyticsStudioEnabled => GetBool(AnalyticsStudioEnabledKey, AnalyticsStudioEnabledDefault);
        public static string AnalyticsStudioUrl     => GetString(AnalyticsStudioUrlKey, AnalyticsStudioUrlDefault);
        public static string GameDataUpdatedUtc   => GetString(GameDataUpdatedUtcKey,   GameDataUpdatedUtcDefault);
        public static int    GameDataVersion      => GetInt(GameDataVersionKey,         GameDataVersionDefault);
        public static string GameDataNoticeTitle  => Loc.Data(GetString(GameDataNoticeTitleKey,  GameDataNoticeTitleDefault));
        public static string GameDataNoticeMessage => Loc.Data(GetString(GameDataNoticeMessageKey, GameDataNoticeMessageDefault));
        public static string GameDataOverridesJson => GetString(GameDataOverridesKey,    GameDataOverridesDefault);
        public static string GameDataPackJson     => GetString(GameDataPackKey,         GameDataPackDefault);
        public static bool   GameDataPackEnabled  => GetBool(GameDataPackEnabledKey,    GameDataPackEnabledDefault);
        public static string GameDataNoticePack   => GetString(GameDataNoticePackKey,   GameDataNoticePackDefault);
        public static string WhatsNewVersion      => GetString(WhatsNewVersionKey,      WhatsNewDefault);
        public static string WhatsNewNotes        => GetString(WhatsNewNotesKey,        WhatsNewDefault);
        public static string BroadcastId          => GetString(BroadcastIdKey,          BroadcastDefault);
        public static string BroadcastTitle       => GetString(BroadcastTitleKey,       BroadcastDefault);
        public static string BroadcastMessage     => GetString(BroadcastMessageKey,     BroadcastDefault);
        public static string BroadcastUntilUtc    => GetString(BroadcastUntilUtcKey,    BroadcastDefault);
        public static string BroadcastMinVersion  => GetString(BroadcastMinVersionKey,  BroadcastDefault);
        public static string WipeAtUtc            => GetString(WipeAtUtcKey,            "");
        public static string FeedbackEmail        => GetString(FeedbackEmailKey,        FeedbackEmailDefault);
        public static string PrivacyPolicyUrl     => GetString(PrivacyPolicyUrlKey,     PrivacyPolicyUrlDefault);
        public static string DiscordUrl           => GetString(DiscordUrlKey,           DiscordUrlDefault);
        public static string BugReportUrl         => GetString(BugReportUrlKey,         BugReportUrlDefault);
        public static string TesterLinkUrl        => GetString(TesterLinkUrlKey,        TesterLinkUrlDefault);
        public static bool   UpdateEnabled        => GetBool(UpdateEnabledKey,          UpdateEnabledDefault);
        public static string UpdateMessage        => Loc.Data(GetString(UpdateMessageKey,        UpdateMessageDefault));

        /// <summary>Raw string flag read (used by AppUpdateCheck for its per-platform keys).</summary>
        public static string GetStringFlag(string key, string fallback) => GetString(key, fallback);

        static bool GetBool(string key, bool fallback)
        {
            var svc = FeatureFlagService.Instance;
            return svc != null ? svc.GetBool(key, fallback) : fallback;
        }

        static int GetInt(string key, int fallback)
        {
            var svc = FeatureFlagService.Instance;
            return svc != null ? svc.GetInt(key, fallback) : fallback;
        }

        static string GetString(string key, string fallback)
        {
            var svc = FeatureFlagService.Instance;
            return svc != null ? svc.GetString(key, fallback) : fallback;
        }
    }
}
