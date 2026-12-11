using System;
using System.Collections.Generic;
using System.Linq;
using MobileIdleBuilder.Crew;
using NUnit.Framework;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// C11d (2026-12-08): the crew builds the Dyson Sphere. The pure rules (<see cref="CrewMegasite"/>), the job board's site need, the builders'
    /// stage work and their order, the data and the save. The bridge to <see cref="MegastructureService"/> is tested in
    /// <c>MegastructureServiceTests</c> (it needs the service's world).
    /// </summary>
    [TestFixture]
    public class CrewMegasiteTests
    {
        static readonly CrewConfig Cfg = CrewConfig.Default;

        // Stage 1: 10 nodes. Stage 2: 25 nodes + 5 frames. Stage 3: 50 nodes + 20 frames + 2 lenses.
        static CrewPart P(string item, int qty) => new CrewPart { Item = item, Qty = qty };

        static readonly IReadOnlyList<IReadOnlyList<CrewPart>> Stages = new List<IReadOnlyList<CrewPart>>
        {
            new[] { P("dyson_node", 10) },
            new[] { P("dyson_node", 25), P("orbital_frame", 5) },
            new[] { P("dyson_node", 50), P("orbital_frame", 20), P("graviton_lens", 2) },
        };

        // ── The pure rules ───────────────────────────────────────────────────

        [Test]
        public void Needs_AreTheCurrentStagesCosts_LessWhatTheSiteHolds_AndThenWhatIsOnTheWay()
        {
            var held = new Dictionary<string, int> { { "dyson_node", 4 } };
            var left = CrewMegasite.Remaining(Stages[1], k => held.TryGetValue(k, out int v) ? v : 0);
            Assert.AreEqual(2, left.Count);
            Assert.AreEqual(21, left.Single(p => p.Item == "dyson_node").Qty, "25 - 4 on site");
            Assert.AreEqual(5, left.Single(p => p.Item == "orbital_frame").Qty);

            held["orbital_frame"] = 5;
            Assert.AreEqual(1, CrewMegasite.Remaining(Stages[1], k => held.TryGetValue(k, out int v) ? v : 0).Count, "a part that is all there is not wanted");

            // The board takes off what is already on its way.
            var site = new CrewBoardBuilding { Key = 40004, SpotX = 5, SpotY = 5, IsSite = true };
            site.SiteWants.Add(new CrewLabWant { Item = 7, Remaining = 21 });
            site.Incoming[7] = 8;
            var needs = CrewJobBoard.OpenNeeds(new[] { site }, Cfg);
            Assert.AreEqual(1, needs.Count);
            Assert.IsTrue(needs[0].IsSite);
            Assert.AreEqual(13, needs[0].Wanted, "21 lacking - 8 on the way");
            Assert.AreEqual(8, needs[0].OnTheWay);
        }

        [Test]
        public void Holds_AreEveryRemainingStagesCostLessWhatTheSiteHolds()
        {
            Assert.AreEqual(85, CrewMegasite.Hold(Stages, 0, 0, "dyson_node"), "10 + 25 + 50");
            Assert.AreEqual(75, CrewMegasite.Hold(Stages, 1, 0, "dyson_node"), "stage 1 is done");
            Assert.AreEqual(81, CrewMegasite.Hold(Stages, 0, 4, "dyson_node"), "4 are on site");
            Assert.AreEqual(25, CrewMegasite.Hold(Stages, 0, 0, "orbital_frame"));
            Assert.AreEqual(0, CrewMegasite.Hold(Stages, 0, 100, "dyson_node"), "never below 0");
            Assert.AreEqual(0, CrewMegasite.Hold(Stages, 0, 0, "steel"), "not a sphere part");
            Assert.AreEqual(0, CrewMegasite.Hold(Stages, 3, 0, "dyson_node"), "every stage done");
            Assert.AreEqual(0, CrewMegasite.Hold(null, 0, 0, "dyson_node"));
        }

        [Test]
        public void TheOutputLimit_Is20PlusTheStillNeeded_AndNeverBelowTheBuildingsOwn()
        {
            Assert.AreEqual(105, CrewMegasite.OutputLimit(Cfg, 85, 15), "20 + 85");
            Assert.AreEqual(25, CrewMegasite.OutputLimit(Cfg, 5, 15), "20 + 5");
            Assert.AreEqual(15, CrewMegasite.OutputLimit(Cfg, 0, 15), "nothing needed: the building's own");
            Assert.AreEqual(500, CrewMegasite.OutputLimit(Cfg, 5, 500), "a bigger store of its own is kept");
            Assert.AreEqual(20, Cfg.OutCap, "crew_out_cap");
        }

        [Test]
        public void ReadyOnlyWithEveryPartOnASiteThatIsBuilt()
        {
            var held = new Dictionary<string, int> { { "dyson_node", 25 }, { "orbital_frame", 4 } };
            int Held(string k) => held.TryGetValue(k, out int v) ? v : 0;
            Assert.IsFalse(CrewMegasite.Ready(Stages[1], Held, true), "4 of 5 frames");
            held["orbital_frame"] = 5;
            Assert.IsTrue(CrewMegasite.Ready(Stages[1], Held, true));
            Assert.IsFalse(CrewMegasite.Ready(Stages[1], Held, false), "no built site");
            Assert.IsFalse(CrewMegasite.Ready(new CrewPart[0], Held, true), "no stage");
            Assert.IsFalse(CrewMegasite.Ready(null, Held, true));
        }

        [Test]
        public void StageWork_IsDtTimesTheLevelMultiplier_SummedOverBuilders_AndNothingOnAStrikeOrAWalk()
        {
            Assert.AreEqual(1800f, Cfg.StageBuildWork, "crew_stage_build_work");
            Assert.AreEqual(12f, CrewBuild.Rate(Cfg, new[] { 1, 3, 5, 3 }), 1e-5f, "1 + 3 + 5 + 3");
            Assert.AreEqual(6f, CrewBuild.WorkDone(Cfg, 3, 2f, true, false), 1e-5f, "2 s x level 3");
            Assert.AreEqual(0f, CrewBuild.WorkDone(Cfg, 3, 2f, true, true), "on strike");
            Assert.AreEqual(0f, CrewBuild.WorkDone(Cfg, 3, 2f, false, false), "still walking");
        }

        [Test]
        public void TheWorkedExample_Stage1WithThreeLevel1Builders_TakesTenMinutes()
        {
            // 1,800 builder-seconds at 3 per second.
            float rate = CrewBuild.Rate(Cfg, new[] { 1, 1, 1 });
            Assert.AreEqual(3f, rate, 1e-5f);
            Assert.AreEqual(600f, CrewBuild.SecondsLeft(Cfg.StageBuildWork, rate), 1e-3f);
            // The ten nodes reach the site in two loads of a level-1 cart (8 and 2).
            Assert.AreEqual(8, CrewJobBoard.Capacity(Cfg, 1));
        }

        [Test]
        public void Complete_ConsumesTheParts_StartsTheNextStagesWork_AndKeepsWhatIsOver()
        {
            var s = new CrewMegasiteSaveData();
            CrewMegasite.Add(s, "dyson_node", 28);
            CrewMegasite.Add(s, "orbital_frame", 5);
            CrewMegasite.SetWork(s, 1, 0.5f);

            CrewMegasite.Complete(s, Stages[1], 2);
            Assert.AreEqual(3, CrewMegasite.Held(s, "dyson_node"), "28 - 25");
            Assert.AreEqual(0, CrewMegasite.Held(s, "orbital_frame"), "all 5 spent, and dropped from the list");
            CollectionAssert.AreEqual(new[] { "dyson_node" }, s.items);
            Assert.AreEqual(2, s.stage);
            Assert.AreEqual(Cfg.StageBuildWork, CrewMegasite.WorkLeft(Cfg, s, 2), "the next stage starts at 1800");
        }

        [Test]
        public void StageWork_IsSavedPerStage_AndAFreshOrMovedOnSaveStartsFull()
        {
            var s = new CrewMegasiteSaveData();
            Assert.AreEqual(1800f, CrewMegasite.WorkLeft(Cfg, s, 0), "nothing saved: a full stage");
            Assert.AreEqual(1800f, CrewMegasite.WorkLeft(Cfg, null, 0));
            CrewMegasite.SetWork(s, 0, 600f);
            Assert.AreEqual(600f, CrewMegasite.WorkLeft(Cfg, s, 0));
            Assert.AreEqual(1800f, CrewMegasite.WorkLeft(Cfg, s, 1), "it belongs to stage 0");
            Assert.AreEqual(0.6667f, CrewMegasite.Fraction(Cfg, 600f), 1e-3f);
            Assert.AreEqual(66, CrewMegasite.Percent(Cfg, 600f));
            Assert.AreEqual(100, CrewMegasite.Percent(Cfg, 0f));
        }

        [Test]
        public void ThePartsOnSite_AddTakeAndNeverGoBelowZero()
        {
            var s = new CrewMegasiteSaveData();
            CrewMegasite.Add(s, "dyson_node", 8);
            CrewMegasite.Add(s, "dyson_node", 2);
            Assert.AreEqual(10, CrewMegasite.Held(s, "dyson_node"));
            CrewMegasite.Take(s, "dyson_node", 4);
            Assert.AreEqual(6, CrewMegasite.Held(s, "dyson_node"));
            CrewMegasite.Take(s, "dyson_node", 100);
            Assert.AreEqual(0, CrewMegasite.Held(s, "dyson_node"));
            Assert.AreEqual(0, s.items.Count);
            CrewMegasite.Add(s, "", 5);
            CrewMegasite.Add(s, "x", 0);
            Assert.AreEqual(0, s.items.Count);
        }

        // ── The board ────────────────────────────────────────────────────────

        const int Node = 7, Ore = 101, Goods = 103;

        static CrewBoardBuilding Bld(int key, int x, int y) => new CrewBoardBuilding { Key = key, SpotX = x, SpotY = y, OutputCapacity = 20 };

        static CrewBoardBuilding Src(int key, int x, int y, int item, int n) { var b = Bld(key, x, y); b.Out[item] = n; return b; }

        static CrewBoardBuilding Site(int key, int x, int y, int item, int remaining)
        {
            var b = Bld(key, x, y);
            b.IsSite = true;
            b.SiteWants.Add(new CrewLabWant { Item = item, Remaining = remaining });
            return b;
        }

        static CrewBoardBuilding Lab(int key, int x, int y, int remaining)
        {
            var b = Bld(key, x, y);
            b.IsLab = true; b.LabMode = CrewLabMode.Now;
            b.LabWants.Add(new CrewLabWant { Item = Goods, Remaining = remaining, MoneyCost = 100000 });
            return b;
        }

        static CrewBoardBuilding Plant(int key, int x, int y, int coalItem)
        {
            var b = Bld(key, x, y);
            b.IsPlant = true; b.Running = true; b.PlantCoalItem = coalItem; b.PlantCoal = 0;
            return b;
        }

        static CrewBoardBuilding Consumer(int key, int x, int y, int item)
        {
            var b = Bld(key, x, y); b.Running = true;
            b.Inputs.Add(new CrewBoardInput { Item = item, RecipeQty = 3, Have = 0 });
            return b;
        }

        static CrewBoardWorker W(int id, int x = 0, int y = 0) => new CrewBoardWorker { Id = id, X = x, Y = y, Level = 1 };

        [Test]
        public void Board_SiteNeedsComeAfterLabGoods_AndBeforeCoalAndInputs()
        {
            const int coal = 55;
            var stock = Src(1, 0, 0, Node, 100);
            stock.Out[Goods] = 100; stock.Out[Ore] = 100; stock.Out[coal] = 100;
            var site = Site(2, 6, 0, Node, 10);
            var lab = Lab(3, 7, 0, 8);
            var plant = Plant(4, 8, 0, coal);
            var consumer = Consumer(5, 9, 0, Ore);

            var needs = CrewJobBoard.OpenNeeds(new[] { consumer, plant, site, stock, lab }, Cfg);
            CollectionAssert.AreEqual(new[] { CrewJobBoard.PrioLab, CrewJobBoard.PrioSite, CrewJobBoard.PrioCoal, CrewJobBoard.PrioInput },
                needs.Select(n => n.IsLab ? CrewJobBoard.PrioLab : n.IsSite ? CrewJobBoard.PrioSite : n.IsCoal ? CrewJobBoard.PrioCoal : CrewJobBoard.PrioInput).ToArray());
            Assert.IsTrue(CrewJobBoard.PrioLab < CrewJobBoard.PrioSite && CrewJobBoard.PrioSite < CrewJobBoard.PrioCoal, "EngSim: 0, 1, 2");

            var plans = CrewJobBoard.Plan(new[] { consumer, plant, site, stock, lab }, new[] { W(1), W(2) }, Cfg);
            Assert.AreEqual(2, plans.Count);
            Assert.AreEqual(3, plans[0].Dest, "the lab first");
            Assert.AreEqual(2, plans[1].Dest, "then the site, ahead of the plant's coal and the consumer");
            Assert.AreEqual(CrewJobBoard.PrioSite, plans[1].Priority);
            Assert.AreEqual(Node, plans[1].Item);
            Assert.AreEqual(8, plans[1].Qty, "one level-1 cart");
        }

        [Test]
        public void Board_PartsComeFromBuildingOutputsAndPiles_NeverFromTheSiteItself()
        {
            var maker = Src(1, 0, 0, Node, 3);
            var pile = Src(2, 20, 0, Node, 40); pile.IsPile = true; pile.PileCapacity = 100;
            var site = Site(3, 2, 0, Node, 11);
            site.Out[Node] = 50;                       // whatever its Out says, a site is not a source
            var plans = CrewJobBoard.Plan(new[] { site, pile, maker }, new[] { W(1), W(2), W(3) }, Cfg);
            var toSite = plans.Where(p => p.Dest == 3).ToList();
            Assert.AreEqual(2, toSite.Count, "11 wanted: 3 from the maker, then a cart of 8 from the pile");
            CollectionAssert.AreEquivalent(new[] { 1, 2 }, toSite.Select(p => p.Source).ToArray(), "the nearer maker, then the pile");
            Assert.IsFalse(plans.Any(p => p.Source == 3), "the site is never a source");
        }

        [Test]
        public void Board_ASiteStillBeingBuilt_WantsNothingYet()
        {
            var site = Site(3, 2, 0, Node, 12);
            site.UnderConstruction = true;
            Assert.IsEmpty(CrewJobBoard.OpenNeeds(new[] { site, Src(1, 0, 0, Node, 40) }, Cfg));
        }

        [Test]
        public void Parts_AreNeverOrderedSpotSoldOrSentToSurplus_WhileTheSphereNeedsThem()
        {
            var held = new CrewMegasiteSaveData();
            Func<string, int> hold = k => CrewMegasite.Hold(Stages, 0, CrewMegasite.Held(held, k), k);

            // Surplus: a maker full of nodes keeps them (the site's need is what moves them), a maker full of steel does not.
            var maker = Src(1, 0, 0, Node, 20); maker.OutputCapacity = 20;
            var steel = Src(2, 0, 5, Ore, 20); steel.OutputCapacity = 20;
            var dock = Bld(3, 10, 0); dock.IsDock = true;
            var plans = CrewJobBoard.Plan(new[] { maker, steel, dock }, new[] { W(1), W(2) }, Cfg, null, id => id == Node ? hold("dyson_node") : 0);
            Assert.IsTrue(plans.All(p => p.Item != Node), "sphere parts stay in the output");
            Assert.IsTrue(plans.Any(p => p.Item == Ore), "other goods still go to the dock");

            // Orders and the spot sale: later stages' parts are held back too.
            var rng = new CrewRng(5u);
            for (int i = 0; i < 12; i++)
                Assert.AreEqual("steel", CrewTrucks.PickItem(new List<string> { "dyson_node", "orbital_frame", "steel" }, null, k => hold(k), ref rng),
                    "nodes and frames are never ordered, with stages 2 and 3 still to come");

            var stock = new FakeStock(new Dictionary<string, int> { { "dyson_node", 9 }, { "orbital_frame", 9 }, { "steel", 9 } });
            CrewTrucks.SpotSale(Cfg, stock, stock.Items(), new HashSet<string>(), k => hold(k), k => 10d, out int sold);
            Assert.AreEqual(9, sold, "only the steel");
            Assert.AreEqual(9, stock.Count("dyson_node"));
            Assert.AreEqual(9, stock.Count("orbital_frame"));
            Assert.AreEqual(0, stock.Count("steel"));

            // Once the site holds every part of every stage, nothing is held back.
            CrewMegasite.Add(held, "dyson_node", 85);
            Assert.AreEqual(0, hold("dyson_node"));
        }

        sealed class FakeStock : ICrewStock
        {
            readonly Dictionary<string, int> _d;
            public FakeStock(Dictionary<string, int> d) { _d = d; }
            public int Count(string item) => _d.TryGetValue(item, out int v) ? v : 0;
            public void Take(string item, int qty) => _d[item] = Math.Max(0, Count(item) - qty);
            public List<string> Items() => _d.Where(kv => kv.Value > 0).Select(kv => kv.Key).ToList();
        }

        // ── Builders in an ECS world ─────────────────────────────────────────

        sealed class Def { public Entity E; public int Key; public bool Wears; public float Condition = 100f; }

        sealed class Rig : IDisposable
        {
            public World World = new World("CrewMegasiteRig");
            public EntityManager Em;
            public CrewFlowFieldCache Cache;
            public CrewAgentSync Sync;
            public CrewHauler Hauler;
            public CrewConfig Cfg = CrewConfig.Default;
            public readonly Vector2Int Spawn = new Vector2Int(10, 3);
            public readonly List<CrewWorkerSaveData> Roster = new List<CrewWorkerSaveData>();
            public readonly List<CrewBuildingInfo> Infos = new List<CrewBuildingInfo>();
            public readonly List<Def> Defs = new List<Def>();
            public CrewStageJob Stage;

            public Rig(int size = 20)
            {
                Em = World.EntityManager;
                Cache = new CrewFlowFieldCache(size, size, 64);
                Sync = new CrewAgentSync(Em);
                Hauler = new CrewHauler(Em, Sync);
            }

            public Def Place(int x, int y, float work = 0f, bool wears = false, float condition = 100f)
            {
                var e = Em.CreateEntity();
                Em.AddComponentData(e, new BuildingInventoryConfig { OutputCapacity = 20, InputCapacity = 20 });
                Em.AddBuffer<BuildingInputSlot>(e);
                Em.AddBuffer<BuildingOutputSlot>(e);
                if (work > 0f) Em.AddComponentData(e, new UnderConstruction { WorkLeft = work, Total = 30f });
                Cache.SetBlocked(x, y, true);
                var info = new CrewBuildingInfo { PosKey = CrewRules.PosKey(x, y), Box = new CrewBox(x, y, 1, 1) };
                Infos.Add(info);
                var d = new Def { E = e, Key = info.PosKey, Wears = wears, Condition = condition };
                Defs.Add(d);
                return d;
            }

            public Def PlaceSite(int x, int y, float work = 1800f)
            {
                var d = Place(x, y);
                Stage = new CrewStageJob { Open = true, Key = d.Key, WorkLeft = work };
                return d;
            }

            public CrewWorkerSaveData Hire(int id, int level = 1, int mode = CrewWear.ModeBuild)
            {
                var w = new CrewWorkerSaveData { id = id, role = CrewRules.Builder, level = level, postPosKey = CrewRules.NoPost, buildMode = mode };
                Roster.Add(w);
                return w;
            }

            public void Sync_(bool entering = false) => Sync.Sync(Roster, Infos, Spawn, true, Cfg, Cache, entering);

            public List<CrewHaulBuilding> Snapshot()
            {
                var list = new List<CrewHaulBuilding>();
                foreach (var d in Defs)
                {
                    var hb = CrewHaulBuilding.Read(Em, d.E, d.Key, false);
                    int spot = Sync.SpotCell(d.Key);
                    hb.Board.HasSpot = spot >= 0;
                    if (spot >= 0) { hb.Board.SpotX = spot % Cache.Width; hb.Board.SpotY = spot / Cache.Width; }
                    if (Em.HasComponent<UnderConstruction>(d.E))
                    {
                        hb.Board.UnderConstruction = true;
                        hb.Board.BuildLeft = Em.GetComponentData<UnderConstruction>(d.E).WorkLeft;
                    }
                    hb.Board.Wears = d.Wears;
                    hb.Board.Condition = d.Condition;
                    list.Add(hb);
                }
                return list;
            }

            public void Tick(float dt = 0.25f) => Hauler.Tick(Roster, Cfg, Cache, Snapshot(), null, dt, 0f, Stage);

            public Entity AgentEntity(int id)
            {
                Assert.IsTrue(Sync.TryGetAgent(id, out var e), "agent " + id);
                return e;
            }

            public CrewAgent Agent(int id) => Em.GetComponentData<CrewAgent>(AgentEntity(id));
            public int SpotOf(Def d) => Sync.SpotCell(d.Key);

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

            public void Dispose()
            {
                World.Dispose();
                Cache.Dispose();
            }
        }

        [Test]
        public void Builders_PutTheStageUp_AtTheEntrance_DtTimesTheirLevels_SummedAndStoppedByAStrike()
        {
            using var rig = new Rig();
            var site = rig.PlaceSite(10, 7);
            var a = rig.Hire(1, level: 1);
            var b = rig.Hire(2, level: 3);
            var c = rig.Hire(3, level: 2);
            rig.Sync_(entering: true);
            rig.Tick();
            Assert.AreEqual(site.Key, a.buildSite, "an idle Build builder takes the stage when no site is open");
            Assert.AreEqual(rig.SpotOf(site), rig.Cache.DestCells[rig.Agent(1).Target], "it walks to the site's entrance");
            rig.Tick(2f);
            Assert.AreEqual(1800f, rig.Stage.WorkLeft, "still walking: nothing removed");

            rig.Arrive(1); rig.Arrive(2); rig.Arrive(3);
            c.striking = true;
            rig.Tick(2f);
            Assert.AreEqual(1800f - 2f * (1 + 3), rig.Stage.WorkLeft, 1e-3f, "2 s x (1 + 3): the striker adds nothing");
            Assert.AreEqual(2, rig.Stage.Working);
            Assert.AreEqual(3, rig.Stage.Heading);
            Assert.AreEqual(4f, rig.Stage.Rate, 1e-5f);

            c.striking = false;
            rig.Tick(1f);
            Assert.AreEqual(1800f - 8f - 6f, rig.Stage.WorkLeft, 1e-3f, "1 s x (1 + 3 + 2)");
            Assert.IsFalse(rig.Stage.Done);
            rig.Stage.WorkLeft = 3f;
            rig.Tick(1f);
            Assert.IsTrue(rig.Stage.Done, "at 0 the service completes the stage");
            Assert.AreEqual(0f, rig.Stage.WorkLeft);
        }

        [Test]
        public void Builders_ConstructionSitesComeBeforeTheStage()
        {
            using var rig = new Rig();
            var site = rig.PlaceSite(10, 7);
            var building = rig.Place(3, 15, work: 30f);
            var w = rig.Hire(1);
            rig.Sync_(entering: true);
            rig.Tick();
            Assert.AreEqual(building.Key, w.buildSite, "the construction site first, though the stage is nearer");
            rig.Arrive(1);
            rig.Tick(5f);
            Assert.AreEqual(1800f, rig.Stage.WorkLeft, "no stage work while a site is open");

            rig.Em.RemoveComponent<UnderConstruction>(building.E);   // the site is built
            rig.Tick();
            Assert.AreEqual(site.Key, w.buildSite, "then the stage");
        }

        [Test]
        public void Builders_ABuilderOnTheStageLeavesItWhenANewSiteAppears()
        {
            using var rig = new Rig();
            var site = rig.PlaceSite(10, 7);
            var w = rig.Hire(1);
            rig.Sync_(entering: true);
            rig.Tick();
            rig.Arrive(1);
            rig.Tick(2f);
            Assert.AreEqual(site.Key, w.buildSite);
            Assert.AreEqual(1798f, rig.Stage.WorkLeft, 1e-3f);

            var newSite = rig.Place(3, 15, work: 30f);
            rig.Sync_();
            rig.Tick();
            Assert.AreEqual(newSite.Key, w.buildSite, "construction comes first");
        }

        [Test]
        public void Builders_TheStageComesBeforeMaintenance_ForABuildBuilder()
        {
            using var rig = new Rig();
            var site = rig.PlaceSite(10, 7);
            var worn = rig.Place(3, 15, wears: true, condition: 40f);
            var build = rig.Hire(1);
            rig.Sync_(entering: true);
            rig.Tick();
            Assert.AreEqual(site.Key, build.buildSite, "the stage, not the worn building");

            rig.Stage.Open = false;   // parts missing: nothing to put up
            build.buildSite = 0;
            rig.Tick();
            Assert.AreEqual(worn.Key, build.buildSite, "with no stage work open a Build builder keeps buildings up");
        }

        [Test]
        public void Builders_AMaintainBuilderKeepsBuildingsUp_AndDoesNotHelpOnTheStage()
        {
            // EngSim has no Maintain mode (no wear in the sandbox), so all of its builders put the stage up. Here the Build builders do,
            // as they do the construction sites; a Maintain builder stays on upkeep.
            using var rig = new Rig();
            var site = rig.PlaceSite(10, 7);
            var worn = rig.Place(3, 15, wears: true, condition: 40f);
            var maintain = rig.Hire(1, mode: CrewWear.ModeMaintain);
            rig.Sync_(entering: true);
            rig.Tick();
            Assert.AreEqual(worn.Key, maintain.buildSite);
            rig.Arrive(1);
            rig.Tick(3f);
            Assert.AreEqual(1800f, rig.Stage.WorkLeft, "no stage work from a Maintain builder");

            var other = rig.Hire(2, mode: CrewWear.ModeMaintain);
            maintain.buildSite = 0;
            rig.Defs.Single(d => d.Key == worn.Key).Condition = 100f;   // nothing to repair now
            rig.Sync_();
            rig.Tick();
            Assert.AreEqual(0, maintain.buildSite, "with nothing worn a Maintain builder goes home, not to the stage");
            Assert.AreNotEqual(site.Key, other.buildSite);
        }

        [Test]
        public void Builders_ANoStageJob_ChangesNothing()
        {
            using var rig = new Rig();
            var building = rig.Place(3, 15, work: 30f);
            var w = rig.Hire(1);
            rig.Sync_(entering: true);
            rig.Tick();
            Assert.AreEqual(building.Key, w.buildSite, "construction works as in C6b with no stage job");
        }

        // ── Data ─────────────────────────────────────────────────────────────

        static BuildingSO Building(string id) => Resources.Load<BuildingDatabaseSO>("BuildingDatabase").allBuildings.Single(b => b != null && b.id == id);

        static GameConfigSO Config()
        {
            var so = UnityEditor.AssetDatabase.LoadAssetAtPath<GameConfigSO>("Assets/Data/settings/game_config.asset");
            Assert.IsNotNull(so, "game config asset");
            return so;
        }

        [Test]
        public void Data_TheSiteIsFree_4x4_CrewWorldOnly_AndGatedByDysonEngineering()
        {
            var b = Building(CrewMegasite.SiteId);
            Assert.AreEqual(0, b.moneyCost, "free");
            Assert.AreEqual(new Vector2Int(4, 4), b.footprint);
            Assert.AreEqual(WorldGate.Engineering, b.world);
            Assert.AreEqual("dyson_engineering", b.requiredResearch.id);
            Assert.IsFalse(b.availableFromStart);
            Assert.IsFalse(b.baseOnly, "built by the player, by builders, like any building");
            Assert.AreEqual("MegaSite", b.structureKind.ToString(), "the Forge glow site (owner pick 2026-12-09)");
            Assert.IsFalse(b.requiresPower);
            Assert.IsEmpty(b.supportedRecipes);
            Assert.AreEqual(1, Resources.Load<BuildingDatabaseSO>("BuildingDatabase").allBuildings.Count(x => x != null && x.buildingId == b.buildingId), "a unique building id");
            Assert.IsTrue(BuildingUnlocks.IsUnlocked(b, id => id == "dyson_engineering", Resources.Load<ResearchDatabaseSO>("ResearchDatabase").allResearch));
            Assert.IsFalse(BuildingUnlocks.IsUnlocked(b, id => false, Resources.Load<ResearchDatabaseSO>("ResearchDatabase").allResearch));
            var research = Resources.Load<ResearchDatabaseSO>("ResearchDatabase").allResearch.Single(r => r != null && r.id == "dyson_engineering");
            CollectionAssert.Contains(research.unlocksBuildings, b);
        }

        [Test]
        public void Data_OnePerWorld_AndOnlyTheSiteIs()
        {
            var all = Resources.Load<BuildingDatabaseSO>("BuildingDatabase").allBuildings.Where(x => x != null).ToArray();
            CollectionAssert.AreEqual(new[] { CrewMegasite.SiteId }, all.Where(x => x.onePerWorld).Select(x => x.id).ToArray());
            Assert.IsTrue(CrewMegasite.BlocksSecond(true, 1), "a second is refused, even while the first is still a site");
            Assert.IsFalse(CrewMegasite.BlocksSecond(true, 0));
            Assert.IsFalse(CrewMegasite.BlocksSecond(false, 5), "other buildings may be placed as often as before");
        }

        [Test]
        public void Data_TheSiteCannotBeMovedOrRemovedOnceAStageIsUp()
        {
            Assert.IsFalse(CrewMegasite.Locked(CrewMegasite.SiteId, 0), "free to move until a stage is up");
            Assert.IsTrue(CrewMegasite.Locked(CrewMegasite.SiteId, 1));
            Assert.IsFalse(CrewMegasite.Locked("storage_pile", 3), "only the site");
            var site = Building(CrewMegasite.SiteId);
            Assert.IsTrue(BaseBuildingRules.CanRemoveAt(site, 4, 4, null), "no stage up (or no service): it may go");
            Assert.IsTrue(BaseBuildingRules.CanMoveAt(site, 4, 4, null));
            StringAssert.Contains("once a stage is up", BaseBuildingRules.RefusalText(site));
        }

        [Test]
        public void Data_TheSiteDoesNotWear_AndIsAlwaysNormalPriority()
        {
            Assert.IsFalse(CrewWear.Wears(CrewMegasite.SiteId));
            Assert.IsTrue(CrewWear.Wears("blast_furnace"));
            Assert.IsTrue(new CrewBoardBuilding { IsSite = true, Priority = CrewPriority.Off }.EffectivePriority == CrewPriority.Normal);
        }

        [Test]
        public void Data_TheConfigHasTheStageWorkAndTheOutputCap()
        {
            Assert.AreEqual(1800f, Config().crewStageBuildWork, "crew_stage_build_work in the imported config");
            Assert.AreEqual(20, Config().crewOutCap, "crew_out_cap");
            var c = CrewConfig.From(Config());
            Assert.AreEqual(1800f, c.StageBuildWork);
            Assert.AreEqual(20, c.OutCap);
        }

        // ── Saves ────────────────────────────────────────────────────────────

        [Test]
        public void Save_ThePartsAndTheStageWork_RoundTrip_AndOlderSavesStartEmpty()
        {
            var run = new CurrentRunData();
            CrewMegasite.Add(run.crewMegasite, "dyson_node", 8);
            CrewMegasite.Add(run.crewMegasite, "orbital_frame", 3);
            CrewMegasite.SetWork(run.crewMegasite, 1, 420.5f);
            var back = JsonUtility.FromJson<CurrentRunData>(JsonUtility.ToJson(run));
            Assert.AreEqual(8, CrewMegasite.Held(back.crewMegasite, "dyson_node"));
            Assert.AreEqual(3, CrewMegasite.Held(back.crewMegasite, "orbital_frame"));
            Assert.AreEqual(420.5f, CrewMegasite.WorkLeft(Cfg, back.crewMegasite, 1));
            Assert.AreEqual(1800f, CrewMegasite.WorkLeft(Cfg, back.crewMegasite, 0), "a different stage starts full");

            var old = JsonUtility.FromJson<CurrentRunData>("{\"money\":5}");
            Assert.IsNotNull(old.crewMegasite, "an older save has an empty site");
            Assert.AreEqual(0, CrewMegasite.Held(old.crewMegasite, "dyson_node"));
            Assert.AreEqual(1800f, CrewMegasite.WorkLeft(Cfg, old.crewMegasite, 0));
        }

        [Test]
        public void Save_TheSiteIsABuildingLikeAnyOther()
        {
            var b = new BuildingSaveData { buildingId = Building(CrewMegasite.SiteId).buildingId, recipeId = -1, position = new[] { 6, 6 }, level = 1, buildWork = 12f };
            var back = JsonUtility.FromJson<BuildingSaveData>(JsonUtility.ToJson(b));
            Assert.AreEqual(52, back.buildingId);
            Assert.AreEqual(12f, back.buildWork, "a site still under construction keeps its work");
        }
    }
}
