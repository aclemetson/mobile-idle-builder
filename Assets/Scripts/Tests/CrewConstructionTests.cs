using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Unity.Core;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using MobileIdleBuilder.Crew;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// C6b: construction sites and builders. The pure rules (<see cref="CrewBuild"/>), what a site does not do (the board, power, the
    /// production and harvesting systems), the builders in an ECS world (<see cref="CrewHauler"/>), the saves and the data.
    /// </summary>
    [TestFixture]
    public class CrewConstructionTests
    {
        static readonly CrewConfig Cfg = CrewConfig.Default;

        static CrewSite Site(int key, int x, int y, float left = 30f) => new CrewSite { Key = key, SpotX = x, SpotY = y, WorkLeft = left };

        // ── CrewBuild: the pure rules ────────────────────────────────────────

        [Test]
        public void Nearest_PicksTheClosestSite_ByManhattanDistance_TiesKeepTheEarlier()
        {
            var sites = new[] { Site(1, 10, 10), Site(2, 4, 4), Site(3, 6, 4) };
            Assert.AreEqual(1, CrewBuild.Nearest(sites, 5, 4), "(4,4) is 1 away, (6,4) is 1 away: the earlier one wins");
            Assert.AreEqual(2, CrewBuild.Nearest(sites, 7, 4), "(6,4) is 1 away");
            Assert.AreEqual(0, CrewBuild.Nearest(sites, 10, 11), "(10,10) is 1 away");
        }

        [Test]
        public void Nearest_SkipsFinishedSitesAndSitesItCannotWalkTo()
        {
            var sites = new[] { Site(1, 4, 4, left: 0f), Site(2, 6, 4), Site(3, 9, 9) };
            Assert.AreEqual(1, CrewBuild.Nearest(sites, 4, 4), "a built site is not a target");
            int Dist(int ax, int ay, int bx, int by) => bx == 6 ? CrewJobBoard.Unreachable : CrewJobBoard.Manhattan(ax, ay, bx, by);
            Assert.AreEqual(2, CrewBuild.Nearest(sites, 4, 4, Dist), "(6,4) is cut off");
        }

        [Test]
        public void Nearest_WithNoSites_IsMinusOne_SoTheBuilderGoesHome()
        {
            Assert.AreEqual(-1, CrewBuild.Nearest(new CrewSite[0], 5, 5));
            Assert.AreEqual(-1, CrewBuild.Nearest(null, 5, 5));
            Assert.AreEqual(-1, CrewBuild.Nearest(new[] { Site(1, 4, 4, left: 0f) }, 5, 5), "only finished sites");
        }

        [Test]
        public void Work_IsDtTimesTheLevelMultiplier_AndSumsOverBuilders()
        {
            Assert.AreEqual(2f, CrewBuild.WorkDone(Cfg, 1, 2f, atSite: true, striking: false));
            Assert.AreEqual(6f, CrewBuild.WorkDone(Cfg, 3, 2f, atSite: true, striking: false), "a level-3 builder is x3");
            Assert.AreEqual(4f, CrewBuild.Rate(Cfg, new[] { 1, 3 }), "one L1 and one L3 together remove 4 a second");
            Assert.AreEqual(0f, CrewBuild.Rate(Cfg, null));
        }

        [Test]
        public void Work_AStrikeOrAWalkStopsIt()
        {
            Assert.AreEqual(0f, CrewBuild.WorkDone(Cfg, 1, 2f, atSite: true, striking: true), "on strike");
            Assert.AreEqual(0f, CrewBuild.WorkDone(Cfg, 1, 2f, atSite: false, striking: false), "not at the entrance yet");
            Assert.AreEqual(0f, CrewBuild.WorkDone(Cfg, 1, 0f, atSite: true, striking: false), "no time passed");
        }

        [Test]
        public void ASite_IsDoneAtZero_AndNeverGoesBelow()
        {
            Assert.IsFalse(CrewBuild.IsDone(0.01f));
            float left = CrewBuild.Apply(30f, 29.99f);
            Assert.IsFalse(CrewBuild.IsDone(left));
            Assert.IsTrue(CrewBuild.IsDone(CrewBuild.Apply(left, 1f)));
            Assert.AreEqual(0f, CrewBuild.Apply(2f, 50f), "clamped at 0");
            Assert.IsTrue(CrewBuild.IsSite(30f));
            Assert.IsFalse(CrewBuild.IsSite(0f), "0 is a built building (every older save)");
        }

        [Test]
        public void Percent_ReadsHowMuchIsUp_AndOnlyHits100WhenFinished()
        {
            Assert.AreEqual(0, CrewBuild.Percent(30f, 30f));
            Assert.AreEqual(63, CrewBuild.Percent(11.1f, 30f), "63%: 18.9 of 30 done");
            Assert.AreEqual(99, CrewBuild.Percent(0.1f, 30f));
            Assert.AreEqual(100, CrewBuild.Percent(0f, 30f));
            Assert.AreEqual(0.5f, CrewBuild.Fraction(15f, 30f), 1e-6f);
            Assert.AreEqual(30f, CrewBuild.TotalFor(Cfg, 12f), "a part-built site still reads against the configured total");
            Assert.AreEqual(40f, CrewBuild.TotalFor(Cfg, 40f), "a save from before a retune can hold more");
        }

        [Test]
        public void Placement_IsASiteOnlyForTheCrewWorldsOwnBuildings_NotBaseOnesAndNotDuringTheTutorial()
        {
            Assert.AreEqual(30f, CrewBuild.WorkForPlacement(Cfg, true, true, false, false), "crew_build_work builder-seconds");
            Assert.AreEqual(0f, CrewBuild.WorkForPlacement(Cfg, false, true, false, false), "another world: instant");
            Assert.AreEqual(0f, CrewBuild.WorkForPlacement(Cfg, true, false, false, false), "not a crew-world building");
            Assert.AreEqual(0f, CrewBuild.WorkForPlacement(Cfg, true, true, true, false), "the dock, lab and first plant stand built");
            Assert.AreEqual(0f, CrewBuild.WorkForPlacement(Cfg, true, true, false, true), "no sites while the tutorial runs");
        }

        [Test]
        public void ASite_HasNoRole_AndGivesNoBeds()
        {
            Assert.IsNull(CrewBuild.Role("smelter", true), "nobody can be posted on a site");
            Assert.AreEqual("smelter", CrewBuild.Role("smelter", false));
            Assert.AreEqual(1, CrewBuild.CountBuilt(new[] { true, false, true }), "two of three quarters are still sites");
            var crew = new List<CrewWorkerSaveData> { new CrewWorkerSaveData { id = 1, role = "smelter", level = 1, postPosKey = 9 } };
            Assert.AreEqual(0f, CrewRules.WorkUnits(Cfg, crew, CrewBuild.Role("smelter", true)), "a worker posted before it was a site counts 0");
            Assert.AreEqual(Cfg.BaseBeds, CrewRules.Beds(Cfg, CrewBuild.CountBuilt(new[] { true })), "a quarters under construction adds no beds");
        }

        // ── The board does not see a site ────────────────────────────────────

        const int Coal = 7, Ore = 3;

        [Test]
        public void Board_ASiteHasNoNeeds_NoCoalAndNoInputs()
        {
            var plant = new CrewBoardBuilding { Key = 10010, SpotX = 1, SpotY = 1, Running = true, IsPlant = true, PlantCoalItem = Coal, UnderConstruction = true };
            var roaster = new CrewBoardBuilding { Key = 30030, SpotX = 3, SpotY = 3, Running = true, UnderConstruction = true };
            roaster.Inputs.Add(new CrewBoardInput { Item = Ore, RecipeQty = 2, Have = 0 });
            Assert.IsEmpty(CrewJobBoard.OpenNeeds(new[] { plant, roaster }, Cfg));
            plant.UnderConstruction = false;
            Assert.AreEqual(1, CrewJobBoard.OpenNeeds(new[] { plant, roaster }, Cfg).Count, "built, the plant wants its coal");
            roaster.UnderConstruction = false;
            Assert.AreEqual(2, CrewJobBoard.OpenNeeds(new[] { plant, roaster }, Cfg).Count, "and so does the roaster");
        }

        [Test]
        public void Board_ASiteIsNeitherASourceNorADestination()
        {
            var pile = new CrewBoardBuilding { Key = 20020, SpotX = 2, SpotY = 2, IsPile = true, PileCapacity = 100, UnderConstruction = true };
            pile.Out[Coal] = 50;
            var plant = new CrewBoardBuilding { Key = 10010, SpotX = 1, SpotY = 1, Running = true, IsPlant = true, PlantCoalItem = Coal, PlantCoal = 0 };
            var idle = new[] { new CrewBoardWorker { Id = 1, X = 2, Y = 2, Level = 1 } };
            Assert.IsEmpty(CrewJobBoard.Plan(new[] { plant, pile }, idle, Cfg), "a pile that is still a site holds nothing a transporter may take");
            pile.UnderConstruction = false;
            Assert.AreEqual(1, CrewJobBoard.Plan(new[] { plant, pile }, idle, Cfg).Count, "built, it feeds the plant");

            // And nothing is hauled to a site: a harvester's output goes nowhere when the only pile is unbuilt.
            var harvester = new CrewBoardBuilding { Key = 40040, SpotX = 4, SpotY = 4, OutputCapacity = 20 };
            harvester.Out[Ore] = 20;
            var site = new CrewBoardBuilding { Key = 50050, SpotX = 5, SpotY = 5, IsPile = true, PileCapacity = 100, UnderConstruction = true };
            Assert.IsEmpty(CrewJobBoard.Plan(new[] { harvester, site }, idle, Cfg), "surplus does not go to a pile under construction");
        }

        // ── Power: a site supplies, relays and draws nothing ─────────────────

        static CrewPowerNode PlantNode(int key, int x, int y, float supply, bool site = false) =>
            new CrewPowerNode { Key = key, MinX = x, MinY = y, MaxX = x + 1, MaxY = y + 1, Influence = 5f, Link = 6f, IsPlant = true, Supply = supply, UnderConstruction = site };

        static CrewPowerNode PoleNode(int key, int x, int y, bool site = false) =>
            new CrewPowerNode { Key = key, MinX = x, MinY = y, MaxX = x, MaxY = y, Influence = 5f, Link = 6f, UnderConstruction = site };

        static CrewPowerUser PowerUser(int key, int x, int y, bool site = false) =>
            new CrewPowerUser { Key = key, MinX = x, MinY = y, MaxX = x, MaxY = y, Draw = 100f, Working = true, UnderConstruction = site };

        [Test]
        public void Power_APlantUnderConstructionSupplies_NothingAndFormsNoNetwork()
        {
            var sol = CrewPower.Solve(new[] { PlantNode(30030, 3, 3, 400f, site: true) }, new[] { PowerUser(50030, 5, 3) });
            Assert.AreEqual(0, sol.Networks.Count);
            Assert.IsNull(sol.NetworkFor(50030), "the roaster has no power");
            Assert.AreEqual(0f, CrewPower.BuildingRatio(1, sol.NetworkFor(50030)));

            var built = CrewPower.Solve(new[] { PlantNode(30030, 3, 3, 400f) }, new[] { PowerUser(50030, 5, 3) });
            Assert.AreEqual(400f, built.NetworkFor(50030).Supply, "built, the same plant powers it");
        }

        [Test]
        public void Power_APoleUnderConstructionRelaysNothing_AndABuildingUnderConstructionDrawsNothing()
        {
            // The plant at x3-4 and a far roaster at x13: only a pole at x9 chains them.
            var far = new[] { PowerUser(130030, 13, 3) };
            var withSite = CrewPower.Solve(new[] { PlantNode(30030, 3, 3, 400f), PoleNode(90030, 9, 3, site: true) }, far);
            Assert.IsNull(withSite.NetworkFor(130030), "a pole that is still a site carries no power");
            var withPole = CrewPower.Solve(new[] { PlantNode(30030, 3, 3, 400f), PoleNode(90030, 9, 3) }, far);
            Assert.IsNotNull(withPole.NetworkFor(130030), "built, it does");

            var users = new[] { PowerUser(50030, 5, 3), PowerUser(60030, 6, 3, site: true) };
            var sol = CrewPower.Solve(new[] { PlantNode(30030, 3, 3, 400f) }, users);
            Assert.AreEqual(100f, sol.Networks[0].Demand, "the site draws nothing");
            Assert.IsNull(sol.NetworkFor(60030));
        }

        // ── Production and harvesting skip a site ────────────────────────────

        [TestFixture]
        public class SystemTests
        {
            World _world; EntityManager _em;

            [SetUp] public void SetUp() { _world = new World("CrewConstructionTest"); _em = _world.EntityManager; }
            [TearDown] public void TearDown() { if (_world.IsCreated) _world.Dispose(); }

            void Tick<T>(float dt) where T : unmanaged, ISystem
            {
                if (_world.GetExistingSystem<T>() == SystemHandle.Null)
                {
                    var sim = _world.CreateSystemManaged<SimulationSystemGroup>();
                    sim.AddSystemToUpdateList(_world.CreateSystem<T>());
                    sim.SortSystems();
                }
                _world.SetTime(new TimeData(0, dt));
                _world.Update();
            }

            Entity Crafter(bool site)
            {
                var player = _em.CreateEntity();
                _em.AddComponent<PlayerInventoryTag>(player);
                var inv = _em.AddBuffer<InventorySlot>(player);
                SlotBufferUtils.AddToInventory(ref inv, 1, 50);
                var e = _em.CreateEntity();
                _em.AddComponentData(e, new BuildingData { IsActive = true, ProductionSpeed = 1f });
                _em.AddComponentData(e, new RecipeProcessData { RecipeID = 1, CraftTime = 10f });
                _em.AddBuffer<RecipeInputSlot>(e).Add(new RecipeInputSlot { ItemID = 1, Quantity = 2 });
                _em.AddBuffer<RecipeOutputSlot>(e).Add(new RecipeOutputSlot { ItemID = 4, Quantity = 1 });
                _em.AddBuffer<BuildingInputSlot>(e);
                _em.AddBuffer<BuildingOutputSlot>(e);
                _em.AddComponentData(e, new BuildingInventoryConfig { OutputCapacity = 20, InputCapacity = 20 });
                _em.AddComponentData(e, new CrewStaff { WorkMult = 1f });
                if (site) _em.AddComponentData(e, new UnderConstruction { WorkLeft = 30f, Total = 30f });
                return e;
            }

            Entity Harvester(bool site)
            {
                var e = _em.CreateEntity();
                _em.AddComponentData(e, new CollectorData { OutputRate = 1f, Timer = 0f });
                _em.AddComponentData(e, new BuildingData { IsActive = true });
                _em.AddBuffer<RecipeOutputSlot>(e).Add(new RecipeOutputSlot { ItemID = 3, Quantity = 1 });
                _em.AddBuffer<BuildingOutputSlot>(e);
                _em.AddComponentData(e, new BuildingInventoryConfig { OutputCapacity = 20 });
                _em.AddComponentData(e, new CrewStaff { WorkMult = 1f });
                if (site) _em.AddComponentData(e, new UnderConstruction { WorkLeft = 30f, Total = 30f });
                return e;
            }

            [Test]
            public void Production_ASiteMakesNothing_UntilItIsBuilt()
            {
                var e = Crafter(site: true);
                Tick<ProductionSystem>(5f);
                Assert.AreEqual(0f, _em.GetComponentData<RecipeProcessData>(e).Progress, "a site does not craft");
                Assert.IsFalse(_em.GetComponentData<RecipeProcessData>(e).IsCrafting);

                _em.RemoveComponent<UnderConstruction>(e);   // the builders finish it
                Tick<ProductionSystem>(1f);
                Assert.AreEqual(1f, _em.GetComponentData<RecipeProcessData>(e).Progress, 1e-4f, "it works once built");
            }

            [Test]
            public void Collector_ASiteHarvestsNothing_UntilItIsBuilt()
            {
                var e = Harvester(site: true);
                Tick<CollectorSystem>(5f);
                Assert.AreEqual(0f, _em.GetComponentData<CollectorData>(e).Timer, 1e-5f, "its timer holds");
                Assert.AreEqual(0, SlotBufferUtils.CountInOutputBuffer(_em.GetBuffer<BuildingOutputSlot>(e), 3));

                _em.RemoveComponent<UnderConstruction>(e);
                Tick<CollectorSystem>(1f);
                Assert.Greater(_em.GetComponentData<CollectorData>(e).Timer + SlotBufferUtils.CountInOutputBuffer(_em.GetBuffer<BuildingOutputSlot>(e), 3), 0f,
                    "built, the harvester runs (its timer moved or an item came out)");
            }
        }

        // ── Placement ────────────────────────────────────────────────────────

        static BuildingSO Building(string id) => Resources.Load<BuildingDatabaseSO>("BuildingDatabase").allBuildings.Single(b => b != null && b.id == id);

        [Test]
        public void Placement_BuildingPlacer_AddsAnUnderConstructionOnlyWhenGivenWork()
        {
            using var world = new World("CrewConstructionPlacer");
            var go = new GameObject("placer");
            try
            {
                var placer = go.AddComponent<BuildingPlacer>();
                typeof(BuildingPlacer).GetField("_em", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .SetValue(placer, world.EntityManager);
                var roaster = Building("roaster");
                Assert.IsTrue(placer.PlaceBuilding(2, 2, roaster, null, buildWork: 30f));
                Assert.IsTrue(placer.PlaceBuilding(8, 8, roaster, null));
                Assert.IsTrue(placer.PlaceBuilding(14, 14, roaster, null, buildWork: 12f));

                using var q = world.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<BuildingData>(), ComponentType.ReadOnly<GridPosition>());
                using var all = q.ToEntityArray(Unity.Collections.Allocator.Temp);
                Assert.AreEqual(3, all.Length);
                foreach (var e in all)
                {
                    int x = world.EntityManager.GetComponentData<GridPosition>(e).Cell.x;
                    bool has = world.EntityManager.HasComponent<UnderConstruction>(e);
                    if (x == 2) { Assert.IsTrue(has, "placed in the crew world: a site"); Assert.AreEqual(30f, world.EntityManager.GetComponentData<UnderConstruction>(e).WorkLeft); }
                    if (x == 8) Assert.IsFalse(has, "no work given (another world, a base building, an old save): built");
                    if (x == 14) Assert.AreEqual(12f, world.EntityManager.GetComponentData<UnderConstruction>(e).WorkLeft, "a saved site keeps what is left");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                Crew.CrewNavHost.SetFootprint(2, 2, 1, 1, false);
                Crew.CrewNavHost.SetFootprint(8, 8, 1, 1, false);
                Crew.CrewNavHost.SetFootprint(14, 14, 1, 1, false);
            }
        }

        [Test]
        public void Placement_ABaseBuildingAndAnOldSaveLoadBuilt()
        {
            // The base buildings are placed with no work (GridSaveService.EnsureBaseBuildings), and a save with no buildWork reads 0.
            var old = JsonUtility.FromJson<BuildingSaveData>("{\"buildingId\":12,\"recipeId\":-1,\"position\":[5,5],\"level\":1}");
            Assert.AreEqual(0f, old.buildWork);
            Assert.IsFalse(CrewBuild.IsSite(old.buildWork), "an older save's buildings are built");
            var foundry = Resources.Load<SiteDatabaseSO>("SiteDatabase").allSites.Single(s => s.id == "site_foundry");
            foreach (var bb in foundry.baseBuildings)
            {
                var so = Building(bb.buildingId);
                Assert.IsTrue(BaseBuildingRules.IsBaseInstance(so, bb.x, bb.y, foundry.baseBuildings), bb.buildingId + " is a base instance");
                Assert.AreEqual(0f, CrewBuild.WorkForPlacement(Cfg, true, true, BaseBuildingRules.IsBaseInstance(so, bb.x, bb.y, foundry.baseBuildings), false), bb.buildingId);
            }
            var extraPlant = Building("coal_power_plant");
            Assert.IsFalse(BaseBuildingRules.IsBaseInstance(extraPlant, 1, 1, foundry.baseBuildings), "a plant elsewhere is an ordinary placement");
            Assert.AreEqual(30f, CrewBuild.WorkForPlacement(Cfg, true, true, false, false), "so it is a site");
        }

        [Test]
        public void Placement_OutsideTheCrewWorld_IsInstant_BecauseThereIsNoCrewService()
        {
            // No live crew world here (no CrewService, no money wallet): the placement controller gets 0 and the building stands at once.
            Assert.AreEqual(0f, CrewService.BuildWorkFor(Building("roaster"), 5, 5));
            Assert.AreEqual(0f, CrewService.BuildWorkFor(null, 5, 5));
        }

        // ── Saves ────────────────────────────────────────────────────────────

        [Test]
        public void Save_BuildWork_AndTheBuildersTarget_RoundTrip()
        {
            var b = new BuildingSaveData { buildingId = 12, recipeId = -1, position = new[] { 5, 5 }, level = 1, buildWork = 17.5f };
            var back = JsonUtility.FromJson<BuildingSaveData>(JsonUtility.ToJson(b));
            Assert.AreEqual(17.5f, back.buildWork);

            var w = new CrewWorkerSaveData { id = 4, role = "builder", level = 2, postPosKey = -1, buildSite = 60030 };
            var wb = JsonUtility.FromJson<CrewWorkerSaveData>(JsonUtility.ToJson(w));
            Assert.AreEqual(60030, wb.buildSite);
            var old = JsonUtility.FromJson<CrewWorkerSaveData>("{\"id\":3,\"role\":\"builder\",\"level\":1,\"postPosKey\":-1}");
            Assert.AreEqual(0, old.buildSite, "an older save has no target");
        }

        // ── Builders in an ECS world ─────────────────────────────────────────

        sealed class Def { public Entity E; public int Key; }

        sealed class Rig : IDisposable
        {
            public World World = new World("CrewConstructionRig");
            public EntityManager Em;
            public CrewFlowFieldCache Cache;
            public CrewAgentSync Sync;
            public CrewHauler Hauler;
            public CrewConfig Cfg = CrewConfig.Default;
            public readonly Vector2Int Spawn = new Vector2Int(10, 3);
            public readonly List<CrewWorkerSaveData> Roster = new List<CrewWorkerSaveData>();
            public readonly List<CrewBuildingInfo> Infos = new List<CrewBuildingInfo>();
            public readonly List<Def> Defs = new List<Def>();

            public Rig(int size = 20)
            {
                Em = World.EntityManager;
                Cache = new CrewFlowFieldCache(size, size, 64);
                Sync = new CrewAgentSync(Em);
                Hauler = new CrewHauler(Em, Sync);
            }

            public Def Place(int x, int y, float work)
            {
                var e = Em.CreateEntity();
                Em.AddComponentData(e, new BuildingInventoryConfig { OutputCapacity = 20, InputCapacity = 20 });
                Em.AddBuffer<BuildingInputSlot>(e);
                Em.AddBuffer<BuildingOutputSlot>(e);
                if (work > 0f) Em.AddComponentData(e, new UnderConstruction { WorkLeft = work, Total = 30f });
                Cache.SetBlocked(x, y, true);
                var info = new CrewBuildingInfo { PosKey = CrewRules.PosKey(x, y), Box = new CrewBox(x, y, 1, 1) };
                Infos.Add(info);
                var d = new Def { E = e, Key = info.PosKey };
                Defs.Add(d);
                return d;
            }

            public CrewWorkerSaveData Hire(int id, string role = "builder", int level = 1)
            {
                var w = new CrewWorkerSaveData { id = id, role = role, level = level, postPosKey = CrewRules.NoPost };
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
                    list.Add(hb);
                }
                return list;
            }

            public void Tick(float dt = 0.25f) => Hauler.Tick(Roster, Cfg, Cache, Snapshot(), null, dt);

            public Entity AgentEntity(int id)
            {
                Assert.IsTrue(Sync.TryGetAgent(id, out var e), "agent " + id);
                return e;
            }

            public CrewAgent Agent(int id) => Em.GetComponentData<CrewAgent>(AgentEntity(id));
            public int DestCell(int id) => Cache.DestCells[Agent(id).Target];
            public int SpotOf(Def d) => Sync.SpotCell(d.Key);
            public float Left(Def d) => Em.HasComponent<UnderConstruction>(d.E) ? Em.GetComponentData<UnderConstruction>(d.E).WorkLeft : 0f;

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
        public void Builders_AnIdleBuilderWalksToTheNearestSite_AndMirrorsTheTarget()
        {
            using var rig = new Rig();
            var near = rig.Place(10, 7, 30f);
            rig.Place(3, 15, 30f);
            var w = rig.Hire(1);
            rig.Sync_(entering: true);
            Assert.AreEqual(CrewAgentState.Arrived, rig.Agent(1).State, "an idle builder stands at home");

            rig.Tick();
            Assert.AreEqual(near.Key, w.buildSite, "the nearer site (10,7) is the target, saved on the worker");
            Assert.AreEqual(rig.SpotOf(near), rig.DestCell(1), "it walks to the site's entrance");
            Assert.AreEqual(CrewAgentState.Walking, rig.Agent(1).State);
            Assert.AreEqual(30f, rig.Left(near), "no work while it walks");
        }

        [Test]
        public void Builders_WorkOnlyAtTheEntrance_DtTimesTheLevelMultiplier()
        {
            using var rig = new Rig();
            var site = rig.Place(10, 7, 30f);
            rig.Hire(1, level: 3);
            rig.Sync_(entering: true);
            rig.Tick();
            rig.Tick(2f);
            Assert.AreEqual(30f, rig.Left(site), "still walking: nothing removed");

            rig.Arrive(1);
            rig.Tick(2f);
            Assert.AreEqual(24f, rig.Left(site), 1e-4f, "2 s x level 3 = 6");
            var work = rig.Hauler.WorkAt(site.Key);
            Assert.AreEqual(1, work.Working);
            Assert.AreEqual(3f, work.Rate, 1e-5f);
        }

        [Test]
        public void Builders_SeveralOnOneSiteAddUp()
        {
            using var rig = new Rig();
            var site = rig.Place(10, 7, 30f);
            rig.Hire(1); rig.Hire(2, level: 3);
            rig.Sync_(entering: true);
            rig.Tick();
            rig.Arrive(1); rig.Arrive(2);
            rig.Tick(1f);
            Assert.AreEqual(26f, rig.Left(site), 1e-4f, "1 + 3 builder-seconds in one second");
            Assert.AreEqual(2, rig.Hauler.WorkAt(site.Key).Working);
        }

        [Test]
        public void Builders_AStrikingBuilderDoesNoWork()
        {
            using var rig = new Rig();
            var site = rig.Place(10, 7, 30f);
            var w = rig.Hire(1);
            rig.Sync_(entering: true);
            rig.Tick();
            rig.Arrive(1);
            w.striking = true;
            rig.Tick(5f);
            Assert.AreEqual(30f, rig.Left(site), "on strike: it stands there and works nothing");
            Assert.AreEqual(0, rig.Hauler.WorkAt(site.Key).Working);
            w.striking = false;
            rig.Tick(5f);
            Assert.AreEqual(25f, rig.Left(site), 1e-4f, "paid again, it works");
        }

        [Test]
        public void Builders_ASiteAtZeroIsBuilt_TheComponentGoes_AndTheBuilderGoesHome()
        {
            using var rig = new Rig();
            var site = rig.Place(10, 7, 3f);
            var w = rig.Hire(1);
            rig.Sync_(entering: true);
            rig.Tick();
            rig.Arrive(1);
            rig.Tick(5f);
            Assert.AreEqual(1, rig.Hauler.LastBuilt, "built");
            Assert.IsFalse(rig.Em.HasComponent<UnderConstruction>(site.E), "it is an ordinary building now");

            rig.Tick();
            Assert.AreEqual(0, w.buildSite, "nothing left to build: the target is cleared");
            Assert.IsTrue(rig.Sync.TryHome(new Vector2Int(10, 7), out int home));
            Assert.AreEqual(home, rig.DestCell(1), "and it walks home (the spawn: there are no quarters)");
        }

        [Test]
        public void Builders_WithNoSites_StayHome()
        {
            using var rig = new Rig();
            rig.Place(10, 7, 0f);   // built
            var w = rig.Hire(1);
            rig.Sync_(entering: true);
            int before = rig.DestCell(1);
            rig.Tick();
            Assert.AreEqual(0, w.buildSite);
            Assert.AreEqual(before, rig.DestCell(1), "it keeps its home");
            Assert.AreEqual(CrewAgentState.Arrived, rig.Agent(1).State);
        }

        [Test]
        public void Builders_AfterOneSiteTheyTakeTheNextNearest()
        {
            using var rig = new Rig();
            var first = rig.Place(10, 7, 2f);
            var second = rig.Place(15, 7, 30f);
            var w = rig.Hire(1);
            rig.Sync_(entering: true);
            rig.Tick(); rig.Arrive(1);
            rig.Tick(5f);
            Assert.IsFalse(rig.Em.HasComponent<UnderConstruction>(first.E));
            rig.Tick();
            Assert.AreEqual(second.Key, w.buildSite);
            Assert.AreEqual(rig.SpotOf(second), rig.DestCell(1));
        }

        [Test]
        public void Builders_ASiteDemolishedUnderThemIsDropped()
        {
            using var rig = new Rig();
            var site = rig.Place(10, 7, 30f);
            var w = rig.Hire(1);
            rig.Sync_(entering: true);
            rig.Tick();
            Assert.AreEqual(site.Key, w.buildSite);
            rig.Em.DestroyEntity(site.E);
            rig.Defs.Clear(); rig.Infos.Clear();
            rig.Cache.SetBlocked(10, 7, false);
            rig.Sync_();
            Assert.AreEqual(0, w.buildSite, "the sync drops a target that is no longer a building");
            rig.Tick();
            Assert.AreEqual(0, w.buildSite);
        }

        [Test]
        public void Builders_TheirTargetIsResumedOnLoad()
        {
            using var rig = new Rig();
            var site = rig.Place(10, 7, 12f);
            var w = rig.Hire(1);
            w.buildSite = site.Key;   // as saved
            rig.Sync_(entering: true);
            Assert.AreEqual(rig.SpotOf(site), rig.DestCell(1), "it walks to its site from home");
            Assert.AreEqual(CrewAgentState.Walking, rig.Agent(1).State, "it did not appear at the site");
            Assert.AreEqual(site.Key, w.buildSite);
            Assert.AreEqual(12f, rig.Left(site));
        }

        [Test]
        public void Builders_AreNotTransporters_AndATransporterIgnoresSites()
        {
            using var rig = new Rig();
            rig.Place(10, 7, 30f);
            var t = rig.Hire(1, role: "transporter");
            rig.Sync_(entering: true);
            rig.Tick();
            Assert.AreEqual(0, t.buildSite);
            Assert.AreEqual(CrewHaulPhase.None, t.haulPhase);

            var retrained = rig.Hire(2);
            retrained.buildSite = 12345;
            retrained.role = "miner";   // retrained out of the builders
            rig.Sync_();
            rig.Tick();
            Assert.AreEqual(0, retrained.buildSite, "a retrained builder gives its site back");
        }

        // ── Data ─────────────────────────────────────────────────────────────

        static GameConfigSO Config()
        {
            var so = UnityEditor.AssetDatabase.LoadAssetAtPath<GameConfigSO>("Assets/Data/settings/game_config.asset");
            Assert.IsNotNull(so, "game config asset");
            return so;
        }

        [Test]
        public void Data_BuildWorkIs30_AndTheBuilderIsHireable()
        {
            Assert.AreEqual(30f, Config().crewBuildWork, "crew_build_work in the imported config");
            var c = CrewConfig.From(Config());
            Assert.AreEqual(30f, c.BuildWork);
            Assert.IsTrue(c.TryRole(CrewRules.Builder, out var def));
            Assert.IsTrue(def.hireable, "builder is hireable");
            Assert.AreEqual(12f, def.salary, "$12 at level 1");
            Assert.AreEqual(CrewResult.Ok, CrewRules.CanHire(c, new List<CrewWorkerSaveData>(), 0, 1000d, CrewRules.Builder));
            Assert.IsTrue(CrewConfig.Default.TryRole(CrewRules.Builder, out var d2) && d2.hireable, "and in the built-in defaults");
        }

        [Test]
        public void WorkedExample_OneBuilderAtLevelOneVersusThree_OnARoaster()
        {
            // A Roaster is a 30 builder-second site. One level-1 builder removes 1 a second; three level-1 builders remove 3.
            Assert.AreEqual(30f, Cfg.BuildWork);
            Assert.AreEqual(30f, CrewBuild.SecondsLeft(Cfg.BuildWork, CrewBuild.Rate(Cfg, new[] { 1 })), 1e-4f, "one builder: 30 s");
            Assert.AreEqual(10f, CrewBuild.SecondsLeft(Cfg.BuildWork, CrewBuild.Rate(Cfg, new[] { 1, 1, 1 })), 1e-4f, "three builders: 10 s");
            Assert.AreEqual(10f, CrewBuild.SecondsLeft(Cfg.BuildWork, CrewBuild.Rate(Cfg, new[] { 3 })), 1e-4f, "one level-3 builder: also 10 s");
            Assert.AreEqual(float.PositiveInfinity, CrewBuild.SecondsLeft(Cfg.BuildWork, 0f), "nobody at work");
        }
    }
}
