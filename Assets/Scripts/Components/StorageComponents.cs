using Unity.Entities;

namespace MobileIdleBuilder
{
    // Storage building (Chemistry cycles, docs/agents/tasks/feature-chem-cycles.md). A 1x1 building placed on a stream:
    // one input, Loop out at 90 degrees (its first output port) and Overflow straight ahead (its second). It keeps a
    // set number of atoms (or items) going round the loop that starts at Loop out and joins the stream again above it.
    // StorageSystem runs it.

    /// <summary>Marks a Storage building (<see cref="BuildingSO.isStorage"/>).</summary>
    public struct StorageTag : IComponentData { }

    /// <summary>One row of the Storage's setting: keep this many of the key in the loop. Key &lt; 0 = an element
    /// (minus its atomic number, <see cref="StorageRules.ElementKey"/>), key &gt;= 0 = an item counted as itself.</summary>
    [InternalBufferCapacity(StorageRules.MaxTargets)]
    public struct StorageTarget : IBufferElementData
    {
        public int Key;
        public int Count;
    }

    /// <summary>Items waiting at the Overflow port. Loop out uses the ordinary <see cref="BuildingOutputSlot"/>.</summary>
    [InternalBufferCapacity(4)]
    public struct StorageOverflowSlot : IBufferElementData
    {
        public int ItemID;
        public int Quantity;
    }

    /// <summary>
    /// The last loop census, for the inspector: per key what the loop holds and what the setting asks for.
    /// </summary>
    [InternalBufferCapacity(4)]
    public struct StorageLoopCount : IBufferElementData
    {
        public int Key;
        public int Have;
        public int Want;
    }

    /// <summary>Census result: whether Loop out's channel comes back to this Storage, and what is on it.</summary>
    public struct StorageStatus : IComponentData
    {
        public byte   Closed;
        public byte   Broken;       // StorageRules.Break: why it is not closed
        public int    Buildings;
        public int    Overflowed;   // items sent out of Overflow since placement (runtime only)
        public int    Cycle;        // chem cycles: 1 + index of the complete cycle on the loop (Cycles.All), 0 = none
        public int    NearCycle;    // 1 + index of the cycle with the most steps on the loop, 0 = none
        public byte   OverList;     // the loop holds more than its setting: something on it adds material (no loop pay)
        /// <summary>
        /// Where the loop's own channel joins another stream (#830): <see cref="LoopJoin"/> is the merge tile and
        /// <see cref="LoopFeeder"/> the loop's last tile, which hands into it. ConveyorSystem gives the loop right of
        /// way there, like a roundabout. Entity.Null when the loop never joins anything (or the census found no loop).
        /// </summary>
        public Entity LoopJoin;
        public Entity LoopFeeder;
    }

    /// <summary>Recipes set on the loop's buildings at the last census, for the inspector's cycle line.</summary>
    [InternalBufferCapacity(4)]
    public struct StorageLoopRecipe : IBufferElementData
    {
        public int RecipeID;
    }
}
