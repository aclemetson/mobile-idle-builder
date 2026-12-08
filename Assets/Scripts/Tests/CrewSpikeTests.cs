using System.Collections.Generic;
using MobileIdleBuilder.Crew;
using NUnit.Framework;
using Unity.Collections;
using Unity.Core;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>C0 crew spike: flow-field correctness, the Confused state, cache invalidation, the worker mesh budget.</summary>
    public class CrewSpikeTests
    {
        const int U = CrewFlowField.Unreachable;

        // '#' = blocked, 'T' = target, anything else open. Row 0 of the array is the TOP row (y = h - 1).
        static CrewFlowFieldCache Grid(params string[] rows)
        {
            int h = rows.Length, w = rows[0].Length;
            var cache = new CrewFlowFieldCache(w, h, 4);
            for (int r = 0; r < h; r++)
            for (int x = 0; x < w; x++)
            {
                int y = h - 1 - r;
                if (rows[r][x] == '#') cache.SetBlocked(x, y, true);
                if (rows[r][x] == 'T') cache.GetOrAddDestination(x, y);
            }
            return cache;
        }

        // ------------------------------------------------------------------ shortest paths

        [Test]
        public void OpenGrid_CostsAreOctileDistances()
        {
            using var c = Grid(
                "...",
                "...",
                "T..");
            c.RebuildStale();
            Assert.AreEqual(0,  c.Cost(0, 0, 0));
            Assert.AreEqual(10, c.Cost(0, 1, 0));
            Assert.AreEqual(14, c.Cost(0, 1, 1));
            Assert.AreEqual(20, c.Cost(0, 2, 0));
            Assert.AreEqual(24, c.Cost(0, 2, 1));
            Assert.AreEqual(28, c.Cost(0, 2, 2));
        }

        [Test]
        public void Wall_PathGoesAroundAndNeverCutsCorners()
        {
            // Wall at x = 2 for y = 0..1, open at the top. From (4,0) the walk must go over the wall.
            using var c = Grid(
                ".....",
                "..#..",
                "T.#..");
            c.RebuildStale();
            // (4,0) -> (3,1) 14 -> (3,2) 10 -> (2,2) 10 -> (1,2) 10 -> (0,1) 14 -> (0,0) 10 = 68
            Assert.AreEqual(68, c.Cost(0, 4, 0));
            // (3,0) -> (3,1) 10 -> (2,2)? diagonal past the wall's top corner (2,1) is refused -> (3,2) 10 -> ... = 64
            Assert.AreEqual(64, c.Cost(0, 3, 0));
            Assert.AreEqual(U,  c.Cost(0, 2, 0), "blocked cells are unreachable");
        }

        [Test]
        public void EnclosedCell_IsUnreachable()
        {
            using var c = Grid(
                "T....",
                "..###",
                "..#.#",
                "..###");
            c.RebuildStale();
            Assert.AreEqual(U, c.Cost(0, 3, 1));
            Assert.AreNotEqual(U, c.Cost(0, 0, 0));
        }

        [Test]
        public void RandomGrids_MatchBruteForceShortestPaths()
        {
            var rng = new Unity.Mathematics.Random(77);
            for (int trial = 0; trial < 25; trial++)
            {
                int w = rng.NextInt(3, 9), h = rng.NextInt(3, 9);
                using var c = new CrewFlowFieldCache(w, h, 1);
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (rng.NextFloat() < 0.3f) c.SetBlocked(x, y, true);
                int tx = rng.NextInt(0, w), ty = rng.NextInt(0, h);
                c.SetBlocked(tx, ty, false);
                c.GetOrAddDestination(tx, ty);
                c.RebuildStale();

                var expected = BellmanFord(c, ty * w + tx);
                for (int i = 0; i < w * h; i++)
                    Assert.AreEqual(expected[i], c.Fields[i], $"trial {trial} cell {i % w},{i / w}");
            }
        }

        static int[] BellmanFord(CrewFlowFieldCache c, int target)
        {
            int w = c.Width, h = c.Height, n = w * h;
            var d = new int[n];
            for (int i = 0; i < n; i++) d[i] = U;
            d[target] = 0;
            for (bool changed = true; changed;)
            {
                changed = false;
                for (int i = 0; i < n; i++)
                {
                    if (d[i] == U) continue;
                    int x = i % w, y = i / w;
                    for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        if (!CrewFlowField.CanStep(w, h, c.Blocked, x, y, dx, dy)) continue;
                        int j = (y + dy) * w + x + dx;
                        int nd = d[i] + CrewFlowField.StepCost(dx, dy);
                        if (nd < d[j]) { d[j] = nd; changed = true; }
                    }
                }
            }
            return d;
        }

        [Test]
        public void TryNextCell_FollowsAShortestPath()
        {
            using var c = Grid(
                ".....",
                "..#..",
                "T.#..");
            c.RebuildStale();
            int w = c.Width;
            int cell = 0 * w + 4, steps = 0, walked = 0;
            while (cell != 0 && steps++ < 20)
            {
                Assert.IsTrue(CrewFlowField.TryNextCell(c.Width, c.Height, c.Blocked, c.Fields, 0, cell, out int next));
                int dx = next % w - cell % w, dy = next / w - cell / w;
                walked += CrewFlowField.StepCost(dx, dy);
                Assert.AreEqual(0, c.Blocked[next]);
                cell = next;
            }
            Assert.AreEqual(0, cell);
            Assert.AreEqual(68, walked, "the greedy walk costs exactly the field value");
        }

        // ------------------------------------------------------------------ confused

        [Test]
        public void NoPath_AgentIsConfused_AndRecoversWhenTheWallOpens()
        {
            using var c = Grid(
                "T.#..",
                "..#..",
                "..#..");
            c.RebuildStale();
            var nav = c.ToNav();
            var a = new CrewAgent { Position = new float2(4.5f, 0.5f), Target = 0, Speed = 2f, State = CrewAgentState.Walking, Seed = 1 };
            CrewSteering.Step(ref a, nav, 0.1f, float2.zero);
            Assert.AreEqual(CrewAgentState.Confused, a.State);
            Assert.AreEqual(new float2(4.5f, 0.5f), a.Position, "a confused agent stands still");

            c.SetBlocked(2, 0, false);
            c.RebuildStale();
            CrewSteering.Step(ref a, c.ToNav(), 0.1f, float2.zero);
            Assert.AreEqual(CrewAgentState.Walking, a.State);
            Assert.Less(a.Position.x, 4.5f, "walks toward the target once a path exists");
        }

        [Test]
        public void MoveSystem_MarksAgentWithoutPathConfused()
        {
            using var c = Grid(
                "T.#..",
                "..#..",
                "..#..");
            c.RebuildStale();
            using var world = new World("CrewSpikeTest");
            var em = world.EntityManager;
            var sys = world.CreateSystem<CrewMoveSystem>();
            em.SetComponentData(em.CreateEntity(typeof(CrewNav)), c.ToNav());
            var stuck = em.CreateEntity(typeof(CrewAgent));
            em.SetComponentData(stuck, new CrewAgent { Position = new float2(4.5f, 1.5f), Speed = 2f, Seed = 3 });
            var free = em.CreateEntity(typeof(CrewAgent));
            em.SetComponentData(free, new CrewAgent { Position = new float2(1.5f, 1.5f), Speed = 2f, Seed = 5 });

            world.SetTime(new TimeData(0.1, 0.1f));
            sys.Update(world.Unmanaged);

            Assert.AreEqual(CrewAgentState.Confused, em.GetComponentData<CrewAgent>(stuck).State);
            var f = em.GetComponentData<CrewAgent>(free);
            Assert.AreEqual(CrewAgentState.Walking, f.State);
            Assert.Less(math.distance(f.Position, new float2(0.5f, 2.5f)), math.distance(new float2(1.5f, 1.5f), new float2(0.5f, 2.5f)));
        }

        [Test]
        public void Agents_NeverEnterBlockedCells()
        {
            using var c = Grid(
                "......",
                ".####.",
                "......",
                "T.....");
            c.RebuildStale();
            var nav = c.ToNav();
            var a = new CrewAgent { Position = new float2(3.5f, 3.5f), Speed = 2f, Seed = 9 };
            for (int i = 0; i < 200; i++)
            {
                CrewSteering.Step(ref a, nav, 0.05f, new float2(0f, -1f)); // separation pushes into the wall
                int cell = CrewSteering.CellOf(a.Position, c.Width, c.Height);
                Assert.AreEqual(0, c.Blocked[cell], $"step {i} at {a.Position}");
            }
        }

        // ------------------------------------------------------------------ cache

        [Test]
        public void Destinations_AreCachedPerCell()
        {
            using var c = new CrewFlowFieldCache(6, 6, 4);
            int a = c.GetOrAddDestination(1, 1);
            Assert.AreEqual(a, c.GetOrAddDestination(1, 1));
            Assert.AreNotEqual(a, c.GetOrAddDestination(4, 4));
            Assert.AreEqual(2, c.RebuildStale());
            Assert.AreEqual(0, c.RebuildStale(), "clean fields are not rebuilt");
        }

        [Test]
        public void ObstacleChange_InvalidatesCachedFields()
        {
            using var c = Grid(
                "....",
                "....",
                "T...");
            c.RebuildStale();
            Assert.IsFalse(c.IsStale(0));
            Assert.AreEqual(30, c.Cost(0, 3, 0));

            c.SetBlocked(1, 0, true);
            c.SetBlocked(1, 1, true);
            Assert.IsTrue(c.IsStale(0), "an obstacle makes the field stale");
            Assert.AreEqual(1, c.RebuildStale());
            Assert.AreEqual(64, c.Cost(0, 3, 0), "the rebuilt field goes around the new wall");

            int version = c.ObstacleVersion;
            c.SetBlocked(1, 0, true); // no change
            Assert.AreEqual(version, c.ObstacleVersion);
            Assert.IsFalse(c.IsStale(0));
        }

        // ------------------------------------------------------------------ mesh

        [Test]
        public void WorkerMesh_IsLowPoly()
        {
            var m = CrewMeshes.Worker();
            try { Assert.Less(CrewMeshes.TriangleCount(m), 600); Assert.Greater(CrewMeshes.TriangleCount(m), 50); }
            finally { Object.DestroyImmediate(m); }
        }

        [TestCase(0, 50, 600)]
        [TestCase(1, 350, 700)]      // concept A, ~520
        [TestCase(2, 1800, 2600)]    // concept A+, ~2.2k
        public void WorkerDetailLevels_HitTheirTriangleBudgets_AtTheSameSize(int detail, int min, int max)
        {
            var m = CrewMeshes.Worker(detail);
            try
            {
                int tris = CrewMeshes.TriangleCount(m);
                Assert.That(tris, Is.InRange(min, max), $"detail {detail}: {tris} tris");
                Assert.That(m.bounds.min.y, Is.EqualTo(0f).Within(0.02f), "stands on y = 0");
                Assert.That(m.bounds.size.y, Is.InRange(0.7f, 0.95f), "about 0.8 cells tall");
                foreach (var n in m.normals) Assert.IsFalse(float.IsNaN(n.x) || float.IsNaN(n.y) || float.IsNaN(n.z));
            }
            finally { Object.DestroyImmediate(m); }
        }

        // ------------------------------------------------------------------ device test

        [Test]
        public void DeviceTest_PassStageIsAPlus200On60()
        {
            var s = CrewSpikeController.DeviceStages[CrewSpikeController.PassStage];
            Assert.AreEqual(2, s.Detail);
            Assert.AreEqual(200, s.Agents);
            Assert.AreEqual(60, s.Grid);
        }

        [Test]
        public void DeviceTest_Summarise_PercentilesAndSlowFrames()
        {
            var frames = new List<float>();
            for (int i = 1; i <= 100; i++) frames.Add(i);    // 1..100 ms
            var st = CrewSpikeController.Summarise(frames);
            Assert.AreEqual(50.5f, st.Avg, 1e-4f);
            Assert.AreEqual(95f, st.P95);    // nearest rank: the 95th of 100
            Assert.AreEqual(99f, st.P99);
            Assert.AreEqual(100f, st.Max);
            Assert.AreEqual(67f, st.SlowPct, 1e-4f);         // 34..100 ms are over 33.3
            Assert.AreEqual(0, CrewSpikeController.Summarise(new List<float>()).N);
        }

        [Test]
        public void DevBootScene_RequestIsConsumedOnce()
        {
            string saved = PlayerPrefs.GetString(DevBootScene.PrefKey, null);
            try
            {
                DevBootScene.Request("CrewSpike");
                Assert.IsTrue(DevBootScene.TryConsume(out string scene));
                Assert.AreEqual("CrewSpike", scene);
                Assert.IsTrue(DevBootScene.BootedByRequest);
                Assert.IsFalse(DevBootScene.TryConsume(out _), "one-shot: the next launch is the normal game");
                DevBootScene.Request("CrewSpike");
                DevBootScene.Cancel();
                Assert.IsFalse(DevBootScene.TryConsume(out _));
            }
            finally
            {
                DevBootScene.ResetStatics();
                if (string.IsNullOrEmpty(saved)) PlayerPrefs.DeleteKey(DevBootScene.PrefKey);
                else PlayerPrefs.SetString(DevBootScene.PrefKey, saved);
            }
        }
    }
}
