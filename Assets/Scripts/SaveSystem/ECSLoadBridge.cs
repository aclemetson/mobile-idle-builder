using System.Collections;
using System.Collections.Generic;
using Unity.Entities;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Waits for ECS singletons to be available after SubScene load, then applies
    /// SaveManager.Current into ECS. Also provides FlushToSave() which is called by
    /// SaveManager.SaveLocal() to snapshot ECS state back into SaveData before writing disk.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class ECSLoadBridge : SingletonMonoBehaviour<ECSLoadBridge>
    {
        protected override bool PersistAcrossScenes => false;

        public bool IsLoaded { get; private set; }

        /// <summary>
        /// True only once <see cref="ApplyLoadedSave"/> has actually copied the on-disk save into ECS.
        /// Stays false when the load aborts (no ECS world, or the baked SubScene entities never appeared
        /// within the timeout — common right after a code change forces a SubScene re-bake). Callers MUST
        /// gate any FlushToSave on this: flushing baked-default ECS state when the save was never applied
        /// would overwrite the good on-disk save with zeros.
        /// </summary>
        public bool SaveApplied { get; private set; }

        IdleCollectionResult _pendingIdleResult;

        EntityManager _em;
        EntityQuery   _progressQuery;
        EntityQuery   _moneyQuery;     // crew world money (C2b), created on demand
        EntityQuery   _prestigeQuery;
        EntityQuery   _inventoryQuery;
        EntityQuery   _tutorialQuery;

        protected override void Awake()
        {
            base.Awake();
        }

        void OnEnable()  => SceneManager.sceneLoaded += OnSceneLoaded;
        void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;

        // When another singleton's DontDestroyOnLoad drags this component into a new scene,
        // re-run initialization so ApplyLoadedSave() fires against the fresh ECS SubScene.
        void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (Instance != this) return;
            if (scene.name == SceneLoader.LoadingSceneName) return;
            if (!IsLoaded) return; // still initializing from Start()

            IsLoaded = false;
            StopAllCoroutines();
            StartCoroutine(InitializeAsync());
        }

        IEnumerator Start()
        {
            yield return StartCoroutine(InitializeAsync());
        }

        IEnumerator InitializeAsync()
        {
            if (Instance != this) yield break;
            SaveApplied = false; // not applied until ApplyLoadedSave runs below
            GameLogger.Info("[ECSLoadBridge] Initializing — polling for ECS world");

            // Poll for the ECS world — it may not be ready on the first frame on Android.
            const float kWorldTimeout = 5f;
            float worldElapsed = 0f;
            while (World.DefaultGameObjectInjectionWorld == null && worldElapsed < kWorldTimeout)
            {
                worldElapsed += Time.deltaTime;
                yield return null;
            }

            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null)
            {
                GameLogger.Error($"[ECSLoadBridge] No ECS world after {worldElapsed:F1}s — save load skipped.");
                IsLoaded = true;
                yield break;
            }
            GameLogger.Info($"[ECSLoadBridge] World found after {worldElapsed:F1}s — creating queries");

            _em = world.EntityManager;
            _progressQuery  = _em.CreateEntityQuery(ComponentType.ReadWrite<PlayerProgressData>());
            _moneyQuery     = MoneyWallet.CreateQuery(_em);
            _prestigeQuery  = _em.CreateEntityQuery(ComponentType.ReadWrite<PrestigeData>());
            _inventoryQuery = _em.CreateEntityQuery(
                ComponentType.ReadOnly<PlayerInventoryTag>(),
                ComponentType.ReadWrite<InventorySlot>());
            _tutorialQuery = _em.CreateEntityQuery(
                ComponentType.ReadWrite<TutorialStateData>());

            GameLogger.Info("[ECSLoadBridge] Queries created — polling for entities");

            // Poll until SubScene entities are loaded
            const float kTimeout = 10f;
            float elapsed = 0f;
            float logTimer = 0f;
            while (elapsed < kTimeout)
            {
                // Tutorial is included here: if its singleton lags even one frame behind the
                // others, ApplyLoadedSave would skip the tutorial block and the baked step-0
                // default would survive, replaying the intro on every load.
                if (!_progressQuery.IsEmpty && !_prestigeQuery.IsEmpty && !_inventoryQuery.IsEmpty
                    && !_tutorialQuery.IsEmpty)
                    break;
                elapsed  += Time.deltaTime;
                logTimer += Time.deltaTime;
                if (logTimer >= 2f)
                {
                    logTimer = 0f;
                    GameLogger.Info($"[ECSLoadBridge] Waiting for entities ({elapsed:F1}s) — " +
                        $"progress={!_progressQuery.IsEmpty}  prestige={!_prestigeQuery.IsEmpty}  " +
                        $"inventory={!_inventoryQuery.IsEmpty}  tutorial={!_tutorialQuery.IsEmpty}");
                }
                yield return null;
            }

            if (_progressQuery.IsEmpty || _prestigeQuery.IsEmpty || _inventoryQuery.IsEmpty)
            {
                GameLogger.Error($"[ECSLoadBridge] Timeout after {elapsed:F1}s — " +
                    $"progress={!_progressQuery.IsEmpty}  prestige={!_prestigeQuery.IsEmpty}  " +
                    $"inventory={!_inventoryQuery.IsEmpty}  tutorial={!_tutorialQuery.IsEmpty}. " +
                    "Save NOT applied (SaveApplied stays false) — flushes are suppressed so the on-disk " +
                    "save is preserved. If this followed a code change, the SubScene likely needs re-baking.");
                IsLoaded = true;
                yield break;
            }

            GameLogger.Info($"[ECSLoadBridge] All entities found after {elapsed:F1}s — waiting for cloud reconcile");

            // Wait for SaveManager to finish cloud reconciliation so Current is final
            // (local or cloud-replaced) before we copy it into ECS. Without this, ECS could be
            // seeded from the local save while a slower cloud fetch replaces Current afterward,
            // and the next FlushToSave would write the stale ECS state back over the cloud data.
            // Bounded so a slow or offline network never blocks the load indefinitely.
            //
            // The "which save?" choice: when the loading screen can host the prompt, wait for the player's
            // answer with no timeout, so the chosen save is the only one applied (taking the cloud save after
            // a load needs a scene reload, and before 2026-11-21 that reload left this device's buildings in
            // ECS under the cloud grid). Without the loading screen the prompt needs the HUD, which stays
            // hidden until the load finishes: waiting then would deadlock (bar stuck at 99%), so this
            // device's save loads, the prompt opens over the game, and the cloud save reloads the scene
            // (SaveManager.TakeCloudSave, live path).
            const float kCloudTimeout = 5f;
            float cloudElapsed = 0f;
            // A balance data download (new installs, #765) doesn't use up the cloud save's time. It ends by itself
            // after 10 s; the limit here only covers SaveManager going away mid-download.
            const float kPackTimeout = 15f;
            float packElapsed = 0f;
            var sm = SaveManager.Instance;
            // The first-launch sign-in window (SignInChooserPrompt) only ever opens on the loading screen, so it is
            // waited on the same way: a returning player who signs in gets their cloud save, not a reload into it.
            while (sm != null && !sm.CloudReconcileDone && ShouldKeepWaitingForCloud(
                       sm.AwaitingSaveChoice || SignInChooserPrompt.IsOpen,
                       SaveConflictPrompt.LoadingScreenReady || SaveConflictPrompt.IsShownOnLoadingScreen || SignInChooserPrompt.IsOpen,
                       cloudElapsed, kCloudTimeout))
            {
                if (GameDataPackService.IsRunning && packElapsed < kPackTimeout) packElapsed += Time.unscaledDeltaTime;
                else cloudElapsed += Time.unscaledDeltaTime;
                yield return null;
            }
            if (sm != null && sm.AwaitingSaveChoice)
                GameLogger.Info("[ECSLoadBridge] Saves differ — loading this device's save; the player chooses after the load.");
            else if (sm != null && !sm.CloudReconcileDone)
                GameLogger.Warning($"[ECSLoadBridge] Cloud reconcile not done after {cloudElapsed:F1}s — applying current save anyway.");

            // Offline pay and timers below need the right time; asks only if this launch has no server time yet.
            if (ClockGuard.IsSettled) ClockGuard.Check(this, resumed: false);
            yield return ClockGuard.WaitUntilSettled();

            GameDataPackService.LockForRun();   // the balance numbers stay put from here to the next launch
            GameLogger.Info("[ECSLoadBridge] Applying save to ECS");
            try
            {
                ApplyLoadedSave();
                GridSaveService.Instance?.LoadGrid();
                SaveApplied = true; // ECS now mirrors the on-disk save — flushing back is safe
            }
            catch (System.Exception ex)
            {
                // An exception here used to end this coroutine before IsLoaded was set, leaving the loading
                // screen at 99% for good. Finish the load instead; SaveApplied stays false, so no flush can
                // write the half-applied state over the good save on disk, and the next launch retries.
                GameLogger.Error($"[ECSLoadBridge] Applying the save failed: {ex}. SaveApplied stays false; the on-disk save is kept.");
            }
            IsLoaded = true;
            GameLogger.Info($"[ECSLoadBridge] Load finished — IsLoaded=true  SaveApplied={SaveApplied}");

            // Session login tick. This is the only point that is both once-per-session and late
            // enough to count: SaveManager.Current is final (cloud reconcile awaited above). The
            // service holds the event until its server-time period check has run, then replays it, so it
            // counts toward today rather than yesterday. Idempotent: completed achievements are skipped.
            AchievementService.Instance?.NotifyLogin();

            if (_pendingIdleResult != null)
            {
                FindAnyObjectByType<HUDController>()?.ShowIdleReturn(_pendingIdleResult);
                _pendingIdleResult = null;
            }

            // Game-data update notice renders above the idle-return modal (z-index 101 > 100):
            // closing it reveals the welcome-back modal beneath. No-op unless a newer stamp is published.
            FindAnyObjectByType<HUDController>()?.MaybeShowGameUpdateNotice();
        }

        /// <summary>
        /// Whether the load keeps waiting for the cloud reconcile. A pending "which save?" choice that the
        /// loading screen can host is waited on with no timeout; one that needs the HUD is not waited on at
        /// all (the HUD is hidden until the load ends); otherwise the wait is capped at <paramref name="timeout"/>.
        /// </summary>
        internal static bool ShouldKeepWaitingForCloud(bool awaitingChoice, bool loadingScreenHostsChoice,
                                                       float elapsed, float timeout)
        {
            if (awaitingChoice) return loadingScreenHostsChoice;
            return elapsed < timeout;
        }

        // ── Load path ─────────────────────────────────────────────────────

        void ApplyLoadedSave()
        {
            var save = SaveManager.Instance?.Current;
            if (save == null) return;

            // Retired Quantum Domains (2026-11-24): refund their unlocks and stop their idle production, before
            // the idle payout and the currency below read the save.
            long domainsRefund = SiteRetirement.Migrate(save, Resources.Load<SiteDatabaseSO>("SiteDatabase")?.allSites);
            if (domainsRefund > 0)
            {
                save.currentRun.baseCurrency += domainsRefund;
                GameLogger.Info($"[ECSLoadBridge] Quantum Domains retired: refunded {domainsRefund:N0} entropy.");
            }

            // Managers retired (C1): refund every ✦ spent on them by lowering prestigeCurrencySpent, before it is
            // copied into ECS below. The notice is shown by HudChromeSubController.
            ManagerRetirement.Migrate(save);

            // C2a: Metallurgy folded into Engineering; testers' progress in either world resets once (no migration).
            {
                var crewResearch = new HashSet<string>();
                var allResearch  = Resources.Load<ResearchDatabaseSO>("ResearchDatabase")?.allResearch;
                if (allResearch != null)
                    foreach (var r in allResearch)
                        if (r != null && (r.world == WorldGate.Engineering || r.requiredWorld == WorldGate.Engineering))
                            crewResearch.Add(r.id);
                var sites   = Resources.Load<SiteDatabaseSO>("SiteDatabase")?.allSites;
                int foundry = -1;
                if (sites != null)
                    for (int i = 0; i < sites.Length; i++) if (sites[i] != null && sites[i].id == "site_foundry") foundry = i;
                CrewWorldReset.Migrate(save, crewResearch, foundry, sites?.Length ?? 0);
            }

            // C11c: the Component Fabricator split into the Assembly Line, Clean Room and Antimatter Lab. A saved Fabricator becomes an Assembly Line
            // at its cell, or is removed and refunded when that does not fit. Runs before the grid is rebuilt, which would skip the unknown id.
            {
                var all = Resources.Load<BuildingDatabaseSO>("BuildingDatabase")?.allBuildings;
                BuildingSO line = null;
                var footprints = new Dictionary<int, Vector2Int>();
                if (all != null)
                    foreach (var b in all)
                    {
                        if (b == null) continue;
                        footprints[b.buildingId] = b.footprint;
                        if (b.id == "assembly_line") line = b;
                    }
                if (line != null)
                {
                    var recipeIds = new HashSet<int>();
                    if (line.supportedRecipes != null) foreach (var r in line.supportedRecipes) if (r != null) recipeIds.Add(r.recipeId);
                    CrewAssemblyMigration.Migrate(save, line.buildingId, line.footprint,
                                                  id => footprints.TryGetValue(id, out var fp) ? fp : Vector2Int.one, recipeIds);
                }
            }

            // Restore purchased permanent upgrades first — effects depend on this. The multipliers are then
            // recomputed from the levels (the source of truth) rather than trusted from the save: older
            // builds composed the premium speed boost into the saved speed multiplier and could persist it
            // doubled when the boost expired mid-session.
            var upgrades = PersistentUpgradeService.Instance;
            if (upgrades != null)
            {
                upgrades.LoadFromSave(save.permanentUpgrades);
                upgrades.FlushEffectsToSave(save);
            }

            // Restore megastructure progress and push its global bonuses into the ECS singleton now that
            // the player entity exists (the service's own Start may have run before SubScene load).
            if (MegastructureService.Instance != null)
            {
                MegastructureService.Instance.LoadFromSave(save);
                MegastructureService.Instance.ApplyBonusToECS();
            }

            // Prestige multipliers — always safe to apply (defaults match SaveData defaults)
            var prestige = _prestigeQuery.GetSingleton<PrestigeData>();
            prestige.RunCount              = save.prestigeCount;
            prestige.PrestigeCurrency      = save.prestigeCurrency;
            prestige.PrestigeCurrencySpent = save.prestigeCurrencySpent;
            // Pure prestige-shop multipliers, read live by ProductionSystem/CollectorSystem. The premium
            // speed boost is NOT composed in here: it is timed, so it would outlive its expiry in ECS. It
            // stays where it always took effect, the idle snapshot (GridSaveService reads it directly).
            prestige.SpeedMultiplier       = save.prestigeSpeedMultiplier;
            prestige.OutputMultiplier      = save.prestigeOutputMultiplier;
            prestige.CostReduction         = save.prestigeCostReduction;
            _prestigeQuery.SetSingleton(prestige);
            // Per-recipe speed (Ignition Drive on the opening chain), read live by both production systems.
            RecipeSpeedTable.Apply(_em);

            // Tutorial — always restore so baked defaults never clobber saved progress. This is the main
            // (Physics) tutorial's state, so make it the running flow first; LoadGrid then switches to the
            // live world's own tutorial if it has one (TutorialFlows).
            TutorialFlowSO.Activate(null);
            if (!_tutorialQuery.IsEmpty)
            {
                var ts = _tutorialQuery.GetSingleton<TutorialStateData>();
                if (save.tutorial.hasCompletedFirstRun)
                {
                    ts.IsActive         = false;
                    ts.FirstRunComplete = true;
                    GameLogger.Debug("[Save] Tutorial → disabled (hasCompletedFirstRun=true)");
                }
                else
                {
                    ts.IsActive            = save.tutorial.isActive;
                    ts.FirstRunComplete    = false;
                    ts.CurrentStepIndex    = ResumeAtUnboughtAutomation(ResumeAtUnboughtNucleosynthesis(
                        ResolveStepIndex(save.tutorial.currentStepId), save.unlockedResearch), save.unlockedResearch);
                    GameLogger.Debug($"[Save] Tutorial → step {ts.CurrentStepIndex} ('{save.tutorial.currentStepId}')  " +
                              $"active={ts.IsActive}  isNewGame={SaveManager.Instance.IsNewGame}");
                }
                _tutorialQuery.SetSingleton(ts);
            }
            else if (!string.IsNullOrEmpty(save.tutorial.currentStepId))
            {
                // The readiness gate in InitializeAsync should prevent this; if it still
                // happens (e.g. entity-load timeout) the baked step-0 default will stand and
                // the intro replays. Surface it loudly rather than silently regressing.
                GameLogger.Warning($"[Save] Tutorial entity not present at load — saved step " +
                          $"'{save.tutorial.currentStepId}' was NOT applied; baked default stands.");
            }

            ClockGuard.ClampTimers(save, GameClock.UtcNow);

            // Calculate and merge idle earnings before restoring ECS buffers
            var idleResult = OfflineCollectionService.CalculateAndApply(
                save,
                GameBootstrap.Instance?.gameConfig,
                PersistentUpgradeService.Instance);
            if (idleResult != null)
            {
                _pendingIdleResult = idleResult;
                TelemetryService.Instance?.RecordOfflineReturn(idleResult, resumed: false);
                SeasonService.CreditIdle(save, idleResult);   // idle time counts toward the season's "make items" tasks
            }

            // The SubScene baked these two from the config when the game was built; a data pack or override may have
            // changed them since (#765).
            var progress = _progressQuery.GetSingleton<PlayerProgressData>();
            var config   = GameBootstrap.Instance != null ? GameBootstrap.Instance.gameConfig : null;
            if (config != null)
            {
                progress.PrestigeWallValue = config.prestigeBaseValue * config.prestigeWallMultiplier;
                if (SaveManager.Instance.IsNewGame) progress.BaseCurrency = config.startingEntropy;
                _progressQuery.SetSingleton(progress);
            }

            // On fresh install, skip currency + inventory so SubScene baked defaults stand
            if (SaveManager.Instance.IsNewGame) return;

            // Currency
            progress.BaseCurrency      = save.currentRun.baseCurrency;
            progress.TotalEntropySpent      = save.currentRun.totalEntropySpent;
            progress.TotalEntropyDiscounted = BackfillDiscounted(save);
            progress.BaseNetWorth           = save.currentRun.baseNetWorth;
            _progressQuery.SetSingleton(progress);

            // Crew world money (C2b): Live is set by WorldRules.Apply, which runs after this in GridSaveService.LoadGrid.
            EnsureMoneyQuery();
            var money = _moneyQuery.GetSingleton<CrewMoney>();
            MoneyWallet.ApplySave(save.currentRun, ref money);
            _moneyQuery.SetSingleton(money);

            // Inventory
            var invEntity = _inventoryQuery.GetSingletonEntity();
            var buffer    = _em.GetBuffer<InventorySlot>(invEntity, isReadOnly: false);
            buffer.Clear();
            var iKeys  = save.currentRun.inventoryKeys;
            var iVals  = save.currentRun.inventoryValues;
            int iCount = System.Math.Min(iKeys?.Count ?? 0, iVals?.Count ?? 0);
            long retiredEntropy = 0;
            for (int i = 0; i < iCount; i++)
            {
                if (!int.TryParse(iKeys[i], out int itemId)) continue;
                if (iVals[i] <= 0) continue;
                if (RetiredItems.TryGetValue(itemId, out long price))
                {
                    retiredEntropy += SellRetired(price, iVals[i]);
                    continue;
                }
                buffer.Add(new InventorySlot { ItemID = itemId, Quantity = iVals[i] });
            }
            if (retiredEntropy > 0)
            {
                progress = _progressQuery.GetSingleton<PlayerProgressData>();
                progress.BaseCurrency += retiredEntropy;
                _progressQuery.SetSingleton(progress);
                GameLogger.Info($"[ECSLoadBridge] Sold retired items from the inventory for {retiredEntropy} entropy.");
            }
        }

        // The money query is made with the others in InitializeAsync; this covers a bridge wired by hand (tests).
        void EnsureMoneyQuery()
        {
            if (_moneyQuery == default) _moneyQuery = MoneyWallet.CreateQuery(_em);
        }

        // ── Save path ─────────────────────────────────────────────────────

        /// <summary>Called by SaveManager.SaveLocal() before writing to disk.</summary>
        public void FlushToSave()
        {
            if (!IsLoaded) return;
            // Never write ECS state back to the save unless the save was actually applied to ECS.
            // Otherwise a raced/timed-out load (baked defaults) would overwrite the good save with zeros.
            if (!SaveApplied)
            {
                GameLogger.Warning("[ECSLoadBridge] FlushToSave skipped — save was never applied to ECS " +
                    "(load raced/timed out). On-disk save left intact.");
                return;
            }

            var save = SaveManager.Instance?.Current;
            if (save == null) return;

            // Currency
            if (!_progressQuery.IsEmpty)
            {
                var pp = _progressQuery.GetSingleton<PlayerProgressData>();
                save.currentRun.baseCurrency      = pp.BaseCurrency;
                save.currentRun.totalEntropySpent      = pp.TotalEntropySpent;
                save.currentRun.totalEntropyDiscounted = pp.TotalEntropyDiscounted;
                save.currentRun.baseNetWorth           = pp.BaseNetWorth;
                save.lastKnownNetWorth            = pp.NetWorth;
            }
            EnsureMoneyQuery();
            if (!_moneyQuery.IsEmpty) MoneyWallet.WriteSave(_moneyQuery.GetSingleton<CrewMoney>(), save.currentRun);

            // Prestige
            if (!_prestigeQuery.IsEmpty)
            {
                var p = _prestigeQuery.GetSingleton<PrestigeData>();
                save.prestigeCount              = p.RunCount;
                save.prestigeCurrency           = p.PrestigeCurrency;
                save.prestigeCurrencySpent      = p.PrestigeCurrencySpent;
                save.prestigeSpeedMultiplier    = p.SpeedMultiplier;   // pure prestige value (no timed boost)
                save.prestigeOutputMultiplier   = p.OutputMultiplier;
                save.prestigeCostReduction      = p.CostReduction;
            }

            // Inventory
            if (!_inventoryQuery.IsEmpty)
            {
                save.currentRun.inventoryKeys   ??= new List<string>();
                save.currentRun.inventoryValues ??= new List<int>();
                save.currentRun.inventoryKeys.Clear();
                save.currentRun.inventoryValues.Clear();
                var invEntity = _inventoryQuery.GetSingletonEntity();
                var buf = _em.GetBuffer<InventorySlot>(invEntity, isReadOnly: true);
                foreach (var slot in buf)
                {
                    if (slot.Quantity > 0)
                    {
                        save.currentRun.inventoryKeys.Add(slot.ItemID.ToString());
                        save.currentRun.inventoryValues.Add(slot.Quantity);
                    }
                }
            }

            // Tutorial
            if (!_tutorialQuery.IsEmpty)
            {
                var ts   = _tutorialQuery.GetSingleton<TutorialStateData>();
                var flow = TutorialFlowSO.Current;
                // A world's own tutorial (Chemistry) is running: save it to its slot, leave the main one alone.
                if (TutorialFlows.Store(save, ts))
                {
                    save.tutorial.hasCompletedFirstRun = ts.FirstRunComplete || save.tutorial.hasCompletedFirstRun;
                    return;
                }
                save.tutorial.isActive            = ts.IsActive;
                // Never downgrade: PrestigeSystem sets hasCompletedFirstRun on SaveData before
                // ECS TutorialStateData is updated, so preserve any true already on the save.
                save.tutorial.hasCompletedFirstRun = ts.FirstRunComplete || save.tutorial.hasCompletedFirstRun;
                save.tutorial.currentStepId = (flow?.steps != null && ts.CurrentStepIndex < flow.steps.Length)
                    ? flow.steps[ts.CurrentStepIndex].id
                    : save.tutorial.currentStepId;
                GameLogger.Debug($"[Save] Flush tutorial → step {ts.CurrentStepIndex} ('{save.tutorial.currentStepId}')  active={ts.IsActive}");
            }
        }

        // ── Shop ECS write-through ────────────────────────────────────────────

        /// <summary>Adds entropy directly to the ECS singleton (called from PremiumShopService when game scene is live).</summary>
        public void AddEntropy(long amount)
        {
            if (!IsLoaded || _progressQuery.IsEmpty) return;
            var pp = _progressQuery.GetSingleton<PlayerProgressData>();
            pp.BaseCurrency += amount;
            _progressQuery.SetSingleton(pp);
        }

        /// <summary>
        /// Adds crew-world money to the live wallet (held and lifetime, <see cref="MoneyWallet.Earn(EntityQuery, double)"/>): every offline,
        /// Time Warp and other-world payout of the crew world's money (C9). Works whichever world is live; the singleton always exists.
        /// </summary>
        public void AddMoney(double amount, double lifetimeExtra = 0d)
        {
            if (!IsLoaded || !(amount > 0d)) return;
            EnsureMoneyQuery();
            MoneyWallet.Earn(_moneyQuery, amount);
            MoneyWallet.CreditLifetime(_moneyQuery, lifetimeExtra);   // C10b: offline lifetime money counts gross
        }

        /// <summary>Live net worth from the ECS singleton; null before the world is loaded.</summary>
        public double? LiveNetWorth =>
            IsLoaded && !_progressQuery.IsEmpty ? _progressQuery.GetSingleton<PlayerProgressData>().NetWorth : null;

        /// <summary>The crew world's lifetime money this run (the money net worth counts); null before the world is loaded.</summary>
        public double? LiveLifetimeMoney
        {
            get
            {
                if (!IsLoaded) return null;
                EnsureMoneyQuery();
                return _moneyQuery.IsEmpty ? (double?)null : _moneyQuery.GetSingleton<CrewMoney>().Lifetime;
            }
        }

        /// <summary>Value of the items waiting inside buildings (inputs, staging, outputs); null before the world is loaded.</summary>
        public double? LiveStoredItemValue =>
            IsLoaded && !_progressQuery.IsEmpty ? _progressQuery.GetSingleton<PlayerProgressData>().StoredItemValue : null;

        /// <summary>Adds prestige currency directly to the ECS singleton (called from PremiumShopService when game scene is live).</summary>
        public void AddPrestigeCurrency(long amount)
        {
            if (!IsLoaded || _prestigeQuery.IsEmpty) return;
            var p = _prestigeQuery.GetSingleton<PrestigeData>();
            p.PrestigeCurrency += amount;
            _prestigeQuery.SetSingleton(p);
        }

        /// <summary>
        /// Merges items into the live ECS inventory buffer (Time Warp instant collection).
        /// No-op when ECS is not loaded; callers fall back to writing SaveData in that case.
        /// </summary>
        public void AddInventoryItems(System.Collections.Generic.IReadOnlyDictionary<int, int> items)
        {
            if (items == null || items.Count == 0) return;
            if (!IsLoaded || _inventoryQuery.IsEmpty) return;
            var buffer = _em.GetBuffer<InventorySlot>(_inventoryQuery.GetSingletonEntity());
            foreach (var kvp in items)
                if (kvp.Value > 0)
                    SlotBufferUtils.AddToInventory(ref buffer, kvp.Key, kvp.Value);
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        /// <summary>
        /// Removed item id -> the entropy each one sold for when it was removed. A save holding one in its
        /// inventory gets that entropy on load instead of an item nothing can show or use.
        /// </summary>
        internal static readonly System.Collections.Generic.Dictionary<int, long> RetiredItems = new()
        {
            // 2026-11-19: Tritium and Carbon-14 had no use but selling; the Isotopic Manipulator now
            // only does Uranium-235 and the decay chain (elements-and-isotopes.md, "Isotope trim").
            { 15, 653 },  // tritium
            { 16, 808 },  // carbon_14
            // 2026-11-23 Item Timeline phase 2: Chemistry is life chemistry; industrial products leave it.
            { 162, 21000 },   // octane
            { 164, 651000 },  // polymer_precursor
            { 157, 624000 },  // catalyst
            { 158, 7000 },    // chlorine_gas
            { 159, 2280 },    // sodium_hydroxide
            { 155, 6300 },    // table_salt
            // Phase 3: Biology runs on the life chemicals; UF6 left with the old Superconductor recipe.
            { 152, 3360 },    // amino_acid
            { 151, 109000 },  // fatty_acid
            { 153, 31800 },   // nucleotide
            { 38, 20000 },    // uranium_hexafluoride
            // 2026-12-03 (c4): Biology climbs through animals instead.
            { 177, 354000000 },   // population
        };

        /// <summary>
        /// The saved discount total, raised so net worth counts the save's research and buildings at
        /// list price (NetWorthBackfill). Saves from before 0.6.14 never recorded their discounts.
        /// </summary>
        private static long BackfillDiscounted(SaveData save)
        {
            long saved = save.currentRun.totalEntropyDiscounted;
            try
            {
                ResearchService.MigrateMergedResearch(save); // idempotent; merged ids price as the node they became
                var research  = Resources.Load<ResearchDatabaseSO>("ResearchDatabase")?.allResearch;
                var buildings = Resources.Load<BuildingDatabaseSO>("BuildingDatabase")?.allBuildings;
                var researchById = new Dictionary<string, ResearchSO>();
                if (research != null)
                    foreach (var r in research) if (r != null && !string.IsNullOrEmpty(r.id)) researchById[r.id] = r;
                var buildingById = new Dictionary<int, BuildingSO>();
                if (buildings != null)
                    foreach (var b in buildings) if (b != null) buildingById[b.buildingId] = b;

                long list = NetWorthBackfill.ListValue(save.unlockedResearch, save.currentRun,
                    id => researchById.TryGetValue(id, out var r) ? r : null,
                    id => buildingById.TryGetValue(id, out var b) ? b : null);
                long result = NetWorthBackfill.Discounted(list, save.currentRun.totalEntropySpent, saved);
                if (result != saved)
                    GameLogger.Info($"[ECSLoadBridge] Net worth backfill: list value {list:N0}, spent " +
                                    $"{save.currentRun.totalEntropySpent:N0}, discounted {saved:N0} -> {result:N0}");
                return result;
            }
            catch (System.Exception ex)
            {
                GameLogger.Warning($"[ECSLoadBridge] Net worth backfill skipped: {ex.Message}");
                return saved;
            }
        }

        /// <summary>Entropy for <paramref name="quantity"/> retired items at <paramref name="price"/>; saturates instead of overflowing.</summary>
        internal static long SellRetired(long price, int quantity)
        {
            if (price <= 0 || quantity <= 0) return 0;
            return price > long.MaxValue / quantity ? long.MaxValue : price * quantity;
        }

        /// <summary>Removed tutorial step id -> the step a save on it resumes at.</summary>
        internal static readonly System.Collections.Generic.Dictionary<string, string> RetiredSteps = new()
        {
            // The 1,000 entropy Atom Generator speed upgrade stalled the early game.
            { "intro_building_upgrades",      "buy_atomic_assembly" },
            { "upgrade_atom_generator_speed", "buy_atomic_assembly" },
            { "upgrade_context",              "buy_atomic_assembly" },
            // Nucleosynthesis now comes before the neutron line, so neutrons never detour to the Demon.
            { "route_neutrons_to_demon",      "route_neutrons_to_atom_gen" },
            { "reroute_neutrons_to_atom_gen", "route_neutrons_to_atom_gen" },
            // Deuterium now feeds the first reactor; Helium goes reactor to reactor later.
            { "route_helium_to_reactor",      "route_deuterium_to_reactor" },
            // #275: the tutorial now ends at the first Carbon from fusion. Heavy elements, isotopes and
            // radioactive isotopes came between Helium and Fusion, so those saves resume at Fusion.
            { "buy_heavy_elements",            "intro_nuclear_reactors" },
            { "heavy_elements_unlocked",       "intro_nuclear_reactors" },
            { "craft_first_uranium",           "intro_nuclear_reactors" },
            { "uranium_crafted",               "intro_nuclear_reactors" },
            { "buy_isotope_engineering",       "intro_nuclear_reactors" },
            { "isotopes_unlocked",             "intro_nuclear_reactors" },
            { "place_isotopic_manipulator",    "intro_nuclear_reactors" },
            { "craft_first_isotope",           "intro_nuclear_reactors" },
            { "isotope_crafted",               "intro_nuclear_reactors" },
            { "buy_radioactive_isotopes",      "intro_nuclear_reactors" },
            { "radioactive_isotopes_unlocked", "intro_nuclear_reactors" },
            { "place_radioactive_containment", "intro_nuclear_reactors" },
            { "craft_uranium_235",             "intro_nuclear_reactors" },
            { "uranium_235_crafted",           "intro_nuclear_reactors" },
            { "collect_alpha_particle",        "intro_nuclear_reactors" },
            { "particles_loop_complete",       "intro_nuclear_reactors" },
            // Fission came after Fusion; those players have built a reactor, so they get the last line.
            { "buy_fissile_extraction",        "tutorial_complete" },
            { "buy_fission_i",                 "tutorial_complete" },
            { "place_fission_reactor",         "tutorial_complete" },
            { "reactors_complete",             "tutorial_complete" },
            // g10 fast start (2026-12-22): Automation I and the first Harvester come right after the first
            // Demon sale. The quark, nucleon and hydrogen hand-crafting and Demon trips are gone; those saves
            // never bought Automation I, so they resume at the Research step (ResumeAtUnboughtAutomation).
            { "explain_quark_field",             "open_research_drawer" },
            { "collect_quarks",                  "open_research_drawer" },
            { "direct_to_maxwells_demon_quarks", "open_research_drawer" },
            { "sell_quarks_in_demon",            "open_research_drawer" },
            { "close_demon_panel_quarks",        "open_research_drawer" },
            { "recombination_unlocked",          "open_research_drawer" },
            { "craft_two_neutrons",              "open_research_drawer" },
            { "direct_to_demon_for_nucleons",    "open_research_drawer" },
            { "sell_protons_and_neutrons",       "open_research_drawer" },
            { "close_demon_after_nucleons",      "open_research_drawer" },
            { "gather_for_hydrogen",             "open_research_drawer" },
            { "craft_protons_for_hydrogen",      "open_research_drawer" },
            { "craft_hydrogen",                  "open_research_drawer" },
            { "hydrogen_crafted",                "open_research_drawer" },
            { "direct_to_demon_for_hydrogen",    "open_research_drawer" },
            { "sell_hydrogen_in_demon",          "open_research_drawer" },
            { "close_demon_after_hydrogen",      "open_research_drawer" },
            { "intro_automation_i",              "buy_automation_i" },
            // g10 first-session cuts (2026-12-23): read-only steps merged into their neighbours.
            { "intro_sfc",                       "place_sfc" },
            { "intro_atom_gen",                  "place_atom_generator" },
            { "post_tutorial_intro",             "buy_atomic_assembly" },
            // g10 playtest (2026-12-28): power comes on by itself, so the step had nothing to do.
            { "link_generator",                  "route_quarks_to_sfc" },
        };

        /// <summary>
        /// g10 fast start: Automation I moved from after the hand-crafting chain to right after the first Demon
        /// sale. A save made on a kept step of that chain (Recombination I, the quark and proton steps) under the
        /// old order now sits past the purchase without having made it, so it goes back to the Research step.
        /// Steps it already did advance on their own (they read live state, and Recombination I's step skips the
        /// proton lesson once Hydrogen Synthesis is owned).
        /// </summary>
        internal static int ResumeAtUnboughtAutomation(int stepIndex, ICollection<string> unlockedResearch)
        {
            if (unlockedResearch != null && unlockedResearch.Contains("automation_i")) return stepIndex;

            var steps = TutorialFlowSO.Current?.steps;
            if (steps == null) return stepIndex;
            int purchase = System.Array.FindIndex(steps, s => s.id == "buy_automation_i");
            int research = System.Array.FindIndex(steps, s => s.id == "open_research_drawer");
            if (purchase < 0) return stepIndex;
            return stepIndex > purchase ? (research >= 0 ? research : purchase) : stepIndex;
        }

        /// <summary>
        /// Nucleosynthesis moved ahead of the neutron line. A save made on one of those steps under the old
        /// order sits past the purchase without having made it, and could never craft Helium, so it goes back
        /// to the purchase. The steps it already did advance on their own, since they read live game state.
        /// </summary>
        internal static int ResumeAtUnboughtNucleosynthesis(int stepIndex, ICollection<string> unlockedResearch)
        {
            if (unlockedResearch != null && unlockedResearch.Contains("atomic_assembly")) return stepIndex;

            var steps = TutorialFlowSO.Current?.steps;
            if (steps == null) return stepIndex;
            int purchase = System.Array.FindIndex(steps, s => s.id == "buy_atomic_assembly");
            return purchase >= 0 && stepIndex > purchase ? purchase : stepIndex;
        }

        internal static int ResolveStepIndex(string stepId)
        {
            // Empty id is a legitimate fresh-game value — resolve to step 0 silently.
            if (string.IsNullOrEmpty(stepId)) return 0;

            var flow = TutorialFlowSO.Current;
            if (flow?.steps == null)
            {
                GameLogger.Warning($"[Save] Cannot resolve tutorial step '{stepId}' — " +
                          $"TutorialFlowSO.Current is null; defaulting to step 0.");
                return 0;
            }
            for (int i = 0; i < flow.steps.Length; i++)
                if (flow.steps[i].id == stepId) return i;

            // A save sitting on a step that was later removed resumes at the step that replaced it,
            // instead of restarting the tutorial from step 0.
            if (RetiredSteps.TryGetValue(stepId, out var successor))
                for (int i = 0; i < flow.steps.Length; i++)
                    if (flow.steps[i].id == successor) return i;

            GameLogger.Warning($"[Save] Saved tutorial step '{stepId}' not found in flow " +
                      $"({flow.steps.Length} steps) — defaulting to step 0 (id drift?).");
            return 0;
        }
    }
}
