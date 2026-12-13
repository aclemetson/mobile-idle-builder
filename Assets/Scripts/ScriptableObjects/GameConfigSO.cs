using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>One crew role as data (game_data.json crew_roles): salary per minute at level 1, and whether it can be hired.</summary>
    [System.Serializable]
    public struct CrewRoleDef
    {
        public string id;
        public float  salary;
        public bool   hireable;
    }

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
        [Tooltip("A base ore vein tap sells one ore at this share of its money_value (C2d).")]
        public float crewVeinPrice = 0.8f;
        [Tooltip("Seconds between taps of one base vein in the crew world (C2d). 30 s x 3 veins = 6 taps a minute, the sandbox rate; cash for a crunch, not an income.")]
        public float crewVeinCooldown = 30f;

        [Header("Crew payroll (C2c)")]
        [Tooltip("Seconds of factory time between paydays.")]
        public float crewPaydaySeconds = 60f;
        [Tooltip("Each promotion level multiplies the salary by this.")]
        public float crewSalaryGrowth = 1.25f;
        [Tooltip("A promotion costs this many paydays of the new salary.")]
        public float crewPromoPaydays = 10f;
        [Tooltip("Work a promotion level adds (1 = +100%): a level-L worker gives 1 + effect x (L - 1) units.")]
        public float crewPromoEffect = 1f;
        public int   crewMaxLevel = 5;
        [Tooltip("Job slots on each crew building.")]
        public int   crewSlotsPerBuilding = 2;
        [Tooltip("Free beds every run has.")]
        public int   crewBaseBeds = 10;
        [Tooltip("Beds each crew quarters adds.")]
        public int   crewBedsPerQuarters = 20;
        [Tooltip("The most beds there can be: the crew limit.")]
        public int   crewCap = 100;
        [Tooltip("Tiles per second a site worker walks on the map (C4a). Promotion does not change it.")]
        public float crewWalkSpeed = 0.4f;
        [Tooltip("Tiles per second a transporter walks hauling (C4b).")]
        public float crewHaulSpeed = 0.2f;
        [Tooltip("Walk speed a promoted transporter gains per level above 1, as a share of crew_haul_speed (0.25: L2 1.25x, L3 1.5x) (C10a).")]
        public float crewWalkBonusPerLevel = 0.25f;
        public float crewWorkRate = 2f;   // C10b: crafting/harvest speed per crew work unit (the crew sim's workRate)
        [Tooltip("Items a level-1 transporter carries per trip; level L carries round(this x L) (C4b).")]
        public int crewCartCapacity = 8;
        [Tooltip("Stock the job board keeps at a crew consumer per input (at least twice the recipe quantity); the rest of a building's output is sold (C4b).")]
        public int crewBufferUnits = 5;

        [Header("Crew trucks (C5a)")]
        [Tooltip("Seconds a truck is away before it comes back with a new order.")]
        public float crewTruckTurnaround = 60f;
        [Tooltip("Items in one truck order.")]
        public int crewOrderSize = 20;
        [Tooltip("A truck orders products within this many chain steps of the newest unlocked one.")]
        public int crewOrderSpan = 2;
        [Tooltip("Items per second a level-1 loader loads.")]
        public float crewLoadRate = 0.5f;
        [Tooltip("An order pays qty x money_value x (1 + this x chain depth).")]
        public float crewOrderPremium = 0.1f;
        [Tooltip("Truck bays = min(4, 1 + loaders / this).")]
        public int crewLoadersPerBay = 2;
        [Tooltip("Items a storage pile holds, in any mix.")]
        public int crewPileCapacity = 100;

        [Header("Crew research goods (C5b)")]
        [Tooltip("A crew research's goods are worth this share of its money cost (at the item's base value, no depth bonus).")]
        public float crewGoodsShare = 0.1f;
        [Tooltip("Lab mode Auto hauls a research's goods once money >= this x its money cost + 2 paydays.")]
        public float crewGoodsStartAt = 0.2f;

        [Header("Crew power (C6a)")]
        [Tooltip("eV a level-1 operator makes at a coal power plant that holds coal.")]
        public float crewEvPerOperator = 200f;
        [Tooltip("eV a working crew building of power class 1 draws.")]
        public float crewDrawEv = 100f;
        [Tooltip("Power class 2 (the electrolysis cell).")]
        public float crewDrawEvElectro = 300f;
        [Tooltip("Power class 3 (the antimatter cell recipe).")]
        public float crewDrawEvAntimatter = 500f;
        [Tooltip("A harvester's draw while it mines (owner 2026-12-10: every building pulls a little).")]
        public float crewDrawEvHarvester = 25f;
        [Tooltip("The truck dock's draw while a truck is parked and loaders are posted.")]
        public float crewDrawEvDock = 50f;
        [Tooltip("The research lab's draw while a crew research runs.")]
        public float crewDrawEvLab = 50f;
        [Tooltip("Crew quarters' draw, always (lights).")]
        public float crewDrawEvQuarters = 10f;
        [Tooltip("An upgraded building draws 1 + this x (its upgrade's output rate - 1).")]
        public float crewDrawLevelShare = 0.5f;
        [Tooltip("A harvester or the dock with no power works by hand at this speed.")]
        public float crewHandRatio = 0.5f;
        [Tooltip("Coal burned per 100 eV used, per minute.")]
        public float crewCoalUse = 0.3f;
        [Tooltip("Operator slots of a coal power plant.")]
        public int crewPlantSlots = 3;
        [Tooltip("Money for a coal power plant past the free first one.")]
        public int crewPlantCost = 5000;
        [Tooltip("Builder-seconds a new crew building takes to put up (C6b); builders at its entrance remove dt x level multiplier each.")]
        public float crewBuildWork = 30f;
        [Tooltip("Condition points (of 100) a built crew building loses an hour (C6c); research Preventive Maintenance cuts it.")]
        public float crewWearRate = 15f;
        [Tooltip("Condition points a level-1 builder on Maintain repairs a minute at the building's entrance (C6c), times its level multiplier.")]
        public float crewMaintainRate = 2f;
        [Tooltip("Seconds of heat a hot load picked up at a furnace starts with (C7); it counts down while carried.")]
        public float crewHeatSeconds = 120f;
        [Tooltip("Seconds between Ecosystem supply trucks (C11c): the Dyson Node's Ecosystem comes from Biology's stock.")]
        public float crewSupplyTrip = 300f;
        [Tooltip("Ecosystems one supply truck brings at most (C11c); it takes what Biology has in stock.")]
        public int crewSupplyBatch = 10;
        [Tooltip("Price of one supplied Ecosystem as a multiple of its money value, charged on arrival (C11c).")]
        public float crewSupplyPrice = 1f;
        [Tooltip("Builder-seconds a Dyson Sphere stage takes to put up once every part is at the megastructure site (C11d).")]
        public float crewStageBuildWork = 1800f;
        [Tooltip("Output stock a building making a sphere part stops at, plus the parts still needed (C11d).")]
        public int crewOutCap = 20;
        [Tooltip("The roles: salary per minute at level 1, and whether they can be hired yet (game_data crew_roles).")]
        public CrewRoleDef[] crewRoles = System.Array.Empty<CrewRoleDef>();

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
