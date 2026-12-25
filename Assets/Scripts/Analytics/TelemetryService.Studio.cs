using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Beta events that go to our own store only (live balance loop step 2, #567). Unity rejects an event or a field
    /// whose schema was not registered by hand, so nothing here reaches <see cref="UnityAnalyticsSink"/>:
    /// <see cref="TelemetryEvents.StudioOnly"/> names the events, and the extra <c>player_snapshot</c> fields travel as
    /// "studio extras". Every event goes to <see cref="StudioSink"/> (step 3, #864) when analytics.studio.enabled is on, and
    /// shows in the dev console's <c>analytics log</c>. Consent and the analytics.enabled flag gate them exactly like the
    /// older events.
    /// </summary>
    public partial class TelemetryService
    {
        /// <summary>Away at least this long, and coming back is a new session.</summary>
        internal const double NewSessionAfterSeconds = 30 * 60;

        const float FpsWindowSeconds      = 5f;    // fps_low is the worst window, not the worst frame
        const float AffordPollSeconds     = 2f;

        // Our own event store (StudioSink). Null while analytics.studio.enabled is off.
        IAnalyticsSink _studioSink;

        /// <summary>Starts our own store next to Unity's, when its switch is on. Same consent and flag gate (the caller).</summary>
        void StartStudio()
        {
            if (_studioSink == null)
            {
                if (!FeatureFlags.AnalyticsStudioEnabled) return;
                _studioSink = new StudioSink(new UnityWebStudioTransport(), FeatureFlags.AnalyticsStudioUrl, PlayerToken);
            }
            if (!_studioSink.StartCollection()) GameLogger.Warning("[Telemetry] Studio store has no address (analytics.studio.url).");
        }

        /// <summary>The signed-in player's UGS access token, or null. The studio store checks Unity's signature on it.</summary>
        internal static string PlayerToken()
        {
            try
            {
                var auth = Unity.Services.Authentication.AuthenticationService.Instance;
                return auth.IsSignedIn ? auth.AccessToken : null;
            }
            catch (Exception)
            {
                return null;   // services not initialized yet
            }
        }

        /// <summary>
        /// The local data is being wiped (account deleted, or a full reset): queued events belong to the old player and
        /// must not go out under the next one.
        /// </summary>
        public void ForgetStudioQueue()
        {
            if (_studioSink is StudioSink studio) studio.Clear();
        }

        // ── Session ───────────────────────────────────────────────────────────

        string   _sessionId = "";
        float    _sessionSec;               // foreground seconds of this session
        string   _lastTutorialStep = "";
        DateTime _leftAtUtc;                // default = not in the background
        bool     _launchNoted, _launchNewInstall;
        long     _launchSecondsAway = -1;

        float _fpsTime, _fpsWindowTime, _fpsLow = -1f;
        int   _fpsFrames, _fpsWindowFrames;

        // Beta performance figures (launch schedule p6): what the slowest window looked like, and the phone's state.
        // Sampled once per fps window (5 s), so a slow phone can be tied to a big factory or a world.
        int    _fpsLowBuildings = -1, _buildingsMax, _lowMemory, _thermalMax = -1, _batteryStart = -1;
        string _fpsLowWorld = "";
        double _heapPeakMb;
        bool   _onCharger, _loadedNoted;

        /// <summary>One look at the factory and the phone (<see cref="DevicePerf"/>); -1 where unknown.</summary>
        internal struct PerfSample
        {
            public int    Buildings;
            public string World;
            public double HeapMb;
            public int    Thermal;
            public int    Battery;
            public bool   OnCharger;
        }

        /// <summary>Tests replace the real probe.</summary>
        internal Func<PerfSample> PerfProbeForTesting;

        PerfSample Probe()
        {
            if (PerfProbeForTesting != null) return PerfProbeForTesting();
            try
            {
                return new PerfSample
                {
                    Buildings = QueryBuildingCount(),
                    World     = WorldGate.ActiveWorldId() ?? "",
                    HeapMb    = DevicePerf.HeapMb(),
                    Thermal   = DevicePerf.ThermalLevel(),
                    Battery   = DevicePerf.BatteryPercent(),
                    OnCharger = DevicePerf.OnCharger(),
                };
            }
            catch (Exception e)
            {
                // Telemetry must never break a session: a read that fails (say, before the save loads) is unknown.
                GameLogger.Debug($"[Telemetry] perf sample skipped: {e.Message}");
                return new PerfSample { Buildings = -1, World = "", Thermal = -1, Battery = -1 };
            }
        }

        /// <summary>Folds one sample into the session's figures; <paramref name="newLow"/> = this window is the slowest yet.</summary>
        internal void NotePerfSample(PerfSample s, bool newLow)
        {
            if (s.Buildings > _buildingsMax) _buildingsMax = s.Buildings;
            if (s.HeapMb > _heapPeakMb)      _heapPeakMb   = s.HeapMb;
            if (s.Thermal > _thermalMax)     _thermalMax   = s.Thermal;
            if (s.OnCharger)                 _onCharger    = true;
            if (newLow) { _fpsLowBuildings = s.Buildings; _fpsLowWorld = s.World ?? ""; }
        }

        /// <summary>The OS asked the app to free memory (Application.lowMemory); a phone that does this often may kill us in the background.</summary>
        internal void NoteLowMemory() => _lowMemory++;

        /// <summary>
        /// The save is applied and the factory is on screen: how long the launch took, from the process start. Once per
        /// launch; a return from the background is not a load.
        /// </summary>
        internal void RecordGameLoaded(float loadSec, PerfSample s)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["load_sec"]  = Math.Round((double)loadSec, 1);
            p["buildings"] = (long)Math.Max(0, s.Buildings);
            p["world_id"]  = s.World ?? "";
            Emit(TelemetryEvents.GameLoaded, p);
        }

        /// <summary>
        /// What the launch found on disk, before any save rewrites <c>lastSaved</c>. Called from SaveManager.Awake, so
        /// session_start can say how long the player was away.
        /// </summary>
        public void NoteLaunch(bool newInstall, string lastSavedUtc)
        {
            _launchNoted       = true;
            _launchNewInstall  = newInstall;
            _launchSecondsAway = SecondsSince(lastSavedUtc, GameClock.UtcNow);
        }

        /// <summary>Whole seconds from an ISO time to <paramref name="now"/>; -1 when there is none, 0 when it is in the future.</summary>
        internal static long SecondsSince(string isoUtc, DateTime now)
        {
            if (string.IsNullOrEmpty(isoUtc) ||
                !DateTime.TryParse(isoUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t)) return -1;
            return Math.Max(0L, (long)(now - t.ToUniversalTime()).TotalSeconds);
        }

        void BeginSession(bool newInstall, long secondsAway)
        {
            _sessionId  = Guid.NewGuid().ToString("N");
            _sessionSec = 0f;
            _fpsTime = _fpsWindowTime = 0f;
            _fpsFrames = _fpsWindowFrames = 0;
            _fpsLow = -1f;
            var start = Probe();
            _fpsLowBuildings = -1;
            _fpsLowWorld     = "";
            _buildingsMax    = 0;
            _heapPeakMb      = 0d;
            _thermalMax      = -1;
            _lowMemory       = 0;
            _onCharger       = false;
            _batteryStart    = start.Battery;
            NotePerfSample(start, newLow: false);

            var p = NewParams();
            p["new_install"]        = newInstall;
            p["seconds_away"]       = secondsAway;
            p["device"]             = SystemInfo.deviceModel;
            p["os"]                 = SystemInfo.operatingSystem;
            p["memory_mb"]          = SystemInfo.systemMemorySize;
            p["language"]           = Application.systemLanguage.ToString();
            p["playtime_total_sec"] = SaveManager.Instance?.Current?.playtimeSec ?? 0L;
            p["run_count"]          = (long)(SaveManager.Instance?.Current?.prestigeCount ?? 0) + 1;
            Emit(TelemetryEvents.SessionStart, p);
        }

        void BeginLaunchSession()
        {
            BeginSession(_launchNoted && _launchNewInstall, _launchNoted ? _launchSecondsAway : -1);
        }

        /// <summary>
        /// Sent every time the app goes to the background, because a phone may kill it there without another word. The
        /// length is the session's total so far, so the last session_end of a session_id is the one that counts.
        /// </summary>
        void EmitSessionEnd(string reason)
        {
            if (!_collecting || string.IsNullOrEmpty(_sessionId)) return;
            var p = NewParams();
            p["reason"]             = reason;
            p["length_sec"]         = (long)_sessionSec;
            p["last_tutorial_step"] = _lastTutorialStep;
            p["fps_avg"]            = _fpsTime > 0f ? Math.Round(_fpsFrames / (double)_fpsTime, 1) : 0d;
            p["fps_low"]            = _fpsLow >= 0f ? Math.Round((double)_fpsLow, 1) : 0d;
            p["playtime_total_sec"] = SaveManager.Instance?.Current?.playtimeSec ?? 0L;
            var end = Probe();
            NotePerfSample(end, newLow: false);
            p["fps_low_buildings"]  = (long)_fpsLowBuildings;
            p["fps_low_world"]      = _fpsLowWorld;
            p["buildings_max"]      = (long)_buildingsMax;
            p["heap_peak_mb"]       = Math.Round(_heapPeakMb, 1);
            p["low_memory"]         = (long)_lowMemory;
            p["thermal_max"]        = (long)_thermalMax;
            p["battery_start"]      = (long)_batteryStart;
            p["battery_end"]        = (long)end.Battery;
            p["on_charger"]         = _onCharger;
            Emit(TelemetryEvents.SessionEnd, p);
        }

        internal void OnBackgrounded(string reason, DateTime nowUtc)
        {
            if (_leftAtUtc != default) return;   // pause, then quit: one end
            _leftAtUtc = nowUtc;
            EmitSessionEnd(reason);
            _studioSink?.Flush();
        }

        internal void OnForegrounded(DateTime nowUtc)
        {
            if (_leftAtUtc == default) return;
            double away = (nowUtc - _leftAtUtc).TotalSeconds;
            _leftAtUtc = default;
            if (_collecting && away >= NewSessionAfterSeconds) BeginSession(false, (long)away);
        }

        /// <summary>Adds one frame to the session clock and the frame rate figures.</summary>
        internal void StudioFrame(float dt, bool gameLoaded)
        {
            if (dt <= 0f) return;
            _sessionSec += Mathf.Min(dt, 1f);    // a resume from the background is not play time
            if (!gameLoaded || dt > 1f) return;  // loading hitches would hide how the game itself runs

            _fpsTime += dt;        _fpsFrames++;
            _fpsWindowTime += dt;  _fpsWindowFrames++;
            if (_fpsWindowTime < FpsWindowSeconds) return;
            float fps = _fpsWindowFrames / _fpsWindowTime;
            bool newLow = _fpsLow < 0f || fps < _fpsLow;
            if (newLow) _fpsLow = fps;
            NotePerfSample(Probe(), newLow);
            _fpsWindowTime = 0f;
            _fpsWindowFrames = 0;
        }

        void StudioUpdate()
        {
            var bridge = ECSLoadBridge.Instance;
            bool loaded = bridge != null && bridge.SaveApplied;
            if (loaded && !_loadedNoted)
            {
                _loadedNoted = true;
                RecordGameLoaded(Time.realtimeSinceStartup, Probe());
            }
            StudioFrame(Time.unscaledDeltaTime, loaded);
            (_studioSink as StudioSink)?.Tick(Time.realtimeSinceStartup);
            if (loaded) TickPrestigeSnapshot(Time.realtimeSinceStartup);

            _affordTimer -= Time.unscaledDeltaTime;
            if (_affordTimer > 0f || !loaded || !ShouldRecord) return;
            _affordTimer = AffordPollSeconds;
            PollResearch(ResearchService.Instance);
        }

        // ── Research: waiting on money, or on the timer? ──────────────────────

        float _affordTimer;
        readonly Dictionary<string, float> _affordableSince = new();   // research id -> session seconds
        float _labFreeSince = -1f;

        void PollResearch(ResearchService research)
        {
            if (research == null || research.AllResearch == null) return;
            NoteLabs(research.LabsFull);
            foreach (var r in research.AllResearch)
                if (r != null && !_affordableSince.ContainsKey(r.id) && research.CanPurchase(r)) NoteAffordable(r.id);
        }

        internal void NoteAffordable(string id) => _affordableSince[id] = _sessionSec;

        internal void NoteLabs(bool full)
        {
            if (full) _labFreeSince = -1f;
            else if (_labFreeSince < 0f) _labFreeSince = _sessionSec;
        }

        /// <summary>
        /// A research was bought. <c>affordable_sec</c>: how long the player could already pay for it;
        /// <c>lab_free_sec</c>: how long a lab had stood empty. Long and short = they were waiting on the timer; short
        /// and long = on entropy. Both count from this launch, at a <see cref="AffordPollSeconds"/> s resolution.
        /// </summary>
        public void RecordResearchStarted(string researchId, long cost, long balanceBefore, int durationSec, bool paidMoney)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["research_id"]    = researchId ?? "";
            p["cost"]           = cost;
            p["balance_before"] = balanceBefore;
            p["paid_money"]     = paidMoney;
            p["duration_sec"]   = durationSec;
            p["affordable_sec"] = _affordableSince.TryGetValue(researchId ?? "", out float since) ? (long)(_sessionSec - since) : 0L;
            p["lab_free_sec"]   = _labFreeSince >= 0f ? (long)(_sessionSec - _labFreeSince) : 0L;
            AddRunParams(p);
            Emit(TelemetryEvents.ResearchStarted, p);
            _labFreeSince = -1f;   // a second lab still free is noted again at the next poll
        }

        /// <summary>Wait after a prestige before its snapshot: until the new run is saved, the sample would still hold the old run's research and number.</summary>
        internal const float PrestigeSnapshotDelay = 10f;
        float _prestigeSnapshotAt = -1f;

        internal void TickPrestigeSnapshot(float now)
        {
            if (_prestigeSnapshotAt < 0f || now < _prestigeSnapshotAt) return;
            _prestigeSnapshotAt = -1f;
            CaptureSnapshot();
        }

        void ResetRunTracking()
        {
            _affordableSince.Clear();
            _labFreeSince = -1f;
        }

        // ── Economy and engagement ────────────────────────────────────────────

        /// <summary>Income for time away was paid. Whether it was doubled is the session's <c>ad_reward</c> with placement DoubleOffline.</summary>
        public void RecordOfflineReturn(IdleCollectionResult r, bool resumed)
        {
            if (r == null || !ShouldRecord) return;
            long items = 0;
            if (r.ItemsEarned != null) foreach (var kv in r.ItemsEarned) items += kv.Value;
            var p = NewParams();
            p["seconds_away"]   = (long)r.ElapsedSeconds;
            p["seconds_paid"]   = (long)r.CappedSeconds;
            p["cap_sec"]        = (long)r.MaxSeconds;
            p["entropy_earned"] = r.EntropyEarned;
            p["money_earned"]   = r.MoneyEarned;
            p["items_earned"]   = items;
            p["resumed"]        = resumed;
            AddRunParams(p);
            Emit(TelemetryEvents.OfflineReturn, p);
        }

        /// <summary>One level of a permanent prestige shop upgrade. <paramref name="balanceAfter"/> is the prestige currency left.</summary>
        public void RecordShopUpgrade(string upgradeId, int level, long cost, long balanceAfter)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["upgrade_id"]    = upgradeId ?? "";
            p["level"]         = level;
            p["cost"]          = cost;
            p["balance_after"] = balanceAfter;
            AddRunParams(p);
            Emit(TelemetryEvents.ShopUpgradeBought, p);
        }

        /// <summary>
        /// Crystals came in (positive) or went out. <paramref name="source"/>: a <see cref="CrystalSource"/>, or
        /// <c>iap</c>, <c>shop</c>, <c>research_skip</c>, <c>redeem_code</c>, <c>tournament</c>;
        /// <paramref name="item"/> is what was bought or what paid.
        /// </summary>
        public void RecordCrystals(long amount, string source, string item, long balanceAfter)
        {
            if (amount == 0 || !ShouldRecord) return;
            var p = NewParams();
            p["amount"]        = amount;
            p["source"]        = source ?? "";
            p["item"]          = item ?? "";
            p["balance_after"] = balanceAfter;
            Emit(TelemetryEvents.CrystalsChanged, p);
        }

        /// <summary>A building got another recipe. <paramref name="auto"/>: the game chose it (the only one it can use).</summary>
        public void RecordRecipeSet(string buildingId, string recipeId, bool auto)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["building_id"] = buildingId ?? "";
            p["recipe_id"]   = recipeId ?? "";
            p["auto"]        = auto;
            AddRunParams(p);
            Emit(TelemetryEvents.RecipeSet, p);
        }

        /// <summary><paramref name="kind"/>: speed, storage, input or stack.</summary>
        public void RecordBuildingUpgraded(string buildingId, string kind, int level, long cost)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["building_id"] = buildingId ?? "";
            p["kind"]        = kind ?? "";
            p["level"]       = level;
            p["cost"]        = cost;
            AddRunParams(p);
            Emit(TelemetryEvents.BuildingUpgraded, p);
        }

        /// <summary><paramref name="count"/> is this run's purchases of the field, this one included.</summary>
        public void RecordFieldBought(string fieldId, int count, long cost)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["field_id"] = fieldId ?? "";
            p["count"]    = count;
            p["cost"]     = cost;
            AddRunParams(p);
            Emit(TelemetryEvents.FieldBought, p);
        }

        public void RecordDailyClaimed(int day, long crystals, long entropy, long prestigeCurrency)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["day"]               = day;
            p["crystals"]          = crystals;
            p["entropy"]           = entropy;
            p["prestige_currency"] = prestigeCurrency;
            Emit(TelemetryEvents.DailyClaimed, p);
        }

        public void RecordAchievementClaimed(string achievementId, string category, long crystals, long prestigeCurrency)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["achievement_id"]    = achievementId ?? "";
            p["category"]          = category ?? "";
            p["crystals"]          = crystals;
            p["prestige_currency"] = prestigeCurrency;
            Emit(TelemetryEvents.AchievementClaimed, p);
        }

        public void RecordCyclotron(float energy, int kicks, int perfects, float multiplier, int crystals)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["energy"]     = Math.Round((double)energy, 3);
            p["kicks"]      = kicks;
            p["perfects"]   = perfects;
            p["multiplier"] = Math.Round((double)multiplier, 2);
            p["crystals"]   = crystals;
            AddRunParams(p);
            Emit(TelemetryEvents.CyclotronResult, p);
        }

        public void RecordWorldTaskStage(string stageId, int completed, int total)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["stage_id"]  = stageId ?? "";
            p["completed"] = completed;
            p["total"]     = total;
            p["world_id"]  = WorldGate.ActiveWorldId() ?? "";
            AddRunParams(p);
            Emit(TelemetryEvents.WorldTaskStage, p);
        }

        /// <summary>The Crystal shop was looked at. <paramref name="source"/>: <c>hud</c> (opened) or <c>tab</c> (switched inside it).</summary>
        public void RecordShopOpened(string tab, string source)
        {
            if (!ShouldRecord) return;
            var p = NewParams();
            p["tab"]    = tab ?? "";
            p["source"] = source ?? "";
            p["balance"] = SaveManager.Instance?.Current?.paidCurrency ?? 0L;
            Emit(TelemetryEvents.ShopOpened, p);
        }

        // ── Snapshot extras ───────────────────────────────────────────────────

        double _lastIncomeTotal, _lastSurplusTotal;

        /// <summary>Seconds to wait before snapshot <paramref name="index"/> (0-based): at 1, 3, 5 and 10 minutes, then every 5.</summary>
        internal static float SnapshotDelay(int index) => index switch
        {
            0 => 60f,
            1 => 120f,
            2 => 120f,
            _ => SnapshotIntervalSeconds,
        };

        /// <summary>Snapshot fields for our own store: a player who quits or stalls should leave a reason behind.</summary>
        IDictionary<string, object> SnapshotExtras()
        {
            var save = SaveManager.Instance?.Current;
            var p = NewParams();
            p["playtime_lifetime_sec"] = save?.playtimeSec ?? 0L;   // playtime_total_sec is this session only
            AddRunParams(p);
            p["active_world"] = WorldGate.ActiveWorldId() ?? "";

            var jam = CountBuildingStates();
            p["buildings_running"]   = jam.Running;
            p["buildings_blocked"]   = jam.Blocked;
            p["buildings_starved"]   = jam.Starved;
            p["buildings_unpowered"] = jam.Unpowered;
            p["buildings_no_recipe"] = jam.NoRecipe;
            p["surplus_share"]       = Math.Round(TakeSurplusShare(), 3);

            var goal = ResearchService.Instance != null ? ResearchService.Instance.NextGoal() : null;
            p["next_research_id"]   = goal != null ? goal.id : "";
            p["next_research_cost"] = goal != null ? ResearchService.Instance.EffectiveCost(goal) : 0L;
            p["research_running"]   = ResearchService.Instance != null ? ResearchService.Instance.ActiveCount : 0;
            return p;
        }

        internal enum BuildingState { Running, NoRecipe, Blocked, Unpowered, Starved }

        /// <summary>
        /// Why a building is not working, first reason first: a full output stops it whatever else is wrong, and no
        /// power stops it even with its inputs ready.
        /// </summary>
        internal static BuildingState Classify(bool hasRecipe, int output, int outputCapacity, float powerRatio,
                                               bool needsInputs, bool inputsReady, bool crafting)
        {
            if (!hasRecipe) return BuildingState.NoRecipe;
            if (outputCapacity > 0 && output >= outputCapacity) return BuildingState.Blocked;
            if (powerRatio <= 0f) return BuildingState.Unpowered;
            return needsInputs && !inputsReady && !crafting ? BuildingState.Starved : BuildingState.Running;
        }

        static HashSet<int> _crafters;

        /// <summary>Whether the building type has recipes to run.</summary>
        internal static bool Crafts(int buildingType)
        {
            if (_crafters == null)
            {
                var all = Resources.Load<BuildingDatabaseSO>("BuildingDatabase")?.allBuildings;
                if (all == null) return true;
                _crafters = new HashSet<int>();
                foreach (var b in all)
                    if (b != null && b.supportedRecipes != null && b.supportedRecipes.Length > 0) _crafters.Add(b.buildingId);
            }
            return _crafters.Contains(buildingType);
        }

        struct BuildingStates { public int Running, NoRecipe, Blocked, Unpowered, Starved; }

        static BuildingStates CountBuildingStates()
        {
            var n = new BuildingStates();
            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated) return n;
            try
            {
                var em = world.EntityManager;
                // Switched off or still being built is the player's choice, not a jam.
                using var q = em.CreateEntityQuery(new EntityQueryDesc
                {
                    All = new[]
                    {
                        ComponentType.ReadOnly<BuildingData>(), ComponentType.ReadOnly<RecipeProcessData>(),
                        ComponentType.ReadOnly<RecipeInputSlot>(), ComponentType.ReadOnly<BuildingOutputSlot>(),
                        ComponentType.ReadOnly<BuildingInventoryConfig>(),
                    },
                    None = new[]
                    {
                        ComponentType.ReadOnly<EntropySinkTag>(), ComponentType.ReadOnly<InputOff>(),
                        ComponentType.ReadOnly<UnderConstruction>(),
                    },
                });
                using var entities = q.ToEntityArray(Unity.Collections.Allocator.Temp);
                foreach (var e in entities)
                {
                    // Generators, relays, storage and springs craft nothing, so they can't be jammed or miss a recipe.
                    if (!em.HasComponent<CollectorData>(e) && !Crafts(em.GetComponentData<BuildingData>(e).BuildingType)) continue;
                    var process = em.GetComponentData<RecipeProcessData>(e);
                    var outputs = em.GetBuffer<BuildingOutputSlot>(e, true);
                    int output = 0;
                    for (int i = 0; i < outputs.Length; i++) output += outputs[i].Quantity;
                    float power = em.HasComponent<PowerStatus>(e) ? em.GetComponentData<PowerStatus>(e).ThrottleRatio : 1f;
                    if (em.HasComponent<StreamStatus>(e)) power *= em.GetComponentData<StreamStatus>(e).Ratio;

                    // A collector runs on its field, with no inputs and sometimes no recipe of its own.
                    bool collector = em.HasComponent<CollectorData>(e);
                    switch (Classify(collector || process.RecipeID >= 0, output,
                                     em.GetComponentData<BuildingInventoryConfig>(e).OutputCapacity, power,
                                     !collector && em.GetBuffer<RecipeInputSlot>(e, true).Length > 0,
                                     process.InputsSatisfied, process.IsCrafting))
                    {
                        case BuildingState.NoRecipe:  n.NoRecipe++;  break;
                        case BuildingState.Blocked:   n.Blocked++;   break;
                        case BuildingState.Unpowered: n.Unpowered++; break;
                        case BuildingState.Starved:   n.Starved++;   break;
                        default:                      n.Running++;   break;
                    }
                }
            }
            catch (Exception ex)
            {
                GameLogger.Debug($"[Telemetry] building states skipped: {ex.Message}");
            }
            return n;
        }

        /// <summary>Share of automation income since the last snapshot that came from selling surplus items.</summary>
        double TakeSurplusShare()
        {
            double income = _lastIncomeTotal;
            var world = World.DefaultGameObjectInjectionWorld;
            if (world != null && world.IsCreated)
            {
                try
                {
                    using var q = world.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<AutomationIncome>());
                    if (q.CalculateEntityCount() == 1) income = q.GetSingleton<AutomationIncome>().Total;
                }
                catch (Exception ex) { GameLogger.Debug($"[Telemetry] income read skipped: {ex.Message}"); }
            }
            double surplus = SurplusSaleLog.TotalEarned;
            double share = SurplusShare(income - _lastIncomeTotal, surplus - _lastSurplusTotal);
            _lastIncomeTotal  = income;
            _lastSurplusTotal = surplus;
            return share;
        }

        internal static double SurplusShare(double income, double surplus) =>
            income <= 0d || surplus <= 0d ? 0d : Math.Min(1d, surplus / income);

        // ── Routing and the dev log ───────────────────────────────────────────

        /// <summary>
        /// Our own copy of an event: its params, the studio extras and the session id. Kept apart from the dictionary
        /// Unity gets, which must hold registered fields only.
        /// </summary>
        void EmitStudio(string eventName, IDictionary<string, object> p, IDictionary<string, object> extras)
        {
            var copy = new Dictionary<string, object>(p) { ["session_id"] = _sessionId };
            if (extras != null) foreach (var kv in extras) copy[kv.Key] = kv.Value;
            if (_studioSink != null && !_studioSink.RecordEvent(eventName, copy))
                GameLogger.Warning($"[Telemetry] event '{eventName}' was NOT accepted by the studio store.");
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Remember(eventName, copy);
#endif
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        const int MaxLogged = 300;
        readonly Queue<string> _log = new();
        readonly Dictionary<string, int> _seen = new();

        void Remember(string eventName, IDictionary<string, object> p)
        {
            _seen[eventName] = _seen.TryGetValue(eventName, out int n) ? n + 1 : 1;
            var sb = new StringBuilder();
            sb.Append(TimeSpan.FromSeconds((long)_sessionSec)).Append(TelemetryEvents.StudioOnly.Contains(eventName) ? "  studio  " : "  both    ")
              .Append(eventName);
            foreach (var kv in p)
            {
                if (kv.Key is "player_id" or "collection_phase" or "session_id") continue;
                sb.Append("  ").Append(kv.Key).Append('=').Append(Convert.ToString(kv.Value, CultureInfo.InvariantCulture));
            }
            if (_log.Count >= MaxLogged) _log.Dequeue();
            _log.Enqueue(sb.ToString());
        }

        /// <summary>The newest <paramref name="count"/> events, oldest first.</summary>
        public string DevLog(int count)
        {
            if (_log.Count == 0)
                return _collecting ? "No events yet." : "No events: not collecting (see 'analytics status').";
            var all = _log.ToArray();
            int from = Math.Max(0, all.Length - Math.Max(1, count));
            return string.Join("\n", all, from, all.Length - from);
        }

        /// <summary>How often each event fired since launch, and which never did: the checklist for a play-through.</summary>
        public string DevCoverage()
        {
            var fired = new List<string>();
            var missing = new List<string>();
            foreach (var name in TelemetryEvents.All)
                if (_seen.TryGetValue(name, out int n)) fired.Add($"{name} x{n}"); else missing.Add(name);
            return $"Fired ({fired.Count}): {string.Join(", ", fired)}\nNot yet ({missing.Count}): {string.Join(", ", missing)}";
        }
#endif

#if UNITY_EDITOR
        internal void SetStudioSinkForTesting(IAnalyticsSink sink) => _studioSink = sink;
        internal void BeginSessionForTesting() => BeginLaunchSession();
#endif
    }

    /// <summary>Every telemetry event the game can send, and which of them only our own store gets.</summary>
    public static class TelemetryEvents
    {
        public const string SessionStart       = "session_start";
        public const string SessionEnd         = "session_end";
        public const string OfflineReturn      = "offline_return";
        public const string ShopUpgradeBought  = "shop_upgrade_bought";
        public const string CrystalsChanged    = "crystals_changed";
        public const string RecipeSet          = "recipe_set";
        public const string BuildingUpgraded   = "building_upgraded";
        public const string FieldBought        = "field_bought";
        public const string ResearchStarted    = "research_started";
        public const string DailyClaimed       = "daily_claimed";
        public const string AchievementClaimed = "achievement_claimed";
        public const string CyclotronResult    = "cyclotron_result";
        public const string WorldTaskStage     = "world_task_stage";
        public const string ShopOpened         = "shop_opened";
        public const string GameLoaded         = "game_loaded";

        /// <summary>Never sent to Unity, which has no schema for them.</summary>
        public static readonly HashSet<string> StudioOnly = new()
        {
            SessionStart, SessionEnd, OfflineReturn, ShopUpgradeBought, CrystalsChanged, RecipeSet, BuildingUpgraded,
            FieldBought, ResearchStarted, DailyClaimed, AchievementClaimed, CyclotronResult, WorldTaskStage, ShopOpened,
            GameLoaded,
        };

        /// <summary>Events with a schema in the Unity dashboard; our store gets these too.</summary>
        public static readonly string[] Unity =
        {
            "prestige_completed", "building_placed", "research_completed", "tier_reached", "wall_reached", "world_unlocked",
            "megastructure_stage", "broadcast_shown", "managers_refunded", "game_update_notice", "player_snapshot",
            "notification_permission", "notification_preference", "notification_opened_local", "dev_console_used",
            "tutorial_step", "ad_reward", "iap_purchase", "pve_league", "feedback_opened", "code_redeemed",
            "season_opened", "season_task_done", "season_tier_claimed", "season_daily_done", "season_ended",
        };

        public static IEnumerable<string> All
        {
            get
            {
                foreach (var e in Unity) yield return e;
                foreach (var e in StudioOnly) yield return e;
            }
        }
    }
}
