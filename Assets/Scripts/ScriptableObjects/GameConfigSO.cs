using UnityEngine;

namespace MobileIdleBuilder
{
    [CreateAssetMenu(fileName = "game_config", menuName = "MobileIdleBuilder/Config/GameConfig")]
    public class GameConfigSO : ScriptableObject
    {
        [Header("Craft Time")]
        public float baseCraftTimeMultiplier = 1.0f;
        public float manualCraftTimeBase = 1.0f;

        [Header("Power Economy")]
        public float atomicAssemblerEVPerMassUnit = 5f;
        public float isotopicManipulatorEVPerNeutron = 8f;

        [Header("Prestige")]
        public float netWorthToPrestigeCurrencyRate = 1.0f;
        public float prestigeBaseValue = 5000f;
        public float prestigeWallMultiplier = 10.0f;
        [Tooltip("Multiplier in: PC = floor(log10(netWorth / prestigeBaseValue) × scale)")]
        public float prestigeCurrencyScale = 50f;

        [Header("Environment")]
        public BuildEnvironment environment;
        public string apiBaseUrl;

        [Header("Decay Particles")]
        public float alphaParticleEVValue = 20f;
        public float betaParticleEVValue = 10f;

        [Header("Starting State")]
        public long startingEntropy;

        [Header("Idle Collection")]
        [Tooltip("Base maximum idle time in seconds before idle collection stops (30 minutes; Dormant Resonance adds 30 min per level).")]
        public float idleBaseMaxSeconds = 1800f;
        [Tooltip("Hard cap on idle time regardless of upgrades (12 hours).")]
        public float idleAbsoluteMaxSeconds = 43200f;
        [Tooltip("Fraction of active-play output collected while idle before upgrades (0..1).")]
        public float idleBaseCollectionRate = 0.20f;

        [Header("Conveyors")]
        [Tooltip("Items one belt tile holds (1-4). Belt throughput = belt speed (tiles/s) x this.")]
        [Range(1, 4)] public int beltItemsPerTile = 2;

        [Header("Crew world money (C2b)")]
        [Tooltip("Entropy per $: money_value = base value / this x (1 + depthBonus)^depth; research money cost = entropy cost / this.")]
        public float crewMoneyScale = 100000f;
        [Tooltip("Item worth gained per crew chain step.")]
        public float crewDepthBonus = 0.3f;
        [Tooltip("$ given once per run the first time the crew world is live.")]
        public int crewSeedGrant = 2000;
        [Tooltip("Net worth (entropy) per $ of lifetime money.")]
        public float crewPrestigeConv = 3000f;

        [Header("Building Purchase Scaling")]
        [Tooltip("Each additional placement of the same Tier 1 building costs base × multiplier^(n-1)")]
        public float buildingPurchaseMultiplierT1 = 1.5f;
        [Tooltip("Each additional placement of the same Tier 2 building costs base × multiplier^(n-1)")]
        public float buildingPurchaseMultiplierT2 = 1.4f;
        [Tooltip("Each additional placement of the same Tier 3+ building costs base × multiplier^(n-1)")]
        public float buildingPurchaseMultiplierT3Plus = 1.3f;

        [Header("Player Names")]
        [Tooltip("Regexes a public player name may not match (PlayerNameRules). Checked against the lower-cased name and its normalised form (leetspeak mapped, separators dropped, repeated letters collapsed), so write letters with + (e.g. b+a+d).")]
        public string[] nameFilterPatterns = System.Array.Empty<string>();

        [Header("PvE Tournaments")]
        [Tooltip("game_config.pve: league ladder, bracket sizes, promote/demote and reward bands. The PvE Cloud Code module embeds game_data.json, so redeploy it after changing these.")]
        public PveConfig pve = new PveConfig();
    }
}
