using System;
using UnityEngine;

namespace MobileIdleBuilder
{
    [Serializable]
    public struct RecipeIngredient
    {
        public ItemSO item;
        public int quantity;
    }

    [CreateAssetMenu(fileName = "New Recipe", menuName = "MobileIdleBuilder/Recipe")]
    public class RecipeSO : ScriptableObject
    {
        [Header("Identity")]
        public string id;               // matches game_data.json id
        public string displayName;
        public string DisplayName => Loc.Data(displayName);
        [Tooltip("Optional short method name shown on the picker's method line (#336), e.g. 'p-p chain'.")]
        public string methodLabel;
        public string MethodLabel => Loc.Data(methodLabel);

        [Header("ECS Reference")]
        public int recipeId;            // integer ID used in ECS components

        [Header("Classification")]
        public int tier;
        public RecipeCategory category;

        [Header("Inputs")]
        public RecipeIngredient[] inputs;
        public ItemSO[] neutronAdjustment;  // for isotope recipes only

        [Header("Output")]
        public ItemSO outputItem;
        public int outputQuantity = 1;

        [Header("Byproducts")]
        public RecipeIngredient[] byproducts;   // e.g. alpha particle from fusion

        [Header("Timing")]
        public float baseCraftTime = 1f;
        public float manualCraftTime;           // may differ from building craft time
        /// <summary>Seconds a field collector (Harvester, Nucleon Harvester) takes per item at level 1 on this recipe;
        /// 0 = 1 s. The opening chain's particles take 2.5 s (#645, 5 s nucleons); every other mine 1 s.</summary>
        public float collectorSeconds;
        /// <summary>Living worlds: a harvester on this recipe lets out this much ATP a minute at level 1, no items.</summary>
        public float atpPerMinute;
        /// <summary>Quarks-to-Carbon recipe (game_data opening_chain): the Ignition Drive prestige track speeds it up,
        /// crafting and harvesting both (RecipeSpeedTable).</summary>
        public bool openingChain;
        /// <summary>Life forms (Biology): the recipe id of the form this one evolves from, and how many generations of it
        /// that takes (<see cref="Evolution"/>). Blank = not evolved.</summary>
        public string evolvesFrom;
        public int    evolveGenerations;
        /// <summary>Physics lattice L3: a stacked recipe (scripts/stack_recipes.py) names the plain recipe it folds and
        /// the layers a stack needs to offer it (<see cref="StackRules"/>). Blank / 1 = an ordinary recipe.</summary>
        public string stackOf;
        public int    minStack = 1;

        [Header("Crew")]
        [Tooltip("Crew world (C2c): the role that runs this recipe (miner, smelter, forger). Empty = not a crew recipe.")]
        public string crewRole;
        [Tooltip("Crew world (C6a): power class 0 none, 1 = crew_draw_ev, 2 = crew_draw_ev_electro, 3 = crew_draw_ev_antimatter (scripts/crew_money.py).")]
        public int crewPower;
        [Tooltip("Crew world (C7): the building only takes this recipe's hot items hot (a load whose heat ran out is refused; scripts/crew_money.py).")]
        public bool crewHotInput;

        [Header("Power")]
        public bool powerCostIsDynamic;         // true = calculated from atomic mass
        public float fixedPowerCostEV;

        [Header("Buildings")]
        public BuildingSO[] validBuildings;
        public bool canCraftManually;

        [Header("Unlock")]
        public bool knownFromStart;
        public ResearchSO requiredResearch;
        public ResearchSO unlocksResearch;

        [Header("Simplification")]
        public bool isSimplified;
        [TextArea(1, 3)]
        public string simplificationNote;
        /// <summary>Chem cycles: entropy each craft pays wherever it runs (a burn's heat). Part of <see cref="EscapeEntropyPerCraft"/>.</summary>
        public float heat;
        /// <summary>Chem cycles: entropy each craft pays on a complete cycle loop, instead of <see cref="heat"/>.</summary>
        public float loopEntropy;

        /// <summary>
        /// Every item a craft puts in the building's output: the main output, then each byproduct that doesn't
        /// escape (an alpha particle from a decay, neutrons stripped from a nucleus, #322). Escaping byproducts
        /// are paid as entropy instead (<see cref="EscapeEntropyPerCraft"/>).
        /// </summary>
        public System.Collections.Generic.List<(ItemSO item, int quantity)> ProducedOutputs()
        {
            var list = new System.Collections.Generic.List<(ItemSO, int)>();
            if (outputItem != null) list.Add((outputItem, outputQuantity));
            if (byproducts != null)
                foreach (var b in byproducts)
                    if (b.item != null && b.quantity > 0 && !b.item.escapesAsEntropy) list.Add((b.item, b.quantity));
            return list;
        }

        /// <summary>
        /// Entropy paid on every craft by byproducts that escape the building (see
        /// <see cref="ItemSO.escapesAsEntropy"/>): quantity x sell value, summed. 0 when none escape.
        /// </summary>
        public float EscapeEntropyPerCraft
        {
            get
            {
                float total = heat > 0f ? heat : 0f;
                if (byproducts == null) return total;
                foreach (var b in byproducts)
                    if (b.item != null && b.item.escapesAsEntropy && b.quantity > 0)
                        total += b.quantity * b.item.baseSellValue;
                return total;
            }
        }
    }
}
