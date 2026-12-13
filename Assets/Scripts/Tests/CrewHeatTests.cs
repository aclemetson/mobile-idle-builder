using System;
using System.Collections.Generic;
using System.Linq;
using MobileIdleBuilder.Crew;
using MobileIdleBuilder.Dev;
using NUnit.Framework;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// C7: heat. <see cref="CrewHeat"/> (pure), the board's hot-input source rule and "too far" flag, the hauler in an ECS world without the
    /// scene (heat at pickup, the countdown, the refusal and redirect, saves), the offline rule, the data flags and the dev commands.
    /// The data tests need Import Game Data to have run.
    /// </summary>
    [TestFixture]
    public class CrewHeatTests
    {
        static readonly CrewConfig Cfg = CrewConfig.Default;

        // ── CrewHeat (pure) ──────────────────────────────────────────────────

        [Test]
        public void AHotItemTakenAtAFurnace_StartsWithTheFullHeat()
        {
            Assert.AreEqual(120f, Cfg.HeatSeconds, "crew_heat_seconds default");
            Assert.AreEqual(120f, CrewHeat.StartHeat(Cfg, itemHot: true, fromFurnace: true));
        }

        [Test]
        public void ItemsFromAPileOrTheDock_AreCold_AndSoIsAnythingThatIsNotHot()
        {
            Assert.AreEqual(0f, CrewHeat.StartHeat(Cfg, itemHot: true, fromFurnace: false), "from a pile or the dock");
            Assert.AreEqual(0f, CrewHeat.StartHeat(Cfg, itemHot: false, fromFurnace: true), "an item that is not hot never has heat");
        }

        [Test]
        public void TheHeat_CountsDown_AndStopsAtZero()
        {
            Assert.AreEqual(90f, CrewHeat.Cool(120f, 30f), 1e-5);
            Assert.AreEqual(0f, CrewHeat.Cool(10f, 30f));
            Assert.AreEqual(120f, CrewHeat.Cool(120f, -5f), "time never runs backwards");
        }

        [Test]
        public void AHotInputDrop_TakesAHotLoad_AndRefusesACold()
        {
            Assert.IsTrue(CrewHeat.Accepts(hotInput: true, itemHot: true, heat: 1f));
            Assert.IsFalse(CrewHeat.Accepts(hotInput: true, itemHot: true, heat: 0f));
        }

        [Test]
        public void ANormalBuilding_TakesAnyLoad()
        {
            Assert.IsTrue(CrewHeat.Accepts(hotInput: false, itemHot: true, heat: 0f), "a pile, the dock or an ordinary consumer takes cold pig iron");
            Assert.IsTrue(CrewHeat.Accepts(hotInput: true, itemHot: false, heat: 0f), "an item that is not hot is no business of the heat");
        }

        [Test]
        public void AFasterTransporter_CarriesHotLoadsFarther()
        {
            Assert.AreEqual(0.2f, CrewHeat.WalkSpeed(Cfg, 1), 1e-6);
            Assert.AreEqual(0.25f, CrewHeat.WalkSpeed(Cfg, 2), 1e-6, "level 2 walks 1.25x");
            Assert.AreEqual(0.3f, CrewHeat.WalkSpeed(Cfg, 3), 1e-6, "level 3 walks 1.5x the haul speed");
            Assert.AreEqual(1.25f, CrewHeat.WalkFactor(Cfg, 2), 1e-6);
            Assert.AreEqual(24f, CrewHeat.HotRange(Cfg, 1), 1e-4, "level 1: 0.2 tiles/s x 120 s");
            Assert.AreEqual(36f, CrewHeat.HotRange(Cfg, 3), 1e-4, "level 3: 0.3 tiles/s x 120 s");
            Assert.IsTrue(CrewHeat.ArrivesHot(Cfg, 1, 20f));
            Assert.IsFalse(CrewHeat.ArrivesHot(Cfg, 1, 24f), "the heat is gone on arrival");
            Assert.IsTrue(CrewHeat.ArrivesHot(Cfg, 3, 30f));
            Assert.IsFalse(CrewHeat.ArrivesHot(Cfg, 3, 40f));
            Assert.AreEqual(100f, CrewHeat.WalkSeconds(Cfg, 1, 20f), 1e-4);
        }

        [Test]
        public void TheGlowFadesInSteps_ToNothingWhenCold()
        {
            Assert.AreEqual(CrewHeat.GlowSteps, CrewHeat.Glow(120f, 120f));
            Assert.AreEqual(1, CrewHeat.Glow(1f, 120f));
            Assert.AreEqual(0, CrewHeat.Glow(0f, 120f));
            Assert.Greater(CrewHeat.Glow(100f, 120f), CrewHeat.Glow(30f, 120f));
        }

        // ── The board ────────────────────────────────────────────────────────

        const int Iron = 201, Wire = 202;

        static CrewBoardBuilding Furnace(int key, int x, int y, int stock = 20)
        {
            var b = new CrewBoardBuilding { Key = key, SpotX = x, SpotY = y, OutputCapacity = 20, IsFurnace = true };
            b.Out[Iron] = stock;
            return b;
        }

        static CrewBoardBuilding Pile(int key, int x, int y, int stock)
        {
            var b = new CrewBoardBuilding { Key = key, SpotX = x, SpotY = y, IsPile = true, PileCapacity = 100 };
            b.Out[Iron] = stock;
            return b;
        }

        static CrewBoardBuilding Mill(int key, int x, int y, bool hot)
        {
            var b = new CrewBoardBuilding { Key = key, SpotX = x, SpotY = y, Running = true };
            b.Inputs.Add(new CrewBoardInput { Item = Iron, RecipeQty = 2, Hot = hot });
            return b;
        }

        static CrewBoardWorker Worker(int x, int y, int level = 1) => new CrewBoardWorker { Id = 1, X = x, Y = y, Level = level };

        [Test]
        public void AHotNeed_TakesOnlyFromAFurnace_EvenWhenAPileIsNearer()
        {
            var furnace = Furnace(1, 0, 0);
            var pile = Pile(2, 9, 0, 50);
            var mill = Mill(3, 10, 0, hot: true);
            var plans = CrewJobBoard.Plan(new[] { furnace, pile, mill }, new[] { Worker(5, 0) }, Cfg);
            Assert.AreEqual(1, plans.Count);
            Assert.AreEqual(furnace.Key, plans[0].Source, "the pile's stock is cold");

            Assert.IsEmpty(CrewJobBoard.Plan(new[] { pile, mill }, new[] { Worker(5, 0) }, Cfg), "no furnace: nothing the mill can take");
        }

        [Test]
        public void ANormalNeed_StillTakesFromTheNearestSource_APile()
        {
            var furnace = Furnace(1, 0, 0);
            var pile = Pile(2, 9, 0, 50);
            var plain = Mill(3, 10, 0, hot: false);
            var plans = CrewJobBoard.Plan(new[] { furnace, pile, plain }, new[] { Worker(5, 0) }, Cfg);
            Assert.AreEqual(1, plans.Count);
            Assert.AreEqual(pile.Key, plans[0].Source);
        }

        [Test]
        public void ASourceTooFarToArriveHot_IsStillPosted_ButFlagged()
        {
            var far = CrewJobBoard.Plan(new[] { Furnace(1, 0, 0), Mill(3, 30, 0, hot: true) }, new[] { Worker(5, 0) }, Cfg);
            Assert.AreEqual(1, far.Count, "the job is still posted so the player learns from it");
            Assert.IsTrue(far[0].TooFar, "30 tiles > the 24 a level-1 transporter can carry hot");

            var near = CrewJobBoard.Plan(new[] { Furnace(1, 0, 0), Mill(3, 20, 0, hot: true) }, new[] { Worker(5, 0) }, Cfg);
            Assert.IsFalse(near[0].TooFar);

            var plain = CrewJobBoard.Plan(new[] { Furnace(1, 0, 0), Mill(3, 30, 0, hot: false) }, new[] { Worker(5, 0) }, Cfg);
            Assert.IsFalse(plain[0].TooFar, "a normal building has no heat to lose");
        }

        [Test]
        public void TheJobsView_FlagsAHotNeedWithNoFurnaceInRange()
        {
            var far = CrewJobBoard.OpenNeeds(new[] { Furnace(1, 0, 0), Mill(3, 30, 0, hot: true) }, Cfg);
            Assert.AreEqual(1, far.Count);
            Assert.IsTrue(far[0].IsHot);
            Assert.IsTrue(far[0].TooFar);
            var near = CrewJobBoard.OpenNeeds(new[] { Furnace(1, 0, 0), Mill(3, 10, 0, hot: true) }, Cfg);
            Assert.IsTrue(near[0].IsHot);
            Assert.IsFalse(near[0].TooFar);

            var view = CrewJobView.Build(new[] { Furnace(1, 0, 0), Mill(3, 30, 0, hot: true) }, Cfg, null, k => "b", k => "Pig Iron");
            Assert.IsTrue(view.Waiting[0].TooFar);
        }

        [Test]
        public void ARefusedLoad_GoesToTheNearestPileWithRoom_ElseTheDock()
        {
            var near = Pile(2, 5, 0, 0);
            var farPile = Pile(3, 40, 0, 0);
            var full = Pile(4, 1, 0, 100);
            var dock = new CrewBoardBuilding { Key = 5, SpotX = 2, SpotY = 0, IsDock = true };
            var from = new CrewBoardBuilding { SpotX = 0, SpotY = 0 };
            Assert.AreEqual(near.Key, CrewJobBoard.RefusedSink(new[] { farPile, full, near, dock }, from, 5).Key);
            Assert.AreEqual(dock.Key, CrewJobBoard.RefusedSink(new[] { full, dock }, from, 5).Key, "every pile is full: the dock takes it");
            Assert.IsNull(CrewJobBoard.RefusedSink(new[] { full }, from, 5));
        }

        // ── The hauler, in an ECS world ──────────────────────────────────────

        sealed class Def { public Entity E; public int Key; public bool Recipe, Furnace, HotInput, Pile, Dock; }

        sealed class Rig : IDisposable
        {
            public World World = new World("CrewHeatTest");
            public EntityManager Em;
            public CrewFlowFieldCache Cache;
            public CrewAgentSync Sync;
            public CrewHauler Hauler;
            public CrewConfig Cfg = CrewConfig.Default;
            public readonly Vector2Int Spawn = new Vector2Int(10, 3);
            public readonly List<CrewWorkerSaveData> Roster = new List<CrewWorkerSaveData>();
            public readonly List<CrewBuildingInfo> Infos = new List<CrewBuildingInfo>();
            public readonly List<Def> Defs = new List<Def>();
            public int PigIron;

            public Rig()
            {
                Em = World.EntityManager;
                Cache = new CrewFlowFieldCache(20, 20, 64);
                Sync = new CrewAgentSync(Em);
                Hauler = new CrewHauler(Em, Sync);
                var pig = Resources.Load<ItemSO>("Items/pig_iron");
                Assert.IsNotNull(pig, "pig_iron item");
                PigIron = pig.itemId;
                CrewItems.Reset();
            }

            Def Add(int x, int y, bool recipe = false)
            {
                var e = Em.CreateEntity();
                Em.AddComponentData(e, new BuildingInventoryConfig { OutputCapacity = 20, InputCapacity = 20 });
                Em.AddBuffer<BuildingInputSlot>(e);
                Em.AddBuffer<BuildingOutputSlot>(e);
                if (recipe) Em.AddBuffer<RecipeInputSlot>(e);
                Cache.SetBlocked(x, y, true);
                var info = new CrewBuildingInfo { PosKey = CrewRules.PosKey(x, y), Box = new CrewBox(x, y, 1, 1) };
                Infos.Add(info);
                var d = new Def { E = e, Key = info.PosKey, Recipe = recipe };
                Defs.Add(d);
                return d;
            }

            public Def Furnace(int x, int y, int stock)
            {
                var d = Add(x, y);
                d.Furnace = true;
                Em.GetBuffer<BuildingOutputSlot>(d.E).Add(new BuildingOutputSlot { ItemID = PigIron, Quantity = stock });
                return d;
            }

            public Def Pile(int x, int y, int stock = 0)
            {
                var d = Add(x, y);
                d.Pile = true;
                if (stock > 0) Em.GetBuffer<BuildingOutputSlot>(d.E).Add(new BuildingOutputSlot { ItemID = PigIron, Quantity = stock });
                return d;
            }

            public Def Dock(int x, int y) { var d = Add(x, y); d.Dock = true; return d; }

            public Def Mill(int x, int y, bool hotInput)
            {
                var d = Add(x, y, recipe: true);
                d.HotInput = hotInput;
                Em.GetBuffer<RecipeInputSlot>(d.E).Add(new RecipeInputSlot { ItemID = PigIron, Quantity = 2 });
                return d;
            }

            public CrewWorkerSaveData Hire(int id, int level = 1)
            {
                var w = new CrewWorkerSaveData { id = id, role = CrewRules.Transporter, level = level, postPosKey = CrewRules.NoPost };
                Roster.Add(w);
                return w;
            }

            public void Sync_(bool entering = false) => Sync.Sync(Roster, Infos, Spawn, true, Cfg, Cache, entering);

            public List<CrewHaulBuilding> Snapshot()
            {
                var list = new List<CrewHaulBuilding>();
                foreach (var d in Defs)
                {
                    var hb = CrewHaulBuilding.Read(Em, d.E, d.Key, d.Recipe);
                    int spot = Sync.SpotCell(d.Key);
                    hb.Board.HasSpot = spot >= 0;
                    if (spot >= 0) { hb.Board.SpotX = spot % Cache.Width; hb.Board.SpotY = spot / Cache.Width; }
                    hb.Board.Running = d.Recipe;
                    hb.Board.IsFurnace = d.Furnace;
                    hb.Board.IsPile = d.Pile;
                    hb.Board.PileCapacity = 100;
                    hb.Board.IsDock = d.Dock;
                    if (d.HotInput) foreach (var inp in hb.Board.Inputs) inp.Hot = true;
                    list.Add(hb);
                }
                return list;
            }

            public int Tick(float heatDt = 0f) => Hauler.Tick(Roster, Cfg, Cache, Snapshot(), null, 0f, heatDt);

            public Entity AgentEntity(int id)
            {
                Assert.IsTrue(Sync.TryGetAgent(id, out var e), "agent " + id);
                return e;
            }

            public CrewAgent Agent(int id) => Em.GetComponentData<CrewAgent>(AgentEntity(id));
            public CrewHaul Haul(int id) => Em.GetComponentData<CrewHaul>(AgentEntity(id));
            public int DestCell(int id) => Cache.DestCells[Agent(id).Target];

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

            public int OutQty(Def d) => SlotBufferUtils.CountInOutputBuffer(Em.GetBuffer<BuildingOutputSlot>(d.E), PigIron);
            public int InQty(Def d) => SlotBufferUtils.CountInInputBuffer(Em.GetBuffer<BuildingInputSlot>(d.E), PigIron);
            public int SpotOf(Def d) => Sync.SpotCell(d.Key);

            /// <summary>Plans a job, walks to the source and picks up (leaves the transporter heading for the destination).</summary>
            public void PickUp(int id)
            {
                Tick(); Arrive(id); Tick();
            }

            public void Dispose()
            {
                World.Dispose();
                Cache.Dispose();
                CrewItems.Reset();
            }
        }

        [Test]
        public void AFreshLoadFromAFurnace_StartsHot_AndCoolsWhileCarried()
        {
            using var rig = new Rig();
            var furnace = rig.Furnace(4, 10, 20);
            rig.Mill(10, 10, hotInput: true);
            var w = rig.Hire(1);
            rig.Sync_(entering: true);

            rig.PickUp(1);
            Assert.AreEqual(CrewHaulPhase.ToDest, rig.Haul(1).Phase);
            Assert.AreEqual(120f, rig.Haul(1).Heat, 1e-4, "picked up at the furnace");
            Assert.AreEqual(120f, w.haulHeat, 1e-4, "mirrored into the save");

            rig.Tick(heatDt: 30f);
            Assert.AreEqual(90f, rig.Haul(1).Heat, 1e-3, "30 s of walking");
            Assert.AreEqual(90f, w.haulHeat, 1e-3);
            Assert.AreEqual(15, rig.OutQty(furnace), "5 left the furnace");
        }

        [Test]
        public void ALoadFromAPile_IsCold()
        {
            using var rig = new Rig();
            rig.Pile(4, 10, 20);
            rig.Mill(10, 10, hotInput: false);   // an ordinary consumer: it will take pig iron from the pile
            rig.Hire(1);
            rig.Sync_(entering: true);

            rig.PickUp(1);
            Assert.AreEqual(CrewHaulPhase.ToDest, rig.Haul(1).Phase);
            Assert.AreEqual(0f, rig.Haul(1).Heat, "stock in a pile has no heat");
        }

        [Test]
        public void AHotLoadThatArrivesHot_IsAccepted()
        {
            using var rig = new Rig();
            rig.Furnace(4, 10, 20);
            var mill = rig.Mill(10, 10, hotInput: true);
            rig.Hire(1);
            rig.Sync_(entering: true);
            rig.PickUp(1);
            rig.Tick(heatDt: 60f);   // half the heat left
            rig.Arrive(1);
            rig.Tick();
            Assert.AreEqual(5, rig.InQty(mill), "dropped into the mill's input");
            Assert.AreEqual(0, rig.Hauler.RefusedCold(mill.Key));
        }

        [Test]
        public void AColdLoad_IsRefusedByAHotInputBuilding_GoesToAPile_AndTheNeedStaysOpen()
        {
            using var rig = new Rig();
            rig.Furnace(4, 10, 20);
            var mill = rig.Mill(10, 10, hotInput: true);
            var pile = rig.Pile(16, 10);
            var w = rig.Hire(1);
            rig.Sync_(entering: true);
            rig.PickUp(1);
            rig.Tick(heatDt: 200f);   // it went cold on the way
            Assert.AreEqual(0f, rig.Haul(1).Heat);

            rig.Arrive(1);
            rig.Tick();
            Assert.AreEqual(0, rig.InQty(mill), "refused: nothing went into the mill");
            Assert.AreEqual(1, rig.Hauler.RefusedCold(mill.Key), "the refusal is counted");
            Assert.AreEqual(CrewHaulPhase.ToDest, rig.Haul(1).Phase, "still carrying it");
            Assert.AreEqual(pile.Key, rig.Haul(1).Dest, "the nearest pile with room takes it as surplus");
            Assert.AreEqual(pile.Key, w.haulDest);
            Assert.AreEqual(rig.SpotOf(pile), rig.DestCell(1));

            var needs = CrewJobBoard.OpenNeeds(rig.Snapshot().Select(b => b.Board).ToList(), rig.Cfg);
            var open = needs.Find(n => n.Dest.Key == mill.Key);
            Assert.IsTrue(open.Dest != null && open.Wanted > 0, "the mill's need stays open");

            rig.Arrive(1);
            rig.Tick();
            Assert.AreEqual(5, rig.OutQty(pile), "the load now sits in the pile");
            Assert.AreEqual(0, rig.InQty(mill));
        }

        [Test]
        public void ARefusedLoad_GoesToTheDock_WhenThereIsNoPile()
        {
            using var rig = new Rig();
            rig.Furnace(4, 10, 20);
            var mill = rig.Mill(10, 10, hotInput: true);
            var dock = rig.Dock(16, 10);
            rig.Hire(1);
            rig.Sync_(entering: true);
            rig.PickUp(1);
            rig.Tick(heatDt: 200f);
            rig.Arrive(1);
            rig.Tick();
            Assert.AreEqual(dock.Key, rig.Haul(1).Dest);
            rig.Arrive(1);
            rig.Tick();
            Assert.AreEqual(5, rig.InQty(dock), "the dock holds it for the trucks (cold pig iron still sells)");
            Assert.AreEqual(0, rig.InQty(mill));
        }

        [Test]
        public void ANormalConsumer_TakesAColdLoad()
        {
            using var rig = new Rig();
            rig.Furnace(4, 10, 20);
            var plain = rig.Mill(10, 10, hotInput: false);
            rig.Hire(1);
            rig.Sync_(entering: true);
            rig.PickUp(1);
            rig.Tick(heatDt: 200f);
            rig.Arrive(1);
            rig.Tick();
            Assert.AreEqual(5, rig.InQty(plain), "no heat rule here");
            Assert.AreEqual(0, rig.Hauler.RefusedCold(plain.Key));
        }

        [Test]
        public void APromotedTransporter_WalksFaster_AndKeepsMoreOfTheHeat()
        {
            using var rig = new Rig();
            rig.Furnace(4, 10, 20);
            rig.Mill(10, 10, hotInput: true);
            rig.Hire(1, level: 3);
            rig.Sync_(entering: true);
            Assert.AreEqual(0.3f, rig.Agent(1).Speed, 1e-6, "level 3: 1.5 x 0.2 tiles/s");
            rig.Tick();
            Assert.AreEqual(0.3f, rig.Agent(1).Speed, 1e-6, "a started job keeps it");
        }

        // ── Saves ────────────────────────────────────────────────────────────

        [Test]
        public void ACarriedHotLoad_RoundTripsWithItsHeat()
        {
            var w = new CrewWorkerSaveData
            {
                id = 7, role = "transporter", level = 2, postPosKey = -1,
                haulPhase = 2, haulSource = 40010, haulDest = 100010, haulItem = "pig_iron", haulQty = 5, haulCarried = 4, haulHeat = 73.5f,
            };
            var back = JsonUtility.FromJson<CrewWorkerSaveData>(JsonUtility.ToJson(w));
            Assert.AreEqual(73.5f, back.haulHeat, 1e-4);
            var old = JsonUtility.FromJson<CrewWorkerSaveData>("{\"id\":3,\"role\":\"transporter\",\"level\":1,\"postPosKey\":-1,\"haulPhase\":2,\"haulCarried\":3}");
            Assert.AreEqual(0f, old.haulHeat, "an older save carries cold");
        }

        [Test]
        public void OnLoad_ACarryingTransporter_ResumesWithItsHeat()
        {
            using var rig = new Rig();
            rig.Furnace(4, 10, 20);
            var mill = rig.Mill(10, 10, hotInput: true);
            var carrier = rig.Hire(1);
            carrier.haulPhase = CrewHaulPhase.ToDest; carrier.haulSource = CrewRules.PosKey(4, 10); carrier.haulDest = mill.Key;
            carrier.haulItem = "pig_iron"; carrier.haulQty = 5; carrier.haulCarried = 5; carrier.haulHeat = 50f;
            rig.Sync_(entering: true);
            var job = rig.Haul(1);
            Assert.AreEqual(CrewHaulPhase.ToDest, job.Phase);
            Assert.AreEqual(50f, job.Heat, 1e-4, "the carried load is as hot as it was");
        }

        // ── Offline (C9) ─────────────────────────────────────────────────────

        static CrewIdleBuilding BlastFurnace(int x, int y) => new CrewIdleBuilding
        {
            Key = CrewRules.PosKey(x, y), MinX = x, MinY = y, MaxX = x, MaxY = y, BuildingId = "blast_furnace", IsCollector = true,
            Role = CrewRules.Smelter, OutputItem = "pig_iron", OutputHot = true, CraftsPerSecond = 1f / 45f,
        };

        static CrewIdleBuilding RollingMill(int x, int y) => new CrewIdleBuilding
        {
            Key = CrewRules.PosKey(x, y), MinX = x, MinY = y, MaxX = x, MaxY = y, BuildingId = "rolling_mill",
            Role = CrewRules.Forger, OutputItem = "steel", OutputQty = 1,
            InputItems = new[] { "pig_iron" }, InputQty = new[] { 1 }, InputHot = new[] { true }, CraftsPerSecond = 1f / 45f,
        };

        static CrewIdleBuilding TruckDock() => new CrewIdleBuilding
        {
            Key = CrewRules.PosKey(14, 3), MinX = 14, MinY = 3, MaxX = 16, MaxY = 4, BuildingId = CrewService.DockId, IsDock = true, Role = CrewRules.Loader,
        };

        static CrewWorkerSaveData Wk(int id, string role, int post = CrewRules.NoPost, int level = 1) =>
            new CrewWorkerSaveData { id = id, role = role, level = level, postPosKey = post };

        static CrewIdleInput Plant(int millX, int transporterLevel = 1)
        {
            var furnace = BlastFurnace(3, 8);
            var mill = RollingMill(millX, 5);
            var dock = TruckDock();
            return new CrewIdleInput
            {
                Config = Cfg,
                Roster = new List<CrewWorkerSaveData>
                {
                    Wk(1, CrewRules.Smelter, furnace.Key), Wk(2, CrewRules.Forger, mill.Key),
                    Wk(3, CrewRules.Loader, dock.Key), Wk(4, CrewRules.Loader, dock.Key),
                    Wk(5, CrewRules.Transporter, level: transporterLevel), Wk(6, CrewRules.Transporter, level: transporterLevel),
                },
                Buildings = new List<CrewIdleBuilding> { furnace, mill, dock },
                OrderItems = new[] { "steel" },
                MoneyValue = item => 1000d,   // rich enough that no strike hides the heat limit
                Depth = item => item == "steel" ? 1 : 0,
            };
        }

        [Test]
        public void Offline_AMillNearItsFurnace_MakesSteel()
        {
            var s = CrewIdleAnalyzer.Analyze(Plant(millX: 8));
            Assert.AreEqual(0, s.HotBlocked);
            Assert.IsNotNull(s.Shipments.Find(x => x.Item == "steel"), "the mill is fed");
        }

        [Test]
        public void Offline_AMillTooFarFromItsFurnace_MakesNothing()
        {
            var inp = Plant(millX: 30);   // 27 + 3 tiles from the furnace: past the 24 a level-1 crew can carry hot
            var s = CrewIdleAnalyzer.Analyze(inp);
            Assert.AreEqual(1, s.HotBlocked);
            Assert.AreEqual("heat", s.Limit);
            Assert.IsNull(s.Shipments.Find(x => x.Item == "steel"), "no steel in the snapshot");
            Assert.AreEqual(0d, s.OrderPerSecond, 1e-12);

            // The transporters' average level sets the range: level-3 carriers (36 tiles) can reach it.
            var promoted = CrewIdleAnalyzer.Analyze(Plant(millX: 30, transporterLevel: 3));
            Assert.AreEqual(0, promoted.HotBlocked);
            Assert.IsNotNull(promoted.Shipments.Find(x => x.Item == "steel"));
        }

        [Test]
        public void Offline_TheBuilder_MarksHotInputsAndFurnacesFromTheData()
        {
            var inp = Resources.Load<BuildingDatabaseSO>("BuildingDatabase");
            var rec = Resources.Load<RecipeDatabaseSO>("RecipeDatabase").allRecipes.Single(r => r != null && r.id == "steel");
            var mill = inp.allBuildings.Single(b => b != null && b.id == "rolling_mill");
            var built = CrewIdleBuilder.Read(new BuildingSaveData { position = new[] { 5, 5 }, recipeId = rec.recipeId }, mill, rec);
            Assert.AreEqual(new[] { true }, built.InputHot, "steel takes pig iron hot");
            Assert.IsFalse(built.OutputHot);

            var pig = Resources.Load<RecipeDatabaseSO>("RecipeDatabase").allRecipes.Single(r => r != null && r.id == "pig_iron");
            var furnace = inp.allBuildings.Single(b => b != null && b.id == "blast_furnace");
            var f = CrewIdleBuilder.Read(new BuildingSaveData { position = new[] { 5, 5 }, recipeId = pig.recipeId }, furnace, pig);
            Assert.IsTrue(f.OutputHot, "pig iron leaves the Blast Furnace hot");
        }

        // ── Data ─────────────────────────────────────────────────────────────

        static readonly string[] HotItems = { "pig_iron", "copper_cathode" };
        static readonly string[] HotInputRecipes = { "steel", "copper_wire" };

        [Test]
        public void Data_OnlyThePigIronAndCopperCathodeAreHot()
        {
            foreach (var it in Resources.LoadAll<ItemSO>("Items"))
                Assert.AreEqual(HotItems.Contains(it.id), it.crewHot, "crew_hot on " + it.id);
        }

        [Test]
        public void Data_OnlyTheRollingMillsTwoRecipesNeedHotInputs_AndTheirInputsAreHot()
        {
            var all = Resources.Load<RecipeDatabaseSO>("RecipeDatabase").allRecipes.Where(r => r != null).ToList();
            foreach (var r in all)
                Assert.AreEqual(HotInputRecipes.Contains(r.id), r.crewHotInput, "crew_hot_input on " + r.id);
            foreach (var id in HotInputRecipes)
            {
                var r = all.Single(x => x.id == id);
                Assert.IsTrue(r.inputs.Any(i => i.item != null && i.item.crewHot), id + " takes a hot item");
            }
        }

        [Test]
        public void Data_TheHeatSecondsConstant_Is40_SoTheHotRangeStays24Tiles()
        {
            var so = UnityEditor.AssetDatabase.LoadAssetAtPath<GameConfigSO>("Assets/Data/settings/game_config.asset");
            Assert.IsNotNull(so);
            Assert.AreEqual(40f, so.crewHeatSeconds, "owner 2026-12-09: faster crew, balance kept: 0.6 tiles/s x 40 s = the same 24-tile hot range");
            Assert.AreEqual(40f, CrewConfig.From(so).HeatSeconds);
            Assert.AreEqual(24f, so.crewHaulSpeed * so.crewHeatSeconds, 1e-3, "a level-1 transporter still carries hot metal 24 tiles");
        }

        // ── Dev commands ─────────────────────────────────────────────────────

        static DevCommandRegistry Registry()
        {
            var reg = new DevCommandRegistry();
            CrewDevCommands.Register(reg);
            return reg;
        }

        [Test]
        public void TheDevCommands_AreRegistered_WithHelpText()
        {
            string help = Registry().GetHelpText();
            StringAssert.Contains("crew money <amount>", help);
            StringAssert.Contains("crew wear <percent>", help);
            StringAssert.Contains("crew build done", help);
            StringAssert.Contains("crew trucks now", help);
        }

        [Test]
        public void TheDevCommands_Refuse_WithoutALiveCrewWorld()
        {
            var reg = Registry();
            Assert.IsNull(CrewService.Instance, "the editor tests run without the service");
            foreach (string cmd in new[] { "crew money 500", "crew wear 40", "crew build done", "crew trucks now" })
                StringAssert.StartsWith("Error", reg.Execute(cmd), cmd);

            // With the service up but the crew world not live, each says so and changes nothing.
            var go = new GameObject("CrewHeatTestService");
            try
            {
                var svc = go.AddComponent<CrewService>();
                Assert.IsFalse(svc.IsLive);
                Assert.AreEqual(CrewResult.NotLive, svc.DevAddMoney(500));
                Assert.AreEqual(-1, svc.DevSetWear(40f));
                Assert.AreEqual(-1, svc.DevFinishSites());
                Assert.AreEqual(-1, svc.DevBringTrucksIn());
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void TheDevCommands_RejectBadNumbers()
        {
            var reg = Registry();
            StringAssert.StartsWith("Error", reg.Execute("crew money abc"));
            StringAssert.StartsWith("Error", reg.Execute("crew wear 140"));
        }

        [Test]
        public void CrewMoney_AddsToTheHeldAndTheLifetimeMoney()
        {
            using var world = new World("CrewHeatMoney");
            var em = world.EntityManager;
            var e = em.CreateEntity(typeof(CrewMoney));
            em.SetComponentData(e, new CrewMoney { Live = 1, Money = 100 });
            using var q = em.CreateEntityQuery(ComponentType.ReadWrite<CrewMoney>());
            Assert.IsTrue(MoneyWallet.Earn(q, 250));
            var m = q.GetSingleton<CrewMoney>();
            Assert.AreEqual(350d, m.Money, 1e-9);
            Assert.AreEqual(250d, m.Lifetime, 1e-9);
        }

        [Test]
        public void CrewWear_SetsEveryWearingBuildingsCondition_AddingTheComponentWhereMissing()
        {
            using var world = new World("CrewHeatWear");
            var em = world.EntityManager;
            var withIt = em.CreateEntity(); em.AddComponentData(withIt, new CrewCondition { Value = 90f });
            var without = em.CreateEntity();
            Assert.AreEqual(2, CrewService.ApplyCondition(em, new[] { withIt, without }, 35f));
            Assert.AreEqual(35f, em.GetComponentData<CrewCondition>(withIt).Value);
            Assert.AreEqual(35f, em.GetComponentData<CrewCondition>(without).Value);
        }

        [Test]
        public void CrewBuildDone_FinishesEverySite()
        {
            using var world = new World("CrewHeatSites");
            var em = world.EntityManager;
            var a = em.CreateEntity(); em.AddComponentData(a, new UnderConstruction { WorkLeft = 12f, Total = 30f });
            var b = em.CreateEntity(); em.AddComponentData(b, new UnderConstruction { WorkLeft = 1f, Total = 30f });
            var built = em.CreateEntity();
            Assert.AreEqual(2, CrewService.CompleteSites(em, new[] { a, b, built }), "an entity that is not a site is skipped");
            Assert.IsFalse(em.HasComponent<UnderConstruction>(a));
            Assert.IsFalse(em.HasComponent<UnderConstruction>(b));
        }

        [Test]
        public void CrewTrucksNow_BringsInEveryAwayTruck_OfTheActiveBays()
        {
            var trucks = new List<CrewTruckSaveData>
            {
                new CrewTruckSaveData { bay = 0, away = 42f },
                new CrewTruckSaveData { bay = 1, away = 0f, item = "steel", qty = 20 },   // waiting at the dock already
                new CrewTruckSaveData { bay = 2, away = 30f },                              // a bay the dock does not have
            };
            Assert.AreEqual(1, CrewTrucks.BringIn(trucks, bays: 2));
            Assert.AreEqual(0.001f, trucks[0].away, 1e-6);
            Assert.AreEqual(30f, trucks[2].away);

            // The next truck step has it arrive with an order.
            var r = CrewTrucks.Step(Cfg, trucks, 2, 0.25f, 0f, null, null, () => "steel", (i, q) => 0d);
            Assert.AreEqual(1, r.NewOrders);
            Assert.AreEqual("steel", trucks[0].item);
            Assert.AreEqual(0f, trucks[0].away);
        }
    }
}
