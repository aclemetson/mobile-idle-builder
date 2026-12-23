using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Entities;
using UnityEngine;
using UnityEngine.Networking;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Collects gameplay telemetry for economy balancing — discrete events (prestige, building
    /// placed, research, tier, megastructure) plus periodic full-state snapshots (net worth,
    /// income rate, building count, prestige scale) — and forwards them to an <see cref="IAnalyticsSink"/>.
    ///
    /// Collection is OFF by default and gated by the <c>analytics.enabled</c> Remote Config flag:
    /// flip it on to open a collection "phase", off to close it. Every event is stamped with the
    /// player id and the <c>analytics.phase</c> label so phases stay segmentable in the dashboard.
    ///
    /// Mirrors <see cref="FeatureFlagService"/>: self-bootstrapping singleton (no scene placement,
    /// so it can't be lost in a scene refactor), persists across scenes, never throws. Started from
    /// <see cref="SaveManager.ReconcileWithCloud"/> once UGS auth + flags are ready.
    /// </summary>
    [DefaultExecutionOrder(-80)]
    public partial class TelemetryService : SingletonMonoBehaviour<TelemetryService>
    {
        protected override bool PersistAcrossScenes => true;

        // 5 minutes. Long enough to be cheap, short enough to chart intra-run income scaling.
        const float SnapshotIntervalSeconds = 300f;

        // Cap on the pre-start buffer (see _preStart). Startup produces a handful of events at most;
        // a bound just stops a pathological launch (StartIfEnabled never reached) growing it forever.
        const int MaxPreStartEvents = 64;

        IAnalyticsSink _sink = new UnityAnalyticsSink();
        bool   _collecting;
        string _playerId = "";
        string _phase = "default";

        // False until StartIfEnabled (or DevForceStart) has resolved the analytics.enabled flag. This is
        // a THIRD state, distinct from "collecting" and "disabled": UGS auth + the Remote Config fetch take
        // seconds, and gameplay is already running — an offline research completion resolves in
        // ResearchService.Start() on the first frame. Treating "not yet decided" as "disabled" silently
        // dropped those events, so every offline research completion was invisible in the data.
        bool _startDecided;

        // Events recorded during that window. Held (never sent) until the decision lands: drained if
        // collection starts, discarded unsent if analytics turns out to be disabled — so buffering can
        // never leak data for a player who isn't being collected from.
        readonly List<(string name, IDictionary<string, object> p, IDictionary<string, object> extras)> _preStart = new();

        // Session-cumulative count of manual field taps that collected an item (snapshot dimension).
        int    _fieldCollections;

        // Dev-console use (see RecordDevConsoleUsed). The session flag covers the gap before the sticky
        // SaveData.devConsoleUsed write is flushed; the event-sent guard keeps it to one event per session.
        bool   _devConsoleUsedThisSession;
        bool   _devConsoleEventSent;

        // Delivery counters. The sink swallows backend exceptions by contract, so without these a
        // failing pipeline is indistinguishable from a healthy one from inside the game (the bug that
        // made "analytics fire" report success while nothing reached the dashboard). Surfaced by DevStatus.
        int    _eventsSent;
        int    _eventsFailed;

        // Events accepted by the SDK but not yet handed to an upload. Boundary flushes are skipped when
        // this is zero (backgrounding a session that recorded nothing shouldn't hit the network), and it
        // collapses Android's focus-then-pause double-fire into a single upload. A failed flush leaves it
        // set, so the next boundary retries.
        int    _pendingEvents;

        // Lifetime play time (SaveData.playtimeSec): fractional seconds not yet added to the save.
        float _playtimeCarry;

        // Run-length / playtime tracking (realtimeSinceStartup is monotonic and pause-independent).
        float _sessionStartTime;
        float _runStartTime;

        // NetWorth-delta baseline for the income-rate proxy (see CaptureSnapshot).
        bool  _haveNetWorthBaseline;
        double _lastNetWorth;
        float _lastNetWorthTime;

        // Self-bootstrap before any scene loads (same rationale as FeatureFlagService): no serialized
        // fields, so it needs no scene object and is created well ahead of SaveManager's StartIfEnabled.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Bootstrap()
        {
            if (Instance != null) return;
            new GameObject(nameof(TelemetryService)).AddComponent<TelemetryService>();
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // The UGS upload runs on a Task nobody awaits, so a failure inside it — a type stripped by
        // IL2CPP, a network fault — surfaces as an *unobserved* Task exception, which Unity does not
        // log. That is precisely how a device build could accept every event, flush cleanly, report
        // success, deliver nothing, and leave an empty logcat. Never diagnose this pipeline blind again.
        //
        // Global (not analytics-specific) because the handler is: it fires on GC finalisation of any
        // faulted Task, so it can lag the fault and may surface unrelated ones. Dev builds only.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void SurfaceUnobservedTaskExceptions()
        {
            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
#if UNITY_EDITOR
                if (IsCancelledRead(e.Exception))
                {
                    e.SetObserved();
                    return;
                }
#endif
                GameLogger.Error($"[Telemetry] Unobserved background task exception (this is where a silent " +
                                 $"analytics upload failure would appear): {e.Exception}");
                e.SetObserved();
            };
        }
#endif

#if UNITY_EDITOR
        const int ErrorOperationAborted = 995;   // Win32 ERROR_OPERATION_ABORTED

        /// <summary>
        /// True when every fault is a Windows read cancelled mid-flight. A domain reload does this to editor
        /// tooling's open pipes, so entering Play Mode logged it as an error. An upload failure never looks
        /// like this, and a mix with any other fault is still reported.
        /// </summary>
        internal static bool IsCancelledRead(AggregateException exception)
        {
            var faults = exception.Flatten().InnerExceptions;
            if (faults.Count == 0) return false;
            foreach (var fault in faults)
                if (fault is not System.IO.IOException || (fault.HResult & 0xFFFF) != ErrorOperationAborted)
                    return false;
            return true;
        }
#endif

        // ── Lifecycle ─────────────────────────────────────────────────────────

        // True once StartIfEnabled has run: UGS is initialized and signed in, so a consent granted later in
        // Settings can start collection this session.
        bool _servicesReady;

        internal enum StartDecision { Collect, FlagOff, NoConsent }

        /// <summary>
        /// Whether a session collects: the remote switch (a collection phase is open) and the player's own
        /// consent must both say yes. The flag is checked first so the log names the switch that is off.
        /// </summary>
        internal static StartDecision DecideStart(bool flagOn, bool consented)
            => !flagOn ? StartDecision.FlagOff : !consented ? StartDecision.NoConsent : StartDecision.Collect;

        void OnEnable()
        {
            PrivacyConsent.Changed += OnConsentChanged;
            Application.lowMemory  += NoteLowMemory;
        }

        void OnDisable()
        {
            PrivacyConsent.Changed -= OnConsentChanged;
            Application.lowMemory  -= NoteLowMemory;
        }

        /// <summary>
        /// Starts collection iff the <c>analytics.enabled</c> flag is true AND the player consented to analytics
        /// (<see cref="PrivacyConsent.Analytics"/>, f2). No-op otherwise (the service stays fully inert — no sink
        /// call, no snapshot loop). Idempotent. Call after UGS init + sign-in and the Remote Config fetch (i.e.
        /// from SaveManager.ReconcileWithCloud).
        /// </summary>
        public void StartIfEnabled()
        {
            _servicesReady = true;
            if (_collecting) return;

            switch (DecideStart(FeatureFlags.AnalyticsEnabled, PrivacyConsent.Analytics))
            {
                case StartDecision.FlagOff:
                    _startDecided = true;
                    DiscardPreStart("analytics.enabled=false");
                    GameLogger.Info("[Telemetry] Disabled (analytics.enabled=false) — not collecting this session.");
                    return;
                case StartDecision.NoConsent:
                    _startDecided = true;
                    DiscardPreStart("no analytics consent");
                    GameLogger.Info("[Telemetry] Not collecting: the player has not consented to analytics.");
                    return;
            }

            _phase    = string.IsNullOrEmpty(FeatureFlags.AnalyticsPhase) ? "default" : FeatureFlags.AnalyticsPhase;
            // SaveManager has already synced this to the UGS PlayerId during reconcile.
            _playerId = SaveManager.Instance?.Current?.playerId ?? "";

            bool started = _sink.StartCollection();
            // Collect even if the backend refused: the Record* calls then fail loudly and are counted,
            // which is diagnosable. Staying inert would reproduce the original silent-failure bug.
            _collecting   = true;
            _startDecided = true;
            StartStudio();   // before the session and buffered events below, so our store gets them too

            _sessionStartTime = Time.realtimeSinceStartup;
            _runStartTime     = _sessionStartTime;

            StartSnapshotLoop();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            StartCoroutine(ProbeCollectEndpoint());
#endif

            GameLogger.Info($"[Telemetry] Collection started (phase='{_phase}', player='{_playerId}'). {_sink.Describe()}");
            if (!started)
                GameLogger.Warning("[Telemetry] Backend refused StartCollection — events will NOT reach the dashboard.");

            BeginLaunchSession();

            // Anything gameplay produced before this point (offline research completion, and the update
            // notice when the reconcile overran ECSLoadBridge's timeout) is only now stampable — the
            // player id and phase did not exist until the lines above.
            DrainPreStart();
        }

        /// <summary>
        /// The player changed their privacy choice. Withdrawn analytics consent stops collection at once (the
        /// SDK flushes what it already accepted, then records nothing). A consent given later starts it, once
        /// UGS is ready; before that, StartIfEnabled picks it up.
        /// </summary>
        void OnConsentChanged()
        {
            if (_collecting && !PrivacyConsent.Analytics)
            {
                _sink.StopCollection();
                _studioSink?.StopCollection();
                _collecting = false;          // Emit drops from here on
                StopSnapshotLoop();
                GameLogger.Info("[Telemetry] Collection stopped: analytics consent withdrawn.");
            }
            else if (!_collecting && _servicesReady && PrivacyConsent.Analytics)
            {
                StartIfEnabled();
            }
        }

        /// <summary>Signing out: the next player's events must not carry this player's id. StartIfEnabled starts again.</summary>
        public void StopForSignOut()
        {
            if (!_collecting) return;
            _sink.StopCollection();
            _studioSink?.StopCollection();
            _collecting = false;
            StopSnapshotLoop();
            GameLogger.Info("[Telemetry] Collection stopped: the player signed out.");
        }

        /// <summary>Test seam: what the service does when the privacy choice changes.</summary>
        internal void NotifyConsentChangedForTests() => OnConsentChanged();

        // One loop at a time: consent withdrawn and given again inside one interval must not leave two running.
        Coroutine _snapshotLoop;

        void StartSnapshotLoop()
        {
            StopSnapshotLoop();
            _snapshotLoop = StartCoroutine(SnapshotLoop());
        }

        void StopSnapshotLoop()
        {
            if (_snapshotLoop != null) StopCoroutine(_snapshotLoop);
            _snapshotLoop = null;
        }

        IEnumerator SnapshotLoop()
        {
            // Real time, not scaled: dialogue sets Time.timeScale = 0, which froze a scaled wait for
            // the whole tutorial conversation and skipped snapshots (#191). A fresh instruction each
            // pass so the wait always restarts from now.
            // The first ones come early (SnapshotDelay): a player who quits at minute 4 used to leave nothing.
            for (int i = 0; _collecting; i++)
            {
                yield return new WaitForSecondsRealtime(SnapshotDelay(i));
                if (_collecting) CaptureSnapshot();
            }
        }

        // Lifetime play time runs whether or not analytics is collecting, so the first tutorial_step of a
        // player whose collection starts later still carries their real total. Unscaled: dialogue pauses
        // Time.timeScale but the player is still playing. Update does not run while backgrounded.
        void Update()
        {
            AddPlaytime(SaveManager.Instance?.Current, ref _playtimeCarry, Time.unscaledDeltaTime);
            StudioUpdate();
        }

        /// <summary>Adds <paramref name="dt"/> seconds to <c>save.playtimeSec</c>, keeping the fraction in <paramref name="carry"/>.</summary>
        public static void AddPlaytime(SaveData save, ref float carry, float dt)
        {
            if (save == null || dt <= 0f) return;
            carry += Mathf.Min(dt, 1f);        // a frame hitch or a resume from background is not play time
            if (carry < 1f) return;
            long whole = (long)carry;
            save.playtimeSec += whole;
            carry -= whole;
        }

        // UGS batches events in memory and uploads on its own cadence, so anything recorded since the
        // last upload sits in the buffer until the app is backgrounded, quits, or that cadence elapses.
        //
        // Both focus and pause are hooked because no single one of them covers every platform: Android
        // fires focus-loss *then* pause when the app is backgrounded, while the editor and standalone
        // desktop fire only focus-loss (OnApplicationPause depends on the Run In Background setting).
        // Hooking pause alone is why an event recorded in the editor never uploaded until a later launch.
        // FlushIfPending makes the resulting double-fire on Android harmless.
        void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus) { FlushIfPending("focus loss"); _studioSink?.Flush(); }
        }

        void OnApplicationPause(bool paused)
        {
            if (paused) OnBackgrounded("pause", GameClock.UtcNow);
            else        OnForegrounded(GameClock.UtcNow);
            if (paused) FlushIfPending("pause");
        }

        // Best-effort, and deliberately not the thing delivery rests on: Flush() hands the upload to the
        // SDK asynchronously, so the process can die before the request completes (exactly what happens
        // when you Stop play mode). The SDK persists its own buffer across sessions, so a truncated flush
        // delays the tail of a session to the next launch rather than losing it.
        void OnApplicationQuit()
        {
            OnBackgrounded("quit", GameClock.UtcNow);
            FlushIfPending("quit");
        }

        // ── Event API (called from gameplay taps; all no-op unless collecting) ─

        /// <summary>Prestige completed. Pass the pre-reset values captured in PrestigeSystem.</summary>
        public void RecordPrestige(long runCount, double netWorthBefore, long prestigeCurrencyEarned,
                                   int buildingCount, int highestTier)
        {
            if (!ShouldRecord) return;

            float now = Time.realtimeSinceStartup;
            var p = NewParams();
            p["run_count"]                = runCount;
            p["networth_before"]          = netWorthBefore;
            p["prestige_currency_earned"] = prestigeCurrencyEarned;
            p["playtime_run_sec"]         = RunSec();   // still the ending run: ResetRun stamps the next one after this
            p["building_count"]           = buildingCount;
            p["highest_tier"]             = highestTier;
            Emit("prestige_completed", p);

            _runStartTime = now;     // the next run's clock starts at the prestige boundary
            ResetRunTracking();
            _prestigeSnapshotAt = now + PrestigeSnapshotDelay;   // the new run's first sample, once its save is in place
        }

        /// <summary>A building was placed. Count is read live from ECS so the tap stays a one-liner.</summary>
        public void RecordBuildingPlaced(string buildingId)
        {
            if (!ShouldRecord) return;

            var p = NewParams();
            p["building_id"]          = buildingId ?? "";
            p["building_count_after"] = QueryBuildingCount();
            Emit("building_placed", p);
        }

        /// <summary>A research project completed. Cumulative entropy spent is read live from ECS.</summary>
        public void RecordResearch(string researchId)
        {
            if (!ShouldRecord) return;

            long entropySpent = TryReadEcs(out var progress, out _, out _) ? progress.TotalEntropySpent : 0L;
            var p = NewParams();
            p["research_id"]          = researchId ?? "";
            p["entropy_spent_total"]  = entropySpent;
            AddRunParams(p);
            Emit("research_completed", p);
        }

        /// <summary>The player reached a new tier (absolute tier number).</summary>
        public void RecordTier(int tier)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["tier"] = tier;
            AddRunParams(p);
            Emit("tier_reached", p);
        }

        /// <summary>
        /// The run reached a wall (#767): a completed research left <paramref name="researchId"/>'s prerequisites
        /// done while its prestige shop levels are still missing (WallGate), so the player now prestiges to pass it.
        /// The time from this event to the next <c>prestige_completed</c> is the time spent at the wall.
        /// </summary>
        public void RecordWallReached(string researchId)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["research_id"] = researchId ?? "";
            p["networth"]    = TryReadEcs(out var progress, out _, out _) ? progress.NetWorth : 0d;
            AddRunParams(p);
            Emit("wall_reached", p);
        }

        /// <summary>A world was unlocked (#767), e.g. <c>world_chemistry</c>.</summary>
        public void RecordWorldUnlocked(string worldId)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["world_id"]           = worldId ?? "";
            p["playtime_total_sec"] = SaveManager.Instance?.Current?.playtimeSec ?? 0L;
            AddRunParams(p);
            Emit("world_unlocked", p);
        }

        // run_count + playtime_run_sec, the pacing review's per-run clock (#767). run_count is the 1-based run
        // number, the same value prestige_completed sends when this run ends (PrestigeSystem increments RunCount
        // first), so events join to their run. Read from the save (the ECS RunCount mirror) so it works before ECS
        // loads (offline research completions).
        void AddRunParams(IDictionary<string, object> p)
        {
            p["run_count"]        = (long)(SaveManager.Instance?.Current?.prestigeCount ?? 0) + 1;
            p["playtime_run_sec"] = RunSec();
        }

        long RunSec() => RunPlaytime.Seconds(SaveManager.Instance?.Current,
                                             (long)(Time.realtimeSinceStartup - _runStartTime));

        /// <summary>A megastructure stage was completed (pass the new completed-stage count).</summary>
        public void RecordMegastructureStage(int stage)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["stage"] = stage;
            Emit("megastructure_stage", p);
        }

        /// <summary>
        /// The game-data update notice was shown to the player (a newer <c>gamedata.updatedUtc</c> stamp
        /// was published). <paramref name="dataVersion"/> is the low-cardinality <c>gamedata.version</c>
        /// label — use it to confirm a balance change's rollout reach in Data Explorer.
        /// </summary>
        public void RecordGameUpdateNotice(int dataVersion)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["data_version"] = dataVersion;
            Emit("game_update_notice", p);
        }

        /// <summary>
        /// Managers retired (C1): the player saw the one-time refund notice. <paramref name="refund"/> is the ✦
        /// given back (hires + stars).
        /// </summary>
        public void RecordManagersRefunded(long refund)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["refund_amount"] = refund;
            Emit("managers_refunded", p);
        }

        /// <summary>A dev broadcast (#661) was shown; id is the broadcast.id timestamp.</summary>
        public void RecordBroadcastShown(string id)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["broadcast_id"] = id ?? "";
            Emit("broadcast_shown", p);
        }

        /// <summary>The player opened the game by tapping a local notification of this kind (NotificationKind name).</summary>
        public void RecordNotificationOpened(string kind)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["notification_kind"] = kind ?? "";
            Emit("notification_opened_local", p);
        }

        /// <summary>The Settings notification toggle changed. Campaign audiences exclude players whose latest value is false.</summary>
        public void RecordNotificationPreference(bool enabled)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["enabled"] = enabled;
            Emit("notification_preference", p);
        }

        /// <summary>The answer to the notification permission ask: where it was asked from and whether it was granted.</summary>
        public void RecordNotificationPermission(string source, bool granted)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["source"]  = source ?? "";
            p["granted"] = granted;
            Emit("notification_permission", p);
        }

        /// <summary>
        /// A dev-console command ran. Alpha builds ship the console (DEVELOPMENT_BUILD), so this marks the
        /// player's data as possibly cheated: the event fires once per session, and the sticky
        /// <c>SaveData.devConsoleUsed</c> flag is stamped on every <c>player_snapshot</c> from then on.
        /// Pass only the command name, never its arguments.
        /// </summary>
        public void RecordDevConsoleUsed(string command)
        {
            _devConsoleUsedThisSession = true;
            if (!ShouldRecord || _devConsoleEventSent) return;

            _devConsoleEventSent = true;
            var p = NewParams();
            p["command"] = command ?? "";
            Emit("dev_console_used", p);
        }

        // ── Beta events (#567) ────────────────────────────────────────────────

        /// <summary>
        /// The tutorial entered a step (tutorial funnel). <paramref name="stepId"/> is the step's id, prefixed
        /// with the world id for a world flow ("chemistry/…"); the completion of a flow is reported as
        /// <c>complete</c> with step_index = the flow's step count. playtime_total_sec is lifetime play time.
        /// </summary>
        public void RecordTutorialStep(string stepId, int stepIndex)
        {
            _lastTutorialStep = stepId ?? "";
            if (!ShouldRecord) return;
            var p = NewParams();
            p["step_id"]            = stepId ?? "";
            p["step_index"]         = stepIndex;
            p["playtime_total_sec"] = SaveManager.Instance?.Current?.playtimeSec ?? 0L;
            Emit("tutorial_step", p);
        }

        /// <summary>
        /// A rewarded ad finished (or, for an Ad-Free owner, the reward was asked for without an ad).
        /// <paramref name="granted"/> is false when the ad was skipped or there was nothing to collect.
        /// </summary>
        public void RecordAdReward(string placement, bool granted, bool adFree)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["placement"] = placement ?? "";
            p["granted"]   = granted;
            p["ad_free"]   = adFree;
            Emit("ad_reward", p);
        }

        /// <summary>A store purchase completed and was granted. Price is the store's localized price in <paramref name="currency"/> (ISO code).</summary>
        public void RecordIapPurchase(string productId, double price, string currency)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["product_id"] = productId ?? "";
            p["price"]      = price;
            p["currency"]   = currency ?? "";
            Emit("iap_purchase", p);
        }

        /// <summary>
        /// PvE league participation: <c>joined</c> (rank 0) when the player enters a week, <c>finished</c> with the
        /// final rank when that week's reward is applied. league_tier is the league's position in the ladder (0 = first;
        /// -1 if unknown).
        /// </summary>
        public void RecordPveLeague(string action, int leagueTier, int rank)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["action"]      = action ?? "";
            p["league_tier"] = leagueTier;
            p["rank"]        = rank;
            Emit("pve_league", p);
        }

        /// <summary>
        /// A redeem code attempt (#569). <paramref name="result"/> is a RedeemResult (Ok, AlreadyUsed, Invalid, ...;
        /// "Network" when the server was not reached). <paramref name="codeId"/> only for a real code (Ok /
        /// AlreadyUsed): a mistyped code is never sent. Cosmetics are joined with commas.
        /// </summary>
        public void RecordCodeRedeemed(string result, string codeId, long crystals, string cosmetics)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["result"]          = result ?? "";
            p["code_id"]         = codeId ?? "";
            p["reward_crystals"] = crystals;
            p["cosmetics"]       = cosmetics ?? "";
            Emit("code_redeemed", p);
        }

        /// <summary>The player opened a feedback channel. <paramref name="source"/>: <c>settings_email</c>, <c>settings_discord</c>.</summary>
        public void RecordFeedbackOpened(string source)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["source"] = source ?? "";
            Emit("feedback_opened", p);
        }

        // ── Seasons (#642) ───────────────────────────────────────────────────

        /// <summary>
        /// The Season panel opened: where the player is in the season when they look. <paramref name="craftRate"/>
        /// (the live items a second the season's idle counting uses) goes to our own store only, as craft_rate.
        /// </summary>
        public void RecordSeasonOpened(string seasonId, int day, int week, int tier, int points, int claimable, double craftRate = 0d)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["season_id"]        = seasonId ?? "";
            p["season_day"]       = day;
            p["season_week"]      = week;
            p["season_tier"]      = tier;
            p["season_points"]    = points;
            p["season_claimable"] = claimable;
            var extras = NewParams();
            extras["craft_rate"] = Math.Round(craftRate, 3);
            Emit("season_opened", p, extras);
        }

        /// <summary>
        /// A season task finished a stage. <paramref name="kind"/>: <c>daily</c>, <c>week</c> or <c>season</c>;
        /// <paramref name="stage"/> is 1-based; <paramref name="totalPoints"/> is the season total after the points.
        /// </summary>
        public void RecordSeasonTaskDone(string seasonId, string taskId, string kind, int stage, int points, int day, int totalPoints)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["season_id"]     = seasonId ?? "";
            p["task_id"]       = taskId ?? "";
            p["task_kind"]     = kind ?? "";
            p["stage"]         = stage;
            p["points"]        = points;
            p["season_day"]    = day;
            p["season_points"] = totalPoints;
            Emit("season_task_done", p);
        }

        /// <summary>A season tier's reward was claimed (entropy as paid at claim time).</summary>
        public void RecordSeasonTierClaimed(string seasonId, int tier, long crystals, long entropy, long prestige, int day)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["season_id"]       = seasonId ?? "";
            p["season_tier"]     = tier;
            p["reward_crystals"] = crystals;
            p["reward_entropy"]  = (double)entropy;
            p["reward_prestige"] = prestige;
            p["season_day"]      = day;
            Emit("season_tier_claimed", p);
        }

        /// <summary>A season day the player played has closed: how many of its daily tasks they finished.</summary>
        public void RecordSeasonDailyDone(string seasonId, int day, int done, int total)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["season_id"]     = seasonId ?? "";
            p["season_day"]    = day;
            p["dailies_done"]  = done;
            p["dailies_total"] = total;
            Emit("season_daily_done", p);
        }

        /// <summary>A season the player took part in has ended (sent once, the first time the game sees it over).</summary>
        public void RecordSeasonEnded(string seasonId, int tier, int points, int tiersClaimed)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["season_id"]     = seasonId ?? "";
            p["season_tier"]   = tier;
            p["season_points"] = points;
            p["tiers_claimed"] = tiersClaimed;
            Emit("season_ended", p);
        }

        /// <summary>
        /// Bumps the session field-collection counter (one manual field tap that yielded an item).
        /// Surfaced as the <c>field_collections</c> snapshot dimension — no per-tap event is emitted.
        /// </summary>
        public void NotifyFieldCollected()
        {
            if (!ShouldRecord) return;
            _fieldCollections++;
        }

        /// <summary>
        /// Emits a full player-state snapshot. Called by the snapshot loop (1, 3, 5, 10 min, then every 5) and 10 s after each prestige.
        /// <c>entropy_per_sec</c> is the NetWorth growth rate over the interval since the previous
        /// snapshot — a clean income-rate proxy because spending entropy moves BaseCurrency into
        /// TotalEntropySpent without changing NetWorth, so only actual production raises it.
        /// </summary>
        public void CaptureSnapshot()
        {
            if (!ShouldRecord) return;
            if (!TryReadEcs(out var progress, out var prestige, out int buildingCount)) return;

            float now      = Time.realtimeSinceStartup;
            double netWorth = progress.NetWorth;

            double entropyPerSec = 0d;
            if (_haveNetWorthBaseline)
            {
                float dt = now - _lastNetWorthTime;
                if (dt > 0.001f)
                    entropyPerSec = System.Math.Max(0d, (netWorth - _lastNetWorth) / dt);
            }
            _lastNetWorth         = netWorth;
            _lastNetWorthTime     = now;
            _haveNetWorthBaseline = true;

            var save = SaveManager.Instance?.Current;

            var p = NewParams();
            p["networth"]                = netWorth;
            p["base_currency"]           = progress.BaseCurrency;
            p["entropy_per_sec"]         = entropyPerSec;
            p["prestige_currency"]       = prestige.PrestigeCurrency;
            p["paid_currency"]           = save?.paidCurrency ?? 0L;
            p["prestige_count"]          = prestige.RunCount;
            p["building_count"]          = buildingCount;
            p["highest_tier"]            = progress.CurrentTier;
            p["megastructure_stage"]     = save?.megastructureStage ?? 0;
            p["research_unlocked_count"] = save?.unlockedResearch?.Count ?? 0;
            p["playtime_total_sec"]      = (long)(now - _sessionStartTime);
            p["field_collections"]       = _fieldCollections;
            p["field_cooldown_sec"]      = ManualFieldCollector.CurrentEffectiveFieldCooldown();
            ReadPowerNodeCounts(out int powerNodesTotal, out int powerNodesLinked);
            p["power_nodes_total"]       = powerNodesTotal;
            p["power_nodes_linked"]      = powerNodesLinked;
            p["dev_console_used"]        = _devConsoleUsedThisSession || (save?.devConsoleUsed ?? false);
            Emit("player_snapshot", p, SnapshotExtras());
        }

        /// <summary>
        /// Force-upload buffered events now (events are otherwise batched on an interval). Returns
        /// false if not collecting or the backend refused.
        /// </summary>
        public bool Flush()
        {
            if (!_collecting) return false;

            bool ok = _sink.Flush();
            if (ok) _pendingEvents = 0;
            else    GameLogger.Warning("[Telemetry] Flush failed — buffered events may be lost.");
            return ok;
        }

        /// <summary>
        /// Flushes only if something has been recorded since the last successful flush. This is what the
        /// lifecycle boundaries call: it keeps a quiet session from hitting the network, and it means the
        /// two boundaries Android fires back-to-back (focus loss, then pause) produce one upload, not two.
        /// </summary>
        bool FlushIfPending(string boundary)
        {
            if (!_collecting || _pendingEvents == 0) return false;

            int pending = _pendingEvents;
            bool ok = Flush();
            GameLogger.Debug($"[Telemetry] {boundary}: flushed {pending} pending event(s) — {(ok ? "ok" : "FAILED, will retry at the next boundary")}.");
            return ok;
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        /// <summary>
        /// True while events are still worth constructing: we're collecting, or the flag decision is
        /// still pending and the event should be buffered rather than lost. False once we know analytics
        /// is disabled, which is the only state where a tap is genuinely a no-op.
        /// </summary>
        bool ShouldRecord => _collecting || !_startDecided;

        /// <summary>
        /// True once UGS Analytics data collection started this session (analytics.enabled on). Read by
        /// RemotePushService, so it must exist in player builds, not only under UNITY_EDITOR.
        /// </summary>
        internal bool IsCollecting => _collecting;

        // Single funnel for every event: send, buffer, or drop — and count what actually reached the
        // backend so a broken pipeline is visible ('analytics status') instead of silently looking like
        // success. Values are captured by the caller at record time; the stamps are applied here, because
        // a buffered event's player id and phase are not known until collection starts.
        //
        // Unity gets p only, and never a studio-only event; our own store gets everything (EmitStudio).
        bool Emit(string eventName, IDictionary<string, object> p, IDictionary<string, object> extras = null)
        {
            if (!_startDecided)
            {
                if (_preStart.Count < MaxPreStartEvents)
                {
                    _preStart.Add((eventName, p, extras));
                    GameLogger.Debug($"[Telemetry] buffered '{eventName}' (collection not started yet)");
                }
                else
                {
                    GameLogger.Warning($"[Telemetry] pre-start buffer full — dropping '{eventName}'.");
                }
                return false;
            }

            if (!_collecting) return false;

            p["player_id"]        = _playerId;
            p["collection_phase"] = _phase;

            EmitStudio(eventName, p, extras);
            if (TelemetryEvents.StudioOnly.Contains(eventName)) return true;

            if (_sink.RecordEvent(eventName, p))
            {
                _eventsSent++;
                _pendingEvents++;
                GameLogger.Debug($"[Telemetry] sent '{eventName}'");
                return true;
            }

            _eventsFailed++;
            GameLogger.Warning($"[Telemetry] event '{eventName}' was NOT accepted by the backend.");
            return false;
        }

        // Sends everything recorded before collection started. Called once, from StartIfEnabled /
        // DevForceStart, after _startDecided is set — so the Emit calls below take the live path.
        void DrainPreStart()
        {
            if (_preStart.Count == 0) return;

            var buffered = _preStart.ToArray();
            _preStart.Clear();                    // cleared first: Emit must not re-buffer into it
            foreach (var (name, p, extras) in buffered)
                Emit(name, p, extras);

            GameLogger.Info($"[Telemetry] Drained {buffered.Length} event(s) recorded before collection started.");
        }

        // Analytics is off for this session, so the buffered events must never be sent.
        void DiscardPreStart(string reason)
        {
            if (_preStart.Count == 0) return;
            GameLogger.Info($"[Telemetry] Discarded {_preStart.Count} buffered event(s) unsent — {reason}.");
            _preStart.Clear();
        }

        // Stamps (player_id, collection_phase) are added in Emit, not here — they aren't known yet for
        // an event recorded during the startup window.
        IDictionary<string, object> NewParams() => new Dictionary<string, object>();

        // Reads the player's ECS singletons + building count. Returns false (and leaves outs at
        // default) if the world or singletons aren't ready yet — never throws.
        bool TryReadEcs(out PlayerProgressData progress, out PrestigeData prestige, out int buildingCount)
        {
            progress = default; prestige = default; buildingCount = 0;

            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated) return false;

            try
            {
                var em = world.EntityManager;
                using var progressQuery = em.CreateEntityQuery(ComponentType.ReadOnly<PlayerProgressData>());
                using var prestigeQuery = em.CreateEntityQuery(ComponentType.ReadOnly<PrestigeData>());
                if (progressQuery.CalculateEntityCount() != 1 || prestigeQuery.CalculateEntityCount() != 1)
                    return false;

                progress      = progressQuery.GetSingleton<PlayerProgressData>();
                prestige      = prestigeQuery.GetSingleton<PrestigeData>();
                buildingCount = CountBuildings(em);
                return true;
            }
            catch (Exception ex)
            {
                GameLogger.Debug($"[Telemetry] ECS read skipped: {ex.Message}");
                return false;
            }
        }

        // Power grid connectivity: total placed power nodes vs how many chain back to a generator. The gap
        // (stranded relays) is the signal that link ranges are mistuned. Reads PowerGridSystem's singleton;
        // never throws — leaves both 0 if the grid state isn't available yet.
        void ReadPowerNodeCounts(out int total, out int linked)
        {
            total = 0; linked = 0;
            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated) return;
            try
            {
                var em = world.EntityManager;
                using var q = em.CreateEntityQuery(ComponentType.ReadOnly<PowerGridState>());
                if (q.CalculateEntityCount() != 1) return;
                var state = q.GetSingleton<PowerGridState>();
                total  = state.TotalNodeCount;
                linked = state.LinkedNodeCount;
            }
            catch (Exception ex)
            {
                GameLogger.Debug($"[Telemetry] power-node read skipped: {ex.Message}");
            }
        }

        int QueryBuildingCount()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated) return 0;
            try { return CountBuildings(world.EntityManager); }
            catch { return 0; }
        }

        // Player-placed buildings only — exclude the permanent Entropy Sink fixture, matching how
        // PrestigeSystem treats it (WithNone<EntropySinkTag>).
        static int CountBuildings(EntityManager em)
        {
            using var q = em.CreateEntityQuery(
                ComponentType.ReadOnly<BuildingData>(),
                ComponentType.Exclude<EntropySinkTag>());
            return q.CalculateEntityCount();
        }

        // ── Test seams ────────────────────────────────────────────────────────

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        /// <summary>
        /// Dev-only: force collection on with the live UGS sink, ignoring the analytics.enabled flag,
        /// so the dev console can smoke-test event delivery without configuring Remote Config. No-op if
        /// already collecting (e.g. the normal flag path already started it).
        /// </summary>
        public void DevForceStart()
        {
            if (_collecting)
            {
                // Not silent: an already-collecting service is the normal case when analytics.enabled
                // is on, and a silent early return here is why 'analytics fire' could log nothing at all.
                GameLogger.Info($"[Telemetry] DEV force-start skipped — already collecting (phase='{_phase}').");
                return;
            }

            _phase    = string.IsNullOrEmpty(FeatureFlags.AnalyticsPhase) ? "editor-test" : FeatureFlags.AnalyticsPhase;
            _playerId = SaveManager.Instance?.Current?.playerId ?? "";
            bool started = _sink.StartCollection();
            _collecting   = true;
            _startDecided = true;
            _sessionStartTime = Time.realtimeSinceStartup;
            _runStartTime     = _sessionStartTime;
            StartSnapshotLoop();
            StartCoroutine(ProbeCollectEndpoint());

            GameLogger.Info($"[Telemetry] DEV force-start (phase='{_phase}'). {_sink.Describe()}");
            if (!started)
                GameLogger.Warning("[Telemetry] Backend refused StartCollection — events will NOT reach the dashboard.");

            BeginLaunchSession();
            DrainPreStart();
        }

        /// <summary>
        /// Dev-only: fire one of every event with sample data and flush immediately, then report what
        /// actually happened — how many the backend accepted, how many it refused, whether the flush
        /// succeeded, and the backend's own state. Deliberately reports counters rather than a canned
        /// success string: the previous version returned "Fired ..." even when every call had failed.
        /// </summary>
        public string DevFireAll()
        {
            DevForceStart();

            int sentBefore   = _eventsSent;
            int failedBefore = _eventsFailed;

            RecordBuildingPlaced("dev_test_building");
            RecordResearch("dev_test_research");
            RecordTier(3);
            RecordMegastructureStage(1);
            RecordGameUpdateNotice(FeatureFlags.GameDataVersion);
            RecordTutorialStep("dev_test_step", 0);
            RecordAdReward("dev_test_placement", granted: true, adFree: false);
            RecordIapPurchase("dev_test_product", 0.99, "USD");
            RecordPveLeague("joined", 0, 0);
            RecordFeedbackOpened("dev_test");
            RecordWallReached("dev_test_wall");
            RecordWorldUnlocked("dev_test_world");
            RecordPrestige(runCount: 1, netWorthBefore: 12345f, prestigeCurrencyEarned: 42,
                           buildingCount: 7, highestTier: 3);
            CaptureSnapshot();   // the prestige's own snapshot only comes seconds later

            bool flushed = Flush();

            int sent   = _eventsSent   - sentBefore;
            int failed = _eventsFailed - failedBefore;

            return $"Accepted by backend: {sent} event(s). Refused: {failed}. Flush: {(flushed ? "ok" : "FAILED")}.\n" +
                   $"{_sink.Describe()}\n" +
                   $"phase='{_phase}', player='{_playerId}'\n" +
                   "Note: 'accepted' only means the SDK took it — it says nothing about delivery. Run " +
                   "'analytics status' for the collect-endpoint probe: if that host is blocked (DNS/Pi-hole/" +
                   "router), events are accepted here and silently never arrive. It also won't appear unless " +
                   "the event schema is registered in Event Manager for this environment.";
        }

        // Where the UGS Analytics SDK posts events. Cloud Save / Auth / Remote Config use a DIFFERENT host
        // (services.api.unity.com), which is exactly why all three can work perfectly while analytics is
        // dead on the same device: a DNS blocklist that catches "analytics.*" leaves them untouched.
        const string CollectEndpoint = "https://collect.analytics.unity3d.com";

        enum Reach { Unknown, Ok, Unreachable }
        Reach  _endpointReach  = Reach.Unknown;
        string _endpointDetail = "not probed";

        /// <summary>
        /// Dev-only reachability probe for the analytics collect endpoint.
        ///
        /// Deliberately NOT player-facing. A player behind a DNS-level blocker is not experiencing a bug —
        /// the game is unaffected, only our telemetry is — and many block trackers on purpose. Warning them
        /// would be noise they cannot act on.
        ///
        /// It exists because this failure is otherwise invisible *to us*: the DNS lookup fails inside the
        /// SDK's async upload, the exception is swallowed, every event still reports "accepted", and the
        /// dashboard stays empty forever with no client-side symptom. That cost a full debugging cycle to
        /// find once. 'analytics status' should simply say so.
        /// </summary>
        IEnumerator ProbeCollectEndpoint()
        {
            using var req = UnityWebRequest.Head(CollectEndpoint);
            req.timeout = 10;
            yield return req.SendWebRequest();

            // Any HTTP answer — 404 and 405 included — means DNS and TLS worked, which is all we're asking.
            // Only a connection-level failure (overwhelmingly an unresolvable/blocked host) is a finding.
            if (req.result == UnityWebRequest.Result.ConnectionError)
            {
                _endpointReach  = Reach.Unreachable;
                _endpointDetail = req.error;
                GameLogger.Warning(
                    $"[Telemetry] Analytics endpoint UNREACHABLE ({CollectEndpoint}): {req.error}. Events are " +
                    "still recorded and will upload once a network resolves this host — the SDK persists its " +
                    "buffer across sessions — but nothing arrives until then. This is a DNS block, not a game " +
                    "bug: other UGS services use a different host and keep working. Most likely cause on a dev " +
                    "device is YOUR OWN VPN (many filter tracker domains by default); also Pi-hole, AdGuard, " +
                    "NextDNS, router or ISP filtering. Turn the VPN off, or retest on cellular.");
            }
            else
            {
                _endpointReach  = Reach.Ok;
                _endpointDetail = $"HTTP {req.responseCode}";
            }
        }

        public string DevStatus()
        {
            string head;
            if (_collecting)
                head = $"collecting — phase='{_phase}', player='{_playerId}'";
            else if (!_startDecided)
                head = $"starting up — flag not resolved yet; {_preStart.Count} event(s) buffered, to be sent or discarded once it is.";
            else
                head = $"NOT collecting (analytics.enabled={FeatureFlags.AnalyticsEnabled}, " +
                       $"player consent={PrivacyConsent.Analytics}). 'analytics fire' will force-start.";

            // 'accepted' only ever meant the SDK took the event. This line is the one that says whether it
            // could possibly have left the device.
            string reach = _endpointReach switch
            {
                Reach.Ok          => $"reachable ({_endpointDetail})",
                Reach.Unreachable => $"UNREACHABLE ({_endpointDetail}) — DNS/network block; events cannot arrive",
                _                 => $"{_endpointDetail}",
            };

            return $"{head}\n{_sink.Describe()}\n" +
                   (_studioSink != null ? _studioSink.Describe() : $"Studio store: off (analytics.studio.enabled={FeatureFlags.AnalyticsStudioEnabled})") + "\n" +
                   $"collect endpoint: {reach}\n" +
                   $"this session: {_eventsSent} event(s) accepted, {_eventsFailed} refused, " +
                   $"{_pendingEvents} awaiting upload";
        }
#endif

#if UNITY_EDITOR
        /// <summary>Inject a sink without starting collection (EditMode tests for the gating contract).</summary>
        internal void SetSinkForTesting(IAnalyticsSink sink) => _sink = sink;

        /// <summary>Force collection on with a recording sink, bypassing flags/UGS (EditMode tests).</summary>
        internal void StartForTesting(IAnalyticsSink sink, string phase = "test", string playerId = "test-player")
        {
            _sink             = sink;
            _phase            = phase;
            _playerId         = playerId;
            _collecting       = true;
            _startDecided     = true;
            _sessionStartTime = Time.realtimeSinceStartup;
            _runStartTime     = _sessionStartTime;
            DrainPreStart();
        }

        /// <summary>Events recorded before the analytics.enabled decision landed, still held in memory.</summary>
        internal int PreStartCount => _preStart.Count;
#endif
    }
}
