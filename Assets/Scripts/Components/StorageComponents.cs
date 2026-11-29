using Unity.Entities;

namespace MobileIdleBuilder
{
    // Storage building (Chemistry cycles, docs/agents/tasks/feature-chem-cycles.md). It keeps a set amount of
    // material circulating in a closed loop: its first output port (Loop out) releases what the loop is short of,
    // its second (Overflow out) carries everything the loop does not need. StorageSystem runs it.

    /// <summary>Marks a Storage building (<see cref="BuildingSO.isStorage"/>).</summary>
    public struct StorageTag : IComponentData { }

    /// <summary>One row of the Storage's loop list: keep this many of the item circulating.</summary>
    [InternalBufferCapacity(StorageRules.MaxTargets)]
    public struct StorageTarget : IBufferElementData
    {
        public int ItemID;
        public int Count;
    }

    /// <summary>The Storage's reserve: material held back so a loss in the loop can be refilled.</summary>
    [InternalBufferCapacity(4)]
    public struct StorageStock : IBufferElementData
    {
        public int ItemID;
        public int Quantity;
    }

    /// <summary>
    /// Items that came in through Feed in (the Storage's second input port): fresh material from the sources, never
    /// part of the loop. StorageSystem sends each into a short loop, the reserve, or Overflow.
    /// </summary>
    [InternalBufferCapacity(4)]
    public struct StorageFeedSlot : IBufferElementData
    {
        public int ItemID;
        public int Quantity;
    }

    /// <summary>
    /// What Feed in may still take (budget keys: what the loop lacks plus what the reserve has room for), written by
    /// StorageSystem each frame. A Storage beside a passing stream takes only items that fit (ConveyorSystem).
    /// </summary>
    [InternalBufferCapacity(4)]
    public struct StorageRoom : IBufferElementData
    {
        public int Key;
        public int N;
    }

    /// <summary>Items waiting at the Overflow port. Loop out uses the ordinary <see cref="BuildingOutputSlot"/>.</summary>
    [InternalBufferCapacity(4)]
    public struct StorageOverflowSlot : IBufferElementData
    {
        public int ItemID;
        public int Quantity;
    }

    /// <summary>
    /// The last loop census, for the inspector: per budget key (an element, or an item counted as itself) what the
    /// loop holds and what the loop list asks for. Key &lt; 0 = element (<see cref="StorageRules.ElementSymbol"/>),
    /// key &gt;= 0 = item id.
    /// </summary>
    [InternalBufferCapacity(4)]
    public struct StorageLoopCount : IBufferElementData
    {
        public int Key;
        public int Have;
        public int Want;
    }

    /// <summary>Census result: whether Loop out leads back to this Storage, and how many buildings are on the loop.</summary>
    public struct StorageStatus : IComponentData
    {
        public byte   Closed;
        public int    Buildings;
        public int    Overflowed;   // items sent out of Overflow since placement (runtime only)
        public int    Cycle;        // chem cycles: 1 + index of the complete cycle on the loop (Cycles.All), 0 = none
        public int    NearCycle;    // 1 + index of the cycle with the most steps on the loop, 0 = none
        public byte   OverList;     // the loop holds more than its list: something on it adds material (no loop pay)
    }

    /// <summary>Recipes set on the loop's buildings at the last census, for the inspector's cycle line.</summary>
    [InternalBufferCapacity(4)]
    public struct StorageLoopRecipe : IBufferElementData
    {
        public int RecipeID;
    }
}
