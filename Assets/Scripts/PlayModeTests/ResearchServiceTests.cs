using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder.PlayModeTests
{
    /// <summary>
    /// EditMode tests for ResearchService (unlock state, purchase affordability, event firing).
    ///
    /// ResearchService.Awake() loads ResearchDatabaseSO from Resources — returns null in tests,
    /// so _allResearch becomes Array.Empty. We pass ResearchSO instances directly to
    /// CanPurchase / Purchase so no database asset is required.
    ///
    /// Depends on SaveManager (Purchase → SaveManager.Instance.SaveLocal) and on
    /// World.DefaultGameObjectInjectionWorld being set before the service's Start() fires.
    /// Start() is invoked explicitly via reflection since EditMode does not call it automatically.
    /// </summary>
    [TestFixture]
    public class ResearchServiceTests
    {
        string _savePath;
        string _saveBackup;

        GameObject _saveManagerGO;
        GameObject _serviceGO;

        TutorialFlowSO _tutorialFlow;

        World         _testWorld;
        EntityManager _em;
        Entity        _playerEntity;

        ResearchSO _resA; // no prerequisites, costBaseCurrency=100
        ResearchSO _resB; // requires _resA, costBaseCurrency=200
        ResearchSO _resTimed; // no prerequisites, costBaseCurrency=100, durationSeconds=60
        ResearchSO _resTimed2; // no prerequisites, costBaseCurrency=100, durationSeconds=3600

        [SetUp]
        public void SetUp()
        {
            _savePath   = Path.Combine(LocalSaveService.SaveDirectory, "save.json");
            _saveBackup = File.Exists(_savePath) ? File.ReadAllText(_savePath) : null;
            new LocalSaveService().Delete(); // save.json + .bak + .tmp: Load() falls back to the others (#280)

            _testWorld    = new World("ResearchServiceTestWorld");
            _em           = _testWorld.EntityManager;
            _playerEntity = _em.CreateEntity();
            _em.AddComponentData(_playerEntity, new PlayerProgressData { BaseCurrency = 1000L });

            World.DefaultGameObjectInjectionWorld = _testWorld;

            _resA = ScriptableObject.CreateInstance<ResearchSO>();
            _resA.id               = "test_res_a";
            _resA.displayName      = "Test A";
            _resA.costBaseCurrency = 100;
            _resA.prerequisites    = null;

            _resB = ScriptableObject.CreateInstance<ResearchSO>();
            _resB.id               = "test_res_b";
            _resB.displayName      = "Test B";
            _resB.costBaseCurrency = 200;
            _resB.prerequisites    = new[] { _resA };

            _resTimed = ScriptableObject.CreateInstance<ResearchSO>();
            _resTimed.id               = "test_res_timed";
            _resTimed.displayName      = "Test Timed";
            _resTimed.costBaseCurrency = 100;
            _resTimed.prerequisites    = null;
            _resTimed.durationSeconds  = 60;

            _resTimed2 = ScriptableObject.CreateInstance<ResearchSO>();
            _resTimed2.id               = "test_res_timed2";
            _resTimed2.displayName      = "Test Timed 2";
            _resTimed2.costBaseCurrency = 100;
            _resTimed2.prerequisites    = null;
            _resTimed2.durationSeconds  = 3600;
        }

        [TearDown]
        public void TearDown()
        {
            if (_serviceGO    != null) { Object.DestroyImmediate(_serviceGO);    _serviceGO    = null; }
            if (_saveManagerGO != null) { Object.DestroyImmediate(_saveManagerGO); _saveManagerGO = null; }
            // Destroying clears TutorialFlowSO.Current via OnDisable (set in CreateInstance's OnEnable).
            if (_tutorialFlow != null) { Object.DestroyImmediate(_tutorialFlow); _tutorialFlow = null; }

            if (_testWorld.IsCreated) _testWorld.Dispose();
            World.DefaultGameObjectInjectionWorld = null;

            new LocalSaveService().Delete(); // save.json + .bak + .tmp: Load() falls back to the others (#280)
            if (_saveBackup != null) File.WriteAllText(_savePath, _saveBackup);

            if (_resA != null) { Object.DestroyImmediate(_resA); _resA = null; }
            if (_resB != null) { Object.DestroyImmediate(_resB); _resB = null; }
            if (_resTimed  != null) { Object.DestroyImmediate(_resTimed);  _resTimed  = null; }
            if (_resTimed2 != null) { Object.DestroyImmediate(_resTimed2); _resTimed2 = null; }
        }

        void SpawnServices()
        {
            _saveManagerGO = new GameObject("SaveManager");
            { var sm = _saveManagerGO.AddComponent<SaveManager>(); RunAwake(sm); }

            _serviceGO = new GameObject("ResearchService");
            var svc = _serviceGO.AddComponent<ResearchService>();
            RunAwake(svc);
            RunStart(svc); // Start() → ECS setup + load unlockedIds from SaveManager
        }

        // ── Items from another world (woven worlds, #973) ──

        [Test]
        public void WorldDeliveryMissing_ResearchCannotStart_AndTheTextNamesBothPacks()
        {
            var iron = ScriptableObject.CreateInstance<ItemSO>();
            iron.id = "test_iron"; iron.itemId = 9101; iron.displayName = "Test Iron";
            var ore = ScriptableObject.CreateInstance<ItemSO>();
            ore.id = "test_ore"; ore.itemId = 9102; ore.displayName = "Test Ore";
            try
            {
                _resA.deliveries      = new[] { new RecipeIngredient { item = ore,  quantity = 3 } };
                _resA.worldDeliveries = new[] { new RecipeIngredient { item = iron, quantity = 10 } };
                ResearchDeliveries.All = new[] { _resA };
                SpawnServices();
                var svc  = ResearchService.Instance;
                var save = SaveManager.Instance.Current;

                string text = svc.DeliveryText(_resA);
                Assert.Less(text.IndexOf("Test Iron 0/10"), text.IndexOf("Test Ore"), "the other world's items come first");
                StringAssert.Contains("Test Iron 0/10", text);

                // Only the lab's own pack: the world items alone must still hold it.
                save.researchDeliveryKeys.Add("test_res_a|9102");
                save.researchDeliveryValues.Add(3);
                Assert.IsTrue(ResearchDeliveries.IsDone(save, _resA));
                Assert.IsFalse(svc.DeliveriesMet(_resA));
                Assert.IsFalse(svc.CanPurchase(_resA));
                svc.Purchase(_resA);
                Assert.IsFalse(svc.IsUnlocked("test_res_a"));
                StringAssert.DoesNotContain("Test Ore", svc.DeliveryText(_resA));

                ResearchDeliveries.Complete(save, _resA);
                Assert.IsTrue(svc.CanPurchase(_resA));
                Assert.IsNull(svc.DeliveryText(_resA));
            }
            finally
            {
                ResearchDeliveries.All = null;
                Object.DestroyImmediate(iron);
                Object.DestroyImmediate(ore);
            }
        }

        // ── Save replaced before the load (startup "which save?" took the cloud save) ──

        [Test]
        public void CurrentReplaced_ReloadsResearch_FromTheChosenSave()
        {
            // 2026-11-27: the loading screen asked "which save?" after ResearchService.Start had read this
            // device's save; the cloud run then showed the local run's research and got none of its effects.
            _saveManagerGO = new GameObject("SaveManager");
            { var sm = _saveManagerGO.AddComponent<SaveManager>(); RunAwake(sm); }
            SaveManager.Instance.Current.unlockedResearch.Add("test_res_a");   // this device's save
            _serviceGO = new GameObject("ResearchService");
            var svc = _serviceGO.AddComponent<ResearchService>();
            RunAwake(svc);
            RunStart(svc);
            Assert.IsTrue(ResearchService.Instance.IsUnlocked("test_res_a"));

            var cloud = new SaveData { playerId = SaveManager.Instance.Current.playerId };
            cloud.unlockedResearch.Add("test_res_b");
            SaveManager.Instance.DevReplaceCurrent(cloud);

            Assert.IsFalse(ResearchService.Instance.IsUnlocked("test_res_a"), "the replaced save's research is gone");
            Assert.IsTrue(ResearchService.Instance.IsUnlocked("test_res_b"), "the chosen save's research is loaded");
        }

        [Test]
        public void CurrentReplaced_DropsTheReplacedSavesResearchTimer()
        {
            var real = Resources.Load<ResearchDatabaseSO>("ResearchDatabase")?.allResearch;
            Assume.That(real != null && System.Array.Exists(real, r => r != null && r.id == "recombination_i"),
                        "needs the imported ResearchDatabase");

            _saveManagerGO = new GameObject("SaveManager");
            { var sm = _saveManagerGO.AddComponent<SaveManager>(); RunAwake(sm); }
            SaveManager.Instance.Current.activeResearchId = "recombination_i";
            SaveManager.Instance.Current.activeResearchCompleteUtc =
                System.DateTime.UtcNow.AddHours(1).ToString("o", System.Globalization.CultureInfo.InvariantCulture);
            _serviceGO = new GameObject("ResearchService");
            var svc = _serviceGO.AddComponent<ResearchService>();
            RunAwake(svc);
            RunStart(svc);
            Assert.IsTrue(ResearchService.Instance.HasActiveResearch);

            SaveManager.Instance.DevReplaceCurrent(new SaveData { playerId = SaveManager.Instance.Current.playerId });
            Assert.IsFalse(ResearchService.Instance.HasActiveResearch,
                "the other save's timer must not finish into the chosen save");
        }

        [Test]
        public void CurrentReplaced_StopsAfterTheServiceIsDestroyed()
        {
            SpawnServices();
            Object.DestroyImmediate(_serviceGO); _serviceGO = null;
            // The destroyed service's handler lets go instead of reloading into a dead object (an Error log
            // here, from the handler throwing, fails the test).
            Assert.DoesNotThrow(() => SaveManager.Instance.DevReplaceCurrent(new SaveData()));
        }

        // ── IsUnlocked ───────────────────────────────────────────────────────

        [Test]
        public void IsUnlocked_FalseByDefault()
        {
            SpawnServices();
            Assert.IsFalse(ResearchService.Instance.IsUnlocked("test_res_a"),
                "No research is unlocked by default");
        }

        // ── CanPurchase ──────────────────────────────────────────────────────

        [Test]
        public void CanPurchase_FalseWhenAlreadyUnlocked()
        {
            _saveManagerGO = new GameObject("SaveManager");
            { var sm = _saveManagerGO.AddComponent<SaveManager>(); RunAwake(sm); }

            // Inject the id into save data before ResearchService.Start() reads it
            SaveManager.Instance.Current.unlockedResearch.Add("test_res_a");

            _serviceGO = new GameObject("ResearchService");
            var svc = _serviceGO.AddComponent<ResearchService>();
            RunAwake(svc);
            RunStart(svc);

            Assert.IsFalse(ResearchService.Instance.CanPurchase(_resA),
                "Already-unlocked research must not be purchasable");
        }

        [Test]
        public void CanPurchase_FalseWhenPrerequisiteNotMet()
        {
            SpawnServices();
            Assert.IsFalse(ResearchService.Instance.CanPurchase(_resB),
                "Research with an unmet prerequisite must not be purchasable");
        }

        [Test]
        public void CanPurchase_TrueWhenPrerequisitesMet_AndEnoughCurrency()
        {
            SpawnServices();
            // resA: no prerequisites, player BaseCurrency=1000, cost=100
            Assert.IsTrue(ResearchService.Instance.CanPurchase(_resA),
                "Research with met prerequisites and sufficient entropy must be purchasable");
        }

        // ── Purchase ─────────────────────────────────────────────────────────

        [Test]
        public void Purchase_AddsToIsUnlocked()
        {
            SpawnServices();
            ResearchService.Instance.Purchase(_resA);
            Assert.IsTrue(ResearchService.Instance.IsUnlocked(_resA.id),
                "Research must be marked unlocked after Purchase");
        }

        [Test]
        public void Purchase_FiresOnResearchUnlocked()
        {
            SpawnServices();

            ResearchSO fired = null;
            ResearchService.Instance.OnResearchUnlocked += r => fired = r;
            ResearchService.Instance.Purchase(_resA);

            Assert.AreEqual(_resA, fired, "OnResearchUnlocked must fire with the purchased ResearchSO");
        }

        [Test]
        public void Purchase_DeductsCostFromBaseCurrency()
        {
            SpawnServices();
            ResearchService.Instance.Purchase(_resA); // costBaseCurrency=100

            var progress = _em.GetComponentData<PlayerProgressData>(_playerEntity);
            Assert.AreEqual(900L, progress.BaseCurrency,
                "Purchase must deduct costBaseCurrency from PlayerProgressData.BaseCurrency");
        }

        // ── Tutorial research-gate integration ───────────────────────────────

        [Test]
        public void ResearchGatedTutorialStep_AdvancesFromLiveServiceWhenSaveLayerOutOfSync()
        {
            // Reproduces the tutorial-stall bug: the research-panel "purchased" checkmark and
            // the research-gated tutorial step must read the SAME authoritative source — the
            // live ResearchService unlock set — not the persisted save list, which can be
            // absent or lagging (e.g. SaveManager not yet present / save not flushed). Here we
            // purchase, then deliberately clear the save layer's list to simulate that skew:
            // the gated step must still advance because the service reports the research unlocked.
            SpawnServices();

            // Tutorial ECS scaffolding on the existing player entity (already has PlayerProgressData).
            _em.AddComponent<TutorialStateData>(_playerEntity);
            _em.AddComponent<PlayerInventoryTag>(_playerEntity);
            _em.AddBuffer<InventorySlot>(_playerEntity);
            _em.SetComponentData(_playerEntity,
                new TutorialStateData { CurrentStepIndex = 0, IsActive = true });

            // CreateInstance fires OnEnable → sets TutorialFlowSO.Current.
            _tutorialFlow = ScriptableObject.CreateInstance<TutorialFlowSO>();
            _tutorialFlow.steps = new[]
            {
                new TutorialStepDef
                {
                    id = "buy_research",
                    advanceCondition = new TutorialConditionDef
                        { type = ConditionType.ResearchUnlocked, researchId = _resA.id },
                    onEnter = new TutorialOnEnter()
                },
                new TutorialStepDef
                {
                    id = "after_research",
                    advanceCondition = new TutorialConditionDef
                        { type = ConditionType.UiEvent, uiEventId = "noop" },
                    onEnter = new TutorialOnEnter()
                }
            };

            var simGroup = _testWorld.CreateSystemManaged<SimulationSystemGroup>();
            // TutorialSystem orders itself after ProductionSystem; without it in the group Entities logs
            // "Ignoring invalid [UpdateAfter]". It needs buildings to run, so it does nothing here.
            simGroup.AddSystemToUpdateList(_testWorld.CreateSystem<ProductionSystem>());
            simGroup.AddSystemToUpdateList(_testWorld.CreateSystem<TutorialSystem>());
            simGroup.SortSystems();

            simGroup.Update();
            Assert.AreEqual(0, _em.GetComponentData<TutorialStateData>(_playerEntity).CurrentStepIndex,
                "Must stay on the research-gated step until the research is purchased");

            ResearchService.Instance.Purchase(_resA);            // mirrors the HUD Unlock button
            SaveManager.Instance.Current.unlockedResearch.Clear(); // save layer out of sync with the live service

            simGroup.Update();
            Assert.AreEqual(1, _em.GetComponentData<TutorialStateData>(_playerEntity).CurrentStepIndex,
                "Must advance from the live ResearchService unlock state, even if the save list is out of sync");
        }

        // ── Research timer ────────────────────────────────────────────────────

        // Runs body with a PersistentUpgradeService holding the given "id:level" upgrades.
        void WithUpgrades(System.Action body, params string[] levels)
        {
            var upgradesGO = new GameObject("PersistentUpgradeService");
            try
            {
                var upgrades = upgradesGO.AddComponent<PersistentUpgradeService>();
                RunAwake(upgrades);
                upgrades.LoadFromSave(new List<string>(levels));
                body();
            }
            finally
            {
                // Awake ran by reflection, so Unity won't call OnDestroy: clear the singleton by hand or the
                // destroyed service keeps answering Instance for the next tests.
                var svc = upgradesGO.GetComponent<PersistentUpgradeService>();
                typeof(SingletonMonoBehaviour<PersistentUpgradeService>)
                    .GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.Invoke(svc, null);
                Object.DestroyImmediate(upgradesGO);
            }
        }

        [Test]
        public void FreeResearch_TheTimerRuns_UntilThePlayerChoosesToFinishItFree()
        {
            WithUpgrades(() =>
            {
                SpawnServices();
                Assert.AreEqual(1, ResearchService.Instance.FreeResearchLeft);

                ResearchService.Instance.Purchase(_resTimed);   // 60 s timer
                Assert.IsTrue(ResearchService.Instance.IsActive(_resTimed.id), "starting never spends a free one (#641)");
                Assert.AreEqual(1, ResearchService.Instance.FreeResearchLeft);

                Assert.IsTrue(ResearchService.Instance.FinishFree(_resTimed.id));
                Assert.IsTrue(ResearchService.Instance.IsUnlocked(_resTimed.id), "the chosen research finishes at once");
                Assert.IsFalse(ResearchService.Instance.HasActiveResearch);
                Assert.AreEqual(900L, _em.GetComponentData<PlayerProgressData>(_playerEntity).BaseCurrency,
                    "the entropy is still paid");
                Assert.AreEqual(1, SaveManager.Instance.Current.currentRun.freeResearchUsed);
                Assert.AreEqual(0, ResearchService.Instance.FreeResearchLeft);

                ResearchService.Instance.Purchase(_resTimed2);
                Assert.IsFalse(ResearchService.Instance.FinishFree(_resTimed2.id), "none left this run");
                Assert.IsTrue(ResearchService.Instance.IsActive(_resTimed2.id));
            }, "free_research:1");
        }

        [Test]
        public void FinishFree_FailsForResearchThatIsNotRunning()
        {
            WithUpgrades(() =>
            {
                SpawnServices();
                Assert.IsFalse(ResearchService.Instance.FinishFree(_resTimed.id));
                Assert.AreEqual(0, SaveManager.Instance.Current.currentRun.freeResearchUsed);
            }, "free_research:2");
        }

        [Test]
        public void ParallelLabs_RunsOneMoreResearchPerLevel_AndSavesEveryLab()
        {
            WithUpgrades(() =>
            {
                SpawnServices();
                Assert.AreEqual(2, ResearchService.Instance.LabCount);

                ResearchService.Instance.Purchase(_resTimed2);  // 1 h, lab 1
                ResearchService.Instance.Purchase(_resTimed);   // 60 s, lab 2
                Assert.IsTrue(ResearchService.Instance.IsActive(_resTimed2.id));
                Assert.IsTrue(ResearchService.Instance.IsActive(_resTimed.id), "the second lab runs a second research");
                Assert.IsTrue(ResearchService.Instance.LabsFull);
                Assert.AreEqual(_resTimed.id, ResearchService.Instance.ActiveResearchId, "the strip shows the first to finish");
                Assert.IsFalse(ResearchService.Instance.CanPurchase(_resTimed), "a running research can't start again");

                var save = SaveManager.Instance.Current;
                Assert.AreEqual(_resTimed2.id, save.activeResearchId, "lab 1 keeps the pre-#641 fields");
                Assert.AreEqual(1, save.currentRun.moreActiveResearch.Count);
                Assert.AreEqual(_resTimed.id, save.currentRun.moreActiveResearch[0].id);

                Assert.IsTrue(ResearchService.Instance.SkipCost(_resTimed2.id) > ResearchService.Instance.SkipCost(_resTimed.id));
                save.paidCurrency = 1000;
                Assert.IsTrue(ResearchService.Instance.Skip(_resTimed2.id), "skip picks the research, not just the first");
                Assert.IsTrue(ResearchService.Instance.IsUnlocked(_resTimed2.id));
                Assert.IsTrue(ResearchService.Instance.IsActive(_resTimed.id));
                Assert.AreEqual(_resTimed.id, save.activeResearchId, "the other research moves to lab 1");
                Assert.AreEqual(0, save.currentRun.moreActiveResearch.Count);
            }, "parallel_labs:1");
        }

        [Test]
        public void ParallelLabs_RestoresEveryRunningResearchFromTheSave()
        {
            var real = Resources.Load<ResearchDatabaseSO>("ResearchDatabase")?.allResearch;
            if (real == null || real.Length < 2) Assert.Ignore("needs the ResearchDatabase asset");
            _saveManagerGO = new GameObject("SaveManager");
            { var sm = _saveManagerGO.AddComponent<SaveManager>(); RunAwake(sm); }
            var save = SaveManager.Instance.Current;
            string later = System.DateTime.UtcNow.AddHours(1).ToString("O");
            ActiveResearchSlots.Write(save, new List<ActiveResearchEntry>
            {
                new ActiveResearchEntry { id = real[0].id, completeUtc = later },
                new ActiveResearchEntry { id = real[1].id, completeUtc = System.DateTime.UtcNow.AddSeconds(-5).ToString("O") },
            });
            _serviceGO = new GameObject("ResearchService");
            var svc = _serviceGO.AddComponent<ResearchService>();
            RunAwake(svc);
            RunStart(svc);

            Assert.IsTrue(ResearchService.Instance.IsActive(real[0].id), "lab 1 still running");
            Assert.IsTrue(ResearchService.Instance.IsUnlocked(real[1].id), "lab 2 finished while the app was closed");
            Assert.AreEqual(real[0].id, save.activeResearchId);
            Assert.AreEqual(0, save.currentRun.moreActiveResearch.Count);
        }

        [Test]
        public void StartTimedResearch_DoesNotUnlockImmediately_AndSetsActiveTimer()
        {
            SpawnServices();
            ResearchService.Instance.Purchase(_resTimed); // durationSeconds=60

            Assert.IsFalse(ResearchService.Instance.IsUnlocked(_resTimed.id),
                "Timed research must not unlock immediately on start");
            Assert.IsTrue(ResearchService.Instance.HasActiveResearch,
                "A timer must be running after starting timed research");
            Assert.AreEqual(_resTimed.id, ResearchService.Instance.ActiveResearchId);
            Assert.AreEqual(_resTimed.id, SaveManager.Instance.Current.activeResearchId,
                "Active research id must be persisted");
            Assert.IsFalse(string.IsNullOrEmpty(SaveManager.Instance.Current.activeResearchCompleteUtc),
                "Completion time must be persisted");

            var progress = _em.GetComponentData<PlayerProgressData>(_playerEntity);
            Assert.AreEqual(900L, progress.BaseCurrency,
                "Entropy must be paid up front when the timer starts");
        }

        [Test]
        public void ZeroDurationResearch_UnlocksInstantly_NoActiveTimer()
        {
            SpawnServices();
            ResearchService.Instance.Purchase(_resA); // durationSeconds defaults to 0

            Assert.IsTrue(ResearchService.Instance.IsUnlocked(_resA.id),
                "Zero-duration research must unlock instantly");
            Assert.IsFalse(ResearchService.Instance.HasActiveResearch,
                "No timer should remain for an instant research");
        }

        [Test]
        public void ProcessActiveTimer_CompletesWhenElapsed()
        {
            SpawnServices();
            ResearchService.Instance.Purchase(_resTimed);

            // Force the cached completion time into the past (simulates the timer elapsing / offline).
            SetActiveCompleteUtc(ResearchService.Instance, System.DateTime.UtcNow.AddSeconds(-1));
            ResearchService.Instance.ProcessActiveTimer();

            Assert.IsTrue(ResearchService.Instance.IsUnlocked(_resTimed.id),
                "Research must complete once its timer has elapsed");
            Assert.IsFalse(ResearchService.Instance.HasActiveResearch,
                "Timer must be cleared after completion");
            Assert.IsTrue(string.IsNullOrEmpty(SaveManager.Instance.Current.activeResearchId),
                "Persisted active id must be cleared on completion");
        }

        [Test]
        public void OneLab_BlocksStartingSecondResearch()
        {
            SpawnServices();
            ResearchService.Instance.Purchase(_resTimed);   // starts a timer
            ResearchService.Instance.Purchase(_resTimed2);  // no prereq, affordable, but lab is busy

            Assert.AreEqual(_resTimed.id, ResearchService.Instance.ActiveResearchId,
                "The first research must stay active");
            Assert.IsFalse(ResearchService.Instance.IsUnlocked(_resTimed2.id),
                "A second research must not start while one is in progress");
        }

        [Test]
        public void SkipActive_SpendsCrystalsAndCompletes()
        {
            SpawnServices();
            SaveManager.Instance.Current.paidCurrency = 200;
            ResearchService.Instance.Purchase(_resTimed2); // 3600s -> skip cost 150◆

            bool skipped = ResearchService.Instance.SkipActive();

            Assert.IsTrue(skipped, "Skip should succeed with enough crystals");
            Assert.IsTrue(ResearchService.Instance.IsUnlocked(_resTimed2.id),
                "Skipped research must complete immediately");
            Assert.AreEqual(50L, SaveManager.Instance.Current.paidCurrency,
                "Skip must deduct the 150◆ (1 skip-hour) cost from crystals");
        }

        [Test]
        public void SkipActive_FailsWhenNotEnoughCrystals()
        {
            SpawnServices();
            SaveManager.Instance.Current.paidCurrency = 10; // < 150
            ResearchService.Instance.Purchase(_resTimed2);

            bool skipped = ResearchService.Instance.SkipActive();

            Assert.IsFalse(skipped, "Skip must fail without enough crystals");
            Assert.IsTrue(ResearchService.Instance.HasActiveResearch,
                "Timer must keep running when a skip is unaffordable");
            Assert.AreEqual(10L, SaveManager.Instance.Current.paidCurrency,
                "No crystals should be spent on a failed skip");
        }

        [Test]
        public void ResetAll_ClearsActiveTimer()
        {
            SpawnServices();
            ResearchService.Instance.Purchase(_resTimed);
            ResearchService.Instance.ResetAll();

            Assert.IsFalse(ResearchService.Instance.HasActiveResearch,
                "Prestige reset must drop the in-progress timer");
        }

        // ── Skip-cost formula (pure) ──────────────────────────────────────────

        [Test]
        public void CalcResearchSkipCost_MatchesAnchor()
        {
            Assert.AreEqual(150L, PremiumShopCalculator.CalcResearchSkipCost(3600), "1 hour = 150◆");
            Assert.AreEqual(300L, PremiumShopCalculator.CalcResearchSkipCost(7200), "2 hours = 300◆");
            Assert.AreEqual(1L,   PremiumShopCalculator.CalcResearchSkipCost(10),   "Tiny timer floors at 1◆");
            Assert.AreEqual(0L,   PremiumShopCalculator.CalcResearchSkipCost(0),    "No time remaining = free");
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        static void SetActiveCompleteUtc(ResearchService svc, System.DateTime when)
        {
            var labs = (List<(ResearchSO, System.DateTime)>)typeof(ResearchService)
                .GetField("_active", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(svc);
            for (int i = 0; i < labs.Count; i++) labs[i] = (labs[i].Item1, when);
        }

        static void RunStart(MonoBehaviour mb) =>
            mb.GetType()
              .GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
              ?.Invoke(mb, null);

        static void RunAwake(MonoBehaviour mb)
        {
            var t = mb.GetType();
            while (t != null && t != typeof(MonoBehaviour))
            {
                var m = t.GetMethod("Awake",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);
                if (m != null) { m.Invoke(mb, null); return; }
                t = t.BaseType;
            }
        }
    }
}
