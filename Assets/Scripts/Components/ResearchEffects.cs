using Unity.Entities;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Global multipliers granted by unlocked research (e.g. Transportation I = +10% belt speed).
    /// Singleton on the player entity, baked at 1 in <c>PlayerInventoryAuthoring</c> and rewritten by
    /// <see cref="ResearchService"/> whenever the unlocked set changes. Must stay blittable.
    /// Kept separate from <see cref="GlobalProductionBonus"/>, which MegastructureService overwrites whole.
    /// </summary>
    public struct ResearchEffects : IComponentData
    {
        public float ConveyorSpeedMult; // multiplies belt item speed; 1 = no bonus

        /// <summary>
        /// Largest stack a Chemistry building may drop onto a stream (<see cref="StreamStack"/>). 0 or 1 = no
        /// stacking (before the Gas Compression research). Read through <see cref="StreamStackRules.MaxUnlocked"/>.
        /// </summary>
        public int MaxStreamStack;

        /// <summary>How much more ATP may float on a living world's map (<see cref="AtpPool.Cap"/>).</summary>
        public int ExtraAtp;

        /// <summary>Added to the speed of ATP harvesters, as a fraction (0 = none).</summary>
        public float AtpSpeedBonus;
    }
}
