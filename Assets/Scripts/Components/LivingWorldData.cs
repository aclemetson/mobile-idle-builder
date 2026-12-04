using Unity.Entities;

namespace MobileIdleBuilder
{
    /// <summary>
    /// On every building placed in a living world (WorldSO.livingWorld, Biology), pools included. There are no belts
    /// there: <see cref="FeedingSystem"/> moves items straight to the buildings that need them and can reach them.
    /// </summary>
    public struct LivingBuilding : IComponentData
    {
        /// <summary>How far (tiles past its edge) this building takes food from. 0 = it doesn't eat (a pool).</summary>
        public float Reach;
        /// <summary>1 = what nobody needs goes to the player's inventory instead of Maxwell's Demon.</summary>
        public byte Keep;
        /// <summary>Which eater is served first next time, so a scarce item is shared in turns.</summary>
        public int Cursor;
    }

    /// <summary>
    /// One delivery, for <see cref="FeedingVisualizer"/> to draw. Lives on the <see cref="FeedLog"/> entity.
    /// </summary>
    [InternalBufferCapacity(0)]
    public struct FeedEvent : IBufferElementData
    {
        public Entity From;
        public Entity To;
        public int    ItemID;
    }

    public struct FeedLog : IComponentData { }
}
