using System;
using UnityEngine;

namespace MobileIdleBuilder
{
    [Serializable]
    public struct BuildingUpgradeLevel
    {
        public int level;
        public float outputRate;             // production rate multiplier; for Maxwell's Demon: throughput multiplier
        public float powerCostEV;
        public float outputEV;               // for generators
        public float influenceRadiusTiles;   // for generators
        public float linkRadiusTiles;        // for power sources: node-to-node connection range
        public long costBaseCurrency;        // long: late upgrade costs pass 2^31
        public int costPrestigeCurrency;     // 0 if not required
    }

    [Serializable]
    public struct BuildingStorageUpgradeLevel
    {
        public int level;
        public int maxOutputItems;           // max items in output buffer at this upgrade level
        public long costBaseCurrency;        // long: late upgrade costs pass 2^31
        public int costPrestigeCurrency;
    }

    [Serializable]
    public struct BuildingStackEfficiencyLevel
    {
        public int level;
        public float factor;                 // share of the layers' time and power a stack takes (0.8 at level 1)
        public long costBaseCurrency;        // long: late upgrade costs pass 2^31
    }

    [Serializable]
    public struct BuildingInputUpgradeLevel
    {
        public int level;
        public int maxInputItems;            // max total items in input buffer at this upgrade level
        public long costBaseCurrency;        // long: late upgrade costs pass 2^31
        public int costPrestigeCurrency;
    }

    [CreateAssetMenu(fileName = "New Building", menuName = "MobileIdleBuilder/Building")]
    public class BuildingSO : ScriptableObject
    {
        [Header("Identity")]
        public string id;
        public string displayName;
        public string DisplayName => Loc.Data(displayName);
        [TextArea(1, 3)]
        public string description;
        public string Description => Loc.Data(description);
        public Sprite icon;
        public GameObject prefab;

        [Header("ECS Reference")]
        public int buildingId;

        [Header("Classification")]
        public int tier;
        public BuildingCategory category;
        public bool isObsoleteable;
        [TextArea(1, 2)]
        public string obsoleteCondition;
        public string ObsoleteCondition => Loc.Data(obsoleteCondition);
        /// <summary>Research id that makes this building obsolete (Build menu tags it); empty = never.</summary>
        public string obsoletedByResearch;

        [Header("Power")]
        public bool requiresPower;
        public bool isPowerSource;
        public float basePowerCostEV;
        public bool powerCostIsDynamic;     // true = driven by active recipe
        public float baseOutputEV;          // for power source buildings only
        public float influenceRadiusTiles;
        public float linkRadiusTiles;

        [Header("Living worlds (WorldSO.livingWorld, e.g. Biology)")]
        [Tooltip("How far past its edge, in tiles, this building takes food from.")]
        public float reachTiles;
        /// <summary>Living worlds: ATP one craft takes (AtpSystem).</summary>
        public int atpPerCraft;

        [Header("Streams (worlds with WorldSO.streamTransport, e.g. Chemistry)")]
        [Tooltip("Spring: the stream starts at this building's output and carries this much flow (L/s).")]
        public bool isSpring;
        public float streamFlow;
        [Tooltip("Flow (L/s) this building takes from the stream it sits beside, upstream first. 0 = runs on any stream.")]
        public float flowDraw;
        [Tooltip("A placed entropy sink (Calorimeter): saved, restored and demolished like any building. Maxwell's Demon is the baked, fixed sink.")]
        public bool isPlacedSink;

        /// <summary>Maxwell's Demon: the sink baked from the SubScene, kept as a fixture (see <see cref="DemonTag"/>).</summary>
        public bool IsFixedSink => isEntropySink && !isPlacedSink;

        [Header("Production")]
        public float baseOutputRate;        // items per second
        public RecipeSO[] supportedRecipes;
        public int inputSlotCount;
        public string[] inputSlotLabels;    // e.g. ["Protons", "Neutrons", "Electrons"]
        public bool isEntropySink;          // true = Maxwell's Demon; items in input buffer are consumed for entropy
        public bool isItemFilter;           // true = Filter (#321): routes each item to the output side its rules pick
        public bool isStorage;              // true = Storage (chem cycles): keeps a loop on budget; 1st output Loop out, 2nd Overflow
        public bool assignableOutputs;      // true = the player picks which output side each product leaves by (#322)
        public string[] recipeModeLabels;   // e.g. Slow / Fast: the inspector shows one recipe group at a time (#322)
        public string[] recipeModePrefixes; // recipe id prefix for each mode, same order as recipeModeLabels

