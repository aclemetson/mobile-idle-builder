using System.Reflection;
using NUnit.Framework;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Edit Mode ECS tests for PrestigeSystem.
    ///
    /// Each test creates an isolated World, sets up the minimal singletons the system
    /// requires, runs one update tick, and asserts on the resulting component state.
    /// </summary>
    [TestFixture]
    public class PrestigeSystemTests
    {
        private World _world;
        private EntityManager _em;
        private Entity _playerEntity;
        private GameObject _megaServiceGO;
        private GameObject _shopGO;
        private MegastructureSO _megaData;

        [SetUp]
        public void Setup()
        {
            _world = new World("PrestigeTest");
            _em = _world.EntityManager;

            // Register system into SimulationSystemGroup so World.Update() drives it
            var simGroup = _world.CreateSystemManaged<SimulationSystemGroup>();
            simGroup.AddSystemToUpdateList(_world.CreateSystem<PrestigeSystem>());
            simGroup.SortSystems();

            // Single player entity holds all required singletons
            _playerEntity = _em.CreateEntity();
            _em.AddComponent<PlayerInventoryTag>(_playerEntity);
            _em.AddComponent<PlayerProgressData>(_playerEntity);
            _em.AddComponent<PrestigeData>(_playerEntity);
            _em.AddBuffer<InventorySlot>(_playerEntity);
        }

        [TearDown]
        public void Teardown()
        {
            if (_megaServiceGO != null) { Object.DestroyImmediate(_megaServiceGO); _megaServiceGO = null; }
            if (_megaData      != null) { Object.DestroyImmediate(_megaData);      _megaData      = null; }
            if (_shopGO        != null) { Object.DestroyImmediate(_shopGO);        _shopGO        = null; }
            // OnDestroy doesn't run in edit mode, and `Instance?.` still calls a destroyed object: let go of both.
            ClearInstance<MegastructureService>();
            ClearInstance<PersistentUpgradeService>();
            if (_world.IsCreated) _world.Dispose();
        }

        private static void ClearInstance<T>() where T : MonoBehaviour =>
            typeof(SingletonMonoBehaviour<T>).GetProperty("Instance").SetValue(null, null);

        private void SpawnShopWithEntropyEcho(int level)
        {
            _shopGO = new GameObject("PersistentUpgradeService");
            var svc = _shopGO.AddComponent<PersistentUpgradeService>();
            typeof(SingletonMonoBehaviour<PersistentUpgradeService>)
                .GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(svc, null);
            svc.LoadFromSave(new System.Collections.Generic.List<string> { "entropy_echo:" + level });
        }

        /// <summary>
        /// Spawns a MegastructureService whose GetPrestigeGainBonus() reports the given bonus, by injecting
        /// a stage carrying a PrestigeGainMultiplier reward and marking it complete. No ECS needed — the
        /// reward query reads only the SO + completed-stage count.
        /// </summary>
        private void SpawnMegastructureWithPrestigeBonus(float bonus)
        {
            _megaData = ScriptableObject.CreateInstance<MegastructureSO>();
            _megaData.stages = new[]
            {
                new MegastructureStage
                {
                    id = "ms_prestige", costItems = new ItemSO[0], costQuantities = new int[0],
                    rewardType = MegastructureRewardType.PrestigeGainMultiplier, rewardValue = bonus
                }
            };

            _megaServiceGO = new GameObject("MegastructureService");
            var svc = _megaServiceGO.AddComponent<MegastructureService>();
            // base.Awake() assigns the static Instance; run it without the Resources/ECS Start path.
            typeof(SingletonMonoBehaviour<MegastructureService>)
                .GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(svc, null);
            typeof(MegastructureService).GetField("_data", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(svc, _megaData);
            typeof(MegastructureService).GetField("_completedStages", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(svc, 1);
        }

        // ── PrestigeRequested = false ────────────────────────────────────────

        [Test]
        public void WhenNotRequested_StateIsUnchanged()
        {
            _em.SetComponentData(_playerEntity, new PlayerProgressData
            {
                NetWorth = 1000f,
                PrestigeRequested = false
            });

            _world.Update();

            var progress = _em.GetComponentData<PlayerProgressData>(_playerEntity);
            var prestige = _em.GetComponentData<PrestigeData>(_playerEntity);
            Assert.AreEqual(1000f, progress.NetWorth,   "NetWorth must not change when prestige is not requested");
            Assert.AreEqual(0,     prestige.RunCount,   "RunCount must not change when prestige is not requested");
            Assert.AreEqual(0L,    prestige.PrestigeCurrency, "PrestigeCurrency must not change when prestige is not requested");
        }

        // ── Currency calculation ─────────────────────────────────────────────

        [Test]
        public void WhenRequested_AwardsCurrencyViaLogFormula()
        {
            // Formula: floor(max(0, log10(netWorth / pbase) * pscale))
            // GameBootstrap is null in tests → defaults: pbase=5000, pscale=50
            // At netWorth = 50000 (= wall = 5000 × 10): log10(10) × 50 = 50
            _em.SetComponentData(_playerEntity, new PlayerProgressData
            {
                NetWorth = 50000f,
                PrestigeRequested = true
            });

            _world.Update();

            var prestige = _em.GetComponentData<PrestigeData>(_playerEntity);
            Assert.AreEqual(50L, prestige.PrestigeCurrency);
        }

        [Test]
        public void WhenRequested_MegastructurePrestigeBonusDoublesEarned()
        {
            // Base award at netWorth = 50000 is 50 (see WhenRequested_AwardsCurrencyViaLogFormula).
            // A PrestigeGainMultiplier reward of 1.0 (Stellar Engine) must double it to 100.
            SpawnMegastructureWithPrestigeBonus(1.0f);

            _em.SetComponentData(_playerEntity, new PlayerProgressData
            {
                NetWorth = 50000f,
                PrestigeRequested = true
            });

            _world.Update();

            var prestige = _em.GetComponentData<PrestigeData>(_playerEntity);
            Assert.AreEqual(100L, prestige.PrestigeCurrency,
                "Stage-5 megastructure reward must double prestige currency gain (50 → 100)");
        }

        [Test]
        public void Preview_IsWhatThePrestigePays_WithShopAndMegastructure()
        {
            SpawnShopWithEntropyEcho(5);                 // +25%
            SpawnMegastructureWithPrestigeBonus(1.0f);   // x2
            const double netWorth = 5e11;                // log10(1e8) x 50 = 400, x1.25 = 500, x2 = 1000
            long preview = HudText.CalculatePrestigePreview(netWorth);

            _em.SetComponentData(_playerEntity, new PlayerProgressData { NetWorth = netWorth, PrestigeRequested = true });
            _world.Update();

            Assert.AreEqual(1000L, preview);
            Assert.AreEqual(preview, _em.GetComponentData<PrestigeData>(_playerEntity).PrestigeCurrency);
        }

        [TestCase(400, 0.25f, 0f, 500)]
        [TestCase(400, 0f, 1f, 800)]
        [TestCase(400, 0.25f, 1f, 1000)]
        [TestCase(100, 0.15f, 0f, 115)]
        [TestCase(50, 0.05f, 0f, 52)]
        public void Bonuses_ApplyExactly_RoundedDown(int baseAward, float shop, float mega, int expected)
        {
            // Half a point above the whole number, so the log's own rounding can't decide the test.
            double netWorth = 5000d * System.Math.Pow(10d, (baseAward + 0.5d) / 50d);
            Assert.AreEqual((long)expected, PrestigeMath.Earned(netWorth, 5000f, 50f, shop, mega));
        }

        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        [TestCase(double.NegativeInfinity)]
        [TestCase(-1d)]
        public void NonFiniteNetWorth_AwardsZero_AndKeepsTheBalance(double netWorth)
        {
            _em.SetComponentData(_playerEntity, new PrestigeData { PrestigeCurrency = 3000L });
            _em.SetComponentData(_playerEntity, new PlayerProgressData { NetWorth = netWorth, PrestigeRequested = true });
            _world.Update();
            Assert.AreEqual(3000L, _em.GetComponentData<PrestigeData>(_playerEntity).PrestigeCurrency);
            Assert.AreEqual(0L, HudText.CalculatePrestigePreview(netWorth));
        }

        [Test]
        public void WhenRequested_ZeroNetWorthAwardsZeroCurrency()
        {
            _em.SetComponentData(_playerEntity, new PlayerProgressData
            {
                NetWorth = 0f,
                PrestigeRequested = true
            });

            _world.Update();

            var prestige = _em.GetComponentData<PrestigeData>(_playerEntity);
            Assert.AreEqual(0L, prestige.PrestigeCurrency);
        }

        [Test]
        public void WhenRequested_CurrencyAccumulatesAcrossRuns()
        {
            // Simulate a second prestige on top of already-held currency
            // At netWorth = 50000: log10(10) × 50 = 50 → total = 3000 + 50 = 3050
            _em.SetComponentData(_playerEntity, new PrestigeData { PrestigeCurrency = 3000L });
            _em.SetComponentData(_playerEntity, new PlayerProgressData
            {
                NetWorth = 50000f,
                PrestigeRequested = true
            });

            _world.Update();

            var prestige = _em.GetComponentData<PrestigeData>(_playerEntity);
            Assert.AreEqual(3050L, prestige.PrestigeCurrency, "Currency should accumulate: 3000 + 50 = 3050");
        }

        // ── Run count ────────────────────────────────────────────────────────

        [Test]
        public void WhenRequested_RunCountIncrements()
        {
            _em.SetComponentData(_playerEntity, new PrestigeData { RunCount = 2 });
            _em.SetComponentData(_playerEntity, new PlayerProgressData { PrestigeRequested = true });

            _world.Update();

            var prestige = _em.GetComponentData<PrestigeData>(_playerEntity);
            Assert.AreEqual(3, prestige.RunCount);
        }

        // ── Progress reset ───────────────────────────────────────────────────

        [Test]
        public void WhenRequested_PlayerProgressIsReset()
        {
            _em.SetComponentData(_playerEntity, new PlayerProgressData
            {
                NetWorth          = 9999f,
                BaseCurrency      = 500,
                CurrentTier       = 4,
                PrestigeAvailable = true,
                PrestigeRequested = true
            });

            _world.Update();

            var progress = _em.GetComponentData<PlayerProgressData>(_playerEntity);
            Assert.AreEqual(0f,    progress.NetWorth,          "NetWorth should reset to 0");
            Assert.AreEqual(0L,    progress.BaseCurrency,       "BaseCurrency resets to cfgEntropy (0 in tests — no GameBootstrap)");
            Assert.AreEqual(1,     progress.CurrentTier,        "CurrentTier should reset to 1");
            Assert.IsFalse(progress.PrestigeAvailable,          "PrestigeAvailable should reset to false");
            Assert.IsFalse(progress.PrestigeRequested,          "PrestigeRequested should clear after processing");
        }

        // ── Inventory cleared ────────────────────────────────────────────────

        [Test]
        public void WhenRequested_InventoryIsCleared()
        {
            var inv = _em.GetBuffer<InventorySlot>(_playerEntity);
            inv.Add(new InventorySlot { ItemID = 1, Quantity = 50 });
            inv.Add(new InventorySlot { ItemID = 4, Quantity = 20 });

            _em.SetComponentData(_playerEntity, new PlayerProgressData { PrestigeRequested = true });

            _world.Update();

            var invAfter = _em.GetBuffer<InventorySlot>(_playerEntity);
            Assert.AreEqual(0, invAfter.Length, "Inventory must be fully cleared on prestige");
        }

        // ── Buildings destroyed ──────────────────────────────────────────────

        [Test]
        public void WhenRequested_BuildingEntitiesAreDestroyed()
        {
            // Place two building entities
            var b1 = _em.CreateEntity();
            _em.AddComponent<BuildingData>(b1);
            var b2 = _em.CreateEntity();
            _em.AddComponent<BuildingData>(b2);

            _em.SetComponentData(_playerEntity, new PlayerProgressData { PrestigeRequested = true });

            _world.Update();

            Assert.IsFalse(_em.Exists(b1), "Building entity b1 must be destroyed on prestige");
            Assert.IsFalse(_em.Exists(b2), "Building entity b2 must be destroyed on prestige");
        }

        [Test]
        public void WhenRequested_BeltsAndTheirItemsAreDestroyed()
        {
            // The default world outlives the prestige scene reload: belts left here would show their
            // items in the new run and be written back into the save.
            var empty  = _em.CreateEntity(typeof(ConveyorSegmentData), typeof(GridPosition));
            var loaded = _em.CreateEntity(typeof(ConveyorSegmentData), typeof(GridPosition));
            ConveyorItems.Add(_em, loaded, 3, 0.5f);

            _em.SetComponentData(_playerEntity, new PlayerProgressData { PrestigeRequested = true });
            _world.Update();

            Assert.IsFalse(_em.Exists(empty),  "empty belt segment must be destroyed on prestige");
            Assert.IsFalse(_em.Exists(loaded), "belt segment carrying an item must be destroyed on prestige");
            using var items = _em.CreateEntityQuery(typeof(ConveyorItem));
            Assert.AreEqual(0, items.CalculateEntityCount(), "no item may survive on a belt");
        }

        [Test]
        public void WhenRequested_DemonIsKept_ButEmptied()
        {
            var demon = _em.CreateEntity();
            _em.AddComponent<BuildingData>(demon);
            _em.AddComponent<EntropySinkTag>(demon);
            _em.AddComponent<DemonTag>(demon);
            _em.AddBuffer<BuildingInputSlot>(demon).Add(new BuildingInputSlot { ItemID = 3, Quantity = 7 });
            _em.AddBuffer<BuildingOutputSlot>(demon).Add(new BuildingOutputSlot { ItemID = 3, Quantity = 2 });

            _em.SetComponentData(_playerEntity, new PlayerProgressData { PrestigeRequested = true });
            _world.Update();

            Assert.IsTrue(_em.Exists(demon), "Maxwell's Demon is a permanent fixture");
            Assert.AreEqual(0, _em.GetBuffer<BuildingInputSlot>(demon).Length,  "Demon input emptied");
            Assert.AreEqual(0, _em.GetBuffer<BuildingOutputSlot>(demon).Length, "Demon output emptied");
        }

        [Test]
        public void WhenRequested_NoBuildingsPresent_StillCompletes()
        {
            // No building entities — should still prestige cleanly
            _em.SetComponentData(_playerEntity, new PlayerProgressData
            {
                NetWorth = 100f,
                PrestigeRequested = true
            });

            Assert.DoesNotThrow(() => _world.Update());

            var prestige = _em.GetComponentData<PrestigeData>(_playerEntity);
            Assert.AreEqual(1, prestige.RunCount);
        }

        // ── Prestige wall detection ──────────────────────────────────────────

        [Test]
        public void WhenNetWorthBelowWall_PrestigeNotAvailable()
        {
            _em.SetComponentData(_playerEntity, new PlayerProgressData
            {
                NetWorth         = 49999f,
                PrestigeWallValue = 50000f
            });

            _world.Update();

            var progress = _em.GetComponentData<PlayerProgressData>(_playerEntity);
            Assert.IsFalse(progress.PrestigeAvailable,
                "PrestigeAvailable must remain false when NetWorth < PrestigeWallValue");
        }

        [Test]
        public void WhenNetWorthAtWall_PrestigeBecomesAvailable()
        {
            _em.SetComponentData(_playerEntity, new PlayerProgressData
            {
                NetWorth          = 50000f,
                PrestigeWallValue = 50000f
            });

            _world.Update();

            var progress = _em.GetComponentData<PlayerProgressData>(_playerEntity);
            Assert.IsTrue(progress.PrestigeAvailable,
                "PrestigeAvailable must be true when NetWorth >= PrestigeWallValue");
        }

        [Test]
        public void WhenNetWorthAboveWall_PrestigeStaysAvailable()
        {
            _em.SetComponentData(_playerEntity, new PlayerProgressData
            {
                NetWorth          = 100000f,
                PrestigeWallValue = 50000f
            });

            _world.Update();

            var progress = _em.GetComponentData<PlayerProgressData>(_playerEntity);
            Assert.IsTrue(progress.PrestigeAvailable,
                "PrestigeAvailable must be true when NetWorth > PrestigeWallValue");
        }

        [Test]
        public void WhenAlreadyAvailable_SecondUpdateDoesNotFlip()
        {
            _em.SetComponentData(_playerEntity, new PlayerProgressData
            {
                NetWorth          = 50000f,
                PrestigeWallValue = 50000f,
                PrestigeAvailable = true   // already triggered
            });

            _world.Update();
            _world.Update();

            var progress = _em.GetComponentData<PlayerProgressData>(_playerEntity);
            Assert.IsTrue(progress.PrestigeAvailable,
                "PrestigeAvailable must remain true once set; a second update must not clear it");
        }

        // ── Multi-grids reset (PrestigeRunReset.ResetSitesForPrestige) ────

        [Test]
        public void ResetSitesForPrestige_ClearsAllGridsAndReturnsToSiteZero()
        {
            var save = new SaveData();
            save.currentRun.grids = new System.Collections.Generic.List<GridSaveData>
            {
                GridWithBuilding(1), GridWithBuilding(2), GridWithBuilding(3)
            };
            save.currentRun.activeSiteIndex = 2;

            PrestigeRunReset.ResetSitesForPrestige(save);

            Assert.AreEqual(0, save.currentRun.grids.Count, "all sites' grids cleared");
            Assert.AreEqual(0, save.currentRun.activeSiteIndex, "active site returns to origin");
        }

        [Test]
        public void ResetSitesForPrestige_ClearsActiveAndPerSiteIdleSnapshots()
        {
            var save = new SaveData();
            save.idleSnapshot  = SnapshotWithChain();
            save.siteSnapshots = new System.Collections.Generic.List<IdleCollectionSnapshot>
            {
                SnapshotWithChain(), SnapshotWithChain()
            };

            PrestigeRunReset.ResetSitesForPrestige(save);

            Assert.AreEqual(0, save.idleSnapshot.chains.Count, "active idle snapshot wiped");
            Assert.AreEqual(0, save.siteSnapshots.Count, "per-site snapshots wiped");
        }

        [Test]
        public void ResetSitesForPrestige_PreservesSiteUnlocks()
        {
            var save = new SaveData();
            save.unlockedSites = new System.Collections.Generic.List<string>
                { "site_quark_sea", "site_lepton_storm" };

            PrestigeRunReset.ResetSitesForPrestige(save);

            CollectionAssert.AreEqual(new[] { "site_quark_sea", "site_lepton_storm" },
                save.unlockedSites, "site unlocks must survive prestige");
        }

        [Test]
        public void ResetSitesForPrestige_PreservesWorldUnlocks_ResetsActiveWorld()
        {
            var save = new SaveData();
            save.unlockedWorlds = new System.Collections.Generic.List<string> { "world_chemistry" };
            save.currentRun.activeWorldIndex = 1;

            PrestigeRunReset.ResetSitesForPrestige(save);

            CollectionAssert.AreEqual(new[] { "world_chemistry" },
                save.unlockedWorlds, "world unlocks must survive prestige (like site unlocks)");
            Assert.AreEqual(0, save.currentRun.activeWorldIndex,
                "active world returns to Physics (0), consistent with the site-0 reset");
        }

        [Test]
        public void ResetSitesForPrestige_NullSave_DoesNotThrow()
        {
            Assert.DoesNotThrow(() => PrestigeRunReset.ResetSitesForPrestige(null));
        }

        // ── Whole-run reset (PrestigeRunReset.ResetRun) ────

        [Test]
        public void ResetRun_WipesRunState_StartsAtStartingEntropy()
        {
            var save = new SaveData();
            save.currentRun.baseCurrency = 999_999;
            save.currentRun.inventoryKeys.Add("5");
            save.currentRun.inventoryValues.Add(40);
            save.currentRun.fieldPurchaseIds.Add("electron_field");
            save.currentRun.fieldPurchaseCounts.Add(3);
            save.currentRun.grids = new System.Collections.Generic.List<GridSaveData> { GridWithBuilding(1) };
            save.unlockedResearch = new System.Collections.Generic.List<string> { "automation_i" };
            save.activeResearchId = "field_synthesis";

            PrestigeRunReset.ResetRun(save, 250);

            Assert.AreEqual(250, save.currentRun.baseCurrency, "run starts at the starting entropy");
            Assert.AreEqual(0, save.currentRun.inventoryKeys.Count, "inventory wiped");
            Assert.AreEqual(0, save.currentRun.fieldPurchaseIds.Count, "bought fields reset with the run");
            Assert.AreEqual(0, save.currentRun.grids.Count, "grids wiped");
            Assert.AreEqual(0, save.unlockedResearch.Count, "research resets");
            Assert.IsNull(save.activeResearchId);
        }

        [Test]
        public void ResetRun_RetiresTutorial_KeepsPrestigeProgress()
        {
            var save = new SaveData { prestigeCount = 2, prestigeCurrency = 120 };
            save.tutorial.isActive = true;
            save.permanentUpgrades.Add("entropy_headstart:1");
            save.unlockedRecipes.Add("combine_proton");

            PrestigeRunReset.ResetRun(save, 0);

            Assert.IsTrue(save.tutorial.hasCompletedFirstRun);
            Assert.IsFalse(save.tutorial.isActive, "the new run starts without the tutorial");
            Assert.AreEqual(2, save.prestigeCount);
            Assert.AreEqual(120, save.prestigeCurrency, "earned prestige currency survives");
            Assert.AreEqual(1, save.permanentUpgrades.Count, "permanent upgrades survive");
            Assert.AreEqual(1, save.unlockedRecipes.Count, "recipe knowledge survives");
        }

        private static GridSaveData GridWithBuilding(int buildingId)
        {
            var g = new GridSaveData();
            g.buildings.Add(new BuildingSaveData { buildingId = buildingId, position = new[] { 1, 1 } });
            return g;
        }

        private static IdleCollectionSnapshot SnapshotWithChain() =>
            new IdleCollectionSnapshot
            {
                chains = new System.Collections.Generic.List<IdleChainEntry>
                    { new IdleChainEntry { itemId = 1, itemsPerSecond = 1f, endsAtEntropySink = true, baseSellValue = 1f } }
            };

        [Test]
        public void WhenWallIsZero_PrestigeNeverAvailable()
        {
            _em.SetComponentData(_playerEntity, new PlayerProgressData
            {
                NetWorth          = 999999f,
                PrestigeWallValue = 0f      // 0 means no wall configured
            });

            _world.Update();

            var progress = _em.GetComponentData<PlayerProgressData>(_playerEntity);
            Assert.IsFalse(progress.PrestigeAvailable,
                "PrestigeWallValue == 0 must disable wall detection entirely");
        }
    }
}
