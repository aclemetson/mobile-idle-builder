using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace MobileIdleBuilder.Crew
{
    // C0 spike (docs/agents/tasks/crew-c0-spike-results.md): walking workers on a grid flow field.
    // Nothing here runs in the game: CrewMoveSystem requires the CrewNav singleton, which only the
    // CrewSpike dev scene creates.

    public enum CrewAgentState : byte
    {
        Walking  = 0,
        Arrived  = 1, // standing at its destination for a moment, then picks the next one
        Confused = 2, // no path from where it stands to its destination ("?" over the head)
    }

    /// <summary>One walking worker. Position is on the XZ plane in cell units: cell (x, y) spans [x, x+1) x [y, y+1).</summary>
    public struct CrewAgent : IComponentData
    {
        public float2 Position;
        public int    Cell;     // y * width + x of Position, -1 before the first update
        public int    Target;   // destination slot in the flow-field cache
        public float  Speed;    // cells per second
        public CrewAgentState State;
        public float  Timer;    // seconds in the current state
        public float2 Heading;  // last walking direction (for facing)
        public uint   Seed;     // Unity.Mathematics.Random state (next destination picks)
    }

    /// <summary>
    /// Singleton: read-only views of the flow-field cache's arrays (owned and disposed by
    /// <see cref="CrewFlowFieldCache"/>). Fields holds DestCount fields of Width*Height costs each.
    /// </summary>
    public struct CrewNav : IComponentData
    {
        public int Width;
        public int Height;
        public int DestCount;
        [ReadOnly] public NativeArray<byte> Blocked;
        [ReadOnly] public NativeArray<int>  DestCells;
        [ReadOnly] public NativeArray<int>  Fields;

        public int Cells => Width * Height;
    }

    /// <summary>Main-thread timings for the spike readout (Stopwatch, milliseconds).</summary>
    public static class CrewSpikeStats
    {
        public static double MoveMs;        // CrewMoveSystem.OnUpdate, jobs included (completed in the update)
        public static int    Confused;      // agents in the Confused state after the last move
        public static bool   ForceSingleThread; // run the move job on the main thread (worst-case estimate)
    }
}
