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

        [Header("Rewards")]
        public CosmeticSO[] rewards;        // cosmetics unlocked on completion
        public int paidCurrencyReward;      // Crystals (◆) awarded when claimed
        public int prestigeCurrencyReward;  // prestige currency awarded when claimed

        [Header("Platform")]
        public string platformAchievementId; // Apple Game Center / Google Play id
    }
}
