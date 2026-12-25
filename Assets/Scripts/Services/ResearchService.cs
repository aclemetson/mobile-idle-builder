using System;
using System.Collections.Generic;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Manages the research tree: tracks unlock state, checks affordability, and runs the
    /// research timers. Starting a research deducts entropy up front and begins a real-time
    /// timer in a free lab (one lab, plus one per Parallel Labs level, #641); the node unlocks when the timer
    /// elapses, on a later tick, or offline on the next load. A running timer can be skipped for crystals, or
    /// finished with one of the run's Free Research.
    /// </summary>
    public class ResearchService : SingletonMonoBehaviour<ResearchService>
    {
        private ResearchSO[] _allResearch;

        private EntityQuery _effectsQuery;
        private bool        _effectsDirty;
        private bool        _effectsReady;

        /// <summary>Fired when a research timer is started.</summary>
        public event Action<ResearchSO> OnResearchStarted;
        /// <summary>Fired whenever a research finishes (instantly, on timer, or via skip).</summary>
        public event Action<ResearchSO> OnResearchUnlocked;

        /// <summary>Physics Grid Expansion levels owned this run (<see cref="BuildAreaRingsIn"/>).</summary>
        public int BuildAreaRings => BuildAreaRingsIn(WorldGate.Physics);

        // World -> Grid Expansion levels owned this run, cached when effects change. Each world's area grows only with
        // its own line (owner, 2026-12-02).
        private readonly Dictionary<string, int> _buildAreaRings = new();

        /// <summary>Grid Expansion levels owned this run in <paramref name="worldId"/> (its own research only).</summary>
        public int BuildAreaRingsIn(string worldId) =>
            _buildAreaRings.TryGetValue(BuildAreaRules.WorldKey(worldId), out int n) ? n : 0;

        /// <summary>True when <paramref name="worldId"/> has a Grid Expansion line, so its map starts small.</summary>
        public bool HasBuildAreaLine(string worldId)
        {
            if (_allResearch == null) return BuildAreaRules.AppliesTo(worldId);
            string key = BuildAreaRules.WorldKey(worldId);
            if (!_buildAreaLines.TryGetValue(key, out bool has))
                _buildAreaLines[key] = has = BuildAreaRules.HasLine(_allResearch, key);
            return has;
        }

        // World -> has a Grid Expansion line; research data doesn't change while playing, so asked once per world.
        private readonly Dictionary<string, bool> _buildAreaLines = new();

        public IReadOnlyList<ResearchSO> AllResearch => _allResearch;

        private readonly HashSet<string> _unlockedIds = new();

        // Running timers, lab 1 first. Cached so Update() avoids per-frame save lookups/parsing.
        private readonly List<(ResearchSO research, DateTime completeUtc)> _active = new();

        private EntityManager _em;
        private EntityQuery _progressQuery;
        private EntityQuery _moneyQuery;   // crew world money (C2b)

        protected override void Awake()
        {
            base.Awake();
            if (Instance != this) return;
            var db = Resources.Load<ResearchDatabaseSO>("ResearchDatabase");
            _allResearch = db != null ? db.allResearch : System.Array.Empty<ResearchSO>();

            // Overlay any cached remote balance overrides onto the loaded research (no-op when none published).
            GameDataOverrides.ApplyResearch(_allResearch);
        }

        void Start()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            if (world != null)
            {
                _em = world.EntityManager;
                _progressQuery = _em.CreateEntityQuery(ComponentType.ReadWrite<PlayerProgressData>());
                _moneyQuery    = MoneyWallet.CreateQuery(_em);
                _effectsQuery  = _em.CreateEntityQuery(ComponentType.ReadWrite<ResearchEffects>());
                _effectsReady  = true;
            }

            LoadFromSave(SaveManager.Instance?.Current);
            SaveManager.CurrentReplaced += OnCurrentReplaced;
        }

        protected override void OnDestroy()
        {
            SaveManager.CurrentReplaced -= OnCurrentReplaced;
            base.OnDestroy();
        }

        void OnCurrentReplaced(SaveData save)
        {
            // A destroyed or replaced instance (OnDestroy doesn't run for DestroyImmediate outside Play) lets go.
            if (this == null || Instance != this) { SaveManager.CurrentReplaced -= OnCurrentReplaced; return; }
            LoadFromSave(save);
        }

        /// <summary>
        /// (Re)reads the unlocked research and the active timer from <paramref name="save"/>. Start runs while the
        /// loading screen may still be asking "which save?", so a cloud choice calls this again with the cloud save
        /// (<see cref="SaveManager.CurrentReplaced"/>); the old run's research, timer and effects must not survive.
        /// </summary>
        internal void LoadFromSave(SaveData save)
        {
            _unlockedIds.Clear();
            long refund = MigrateMergedResearch(save);
            if (refund > 0) RefundRetired(save, refund);
            if (save?.unlockedResearch != null)
                foreach (var id in save.unlockedResearch) _unlockedIds.Add(id);

            // Backfill: a recipe whose research was finished before the recipe was gated on it
            // (helium..iron in recipes.json had no requires_research) was never marked known and
            // stayed out of the Recipes panel. MarkKnown is idempotent, so this is cheap on load.
            foreach (var id in _unlockedIds) MarkGatedRecipesKnown(id);

            // Restore the in-progress research timers; complete any that already elapsed
            // while the app was closed (offline completion, mirrors the speed-boost UtcNow pattern).
            RestoreActiveTimers(save);
            ProcessActiveTimer();

            // A save from before shop tiers (or one mid-run at a milestone) opens its tier now (#645).
            ShopTiers.Update(save, ShopTiers.OxygenWallPrereqs(), PersistentUpgradeService.Instance);

            _effectsDirty = true;
        }

        void Update()
        {
            TryApplyEffectsToECS();
            if (_active.Count > 0) ProcessActiveTimer();
        }

        // ── Query ────────────────────────────────────────────────────────────

        public bool IsUnlocked(string id) =>
            !string.IsNullOrEmpty(id) && _unlockedIds.Contains(id);

        /// <summary>
        /// False while <paramref name="research"/> needs a world that isn't unlocked yet (WorldGate): Physics past
        /// silicon and the Chemistry tree wait for the Chemistry tasks.
        /// </summary>
        public bool WorldOpen(ResearchSO research) =>
            WorldGate.ResearchOpen(research, SaveManager.Instance?.Current?.unlockedWorlds);

        /// <summary>
        /// False while <paramref name="research"/> is a wall whose prestige shop levels aren't owned yet (WallGate, P6):
        /// the player prestiges at the wall until they can buy them.
        /// </summary>
        public bool ShopGateMet(ResearchSO research) => WallGate.Met(research, ShopLevel);

        /// <summary>"Needs Catalysis VII (prestige shop)" while the wall's levels are missing, else null.</summary>
        public string ShopGateText(ResearchSO research) =>
            WallGate.LockText(research, ShopLevel,
                id => System.Array.Find(PersistentUpgradeService.All, u => u.id == id)?.displayName ?? id);

        /// <summary>False while <paramref name="research"/>'s pack (lattice L5) or its items from other worlds are not yet delivered.</summary>
        public bool DeliveriesMet(ResearchSO research) =>
            ResearchDeliveries.IsDone(SaveManager.Instance?.Current, research) &&
            ResearchDeliveries.WorldDone(SaveManager.Instance?.Current, research);

        /// <summary>"Deliver to the Demon: Lithium 3/20, ..." while the pack is missing, else null.</summary>
        public string DeliveryText(ResearchSO research)
        {
            var save = SaveManager.Instance?.Current;
            string world = ResearchDeliveries.WorldLockText(save, research), pack = ResearchDeliveries.LockText(save, research);
            return world == null ? pack : pack == null ? world : world + "\n" + pack;
        }

        static int ShopLevel(string id) => PersistentUpgradeService.Instance?.GetLevel(id) ?? 0;

        /// <summary>
        /// Product of <see cref="ResearchSO.fieldCooldownMult"/> across every unlocked research node.
        /// Returns 1 when nothing relevant is unlocked. Used to shorten the field tap cooldown
        /// (combines multiplicatively with the permanent prestige reduction).
        /// </summary>
        public float GetFieldCooldownMultiplier()
        {
            if (_allResearch == null) return 1f;
            float mult = 1f;
            foreach (var r in _allResearch)
            {
                if (r == null || r.fieldCooldownMult >= 1f) continue;
                if (IsUnlocked(r.id)) mult *= r.fieldCooldownMult;
            }
            return mult;
        }

        /// <summary>
        /// Sum of every effect of <paramref name="type"/> across the given (unlocked) research.
        /// Values of the same type add up; returns 0 when none apply.
        /// </summary>
        public static float SumEffect(IEnumerable<ResearchSO> unlocked, ResearchEffectType type)
        {
            float total = 0f;
            if (unlocked == null) return total;
            foreach (var r in unlocked)
            {
                if (r == null || r.effects == null) continue;
                foreach (var e in r.effects)
                    if (e.type == type) total += e.value;
            }
            return total;
        }

        /// <summary>Total of one effect type across all currently unlocked research.</summary>
        public float GetEffectTotal(ResearchEffectType type)
        {
            if (_allResearch == null) return 0f;
            var unlocked = new List<ResearchSO>();
            foreach (var r in _allResearch)
                if (r != null && IsUnlocked(r.id)) unlocked.Add(r);
            return SumEffect(unlocked, type);
        }

        /// <summary>
        /// Pushes the research effect totals into the ResearchEffects ECS singleton. The player entity
        /// comes from a SubScene and may not exist yet, so this retries each frame while dirty.
        /// </summary>
        private void TryApplyEffectsToECS()
        {
            if (!_effectsDirty) return;
            // Appraisal (item prices) and the build area live outside ECS, so they apply before the ECS singleton exists.
            ItemStars.SetResearchValueBonus(GetEffectTotal(ResearchEffectType.ItemValue));
            CacheBuildAreaRings();
            if (!_effectsReady) return;
            if (_effectsQuery.IsEmptyIgnoreFilter) return;
            _effectsQuery.SetSingleton(new ResearchEffects
            {
                ConveyorSpeedMult = 1f + GetEffectTotal(ResearchEffectType.ConveyorSpeed),
                MaxStreamStack    = StreamStackRules.Clamp(1 + (int)GetEffectTotal(ResearchEffectType.StreamStack)),
                ExtraAtp          = (int)GetEffectTotal(ResearchEffectType.AtpCapacity),
                AtpSpeedBonus     = GetEffectTotal(ResearchEffectType.AtpSpeed)
            });
            _effectsDirty = false;
        }

        private void CacheBuildAreaRings()
        {
            _buildAreaRings.Clear();
            if (_allResearch == null) return;
            var unlocked = new List<ResearchSO>();
            foreach (var r in _allResearch)
                if (r != null && IsUnlocked(r.id)) unlocked.Add(r);
            foreach (var r in unlocked)
            {
                string key = BuildAreaRules.WorldKey(r.world);
                if (!_buildAreaRings.ContainsKey(key)) _buildAreaRings[key] = BuildAreaRules.RingsIn(unlocked, key);
            }
        }

        /// <summary>Research labs: one, plus one per Parallel Labs level (#641).</summary>
        public int LabCount =>
            ActiveResearchSlots.LabCount(PersistentUpgradeService.Instance?.GetEffect(UpgradeEffectType.ResearchLabSlots) ?? 0f);

        /// <summary>True while any research timer is running.</summary>
        public bool HasActiveResearch => _active.Count > 0;

        /// <summary>True while every lab is running a research: nothing more can start.</summary>
        public bool LabsFull => _active.Count >= LabCount;

        /// <summary>How many researches are running now.</summary>
        public int ActiveResearchCount => _active.Count;

        /// <summary>True while <paramref name="id"/> is running in a lab.</summary>
        public bool IsActive(string id) => IndexOfActive(id) >= 0;

        /// <summary>Seconds left on <paramref name="id"/>'s timer (0 if it isn't running or already elapsed).</summary>
        public double RemainingSeconds(string id)
        {
            int i = IndexOfActive(id);
            if (i < 0) return 0;
            double rem = (_active[i].completeUtc - GameClock.UtcNow).TotalSeconds;
            return rem > 0 ? rem : 0;
        }

        /// <summary>Crystal cost to skip <paramref name="id"/>'s timer right now (0 if it isn't running).</summary>
        public long SkipCost(string id) =>
            IsActive(id) ? PremiumShopCalculator.CalcResearchSkipCost(RemainingSeconds(id)) : 0;

        /// <summary>The running research that finishes first, or null (the HUD strip shows it).</summary>
        public ResearchSO ActiveResearch
        {
            get
            {
                int best = -1;
                for (int i = 0; i < _active.Count; i++)
                    if (best < 0 || _active[i].completeUtc < _active[best].completeUtc) best = i;
                return best < 0 ? null : _active[best].research;
            }
        }

        public string ActiveResearchId => ActiveResearch?.id;

        /// <summary>Seconds left on the research that finishes first (0 if none).</summary>
        public double ActiveRemainingSeconds => RemainingSeconds(ActiveResearchId);

        /// <summary>
        /// Returns true if the player can afford this research and all prerequisites
        /// are already unlocked and it isn't running. (Does NOT consider free labs: see <see cref="LabsFull"/>.)
        /// </summary>
        public bool CanPurchase(ResearchSO research)
        {
            if (!IsReachable(research)) return false;

            // Tutorial: while collection is paused only the tutorial's next research can be bought, and a
            // player already stuck on it gets it for what they hold (TutorialResearchPolicy).
            if (!TutorialResearchPolicy.CanBuy(research.id, IsUnlocked)) return false;

            // The crew world's research is bought with money (C2b): same prerequisites, other wallet.
            if (PaysMoney(research)) return MoneyBalance >= EffectiveMoneyCost(research);

            long currentEntropy = GetCurrentEntropy();
            long cost           = EffectiveCost(research);
            return currentEntropy >= cost || TutorialResearchPolicy.IsRescue(research.id, currentEntropy, cost);
        }

        /// <summary>The cheapest research that only its price still stands in front of, or null (telemetry: what the player saves for).</summary>
        public ResearchSO NextGoal()
        {
            ResearchSO best = null;
            if (_allResearch == null) return null;
            foreach (var r in _allResearch)
                if (r != null && !PaysMoney(r) && IsReachable(r) && (best == null || EffectiveCost(r) < EffectiveCost(best))) best = r;
            return best;
        }

        /// <summary>How many labs are working.</summary>
        public int ActiveCount => _active.Count;

        /// <summary>Everything but the price: not done or running, and its world, shop levels, deliveries and prerequisites are met.</summary>
        private bool IsReachable(ResearchSO research)
        {
            if (research == null) return false;
            if (IsUnlocked(research.id) || IsActive(research.id)) return false;
            if (!WorldOpen(research)) return false;
            if (!ShopGateMet(research)) return false;
            if (!DeliveriesMet(research)) return false;

            if (research.prerequisites != null)
            {
                foreach (var prereq in research.prerequisites)
                {
                    if (prereq != null && !IsUnlocked(prereq.id))
                        return false;
                }
            }
            return true;
        }

        /// <summary>
        /// What this research costs now: the authored cost less the Memory Resonance upgrade discount.
        /// Use for every price shown and charged (<see cref="ResearchCost"/>).
        /// </summary>
        public long EffectiveCost(ResearchSO research)
        {
            if (research == null) return 0;
            float global  = PersistentUpgradeService.Instance?.GetEffect(UpgradeEffectType.GlobalResearchDiscount) ?? 0f;
            return ResearchCost.Effective(research.costBaseCurrency, global);
        }

        /// <summary>True for research of the crew world (its tab or its required world): bought with money, always.</summary>
        public static bool IsCrewResearch(ResearchSO research) =>
            research != null && (WorldGate.IsCrewWorld(research.world) || WorldGate.IsCrewWorld(research.requiredWorld));

        /// <summary>
        /// True when buying <paramref name="research"/> costs money: crew research only, wherever it is bought. The
        /// currency follows the research's world, not the live one: other worlds' research stays on entropy even while
        /// the crew world is live (pricing it at cost / crew_money_scale made it nearly free).
        /// </summary>
        public bool PaysMoney(ResearchSO research) => IsCrewResearch(research);

        /// <summary>True while the crew world is the live world.</summary>
        public bool CrewLive => _effectsReady && MoneyWallet.IsLive(_moneyQuery);

        /// <summary>$ held (0 before ECS is up).</summary>
        public double MoneyBalance => _effectsReady ? MoneyWallet.Balance(_moneyQuery) : 0d;

        /// <summary>
        /// The research's price in $: its <c>moneyCost</c> (cost / crew_money_scale, scripts/crew_money.py), less the
        /// Memory Resonance discount as for entropy.
        /// </summary>
        public long EffectiveMoneyCost(ResearchSO research)
        {
            if (research == null) return 0;
            float global = PersistentUpgradeService.Instance?.GetEffect(UpgradeEffectType.GlobalResearchDiscount) ?? 0f;
            // moneyCost is the price as given (scripts/crew_money.py); 0 = free (Ore Prospecting: the sim starts with it).
            return ResearchCost.Effective(System.Math.Max(0L, research.moneyCost), global);
        }

        /// <summary>The price to show on a card or tree node: "$12k" for money, "◈ 12k" for entropy.</summary>
        public string CostText(ResearchSO research) =>
            PaysMoney(research) ? MoneyFormat.Format(EffectiveMoneyCost(research))
                                : "◈ " + HudText.ShortNumber(EffectiveCost(research));

        /// <summary>True when the player holds the price in the currency <see cref="PaysMoney"/> picks (greyed-button check).</summary>
        public bool CanAffordCost(ResearchSO research) =>
            PaysMoney(research) ? MoneyBalance >= EffectiveMoneyCost(research) : GetCurrentEntropy() >= EffectiveCost(research);

        /// <summary>Research Overdrive's largest timer cut: 15 levels of 5% (#641; was -50% at 10 levels).</summary>
        public const float MaxTimerCut = 0.75f;

        /// <summary>Effective research time after the Research Overdrive prestige bonus (capped at <see cref="MaxTimerCut"/>).</summary>
        public int EffectiveDurationSeconds(ResearchSO research)
        {
            if (research == null) return 0;
            float reduction = Mathf.Min(MaxTimerCut,
                PersistentUpgradeService.Instance?.GetEffect(UpgradeEffectType.ResearchSpeed) ?? 0f);
            return Mathf.Max(0, Mathf.RoundToInt(research.durationSeconds * (1f - reduction)));
        }

        /// <summary>
        /// Running research the player may still finish at once this run (<see cref="FinishFree"/>): the Free
        /// Research levels (#491) less the ones already used this run (<see cref="CurrentRunData.freeResearchUsed"/>,
        /// reset by prestige).
        /// </summary>
        public int FreeResearchLeft =>
            FreeResearchRule.Remaining(PersistentUpgradeService.Instance?.GetEffect(UpgradeEffectType.FreeResearch) ?? 0f,
                                       SaveManager.Instance?.Current?.currentRun?.freeResearchUsed ?? 0);

        // ── Start / complete ─────────────────────────────────────────────────

        /// <summary>
        /// Starts the research: deducts entropy up front and begins the timer in a free lab. Research with a
        /// zero (or fully-reduced-to-zero) duration completes instantly. No-op while every lab is busy.
        /// </summary>
        public void Purchase(ResearchSO research)
        {
            if (research == null || LabsFull || !CanPurchase(research)) return;

            bool paidMoney = PaysMoney(research);
            long held = paidMoney ? (long)MoneyBalance : GetCurrentEntropy();
            long paid = paidMoney ? EffectiveMoneyCost(research) : EffectiveCost(research);

            // Check-and-spend in one step; CanPurchase already confirmed the balance.
            if (paidMoney)
            {
                // Crew world: money through the one spend helper (C2b). No entropy achievement tick for dollars.
                if (!MoneyWallet.Spend(_progressQuery, _moneyQuery, EffectiveCost(research), research.costBaseCurrency,
                                       EffectiveMoneyCost(research), forceMoney: true)) return;
            }
            else
            {
                if (TutorialResearchPolicy.IsRescue(research.id, held, paid))
                    paid = EntropyWallet.SpendUpTo(_progressQuery, paid, research.costBaseCurrency);
                else if (!EntropyWallet.TrySpend(_progressQuery, paid, research.costBaseCurrency)) return;
                AchievementService.Instance?.NotifyEntropySpent(paid);
            }

            int effective = EffectiveDurationSeconds(research);
            TelemetryService.Instance?.RecordResearchStarted(research.id, paid, held, effective, paidMoney);
            if (effective <= 0)
            {
                CompleteResearch(research);
                return;
            }

            _active.Add((research, GameClock.UtcNow.AddSeconds(effective)));
            if (SaveManager.Instance?.Current != null)
            {
                WriteActive(SaveManager.Instance.Current);
                SaveManager.Instance.SaveLocal();
            }

            GameLogger.Info($"[ResearchService] Started: {research.displayName} ({effective}s)");
            Sfx.Play(SfxId.ResearchStart);
            OnResearchStarted?.Invoke(research);
        }

        /// <summary>
        /// Free Research (#491, chosen since #641): finishes the running research <paramref name="id"/> at once with
        /// one of this run's free ones. Returns false when it isn't running or none are left.
        /// </summary>
        public bool FinishFree(string id)
        {
            int i = IndexOfActive(id);
            var run = SaveManager.Instance?.Current?.currentRun;
            if (i < 0 || run == null || FreeResearchLeft <= 0) return false;
            var research = _active[i].research;
            run.freeResearchUsed++;
            GameLogger.Info($"[ResearchService] Free research: {research.displayName} ({FreeResearchLeft} left this run)");
            CompleteResearch(research);   // saves
            return true;
        }

        /// <summary>Skips the running research that finishes first (<see cref="Skip"/>).</summary>
        public bool SkipActive() => Skip(ActiveResearchId);

        /// <summary>
        /// Instantly finishes the running research <paramref name="id"/> by spending crystals scaled to the time
        /// remaining. Returns false if it isn't running or the player cannot afford it.
        /// </summary>
        public bool Skip(string id)
        {
            int index = IndexOfActive(id);
            if (index < 0) return false;
            var target = _active[index].research;
            var save = SaveManager.Instance?.Current;
            if (save == null) return false;

            long cost = SkipCost(id);
            if (save.paidCurrency < cost) return false;

            // economy.enabled: charge the server first; the research completes when the charge lands
            // (OnResearchUnlocked rebuilds the panel). Priced by the server from the same remaining time.
            if (CrystalWallet.Enabled)
            {
                if (!CrystalWallet.CanSpend) { CrystalWallet.ReportCannotSpend(); return false; }
                var research = target;
                _ = CrystalWallet.ChargeThenApply(CrystalSku.ResearchSkip, 0, RemainingSeconds(id), price =>
                {
                    if (!IsActive(research.id)) return false;   // finished or changed meanwhile
                    var s = SaveManager.Instance?.Current;
                    if (s == null) return false;
                    s.paidCurrency -= price;
                    TelemetryService.Instance?.RecordCrystals(-price, "research_skip", research.id, s.paidCurrency);
                    GameLogger.Info($"[ResearchService] Skipped {research.displayName} for {price}◆ (server)");
                    CompleteResearch(research);
                    return true;
                });
                return false;
            }

            save.paidCurrency -= cost;
            TelemetryService.Instance?.RecordCrystals(-cost, "research_skip", target.id, save.paidCurrency);
            GameLogger.Info($"[ResearchService] Skipped {target.displayName} for {cost}◆");
            CompleteResearch(target); // clears the timer and saves
            return true;
        }

        /// <summary>
        /// Marks the research unlocked, frees its lab, persists, and fires events.
        /// </summary>
        private void CompleteResearch(ResearchSO research)
        {
            _unlockedIds.Add(research.id);
            int lab = IndexOfActive(research.id);
            if (lab >= 0) _active.RemoveAt(lab);

            var save = SaveManager.Instance?.Current;
            if (save != null)
            {
                save.unlockedResearch ??= new();
                if (!save.unlockedResearch.Contains(research.id))
                    save.unlockedResearch.Add(research.id);
                WriteActive(save);
                // Milestone research (the Oxygen wall's prerequisites, Iron, Ecosystems) opens a shop tier for good.
                ShopTiers.Update(save, ShopTiers.OxygenWallPrereqs(), PersistentUpgradeService.Instance);
                SaveManager.Instance.SaveLocal();
            }

            _effectsDirty = true;

            // Mark any JSON recipes gated behind this research as "known" (persists across prestige)
            int discovered = MarkGatedRecipesKnown(research.id);

            GameLogger.Info($"[ResearchService] Completed: {research.displayName}");
            Sfx.Play(CompletionSound(BuildAreaRules.Grows(research), discovered));
            OnResearchUnlocked?.Invoke(research);

            AchievementService.Instance?.NotifyResearchCompleted(research.id);
            foreach (var wall in WallGate.ReachedBy(research, _allResearch, IsUnlocked, WorldOpen, ShopLevel))
                TelemetryService.Instance?.RecordWallReached(wall.id);

            // Research is the only thing that unlocks codex entries (it is what marks recipes
            // known, just above), so this is the one place the total can change. NotifyCodexUnlocked
            // takes an absolute total rather than a delta, so recount instead of incrementing —
            // Evaluate does Max(current, total), making it safe to call with an unchanged value.
            AchievementService.Instance?.NotifyCodexUnlocked(RecipeKnowledgeService.CountCodexEntries());
        }

        /// <summary>Marks the research's recipes known; returns how many were new to the player (not from an earlier run).</summary>
        private static int MarkGatedRecipesKnown(string researchId)
        {
            var knowledge = RecipeKnowledgeService.Instance;
            if (knowledge == null || RecipeDatabase.Instance?.Recipes == null) return 0;
            int discovered = 0;
            foreach (var id in RecipesGatedBy(RecipeDatabase.Instance.Recipes, researchId))
            {
                if (!knowledge.IsKnown(id)) discovered++;
                knowledge.MarkKnown(id);
            }
            return discovered;
        }

        /// <summary>
        /// The research-complete sound: Grid Expansion opens the map, research that teaches a recipe the player
        /// never had is a discovery (the reveal sting), anything else the discovery chime. Pure.
        /// </summary>
        internal static SfxId CompletionSound(bool growsArea, int recipesDiscovered) =>
            growsArea ? SfxId.Expand : recipesDiscovered > 0 ? SfxId.Discover : SfxId.ResearchDone;

        /// <summary>Ids of the JSON recipes that <paramref name="researchId"/> unlocks.</summary>
        internal static IEnumerable<string> RecipesGatedBy(IEnumerable<RecipeJson> recipes, string researchId)
        {
            foreach (var r in recipes)
                if (r != null && !string.IsNullOrEmpty(researchId) && r.requires_research == researchId)
                    yield return r.id;
        }

        /// <summary>Loads the persisted timers into the cache (no completion). A save with more running research
        /// than labs keeps them all: they finish, and no new one starts meanwhile.</summary>
        private void RestoreActiveTimers(SaveData save)
        {
            _active.Clear();
            foreach (var e in ActiveResearchSlots.Read(save))
            {
                var so = FindResearch(e.id);
                if (so == null || _unlockedIds.Contains(so.id)) continue;
                if (!TimeStamps.TryParseUtc(e.completeUtc, out var done)) continue;
                _active.Add((so, done));
            }
        }

        /// <summary>Completes every research whose timer has elapsed. Safe to call any time.</summary>
        public void ProcessActiveTimer()
        {
            if (!ClockGuard.IsSettled) return;   // the phone's date may have been changed; server time is on its way
            ClampActiveTimers(GameClock.UtcNow);
            for (int i = _active.Count - 1; i >= 0; i--)
                if (i < _active.Count && GameClock.UtcNow >= _active[i].completeUtc)
                    CompleteResearch(_active[i].research);
        }

        // A timer further ahead than the research lasts: the clock ran ahead when it started and was put right since.
        // Compared with the full length, because a Research Speed level bought meanwhile does not shorten it.
        void ClampActiveTimers(DateTime now)
        {
            bool changed = false;
            for (int i = 0; i < _active.Count; i++)
            {
                var (research, completeUtc) = _active[i];
                if (research == null || research.durationSeconds <= 0) continue;
                var latest = now.AddSeconds(research.durationSeconds);
                if (completeUtc <= latest.AddSeconds(5)) continue;
                _active[i] = (research, latest);
                changed = true;
            }
            if (changed && SaveManager.Instance?.Current != null) WriteActive(SaveManager.Instance.Current);
        }

        int IndexOfActive(string id)
        {
            if (string.IsNullOrEmpty(id)) return -1;
            for (int i = 0; i < _active.Count; i++)
                if (_active[i].research != null && _active[i].research.id == id) return i;
            return -1;
        }

        // Mirrors the cache into the save's lab 1 + labs 2+ fields.
        void WriteActive(SaveData save)
        {
            var entries = new List<ActiveResearchEntry>(_active.Count);
            foreach (var a in _active)
                entries.Add(new ActiveResearchEntry { id = a.research.id, completeUtc = a.completeUtc.ToString("O") });
            ActiveResearchSlots.Write(save, entries);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        /// <summary>
        /// Unlocks research by ID without checking prerequisites, cost, or timer.
        /// Updates the live in-memory set, SaveData, and marks gated recipes as known.
        /// Safe to call any time after ResearchService.Start() has run.
        /// </summary>
        public void ForceUnlock(string researchId)
        {
            if (string.IsNullOrEmpty(researchId) || _unlockedIds.Contains(researchId)) return;

            _unlockedIds.Add(researchId);

            var save = SaveManager.Instance?.Current;
            if (save != null)
            {
                save.unlockedResearch ??= new();
                if (!save.unlockedResearch.Contains(researchId))
                    save.unlockedResearch.Add(researchId);
            }

            int lab = IndexOfActive(researchId);
            if (lab >= 0)
            {
                _active.RemoveAt(lab);
                if (save != null) WriteActive(save);
            }

            MarkGatedRecipesKnown(researchId);
            _effectsDirty = true;

            var so = FindResearch(researchId);
            if (so != null)
                OnResearchUnlocked?.Invoke(so);

            GameLogger.Debug($"[TutorialSkip] Force-unlocked research: {researchId}");
        }

        /// <summary>
        /// Dev console "research finish": completes the running research that finishes first, through the normal
        /// completion path (save, recipes, effects, OnResearchUnlocked, so tutorial steps waiting on it advance).
        /// Returns the finished research, or null when none is running.
        /// </summary>
        public ResearchSO DevFinishActive()
        {
            var research = ActiveResearch;
            if (research == null) return null;
            CompleteResearch(research);
            return research;
        }
#endif

        // ── Prestige reset ───────────────────────────────────────────────────

        /// <summary>
        /// Clears all unlocked research and any in-progress timer for the new run.
        /// Called by PrestigeSystem. The caller clears the matching
        /// SaveData fields before saving.
        /// </summary>
        public void ResetAll()
        {
            _unlockedIds.Clear();
            _active.Clear();
            _effectsDirty = true;
            GameLogger.Info("[ResearchService] Research reset for prestige.");
        }

        // ── Helpers ──────────────────────────────────────────────────────────

        /// <summary>
        /// Research merged into another node: removed id -> the node that now does its job. A save that bought
        /// (or is researching) the removed node gets the node it was merged into, so it keeps what it paid for.
        /// </summary>
        internal static readonly System.Collections.Generic.Dictionary<string, string> MergedResearch = new()
        {
            // 2026-11-19: Surplus Containment unlocks Input Capacity upgrades too.
            { "feedstock_buffers", "surplus_containment" },
            // 2026-11-23 Item Timeline (scripts/apply_item_timeline.py REMOVED_RESEARCH): the s/r-process capture
            // groups became the Spallation descent and Uranium is mined from the Uranium Vein.
            { "transition_metals",            "iron_convergence" },
            { "precious_metals",              "spallation_1" },
            { "exotic_metals",                "spallation_1" },
            { "lanthanides_and_heavy_metals", "spallation_3" },
            { "heavy_transition_metals",      "spallation_5" },
            { "rapid_neutron_capture",        "spallation_4" },
            { "slow_neutron_capture",         "spallation_7" },
            { "fissile_extraction",           "heavy_elements" },
            // Phase 2: Organic Chemistry became Hydrocarbons (and Alcohols and Acids after it).
            { "organic_chemistry",            "hydrocarbons" },
            // Phase 3: Biology's precursors are the life chemicals; metals and materials moved to Engineering.
            { "biochem_precursors",           "energy_currency" },
            { "reaction_engineering",         "ore_prospecting" },
            { "advanced_molecules",           "roasting" },
            { "materials_science",            "steelmaking" },
            { "advanced_materials",           "metamaterials" },
            // Phase 4: the components moved to the Engineering world.
            { "component_engineering",        "circuitry" },
            { "megastructure_theory",         "dyson_engineering" },
        };

        /// <summary>
        /// Research removed with no replacement: id -> its entropy price. A save that finished one just drops it
        /// (it already had the benefit); one whose timer was running on it gets the price back.
        /// </summary>
        internal static readonly System.Collections.Generic.Dictionary<string, long> RetiredResearch = new()
        {
            // 2026-11-24: field tap-cooldown research. Nobody taps fields once Automation I's harvesters arrive,
            // so these were dead weight in the tree; Transportation I now follows Automation I.
            { "rapid_extraction_i",  150 },
            { "rapid_extraction_ii", 48000 },
        };

        /// <summary>
        /// Rewrites merged research ids in <paramref name="save"/> (unlocked list and the running timers) and drops
        /// retired ones. Returns the entropy to refund for retired research whose timers were running. Idempotent.
        /// </summary>
        internal static long MigrateMergedResearch(SaveData save)
        {
            if (save == null) return 0;
            long refund = 0;
            save.unlockedResearch?.RemoveAll(id => id != null && RetiredResearch.ContainsKey(id));
            var labs = ActiveResearchSlots.Read(save);
            bool labsChanged = false;
            for (int i = labs.Count - 1; i >= 0; i--)
                if (RetiredResearch.TryGetValue(labs[i].id, out long price))
                {
                    refund += price;
                    labs.RemoveAt(i);
                    labsChanged = true;
                }
            if (save.unlockedResearch != null)
            {
                for (int i = save.unlockedResearch.Count - 1; i >= 0; i--)
                {
                    if (!MergedResearch.TryGetValue(save.unlockedResearch[i], out var into)) continue;
                    save.unlockedResearch.RemoveAt(i);
                    if (!save.unlockedResearch.Contains(into)) save.unlockedResearch.Add(into);
                }
            }
            for (int i = labs.Count - 1; i >= 0; i--)
            {
                if (!MergedResearch.TryGetValue(labs[i].id, out var active)) continue;
                labsChanged = true;
                // Already owns (or already researching) what the timer was buying: drop it rather than run it twice.
                if ((save.unlockedResearch != null && save.unlockedResearch.Contains(active))
                    || labs.Exists(e => e.id == active)) labs.RemoveAt(i);
                else labs[i].id = active;
            }
            if (labsChanged) ActiveResearchSlots.Write(save, labs);
            return refund;
        }

        // A retired research's running timer: give its price back. Into the live ECS balance when the save has
        // already been applied, otherwise into the save before it is.
        void RefundRetired(SaveData save, long amount)
        {
            bool live = _effectsReady && ECSLoadBridge.Instance != null && ECSLoadBridge.Instance.IsLoaded
                        && !_progressQuery.IsEmpty;
            if (live)
            {
                var e = _progressQuery.GetSingletonEntity();
                var p = _em.GetComponentData<PlayerProgressData>(e);
                p.BaseCurrency += amount;
                _em.SetComponentData(e, p);
            }
            else if (save?.currentRun != null) save.currentRun.baseCurrency += amount;
            GameLogger.Info($"[ResearchService] Refunded {amount} entropy for a retired research in progress.");
        }

        private ResearchSO FindResearch(string id) =>
            _allResearch == null ? null : System.Array.Find(_allResearch, r => r != null && r.id == id);

        private long GetCurrentEntropy() => EntropyWallet.Balance(_progressQuery);
    }
}
