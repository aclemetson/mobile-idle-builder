using Unity.Entities;

namespace MobileIdleBuilder
{
    public struct RecipeProcessData : IComponentData
    {
        public int RecipeID;
        public float CraftTime;
        public float Progress;
        public bool InputsSatisfied;
        /// <summary>Set true by the player to start one production cycle; cleared on completion.</summary>
        public bool IsCrafting;
        /// <summary>Entropy paid per completed craft by escaping byproducts (RecipeSO.EscapeEntropyPerCraft).</summary>
        public float ByproductEntropy;
        /// <summary>Fraction of a craft owed by a fractional output multiplier (see <see cref="OutputCarry"/>).</summary>
        public float OutputCarry;
        /// <summary>Chem cycles: entropy per craft on a complete cycle loop (RecipeSO.loopEntropy), paid instead of
        /// <see cref="ByproductEntropy"/> while <see cref="OnLoop"/> is set.</summary>
        public float LoopEntropy;
        /// <summary>1 while this building's recipe is a step of a complete cycle on a Storage's closed loop
        /// (written by StorageSystem each census).</summary>
        public byte  OnLoop;
    }
}
