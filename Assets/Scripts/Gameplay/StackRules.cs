using System;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Physics lattice L3 (owner 2026-12-05): building on top of a stackable building adds a layer. A stack of n offers
    /// the stacked recipes (scripts/stack_recipes.py) that fold up to n rungs into one craft. A stacked recipe's time
    /// in game_data is already 80% of its layers' total; it draws 80% of its layers' power. The stack efficiency
    /// upgrade lowers both to 50%. The stacking line (research effect <see cref="BuildingSO.stackEffect"/>) sets how
    /// high a stack may go, up to <see cref="BuildingSO.stackCap"/>. Pure, for the placer, the inspector and tests.
    /// </summary>
    public static class StackRules
    {
        /// <summary>The share of time and power every stack starts at (the stacked recipes' times are built on it).</summary>
        public const float BaseFactor = 0.8f;

        public static bool IsStackable(BuildingSO so) => so != null && so.stackCap > 1;

        public static bool IsStacked(RecipeSO r) => r != null && r.minStack > 1;

        /// <summary>Highest stack the research allows: 1 + the stacking line's total, capped by the building.</summary>
        public static int MaxHeight(BuildingSO so, float effectTotal) =>
            !IsStackable(so) ? 1 : Mathf.Clamp(1 + Mathf.Max(0, Mathf.RoundToInt(effectTotal)), 1, so.stackCap);

        /// <summary><see cref="MaxHeight(BuildingSO, float)"/> with the research bought this run.</summary>
        public static int MaxHeightNow(BuildingSO so) =>
            MaxHeight(so, IsStackable(so) && ResearchService.Instance != null
                ? ResearchService.Instance.GetEffectTotal(so.stackEffect) : 0f);

        /// <summary>True when a stack <paramref name="height"/> high may run <paramref name="r"/>.</summary>
        public static bool Offers(RecipeSO r, int height) => r == null || r.minStack <= Mathf.Max(1, height);

        /// <summary>
        /// What a stack <paramref name="height"/> high offers in its picker: each base recipe once, as its tallest stack
        /// that fits (a 5-high Spallation stack lists its 52 elements, not 230 recipes), in the order of
        /// <paramref name="available"/>. A single building gets the plain recipes.
        /// </summary>
        public static System.Collections.Generic.List<RecipeSO> PickerList(
            System.Collections.Generic.IEnumerable<RecipeSO> available, int height)
        {
            var best  = new System.Collections.Generic.Dictionary<string, RecipeSO>();
            var order = new System.Collections.Generic.List<string>();
            foreach (var r in available)
            {
                if (r == null || !Offers(r, height)) continue;
                string key = string.IsNullOrEmpty(r.stackOf) ? r.id : r.stackOf;
                if (!best.TryGetValue(key, out var have)) { best[key] = r; order.Add(key); }
                else if (r.minStack > have.minStack) best[key] = r;
            }
            var list = new System.Collections.Generic.List<RecipeSO>(order.Count);
            foreach (var k in order) list.Add(best[k]);
            return list;
        }

        /// <summary>Time and power share at efficiency <paramref name="level"/> (level 1 or no table = 80%).</summary>
        public static float Factor(BuildingSO so, int level)
        {
            if (so?.stackEfficiencyLevels == null) return BaseFactor;
            float f = BaseFactor;
            foreach (var l in so.stackEfficiencyLevels)
                if (l.level <= level && l.factor > 0f) f = Mathf.Min(f, l.factor);
            return f;
        }

        public static int MaxEfficiencyLevel(BuildingSO so)
        {
            int max = 1;
            if (so?.stackEfficiencyLevels != null)
                foreach (var l in so.stackEfficiencyLevels) max = Math.Max(max, l.level);
            return max;
        }

        /// <summary>The efficiency level after <paramref name="level"/>, or null at the top.</summary>
        public static BuildingStackEfficiencyLevel? NextEfficiency(BuildingSO so, int level)
        {
            if (so?.stackEfficiencyLevels == null) return null;
            foreach (var l in so.stackEfficiencyLevels)
                if (l.level == level + 1) return l;
            return null;
        }

        /// <summary>Seconds per craft: a stacked recipe's 80% time rescaled to the efficiency level; others as listed.</summary>
        public static float CraftTime(RecipeSO r, BuildingSO so, int level) =>
            r == null ? 1f : IsStacked(r) ? r.baseCraftTime * Factor(so, level) / BaseFactor : r.baseCraftTime;

        /// <summary>Power multiple: a stacked recipe draws its layers' power at the efficiency factor.</summary>
        public static float PowerMultiplier(RecipeSO r, BuildingSO so, int level) =>
            IsStacked(r) ? r.minStack * Factor(so, level) : 1f;

        /// <summary>The building's draw for <paramref name="r"/> at speed level and stack efficiency level.</summary>
        public static float DrawEV(BuildingSO so, int speedLevel, RecipeSO r, int level) =>
            BuildingSO.PowerDrawFor(so, speedLevel, r) * PowerMultiplier(r, so, level);

        /// <summary>
        /// The recipe a stack runs after it drops to <paramref name="height"/>: the current one if it still fits, else
        /// the tallest stack of the same base recipe that fits, else the base recipe (null when none is found).
        /// </summary>
        public static RecipeSO AfterHeight(BuildingSO so, RecipeSO current, int height)
        {
            if (Offers(current, height)) return current;
            string baseId = current.stackOf;
            RecipeSO best = null;
            if (so?.supportedRecipes != null)
                foreach (var r in so.supportedRecipes)
                {
                    if (r == null || !Offers(r, height)) continue;
                    bool same = r.id == baseId || (!string.IsNullOrEmpty(r.stackOf) && r.stackOf == baseId);
                    if (same && (best == null || r.minStack > best.minStack)) best = r;
                }
            return best;
        }

        /// <summary>Entropy spent on the efficiency upgrade up to <paramref name="level"/> (for the demolish refund).</summary>
        public static long EfficiencySpent(BuildingSO so, int level)
        {
            long spent = 0;
            if (so?.stackEfficiencyLevels != null)
                foreach (var l in so.stackEfficiencyLevels)
                    if (l.level > 1 && l.level <= level) spent += l.costBaseCurrency;
            return spent;
        }

        /// <summary>
        /// Entropy spent on a stack beyond its first layer: the layers above it (each at the placement price, with the
        /// prestige cost reduction) and the efficiency upgrade. 0 for a single building.
        /// </summary>
        public static long StackSpent(BuildingSO so, int height, int level, float costReduction)
        {
            if (!IsStackable(so)) return 0;
            return Math.Max(0, height - 1) * EntropyWallet.ReducedCost(so.entropyCost, costReduction)
                   + EfficiencySpent(so, level);
        }

        /// <summary>Height and efficiency level of a building entity (1, 1 without a stack).</summary>
        public static (int height, int level) Read(EntityManager em, Entity e)
        {
            if (!em.HasComponent<BuildingStack>(e)) return (1, 1);
            var s = em.GetComponentData<BuildingStack>(e);
            return (Math.Max(1, s.Height), Math.Max(1, s.Level));
        }

        /// <summary>
        /// Sets <paramref name="recipe"/> on a crafter: process data (stack craft time), recipe slots, staged inputs back
        /// to the input buffer, and the power draw. The caller deals with inputs and outputs the new recipe does not use
        /// (<see cref="RecipeSwitch"/>, <see cref="SurplusSale.SellUnusedInputs"/>).
        /// </summary>
        public static void ApplyRecipe(EntityManager em, Entity e, BuildingSO so, RecipeSO recipe)
        {
            if (recipe == null || !em.Exists(e)) return;
            var (_, level) = Read(em, e);
            em.SetComponentData(e, new RecipeProcessData
            {
                RecipeID         = recipe.recipeId,
                CraftTime        = CraftTime(recipe, so, level),
                Progress         = 0f,
                InputsSatisfied  = false,
                IsCrafting       = false,
                ByproductEntropy = recipe.EscapeEntropyPerCraft,
                LoopEntropy      = recipe.loopEntropy
            });

            var inputBuf = em.GetBuffer<RecipeInputSlot>(e);
            inputBuf.Clear();
            if (recipe.inputs != null)
                foreach (var input in recipe.inputs)
                    if (input.item != null)
                        inputBuf.Add(new RecipeInputSlot { ItemID = input.item.itemId, Quantity = input.quantity });

            var outputBuf = em.GetBuffer<RecipeOutputSlot>(e);
            outputBuf.Clear();
            foreach (var (item, qty) in recipe.ProducedOutputs())
                outputBuf.Add(new RecipeOutputSlot { ItemID = item.itemId, Quantity = qty });

            // A half-gathered craft goes back to the input first, so the unused inputs can be sold and the new recipe
            // re-gathers the rest (CraftStaging).
            if (em.HasBuffer<CraftStagingSlot>(e) && em.HasBuffer<BuildingInputSlot>(e))
                CraftStaging.ReturnToInput(em.GetBuffer<CraftStagingSlot>(e), em.GetBuffer<BuildingInputSlot>(e));

            RebakeDraw(em, e, so, recipe);
        }

        /// <summary>Re-reads the power draw: the recipe (dynamic buildings), the speed level and the stack.</summary>
        public static void RebakeDraw(EntityManager em, Entity e, BuildingSO so, RecipeSO recipe)
        {
            if (so == null || !so.requiresPower || !em.HasComponent<PowerConsumer>(e) || !em.HasComponent<BuildingData>(e)) return;
            var (_, level) = Read(em, e);
            var pc = em.GetComponentData<PowerConsumer>(e);
            pc.DrawEV = DrawEV(so, em.GetComponentData<BuildingData>(e).UpgradeLevel, recipe, level);
            em.SetComponentData(e, pc);
        }
    }
}
