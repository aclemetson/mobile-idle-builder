using System.Diagnostics;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace MobileIdleBuilder.Crew
{
    /// <summary>
    /// Where the game's navigation cache is, for <see cref="CrewMoveSystem"/>: set by <see cref="CrewNavHost"/> while the
    /// crew world is live. Null in the spike scene (which rebuilds its own fields) and in other worlds.
    /// </summary>
    public static class CrewNavLink
    {
        public static CrewFlowFieldCache Cache;
    }

    /// <summary>
    /// Moves every <see cref="CrewAgent"/> along its destination's flow field. Requires the <see cref="CrewNav"/>
    /// singleton, so it only runs while the crew world is live (the game) or in the CrewSpike dev scene and tests.
    ///
    /// One chain of jobs per frame, scheduled and never completed here (C4a, as the C0 spike recommended):
    /// <list type="number">
    /// <item><see cref="CrewNavLink"/> cache: up to <see cref="CrewFlowFieldCache.MaxRebuildsPerFrame"/> stale flow fields
    /// are rebuilt (Burst, parallel). Agents keep walking on the old field until their new one is written.</item>
    /// <item><see cref="CopyPositionsJob"/> (parallel) writes the agents' positions into a snapshot array.</item>
    /// <item><see cref="BinAgentsJob"/> counting-sorts the agents by cell.</item>
    /// <item><see cref="MoveAgentsJob"/> (parallel IJobEntity) steps every agent with separation.</item>
    /// <item>The temp arrays are disposed by dependency.</item>
    /// </list>
    /// The final handle is the system's <c>Dependency</c> (the move job writes <see cref="CrewAgent"/>, so anything that reads
    /// the agents through the EntityManager syncs with it automatically) and the cache's <c>Pending</c> (so an obstacle change
    /// or a dispose waits for it). OnUpdate is not Burst-compiled (it touches the managed cache); the jobs are. Only
    /// <see cref="CrewSpikeStats.CompleteForTiming"/> (the spike readout) and ForceSingleThread complete inside the update.
    /// </summary>
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    public partial struct CrewMoveSystem : ISystem
    {
        EntityQuery _agents;

        public void OnCreate(ref SystemState state)
        {
            _agents = SystemAPI.QueryBuilder().WithAllRW<CrewAgent>().Build();
            state.RequireForUpdate<CrewNav>();
            state.RequireForUpdate(_agents);
        }

        public void OnUpdate(ref SystemState state)
        {
            long t0 = Stopwatch.GetTimestamp();
            var nav = SystemAPI.GetSingleton<CrewNav>();
            float dt = SystemAPI.Time.DeltaTime;
            if (dt > 0.1f) dt = 0.1f; // a long frame must not tunnel agents through walls

            int count = _agents.CalculateEntityCount();
            var h = state.Dependency;

            // 1. Rebuild a couple of stale fields (nothing when the cache is clean, or in the spike scene).
            var cache = CrewNavLink.Cache;
            if (cache != null && cache.Blocked == nav.Blocked)
                h = cache.ScheduleRebuildStale(CrewFlowFieldCache.MaxRebuildsPerFrame, h, out _);

            // 2-4. Snapshot positions, bin by cell, step.
            var positions = new NativeArray<float2>(count, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            var cellStart = new NativeArray<int>(nav.Cells + 1, Allocator.TempJob);
            var sorted    = new NativeArray<int>(count, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);

            var copy = new CopyPositionsJob { Positions = positions };
            var bin  = new BinAgentsJob { Width = nav.Width, Height = nav.Height, Positions = positions, CellStart = cellStart, Sorted = sorted };
            var move = new MoveAgentsJob { Dt = dt, Nav = nav, Positions = positions, CellStart = cellStart, Sorted = sorted };

            if (CrewSpikeStats.ForceSingleThread)
            {
                h.Complete();
                copy.Run(_agents);
                bin.Run();
                move.Run(_agents);
                positions.Dispose(); cellStart.Dispose(); sorted.Dispose();
                state.Dependency = default;
                if (cache != null) cache.Pending = default;
            }
            else
            {
                h = copy.ScheduleParallel(_agents, h);
                h = bin.Schedule(h);
                h = move.ScheduleParallel(_agents, h);
                h = JobHandle.CombineDependencies(positions.Dispose(h), cellStart.Dispose(h), sorted.Dispose(h));
                if (CrewSpikeStats.CompleteForTiming) { h.Complete(); h = default; }
                state.Dependency = h;
                if (cache != null && cache.Blocked == nav.Blocked) cache.Pending = h;
            }

            CrewSpikeStats.MoveMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
        }
    }

    /// <summary>Copies the agents' positions into a snapshot indexed by query order (the separation reads neighbours from it).</summary>
    [BurstCompile(CompileSynchronously = true)]
    public partial struct CopyPositionsJob : IJobEntity
    {
        [NativeDisableParallelForRestriction] public NativeArray<float2> Positions;

        void Execute([EntityIndexInQuery] int index, in CrewAgent agent) => Positions[index] = agent.Position;
    }

    /// <summary>Counting sort of agents by cell: agents of cell c are Sorted[CellStart[c] .. CellStart[c+1]).</summary>
    [BurstCompile(CompileSynchronously = true)]
    public struct BinAgentsJob : IJob
    {
        public int Width, Height;
        [ReadOnly] public NativeArray<float2> Positions;
        public NativeArray<int> CellStart; // cells + 1, zeroed
        public NativeArray<int> Sorted;

        public void Execute()
        {
            int cells = Width * Height;
            for (int i = 0; i < Positions.Length; i++)
            {
                int c = CrewSteering.CellOf(Positions[i], Width, Height);
                if (c >= 0) CellStart[c + 1]++;
            }
            for (int c = 0; c < cells; c++) CellStart[c + 1] += CellStart[c];
            var fill = new NativeArray<int>(cells, Allocator.Temp);
            for (int i = 0; i < Positions.Length; i++)
            {
                int c = CrewSteering.CellOf(Positions[i], Width, Height);
                if (c < 0) continue;
                Sorted[CellStart[c] + fill[c]] = i;
                fill[c]++;
            }
            fill.Dispose();
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    public partial struct MoveAgentsJob : IJobEntity
    {
        public float Dt;
        public CrewNav Nav; // arrays are [ReadOnly] in the struct
        [ReadOnly] public NativeArray<float2> Positions; // snapshot in query order
        [ReadOnly] public NativeArray<int> CellStart;
        [ReadOnly] public NativeArray<int> Sorted;

        void Execute([EntityIndexInQuery] int index, ref CrewAgent agent)
        {
            var sep = CrewSteering.Separation(index, agent.Position, Positions, CellStart, Sorted, Nav.Width, Nav.Height);
            CrewSteering.Step(ref agent, Nav, Dt, sep);
        }
    }
}
