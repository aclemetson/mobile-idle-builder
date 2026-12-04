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
        /// <summary>Energy this building uses while it has a recipe (BuildingSO.energyUse).</summary>
        public float EnergyUse;
    }

    /// <summary>A harvester on an energy pool (ATP Spring): it gives energy instead of items, faster with its level.</summary>
    public struct EnergySource : IComponentData
    {
        /// <summary>Energy per unit of CollectorData.OutputRate, so a speed upgrade raises it too.</summary>
        public float PerRate;
    }

    /// <summary>Singleton: the living world's one energy supply. Short of energy, every building slows down alike.</summary>
    public struct LivingEnergy : IComponentData
    {
        public float Supply;
        public float Draw;
        public float Ratio => RatioOf(Supply, Draw);
        public static float RatioOf(float supply, float draw) => draw <= supply ? 1f : supply / draw;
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
