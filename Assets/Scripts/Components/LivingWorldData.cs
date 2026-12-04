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
        /// <summary>ATP one craft takes (BuildingSO.atpPerCraft).</summary>
        public int AtpPerCraft;
        /// <summary>ATP it holds for the next craft.</summary>
        public int Atp;
        /// <summary>1 = its ingredients are ready and it is short of ATP.</summary>
        public byte Wants;
        /// <summary>Its place in the queue for ATP, lowest first. 0 = not asking.</summary>
        public uint Ticket;
        /// <summary>Reach without genes (BuildingSO.reachTiles); EvolutionSystem writes <see cref="Reach"/> from it.</summary>
        public float BaseReach;
        /// <summary>Output multiplier from the genes of the life form it makes. 0 = none.</summary>
        public float OutputMult;
        /// <summary>Share of each craft's ATP its genes give back, and the part of one ATP saved so far.</summary>
        public float AtpSaving, AtpSaved;
    }

    /// <summary>A harvester on an ATP Spring: it lets ATP out onto the map instead of making items to sell.</summary>
    public struct AtpSource : IComponentData
    {
        /// <summary>ATP a minute per unit of CollectorData.OutputRate, so a speed upgrade raises it too.</summary>
        public float PerRate;
        /// <summary>ATP a minute right now, bonuses included (written by AtpSystem).</summary>
        public float PerMinute;
        public float Progress;
    }

    /// <summary>Singleton: the ATP floating around the living world, free for the next building in the queue.</summary>
    public struct AtpPool : IComponentData
    {
        public const int BaseCap = 10;
        public int   Floating;
        public int   Cap;
        /// <summary>Buildings still waiting for ATP.</summary>
        public int   Waiting;
        public float PerMinute;
        public uint  LastTicket;
    }

    /// <summary>
    /// One delivery (no <see cref="To"/>: ATP let out; no <see cref="From"/>: floating ATP taken), for <see cref="FeedingVisualizer"/> to draw. Lives on the <see cref="FeedLog"/> entity.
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
