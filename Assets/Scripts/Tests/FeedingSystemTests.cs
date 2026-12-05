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
        public void ABuildingSwitchedOff_IsNotFed_AndItsShareGoesToTheOthers()
        {
            var pool = Building(5, 5);
            var on   = Building(6, 5, reach: 4, eats: Glucose);
            var off  = Building(4, 5, reach: 4, eats: Glucose);
            Assert.IsTrue(HUDBuildingInspectorSubController.ApplyInputOn(_em, off, on: false));
            Make(pool, Glucose, 6); Tick();
            Assert.AreEqual(0, Eaten(off, Glucose));
            Assert.AreEqual(6, Eaten(on, Glucose));

            Assert.IsTrue(HUDBuildingInspectorSubController.ApplyInputOn(_em, off, on: true));
            Assert.IsFalse(HUDBuildingInspectorSubController.ApplyInputOn(_em, off, on: true), "already on: no change");
            Make(pool, Glucose, 2); Tick();
            Assert.AreEqual(1, Eaten(off, Glucose), "switched back on, it is fed again");
        }

        [Test]
        public void Offline_ABuildingSwitchedOff_IsNotFed()
        {
            var snap = Offline(At(1, 0), new BuildingSaveData { buildingId = 2, position = new[] { 1, 0 }, inputOff = true });
            Assert.AreEqual(0f, Rate(snap, Carb), 1e-3f, "the off maker gets no glucose, so makes nothing");
            Assert.AreEqual(1f, Rate(snap, Glucose), 1e-3f, "the pool's glucose is all spare");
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

        // ── ATP ─────────────────────────────────────────────────────────────

        AtpPool Pool
        {
            get { using var q = _em.CreateEntityQuery(typeof(AtpPool)); return q.GetSingleton<AtpPool>(); }
            set { using var q = _em.CreateEntityQuery(typeof(AtpPool)); q.SetSingleton(value); }
        }

        Entity Asker(int needs, uint ticket = 0)
        {
            var e = _em.CreateEntity();
            _em.AddComponentData(e, new LivingBuilding { AtpPerCraft = needs, Wants = 1, Ticket = ticket });
            return e;
        }

        [Test]
        public void Atp_OldestAskIsServedInFullFirst()
        {
            var atp = _world.CreateSystem<AtpSystem>();
            Pool = new AtpPool { Floating = 4, LastTicket = 9 };
            var late  = Asker(2, ticket: 9);
            var first = Asker(3, ticket: 5);
            atp.Update(_world.Unmanaged);
            Assert.AreEqual(3, _em.GetComponentData<LivingBuilding>(first).Atp);
            Assert.AreEqual(1, _em.GetComponentData<LivingBuilding>(late).Atp);
            Assert.AreEqual(0, Pool.Floating);
            Assert.AreEqual(1, Pool.Waiting);
        }

        [Test]
        public void Atp_HarvestersStopAtTheCap_WhichResearchRaises()
        {
            var atp = _world.CreateSystem<AtpSystem>();
            var spring = _em.CreateEntity();
            _em.AddComponentData(spring, new AtpSource { PerRate = 600f });
            _em.AddComponentData(spring, new CollectorData { OutputRate = 2f });   // 20 a second
            void Run() { _world.SetTime(new Unity.Core.TimeData(0, 1f)); atp.Update(_world.Unmanaged); }
            Run();
            Assert.AreEqual(AtpPool.BaseCap, Pool.Floating);
            _em.AddComponentData(_em.CreateEntity(), new ResearchEffects { ExtraAtp = 5 });
            Run();
            Assert.AreEqual(AtpPool.BaseCap + 5, Pool.Floating);
        }

        [Test]
        public void Atp_ACraftWaitsForIt_AndUsesItUp()
        {
            var production = _world.CreateSystem<ProductionSystem>();
            _em.AddComponentData(_em.CreateEntity(), new ActiveWorldRules { LivingWorld = 1 });
            var e = Building(5, 5, reach: 4, eats: Glucose);
            _em.SetComponentData(e, new LivingBuilding { AtpPerCraft = 1 });
            _em.AddComponentData(e, new BuildingData { IsActive = true, ProductionSpeed = 1f });
            _em.AddComponentData(e, new RecipeProcessData { RecipeID = 1, CraftTime = 1f });
            _em.AddBuffer<RecipeOutputSlot>(e).Add(new RecipeOutputSlot { ItemID = Carb, Quantity = 1 });
            _em.GetBuffer<BuildingInputSlot>(e).Add(new BuildingInputSlot { ItemID = Glucose, Quantity = 5 });
            void Run() { _world.SetTime(new Unity.Core.TimeData(0, 2f)); production.Update(_world.Unmanaged); }
            int Made() => _em.GetBuffer<BuildingOutputSlot>(e).Length;

            Run();
            Assert.AreEqual(0, Made());
            var cell = _em.GetComponentData<LivingBuilding>(e);
            Assert.AreEqual(1, cell.Wants, "it asks once its ingredients are ready");
            cell.Atp = 1;
            _em.SetComponentData(e, cell);
            Run();
            Assert.AreEqual(1, Made());
            Assert.AreEqual(0, _em.GetComponentData<LivingBuilding>(e).Atp);
        }

        // ── Offline ─────────────────────────────────────────────────────────

        // Buildings: 1 = pool (1 glucose/s), 2 = maker (2 glucose -> 1 carb each second), 9 = Demon.
        static IdleCollectionSnapshot Offline(params BuildingSaveData[] buildings) => Offline(null, buildings);
        static IdleCollectionSnapshot Offline(System.Func<BuildingSaveData, float> atp, params BuildingSaveData[] buildings) => LivingIdleAnalyzer.BuildSnapshot(
            new GridSaveData { buildings = new List<BuildingSaveData>(buildings) },
            id => id == 1, id => id == 9, _ => Vector2Int.one, b => b.buildingId == 2 ? 4f : 0f,
            (id, _) => id == 1 ? Glucose : Carb, _ => 1f, item => item == Carb ? 10f : 1f,
            (id, _) => id != 2 ? default : new IdleRecipeInfo
            {
                Valid = true, OutputItemId = Carb, OutputQuantity = 1, CraftTimeSeconds = 1f,
                InputItemIds = new[] { Glucose }, InputQuantities = new[] { 2 },
            }, 1f, "", getAtp: atp, isLifeForm: id => id == Carb);

        static BuildingSaveData At(int id, int x, bool keep = false) =>
            new() { buildingId = id, position = new[] { x, 0 }, keepOutput = keep };

        [Test]
        public void Offline_CountsLifeFormsMade_OneEntryPerForm()
        {
            var s = Offline(At(1, 0), At(2, 1), At(2, 2));
            Assert.AreEqual(1, s.lifeForms.Count);
            Assert.AreEqual(Carb, s.lifeForms[0].itemId);
            Assert.AreEqual(Rate(s, Carb), s.lifeForms[0].itemsPerSecond, 1e-3f, "nothing eats it here, so all of it is spare");
        }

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
        public void Offline_ShortOfAtp_BusyBuildingsCraftEquallyOften_AndSpringsMakeNoItems()
        {
            // Makers take 2 ATP a craft. The building at x = 8 is a harvester on an ATP Spring.
            IdleCollectionSnapshot Run(float atpPerSecond) => Offline(
                b => b.position[0] == 8 ? atpPerSecond : b.buildingId == 2 ? -2f : 0f,
                At(1, 0), At(1, 1), At(2, 2), At(1, 8));
            Assert.AreEqual(1f,   Rate(Run(2f), Carb), 1e-2f);
            Assert.AreEqual(0.5f, Rate(Run(1f), Carb), 1e-2f);
            Assert.AreEqual(1f,   Rate(Run(1f), Glucose), 1e-2f, "two pools make glucose, half is eaten");
            Assert.AreEqual(0f,   Rate(Offline(b => b.buildingId == 2 ? -2f : 0f, At(1, 0), At(1, 1), At(2, 2)), Carb), 1e-3f, "no ATP");

            // A maker short of food (0.5/s at most) leaves its share of the ATP to the other.
            var mixed = Offline(b => b.position[0] == 8 ? 1.2f : b.buildingId == 2 ? -1f : 0f,
                At(1, 0), At(1, 1), At(2, 2), At(1, 20), At(2, 21), At(1, 8));
            Assert.AreEqual(1.2f, Rate(mixed, Carb), 1e-2f, "0.5 from the hungry one, 0.7 from the other");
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
