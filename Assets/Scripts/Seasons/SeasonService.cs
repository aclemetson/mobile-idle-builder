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

        SeasonDefinition _def;
        string _defSource;
        bool _loaded;

        protected override void Awake()
        {
            base.Awake();
            AchievementService.Triggered += OnTriggered;
        }

        void OnDestroy()
        {
            if (Instance == this) AchievementService.Triggered -= OnTriggered;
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
            if (Definition != null && State != null) Roll();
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

        public int ClaimableCount => IsLive ? SeasonRules.ClaimableCount(_def, State) : 0;

        // ── Counting ──────────────────────────────────────────────────────────

        void OnTriggered(AchievementTrigger trigger, string targetId, long delta, bool absolute)
        {
            Count(trigger, targetId, delta, absolute, idle: false);
        }

        void Count(AchievementTrigger trigger, string targetId, long delta, bool absolute, bool idle)
        {
            if (!IsLive) return;
            Roll();
            var done = SeasonRules.Count(_def, State, Now, trigger, targetId, delta, absolute);
            if (done.Count == 0) return;
            foreach (var d in done)
            {
                GameLogger.Info($"[Season] {(idle ? "Off screen: " : "")}{(d.daily ? "Daily" : "Task")} {d.task.id} stage {d.stage}: +{d.points} points (total {State.points}).");
                TelemetryService.Instance?.RecordSeasonTaskDone(_def.id, d.task.id,
                    d.daily ? "daily" : d.task.week <= 0 ? "season" : "week", d.stage, d.points, Day, State.points);
                OnStageDone?.Invoke(d);
            }
            OnChanged?.Invoke();
        }

        // ── Claims ────────────────────────────────────────────────────────────

        /// <summary>Claims a tier's free reward and pays it. False when it can't be claimed.</summary>
        public bool Claim(int tier)
        {
            if (!IsLive) return false;
            var save = Save;
            var reward = SeasonRules.Claim(_def, State, tier);
            if (reward == null) return false;
            long entropy = Pay(save, reward, _def.id + ":" + tier);
            TelemetryService.Instance?.RecordSeasonTierClaimed(_def.id, tier, reward.crystals, entropy, reward.prestigeCurrency, Day);
            GameLogger.Info($"[Season] Claimed tier {tier} of {_def.id}.");
            SaveManager.Instance?.SaveLocal();
            OnChanged?.Invoke();
            return true;
        }

        /// <summary>Claims every reached tier; returns how many.</summary>
        public int ClaimAll()
        {
            int n = 0;
            for (int tier = 1; tier <= SeasonRules.TierCount(Definition); tier++)
                if (SeasonRules.CanClaim(_def, State, tier) && Claim(tier)) n++;
            return n;
        }

        static long Pay(SaveData save, SeasonReward reward, string grantId)
        {
            Sfx.PlayInstead(SfxId.DailyReward, SfxId.Crystals);
            if (reward.crystals > 0) CrystalWallet.Credit(save, CrystalSource.Season, grantId, reward.crystals);
            long entropy = EntropyFor(reward, save);
            if (entropy > 0) ECSLoadBridge.Instance?.AddEntropy(entropy);
            if (reward.prestigeCurrency > 0) ECSLoadBridge.Instance?.AddPrestigeCurrency(reward.prestigeCurrency);
            return entropy;
        }

        /// <summary>Entropy a reward pays right now: its minutes of full current production (as the login calendar prices it).</summary>
        public static long EntropyFor(SeasonReward reward, SaveData save)
        {
            if (reward == null || reward.entropyMinutes <= 0 || save == null) return 0;
            long scaled = OfflineCollectionService.ComputeForDuration(save, GameBootstrap.Instance?.gameConfig,
                PersistentUpgradeService.Instance, reward.entropyMinutes * 60f)?.EntropyEarned ?? 0;
            return Math.Max(0, scaled);
        }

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
