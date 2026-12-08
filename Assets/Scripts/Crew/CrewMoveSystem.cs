using System.Diagnostics;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;

namespace MobileIdleBuilder.Crew
{
    /// <summary>
    /// Moves every <see cref="CrewAgent"/> along its destination's flow field (C0 spike). Bins agents by
    /// cell (Burst counting sort), then steps them in parallel (Burst IJobEntity) with separation.
    /// Requires the <see cref="CrewNav"/> singleton, so it never runs in the game, only in the
    /// CrewSpike dev scene and tests. OnUpdate itself is not Burst so it can time the jobs (Stopwatch)
    /// for the spike readout; the jobs are completed inside the update.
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

            state.Dependency.Complete();
            var snapshot  = _agents.ToComponentDataArray<CrewAgent>(Allocator.TempJob);
            var cellStart = new NativeArray<int>(nav.Cells + 1, Allocator.TempJob);
            var sorted    = new NativeArray<int>(snapshot.Length, Allocator.TempJob);

            var bin = new BinAgentsJob { Width = nav.Width, Height = nav.Height, Agents = snapshot, CellStart = cellStart, Sorted = sorted };
            var move = new MoveAgentsJob { Dt = dt, Nav = nav, Agents = snapshot, CellStart = cellStart, Sorted = sorted };

            if (CrewSpikeStats.ForceSingleThread)
            {
                bin.Run();
                move.Run(_agents);
            }
            else
            {
                var h = bin.Schedule(state.Dependency);
                h = move.ScheduleParallel(_agents, h);
                h.Complete();
            }
            state.Dependency = default;

            int confused = 0;
            for (int i = 0; i < snapshot.Length; i++) if (snapshot[i].State == CrewAgentState.Confused) confused++;
            snapshot.Dispose(); cellStart.Dispose(); sorted.Dispose();

            CrewSpikeStats.Confused = confused; // last frame's states (snapshot taken before the move)
            CrewSpikeStats.MoveMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
        }
    }

    /// <summary>Counting sort of agents by cell: agents of cell c are Sorted[CellStart[c] .. CellStart[c+1]).</summary>
    [BurstCompile(CompileSynchronously = true)]
    public struct BinAgentsJob : IJob
    {
        public int Width, Height;
        [ReadOnly] public NativeArray<CrewAgent> Agents;
        public NativeArray<int> CellStart; // cells + 1, zeroed
        public NativeArray<int> Sorted;

        public void Execute()
        {
            int cells = Width * Height;
            for (int i = 0; i < Agents.Length; i++)
            {
                int c = CrewSteering.CellOf(Agents[i].Position, Width, Height);
                if (c >= 0) CellStart[c + 1]++;
            }
            for (int c = 0; c < cells; c++) CellStart[c + 1] += CellStart[c];
            var fill = new NativeArray<int>(cells, Allocator.Temp);
            for (int i = 0; i < Agents.Length; i++)
            {
                int c = CrewSteering.CellOf(Agents[i].Position, Width, Height);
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
        [ReadOnly] public NativeArray<CrewAgent> Agents; // snapshot in query order
        [ReadOnly] public NativeArray<int> CellStart;
        [ReadOnly] public NativeArray<int> Sorted;

        void Execute([EntityIndexInQuery] int index, ref CrewAgent agent)
        {
            var sep = CrewSteering.Separation(index, agent.Position, Agents, CellStart, Sorted, Nav.Width, Nav.Height);
            CrewSteering.Step(ref agent, Nav, Dt, sep);
        }
    }
}
