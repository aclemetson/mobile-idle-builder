using System;
using System.Collections.Generic;
using System.Diagnostics;
using MobileIdleBuilder.Crew;
using NUnit.Framework;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// C10c: crew world performance benchmarks (docs/agents/crew-world.md "Performance"). A synthetic crew world is built through the same
    /// pure classes the live code uses (<see cref="CrewHauler"/>, <see cref="CrewJobBoard"/>, <see cref="CrewFlowFieldCache"/>,
    /// <see cref="CrewPower"/>): 100 workers of mixed roles, 40 buildings (harvesters, consumers, 3 piles, the dock). The numbers are logged
    /// (read them in the console); the asserts are generous ceilings, so a slow CI machine does not fail them but a real regression does.
    /// The whole class stays well under 2 s (CI cannot exclude the Perf category).
    /// </summary>
    [TestFixture, Category("Perf")]
    public class CrewPerfTests
    {
        const int Hematite = 101, Steel = 102;   // plain ECS item ids: the board never looks the items up

        sealed class Def { public Entity E; public int Key; public bool Recipe, Running, Pile, Dock; }

        sealed class Rig : IDisposable
        {
            public World World = new World("CrewPerfTest");
            public EntityManager Em;
            public CrewFlowFieldCache Cache;
            public CrewAgentSync Sync;
            public CrewHauler Hauler;
            public CrewConfig Cfg = CrewConfig.Default;
            public readonly List<CrewWorkerSaveData> Roster = new List<CrewWorkerSaveData>();
            public readonly List<CrewBuildingInfo> Infos = new List<CrewBuildingInfo>();
            public readonly List<Def> Defs = new List<Def>();
            public readonly List<Entity> Agents = new List<Entity>();

            public Rig(int size)
            {
                Em = World.EntityManager;
                Cache = new CrewFlowFieldCache(size, size, 128);
                Sync = new CrewAgentSync(Em);
                Hauler = new CrewHauler(Em, Sync);
                int n = 0;
                // 40 buildings: 8 harvesters with stock, 24 consumers, 3 piles, the dock, 4 more consumers.
                for (int i = 0; i < 40; i++)
                {
                    int x = 2 + (i % 7) * 3, y = 2 + (i / 7) * 3;
                    if (x >= size - 1 || y >= size - 1) { x = 1 + (i % (size - 2)); y = size - 2; }
                    bool harvester = i < 8, pile = i >= 8 && i < 11, dock = i == 11;
                    var d = Add(x, y, recipe: !harvester && !pile && !dock, running: !pile && !dock);
                    d.Pile = pile; d.Dock = dock;
                    if (harvester) Em.GetBuffer<BuildingOutputSlot>(d.E).Add(new BuildingOutputSlot { ItemID = Hematite, Quantity = 18 });
                    else if (d.Recipe)
                    {
                        var r = Em.GetBuffer<RecipeInputSlot>(d.E);
                        r.Add(new RecipeInputSlot { ItemID = Hematite, Quantity = 2 });
                        r.Add(new RecipeInputSlot { ItemID = Steel, Quantity = 1 });
                    }
                    n++;
                }
                // 100 workers: 35 transporters, 5 builders, the rest posted miners / smelters.
                for (int i = 0; i < 100; i++)
                {
                    string role = i < 35 ? CrewRules.Transporter : i < 40 ? CrewRules.Builder : (i % 2 == 0 ? "miner" : "smelter");
                    int post = i < 40 ? CrewRules.NoPost : Defs[i % 40].Key;
                    Roster.Add(new CrewWorkerSaveData { id = i + 1, role = role, level = 1 + i % 3, postPosKey = post });
                }
                Sync.Sync(Roster, Infos, new Vector2Int(size / 2, 0), true, Cfg, Cache, true);
                foreach (var w in Roster) { Sync.TryGetAgent(w.id, out var e); Agents.Add(e); }
            }

            Def Add(int x, int y, bool recipe, bool running)
            {
                var e = Em.CreateEntity();
                Em.AddComponentData(e, new BuildingInventoryConfig { OutputCapacity = 20, InputCapacity = 20 });
                Em.AddBuffer<BuildingInputSlot>(e);
                Em.AddBuffer<BuildingOutputSlot>(e);
                if (recipe) { Em.AddBuffer<RecipeInputSlot>(e); Em.AddBuffer<CraftStagingSlot>(e); }
                Cache.SetBlocked(x, y, true);
                var info = new CrewBuildingInfo { PosKey = CrewRules.PosKey(x, y), Box = new CrewBox(x, y, 1, 1) };
                Infos.Add(info);
                var d = new Def { E = e, Key = info.PosKey, Recipe = recipe, Running = running };
                Defs.Add(d);
                return d;
            }

            /// <summary>What <c>CrewService.BuildHaulBuildings</c> does per building (the buffers into a board snapshot plus the spot).</summary>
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
                    hb.Board.IsPile = d.Pile; hb.Board.IsDock = d.Dock;
                    if (d.Pile) hb.Board.PileCapacity = 100;
                    list.Add(hb);
                }
                return list;
            }

            /// <summary>Gives every transporter back its job, so the next tick has them all idle (the worst steady case for the board).</summary>
            public void ClearHauls()
            {
                for (int i = 0; i < Roster.Count; i++)
                    if (Roster[i].role == CrewRules.Transporter) Em.SetComponentData(Agents[i], default(CrewHaul));
            }

            public void Dispose() { World.Dispose(); Cache.Dispose(); }
        }

        static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

        /// <summary>Runs <paramref name="step"/> N times after a warm-up; returns ms and managed bytes per run.</summary>
        static (double ms, long bytes) Measure(int n, Action step, Action between = null)
        {
            for (int i = 0; i < 3; i++) { between?.Invoke(); step(); }
            long ticks = 0, bytes = 0;
            for (int i = 0; i < n; i++)
            {
                between?.Invoke();
                long b0 = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong();
                long t0 = Stopwatch.GetTimestamp();
                step();
                ticks += Stopwatch.GetTimestamp() - t0;
                { long d = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() - b0; if (d > 0) bytes += d; }   // a GC mid-step gives a negative sample: skipped
            }
            return (Ms(ticks) / n, bytes / n);
        }

        [Test]
        public void HaulerTick_IdleCrew_100Workers_40Buildings()
        {
            using var rig = new Rig(22);
            var r = Measure(20, () => rig.Hauler.Tick(rig.Roster, rig.Cfg, rig.Cache, rig.Snapshot()), rig.ClearHauls);
            UnityEngine.Debug.Log($"[Perf] hauler tick, all transporters idle, 22x22: {r.ms:0.000} ms, {r.bytes / 1024.0:0.0} KB allocated per tick");
            Assert.Less(r.ms, 20.0, "generous ceiling");
        }

        [Test]
        public void HaulerTick_BusyCrew_100Workers_40Buildings()
        {
            using var rig = new Rig(22);
            rig.Hauler.Tick(rig.Roster, rig.Cfg, rig.Cache, rig.Snapshot());   // hand out the jobs once; they stay busy (no move system here)
            var r = Measure(20, () => rig.Hauler.Tick(rig.Roster, rig.Cfg, rig.Cache, rig.Snapshot()));
            UnityEngine.Debug.Log($"[Perf] hauler tick, transporters busy, 22x22: {r.ms:0.000} ms, {r.bytes / 1024.0:0.0} KB allocated per tick");
            var snap = Measure(20, () => rig.Snapshot());
            UnityEngine.Debug.Log($"[Perf] ... of which the building snapshot (CrewHaulBuilding.Read x 40): {snap.ms:0.000} ms, {snap.bytes / 1024.0:0.0} KB");
            Assert.Less(r.ms, 20.0, "generous ceiling");
        }

        [Test]
        public void HaulerTick_LargestGrid_60x60()
        {
            using var rig = new Rig(60);
            var r = Measure(10, () => rig.Hauler.Tick(rig.Roster, rig.Cfg, rig.Cache, rig.Snapshot()), rig.ClearHauls);
            UnityEngine.Debug.Log($"[Perf] hauler tick, all transporters idle, 60x60: {r.ms:0.000} ms, {r.bytes / 1024.0:0.0} KB allocated per tick");
            Assert.Less(r.ms, 40.0, "generous ceiling");
        }

        [Test]
        public void JobBoardPlan_30IdleWorkers_AloneWithoutECS()
        {
            var boards = new List<CrewBoardBuilding>();
            for (int i = 0; i < 40; i++)
            {
                var b = new CrewBoardBuilding { Key = CrewRules.PosKey(i, 1), SpotX = i % 20, SpotY = i / 20, Running = i >= 8, OutputCapacity = 20 };
                if (i < 8) b.Out[Hematite] = 18;
                else { b.Inputs.Add(new CrewBoardInput { Item = Hematite, RecipeQty = 2 }); b.Inputs.Add(new CrewBoardInput { Item = Steel, RecipeQty = 1 }); }
                if (i >= 8 && i < 11) { b.IsPile = true; b.PileCapacity = 100; b.Running = false; b.Inputs.Clear(); }
                boards.Add(b);
            }
            var idle = new List<CrewBoardWorker>();
            for (int i = 0; i < 30; i++) idle.Add(new CrewBoardWorker { Id = i + 1, X = i % 20, Y = 5, Level = 1 });
            var cfg = CrewConfig.Default;
            var r = Measure(50, () => CrewJobBoard.Plan(boards, idle, cfg));
            UnityEngine.Debug.Log($"[Perf] job board plan, 40 buildings, 30 idle: {r.ms:0.000} ms, {r.bytes / 1024.0:0.0} KB allocated");
            Assert.Less(r.ms, 10.0, "generous ceiling");
        }

        [TestCase(22)]
        [TestCase(60)]
        public void FlowFieldRebuild_AfterOneObstacleChange(int size)
        {
            using var rig = new Rig(size);
            int dests = rig.Cache.DestCount;
            rig.Cache.RebuildStale(singleThread: true);
            double total = 0;
            const int runs = 5;
            for (int i = 0; i < runs; i++)
            {
                rig.Cache.SetBlocked(size - 2 - i, size - 2, true);   // a building placed: every field goes stale
                int stale = rig.Cache.StaleCount();
                long t0 = Stopwatch.GetTimestamp();
                rig.Cache.RebuildStale(singleThread: true);
                total += Ms(Stopwatch.GetTimestamp() - t0);
                Assert.AreEqual(dests, stale, "one obstacle change makes every field stale");
            }
            UnityEngine.Debug.Log($"[Perf] flow-field rebuild of all {dests} fields on {size}x{size}, one thread: {total / runs:0.00} ms ({total / runs / Math.Max(1, dests):0.000} ms a field)");
            Assert.Less(total / runs, 300.0, "generous ceiling");
        }

        [Test]
        public void PowerSolve_30Users_10Nodes()
        {
            var nodes = new List<CrewPowerNode>();
            for (int i = 0; i < 10; i++)
                nodes.Add(new CrewPowerNode { Key = i + 1, MinX = i * 2, MinY = 3, MaxX = i * 2, MaxY = 3, Influence = 3, Link = 4, IsPlant = i % 4 == 0, Supply = 100 });
            var users = new List<CrewPowerUser>();
            for (int i = 0; i < 30; i++)
                users.Add(new CrewPowerUser { Key = 100 + i, MinX = i % 20, MinY = 5, MaxX = i % 20, MaxY = 5, Draw = 10, Working = true });
            var r = Measure(100, () => CrewPower.Solve(nodes, users));
            UnityEngine.Debug.Log($"[Perf] power solve, 10 nodes, 30 users: {r.ms:0.000} ms, {r.bytes / 1024.0:0.0} KB allocated");
            Assert.Less(r.ms, 5.0, "generous ceiling");
        }
    }
}
