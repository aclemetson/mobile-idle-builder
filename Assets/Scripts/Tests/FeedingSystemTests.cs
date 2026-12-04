using System.Collections.Generic;
using NUnit.Framework;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>Living worlds (Biology): who feeds whom, what is sold or kept, and that offline earnings match.</summary>
    public class FeedingSystemTests
    {
        const int Glucose = 1, Carb = 2;

        World         _world;
        EntityManager _em;
        SystemHandle  _feeding;
        Entity        _demon, _inventory;

        [SetUp]
        public void SetUp()
        {
            _world   = new World("FeedingTests");
            _em      = _world.EntityManager;
            _feeding = _world.CreateSystem<FeedingSystem>();
            _demon   = _em.CreateEntity(typeof(DemonTag), typeof(EntropySinkTag));
            _em.AddComponentData(_demon, new BuildingData { IsActive = true });
            _em.AddBuffer<BuildingInputSlot>(_demon);
            _inventory = _em.CreateEntity(typeof(PlayerInventoryTag));
            _em.AddBuffer<InventorySlot>(_inventory);
        }

        [TearDown] public void TearDown() => _world.Dispose();

        Entity Building(int x, int y, float reach = 0f, int eats = -1, int cap = 100, bool keep = false)
        {
            var e = _em.CreateEntity();
            _em.AddComponentData(e, new GridPosition { Cell = new int2(x, y) });
            _em.AddComponentData(e, new LivingBuilding { Reach = reach, Keep = (byte)(keep ? 1 : 0) });
            _em.AddComponentData(e, new BuildingInventoryConfig { InputCapacity = cap, OutputCapacity = 100 });
            _em.AddBuffer<BuildingInputSlot>(e);
            _em.AddBuffer<BuildingOutputSlot>(e);
            var recipe = _em.AddBuffer<RecipeInputSlot>(e);
            if (eats >= 0) recipe.Add(new RecipeInputSlot { ItemID = eats, Quantity = 1 });
            return e;
        }

        void Make(Entity e, int item, int qty) =>
            SlotBufferUtils.AddToOutputBuffer(_em.GetBuffer<BuildingOutputSlot>(e), item, qty);
        int Eaten(Entity e, int item) => SlotBufferUtils.CountInInputBuffer(_em.GetBuffer<BuildingInputSlot>(e), item);
        void Tick() { _feeding.Update(_world.Unmanaged); _em.CompleteAllTrackedJobs(); }

        [Test]
        public void AScarceItem_IsSharedInTurns()
        {
            var pool = Building(5, 5);
            var a = Building(6, 5, reach: 4, eats: Glucose);
            var b = Building(4, 5, reach: 4, eats: Glucose);
            for (int i = 0; i < 10; i++) { Make(pool, Glucose, 1); Tick(); }
            Assert.AreEqual(5, Eaten(a, Glucose));
            Assert.AreEqual(5, Eaten(b, Glucose));
        }

        [Test]
        public void OnlyBuildingsInReach_WithRoom_AreFed_AndTheRestIsSold()
        {
            var pool = Building(5, 5);
            var near = Building(9, 5, reach: 4, eats: Glucose, cap: 3);
            var far  = Building(5, 12, reach: 4, eats: Glucose);
            var other = Building(6, 6, reach: 4, eats: Carb);
            Make(pool, Glucose, 10);
            Tick();
            Assert.AreEqual(3, Eaten(near, Glucose));
            Assert.AreEqual(0, Eaten(far, Glucose));
            Assert.AreEqual(0, Eaten(other, Glucose));
            Assert.AreEqual(7, Eaten(_demon, Glucose), "what nobody needs goes to the Demon");
            Assert.AreEqual(0, _em.GetBuffer<BuildingOutputSlot>(pool).Length);
        }

        [Test]
        public void AMovedBuilding_IsFedFromItsNewPlace()
        {
            var pool  = Building(5, 5);
            var eater = Building(20, 20, reach: 4, eats: Glucose);
            Make(pool, Glucose, 1); Tick();
            Assert.AreEqual(0, Eaten(eater, Glucose));
            _em.SetComponentData(eater, new GridPosition { Cell = new int2(6, 5) });
            Make(pool, Glucose, 1); Tick();
            Assert.AreEqual(1, Eaten(eater, Glucose));
        }

        [Test]
        public void Keep_FeedsFirst_ThenFillsTheInventory()
        {
            var pool  = Building(5, 5, keep: true);
            var eater = Building(6, 5, reach: 4, eats: Glucose, cap: 2);
            Make(pool, Glucose, 5); Tick();
            Assert.AreEqual(2, Eaten(eater, Glucose));
            Assert.AreEqual(0, Eaten(_demon, Glucose));
            Assert.AreEqual(3, SlotBufferUtils.CountInInventory(_em.GetBuffer<InventorySlot>(_inventory), Glucose));
        }

        [Test]
        public void Reach_MatchesThePowerRing([Values(1f, 3f, 4f)] float reach)
        {
            for (int x = -8; x <= 8; x++)
            for (int y = -8; y <= 8; y++)
            for (int size = 1; size <= 3; size++)
                Assert.AreEqual(
                    PowerCoverageMath.FootprintWithinRadius(0, 0, size - 1, size - 1, x, y, x, y, reach),
                    FeedingSystem.InReach(new int4(0, 0, size - 1, size - 1), reach, new int4(x, y, x, y)), $"({x},{y}) size {size}");
        }

        // ── Energy ──────────────────────────────────────────────────────────

        [Test]
        public void Energy_AddsUpSourcesAndWorkingBuildings()
        {
            var system = _world.CreateSystem<LivingEnergySystem>();
            var spring = _em.CreateEntity();
            _em.AddComponentData(spring, new EnergySource { PerRate = 10f });
            _em.AddComponentData(spring, new CollectorData { OutputRate = 0.5f });
            foreach (int recipe in new[] { 1, 2, -1 })
            {
                var e = _em.CreateEntity();
                _em.AddComponentData(e, new LivingBuilding { EnergyUse = 5f });
                _em.AddComponentData(e, new RecipeProcessData { RecipeID = recipe });
            }
            system.Update(_world.Unmanaged);
            using var query = _em.CreateEntityQuery(typeof(LivingEnergy));
            var energy = query.GetSingleton<LivingEnergy>();
            Assert.AreEqual(5f, energy.Supply);
            Assert.AreEqual(10f, energy.Draw, "a building without a recipe uses none");
            Assert.AreEqual(0.5f, energy.Ratio);
            Assert.AreEqual(1f, LivingEnergy.RatioOf(0f, 0f), "nothing needs energy yet");
        }

        // ── Offline ─────────────────────────────────────────────────────────

        // Buildings: 1 = pool (1 glucose/s), 2 = maker (2 glucose -> 1 carb each second), 9 = Demon.
        static IdleCollectionSnapshot Offline(params BuildingSaveData[] buildings) => Offline(null, buildings);
        static IdleCollectionSnapshot Offline(System.Func<BuildingSaveData, float> energy, params BuildingSaveData[] buildings) => LivingIdleAnalyzer.BuildSnapshot(
            new GridSaveData { buildings = new List<BuildingSaveData>(buildings) },
            id => id == 1, id => id == 9, _ => Vector2Int.one, id => id == 2 ? 4f : 0f,
            (id, _) => id == 1 ? Glucose : Carb, _ => 1f, item => item == Carb ? 10f : 1f,
            (id, _) => id != 2 ? default : new IdleRecipeInfo
            {
                Valid = true, OutputItemId = Carb, OutputQuantity = 1, CraftTimeSeconds = 1f,
                InputItemIds = new[] { Glucose }, InputQuantities = new[] { 2 },
            }, 1f, "", getEnergy: energy);

        static BuildingSaveData At(int id, int x, bool keep = false) =>
            new() { buildingId = id, position = new[] { x, 0 }, keepOutput = keep };

        static float Rate(IdleCollectionSnapshot s, int item)
        {
            float r = 0f;
            foreach (var c in s.chains) if (c.itemId == item) r += c.itemsPerSecond;
            return r;
        }

        [Test]
        public void Offline_AShortBuildingRunsAtWhatItGets_AndEatersShareAPool()
        {
            var one = Offline(At(1, 0), At(2, 1));
            Assert.AreEqual(0.5f, Rate(one, Carb), 1e-3f);
            Assert.AreEqual(0f, Rate(one, Glucose), 1e-3f);
            var two = Offline(At(1, 0), At(2, 1), At(2, 2));
            Assert.AreEqual(0.5f, Rate(two, Carb), 1e-3f, "two makers share one pool");
        }

        [Test]
        public void Offline_ShortOfEnergy_CraftersSlowDown_AndSpringsMakeNoItems()
        {
            // Two pools feed the maker in full. The building at x = 3 is a spring that gives energy.
            float Energy(BuildingSaveData b, float gives) => b.position[0] == 3 ? gives : b.buildingId == 2 ? -10f : 0f;
            IdleCollectionSnapshot Run(float gives) => Offline(b => Energy(b, gives), At(1, 0), At(1, 1), At(2, 2), At(1, 3));
            Assert.AreEqual(1f,   Rate(Run(10f), Carb), 1e-3f);
            Assert.AreEqual(0.5f, Rate(Run(5f), Carb), 1e-3f);
            Assert.AreEqual(1f,   Rate(Run(5f), Glucose), 1e-3f, "two pools make glucose, one is eaten");
        }

        [Test]
        public void Offline_SpareItemsAreSold_OrKept_AndOutOfReachIsNotFed()
        {
            var s = Offline(At(1, 0), At(1, 1), At(1, 2), At(2, 3));
            Assert.AreEqual(1f, Rate(s, Carb), 1e-3f);
            Assert.AreEqual(1f, Rate(s, Glucose), 1e-3f, "three pools, one maker that eats two");
            Assert.IsTrue(s.chains.TrueForAll(c => c.endsAtEntropySink && !c.notDelivered));

            var far = Offline(At(1, 0, keep: true), At(2, 12));
            Assert.AreEqual(0f, Rate(far, Carb), 1e-3f);
            Assert.AreEqual(1, far.chains.Count);
            Assert.IsFalse(far.chains[0].endsAtEntropySink, "kept items go to the inventory");
        }
    }
}
