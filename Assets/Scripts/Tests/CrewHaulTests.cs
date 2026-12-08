using System;
using System.Collections.Generic;
using System.Linq;
using MobileIdleBuilder.Crew;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// C4b: transporters and the job board replace belts. <see cref="CrewJobBoard"/> (pure), <see cref="CrewHauler"/> in an ECS
    /// world without the scene (the arrival is simulated: the move system is not in the test world), belts off in the crew world,
    /// the reset version 2 and the haul in the save. The data tests need Import Game Data to have run.
    /// </summary>
    [TestFixture]
    public class CrewHaulTests
    {
        static readonly CrewConfig Cfg = CrewConfig.Default;

        // ── The job board (pure) ─────────────────────────────────────────────

        const int Ore = 101, Oxide = 102;

        static CrewBoardBuilding Bld(int key, int x, int y, bool running = false, int outCap = 20) =>
            new CrewBoardBuilding { Key = key, SpotX = x, SpotY = y, Running = running, OutputCapacity = outCap };

        static CrewBoardBuilding Source(int key, int x, int y, int item, int stock, int outCap = 20)
        {
            var b = Bld(key, x, y, false, outCap);
            b.Out[item] = stock;
            return b;
        }

        static CrewBoardBuilding Consumer(int key, int x, int y, int item, int recipeQty, int have = 0, bool running = true)
        {
            var b = Bld(key, x, y, running);
            b.Inputs.Add(new CrewBoardInput { Item = item, RecipeQty = recipeQty, Have = have });
            return b;
        }

        static CrewBoardWorker Worker(int id, int x, int y, int level = 1) => new CrewBoardWorker { Id = id, X = x, Y = y, Level = level };

        static List<CrewHaulPlan> Plan(CrewBoardBuilding[] b, params CrewBoardWorker[] w) => CrewJobBoard.Plan(b, w, Cfg);

        [Test]
        public void Need_IsMaxOfBufferAndTwiceTheRecipe_MinusStockAndIncoming()
        {
            // recipe 3 -> max(5, 6) = 6; recipe 1 -> max(5, 2) = 5
            var src = Source(1, 0, 0, Ore, 100);
            var big = Consumer(2, 5, 0, Ore, 3);
            var p = Plan(new[] { src, big }, Worker(1, 0, 0));
            Assert.AreEqual(1, p.Count);
            Assert.AreEqual(6, p[0].Qty, "max(5, 2 x 3) = 6, cart 8");

            var small = Consumer(2, 5, 0, Ore, 1);
            Assert.AreEqual(5, Plan(new[] { src, small }, Worker(1, 0, 0))[0].Qty, "max(5, 2 x 1) = 5");

            var stocked = Consumer(2, 5, 0, Ore, 3, have: 2);
            Assert.AreEqual(4, Plan(new[] { src, stocked }, Worker(1, 0, 0))[0].Qty, "minus the 2 already held");

            var booked = Consumer(2, 5, 0, Ore, 3);
            booked.Incoming[Ore] = 2;
            Assert.AreEqual(4, Plan(new[] { src, booked }, Worker(1, 0, 0))[0].Qty, "minus the 2 already on their way");

            var full = Consumer(2, 5, 0, Ore, 3, have: 6);
            Assert.IsEmpty(Plan(new[] { src, full }, Worker(1, 0, 0)), "stocked to its need: nothing to carry");
            Assert.AreEqual(5, CrewJobBoard.NeedOf(Cfg, new CrewBoardInput { Item = Ore, RecipeQty = 1 }, 0));
        }

        [Test]
        public void AnUnstaffedBuilding_HasNoNeeds()
        {
            var src = Source(1, 0, 0, Ore, 100, outCap: 0);   // no surplus either
            var idleOne = Consumer(2, 5, 0, Ore, 2, running: false);
            Assert.IsEmpty(Plan(new[] { src, idleOne }, Worker(1, 0, 0)));
        }

        [Test]
        public void Harvesters_HaveNoNeeds()
        {
            var harvester = Bld(2, 5, 0, running: true);   // staffed, but nothing to feed it
            var src = Source(1, 0, 0, Ore, 3, outCap: 0);
            Assert.IsEmpty(Plan(new[] { src, harvester }, Worker(1, 0, 0)));
        }

        [Test]
        public void InputsComeBeforeSurplus()
        {
            // One transporter. A has 8 of Oxide to sell (surplus, Demon is near); B is short of Ore. The need is served.
            var sellable = Source(1, 0, 0, Oxide, 8);
            var oreSource = Source(2, 9, 0, Ore, 20);
            var consumer = Consumer(3, 10, 0, Ore, 3);
            var demon = Bld(4, 1, 0); demon.IsDemon = true;
            var p = Plan(new[] { sellable, oreSource, consumer, demon }, Worker(1, 0, 0));
            Assert.AreEqual(1, p.Count);
            Assert.AreEqual(CrewJobBoard.PrioInput, p[0].Priority);
            Assert.AreEqual(3, p[0].Dest);

            // Two transporters: the second one sells the surplus.
            p = Plan(new[] { sellable, oreSource, consumer, demon }, Worker(1, 0, 0), Worker(2, 0, 0));
            Assert.AreEqual(2, p.Count);
            Assert.AreEqual(CrewJobBoard.PrioInput, p[0].Priority);
            Assert.AreEqual(CrewJobBoard.PrioSurplus, p[1].Priority);
            Assert.AreEqual(4, p[1].Dest, "the Demon");
        }

        [Test]
        public void TheNearestSourceWins_ThenTheNearestIdleTransporterToIt()
        {
            var near = Source(1, 2, 0, Ore, 20);
            var far = Source(2, 12, 0, Ore, 20);
            var consumer = Consumer(3, 0, 0, Ore, 3);
            // w1 is next to the far source, w2 is next to the near one; the source is chosen first, then its nearest worker.
            var p = Plan(new[] { far, near, consumer }, Worker(1, 12, 1), Worker(2, 2, 1));
            Assert.AreEqual(1, p.Count);
            Assert.AreEqual(1, p[0].Source, "nearest source to the consumer");
            Assert.AreEqual(2, p[0].WorkerId, "nearest transporter to that source");
        }

        [Test]
        public void Quantity_IsCappedByCart_Need_AndFreeStock()
        {
            var consumerBig = Consumer(3, 5, 0, Ore, 15);   // need 30
            Assert.AreEqual(8, Plan(new[] { Source(1, 0, 0, Ore, 100), consumerBig }, Worker(1, 0, 0))[0].Qty, "the cart (8)");
            var consumerSmall = Consumer(3, 5, 0, Ore, 3, have: 3);   // need 3
            Assert.AreEqual(3, Plan(new[] { Source(1, 0, 0, Ore, 100), consumerSmall }, Worker(1, 0, 0))[0].Qty, "the need left");
            Assert.AreEqual(2, Plan(new[] { Source(1, 0, 0, Ore, 2), Consumer(3, 5, 0, Ore, 3) }, Worker(1, 0, 0))[0].Qty, "the free stock");
        }

        [Test]
        public void Reservations_StopADoubleBooking()
        {
            var src = Source(1, 0, 0, Ore, 10);
            var a = Consumer(2, 5, 0, Ore, 3);   // need 6
            var b = Consumer(3, 6, 0, Ore, 3);   // need 6
            var p = Plan(new[] { src, a, b }, Worker(1, 0, 0), Worker(2, 0, 0), Worker(3, 0, 0));
            Assert.AreEqual(2, p.Count, "only 10 in stock: the third transporter finds nothing");
            Assert.AreEqual(10, p.Sum(x => x.Qty), "never more than the stock");
            Assert.AreEqual(6, p[0].Qty);
            Assert.AreEqual(4, p[1].Qty, "the second one gets what is left after the first one's reservation");

            // A reservation already on the source (a transporter on its way to it) counts too.
            src.Outgoing[Ore] = 10;
            Assert.IsEmpty(Plan(new[] { src, a, b }, Worker(1, 0, 0)), "all of it is promised");
        }

        [Test]
        public void Surplus_GoesToTheDemon_OnceFreeStockReachesMinOfCartAndHalfTheCapacity()
        {
            var demon = Bld(9, 8, 0); demon.IsDemon = true;
            Assert.IsEmpty(Plan(new[] { Source(1, 0, 0, Oxide, 7, outCap: 20), demon }, Worker(1, 0, 0)), "7 < min(8, 10)");
            var p = Plan(new[] { Source(1, 0, 0, Oxide, 8, outCap: 20), demon }, Worker(1, 0, 0));
            Assert.AreEqual(1, p.Count);
            Assert.AreEqual(9, p[0].Dest);
            Assert.AreEqual(8, p[0].Qty);
            Assert.AreEqual(CrewJobBoard.PrioSurplus, p[0].Priority);

            Assert.AreEqual(5, Plan(new[] { Source(1, 0, 0, Oxide, 5, outCap: 10), demon }, Worker(1, 0, 0))[0].Qty, "half of a 10-item output is 5");
            Assert.IsEmpty(Plan(new[] { Source(1, 0, 0, Oxide, 20) }, Worker(1, 0, 0)), "no Demon: nowhere to sell it");
            var reserved = Source(1, 0, 0, Oxide, 8);
            reserved.Outgoing[Oxide] = 2;
            Assert.IsEmpty(Plan(new[] { reserved, demon }, Worker(1, 0, 0)), "free stock is output minus reservations: 6 < 8");
        }

        [Test]
        public void Promotion_RaisesTheCart()
        {
            var src = Source(1, 0, 0, Ore, 100);
            var consumer = Consumer(2, 5, 0, Ore, 15);   // need 30
            Assert.AreEqual(8, Plan(new[] { src, consumer }, Worker(1, 0, 0, level: 1))[0].Qty);
            Assert.AreEqual(24, Plan(new[] { src, consumer }, Worker(1, 0, 0, level: 3))[0].Qty, "round(8 x 3)");
            Assert.AreEqual(40, CrewJobBoard.Capacity(Cfg, 5));
            Assert.AreEqual(8, CrewJobBoard.Capacity(Cfg, 1));
        }

        [Test]
        public void ASourceNobodyCanWalkTo_IsSkipped()
        {
            var far = Source(1, 2, 0, Ore, 20);
            var reachable = Source(2, 12, 0, Ore, 20);
            var consumer = Consumer(3, 10, 0, Ore, 3);
            // cells with x < 5 are cut off from the rest
            int Dist(int ax, int ay, int bx, int by) => (ax < 5) != (bx < 5) ? CrewJobBoard.Unreachable : CrewJobBoard.Manhattan(ax, ay, bx, by);
            var p = CrewJobBoard.Plan(new[] { far, reachable, consumer }, new[] { Worker(1, 10, 1) }, Cfg, Dist);
            Assert.AreEqual(2, p[0].Source);
            Assert.IsEmpty(CrewJobBoard.Plan(new[] { far, consumer }, new[] { Worker(1, 10, 1) }, Cfg, Dist), "the only source is cut off");
            Assert.IsEmpty(CrewJobBoard.Plan(new[] { reachable, consumer }, new[] { Worker(1, 1, 1) }, Cfg, Dist), "the only transporter is cut off");
        }

        // ── The hauler, in an ECS world ──────────────────────────────────────

        sealed class Def { public Entity E; public int Key; public bool Recipe, Running, Demon; public CrewPriority Prio; }

        sealed class Rig : IDisposable
        {
            public World World = new World("CrewHaulTest");
            public EntityManager Em;
            public CrewFlowFieldCache Cache;
            public CrewAgentSync Sync;
            public CrewHauler Hauler;
            public CrewConfig Cfg = CrewConfig.Default;
            public readonly Vector2Int Spawn = new Vector2Int(10, 3);
            public readonly List<CrewWorkerSaveData> Roster = new List<CrewWorkerSaveData>();
            public readonly List<CrewBuildingInfo> Infos = new List<CrewBuildingInfo>();
            public readonly List<Def> Defs = new List<Def>();
            public int Hematite, Steel;

            public Rig(int size = 20)
            {
                Em = World.EntityManager;
                Cache = new CrewFlowFieldCache(size, size, 64);
                Sync = new CrewAgentSync(Em);
                Hauler = new CrewHauler(Em, Sync);
                var hem = Resources.Load<ItemSO>("Items/hematite");
                var stl = Resources.Load<ItemSO>("Items/steel");
                Assert.IsNotNull(hem); Assert.IsNotNull(stl);
                Hematite = hem.itemId; Steel = stl.itemId;
            }

            Def Add(int x, int y, bool recipe = false, bool running = false, bool demon = false)
            {
                var e = Em.CreateEntity();
                Em.AddComponentData(e, new BuildingInventoryConfig { OutputCapacity = 20, InputCapacity = 20 });
                Em.AddBuffer<BuildingInputSlot>(e);
                Em.AddBuffer<BuildingOutputSlot>(e);
                if (recipe) Em.AddBuffer<RecipeInputSlot>(e);
                if (demon)
                {
                    Em.AddComponent<EntropySinkTag>(e);
                    Em.AddComponentData(e, new BuildingData { IsActive = true });
                }
                Cache.SetBlocked(x, y, true);
                var info = new CrewBuildingInfo { PosKey = CrewRules.PosKey(x, y), Box = new CrewBox(x, y, 1, 1) };
                Infos.Add(info);
                var d = new Def { E = e, Key = info.PosKey, Recipe = recipe, Running = running, Demon = demon };
                Defs.Add(d);
                return d;
            }

            public Def Harvester(int x, int y, int stock)
            {
                var d = Add(x, y);
                if (stock > 0) Em.GetBuffer<BuildingOutputSlot>(d.E).Add(new BuildingOutputSlot { ItemID = Hematite, Quantity = stock });
                return d;
            }

            public Def Roaster(int x, int y, int qty = 2, bool running = true)
            {
                var d = Add(x, y, recipe: true, running: running);
                Em.GetBuffer<RecipeInputSlot>(d.E).Add(new RecipeInputSlot { ItemID = Hematite, Quantity = qty });
                return d;
            }

            public Def Demon(int x, int y) => Add(x, y, demon: true);

            public CrewWorkerSaveData Hire(int id, string role = "transporter", int level = 1)
            {
                var w = new CrewWorkerSaveData { id = id, role = role, level = level, postPosKey = CrewRules.NoPost };
                Roster.Add(w);
                return w;
            }

            public void Sync_(bool entering = false)
            {
                Sync.Sync(Roster, Infos, Spawn, true, Cfg, Cache, entering);
            }

            public List<CrewHaulBuilding> Snapshot()
            {
                var list = new List<CrewHaulBuilding>();
                foreach (var d in Defs)
                {
                    var hb = CrewHaulBuilding.Read(Em, d.E, d.Key, d.Recipe);
                    int spot = Sync.SpotCell(d.Key);
                    hb.Board.HasSpot = spot >= 0;
                    if (spot >= 0) { hb.Board.SpotX = spot % Cache.Width; hb.Board.SpotY = spot / Cache.Width; }
                    hb.Board.Running = d.Running;
                    hb.Board.IsDemon = d.Demon;
                    hb.Board.Priority = d.Prio;
                    list.Add(hb);
                }
                return list;
            }

            public int Tick() => Hauler.Tick(Roster, Cfg, Cache, Snapshot());

            public Entity AgentEntity(int id)
            {
                Assert.IsTrue(Sync.TryGetAgent(id, out var e), "agent " + id);
                return e;
            }

            public CrewAgent Agent(int id) => Em.GetComponentData<CrewAgent>(AgentEntity(id));
            public CrewHaul Haul(int id) => Em.GetComponentData<CrewHaul>(AgentEntity(id));
            public int DestCell(int id) => Cache.DestCells[Agent(id).Target];

            /// <summary>The transporter stands at its destination (what the move system does when it gets there).</summary>
            public void Arrive(int id)
            {
                var e = AgentEntity(id);
                var a = Em.GetComponentData<CrewAgent>(e);
                int cell = Cache.DestCells[a.Target];
                a.Position = new float2(cell % Cache.Width + 0.5f, cell / Cache.Width + 0.5f);
                a.State = CrewAgentState.Arrived;
                a.Timer = 0f;
                Em.SetComponentData(e, a);
            }

            public void SetConfused(int id, float seconds)
            {
                var e = AgentEntity(id);
                var a = Em.GetComponentData<CrewAgent>(e);
                a.State = CrewAgentState.Confused;
                a.Timer = seconds;
                Em.SetComponentData(e, a);
            }

            public int OutQty(Def d, int item) => SlotBufferUtils.CountInOutputBuffer(Em.GetBuffer<BuildingOutputSlot>(d.E), item);
            public int InQty(Def d, int item) => SlotBufferUtils.CountInInputBuffer(Em.GetBuffer<BuildingInputSlot>(d.E), item);
            public int SpotOf(Def d) => Sync.SpotCell(d.Key);

            public void Dispose()
            {
                World.Dispose();
                Cache.Dispose();
            }
        }

        [Test]
        public void Pickup_TakesTheReservedItemsOutOfTheSourcesOutput()
        {
            using var rig = new Rig();
            var h = rig.Harvester(4, 10, 20);
            var r = rig.Roaster(10, 10, qty: 2);
            rig.Hire(1);
            rig.Sync_(entering: true);

            Assert.AreEqual(1, rig.Tick(), "the board plans one job");
            var job = rig.Haul(1);
            Assert.AreEqual(CrewHaulPhase.ToSource, job.Phase);
            Assert.AreEqual(h.Key, job.Source);
            Assert.AreEqual(r.Key, job.Dest);
            Assert.AreEqual(5, job.Qty, "max(5, 2 x 2) = 5");
            Assert.AreEqual(rig.SpotOf(h), rig.DestCell(1), "it walks to the harvester's work spot");
            Assert.AreEqual(CrewAgentState.Walking, rig.Agent(1).State);
            Assert.AreEqual(20, rig.OutQty(h, rig.Hematite), "nothing is taken before it arrives");

            rig.Tick();   // still walking: nothing changes
            Assert.AreEqual(20, rig.OutQty(h, rig.Hematite));

            rig.Arrive(1);
            rig.Tick();
            Assert.AreEqual(15, rig.OutQty(h, rig.Hematite), "5 left the output buffer");
            job = rig.Haul(1);
            Assert.AreEqual(CrewHaulPhase.ToDest, job.Phase);
            Assert.AreEqual(5, job.Carried);
            Assert.AreEqual(rig.SpotOf(r), rig.DestCell(1), "now it walks to the roaster");
            Assert.AreEqual(0, rig.InQty(r, rig.Hematite), "not delivered yet");
        }

        [Test]
        public void Drop_AddsTheLoadToTheDestinationsInputBuffer_AndTheTransporterGoesHome()
        {
            using var rig = new Rig();
            rig.Harvester(4, 10, 20);
            var r = rig.Roaster(10, 10, qty: 2);
            var w = rig.Hire(1);
            rig.Sync_(entering: true);
            rig.Tick(); rig.Arrive(1); rig.Tick();   // picked up
            rig.Arrive(1);
            rig.Tick();

            Assert.AreEqual(5, rig.InQty(r, rig.Hematite), "dropped into the input buffer");
            Assert.AreEqual(CrewHaulPhase.None, rig.Haul(1).Phase);
            Assert.AreEqual(0, w.haulPhase, "the save mirror is clear");
            // The roaster is stocked now, so the board has nothing for the transporter and it heads for the spawn cell.
            Assert.AreEqual(10 + 3 * 20, rig.DestCell(1), "home");
            Assert.AreEqual(rig.Cfg.HaulSpeed, rig.Agent(1).Speed, 1e-6);
        }

        [Test]
        public void ADropAtTheDemon_IsSoldForMoney_AndLoggedForTheWorldTasks()
        {
            using var rig = new Rig();
            var sim = rig.World.CreateSystemManaged<SimulationSystemGroup>();
            sim.AddSystemToUpdateList(rig.World.CreateSystem<EntropySinkSystem>());
            sim.SortSystems();
            var p = rig.Em.CreateEntity();
            rig.Em.AddComponent<PlayerInventoryTag>(p);
            rig.Em.AddComponentData(p, new PlayerProgressData());
            using (var mq = rig.Em.CreateEntityQuery(ComponentType.ReadWrite<CrewMoney>()))
                mq.SetSingleton(new CrewMoney { Live = 1 });
            var blob = Table(rig.Hematite, 12.5f);
            rig.Em.AddComponentData(rig.Em.CreateEntity(), new ItemValueTable { Blob = blob });

            // 8 hematite sit in a harvester with a 20-item output: free >= min(8, 10), nobody asked for it: it goes to the Demon.
            var h = rig.Harvester(4, 10, 8);
            var demon = rig.Demon(12, 10);
            rig.Hire(1);
            rig.Sync_(entering: true);

            Assert.AreEqual(1, rig.Tick());
            var job = rig.Haul(1);
            Assert.AreEqual(demon.Key, job.Dest, "surplus goes to the Demon");
            Assert.AreEqual(8, job.Qty);
            rig.Arrive(1); rig.Tick();   // pickup
            Assert.AreEqual(0, rig.OutQty(h, rig.Hematite));
            rig.Arrive(1); rig.Tick();   // drop at the Demon
            Assert.AreEqual(8, rig.InQty(demon, rig.Hematite), "in the Demon's intake");

            rig.World.Update();   // EntropySinkSystem sells it
            using var q = rig.Em.CreateEntityQuery(ComponentType.ReadOnly<CrewMoney>());
            Assert.AreEqual(100d, q.GetSingleton<CrewMoney>().Money, 1e-6, "8 x $12.5");
            Assert.AreEqual(0L, rig.Em.GetComponentData<PlayerProgressData>(p).BaseCurrency, "money, not entropy");
            using var dq = rig.Em.CreateEntityQuery(typeof(DemonDelivery));
            Assert.AreEqual(8, rig.Em.GetBuffer<DemonDelivery>(dq.GetSingletonEntity())[0].Quantity, "world tasks count it");
            blob.Dispose();
        }

        static BlobAssetReference<ItemValueBlob> Table(int itemId, float price)
        {
            var b = new BlobBuilder(Allocator.Temp);
            ref var root = ref b.ConstructRoot<ItemValueBlob>();
            int n = itemId + 1;
            var starred = b.Allocate(ref root.Starred, n);
            var demon = b.Allocate(ref root.Demon, n);
            var money = b.Allocate(ref root.Money, n);
            for (int i = 0; i < n; i++) { starred[i] = 0; demon[i] = 1; money[i] = 0; }
            money[itemId] = price;
            var blob = b.CreateBlobAssetReference<ItemValueBlob>(Allocator.Persistent);
            b.Dispose();
            return blob;
        }

        [Test]
        public void AHaulUnderWayToABuildingThatTurnsOff_StillFinishes()
        {
            using var rig = new Rig();
            rig.Harvester(4, 10, 20);
            var r = rig.Roaster(10, 10, qty: 2);
            rig.Hire(1);
            rig.Sync_(entering: true);
            rig.Tick(); rig.Arrive(1); rig.Tick();   // picked up 5, on the way to the roaster
            r.Prio = CrewPriority.Off;
            rig.Tick();
            Assert.AreEqual(CrewHaulPhase.ToDest, rig.Haul(1).Phase, "the haul is not cancelled");
            rig.Arrive(1);
            rig.Tick();
            Assert.AreEqual(5, rig.InQty(r, rig.Hematite), "delivered although the roaster is Off now");
            rig.Tick();
            Assert.AreEqual(CrewHaulPhase.None, rig.Haul(1).Phase, "and nothing new is planned for it");
        }

        [Test]
        public void TheConfusedTimeout_GivesTheJobBack_AndReleasesTheReservations()
        {
            using var rig = new Rig();
            var h = rig.Harvester(4, 10, 20);
            var r = rig.Roaster(10, 10, qty: 2);
            rig.Hire(1);
            rig.Sync_(entering: true);
            rig.Tick();
            Assert.AreEqual(CrewHaulPhase.ToSource, rig.Haul(1).Phase);

            rig.SetConfused(1, CrewHauler.ConfusedRetry - 1f);
            rig.Tick();
            Assert.AreEqual(CrewHaulPhase.ToSource, rig.Haul(1).Phase, "3 s Confused: still on the job");

            // Confused for the full 4 s: the job goes back to the board and the transporter, no longer Confused (it walks home),
            // is handed a fresh one. If the reservations leaked, the 5 hematite already booked for the roaster would be
            // counted twice and nothing would be planned.
            rig.SetConfused(1, CrewHauler.ConfusedRetry);
            rig.Tick();
            var job = rig.Haul(1);
            Assert.AreEqual(CrewHaulPhase.ToSource, job.Phase, "re-planned from the board");
            Assert.AreEqual(5, job.Qty, "the need was released and counted once");
            Assert.AreEqual(0f, rig.Agent(1).Timer, 1e-6, "a fresh job: the Confused timer is reset");
            Assert.AreEqual(20, rig.OutQty(h, rig.Hematite), "nothing was lost");
        }

        [Test]
        public void ACarryingTransporterThatCannotGetThere_PutsItsLoadBackAtTheSource()
        {
            using var rig = new Rig();
            var h = rig.Harvester(4, 10, 20);
            var r = rig.Roaster(10, 10, qty: 2);
            rig.Hire(1);
            rig.Sync_(entering: true);
            rig.Tick(); rig.Arrive(1); rig.Tick();   // picked up 5
            Assert.AreEqual(15, rig.OutQty(h, rig.Hematite));
            Assert.AreEqual(CrewHaulPhase.ToDest, rig.Haul(1).Phase);

            // The roaster's work spot is walled in: no path to it.
            int spot = rig.SpotOf(r);
            rig.Cache.SetBlocked(spot % 20, spot / 20, true);
            rig.SetConfused(1, CrewHauler.ConfusedRetry + 1f);
            rig.Tick();

            Assert.AreEqual(0, rig.InQty(r, rig.Hematite), "not delivered");
            Assert.AreEqual(20, rig.OutQty(h, rig.Hematite), "back where it came from");
            Assert.AreEqual(CrewHaulPhase.None, rig.Haul(1).Phase, "its job is void: the roaster cannot be reached");
        }

        [Test]
        public void ACarryingTransporterThatCanStillGetThere_DropsItsLoadAtTheDestination()
        {
            using var rig = new Rig();
            rig.Harvester(4, 10, 20);
            var r = rig.Roaster(10, 10, qty: 2);
            rig.Hire(1);
            rig.Sync_(entering: true);
            rig.Tick(); rig.Arrive(1); rig.Tick();
            rig.SetConfused(1, CrewHauler.ConfusedRetry + 1f);   // confused, though the destination is open
            rig.Tick();
            Assert.AreEqual(5, rig.InQty(r, rig.Hematite), "dropped at the destination, as EngSim does");
        }

        [Test]
        public void AConfusedTransporter_TakesNoJob()
        {
            using var rig = new Rig();
            rig.Harvester(4, 10, 20);
            rig.Roaster(10, 10, qty: 2);
            rig.Hire(1);
            rig.Sync_(entering: true);
            rig.SetConfused(1, 1f);
            Assert.AreEqual(0, rig.Tick(), "Confused: no job");
            Assert.AreEqual(CrewHaulPhase.None, rig.Haul(1).Phase);
        }

        [Test]
        public void TheNearestIdleTransporter_GetsTheJob_AndEachCarriesItsOwn()
        {
            using var rig = new Rig();
            rig.Harvester(4, 10, 20);
            var r1 = rig.Roaster(10, 10, qty: 2);
            var r2 = rig.Roaster(14, 10, qty: 2);
            rig.Hire(1); rig.Hire(2);
            rig.Sync_(entering: true);
            Assert.AreEqual(2, rig.Tick());
            Assert.AreNotEqual(rig.Haul(1).Dest, rig.Haul(2).Dest, "two consumers, two transporters, two jobs");
            Assert.AreEqual(10, rig.Haul(1).Qty + rig.Haul(2).Qty);
            Assert.AreEqual(0, rig.Tick(), "a second tick plans nothing new: both are busy");
        }

        [Test]
        public void ABuildingWithNoWorkSpot_IsNeitherSourceNorDestination()
        {
            using var rig = new Rig();
            rig.Harvester(4, 10, 20);
            var r = rig.Roaster(10, 10, qty: 2);
            for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) if (dx != 0 || dy != 0) rig.Cache.SetBlocked(10 + dx, 10 + dy, true);
            rig.Hire(1);
            rig.Sync_(entering: true);
            Assert.AreEqual(-1, rig.SpotOf(r));
            Assert.AreEqual(0, rig.Tick(), "the roaster cannot be reached: nothing to plan");
        }

        [Test]
        public void ABusyTransporter_IsNotSentHome_ByTheAgentSync()
        {
            using var rig = new Rig();
            var h = rig.Harvester(4, 10, 20);
            rig.Roaster(10, 10, qty: 2);
            rig.Hire(1);
            rig.Sync_(entering: true);
            rig.Tick();
            int toSource = rig.DestCell(1);
            Assert.AreEqual(rig.SpotOf(h), toSource);

            rig.Sync_();   // a roster or map change
            Assert.AreEqual(toSource, rig.DestCell(1), "a busy transporter keeps its job's destination");

            // finish the job: with nothing more to carry the transporter goes home, and a later sync leaves it there
            rig.Arrive(1); rig.Tick(); rig.Arrive(1); rig.Tick();
            Assert.AreEqual(CrewHaulPhase.None, rig.Haul(1).Phase);
            rig.Sync_();
            Assert.AreEqual(10 + 3 * 20, rig.DestCell(1), "idle: home");
        }

        [Test]
        public void Transporters_WalkAtTheHaulSpeed_SiteWorkersAtTheWalkSpeed()
        {
            using var rig = new Rig();
            rig.Hire(1, "transporter");
            rig.Hire(2, "miner");
            rig.Sync_(entering: true);
            Assert.AreEqual(rig.Cfg.HaulSpeed, rig.Agent(1).Speed, 1e-6);
            Assert.AreEqual(rig.Cfg.WalkSpeed, rig.Agent(2).Speed, 1e-6);
            Assert.AreEqual(0.2f, rig.Agent(1).Speed, 1e-6);
        }

        [Test]
        public void RetrainingOrFiring_MidJob_PutsTheLoadBack()
        {
            using var rig = new Rig();
            var h = rig.Harvester(4, 10, 20);
            var r = rig.Roaster(10, 10, qty: 2);
            var w = rig.Hire(1);
            rig.Sync_(entering: true);
            rig.Tick(); rig.Arrive(1); rig.Tick();
            Assert.AreEqual(15, rig.OutQty(h, rig.Hematite));
            rig.Hauler.Abandon(w, rig.Cache, rig.Snapshot());
            Assert.AreEqual(CrewHaulPhase.None, rig.Haul(1).Phase);
            Assert.AreEqual(5, rig.InQty(r, rig.Hematite), "the destination is reachable: the load is delivered, none lost");
            Assert.AreEqual(15, rig.OutQty(h, rig.Hematite));
        }

        // ── Reachability ─────────────────────────────────────────────────────

        [Test]
        public void Components_SeparateWalledOffRegions()
        {
            using var rig = new Rig(10);
            for (int y = 0; y < 10; y++) rig.Cache.SetBlocked(5, y, true);   // a wall across the map
            var label = CrewHauler.Components(rig.Cache);
            Assert.AreEqual(-1, label[0 * 10 + 5], "a blocked cell");
            Assert.AreNotEqual(label[2 * 10 + 2], label[2 * 10 + 8]);
            Assert.AreEqual(CrewJobBoard.Unreachable, CrewHauler.Distance(label, rig.Cache, 2, 2, 8, 2));
            Assert.AreEqual(3, CrewHauler.Distance(label, rig.Cache, 2, 2, 2, 5));
            rig.Cache.SetBlocked(5, 4, false);
            label = CrewHauler.Components(rig.Cache);
            Assert.AreEqual(6 + 2, CrewHauler.Distance(label, rig.Cache, 2, 2, 8, 4), "a gap joins the halves");
        }

        // ── Reading a building ───────────────────────────────────────────────

        [Test]
        public void ReadingABuilding_CountsTheInputBufferPlusTheCreationBuffer()
        {
            using var rig = new Rig();
            var r = rig.Roaster(10, 10, qty: 2);
            rig.Em.GetBuffer<BuildingInputSlot>(r.E).Add(new BuildingInputSlot { ItemID = rig.Hematite, Quantity = 3 });
            rig.Em.AddBuffer<CraftStagingSlot>(r.E).Add(new CraftStagingSlot { ItemID = rig.Hematite, Quantity = 2 });
            var hb = CrewHaulBuilding.Read(rig.Em, r.E, r.Key, true);
            Assert.AreEqual(1, hb.Board.Inputs.Count);
            Assert.AreEqual(5, hb.Board.Inputs[0].Have);
            Assert.AreEqual(2, hb.Board.Inputs[0].RecipeQty);
            Assert.AreEqual(20, hb.Board.OutputCapacity);
        }

        // ── Saves ────────────────────────────────────────────────────────────

        [Test]
        public void TheHaul_RoundTripsThroughTheSaveJson()
        {
            var w = new CrewWorkerSaveData
            {
                id = 7, role = "transporter", level = 2, postPosKey = -1,
                haulPhase = 2, haulSource = 40010, haulDest = 100010, haulItem = "hematite", haulQty = 5, haulCarried = 4,
            };
            var back = JsonUtility.FromJson<CrewWorkerSaveData>(JsonUtility.ToJson(w));
            Assert.AreEqual(2, back.haulPhase);
            Assert.AreEqual(40010, back.haulSource);
            Assert.AreEqual(100010, back.haulDest);
            Assert.AreEqual("hematite", back.haulItem);
            Assert.AreEqual(5, back.haulQty);
            Assert.AreEqual(4, back.haulCarried);

            var old = JsonUtility.FromJson<CrewWorkerSaveData>("{\"id\":3,\"role\":\"miner\",\"level\":1,\"postPosKey\":-1}");
            Assert.AreEqual(0, old.haulPhase, "an older save has no job");
        }

        [Test]
        public void TheHaul_IsMirroredIntoTheRoster_EveryTick()
        {
            using var rig = new Rig();
            var h = rig.Harvester(4, 10, 20);
            var r = rig.Roaster(10, 10, qty: 2);
            var w = rig.Hire(1);
            rig.Sync_(entering: true);
            rig.Tick();
            Assert.AreEqual(CrewHaulPhase.ToSource, w.haulPhase);
            Assert.AreEqual(h.Key, w.haulSource);
            Assert.AreEqual(r.Key, w.haulDest);
            Assert.AreEqual("hematite", w.haulItem);
            Assert.AreEqual(5, w.haulQty);
            rig.Arrive(1); rig.Tick();
            Assert.AreEqual(CrewHaulPhase.ToDest, w.haulPhase);
            Assert.AreEqual(5, w.haulCarried);
        }

        [Test]
        public void OnLoad_ACarryingTransporterResumesToItsDestination_AndReservationsAreRebuilt()
        {
            using var rig = new Rig();
            rig.Harvester(4, 10, 20);
            var r = rig.Roaster(10, 10, qty: 2);
            // saved mid-trip: 5 hematite in the cart, bound for the roaster. A second transporter is idle.
            var carrier = rig.Hire(1);
            carrier.haulPhase = CrewHaulPhase.ToDest; carrier.haulSource = CrewRules.PosKey(4, 10); carrier.haulDest = r.Key;
            carrier.haulItem = "hematite"; carrier.haulQty = 5; carrier.haulCarried = 5;
            rig.Hire(2);
            rig.Sync_(entering: true);

            var job = rig.Haul(1);
            Assert.AreEqual(CrewHaulPhase.ToDest, job.Phase, "resumed");
            Assert.AreEqual(5, job.Carried);
            Assert.AreEqual(rig.SpotOf(r), rig.DestCell(1), "heading for the destination");
            Assert.AreEqual(new float2(10.5f, 3.5f), rig.Agent(1).Position, "it starts from home, not at the spot");
            Assert.AreEqual(CrewAgentState.Walking, rig.Agent(1).State);

            // The reservation (5 incoming at the roaster) is rebuilt from the haul: the roaster's need is covered, so the idle
            // transporter is not given a duplicate job.
            Assert.AreEqual(0, rig.Tick(), "the need is already booked");
            Assert.AreEqual(CrewHaulPhase.None, rig.Haul(2).Phase);
        }

        [Test]
        public void OnLoad_ATransporterThatHadNotPickedUp_DropsItsJob_AndTheBoardReplans()
        {
            using var rig = new Rig();
            var h = rig.Harvester(4, 10, 20);
            var r = rig.Roaster(10, 10, qty: 2);
            var w = rig.Hire(1);
            w.haulPhase = CrewHaulPhase.ToSource; w.haulSource = h.Key; w.haulDest = r.Key; w.haulItem = "hematite"; w.haulQty = 5;
            rig.Sync_(entering: true);
            Assert.AreEqual(CrewHaulPhase.None, rig.Haul(1).Phase, "dropped");
            Assert.AreEqual(0, w.haulPhase, "and cleared in the save");
            Assert.AreEqual(1, rig.Tick(), "the board plans it again");
            Assert.AreEqual(CrewHaulPhase.ToSource, rig.Haul(1).Phase);
        }

        // ── Belts off ────────────────────────────────────────────────────────

        [Test]
        public void Belts_AreRefusedInTheCrewWorld_AndAllowedElsewhere()
        {
            Assert.IsTrue(CrewBeltRules.RefusedIn(WorldGate.Engineering));
            Assert.IsFalse(CrewBeltRules.RefusedIn(WorldGate.Physics));
            Assert.IsFalse(CrewBeltRules.RefusedIn("world_chemistry"));
            Assert.IsFalse(CrewBeltRules.RefusedIn("world_biology"));
            Assert.IsFalse(CrewBeltRules.RefusedIn(null), "no world = Physics");
            Assert.IsNotEmpty(CrewBeltRules.Message);
        }

        static SaveData WithBelts(int sites, int foundry)
        {
            var s = new SaveData { crewWorldVersion = 1 };
            for (int i = 0; i < sites; i++)
            {
                var g = new GridSaveData();
                g.conveyors.Add(new ConveyorSaveData());
                g.conveyors.Add(new ConveyorSaveData());
                if (i == foundry) { g.blockedOutputs = new[] { 1, 2 }; g.splits = new[] { 3, 4, 5, 6 }; }
                s.currentRun.grids.Add(g);
            }
            return s;
        }

        [Test]
        public void ResetVersion2_RemovesTheFoundrysBeltsOnce_AndLeavesOtherSitesAlone()
        {
            Assert.AreEqual(2, CrewWorldReset.Version);
            var s = WithBelts(7, 6);
            Assert.IsTrue(CrewWorldReset.Migrate(s, new HashSet<string>(), 6, 7));
            Assert.AreEqual(2, s.crewWorldVersion);
            Assert.AreEqual(0, s.currentRun.grids[6].conveyors.Count, "no belts on the Foundry");
            Assert.IsNull(s.currentRun.grids[6].blockedOutputs);
            Assert.IsNull(s.currentRun.grids[6].splits);
            for (int i = 0; i < 6; i++) Assert.AreEqual(2, s.currentRun.grids[i].conveyors.Count, $"site {i} keeps its belts");

            s.currentRun.grids[6].conveyors.Add(new ConveyorSaveData());   // (cannot happen in play) a later load leaves it
            Assert.IsFalse(CrewWorldReset.Migrate(s, new HashSet<string>(), 6, 7), "once");
            Assert.AreEqual(1, s.currentRun.grids[6].conveyors.Count);
        }

        [Test]
        public void ResetVersion2_DoesNotRunTheOldResetAgain_ForAVersion1Save()
        {
            var s = WithBelts(7, 6);
            s.unlockedResearch.Add("ore_prospecting");   // crew research from the v1 era: kept
            s.unlockedWorlds.Add("world_engineering");
            CrewWorldReset.Migrate(s, new HashSet<string> { "ore_prospecting" }, 6, 7);
            CollectionAssert.Contains(s.unlockedResearch, "ore_prospecting", "only the belts went");
            CollectionAssert.Contains(s.unlockedWorlds, "world_engineering");
        }

        // ── Data ─────────────────────────────────────────────────────────────

        [Test]
        public void Data_TransporterIsHireable_AndTheCartAndBufferAreInTheConfig()
        {
            var cfg = UnityEditor.AssetDatabase.LoadAssetAtPath<GameConfigSO>("Assets/Data/settings/game_config.asset");
            Assert.AreEqual(8, cfg.crewCartCapacity, "crew_cart_capacity");
            Assert.AreEqual(5, cfg.crewBufferUnits, "crew_buffer_units");
            var c = CrewConfig.From(cfg);
            Assert.AreEqual(8, c.CartCapacity);
            Assert.AreEqual(5, c.BufferUnits);
            Assert.IsTrue(c.TryRole("transporter", out var t));
            Assert.IsTrue(t.hireable, "transporter is hireable");
            Assert.AreEqual(10f, t.salary, "$10 at L1");
            Assert.AreEqual(CrewResult.Ok, CrewRules.CanHire(c, new List<CrewWorkerSaveData>(), 0, 2000, "transporter"));
            Assert.AreEqual(8, CrewConfig.Default.CartCapacity);
            Assert.AreEqual(5, CrewConfig.Default.BufferUnits);
        }

        [Test]
        public void CrewTutorial_NeedsNoBelt_ItAdvancesWhenATransporterIsHired()
        {
            var flow = UnityEngine.Resources.Load<WorldDatabaseSO>("WorldDatabase").allWorlds
                                  .Single(w => w != null && w.id == WorldGate.Engineering).tutorialFlow;
            Assert.AreEqual("tutorial_metallurgy", flow.name);
            Assert.IsFalse(flow.steps.Any(s => s.advanceCondition != null && s.advanceCondition.type == ConditionType.ConveyorLinked),
                           "belts are refused in the crew world, so no step may wait for one");
            var step = flow.steps.Single(s => s.id == "met_to_demon");
            Assert.AreEqual(ConditionType.UiEvent, step.advanceCondition.type);
            Assert.AreEqual("crew_transporter_hired", step.advanceCondition.uiEventId);

            var roster = new List<CrewWorkerSaveData> { new CrewWorkerSaveData { id = 1, role = "miner", level = 1 } };
            Assert.IsFalse(CrewRules.HasRole(roster, "transporter"));
            roster.Add(new CrewWorkerSaveData { id = 2, role = "transporter", level = 1 });
            Assert.IsTrue(CrewRules.HasRole(roster, "transporter"));
            Assert.IsFalse(CrewRules.HasRole(null, "transporter"));
        }
    }
}
