using UnityEngine;

namespace MobileIdleBuilder
{
    [CreateAssetMenu(fileName = "New Achievement", menuName = "MobileIdleBuilder/Achievement")]
    public class AchievementSO : ScriptableObject
    {
        [Header("Identity")]
        public string id;
        public string displayName;
        public string DisplayName => Loc.Data(displayName);
        [TextArea(1, 3)]
        public string description;
        public string Description => Loc.Data(description);
        public Sprite icon;
        public bool isHidden;               // hidden until unlocked

        [Header("Category")]
        public AchievementCategory category; // Progression, Daily, Weekly, or Monthly

        [Header("Trigger")]
        public AchievementTrigger triggerType;
        public string triggerTargetId;      // item/building/research id if applicable
        public int triggerQuantity;         // e.g. craft 100 of item
        [Tooltip("SpendEntropy only: the target is this share of the entropy spent in the last run, never below triggerQuantity. 0 = fixed target.")]
        public float lastRunShare;
        [Tooltip("Not needed for the category's 'complete all' bonus.")]
        public bool optionalForBonus;

        [Header("Milestone line")]
        [Tooltip("Progression milestones in stages share a line id; the menu shows one stage of a line at a time (AchievementLines). Empty = a single achievement.")]
        public string line;
        [Tooltip("1-based stage within the line; each stage needs more of the same thing, counted over the whole game.")]
        public int stage;

        [Header("Rewards")]
        public CosmeticSO[] rewards;        // cosmetics unlocked on completion
        public int paidCurrencyReward;      // Crystals (◆) awarded when claimed
        public int prestigeCurrencyReward;  // prestige currency awarded when claimed

        [Header("Platform")]
        public string platformAchievementId; // Apple Game Center / Google Play id
    }
}
