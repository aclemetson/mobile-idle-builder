using System.IO;
using System.Reflection;
using NUnit.Framework;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder.PlayModeTests
{
    /// <summary>
    /// Regression tests for the save-clobber guard in ECSLoadBridge.FlushToSave.
    ///
    /// Bug: after a code change forces an ECS SubScene re-bake, the baked entities can lag past the load
    /// timeout. ECSLoadBridge then sets IsLoaded=true WITHOUT applying the save, so ECS holds baked
    /// defaults (0 currency, empty inventory). The autosave loop would then flush those zeros over the
    /// good on-disk save — wiping progress while leaving hasCompletedFirstRun set (no tutorial, 0 currency).
    ///
    /// Fix: FlushToSave is gated on SaveApplied, which is only true once ApplyLoadedSave actually ran.
    /// These tests wire the bridge's ECS fields by reflection (EditMode skips the InitializeAsync coroutine)
    /// and verify the guard both ways.
    /// </summary>
    [TestFixture]
    public class ECSLoadBridgeSaveGuardTests
    {
        string _savePath;
        string _saveBackup;

        GameObject _saveManagerGO;
        GameObject _bridgeGO;
        GameObject _gridGO;

        World         _testWorld;
        EntityManager _em;
        Entity        _playerEntity;

        [SetUp]
        public void SetUp()
        {
            _savePath   = Path.Combine(LocalSaveService.SaveDirectory, "save.json");
            _saveBackup = File.Exists(_savePath) ? File.ReadAllText(_savePath) : null;
            new LocalSaveService().Delete(); // save.json + .bak + .tmp: Load() falls back to the others (#280)

            _testWorld    = new World("ECSLoadBridgeGuardTestWorld");
            _em           = _testWorld.EntityManager;
            _playerEntity = _em.CreateEntity();
            // ECS holds baked-default-like state: zero currency, empty inventory.
            _em.AddComponentData(_playerEntity, new PlayerProgressData { BaseCurrency = 0 });
            _em.AddComponentData(_playerEntity, new PrestigeData());
            _em.AddComponentData(_playerEntity, new TutorialStateData());
            _em.AddComponent<PlayerInventoryTag>(_playerEntity);
            _em.AddBuffer<InventorySlot>(_playerEntity);
            World.DefaultGameObjectInjectionWorld = _testWorld;
        }

        [TearDown]
        public void TearDown()
        {
            if (_gridGO        != null) { Object.DestroyImmediate(_gridGO);        _gridGO        = null; }
            if (_bridgeGO      != null) { Object.DestroyImmediate(_bridgeGO);      _bridgeGO      = null; }
            if (_saveManagerGO != null) { Object.DestroyImmediate(_saveManagerGO); _saveManagerGO = null; }

            // Guarantee the singleton statics are cleared so a bridge with IsLoaded forced true cannot
            // leak into other fixtures (e.g. DailyEventServiceTests calls ECSLoadBridge.Instance?.AddX,
            // which would NRE on the uninitialized query of a leaked instance).
            ClearSingleton(typeof(GridSaveService));
            ClearSingleton(typeof(ECSLoadBridge));
            ClearSingleton(typeof(SaveManager));

            if (_testWorld.IsCreated) _testWorld.Dispose();
            World.DefaultGameObjectInjectionWorld = null;

            new LocalSaveService().Delete(); // save.json + .bak + .tmp: Load() falls back to the others (#280)
            if (_saveBackup != null) File.WriteAllText(_savePath, _saveBackup);
        }

        ECSLoadBridge SpawnBridgeWiredToEcs(bool saveApplied, bool isLoaded = true)
        {
            _saveManagerGO = new GameObject("SaveManager");
            { var sm = _saveManagerGO.AddComponent<SaveManager>(); RunAwake(sm); }
            // The "good" on-disk save loaded at startup.
            SaveManager.Instance.Current.currentRun.baseCurrency = 9999L;

            _bridgeGO = new GameObject("ECSLoadBridge");
            var bridge = _bridgeGO.AddComponent<ECSLoadBridge>();
            RunAwake(bridge);

            // Wire the private ECS fields that InitializeAsync would normally set.
            SetField(bridge, "_em", _em);
            SetField(bridge, "_progressQuery",  _em.CreateEntityQuery(ComponentType.ReadWrite<PlayerProgressData>()));
            SetField(bridge, "_prestigeQuery",  _em.CreateEntityQuery(ComponentType.ReadWrite<PrestigeData>()));
            SetField(bridge, "_inventoryQuery", _em.CreateEntityQuery(
                ComponentType.ReadOnly<PlayerInventoryTag>(), ComponentType.ReadWrite<InventorySlot>()));
            SetField(bridge, "_tutorialQuery",  _em.CreateEntityQuery(ComponentType.ReadWrite<TutorialStateData>()));

            SetProp(bridge, "IsLoaded", isLoaded);
            SetProp(bridge, "SaveApplied", saveApplied);
            return bridge;
        }

        // A GridSaveService over the test world, whose ECS holds no buildings or belts: the state of a
        // freshly loaded SubScene before LoadGrid has re-placed the saved grid.
        void SpawnGridServiceAndSeedSavedGrid()
        {
            _gridGO = new GameObject("GridSaveService");
            var grid = _gridGO.AddComponent<GridSaveService>();
            RunAwake(grid);
            typeof(GridSaveService).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(grid, null);

            var saved = GridSaveService.EnsureActiveGrid(SaveManager.Instance.Current);
            saved.buildings.Add(new BuildingSaveData { buildingId = 1, recipeId = -1, position = new[] { 3, 4 } });
            saved.conveyors.Add(new ConveyorSaveData { cells = new[] { 4, 4, 5, 4 } });
        }

        [Test]
        public void SaveLocal_WhileStillLoading_KeepsSavedBuildingsAndBelts()
        {
            // Device bug: a research timer that finished while the app was closed completes in
            // ResearchService.Start and calls SaveLocal before ECSLoadBridge has applied the save.
            // The grid flush then wrote the empty ECS grid over every saved building and belt.
            SpawnBridgeWiredToEcs(saveApplied: false, isLoaded: false);
            SpawnGridServiceAndSeedSavedGrid();

            SaveManager.Instance.SaveLocal();

            var grid = GridSaveService.EnsureActiveGrid(SaveManager.Instance.Current);
            Assert.AreEqual(1, grid.buildings.Count, "A save during load must not wipe the saved buildings");
            Assert.AreEqual(1, grid.conveyors.Count, "A save during load must not wipe the saved belts");
            Assert.AreEqual(9999L, SaveManager.Instance.Current.currentRun.baseCurrency);
        }

        [Test]
        public void SaveLocal_AfterSaveApplied_FlushesLiveGrid()
        {
            // Guards the test above from passing vacuously: once loaded, the grid flush really does run
            // and mirrors the live (here: empty) ECS grid.
            SpawnBridgeWiredToEcs(saveApplied: true);
            SpawnGridServiceAndSeedSavedGrid();

            SaveManager.Instance.SaveLocal();

            var grid = GridSaveService.EnsureActiveGrid(SaveManager.Instance.Current);
            Assert.AreEqual(0, grid.buildings.Count);
            Assert.AreEqual(0, grid.conveyors.Count);
        }

        [Test]
        public void FlushToSave_WhenSaveNotApplied_DoesNotClobberGoodSave()
        {
            var bridge = SpawnBridgeWiredToEcs(saveApplied: false);

            bridge.FlushToSave();

            Assert.AreEqual(9999L, SaveManager.Instance.Current.currentRun.baseCurrency,
                "A flush before the save is applied must NOT overwrite the loaded save with baked-default ECS state");
        }

        [Test]
        public void FlushToSave_WhenSaveApplied_WritesEcsStateBack()
        {
            var bridge = SpawnBridgeWiredToEcs(saveApplied: true);

            bridge.FlushToSave();

            Assert.AreEqual(0L, SaveManager.Instance.Current.currentRun.baseCurrency,
                "Once the save is applied, flush should mirror live ECS state (here: 0) back into the save");
        }

        // ── Offline pay on returning from the background (#974) ─────────────────

        [Test]
        public void ReturnFromBackground_PaysOnce_IntoLiveEcs_AndSurvivesTheNextSave()
        {
            SpawnBridgeWiredToEcs(saveApplied: true);
            var sm  = SaveManager.Instance;
            var cfg = ScriptableObject.CreateInstance<GameConfigSO>();
            string stampBefore = PlayerPrefs.GetString(SaveManager.BackgroundTimestampKey, "");
            try
            {
                cfg.idleBaseMaxSeconds = 7200f;
                cfg.idleAbsoluteMaxSeconds = 43200f;
                cfg.idleBaseCollectionRate = 0.5f;
                SetField(sm, "gameConfig", cfg);
                _em.SetComponentData(_playerEntity, new PlayerProgressData { BaseCurrency = 9999 });
                sm.Current.lastSaved = System.DateTime.UtcNow.ToString("o");   // nothing to pay from the last save
                sm.Current.idleSnapshot = new IdleCollectionSnapshot
                {
                    chains = new System.Collections.Generic.List<IdleChainEntry>
                    {
                        new IdleChainEntry { itemId = 7,  itemsPerSecond = 1f, endsAtEntropySink = true,  baseSellValue = 2f },
                        new IdleChainEntry { itemId = 42, itemsPerSecond = 1f, endsAtEntropySink = false, baseSellValue = 1f },
                    }
                };
                string left = System.DateTime.UtcNow.AddSeconds(-100).ToString("o");

                Resume(sm, left);
                long ecs = _em.GetComponentData<PlayerProgressData>(_playerEntity).BaseCurrency;
                Assert.AreEqual(9999L + 100L, ecs, 4L, "100 s x 1/s x 50% x 2 each, in the running game");
                Assert.AreEqual(ecs, sm.Current.currentRun.baseCurrency, "and the same in the save");
                Assert.AreEqual(50, HeldInEcs(42), 2);
                Assert.IsEmpty(PlayerPrefs.GetString(SaveManager.BackgroundTimestampKey, ""), "the stamp is used up");

                int items = HeldInEcs(42);
                Resume(sm, left);   // the same departure again
                Assert.AreEqual(ecs, _em.GetComponentData<PlayerProgressData>(_playerEntity).BaseCurrency, "paid once only");
                Assert.AreEqual(items, HeldInEcs(42));

                sm.SaveLocal();     // the full flush copies ECS over the save
                Assert.AreEqual(ecs, sm.Current.currentRun.baseCurrency, "the next save keeps the payout");
            }
            finally
            {
                if (stampBefore.Length > 0) PlayerPrefs.SetString(SaveManager.BackgroundTimestampKey, stampBefore);
                else                        PlayerPrefs.DeleteKey(SaveManager.BackgroundTimestampKey);
                Object.DestroyImmediate(cfg);
            }
        }

        static void Resume(SaveManager sm, string leftUtc)
        {
            PlayerPrefs.SetString(SaveManager.BackgroundTimestampKey, leftUtc);
            typeof(SaveManager).GetMethod("OnReturnFromBackground", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(sm, null);
        }

        int HeldInEcs(int itemId)
        {
            int n = 0;
            foreach (var slot in _em.GetBuffer<InventorySlot>(_playerEntity))
                if (slot.ItemID == itemId) n += slot.Quantity;
            return n;
        }

        // ── Purchases wait for a settled save (#970) ────────────────────────────

        [Test]
        public void SettledSave_OnlyAfterTheCloudCheck()
        {
            SpawnBridgeWiredToEcs(saveApplied: true);
            var sm = SaveManager.Instance;
            Assert.IsNull(IAPService.SettledSave(sm), "the cloud save may still replace this one");
            SetProp(sm, "CloudReconcileDone", true);
            Assert.AreSame(sm.Current, IAPService.SettledSave(sm));
            SetProp(sm, "AwaitingSaveChoice", true);
            Assert.IsNull(IAPService.SettledSave(sm), "the player is still choosing a save");
        }

        [Test]
        public void AwardCrystals_NeedsASave_AndRemembersTheTransactionOnDisk()
        {
            var go = new GameObject("PremiumShopService");
            try
            {
                ClearSingleton(typeof(SaveManager));   // an earlier fixture may have left one behind
                var shop = go.AddComponent<PremiumShopService>();
                Assert.IsFalse(shop.AwardCrystals(600, IAPService.ProductCrystals600, "tx1"), "no save: nothing granted");

                SpawnBridgeWiredToEcs(saveApplied: false);
                Assert.IsTrue(shop.AwardCrystals(600, IAPService.ProductCrystals600, "tx1"));
                var onDisk = JsonUtility.FromJson<SaveData>(File.ReadAllText(_savePath));
                Assert.AreEqual(600L, onDisk.paidCurrency);
                Assert.IsTrue(PremiumShopService.WasGranted(onDisk, "tx1"), "the id is saved with the crystals");
            }
            finally { Object.DestroyImmediate(go); }
        }

        // ── Helpers ─────────────────────────────────────────────────────────────

        // Null the inherited SingletonMonoBehaviour<T>.Instance static so it can't leak across fixtures.
        static void ClearSingleton(System.Type concrete)
        {
            var prop = concrete.BaseType.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public);
            prop?.SetValue(null, null);
        }

        static void SetField(object o, string name, object value) =>
            o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(o, value);

        static void SetProp(object o, string name, object value) =>
            o.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public)
              .SetValue(o, value); // auto-property private setter is invokable via reflection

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
