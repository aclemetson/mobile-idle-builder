using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Which Research panel tab a node sits on (#641): Main = the progression line (new items, buildings, worlds,
    /// Chemistry cycles); Improvement = optional boosts on longer timers (scripts/research_tracks.py).
    /// </summary>
    public enum ResearchTrack { Main, Improvement }

    public static class ResearchTracks
    {
        /// <summary>game_data.json's "track": "improvement" (any case) is Improvement; empty or "main" is Main.
        /// Returns false for any other value (Main is used then).</summary>
        public static bool TryParse(string value, out ResearchTrack track)
        {
            track = ResearchTrack.Main;
            if (string.IsNullOrEmpty(value) || string.Equals(value, "main", System.StringComparison.OrdinalIgnoreCase))
                return true;
            if (!string.Equals(value, "improvement", System.StringComparison.OrdinalIgnoreCase)) return false;
            track = ResearchTrack.Improvement;
            return true;
        }
    }

    [CreateAssetMenu(fileName = "New Research", menuName = "MobileIdleBuilder/Research")]
    public class ResearchSO : ScriptableObject
    {
        [Header("Identity")]
        public string id;
        public string displayName;
        public string DisplayName => Loc.Data(displayName);
        public string description;
        public string Description => Loc.Data(description);
        public Sprite icon;

        [Header("Tree Position")]
        public ResearchBranch branch;
        public ResearchSO[] prerequisites;  // must be completed before this unlocks
        public int depthInTree;             // used for UI layout
        public string block;                // research block (game phase) id, ResearchDatabaseSO.blocks
        public int treeX = -1;              // research tree position from the editor (docs/research-tree.html); -1 = auto
        public int treeY = -1;
        public string requiredWorld;        // world id that must be unlocked before this can start ("" = none); WorldGate
        public string world;                // world whose Research tab lists it ("" = Physics); not a gate (see requiredWorld)
        public ResearchTrack track;         // Main / Improvements tab inside the world's research (#641)
        public UpgradeRequirement[] requiredUpgrades;   // prestige shop levels a wall's research needs (WallGate, P6)

        [Header("Cost")]
        public long costBaseCurrency;       // long: late research costs pass 2^31 under the derived economy
        public int costPrestigeCurrency;    // 0 for most research
        public long moneyCost;              // $ in the crew world (cost / crew_money_scale, scripts/crew_money.py); 0 elsewhere

        [Header("Timer")]
        public int durationSeconds;         // research time in seconds; 0 = instant unlock

        [Header("Modifiers")]
        [Tooltip("Multiplier applied to the field tap cooldown while this research is unlocked.\n" +
                 "1 = no effect; 0.85 = 15% shorter. Stacks multiplicatively across unlocked research.")]
        public float fieldCooldownMult = 1f;

        [Tooltip("Typed effects (e.g. ConveyorSpeed 0.10 = +10% belt speed). Same-type values add up across unlocked research.")]
        public ResearchEffect[] effects;

        [Tooltip("Physics lattice L5: items Maxwell's Demon must receive before this research can start (a pack). " +
                 "Survives prestige: ResearchDeliveries.")]
        public RecipeIngredient[] deliveries;

        [Tooltip("Engineering stages (2026-12-17): items another world must make and deliver to its own Demon or Calorimeter " +
                 "before this research can start. Asked again every run: ResearchDeliveries.WorldDone.")]
        public RecipeIngredient[] worldDeliveries;

        [Tooltip("Physics lattice L6: dialogue played once per save, the first time this research completes " +
                 "(ResearchIntros). Empty = none.")]
        public string introDialogueId;

        [Header("Unlocks")]
        public ItemSO[] unlocksItems;
        public RecipeSO[] unlocksRecipes;
        public BuildingSO[] unlocksBuildings;
        public bool unlocksGridExpansion;
        public ResearchSO[] unlocksResearch;

        [Header("Prestige Behavior")]
        public bool resetsOnPrestige;       // always true currently

        [Header("Codex")]
        [TextArea(2, 5)]
        public string codexEntry;
    }
}