        [Header("Placement")]
        public Vector2Int footprint = Vector2Int.one; // width x height in grid cells
        public BuildingStructureKind structureKind;   // bespoke procedural form (None = placeholder cube)
        public BuildingPort[] ports;                  // input/output port layout in local (unrotated) space
        public PlacementRule placementRule;
        public BuildingCategory[] compatibleAdjacentCategories;
        public string[] compatibleFields;   // field-type ids this building can be placed on (see FieldTypes)
        public string[] fieldLayout;        // optional: the field type under each tile, one row per local y ("Quark,Quark"); see FieldLayout
        public string world;                // world id this building is built in ("" = every world); WorldGate

        [Header("Economy")]
        public int entropyCost;             // entropy spent to place this building
        public int moneyCost;               // $ to place it in the crew world (scripts/crew_money.py); 0 = not sold for money
        public string crewRole = "";        // C5a: the crew role that staffs it when it has no recipe (the truck dock: loader)
        [Tooltip("C5a: a base building (the truck dock): placed from the site's baseBuildings, left out of the build menu, never moved or demolished.")]
        public bool baseOnly;
        [Tooltip("C11d: only one may stand in its world (the Dyson Sphere's megastructure site).")]
        public bool onePerWorld;

        [Header("Buffers")]
        public int baseMaxOutputItems;      // max items in output buffer before production stalls (0 = no limit)
        public int baseMaxInputItemsPerSlot;// max items per input slot before upstream conveyor stops (0 = no limit)

        [Header("Upgrades")]
        public BuildingUpgradeLevel[] upgradeLevels;
        public BuildingStorageUpgradeLevel[] storageUpgradeLevels; // increases maxOutputItems
        public BuildingInputUpgradeLevel[] inputUpgradeLevels;     // increases input buffer capacity

        [Header("Stacking (Physics lattice L3, StackRules)")]
        public int stackCap;                                       // highest stack; 0 or 1 = not stackable
        public ResearchEffectType stackEffect;                     // research effect whose total raises the stack
        public BuildingStackEfficiencyLevel[] stackEfficiencyLevels;

        [Header("Special Upgrade")]
        public bool hasSpecialUpgrade;
        public SpecialUpgradeSO specialUpgrade;

        [Header("Unlock")]
        public ResearchSO requiredResearch;
        public bool availableFromStart;

        [Header("Tutorial")]
        [TextArea(1, 2)]
        public string tutorialNote;

        [Header("Decay Collection")]
        public bool collectsDecayParticles;
        public float decayCollectionRate;

        [Header("Codex")]
        [TextArea(2, 5)]
        public string codexEntry;

        // ── Upgrade helpers ───────────────────────────────────────────────

        /// <summary>Returns the next speed upgrade entry (level == currentLevel+1), or null if maxed or no upgrades.</summary>
        public BuildingUpgradeLevel? NextSpeedUpgrade(int currentLevel)
        {
            if (upgradeLevels == null) return null;
            int target = currentLevel + 1;
            foreach (var u in upgradeLevels)
                if (u.level == target) return u;
            return null;
        }

        /// <summary>Returns the next storage upgrade entry (level == currentLevel+1), or null if maxed or no upgrades.</summary>
        public BuildingStorageUpgradeLevel? NextStorageUpgrade(int currentLevel)
        {
            if (storageUpgradeLevels == null) return null;
            int target = currentLevel + 1;
            foreach (var u in storageUpgradeLevels)
                if (u.level == target) return u;
            return null;
        }

        /// <summary>Returns the next input upgrade entry (level == currentLevel+1), or null if maxed or no upgrades.</summary>
        public BuildingInputUpgradeLevel? NextInputUpgrade(int currentLevel)
        {
            if (inputUpgradeLevels == null) return null;
            int target = currentLevel + 1;
            foreach (var u in inputUpgradeLevels)
                if (u.level == target) return u;
            return null;
        }

        /// <summary>Returns the max speed level (1 + number of speed upgrades defined).</summary>
        public int MaxSpeedLevel() => 1 + (upgradeLevels?.Length ?? 0);

