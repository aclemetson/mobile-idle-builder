using Unity.Entities;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Per-recipe craft and harvest speed, indexed by RecipeID, on one singleton entity (<see cref="RecipeSpeedTableTag"/>).
    /// Today only the Ignition Drive prestige track writes it (opening_chain recipes, #645); every other entry is 1.
    /// ProductionSystem and CollectorSystem multiply a building's progress by its recipe's entry. An empty or missing
    /// table means no recipe has a bonus. Written by <see cref="RecipeSpeedTable.Apply"/> on load and on purchase.
    /// </summary>
    public struct RecipeSpeedBonus : IBufferElementData
    {
        public float Mult;

        /// <summary>The multiplier for <paramref name="recipeId"/>: 1 outside the table or when unset. Burst-safe.</summary>
        public static float Lookup(in DynamicBuffer<RecipeSpeedBonus> table, int recipeId)
        {
            if (recipeId < 0 || recipeId >= table.Length) return 1f;
            float m = table[recipeId].Mult;
            return m > 0f ? m : 1f;
        }
    }

    /// <summary>Marks the singleton entity that holds the <see cref="RecipeSpeedBonus"/> table.</summary>
    public struct RecipeSpeedTableTag : IComponentData { }
}
