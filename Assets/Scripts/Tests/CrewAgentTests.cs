using System.Collections.Generic;
using System.Linq;
using MobileIdleBuilder.Crew;
using NUnit.Framework;
using Unity.Core;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// C4a: site workers walk on the map. The spot rules (<see cref="CrewSpots"/>), the arrival rule, the agent sync, the
    /// obstacle marks (<see cref="CrewNavHost"/>) and the scheduled rebuild in <see cref="CrewMoveSystem"/>. The data tests
    /// need Import Game Data to have run.
    /// </summary>
    [TestFixture]
    public class CrewAgentTests
    {
        static CrewWorkerSaveData W(int id, string role = "miner", int level = 1, int post = -1, bool striking = false) =>
            new CrewWorkerSaveData { id = id, role = role, level = level, postPosKey = post, striking = striking };

        static CrewBuildingInfo B(int x, int y, int w = 2, int h = 2, bool quarters = false) =>
            new CrewBuildingInfo { PosKey = CrewRules.PosKey(x, y), Box = new CrewBox(x, y, w, h), IsQuarters = quarters };

        // ── Work spot and home ───────────────────────────────────────────────

        // Everything is open except the listed cells.
        static System.Func<int, int, bool> OpenExcept(int size, params (int x, int y)[] blocked)
        {
            var set = new HashSet<(int, int)>(blocked);
            return (x, y) => x >= 0 && y >= 0 && x < size && y < size && !set.Contains((x, y));
        }

        [Test]
        public void WorkSpot_IsSouthFirst()
        {
            Assert.IsTrue(CrewSpots.WorkSpot(new CrewBox(5, 5, 2, 2), OpenExcept(12), out var s));
            Assert.AreEqual(new Vector2Int(5, 4), s, "south side, left cell first");
        }

        [Test]
        public void WorkSpot_FollowsTheFixedOrder_SouthEastNorthWestThenCorners()
        {
            var box = new CrewBox(5, 5, 2, 2);
            var south = new[] { (5, 4), (6, 4) };
            var east  = new[] { (7, 5), (7, 6) };
            var north = new[] { (5, 7), (6, 7) };
            var west  = new[] { (4, 5), (4, 6) };

            var blocked = new List<(int, int)>(south);
            Assert.IsTrue(CrewSpots.WorkSpot(box, OpenExcept(12, blocked.ToArray()), out var s));
            Assert.AreEqual(new Vector2Int(7, 5), s, "south blocked: east");

            blocked.AddRange(east);
            Assert.IsTrue(CrewSpots.WorkSpot(box, OpenExcept(12, blocked.ToArray()), out s));
            Assert.AreEqual(new Vector2Int(5, 7), s, "east blocked: north");

            blocked.AddRange(north);
            Assert.IsTrue(CrewSpots.WorkSpot(box, OpenExcept(12, blocked.ToArray()), out s));
            Assert.AreEqual(new Vector2Int(4, 5), s, "north blocked: west");

            blocked.AddRange(west);
            Assert.IsTrue(CrewSpots.WorkSpot(box, OpenExcept(12, blocked.ToArray()), out s));
            Assert.AreEqual(new Vector2Int(4, 4), s, "all four sides blocked: the south-west corner");

            blocked.Add((4, 4));
            Assert.IsTrue(CrewSpots.WorkSpot(box, OpenExcept(12, blocked.ToArray()), out s));
            Assert.AreEqual(new Vector2Int(7, 4), s, "then south-east");
            blocked.Add((7, 4));
            Assert.IsTrue(CrewSpots.WorkSpot(box, OpenExcept(12, blocked.ToArray()), out s));
            Assert.AreEqual(new Vector2Int(7, 7), s, "then north-east");
            blocked.Add((7, 7));
            Assert.IsTrue(CrewSpots.WorkSpot(box, OpenExcept(12, blocked.ToArray()), out s));
            Assert.AreEqual(new Vector2Int(4, 7), s, "then north-west");
        }

        [Test]
        public void WorkSpot_NoneWhenEveryNeighbourIsBlocked()
        {
            var box = new CrewBox(5, 5, 1, 1);
            var ring = new List<(int, int)>();
            for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) if (dx != 0 || dy != 0) ring.Add((5 + dx, 5 + dy));
            Assert.IsFalse(CrewSpots.WorkSpot(box, OpenExcept(12, ring.ToArray()), out _));
        }

        [Test]
        public void WorkSpot_OffTheMapCountsAsBlocked()
        {
            Assert.IsTrue(CrewSpots.WorkSpot(new CrewBox(0, 0, 2, 2), OpenExcept(12), out var s));
            Assert.AreEqual(new Vector2Int(2, 0), s, "south is off the map: east");
        }

        [Test]
        public void Home_IsTheNearestQuartersSpot_ElseTheSpawnCell()
        {
            var walk = OpenExcept(30);
            var near = new CrewBox(4, 4, 2, 2);
            var far  = new CrewBox(20, 20, 2, 2);
            Assert.IsTrue(CrewSpots.Home(new[] { far, near }, new Vector2Int(6, 6), walk, new Vector2Int(10, 3), true, out var h));
            Assert.AreEqual(new Vector2Int(4, 3), h, "the work spot of the nearer quarters, not the far one");
            Assert.IsTrue(CrewSpots.Home(new[] { near, far }, new Vector2Int(19, 19), walk, new Vector2Int(10, 3), true, out h));
            Assert.AreEqual(new Vector2Int(20, 19), h, "nearest to where the worker stands: south of (20,20) is (20,19)");

            Assert.IsTrue(CrewSpots.Home(new CrewBox[0], new Vector2Int(6, 6), walk, new Vector2Int(10, 3), true, out h));
            Assert.AreEqual(new Vector2Int(10, 3), h, "no quarters: the spawn cell");
            Assert.IsFalse(CrewSpots.Home(new CrewBox[0], new Vector2Int(6, 6), walk, default, false, out _), "no quarters and no spawn: nowhere");
        }

        [Test]
        public void Home_SkipsQuartersWithNoSpot_AndMovesASpawnThatIsBuiltOver()
        {
            var q = new CrewBox(5, 5, 1, 1);
            var ring = new List<(int, int)>();
            for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) if (dx != 0 || dy != 0) ring.Add((5 + dx, 5 + dy));
            Assert.IsTrue(CrewSpots.Home(new[] { q }, new Vector2Int(5, 5), OpenExcept(12, ring.ToArray()), new Vector2Int(8, 8), true, out var h));
            Assert.AreEqual(new Vector2Int(8, 8), h, "boxed-in quarters are no home");

            Assert.IsTrue(CrewSpots.Home(null, default, OpenExcept(12, (8, 8)), new Vector2Int(8, 8), true, out h));
            Assert.AreNotEqual(new Vector2Int(8, 8), h);
            Assert.LessOrEqual(Mathf.Max(Mathf.Abs(h.x - 8), Mathf.Abs(h.y - 8)), 1, "the nearest open cell");
        }

        // ── A worker counts only at its post ─────────────────────────────────

        static readonly CrewConfig Cfg = CrewConfig.Default;

        [Test]
        public void WorkMult_CountsOnlyArrivedWorkers()
        {
            var a = W(1, post: 10); var b = W(2, post: 10);
            var arrived = new HashSet<int> { 1 };
            Assert.AreEqual(1f, CrewRules.WorkUnits(Cfg, new[] { a, b }, "miner", arrived), "one arrived, one still walking");
            Assert.AreEqual(2f, CrewRules.WorkUnits(Cfg, new[] { a, b }, "miner", new HashSet<int> { 1, 2 }));
            Assert.AreEqual(0f, CrewRules.WorkUnits(Cfg, new[] { a, b }, "miner", new HashSet<int>()), "all walking = 0");
            var lvl3 = W(3, level: 3, post: 10);
            Assert.AreEqual(3f, CrewRules.WorkUnits(Cfg, new[] { lvl3 }, "miner", new HashSet<int> { 3 }), "level units still apply");
        }

        [Test]
        public void WorkMult_StrikingAndWrongRoleStayZero_EvenWhenArrived()
        {
            var striker = W(1, post: 10, striking: true);
            var smelter = W(2, "smelter", post: 10);
            var all = new HashSet<int> { 1, 2 };
            Assert.AreEqual(0f, CrewRules.WorkUnits(Cfg, new[] { striker }, "miner", all));
            Assert.AreEqual(0f, CrewRules.WorkUnits(Cfg, new[] { smelter }, "miner", all));
            Assert.AreEqual(0f, CrewRules.WorkUnits(Cfg, new[] { W(3, post: 10) }, "miner", null), "no arrival information = nobody counts");
        }

        [Test]
        public void IsAtPost_NeedsArrived_AtTheWorkersOwnSpot()
        {
            Assert.IsTrue(CrewSpots.IsAtPost(CrewAgentState.Arrived, 55, 55));
            Assert.IsFalse(CrewSpots.IsAtPost(CrewAgentState.Walking, 55, 55), "walking");
            Assert.IsFalse(CrewSpots.IsAtPost(CrewAgentState.Confused, 55, 55), "confused");
            Assert.IsFalse(CrewSpots.IsAtPost(CrewAgentState.Arrived, 40, 55), "arrived, but at another building's spot");
            Assert.IsFalse(CrewSpots.IsAtPost(CrewAgentState.Arrived, 55, -1), "the post has no spot");
        }

        // ── Agent sync ───────────────────────────────────────────────────────

        sealed class Rig : System.IDisposable
        {
            public World World = new World("CrewAgentTest");
            public EntityManager Em;
            public CrewFlowFieldCache Cache;
            public CrewAgentSync Sync;
            public CrewConfig Cfg = CrewConfig.Default;
            public readonly Vector2Int Spawn = new Vector2Int(10, 3);

            public Rig(int size = 20)
            {
                Em = World.EntityManager;
                Cache = new CrewFlowFieldCache(size, size, 32);
                Sync = new CrewAgentSync(Em);
            }

            public int Run(List<CrewWorkerSaveData> roster, List<CrewBuildingInfo> buildings, bool entering = false)
            {
                foreach (var b in buildings)
                    for (int y = b.Box.Y; y < b.Box.Y + b.Box.H; y++)
                    for (int x = b.Box.X; x < b.Box.X + b.Box.W; x++) Cache.SetBlocked(x, y, true);
                return Sync.Sync(roster, buildings, Spawn, true, Cfg, Cache, entering);
            }

            public CrewAgent Agent(int id)
            {
                Assert.IsTrue(Sync.TryGetAgent(id, out var e), "agent " + id);
                return Em.GetComponentData<CrewAgent>(e);
            }

            public int DestCell(int id) => Cache.DestCells[Agent(id).Target];

            public void Dispose()
            {
                World.Dispose();     // completes any job still using the cache
                Cache.Dispose();
            }
        }

        [Test]
        public void Hire_SpawnsOneAgentAtHome_AndFireDestroysIt()
        {
            using var rig = new Rig();
            var roster = new List<CrewWorkerSaveData>();
            var buildings = new List<CrewBuildingInfo> { B(5, 5) };
            rig.Run(roster, buildings);
            Assert.AreEqual(0, rig.Sync.Count);

            roster.Add(W(1));
            rig.Run(roster, buildings);
            Assert.AreEqual(1, rig.Sync.Count);
            var a = rig.Agent(1);
            Assert.AreEqual(new float2(10.5f, 3.5f), a.Position, "no quarters: at the spawn cell");
            Assert.AreEqual(CrewAgentState.Arrived, a.State, "an idle worker idles at home");
            Assert.AreEqual(1, a.Hold);
            Assert.AreEqual(Cfg.WalkSpeed, a.Speed, 1e-6);
            Assert.AreEqual(1, rig.Em.CreateEntityQuery(ComponentType.ReadOnly<CrewWorkerRef>()).CalculateEntityCount());

            rig.Run(roster, buildings);
            Assert.AreEqual(1, rig.Sync.Count, "a second sync adds nothing");

            roster.Clear();
            rig.Run(roster, buildings);
            Assert.AreEqual(0, rig.Sync.Count);
            Assert.AreEqual(0, rig.Em.CreateEntityQuery(ComponentType.ReadOnly<CrewAgent>()).CalculateEntityCount(), "fire destroys the agent");
        }

        [Test]
        public void Hire_WithQuarters_SpawnsAtTheQuartersSpot()
        {
            using var rig = new Rig();
            var buildings = new List<CrewBuildingInfo> { B(4, 8, 2, 2, quarters: true) };
            rig.Run(new List<CrewWorkerSaveData> { W(1) }, buildings);
            Assert.AreEqual(new float2(4.5f, 7.5f), rig.Agent(1).Position, "south of the quarters");
        }

        [Test]
        public void Assign_SetsTheDestinationToTheWorkSpot_AndTheWorkerWalks()
        {
            using var rig = new Rig();
            var mine = B(5, 8);
            var buildings = new List<CrewBuildingInfo> { mine };
            var w = W(1);
            var roster = new List<CrewWorkerSaveData> { w };
            rig.Run(roster, buildings);
            Assert.AreEqual(10 + 3 * 20, rig.DestCell(1), "home = the spawn cell");

            w.postPosKey = mine.PosKey;
            rig.Run(roster, buildings);
            var a = rig.Agent(1);
            Assert.AreEqual(5 + 7 * 20, rig.DestCell(1), "the cell south of the building");
            Assert.AreEqual(CrewAgentState.Walking, a.State);

            w.postPosKey = CrewRules.NoPost;
            rig.Run(roster, buildings);
            Assert.AreEqual(10 + 3 * 20, rig.DestCell(1), "unassign: back home");
            Assert.AreEqual(CrewAgentState.Walking, rig.Agent(1).State);
        }

        [Test]
        public void EnteringTheWorld_PostedWorkersSpawnArrivedAtTheirSpot_IdleOnesAtHome()
        {
            using var rig = new Rig();
            var mine = B(5, 8);
            var buildings = new List<CrewBuildingInfo> { mine };
            var roster = new List<CrewWorkerSaveData> { W(1, post: mine.PosKey), W(2) };
            rig.Run(roster, buildings, entering: true);

            var posted = rig.Agent(1);
            Assert.AreEqual(CrewAgentState.Arrived, posted.State);
            Assert.AreEqual(new float2(5.5f, 7.5f), posted.Position);
            var idle = rig.Agent(2);
            Assert.AreEqual(CrewAgentState.Arrived, idle.State);
            Assert.AreEqual(new float2(10.5f, 3.5f), idle.Position);

            var arrived = new HashSet<int>();
            rig.Sync.CollectArrived(roster, rig.Cache, arrived);
            CollectionAssert.AreEquivalent(new[] { 1 }, arrived, "only the posted worker is at a post");
        }

        [Test]
        public void ANewHireIntoABuilding_WalksFromHome_AndCountsOnlyOnceItArrives()
        {
            using var rig = new Rig();
            var mine = B(5, 8);
            var buildings = new List<CrewBuildingInfo> { mine };
            var roster = new List<CrewWorkerSaveData> { W(1, post: mine.PosKey) };
            rig.Run(roster, buildings);   // not entering: a hire
            Assert.AreEqual(CrewAgentState.Walking, rig.Agent(1).State);
            var arrived = new HashSet<int>();
            rig.Sync.CollectArrived(roster, rig.Cache, arrived);
            Assert.IsEmpty(arrived, "walking = 0");
        }

        [Test]
        public void ABuildingWithNoWorkSpot_LeavesItsWorkerWithoutADestination()
        {
            using var rig = new Rig();
            var box = B(5, 5, 1, 1);
            var buildings = new List<CrewBuildingInfo> { box };
            for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) if (dx != 0 || dy != 0) rig.Cache.SetBlocked(5 + dx, 5 + dy, true);
            var roster = new List<CrewWorkerSaveData> { W(1, post: box.PosKey) };
            rig.Run(roster, buildings, entering: true);
            Assert.AreEqual(-1, rig.Agent(1).Target, "no work spot: no destination, the move system marks it Confused");
            Assert.AreEqual(-1, rig.Sync.SpotCell(box.PosKey));
        }

        [Test]
        public void ReleasedDestinations_AreReused()
        {
            using var rig = new Rig();
            var a = B(5, 8); var b = B(8, 8);
            var w = W(1, post: a.PosKey);
            var roster = new List<CrewWorkerSaveData> { w };
            var buildings = new List<CrewBuildingInfo> { a, b };
            rig.Run(roster, buildings, entering: true);
            int first = rig.Agent(1).Target;
            w.postPosKey = b.PosKey;
            rig.Run(roster, buildings);
            Assert.AreNotEqual(first, rig.Agent(1).Target);
            Assert.AreEqual(-1, rig.Cache.DestCells[first], "nobody heads for the old spot: its slot is freed");
            w.postPosKey = a.PosKey;
            rig.Run(roster, buildings);
            Assert.AreEqual(first, rig.Agent(1).Target, "the freed slot is reused");
            Assert.AreEqual(2, rig.Cache.DestCount, "the cache did not grow");
        }

        // ── Obstacles: CrewNavHost ───────────────────────────────────────────

        sealed class Host : System.IDisposable
        {
            public World World = new World("CrewHostTest");
            readonly System.Func<bool> _oldCheck;
            public Host(int size = 12, bool applies = false, int rings = 0)
            {
                _oldCheck = CrewNavHost.IsCrewWorld;
                CrewNavHost.IsCrewWorld = () => true;
                Assert.IsTrue(CrewNavHost.Create(World.EntityManager, size, size, applies, rings));
            }
            public void Dispose()
            {
                CrewNavHost.Destroy();
                CrewNavHost.IsCrewWorld = _oldCheck;
                World.Dispose();
            }
        }

        [Test]
        public void PlacingABuilding_BlocksItsFootprint_AndBumpsTheVersion()
        {
            using var host = new Host();
            int v = CrewNavHost.ObstacleVersion;
            CrewNavHost.SetFootprint(3, 4, 2, 3, true);
            Assert.Greater(CrewNavHost.ObstacleVersion, v);
            for (int y = 4; y < 7; y++) for (int x = 3; x < 5; x++) Assert.IsFalse(CrewNavHost.Walkable(x, y), $"({x},{y})");
            Assert.IsTrue(CrewNavHost.Walkable(5, 4), "next to it is open");
            Assert.IsTrue(CrewNavHost.Walkable(3, 3));
        }

        [Test]
        public void DemolishingABuilding_FreesTheCells()
        {
            using var host = new Host();
            CrewNavHost.SetFootprint(3, 4, 2, 2, true);
            int v = CrewNavHost.ObstacleVersion;
            CrewNavHost.SetFootprint(3, 4, 2, 2, false);
            Assert.Greater(CrewNavHost.ObstacleVersion, v);
            Assert.IsTrue(CrewNavHost.Walkable(3, 4));
            Assert.IsTrue(CrewNavHost.Walkable(4, 5));
        }

        [Test]
        public void MovingABuilding_FreesTheOldCells_AndBlocksTheNew()
        {
            using var host = new Host();
            CrewNavHost.SetFootprint(3, 4, 2, 2, true);
            CrewNavHost.SetFootprint(3, 4, 2, 2, false);   // BuildingPlacer.MoveBuilding: old first
            CrewNavHost.SetFootprint(4, 5, 2, 2, true);    // then the new one (overlapping the old)
            Assert.IsTrue(CrewNavHost.Walkable(3, 4));
            Assert.IsFalse(CrewNavHost.Walkable(4, 5));
            Assert.IsFalse(CrewNavHost.Walkable(5, 6));
        }

        [Test]
        public void BeltsFieldsAndEmptyGround_StayWalkable_OnlyBuildingsBlock()
        {
            using var host = new Host();
            // The host marks only what SetFootprint / Resync say (buildings); nothing else changes the map.
            CrewNavHost.Resync(host.World.EntityManager);
            for (int y = 0; y < 12; y++) for (int x = 0; x < 12; x++) Assert.IsTrue(CrewNavHost.Walkable(x, y));
        }

        [Test]
        public void Resync_ReadsTheBuildingsFromEcs_AndChangesOnlyWhatDiffers()
        {
            using var host = new Host();
            var em = host.World.EntityManager;
            var e = em.CreateEntity(typeof(BuildingData), typeof(GridPosition), typeof(BuildingFootprint));
            em.SetComponentData(e, new GridPosition { Cell = new int2(6, 6) });
            em.SetComponentData(e, new BuildingFootprint { Width = 2, Height = 2 });
            CrewNavHost.Resync(em);
            Assert.IsFalse(CrewNavHost.Walkable(7, 7));
            int v = CrewNavHost.ObstacleVersion;
            CrewNavHost.Resync(em);
            Assert.AreEqual(v, CrewNavHost.ObstacleVersion, "nothing differs: no bump");
            em.DestroyEntity(e);
            CrewNavHost.Resync(em);
            Assert.IsTrue(CrewNavHost.Walkable(7, 7));
        }

        [Test]
        public void CellsOutsideTheUnlockedArea_AreBlocked_AndOpenWhenTheAreaGrows()
        {
            using var host = new Host(22, applies: true, rings: 0);
            Assert.IsFalse(CrewNavHost.Walkable(0, 0), "outside the start area");
            Assert.IsFalse(CrewNavHost.Walkable(2, 10));
            Assert.IsTrue(CrewNavHost.Walkable(3, 3), "the start area is x/y 3-16");
            Assert.IsTrue(CrewNavHost.Walkable(16, 16));
            Assert.IsFalse(CrewNavHost.Walkable(17, 10));
            int v = CrewNavHost.ObstacleVersion;
            CrewNavHost.SetBuildArea(true, 1);
            Assert.Greater(CrewNavHost.ObstacleVersion, v, "a grid expansion bumps the version");
            Assert.IsTrue(CrewNavHost.Walkable(2, 10));
            Assert.IsTrue(CrewNavHost.Walkable(17, 10));
            Assert.IsFalse(CrewNavHost.Walkable(0, 0));
            CrewNavHost.SetBuildArea(false, 0);
            Assert.IsTrue(CrewNavHost.Walkable(0, 0), "a world with no Grid Expansion line is open everywhere");
        }

        [Test]
        public void Calls_AreIgnoredWhenAnotherWorldIsLive()
        {
            using var host = new Host();
            CrewNavHost.IsCrewWorld = () => false;
            CrewNavHost.SetFootprint(3, 4, 2, 2, true);
            Assert.IsTrue(CrewNavHost.Walkable(3, 4), "a grid load for the next world must not mark this map");
        }

        // ── ECS: walled-off post, recovery, spread rebuild ───────────────────

        static void Tick(World world, SystemHandle sys, float dt = 0.1f)
        {
            world.SetTime(new TimeData(world.Time.ElapsedTime + dt, dt));
            sys.Update(world.Unmanaged);
        }

        [Test]
        public void AWalledOffPost_MakesItsWorkerConfused_AndItRecoversWhenAWallIsDemolished()
        {
            using var host = new Host(12);
            var em = host.World.EntityManager;
            var sys = host.World.CreateSystem<CrewMoveSystem>();
            var cache = CrewNavHost.Cache;
            // A building at (6,6) 2x2 with its work spot at (6,5), walled off by three more buildings; the worker is outside.
            CrewNavHost.SetFootprint(6, 6, 2, 2, true);
            int spot = cache.GetOrAddDestination(6, 5);
            foreach (var (x, y) in new[] { (5, 5), (7, 5), (6, 4) }) CrewNavHost.SetFootprint(x, y, 1, 1, true);
            var worker = em.CreateEntity(typeof(CrewAgent));
            em.SetComponentData(worker, new CrewAgent
            {
                Position = new float2(2.5f, 2.5f), Cell = -1, Target = spot, Speed = 0.4f, Hold = 1,
                State = CrewAgentState.Walking, Seed = 7,
            });

            for (int i = 0; i < 4; i++) Tick(host.World, sys);   // 2 stale fields a frame is plenty for one destination
            Assert.AreEqual(CrewAgentState.Confused, em.GetComponentData<CrewAgent>(worker).State, "no path to the spot");

            CrewNavHost.SetFootprint(6, 4, 1, 1, false);          // demolish one wall
            for (int i = 0; i < 4; i++) Tick(host.World, sys);
            Assert.AreEqual(CrewAgentState.Walking, em.GetComponentData<CrewAgent>(worker).State, "a path again: it recovers");
        }

        [Test]
        public void ASiteWorker_WalksToItsSpot_ArrivesAndStays()
        {
            using var host = new Host(12);
            var em = host.World.EntityManager;
            var sys = host.World.CreateSystem<CrewMoveSystem>();
            int spot = CrewNavHost.Cache.GetOrAddDestination(6, 3);
            var worker = em.CreateEntity(typeof(CrewAgent));
            em.SetComponentData(worker, new CrewAgent
            {
                Position = new float2(3.5f, 3.5f), Cell = -1, Target = spot, Speed = 1f, Hold = 1,
                State = CrewAgentState.Walking, Seed = 3,
            });
            for (int i = 0; i < 60; i++) Tick(host.World, sys);
            var a = em.GetComponentData<CrewAgent>(worker);
            Assert.AreEqual(CrewAgentState.Arrived, a.State);
            Assert.AreEqual(6, (int)a.Position.x);
            for (int i = 0; i < 100; i++) Tick(host.World, sys);   // well past the spike's 0.6 s pause
            a = em.GetComponentData<CrewAgent>(worker);
            Assert.AreEqual(CrewAgentState.Arrived, a.State, "a site worker never wanders off to another destination");
            Assert.AreEqual(spot, a.Target);
        }

        [Test]
        public void StaleFields_AreRebuiltTwoPerFrame_NothingIsCompletedInTheUpdate()
        {
            using var host = new Host(12);
            var em = host.World.EntityManager;
            var sys = host.World.CreateSystem<CrewMoveSystem>();
            var cache = CrewNavHost.Cache;
            for (int i = 0; i < 5; i++) cache.GetOrAddDestination(1 + i, 1);
            var worker = em.CreateEntity(typeof(CrewAgent));
            em.SetComponentData(worker, new CrewAgent { Position = new float2(8.5f, 8.5f), Cell = -1, Target = 0, Speed = 0.4f, Hold = 1, Seed = 1 });
            Assert.AreEqual(5, cache.StaleCount());

            Tick(host.World, sys);
            Assert.AreEqual(3, cache.StaleCount(), "one update rebuilds 2 of the 5");
            Tick(host.World, sys);
            Assert.AreEqual(1, cache.StaleCount());
            Tick(host.World, sys);
            Assert.AreEqual(0, cache.StaleCount());

            cache.Pending.Complete();
            for (int i = 0; i < 5; i++) Assert.AreEqual(0, cache.Cost(i, 1 + i, 1), "every field was built");
            Assert.AreNotEqual(CrewFlowField.Unreachable, cache.Cost(4, 8, 8), "and it reaches across the map");

            // An obstacle change makes them all stale again; the old fields are kept until the new ones land.
            CrewNavHost.SetFootprint(6, 6, 1, 1, true);
            Assert.AreEqual(5, cache.StaleCount());
            Tick(host.World, sys);
            Assert.AreEqual(3, cache.StaleCount());
        }

        [Test]
        public void AnObstacleChange_WaitsForTheRunningMoveJobs()
        {
            using var host = new Host(12);
            var em = host.World.EntityManager;
            var sys = host.World.CreateSystem<CrewMoveSystem>();
            CrewNavHost.Cache.GetOrAddDestination(2, 2);
            for (int i = 0; i < 20; i++)
            {
                var e = em.CreateEntity(typeof(CrewAgent));
                em.SetComponentData(e, new CrewAgent { Position = new float2(5.5f + i * 0.1f, 5.5f), Cell = -1, Speed = 0.4f, Hold = 1, Seed = (uint)(i * 2 + 1) });
            }
            Tick(host.World, sys);
            // The jobs are scheduled, not completed. Writing Blocked from the main thread must not trip the safety system.
            Assert.DoesNotThrow(() => CrewNavHost.SetFootprint(7, 7, 1, 1, true));
            Tick(host.World, sys);
            Assert.DoesNotThrow(() => CrewNavHost.SetFootprint(7, 7, 1, 1, false));
        }

        // ── Cost ─────────────────────────────────────────────────────────────

        [Test]
        public void PerFrameCost_100Workers_30Destinations_IsMeasured()
        {
            using var host = new Host(22, applies: true, rings: 0);
            var em = host.World.EntityManager;
            var sys = host.World.CreateSystem<CrewMoveSystem>();
            var cache = CrewNavHost.Cache;
            var rng = new Unity.Mathematics.Random(5);
            for (int i = 0; i < 30; i++) CrewNavHost.SetFootprint(4 + (i % 6) * 2, 4 + (i / 6) * 2, 1, 1, true);
            var slots = new int[30];
            for (int i = 0; i < 30; i++) slots[i] = cache.GetOrAddDestination(4 + (i % 10), 13 + i / 10);
            for (int i = 0; i < 100; i++)
            {
                var e = em.CreateEntity(typeof(CrewAgent));
                em.SetComponentData(e, new CrewAgent
                {
                    Position = new float2(rng.NextFloat(3.2f, 16.8f), rng.NextFloat(3.2f, 16.8f)), Cell = -1,
                    Target = slots[i % 30], Speed = 0.4f, Hold = 1, Seed = (uint)(i * 2 + 1),
                });
            }
            int frame = 0;
            void Step() { host.World.SetTime(new TimeData(frame * 0.0333, 0.0333f)); frame++; sys.Update(host.World.Unmanaged); }
            double Ms(long a, long b) => (b - a) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

            for (int i = 0; i < 40; i++) Step();      // builds the 30 fields, 2 a frame
            cache.Pending.Complete();
            double sched = 0, total = 0; const int n = 300;
            for (int i = 0; i < n; i++)
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); Step();
                long t1 = System.Diagnostics.Stopwatch.GetTimestamp(); cache.Pending.Complete();
                long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
                sched += Ms(t0, t1); total += Ms(t0, t2);
            }

            double worstSched = 0, worstTotal = 0; int frames = 0;
            CrewNavHost.SetFootprint(11, 11, 1, 1, true);   // an open cell
            while (cache.StaleCount() > 0 && frames < 100)
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); Step();
                long t1 = System.Diagnostics.Stopwatch.GetTimestamp(); cache.Pending.Complete();
                long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
                worstSched = System.Math.Max(worstSched, Ms(t0, t1)); worstTotal = System.Math.Max(worstTotal, Ms(t0, t2)); frames++;
            }
            cache.InvalidateAll();
            long a0 = System.Diagnostics.Stopwatch.GetTimestamp();
            cache.RebuildStale();
            double allAtOnce = Ms(a0, System.Diagnostics.Stopwatch.GetTimestamp());

            Debug.Log($"[CrewAgentTests] 100 workers, 22x22, 30 destinations: steady schedule {sched / n:0.000} ms, schedule + jobs {total / n:0.000} ms; " +
                      $"after an obstacle change {frames} frames to rebuild 30 fields, worst frame schedule {worstSched:0.000} ms, schedule + jobs {worstTotal:0.000} ms; " +
                      $"all 30 at once (the old way) {allAtOnce:0.000} ms");
            Assert.AreEqual(15, frames, "30 stale fields at 2 a frame");
            Assert.Less(sched / n, 3.0, "scheduling the chain is cheap (loose bound: Editor, safety checks on)");
        }

        // ── Data ─────────────────────────────────────────────────────────────

        [Test]
        public void Data_WalkSpeeds_AndTheFoundrySpawn()
        {
            var cfg = UnityEditor.AssetDatabase.LoadAssetAtPath<GameConfigSO>("Assets/Data/settings/game_config.asset");
            Assert.AreEqual(1.0f, cfg.crewWalkSpeed, 1e-6, "crew_walk_speed (owner 2026-12-09: faster crew, balance kept)");
            Assert.AreEqual(0.6f, cfg.crewHaulSpeed, 1e-6, "crew_haul_speed (owner 2026-12-09: faster crew, balance kept)");
            Assert.AreEqual(1.0f, CrewConfig.From(cfg).WalkSpeed, 1e-6);
            Assert.AreEqual(0.6f, CrewConfig.From(cfg).HaulSpeed, 1e-6);

            var sites = Resources.Load<SiteDatabaseSO>("SiteDatabase").allSites;
            var foundry = sites.Single(s => s != null && s.id == "site_foundry");
            Assert.IsTrue(foundry.hasCrewSpawn);
            Assert.AreEqual(new Vector2Int(10, 3), foundry.crewSpawn);
            Assert.IsTrue(BuildAreaRules.Area(0, 22, 22).Contains(foundry.crewSpawn), "inside the start area, on its south edge");
            foreach (var other in sites.Where(s => s != null && s != foundry))
                Assert.IsFalse(other.hasCrewSpawn, other.id + " has no crew spawn");
        }

        [Test]
        public void RoleIndex_MatchesTheRoleColourTable()
        {
            Assert.AreEqual(CrewSpots.RoleIds.Length, CrewAgentRenderer.RoleColors.Length);
            Assert.AreEqual(0, CrewSpots.RoleIndex("miner"));
            Assert.AreEqual(6, CrewSpots.RoleIndex("builder"));
            Assert.AreEqual(255, CrewSpots.RoleIndex("wizard"));
        }
    }
}
