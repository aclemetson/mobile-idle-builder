using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// C2b: crew world money ($). MoneyWallet is the one earn/spend path; the crew world's Demon pays money; a spend
    /// picks money while the crew world is live and entropy elsewhere; net worth counts lifetime money; the seed grant
    /// is once per run; the fields save and load. Data checks need Import Game Data to have run.
    /// </summary>
    [TestFixture]
    public class MoneyWalletTests
    {
        World         _world;
        EntityManager _em;
        Entity        _player, _money;
        EntityQuery   _progressQuery, _moneyQuery;

        [SetUp]
        public void SetUp()
        {
            _world = new World("MoneyWalletTest");
            _em    = _world.EntityManager;
            _player = _em.CreateEntity();
            _em.AddComponentData(_player, new PlayerProgressData { BaseCurrency = 1000 });
            _progressQuery = _em.CreateEntityQuery(ComponentType.ReadWrite<PlayerProgressData>());
            _moneyQuery = MoneyWallet.CreateQuery(_em);
            _money = _moneyQuery.GetSingletonEntity();
        }

        [TearDown]
        public void TearDown()
        {
            if (_world.IsCreated) _world.Dispose();
        }

        CrewMoney Money => _em.GetComponentData<CrewMoney>(_money);
        PlayerProgressData Progress => _em.GetComponentData<PlayerProgressData>(_player);
        void Set(double money, byte live = 0) => _em.SetComponentData(_money, new CrewMoney { Money = money, Live = live });

        // ── Core wallet ──────────────────────────────────────────────────────

        [Test]
        public void TrySpend_IsAllOrNothing()
        {
            Set(100);
            Assert.IsFalse(MoneyWallet.TrySpend(_moneyQuery, 100.5));
            Assert.AreEqual(100d, Money.Money, "short: nothing taken");
            Assert.AreEqual(0d, Money.Spent);
            Assert.IsTrue(MoneyWallet.TrySpend(_moneyQuery, 100));
            Assert.AreEqual(0d, Money.Money);
            Assert.AreEqual(100d, Money.Spent);
        }

        [Test]
        public void TrySpend_RefusesNegative_AndZeroChangesNothing()
        {
            Set(50);
            Assert.IsFalse(MoneyWallet.TrySpend(_moneyQuery, -1));
            Assert.IsFalse(MoneyWallet.TrySpend(_moneyQuery, double.NaN));
            Assert.IsTrue(MoneyWallet.TrySpend(_moneyQuery, 0));
            Assert.AreEqual(50d, Money.Money);
            Assert.AreEqual(0d, Money.Spent);
        }

        [Test]
        public void SpendUpTo_ClampsToWhatIsHeld()
        {
            Set(30);
            Assert.AreEqual(30d, MoneyWallet.SpendUpTo(_moneyQuery, 100));
            Assert.AreEqual(0d, Money.Money);
            Assert.AreEqual(30d, Money.Spent);
            Assert.AreEqual(0d, MoneyWallet.SpendUpTo(_moneyQuery, 5), "nothing left");
            Assert.AreEqual(0d, MoneyWallet.SpendUpTo(_moneyQuery, 0));
            Assert.AreEqual(0d, MoneyWallet.SpendUpTo(_moneyQuery, -4));
        }

        [Test]
        public void Earn_AddsToMoneyAndLifetime_RefusesZeroAndNegative()
        {
            Set(10);
            Assert.IsTrue(MoneyWallet.Earn(_moneyQuery, 25.5));
            Assert.AreEqual(35.5, Money.Money, 1e-9);
            Assert.AreEqual(25.5, Money.Lifetime, 1e-9);
            Assert.IsFalse(MoneyWallet.Earn(_moneyQuery, 0));
            Assert.IsFalse(MoneyWallet.Earn(_moneyQuery, -3));
            Assert.AreEqual(35.5, Money.Money, 1e-9);
            Assert.AreEqual(25.5, Money.Lifetime, 1e-9);
        }

        [Test]
        public void Refund_GivesMoneyBack_WithoutRaisingLifetime()
        {
            Set(0);
            MoneyWallet.Earn(_moneyQuery, 500);
            MoneyWallet.TrySpend(_moneyQuery, 300);
            Assert.IsTrue(MoneyWallet.Refund(_moneyQuery, 150, spentBack: 300));
            Assert.AreEqual(350d, Money.Money, 1e-9);
            Assert.AreEqual(0d, Money.Spent, 1e-9);
            Assert.AreEqual(500d, Money.Lifetime, 1e-9, "demolishing never raises lifetime money");
        }

        // ── Currency choice ──────────────────────────────────────────────────

        [Test]
        public void Spend_WhileCrewLive_TakesMoneyAndLeavesEntropy()
        {
            Set(5000, live: 1);
            // 2,000,000 e at 100,000 e per $ = $20.
            Assert.IsTrue(MoneyWallet.Spend(_progressQuery, _moneyQuery, 2_000_000));
            Assert.AreEqual(4980d, Money.Money, 1e-9);
            Assert.AreEqual(1000L, Progress.BaseCurrency, "entropy untouched");
            Assert.AreEqual(0L, Progress.TotalEntropySpent);
        }

        [Test]
        public void Spend_ElsewhereTakesEntropyAndLeavesMoney()
        {
            Set(5000, live: 0);
            Assert.IsTrue(MoneyWallet.Spend(_progressQuery, _moneyQuery, 400));
            Assert.AreEqual(600L, Progress.BaseCurrency);
            Assert.AreEqual(400L, Progress.TotalEntropySpent);
            Assert.AreEqual(5000d, Money.Money, "money untouched");
        }

        [Test]
        public void Spend_WhileCrewLive_RefusesWhenMoneyIsShort_EvenWithEntropyToSpare()
        {
            Set(1, live: 1);
            _em.SetComponentData(_player, new PlayerProgressData { BaseCurrency = 999_999_999 });
            Assert.IsFalse(MoneyWallet.Spend(_progressQuery, _moneyQuery, 1_000_000_000));   // $10,000
            Assert.AreEqual(1d, Money.Money);
            Assert.AreEqual(999_999_999L, Progress.BaseCurrency);
        }

        [Test]
        public void Spend_UsesTheMoneyPriceWhenGiven_AndForceMoneyPaysDollarsOutsideTheCrewWorld()
        {
            Set(5000, live: 1);
            Assert.IsTrue(MoneyWallet.Spend(_progressQuery, _moneyQuery, 7_000_000_000, moneyCost: 300));
            Assert.AreEqual(4700d, Money.Money, 1e-9, "the authored $ price, not the converted entropy price");
            Set(5000, live: 0);
            Assert.IsTrue(MoneyWallet.Spend(_progressQuery, _moneyQuery, 7_000_000_000, moneyCost: 58_300 / 100, forceMoney: true));
            Assert.AreEqual(4417d, Money.Money, 1e-9);
            Assert.AreEqual(1000L, Progress.BaseCurrency);
        }

        [Test]
        public void ChargeUpTo_PicksTheCurrencyToo()
        {
            Set(40, live: 1);
            Assert.AreEqual(40d, MoneyWallet.ChargeUpTo(_progressQuery, _moneyQuery, 0, moneyCost: 100));
            Assert.AreEqual(1000L, Progress.BaseCurrency);
            Set(40, live: 0);
            Assert.AreEqual(1000d, MoneyWallet.ChargeUpTo(_progressQuery, _moneyQuery, 5000));
            Assert.AreEqual(0L, Progress.BaseCurrency);
            Assert.AreEqual(40d, Money.Money);
        }

        [Test]
        public void ToMoney_IsCostOverScale_AtLeastOne()
        {
            Assert.AreEqual(20L, MoneyWallet.ToMoney(2_000_000, 100_000f));
            Assert.AreEqual(1L, MoneyWallet.ToMoney(10, 100_000f), "a real price never rounds to free");
            Assert.AreEqual(0L, MoneyWallet.ToMoney(0, 100_000f));
            Assert.AreEqual(0L, MoneyWallet.ToMoney(-5, 100_000f));
        }

        // ── Net worth ────────────────────────────────────────────────────────

        [Test]
        public void NetWorth_IncludesLifetimeMoneyTimesConversion_NotHeldOrSpent()
        {
            var m = new CrewMoney { Money = 400, Lifetime = 1000, Spent = 600, NetWorthPerDollar = 3000f };
            Assert.AreEqual(3_000_000d, MoneyWallet.NetWorthValue(m), 1e-6);
            Assert.AreEqual(100d + 3_000_000d, NetWorthSystem.Compute(0, 0, 100, 0, 0, 0, MoneyWallet.NetWorthValue(m)), 1e-6);
            Assert.AreEqual(100d, NetWorthSystem.Compute(0, 0, 100, 0, 0, 0), "the new parameter defaults to nothing");
        }

        [Test]
        public void NetWorth_DefaultConversionIs3000_WhenUnset()
        {
            Assert.AreEqual(6000d, MoneyWallet.NetWorthValue(new CrewMoney { Lifetime = 2 }), 1e-9);
            Assert.AreEqual(0d, MoneyWallet.NetWorthValue(new CrewMoney { Money = 5000, Spent = 5000 }), "no lifetime, no net worth");
        }

        [Test]
        public void NetWorthSystem_AddsLifetimeMoney()
        {
            var world = new World("MoneyNetWorth");
            try
            {
                var em = world.EntityManager;
                var sim = world.CreateSystemManaged<Unity.Entities.SimulationSystemGroup>();
                sim.AddSystemToUpdateList(world.CreateSystem<NetWorthSystem>());
                TestSystemOrder.Apply(sim, typeof(NetWorthSystem));
                var p = em.CreateEntity();
                em.AddComponent<PlayerInventoryTag>(p);
                em.AddBuffer<InventorySlot>(p);
                em.AddComponentData(p, new PlayerProgressData { BaseCurrency = 50 });
                var m = em.CreateEntity();
                em.AddComponentData(m, new CrewMoney { Money = 7, Lifetime = 10, NetWorthPerDollar = 3000f });
                world.Update();
                using var q = em.CreateEntityQuery(ComponentType.ReadOnly<PlayerProgressData>());
                Assert.AreEqual(50d + 30_000d, q.GetSingleton<PlayerProgressData>().NetWorth, 1e-6);
            }
            finally { world.Dispose(); }
        }

        // ── Seed grant ───────────────────────────────────────────────────────

        [Test]
        public void SeedGrant_GivenOnce_NotCountedInLifetime()
        {
            var m = new CrewMoney { Live = 1 };
            Assert.IsTrue(MoneyWallet.TrySeed(ref m, 2000));
            Assert.AreEqual(2000d, m.Money);
            Assert.AreEqual(0d, m.Lifetime, "the grant is not earned");
            Assert.AreEqual(1, m.Seeded);
            Assert.IsFalse(MoneyWallet.TrySeed(ref m, 2000), "once per run");
            Assert.AreEqual(2000d, m.Money);
        }

        [Test]
        public void SeedGrant_WaitsForTheCrewWorldToBeLive()
        {
            var m = new CrewMoney { Live = 0 };
            Assert.IsFalse(MoneyWallet.TrySeed(ref m, 2000));
            Assert.AreEqual(0d, m.Money);
            Assert.AreEqual(0, m.Seeded);
        }

        [Test]
        public void WorldRules_SetCrewLive_SeedsOnceAcrossSwitches()
        {
            Set(0);
            WorldRules.SetCrewLive(_em, true);
            Assert.AreEqual(1, Money.Live);
            Assert.AreEqual((double)MoneyWallet.SeedGrant, Money.Money);
            Assert.AreEqual(0d, Money.Lifetime);
            WorldRules.SetCrewLive(_em, false);
            Assert.AreEqual(0, Money.Live);
            WorldRules.SetCrewLive(_em, true);
            Assert.AreEqual((double)MoneyWallet.SeedGrant, Money.Money, "switching back in does not give it again");
        }

        [Test]
        public void SeedGrant_AfterALoad_IsNotGivenAgain()
        {
            var run = new CurrentRunData { money = 150, lifetimeMoney = 150, crewSeeded = true };
            var m = new CrewMoney();
            MoneyWallet.ApplySave(run, ref m);
            _em.SetComponentData(_money, m);
            WorldRules.SetCrewLive(_em, true);
            Assert.AreEqual(150d, Money.Money, "a seeded save keeps its money");
        }

        [Test]
        public void Prestige_ResetsMoney_LifetimeSpentAndTheSeedFlag()
        {
            var world = new World("MoneyPrestige");
            try
            {
                var em = world.EntityManager;
                var sim = world.CreateSystemManaged<SimulationSystemGroup>();
                sim.AddSystemToUpdateList(world.CreateSystem<PrestigeSystem>());
                TestSystemOrder.Apply(sim, typeof(PrestigeSystem));
                var p = em.CreateEntity();
                em.AddComponent<PlayerInventoryTag>(p);
                em.AddComponentData(p, new PlayerProgressData { NetWorth = 50_000, PrestigeRequested = true });
                em.AddComponent<PrestigeData>(p);
                em.AddBuffer<InventorySlot>(p);
                var m = em.CreateEntity();
                em.AddComponentData(m, new CrewMoney { Money = 900, Lifetime = 5000, Spent = 4100, Live = 1, Seeded = 1, NetWorthPerDollar = 3000f });
                world.Update();
                var after = em.GetComponentData<CrewMoney>(m);
                Assert.AreEqual(0d, after.Money);
                Assert.AreEqual(0d, after.Lifetime);
                Assert.AreEqual(0d, after.Spent);
                Assert.AreEqual(0, after.Seeded, "the next run gets its own seed grant");
                Assert.AreEqual(0, after.Live);
            }
            finally { world.Dispose(); }
        }

        [Test]
        public void ResetRun_ClearsTheSavedMoney()
        {
            var save = new SaveData();
            save.currentRun.money = 700; save.currentRun.lifetimeMoney = 9000; save.currentRun.moneySpent = 800; save.currentRun.crewSeeded = true;
            PrestigeRunReset.ResetRun(save, 250);
            Assert.AreEqual(0d, save.currentRun.money);
            Assert.AreEqual(0d, save.currentRun.lifetimeMoney);
            Assert.AreEqual(0d, save.currentRun.moneySpent);
            Assert.IsFalse(save.currentRun.crewSeeded);
        }

        // ── Save ─────────────────────────────────────────────────────────────

        [Test]
        public void Save_RoundTripsTheMoneyFields_ThroughJson()
        {
            var run = new CurrentRunData();
            MoneyWallet.WriteSave(new CrewMoney { Money = 1234.5, Lifetime = 99999.25, Spent = 500, Seeded = 1 }, run);
            var back = JsonUtility.FromJson<CurrentRunData>(JsonUtility.ToJson(run));
            var m = new CrewMoney { Live = 1 };
            MoneyWallet.ApplySave(back, ref m);
            Assert.AreEqual(1234.5, m.Money, 1e-9);
            Assert.AreEqual(99999.25, m.Lifetime, 1e-9);
            Assert.AreEqual(500d, m.Spent, 1e-9);
            Assert.AreEqual(1, m.Seeded);
            Assert.AreEqual(1, m.Live, "loading never touches Live: the world rules set it");
        }

        [Test]
        public void Save_OldSaveWithoutTheFields_LoadsZero()
        {
            var back = JsonUtility.FromJson<CurrentRunData>("{\"baseCurrency\":42,\"totalEntropySpent\":7}");
            var m = new CrewMoney { Money = 5, Lifetime = 5, Spent = 5, Seeded = 1 };
            MoneyWallet.ApplySave(back, ref m);
            Assert.AreEqual(0d, m.Money);
            Assert.AreEqual(0d, m.Lifetime);
            Assert.AreEqual(0d, m.Spent);
            Assert.AreEqual(0, m.Seeded);
        }

        // ── The crew Demon pays money ────────────────────────────────────────

        [Test]
        public void CrewDemon_SellsForMoney_NotEntropy_AndStillLogsDeliveries()
        {
            var world = new World("CrewDemonTest");
            try
            {
                var em = world.EntityManager;
                var sim = world.CreateSystemManaged<SimulationSystemGroup>();
                sim.AddSystemToUpdateList(world.CreateSystem<EntropySinkSystem>());
                TestSystemOrder.Apply(sim, typeof(EntropySinkSystem));
                var p = em.CreateEntity();
                em.AddComponent<PlayerInventoryTag>(p);
                em.AddComponentData(p, new PlayerProgressData { BaseCurrency = 10 });
                using (var mq = em.CreateEntityQuery(ComponentType.ReadWrite<CrewMoney>()))
                {
                    Assert.IsFalse(mq.IsEmpty, "the sink system makes the CrewMoney singleton");
                    mq.SetSingleton(new CrewMoney { Live = 1 });
                }
                var sink = em.CreateEntity();
                em.AddComponent<EntropySinkTag>(sink);
                em.AddComponent<DemonTag>(sink);
                em.AddComponentData(sink, new BuildingData { IsActive = true });
                var buf = em.AddBuffer<BuildingInputSlot>(sink);
                buf.Add(new BuildingInputSlot { ItemID = 3, Quantity = 5 });

                world.Update();

                using var q = em.CreateEntityQuery(ComponentType.ReadOnly<CrewMoney>());
                var m = q.GetSingleton<CrewMoney>();
                // No price table in the test world: money value 0, so nothing is paid. Entropy must not move either.
                Assert.AreEqual(0d, m.Money);
                Assert.AreEqual(10L, em.GetComponentData<PlayerProgressData>(p).BaseCurrency, "entropy untouched while the crew world is live");
                using var dq = em.CreateEntityQuery(typeof(DemonDelivery));
                Assert.AreEqual(5, em.GetBuffer<DemonDelivery>(dq.GetSingletonEntity())[0].Quantity, "deliveries still logged for the world tasks");
            }
            finally { world.Dispose(); }
        }

        [Test]
        public void CrewDemon_PaysTheTablePriceInMoney_ForEachItem_AndCountsLifetime()
        {
            var world = new World("CrewDemonPriced");
            try
            {
                var em = world.EntityManager;
                var sim = world.CreateSystemManaged<SimulationSystemGroup>();
                sim.AddSystemToUpdateList(world.CreateSystem<EntropySinkSystem>());
                TestSystemOrder.Apply(sim, typeof(EntropySinkSystem));
                var p = em.CreateEntity();
                em.AddComponent<PlayerInventoryTag>(p);
                em.AddComponentData(p, new PlayerProgressData());
                using (var mq = em.CreateEntityQuery(ComponentType.ReadWrite<CrewMoney>()))
                    mq.SetSingleton(new CrewMoney { Live = 1 });
                var blob = TableWithMoney(3, 12.5f);
                var table = em.CreateEntity();
                em.AddComponentData(table, new ItemValueTable { Blob = blob });
                var sink = em.CreateEntity();
                em.AddComponent<EntropySinkTag>(sink);
                em.AddComponentData(sink, new BuildingData { IsActive = true });
                em.AddBuffer<BuildingInputSlot>(sink).Add(new BuildingInputSlot { ItemID = 3, Quantity = 4 });

                world.Update();

                using var q = em.CreateEntityQuery(ComponentType.ReadOnly<CrewMoney>());
                var m = q.GetSingleton<CrewMoney>();
                Assert.AreEqual(50d, m.Money, 1e-6);
                Assert.AreEqual(50d, m.Lifetime, 1e-6);
                Assert.AreEqual(0L, em.GetComponentData<PlayerProgressData>(p).BaseCurrency);
                blob.Dispose();
            }
            finally { world.Dispose(); }
        }

        [Test]
        public void ElsewhereTheDemonStillPaysEntropy()
        {
            var world = new World("PhysicsDemonTest");
            try
            {
                var em = world.EntityManager;
                var sim = world.CreateSystemManaged<SimulationSystemGroup>();
                sim.AddSystemToUpdateList(world.CreateSystem<EntropySinkSystem>());
                TestSystemOrder.Apply(sim, typeof(EntropySinkSystem));
                var p = em.CreateEntity();
                em.AddComponent<PlayerInventoryTag>(p);
                em.AddComponentData(p, new PlayerProgressData());
                var sink = em.CreateEntity();
                em.AddComponent<EntropySinkTag>(sink);
                em.AddComponentData(sink, new BuildingData { IsActive = true });
                em.AddBuffer<BuildingInputSlot>(sink).Add(new BuildingInputSlot { ItemID = 3, Quantity = 4 });
                world.Update();
                Assert.AreEqual(4L, em.GetComponentData<PlayerProgressData>(p).BaseCurrency, "1 each with no table");
                using var q = em.CreateEntityQuery(ComponentType.ReadOnly<CrewMoney>());
                Assert.AreEqual(0d, q.GetSingleton<CrewMoney>().Money);
            }
            finally { world.Dispose(); }
        }

        static BlobAssetReference<ItemValueBlob> TableWithMoney(int itemId, float price)
        {
            var b = new Unity.Entities.BlobBuilder(Unity.Collections.Allocator.Temp);
            ref var root = ref b.ConstructRoot<ItemValueBlob>();
            int n = itemId + 1;
            var starred = b.Allocate(ref root.Starred, n);
            var demon = b.Allocate(ref root.Demon, n);
            var money = b.Allocate(ref root.Money, n);
            for (int i = 0; i < n; i++) { starred[i] = 0; demon[i] = 1; money[i] = 0; }
            money[itemId] = price;
            var blob = b.CreateBlobAssetReference<ItemValueBlob>(Unity.Collections.Allocator.Persistent);
            b.Dispose();
            return blob;
        }

        // ── Data (scripts/crew_money.py) ─────────────────────────────────────

        [Test]
        public void MoneyValues_MatchTheFormula_ForAnOreAndATwoStepProduct()
        {
            var cfg = UnityEditor.AssetDatabase.LoadAssetAtPath<GameConfigSO>("Assets/Data/settings/game_config.asset");
            Assert.IsNotNull(cfg, "game config asset");
            Assert.AreEqual(100_000f, cfg.crewMoneyScale);
            Assert.AreEqual(0.3f, cfg.crewDepthBonus, 1e-6);
            Assert.AreEqual(5000, cfg.crewSeedGrant);   // C10b: the opening table
            Assert.AreEqual(3000f, cfg.crewPrestigeConv);

            var hematite = Resources.Load<ItemSO>("Items/hematite");
            var steel = Resources.Load<ItemSO>("Items/steel");
            Assert.IsNotNull(hematite); Assert.IsNotNull(steel);
            // depth 0: base / scale.   steel = 1 pig iron (3 iron oxide (hematite x2, depth 1) + coal: depth 2): depth 3.
            Assert.AreEqual(hematite.baseSellValue / cfg.crewMoneyScale, hematite.moneyValue, 1e-3f);
            Assert.AreEqual(steel.baseSellValue / cfg.crewMoneyScale * Mathf.Pow(1.3f, 3), steel.moneyValue, 0.01f);
            Assert.AreEqual(34.8f, hematite.moneyValue, 0.01f);
            Assert.AreEqual(1821.31f, steel.moneyValue, 0.05f);
        }

        [Test]
        public void ResearchAndBuildingMoneyCosts_AreWritten()
        {
            var research = Resources.Load<ResearchDatabaseSO>("ResearchDatabase").allResearch.Where(r => r != null).ToArray();
            // The sim starts with Ore Prospecting done: free here, and Base Metals is the first paid research.
            Assert.AreEqual(0L, research.Single(r => r.id == "ore_prospecting").moneyCost);
            var first = research.Single(r => r.id == "base_metals");
            Assert.AreEqual(5_830_000_000L, first.costBaseCurrency, "the list price (net worth, prestige) is unchanged");
            Assert.AreEqual(500L, first.moneyCost, "C10b: the opening's own price (CrewOpeningTests)");
            var steel = research.Single(r => r.id == "steelmaking");
            Assert.AreEqual(steel.costBaseCurrency / 100_000L, steel.moneyCost, "later research: cost / scale");
            foreach (var r in research.Where(ResearchService.IsCrewResearch))
                if (r.id != "ore_prospecting") Assert.Greater(r.moneyCost, 0, r.id);
            Assert.AreEqual(0L, research.Single(r => r.id == "automation_i").moneyCost, "other worlds' research has none");

            var buildings = Resources.Load<BuildingDatabaseSO>("BuildingDatabase").allBuildings.Where(b => b != null).ToArray();
            Assert.AreEqual(300, buildings.Single(b => b.id == "metal_harvester").moneyCost);
            Assert.AreEqual(1500, buildings.Single(b => b.id == "roaster").moneyCost);
            Assert.AreEqual(3000, buildings.Single(b => b.id == "blast_furnace").moneyCost);
            Assert.AreEqual(4000, buildings.Single(b => b.id == "rolling_mill").moneyCost);
            Assert.AreEqual(6000, buildings.Single(b => b.id == "electrolysis_cell").moneyCost);
            Assert.AreEqual(15000, buildings.Single(b => b.id == "alloy_forge").moneyCost);
            Assert.AreEqual(20000, buildings.Single(b => b.id == "fab").moneyCost);
            Assert.AreEqual(30000, buildings.Single(b => b.id == "assembly_line").moneyCost);
            Assert.AreEqual(50000, buildings.Single(b => b.id == "clean_room").moneyCost);
            Assert.AreEqual(80000, buildings.Single(b => b.id == "antimatter_lab").moneyCost);
        }

        [Test]
        public void ResearchCurrency_FollowsTheResearchWorld_NotTheLiveWorld()
        {
            var research = Resources.Load<ResearchDatabaseSO>("ResearchDatabase").allResearch.Where(r => r != null).ToArray();
            Assert.IsTrue(ResearchService.IsCrewResearch(research.Single(r => r.id == "base_metals")));
            Assert.IsTrue(ResearchService.IsCrewResearch(research.Single(r => r.id == "grid_expansion_engineering_1")));
            // Physics research stays on entropy even when bought while the crew world is live (it was nearly free in $).
            Assert.IsFalse(ResearchService.IsCrewResearch(research.Single(r => r.id == "automation_i")));
            Assert.IsFalse(ResearchService.IsCrewResearch(null));
        }

        [Test]
        public void ResearchEffectiveMoneyCost_AppliesTheMemoryResonanceDiscountLikeEntropy()
        {
            Assert.AreEqual(58_300L, ResearchCost.Effective(58_300, 0f));
            Assert.AreEqual(43_725L, ResearchCost.Effective(58_300, 0.25f));
        }

        [Test]
        public void MoneyFormat_UsesADollarPrefixAndTheShortNumber()
        {
            Assert.AreEqual("$300", MoneyFormat.Format(300L));
            Assert.AreEqual("$58.3k", MoneyFormat.Format(58_300L));
            Assert.AreEqual("$1.3M", MoneyFormat.Format(1_330_000d));
            Assert.AreEqual("$0", MoneyFormat.Format(-5d));
        }

        [Test]
        public void Demolish_MoneySpent_IsThePlacementPricePlusUpgradesInDollars()
        {
            var so = ScriptableObject.CreateInstance<BuildingSO>();
            try
            {
                so.moneyCost = 300; so.entropyCost = 20_000;
                so.upgradeLevels = new[] { new BuildingUpgradeLevel { level = 2, costBaseCurrency = 1_000_000 } };
                Assert.AreEqual(300L, DemolishRefund.MoneySpent(so, 1, 1, 1, 0f));
                Assert.AreEqual(310L, DemolishRefund.MoneySpent(so, 2, 1, 1, 0f), "an entropy upgrade price / scale = $10");
                Assert.AreEqual(210L + 10L, DemolishRefund.MoneySpent(so, 2, 1, 1, 0.3f), 1L, "cost reduction trims the placement only");
            }
            finally { UnityEngine.Object.DestroyImmediate(so); }
        }
    }
}
