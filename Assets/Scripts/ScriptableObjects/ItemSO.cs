using UnityEngine;

namespace MobileIdleBuilder
{
    [CreateAssetMenu(fileName = "New Item", menuName = "MobileIdleBuilder/Item")]
    public class ItemSO : ScriptableObject
    {
        [Header("Identity")]
        public string id;               // matches game_data.json id
        public string displayName;
        public string DisplayName => Loc.Data(displayName);
        public string symbol;           // chemical symbol or notation
        public Sprite icon;

        [Header("ECS Reference")]
        public int itemId;              // integer ID used in ECS components

        [Header("Classification")]
        public int tier;                // 1 = subatomic, 2 = atomic, etc.
        public ItemCategory category;
        public TierSO tierData;

        [Header("Scientific Data")]
        public int atomicNumber;        // 0 if not an element
        public int atomicMass;          // 0 if not an element
        public string charge;           // e.g. "+1", "-1", "0", "+2/3"
        public bool isRadioactive;
        public DecayType decayType;
        public string halfLifeNote;     // display only, not simulated
        public bool isFissile;

        [Header("Harvesting")]
        public bool isHarvested;        // true = raw resource, no recipe
        [Tooltip("World whose buildings or fields make this item; empty = shared. Inventory views in another world hide it.")]
        public string world = "";
        public string fieldType = FieldTypes.None;   // free-form field-type id (see FieldTypes)

        [Header("Secondary Particle")]
        public bool isSecondaryParticle;
        public ParticleUse particleUses;

        [Header("Codex")]
        [TextArea(2, 5)]
        public string codexEntry;
        public string CodexEntry => Loc.Data(codexEntry);
        public bool codexUnlocked;      // runtime — false by default, set on first craft

        [Header("Economy")]
        public float baseSellValue;
        public float moneyValue;            // $ when the crew world's trucks and dock pay for it (scripts/crew_money.py); 0 = not priced
        public int   crewDepth;             // chain depth in the crew world (scripts/crew_money.py): the truck order premium reads it
        [Tooltip("Crew world (C7): leaves the Blast Furnace hot; a load picked up at a furnace carries heat (scripts/crew_money.py).")]
        public bool  crewHot;
        public float isotopeSellMultiplier;

        /// <summary>
        /// True for particles that fly off a reaction instead of staying in the building (neutrinos,
        /// gamma photons). As a recipe byproduct they pay their sell value as entropy on every craft.
        /// </summary>
        public bool escapesAsEntropy;
    }
}
