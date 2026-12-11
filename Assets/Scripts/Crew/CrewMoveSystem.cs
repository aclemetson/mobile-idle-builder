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
    /// <item><see cref="MoveAgentsJob"/> (parallel IJobEntity) steps every agent. Workers pass through each other
    /// (owner 2026-12-10): the old separation pass (a position snapshot, a sort by cell and a push) knocked them off their paths.</item>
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

            var h = state.Dependency;

            // 1. Rebuild a couple of stale fields (nothing when the cache is clean, or in the spike scene).
            var cache = CrewNavLink.Cache;
            if (cache != null && cache.Blocked == nav.Blocked)
                h = cache.ScheduleRebuildStale(CrewFlowFieldCache.MaxRebuildsPerFrame, h, out _);

            // 2. Step every agent.
            var move = new MoveAgentsJob { Dt = dt, Nav = nav };

            if (CrewSpikeStats.ForceSingleThread)
            {
                h.Complete();
                move.Run(_agents);
                state.Dependency = default;
                if (cache != null) cache.Pending = default;
            }
            else
            {
                h = move.ScheduleParallel(_agents, h);
                if (CrewSpikeStats.CompleteForTiming) { h.Complete(); h = default; }
                state.Dependency = h;
                if (cache != null && cache.Blocked == nav.Blocked) cache.Pending = h;
            }

            CrewSpikeStats.MoveMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    public partial struct MoveAgentsJob : IJobEntity
    {
        public float Dt;
        public CrewNav Nav; // arrays are [ReadOnly] in the struct

        void Execute(ref CrewAgent agent) => CrewSteering.Step(ref agent, Nav, Dt, float2.zero);
    }
}
