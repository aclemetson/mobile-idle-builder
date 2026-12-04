using System;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The Ignition Drive prestige track (#645): +25% craft and harvest speed per level on the opening chain, the
    /// recipes game_data marks <c>opening_chain</c> (quarks to Carbon). Live production reads it from the
    /// <see cref="RecipeSpeedBonus"/> table this writes; the idle snapshot, belt priming and the inspector call
    /// <see cref="For(RecipeSO)"/> directly, so live, offline and displayed rates agree.
    /// </summary>
    public static class RecipeSpeedTable
    {
        private static RecipeSO[] _recipes;

        /// <summary>Every recipe in game_data order (Resources/RecipeDatabase), cached.</summary>
        private static RecipeSO[] Recipes =>
            _recipes ??= Resources.Load<RecipeDatabaseSO>("RecipeDatabase")?.allRecipes ?? Array.Empty<RecipeSO>();

        /// <summary>The opening-chain speed multiplier from Ignition Drive levels: 1 with none, or without the shop.</summary>
        public static float OpeningMultiplier()
        {
            var ups = PersistentUpgradeService.Instance;
            return ups == null ? 1f : 1f + ups.GetEffect(UpgradeEffectType.OpeningChainSpeed);
        }

        /// <summary>Speed multiplier for <paramref name="recipe"/>: Ignition Drive on the opening chain, genes on a life form.</summary>
        public static float For(RecipeSO recipe) => recipe == null ? 1f
            : (recipe.openingChain ? OpeningMultiplier() : 1f) * Evolution.EffectsFor(recipe.recipeId).Speed;

        /// <summary>Speed multiplier for the recipe with ECS id <paramref name="recipeId"/>.</summary>
        public static float For(int recipeId)
        {
            if (recipeId < 0) return 1f;
            foreach (var r in Recipes)
                if (r != null && r.recipeId == recipeId) return For(r);
            return 1f;
        }

        /// <summary>Rewrites the table in the default world (no-op before ECS is up).</summary>
        public static void Refresh()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated) return;
            Apply(world.EntityManager);
        }

        /// <summary>
        /// Writes one <see cref="RecipeSpeedBonus"/> per recipe id into the singleton table, creating the entity on
        /// first use. With no bonus anywhere the table is left empty, which every reader treats as 1.
        /// </summary>
        public static void Apply(EntityManager em) => Apply(em, Recipes, OpeningMultiplier());

        /// <summary>Testable core of <see cref="Apply(EntityManager)"/>.</summary>
        public static void Apply(EntityManager em, RecipeSO[] recipes, float openingMult)
        {
            Entity table;
            using (var q = em.CreateEntityQuery(ComponentType.ReadOnly<RecipeSpeedTableTag>()))
            {
                if (q.IsEmpty)
                {
                    table = em.CreateEntity(typeof(RecipeSpeedTableTag));
                    em.SetName(table, "RecipeSpeedTable");
                    em.AddBuffer<RecipeSpeedBonus>(table);
                }
                else table = q.GetSingletonEntity();
            }

            var buf = em.GetBuffer<RecipeSpeedBonus>(table);
            buf.Clear();
            if (recipes == null) return;
            float MultOf(RecipeSO r) => (r.openingChain ? openingMult : 1f) * Evolution.EffectsFor(r.recipeId).Speed;
            if (!Array.Exists(recipes, r => r != null && MultOf(r) != 1f)) return;

            int maxId = -1;
            foreach (var r in recipes)
                if (r != null && r.recipeId > maxId) maxId = r.recipeId;
            buf.ResizeUninitialized(maxId + 1);
            for (int i = 0; i < buf.Length; i++) buf[i] = new RecipeSpeedBonus { Mult = 1f };
            foreach (var r in recipes)
                if (r != null && r.recipeId >= 0)
                    buf[r.recipeId] = new RecipeSpeedBonus { Mult = MultOf(r) };
        }
    }
}