        /// <summary>Returns the max storage level (1 + number of storage upgrades defined).</summary>
        public int MaxStorageLevel() => 1 + (storageUpgradeLevels?.Length ?? 0);

        /// <summary>Returns the max input level (1 + number of input upgrades defined).</summary>
        public int MaxInputLevel() => 1 + (inputUpgradeLevels?.Length ?? 0);

        /// <summary>
        /// Returns the ProductionSpeed multiplier for <paramref name="level"/>.
        /// Level 1 = baseline (1f). Higher levels look up outputRate from upgradeLevels.
        /// </summary>
        public static float ProductionSpeedForLevel(BuildingSO so, int level)
        {
            if (so == null || level <= 1 || so.upgradeLevels == null) return 1f;
            foreach (var u in so.upgradeLevels)
                if (u.level == level) return u.outputRate > 0f ? u.outputRate : 1f;
            return 1f;
        }

        /// <summary>
        /// Items per second a field collector (Harvester, Nucleon Harvester) makes at <paramref name="level"/>:
        /// <c>base_output_rate</c> at level 1, the level's <c>upgrade_levels.output_rate</c> above it. Used at
        /// placement, on load, on a speed upgrade and for offline earnings, so all four agree. Never below
        /// a positive floor (1/s when the data has none), like CollectorSystem.
        /// </summary>
        public static float CollectorRateForLevel(BuildingSO so, int level, RecipeSO recipe) =>
            CollectorRateForLevel(so, level) / CollectorSeconds(recipe);

        /// <summary>Seconds per item at level 1 for <paramref name="recipe"/> (its collector_seconds, 1 when unset).</summary>
        public static float CollectorSeconds(RecipeSO recipe) =>
            recipe != null && recipe.collectorSeconds > 0f ? recipe.collectorSeconds : 1f;

        /// <summary>The recipe <paramref name="recipeId"/> among <paramref name="so"/>'s supported recipes, or null.</summary>
        public static RecipeSO SupportedRecipe(BuildingSO so, int recipeId)
        {
            if (so?.supportedRecipes == null || recipeId < 0) return null;
            foreach (var r in so.supportedRecipes)
                if (r != null && r.recipeId == recipeId) return r;
            return null;
        }

        public static float CollectorRateForLevel(BuildingSO so, int level)
        {
            float baseRate = so != null && so.baseOutputRate > 0f ? so.baseOutputRate : 1f;
            if (so == null || level <= 1 || so.upgradeLevels == null) return baseRate;
            foreach (var u in so.upgradeLevels)
                if (u.level == level && u.outputRate > 0f) return u.outputRate;
            return baseRate;
        }

        // ── Power helpers ─────────────────────────────────────────────────

        /// <summary>
        /// Returns the eV draw for a power consumer at <paramref name="level"/>.
        /// Level 1 = so.basePowerCostEV. Higher levels look up powerCostEV from upgradeLevels,
        /// falling back to the base when the upgrade entry leaves it at 0.
        /// </summary>
        /// <summary>
        /// The eV draw with <paramref name="recipe"/> active: when <see cref="powerCostIsDynamic"/>, the recipe's
        /// fixed power cost if it is higher than the level's draw (Neutron Capture: Slow 40 eV, Fast 180 eV).
        /// </summary>
        public static float PowerDrawFor(BuildingSO so, int level, RecipeSO recipe)
        {
            float draw = PowerDrawForLevel(so, level);
            if (so != null && so.powerCostIsDynamic && recipe != null && recipe.fixedPowerCostEV > draw)
                draw = recipe.fixedPowerCostEV;
            return draw;
        }

        /// <summary>Index into <see cref="recipeModePrefixes"/> whose prefix <paramref name="recipeId"/> starts with, or -1.</summary>
        public int RecipeModeOf(string recipeId)
        {
            if (recipeModePrefixes == null || string.IsNullOrEmpty(recipeId)) return -1;
            for (int i = 0; i < recipeModePrefixes.Length; i++)
                if (!string.IsNullOrEmpty(recipeModePrefixes[i]) && recipeId.StartsWith(recipeModePrefixes[i])) return i;
            return -1;
        }

