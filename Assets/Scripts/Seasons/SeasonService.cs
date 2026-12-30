using System;
using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Runs the current season (version 1, free track, 2026-12-22): loads the definition, counts every achievement
    /// event against the open tasks (<see cref="AchievementService.Triggered"/>), and pays claimed tiers the way the
    /// login calendar does (crystals through <see cref="CrystalWallet.Credit"/>, entropy as minutes of production,
    /// prestige currency through the bridge). Everything is off unless <see cref="FeatureFlags.SeasonEnabled"/>.
    /// Created at startup by <see cref="PremiumServicesBootstrap"/>; the state lives in <see cref="SaveData.season"/>.
    /// </summary>
    public class SeasonService : SingletonMonoBehaviour<SeasonService>
    {
        protected override bool PersistAcrossScenes => true;

        public const string DefaultSeasonId = "season_0";

        /// <summary>Something changed: points, a stage, a claim, a new definition. The Season panel redraws.</summary>
        public event Action OnChanged;
        /// <summary>A task stage was completed (for the toast).</summary>
        public event Action<SeasonRules.StageDone> OnStageDone;
        /// <summary>A message for the player (a claim the server refused or couldn't take).</summary>
        public event Action<string> OnMessage;

        SeasonDefinition _def;
        string _defSource;
        bool _loaded;

        protected override void Awake()
        {
            base.Awake();
            if (Instance != this) return;   // a duplicate: destroyed by the base, must not count achievements too
            AchievementService.Triggered += OnTriggered;
        }

        protected override void OnDestroy()
        {
            if (Instance == this) AchievementService.Triggered -= OnTriggered;
            base.OnDestroy();
        }

        // ── Definition ────────────────────────────────────────────────────────

        /// <summary>The season definition (Remote Config's season.def, else the build's copy), or null when there is none or it is broken.</summary>
        public SeasonDefinition Definition
        {
            get
            {
                if (!_loaded) Reload();
                return _def;
            }
        }

        /// <summary>Where the definition came from, for the dev console.</summary>
        public string DefinitionSource => _defSource;

        /// <summary>Reads the definition again (after a Remote Config fetch, or from the dev console).</summary>
        public void Reload()
        {
            _loaded = true;
            _def = null;
            _defSource = "";
            string json = FeatureFlags.SeasonDef;
            string source = "remote config season.def";
            if (string.IsNullOrWhiteSpace(json))
            {
                string id = string.IsNullOrEmpty(FeatureFlags.SeasonId) ? DefaultSeasonId : FeatureFlags.SeasonId;
                var asset = Resources.Load<TextAsset>("Seasons/" + id);
                if (asset == null) { GameLogger.Warning($"[Season] No definition Resources/Seasons/{id}.json."); return; }
                json = asset.text;
                source = "Resources/Seasons/" + id;
            }
            _def = Parse(json, source, out _defSource);
            OnChanged?.Invoke();
        }

        /// <summary>Parses and checks a definition; null (with the problems logged) when it is broken.</summary>
        public static SeasonDefinition Parse(string json, string source, out string usedSource)
        {
            usedSource = source;
            SeasonDefinition def;
            try { def = JsonUtility.FromJson<SeasonDefinition>(json); }
            catch (Exception e) { GameLogger.Warning($"[Season] {source}: not valid JSON ({e.Message})."); return null; }
            var problems = SeasonRules.Validate(def);
            if (problems.Count > 0)
            {
                GameLogger.Warning($"[Season] {source} refused: {string.Join("; ", problems)}");
                return null;
            }
            return def;
        }

        // ── State ─────────────────────────────────────────────────────────────

        static SaveData Save => SaveManager.Instance?.Current;
        static DateTime Now => GameClock.UtcNow;

        public SeasonSaveData State
        {
            get
            {
                var save = Save;
                if (save == null) return null;
                save.season ??= new SeasonSaveData();
                return save.season;
            }
        }

        /// <summary>The feature is on, there is a valid definition and the season is running now.</summary>
        public bool IsLive => FeatureFlags.SeasonEnabled && Definition != null && State != null
                              && SeasonRules.IsLive(_def, State, Now);

        /// <summary>The state matches the definition and today's dailies (call before reading the state for display).</summary>
        public void Prepare()
        {
            if (Definition != null && State != null) { Roll(); EnsureBand(); }
        }

        /// <summary>Proposes this save's band the first time a season is seen (the server keeps the first it hears).</summary>
        void EnsureBand()
        {
            var st = State;
            if (st == null || st.band >= 0 || _def == null || st.id != _def.id) return;
            st.band = BandOf(Save);
        }

        /// <summary>0 Physics, 1 Chemistry, 2 Biology, 3 Engineering, 4 after the Dyson Sphere: the furthest the save has reached.</summary>
        public static int BandOf(SaveData save)
        {
            if (save == null) return 0;
            if (save.megastructureStage >= 5) return 4;
            var worlds = save.unlockedWorlds;
            if (WorldGate.IsOpen(WorldGate.Engineering, worlds)) return 3;
            if (WorldGate.IsOpen(WorldGate.Biology, worlds)) return 2;
            if (WorldGate.IsOpen(WorldGate.Chemistry, worlds)) return 1;
            return 0;
        }

        /// <summary>Tiers can be claimed: from the start until 28 days after the end.</summary>
        public bool ClaimOpen => FeatureFlags.SeasonEnabled && Definition != null && State != null
                                 && SeasonRules.ClaimOpen(_def, State, Now);

        /// <summary>The season ended and the player hasn't seen its results card.</summary>
        public bool ResultsDue => FeatureFlags.SeasonEnabled && Definition != null && State != null
                                  && SeasonRules.ResultsDue(_def, State, Now);

        public void MarkResultsShown()
        {
            if (State == null) return;
            State.resultsShown = true;
            SaveManager.Instance?.SaveLocal();
        }

        /// <summary>Season notification times for <see cref="NotificationService"/> (seasons on, tutorial done).</summary>
        public static void FillNotifications(NotificationInputs inputs, SaveData save, DateTime now)
        {
            var svc = Instance;
            if (inputs == null || svc == null || !FeatureFlags.SeasonEnabled || save?.tutorial == null || save.tutorial.isActive) return;
            var def = svc.Definition;
            var st = svc.State;
            if (def == null || st == null) return;
            SeasonRules.Reminders(def, st, now, svc.ClaimableCount, out var start, out var lastDay, out var reward);
            inputs.SeasonStartIn = start;
            inputs.SeasonLastDayIn = lastDay;
            inputs.SeasonRewardIn = reward;
        }

        const float RollSeconds = 15f;
        float _nextRoll;

        // Day close and season end are noticed while the game runs, not only when a task counts or the panel opens.
        void Update()
        {
            // Live deliveries count about once a second, so the panel moves while you watch.
            if (_liveDelivered > 0 && Time.unscaledTime >= _nextLive)
            {
                _nextLive = Time.unscaledTime + 1f;
                long items = _liveDelivered;
                _liveDelivered = 0;
                Count(AchievementTrigger.DeliverItem, "", items, false, idle: false);
            }
            if (Time.unscaledTime >= _nextSync) { _nextSync = Time.unscaledTime + SyncSeconds; _ = SyncAsync(); }
            if (Time.unscaledTime < _nextRoll) return;
            _nextRoll = Time.unscaledTime + RollSeconds;
            // Held off-screen items count once the save is in; with seasons off (or no season running) they are dropped.
            if (s_pendingOffscreen > 0 && State != null)
            {
                if (IsLive) CountOffscreen();
                else s_pendingOffscreen = 0;
            }
            if (FeatureFlags.SeasonEnabled && Definition != null && State != null) Roll();
        }

        // ── Deliveries (#642, owner 2026-12-23) ──────────────────────────────
        // The "deliver items" tasks count items that reach a sink (the Demon, the Calorimeter) or ship on a truck
        // (Engineering), never the steps on the way. The world on screen counts live (the sinks' DemonDelivery log via
        // WorldTaskService, truck orders via CrewService); the other worlds deliver from their idle snapshots at 100%
        // while you play (OtherWorldsIncome); time away delivers every world's snapshot at the idle collection rate,
        // which the Higgs Boson upgrades raise (OfflineCollectionService). Achievements still count every craft.

        static long s_pendingOffscreen;
        long _liveDelivered;
        float _nextLive;

        /// <summary>The world on screen delivered <paramref name="items"/> (a sink or a truck). Counted within a second.</summary>
        public static void CreditDelivered(long items)
        {
            if (items > 0 && Instance != null) Instance._liveDelivered += items;
        }

        /// <summary>An idle payout came back (cold start or return): its deliveries count. Held until the next check.</summary>
        public static void CreditIdle(SaveData save, IdleCollectionResult result)
        {
            if (result == null) return;
            long items = SeasonRules.Delivered(result.DemonDelivered);
            if (items <= 0) return;
            GameLogger.Info($"[Season] Idle {result.CappedSeconds / 3600f:0.##} h delivered {items} items toward the season.");
            s_pendingOffscreen += items;
        }

        /// <summary>The other worlds delivered <paramref name="items"/> while you play (100%). Held until the next check.</summary>
        public static void CreditOtherWorlds(long items)
        {
            if (items > 0) s_pendingOffscreen += items;
        }

        /// <summary>Items a second every world's idle snapshot delivers at 100% (telemetry and the dev console).</summary>
        public static double ItemRate(SaveData save)
        {
            double rate = 0d;
            if (save?.siteSnapshots != null) foreach (var snap in save.siteSnapshots) rate += SeasonRules.ItemRate(snap);
            else rate = SeasonRules.ItemRate(save?.idleSnapshot);
            return rate;
        }

        void CountOffscreen()
        {
            long items = s_pendingOffscreen;
            s_pendingOffscreen = 0;
            Count(AchievementTrigger.DeliverItem, "", items, false, idle: true);
        }

        /// <summary>Prepares the state and sends what that closed: season_daily_done, season_ended (seasons on only).</summary>
        void Roll()
        {
            var r = SeasonRules.Roll(State, _def, Now);
            if (!FeatureFlags.SeasonEnabled) return;
            var t = TelemetryService.Instance;
            if (r.dayClosed) t?.RecordSeasonDailyDone(_def.id, r.closedDay, r.dailiesDone, r.dailiesTotal);
            if (r.ended)     t?.RecordSeasonEnded(r.endedId, r.endedTier, r.endedPoints, r.endedClaimed);
        }

        public bool TryStart(out DateTime start) => SeasonRules.TryStart(Definition, State, out start);

        public TimeSpan TimeLeft => TryStart(out var start) ? SeasonRules.End(start, _def) - Now : TimeSpan.Zero;

        public int Week => TryStart(out var start) ? SeasonRules.Week(start, Now) : 1;

        public int Day => TryStart(out var start) ? SeasonRules.Day(start, Now) : 1;

        public List<SeasonTask> TodaysDailies => SeasonRules.DailyFor(Definition, Now);

        public TimeSpan TimeToNextDay => Now.Date.AddDays(1) - Now;

        public int ClaimableCount
        {
            get
            {
                if (!ClaimOpen) return 0;
                int n = 0;
                for (int tier = 1; tier <= SeasonRules.TierCount(_def); tier++)
                    if (!_claiming.Contains(tier) && SeasonRules.CanClaim(_def, State, tier)) n++;
                return n;
            }
        }

        // ── Counting ──────────────────────────────────────────────────────────

        void OnTriggered(AchievementTrigger trigger, string targetId, long delta, bool absolute)
        {
            Count(trigger, targetId, delta, absolute, idle: false);
        }

        void Count(AchievementTrigger trigger, string targetId, long delta, bool absolute, bool idle)
        {
            if (!IsLive) return;
            Roll();
            EnsureBand();
            var done = SeasonRules.Count(_def, State, Now, trigger, targetId, delta, absolute);
            if (done.Count == 0) return;
            foreach (var d in done)
            {
                QueueReport(d);
                GameLogger.Info($"[Season] {(idle ? "Off screen: " : "")}{(d.daily ? "Daily" : "Task")} {d.task.id} stage {d.stage}: +{d.points} points (total {State.points}).");
                TelemetryService.Instance?.RecordSeasonTaskDone(_def.id, d.task.id,
                    d.daily ? "daily" : d.task.week <= 0 ? "season" : "week", d.stage, d.points, Day, State.points);
                OnStageDone?.Invoke(d);
            }
            OnChanged?.Invoke();
        }

        // ── Claims ────────────────────────────────────────────────────────────

        // ── Server (phase 2, #642) ────────────────────────────────────────────
        // The server keeps the points and pays the track (CloudCode/PveModule Seasons.cs, shared SeasonServerRules).
        // The client still counts, shows its own points at once and queues each finished stage; every SyncSeconds
        // (and before a claim) the queue goes to SeasonReport, and once it is empty the server's points and claimed
        // tiers replace the local ones. A dev-console start (season start / day) stays local: the server's dates differ.

        const float SyncSeconds = 30f;
        float _nextSync = 5f;
        bool _syncing;
        readonly HashSet<int> _claiming = new();

        /// <summary>Points and claims go through the server (not for a dev-console start).</summary>
        public bool ServerMode => State != null && string.IsNullOrEmpty(State.devStartUtc);

        /// <summary>A claim for this tier is on its way to the server.</summary>
        public bool IsClaiming(int tier) => _claiming.Contains(tier);

        /// <summary>The last server answer's error ("" = fine), for the dev console.</summary>
        public string LastServerError { get; private set; } = "";

        void QueueReport(SeasonRules.StageDone d)
        {
            if (!ServerMode || d.task == null) return;
            State.pendingReports.Add(new SeasonStageReport
            {
                task = d.task.id, stage = d.stage, day = d.daily ? SeasonRules.DayKey(Now) : "",
            });
            _nextSync = Mathf.Min(_nextSync, Time.unscaledTime + 2f);   // send soon, in one batch with any others
        }

        /// <summary>Sends the queued stages (and, once, what this save had before the server) and takes the server's state.</summary>
        public async System.Threading.Tasks.Task<bool> SyncAsync()
        {
            if (_syncing || !ClaimOpen || !ServerMode) return false;
            var state = State;
            var def = _def;
            _syncing = true;
            try
            {
                EnsureBand();
                var outcome = await SyncState(state, def, Now);
                LastServerError = outcome.error ?? "";
                if (outcome.ok && State == state) OnChanged?.Invoke();
                return outcome.ok && State == state;
            }
            finally { _syncing = false; }
        }

        internal struct SyncOutcome
        {
            public bool ok;
            public string error;
        }

        /// <summary>
        /// One sync of <paramref name="state"/> with the server (no Unity objects, for tests). The first sync of a season
        /// seeds the stages this save already finished and records the tiers it already paid; those tiers then stay
        /// claimed even if the server would not record them (<see cref="SeasonSaveData.paidBeforeServer"/>, #1058).
        /// </summary>
        internal static async System.Threading.Tasks.Task<SyncOutcome> SyncState(SeasonSaveData state, SeasonDefinition def, DateTime now)
        {
            if (state == null || def == null) return new SyncOutcome { error = SeasonErrors.NoSeason };
            if (!state.serverSeeded) Seed(state, now);
            var sent = new List<SeasonStageReport>(state.pendingReports);
            var res = sent.Count > 0 ? await SeasonApi.Report(def.id, sent, state.band) : await SeasonApi.Status(def.id, state.band);
            if (IsNetwork(res.error)) return new SyncOutcome { error = res.error };
            if (state.id != def.id) return new SyncOutcome();   // the season changed meanwhile
            if (!string.IsNullOrEmpty(res.error))
            {
                GameLogger.Warning($"[Season] Server: {res.error}");
                return new SyncOutcome { error = res.error };
            }
            foreach (var r in sent) state.pendingReports.Remove(r);
            if (res.refused != null && res.refused.Count > 0)
                GameLogger.Warning($"[Season] Server refused {res.refused.Count} stage(s): {string.Join(", ", res.refused)}");

            // Tiers this save paid before the server kept them: record them there (pays nothing).
            if (!state.serverSeeded)
            {
                foreach (int tier in new List<int>(state.paidBeforeServer ?? new List<int>()))
                    if (res.claimed == null || !res.claimed.Contains(tier))
                    {
                        var rec = await SeasonApi.Claim(def.id, tier, false, record: true);
                        if (IsNetwork(rec.error)) return new SyncOutcome { error = rec.error };
                        if (string.IsNullOrEmpty(rec.error)) res = rec;
                        else if (rec.error != SeasonErrors.Claimed)
                            GameLogger.Warning($"[Season] Server would not record paid tier {tier} ({rec.error}); it stays claimed here.");
                    }
                state.serverSeeded = true;
                GameLogger.Info($"[Season] Server now keeps {def.id}: {res.points} points, {res.claimed?.Count ?? 0} tier(s) claimed.");
            }
            if (state.pendingReports.Count == 0) Apply(state, res);
            return new SyncOutcome { ok = true };
        }

        /// <summary>
        /// The first sync of a season: report every stage this save already finished (chapter tasks and today's dailies)
        /// and remember the tiers it already paid. Earlier days' dailies were cleared at their day's end, so their points
        /// never reach the server (accepted: version 1 saves only, and only for the testers who had Season 0 on).
        /// </summary>
        internal static void Seed(SeasonSaveData state, DateTime now)
        {
            string today = SeasonRules.DayKey(now);
            foreach (var c in state.stagesDone)
            {
                if (c == null || c.count <= 0) continue;
                bool daily = c.id.StartsWith(SeasonRules.DailyPrefix, StringComparison.Ordinal);
                string id = daily ? c.id.Substring(SeasonRules.DailyPrefix.Length) : c.id;
                state.pendingReports.Add(new SeasonStageReport { task = id, stage = (int)c.count, day = daily ? today : "" });
            }
            state.paidBeforeServer ??= new List<int>();
            foreach (int tier in state.claimed)
                if (!state.paidBeforeServer.Contains(tier)) state.paidBeforeServer.Add(tier);
        }

        /// <summary>Takes the server's band, points and claimed tiers; tiers paid before the server stay claimed.</summary>
        internal static void Apply(SeasonSaveData state, SeasonServerResponse res)
        {
            if (res.band >= 0) state.band = res.band;   // the server's band wins (fixed on its first call)
            state.points = res.points;
            state.claimed.Clear();
            if (res.claimed != null) state.claimed.AddRange(res.claimed);
            if (state.paidBeforeServer != null)
                foreach (int tier in state.paidBeforeServer)
                    if (!state.claimed.Contains(tier)) state.claimed.Add(tier);
        }

        static bool IsNetwork(string error) => error != null && error.StartsWith("network:", StringComparison.Ordinal);

        /// <summary>
        /// Claims a tier's free reward. Through the server (it checks the points and pays the crystals into the ledger
        /// when economy.enabled is on), or locally for a dev-console start. False when it can't be claimed now.
        /// </summary>
        public bool Claim(int tier)
        {
            if (!ClaimOpen || _claiming.Contains(tier) || !SeasonRules.CanClaim(_def, State, tier)) return false;
            if (!ServerMode) return ClaimLocal(tier);
            _ = ClaimServerAsync(tier);
            return true;
        }

        async System.Threading.Tasks.Task ClaimServerAsync(int tier)
        {
            var def = _def;
            _claiming.Add(tier);
            OnChanged?.Invoke();
            try
            {
                // The server must have every finished stage before it can agree the tier is reached.
                if (State.pendingReports.Count > 0 || !State.serverSeeded)
                {
                    while (_syncing) await System.Threading.Tasks.Task.Yield();
                    await SyncAsync();
                }
                var res = await SeasonApi.Claim(def.id, tier, CrystalWallet.Enabled);
                if (State == null || State.id != def.id) return;
                if (!string.IsNullOrEmpty(res.error))
                {
                    LastServerError = res.error;
                    if (res.error == SeasonErrors.Claimed) { if (!State.claimed.Contains(tier)) State.claimed.Add(tier); }
                    else
                    {
                        GameLogger.Warning($"[Season] Claim tier {tier} refused: {res.error}");
                        OnMessage?.Invoke(IsNetwork(res.error) ? Loc.Ui("Can't reach the server. Try again in a moment.")
                                                        : Loc.Ui("This reward can't be claimed right now."));
                        if (!IsNetwork(res.error) && State.pendingReports.Count == 0) Apply(State, res);
                    }
                    return;
                }
                var save = Save;
                if (!State.claimed.Contains(tier)) State.claimed.Add(tier);
                if (State.pendingReports.Count == 0) Apply(State, res);
                long entropy = Pay(save, res.reward, def.id + ":" + tier, res.crystalsPaid);
                TelemetryService.Instance?.RecordSeasonTierClaimed(def.id, tier, res.reward.crystals, entropy, res.reward.prestigeCurrency, Day);
                GameLogger.Info($"[Season] Claimed tier {tier} of {def.id} (server{(res.crystalsPaid ? ", crystals in the ledger" : "")}).");
                SaveManager.Instance?.SaveLocal();
            }
            finally
            {
                _claiming.Remove(tier);
                OnChanged?.Invoke();
            }
        }

        bool ClaimLocal(int tier)
        {
            var save = Save;
            var reward = SeasonRules.Claim(_def, State, tier);
            if (reward == null) return false;
            long entropy = Pay(save, reward, _def.id + ":" + tier, false);
            TelemetryService.Instance?.RecordSeasonTierClaimed(_def.id, tier, reward.crystals, entropy, reward.prestigeCurrency, Day);
            GameLogger.Info($"[Season] Claimed tier {tier} of {_def.id} (local).");
            SaveManager.Instance?.SaveLocal();
            OnChanged?.Invoke();
            return true;
        }

        /// <summary>Claims every reached tier; returns how many were started.</summary>
        public int ClaimAll()
        {
            int n = 0;
            for (int tier = 1; tier <= SeasonRules.TierCount(Definition); tier++)
                if (SeasonRules.CanClaim(_def, State, tier) && Claim(tier)) n++;
            return n;
        }

        /// <summary>Pays a claimed tier. Crystals the server already put in the ledger (<paramref name="crystalsPaid"/>) are only shown.</summary>
        internal static long Pay(SaveData save, SeasonReward reward, string grantId, bool crystalsPaid)
        {
            Sfx.PlayInstead(SfxId.DailyReward, SfxId.Crystals);
            if (reward.entropyMinutes > 0) RewardPricing.Refresh();   // price today's factory, not the last autosave
            if (reward.crystals > 0)
            {
                if (crystalsPaid) _ = CrystalWallet.RefreshAsync();   // the server put them in the ledger: show them
                else CrystalWallet.Credit(save, CrystalSource.Season, grantId, reward.crystals);
            }
            long entropy = EntropyFor(reward, save);
            if (entropy > 0) ECSLoadBridge.Instance?.AddEntropy(entropy);
            if (reward.prestigeCurrency > 0) ECSLoadBridge.Instance?.AddPrestigeCurrency(reward.prestigeCurrency);
            return entropy;
        }

        /// <summary>Entropy a reward pays right now: its minutes of full current production, never less than its flat
        /// <see cref="SeasonReward.entropy"/> (priced exactly as the login calendar, <see cref="RewardPricing"/>).</summary>
        public static long EntropyFor(SeasonReward reward, SaveData save) =>
            reward == null ? 0 : RewardPricing.EntropyFor(reward.entropy, reward.entropyMinutes, save);

        // ── Dev console ───────────────────────────────────────────────────────

        /// <summary>Dev: the season starts <paramref name="daysAgo"/> days before today (0 = today), so any day can be tested.</summary>
        public void DevStart(int daysAgo)
        {
            if (Definition == null || State == null) return;
            SeasonRules.Prepare(State, _def, Now);
            State.devStartUtc = SeasonRules.DayKey(Now.Date.AddDays(-Math.Max(0, daysAgo)));
            OnTriggered(AchievementTrigger.Login, "", 1, false);   // today's login counts at once
            SaveManager.Instance?.SaveLocal();
            OnChanged?.Invoke();
        }

        /// <summary>Dev: adds points straight to the track.</summary>
        public void DevAddPoints(int points)
        {
            if (Definition == null || State == null) return;
            SeasonRules.Prepare(State, _def, Now);
            State.points = Math.Max(0, State.points + points);
            SaveManager.Instance?.SaveLocal();
            OnChanged?.Invoke();
        }

        /// <summary>Dev: forgets this season's progress (the dev start stays unless <paramref name="clearStart"/>).</summary>
        public void DevReset(bool clearStart)
        {
            var save = Save;
            if (save == null) return;
            string start = clearStart ? "" : save.season?.devStartUtc ?? "";
            save.season = new SeasonSaveData { devStartUtc = start };
            if (Definition != null) SeasonRules.Prepare(save.season, _def, Now);
            SaveManager.Instance?.SaveLocal();
            OnChanged?.Invoke();
        }
    }
}
