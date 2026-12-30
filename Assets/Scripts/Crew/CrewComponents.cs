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
        /// <summary>2026-12-09: the way to face while standing at the post (towards the building it works, set by
        /// <c>CrewAgentSync</c>); zero = keep <see cref="Heading"/>. Drawing only.</summary>
        public float2 Face;
        public uint   Seed;     // Unity.Mathematics.Random state (next destination picks)
        /// <summary>
        /// C4a: 1 = a site worker with a fixed post. It stays Arrived at its destination (no ping-pong to another
        /// one) and stays Confused until a path opens (no re-pick). 0 = the spike's wandering agent.
        /// </summary>
        public byte   Hold;
    }

    /// <summary>
    /// C4a: links an agent entity to a roster worker (<c>CrewWorkerSaveData.id</c>). Role is the index in
    /// <see cref="CrewRoleIndex"/>; Striking is 1 while the worker is on strike (a sign over the head).
    /// </summary>
    public struct CrewWorkerRef : IComponentData
    {
        public int  Id;
        public byte Role;
        public byte Level;
        public byte Striking;
    }

    /// <summary>Where a transporter is in its job (<see cref="CrewHaul.Phase"/>).</summary>
    public static class CrewHaulPhase
    {
        public const byte None = 0;       // idle: takes a job from the board
        public const byte ToSource = 1;   // walking to the source's work spot to pick up
        public const byte ToDest = 2;     // carrying the load to the destination's work spot
    }

    /// <summary>
    /// C4b: a transporter's job (docs/agents/tasks/archive/crew-c4b-transporters.md). Lives on every agent, but only transporters
    /// ever leave <see cref="CrewHaulPhase.None"/>. Source and Dest are building anchor keys (x * 10000 + y), so a demolished
    /// or moved building is simply not found. Item is the ECS item id; Qty is what the job was planned for, Carried what the
    /// cart holds once it is picked up. Only the main thread writes it (<see cref="CrewHauler"/>).
    /// </summary>
    public struct CrewHaul : IComponentData
    {
        public byte Phase;
        public int  Source, Dest;
        public int  Item;
        public int  Qty;
        public int  Carried;
        /// <summary>C7: seconds of heat the carried load has left (a hot item picked up at a furnace starts with <c>crew_heat_seconds</c>); 0 = cold.</summary>
        public float Heat;
    }

    /// <summary>
    /// Singleton: read-only views of the flow-field cache's arrays (owned and disposed by
    /// <see cref="CrewFlowFieldCache"/>). Fields holds DestCount fields of Width*Height costs each.
    /// </summary>
    public struct CrewNav : IComponentData
    {
        public int Width;
        public int Height;
        public int DestCount;   // slots the agents may use: the cache's span (spike) or its capacity (the game)
        [ReadOnly] public NativeArray<byte> Blocked;
        [ReadOnly] public NativeArray<int>  DestCells;
        [ReadOnly] public NativeArray<int>  Fields;

        public int Cells => Width * Height;
    }

    /// <summary>Main-thread timings for the spike readout (Stopwatch, milliseconds).</summary>
    public static class CrewSpikeStats
    {
        public static double MoveMs;        // CrewMoveSystem.OnUpdate; includes the jobs only when CompleteForTiming
        public static int    Confused;      // agents in the Confused state after the last move
        public static bool   ForceSingleThread;
        /// <summary>
        /// Complete the move jobs inside OnUpdate so <see cref="MoveMs"/> includes them (spike readout and benchmark only).
        /// Off in the game, where the jobs run on worker threads and nothing waits for them.
        /// </summary>
        public static bool   CompleteForTiming; // run the move job on the main thread (worst-case estimate)
    }
}