        public static float PowerDrawForLevel(BuildingSO so, int level)
        {
            if (so == null) return 0f;
            if (level <= 1 || so.upgradeLevels == null) return so.basePowerCostEV;
            foreach (var u in so.upgradeLevels)
                if (u.level == level) return u.powerCostEV > 0f ? u.powerCostEV : so.basePowerCostEV;
            return so.basePowerCostEV;
        }

        /// <summary>
        /// Returns the eV output for a power source at <paramref name="level"/>.
        /// Level 1 = so.baseOutputEV. Higher levels look up outputEV from upgradeLevels.
        /// </summary>
        public static float PowerOutputForLevel(BuildingSO so, int level)
        {
            if (so == null) return 0f;
            if (level <= 1 || so.upgradeLevels == null) return so.baseOutputEV;
            foreach (var u in so.upgradeLevels)
                if (u.level == level) return u.outputEV > 0f ? u.outputEV : so.baseOutputEV;
            return so.baseOutputEV;
        }

        /// <summary>
        /// Returns the influence radius (tiles) for a power source at <paramref name="level"/>.
        /// Level 1 = so.influenceRadiusTiles. Higher levels look up influenceRadiusTiles from upgradeLevels.
        /// </summary>
        public static float InfluenceRadiusForLevel(BuildingSO so, int level)
        {
            if (so == null) return 0f;
            if (level <= 1 || so.upgradeLevels == null) return so.influenceRadiusTiles;
            foreach (var u in so.upgradeLevels)
                if (u.level == level) return u.influenceRadiusTiles > 0f ? u.influenceRadiusTiles : so.influenceRadiusTiles;
            return so.influenceRadiusTiles;
        }

        /// <summary>
        /// Returns the link (connection) radius (tiles) for a power source at <paramref name="level"/>.
        /// This is the node-to-node grid-connection range: two power buildings are linked when their
        /// footprint distance is within max(rangeA, rangeB). Level 1 = so.linkRadiusTiles; higher levels
        /// look up linkRadiusTiles from upgradeLevels, falling back to the base when the entry leaves it 0.
        /// </summary>
        public static float LinkRadiusForLevel(BuildingSO so, int level)
        {
            if (so == null) return 0f;
            if (level <= 1 || so.upgradeLevels == null) return so.linkRadiusTiles;
            foreach (var u in so.upgradeLevels)
                if (u.level == level) return u.linkRadiusTiles > 0f ? u.linkRadiusTiles : so.linkRadiusTiles;
            return so.linkRadiusTiles;
        }

        /// <summary>
        /// Returns the output buffer capacity for <paramref name="level"/>.
        /// Level 1 = so.baseMaxOutputItems (or 20 if unset). Higher levels use storageUpgradeLevels. Expanded Vault adds its share.
        /// </summary>
        public static int OutputCapacityForLevel(BuildingSO so, int level) =>
            CapacityRules.WithVault(BaseOutputCapacity(so, level), CapacityRules.VaultBonusNow);

        static int BaseOutputCapacity(BuildingSO so, int level)
        {
            int baseline = (so != null && so.baseMaxOutputItems > 0) ? so.baseMaxOutputItems : 20;
            if (so == null || level <= 1 || so.storageUpgradeLevels == null) return baseline;
            foreach (var u in so.storageUpgradeLevels)
                if (u.level == level) return u.maxOutputItems > 0 ? u.maxOutputItems : baseline;
            return baseline;
        }

        /// <summary>
        /// Returns the input buffer capacity for <paramref name="level"/>.
        /// Level 1 = so.baseMaxInputItemsPerSlot (or 20 if unset). Higher levels use inputUpgradeLevels. Expanded Vault adds its share.
        /// </summary>
        public static int InputCapacityForLevel(BuildingSO so, int level) =>
            CapacityRules.WithVault(BaseInputCapacity(so, level), CapacityRules.VaultBonusNow);

        static int BaseInputCapacity(BuildingSO so, int level)
        {
            int baseline = (so != null && so.baseMaxInputItemsPerSlot > 0) ? so.baseMaxInputItemsPerSlot : 20;
            if (so == null || level <= 1 || so.inputUpgradeLevels == null) return baseline;
            foreach (var u in so.inputUpgradeLevels)
                if (u.level == level) return u.maxInputItems > 0 ? u.maxInputItems : baseline;
            return baseline;
        }
    }
}
