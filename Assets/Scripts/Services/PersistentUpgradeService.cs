using System;
using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Defines one permanent upgrade option purchasable with prestige currency.
    /// </summary>
    public class UpgradeDef
    {
        public readonly string              id;
        public readonly string              displayName;
        public readonly string              description;
        /// <summary>The name and description in the player's language (the fields hold the English).</summary>
        public string DisplayName => Loc.Data(displayName);
        public string Description => Loc.Data(description);
        public readonly UpgradeEffectType   effectType;
        public readonly float               effectPerLevel; // additive per level
        public readonly int                 maxLevel;
        public readonly int[]               levelCosts;     // prestige currency cost per level (index 0 = level 1)
        public readonly (string id, int minLevel)[] prereqs;
        /// <summary>For WorldCraftSpeed / WorldOutput: the world the bonus applies in (WorldSO id); null = every world.</summary>
        public readonly string              world;
        /// <summary>Shop tier (ShopTiers, 1-6): its rows show locked until the player first reaches that tier's
        /// milestone. 0 = hidden from the shop (its effect is not wired yet); levels already owned still apply.</summary>
        public readonly int                 tier;

        public UpgradeDef(string id, string displayName, string description,
            UpgradeEffectType effectType, float effectPerLevel, int maxLevel,
            int[] levelCosts, (string, int)[] prereqs = null, string world = null, int tier = 1)
        {
            this.world          = world;
            this.tier           = tier;
            this.id             = id;
            this.displayName    = displayName;
            this.description    = description;
            this.effectType     = effectType;
            this.effectPerLevel = effectPerLevel;
            this.maxLevel       = maxLevel;
            this.levelCosts     = levelCosts;
            this.prereqs        = prereqs ?? Array.Empty<(string, int)>();
        }
    }

    /// <summary>
    /// Manages permanent upgrades that persist between prestiges.
    /// Defines the upgrade catalogue, tracks purchased levels, and computes aggregate effects.
    /// </summary>
    public class PersistentUpgradeService : SingletonMonoBehaviour<PersistentUpgradeService>
    {
        protected override bool PersistAcrossScenes => false;

        public event Action OnUpgradePurchased;

        // ── Upgrade catalogue ─────────────────────────────────────────────────

        // loc:begin
        public static readonly UpgradeDef[] All = new UpgradeDef[]
        {
            // Shop tiers (#645, ShopTiers): 1 start; 2 the Oxygen wall; 3 Chemistry; 4 Iron; 5 Ecosystems;
            // 6 the first Ascension (kept for post-launch tracks); 0 hidden until its effect is wired (f4).

            // ── Hook track: Ignition Drive (#645) ────────────────────────────
            // The 5 s opening chain is the slowest stretch of every run. The first prestige earns ~103 ✦ (the r1
            // proposal assumed ~50), enough for all four levels (75 ✦): run 2 is half as long, 2.2 -> 1.1 active h.
            // Owner kept these prices (P6, 2026-12-02) for that "prestige pays off" moment; doubling or tripling them
            // moved the Silicon wall only 0.04-0.12 days (scripts/prestige_plan.py). Opening-chain recipes only
            // (game_data opening_chain), so the mid game keeps its pace.
            new UpgradeDef(
                "ignition_drive", "Ignition Drive",
                "The opening chain, quarks to Carbon, crafts and harvests 25% faster per level.",
                UpgradeEffectType.OpeningChainSpeed, 0.25f, 4,
                new[]{ 5, 10, 20, 40 }),

            // ── Tier 1: no prerequisites ──────────────────────────────────────
            new UpgradeDef(
                "entropy_headstart", "Entropy Headstart",
                "Start each run with +250 extra entropy per level.",
                UpgradeEffectType.StartingEntropyBonus, 250f, 5,
                new[]{ 5, 10, 20, 40, 80 }),

            new UpgradeDef(
                "memory_resonance", "Memory Resonance",
                "All research costs are 5% cheaper per level on every run.",
                UpgradeEffectType.GlobalResearchDiscount, 0.05f, 10,
                new[]{ 10, 20, 40, 80, 160, 230, 330, 480, 700, 1000 }),

            new UpgradeDef(
                "assembly_line", "Assembly Line",
                "All buildings craft 12.5% faster per level.",
                UpgradeEffectType.CraftSpeedMultiplier, 0.125f, 20,
                new[]{ 15, 30, 60, 120, 240, 310, 400, 520, 680, 880,
                       1100, 1400, 1800, 2300, 3000, 3900, 5100, 6600, 8600, 11000 }),

            new UpgradeDef(
                "expanded_vault", "Expanded Vault",
                "Every building holds 20% more in its output and input buffers per level (max +100%).",
                UpgradeEffectType.VaultCapacity, 0.20f, 5,
                new[]{ 25, 38, 56, 84, 126 }),

            new UpgradeDef(
                "field_cooldown", "Quick Hands",
                "Field tap cooldown is 5% shorter per level (max -50%).",
                UpgradeEffectType.FieldCooldownReduction, 0.05f, 10,
                new[]{ 20, 35, 55, 85, 130, 200, 305, 465, 705, 1070 }),

            // ── Tier 2: require 1 Tier-1 level ───────────────────────────────
            // 10 levels since the Item Timeline (2026-11-23): its walls (Sodium, Copper) expect the later ones.
            new UpgradeDef(
                "quantum_yield", "Quantum Yield",
                "All recipes produce +12.5% more output per level.",
                UpgradeEffectType.OutputQuantityMultiplier, 0.125f, 20,
                new[]{ 40, 80, 160, 320, 640, 960, 1500, 2200, 3300, 4900,
                       6100, 7600, 9500, 12000, 15000, 19000, 24000, 30000, 38000, 48000 },
                new[]{ ("assembly_line", 1) }, tier: 2),

            new UpgradeDef(
                "efficient_layouts", "Efficient Layouts",
                "Building placement costs 5% less per level (max −30%).",
                UpgradeEffectType.BuildingCostReduction, 0.05f, 6,
                new[]{ 35, 70, 140, 280, 560, 1120 },
                new[]{ ("memory_resonance", 1) }),

            new UpgradeDef(
                "salvage_protocols", "Salvage Protocols",
                "Removing a building refunds +10% more of the entropy spent on it per level (base 50%, max 100%).",
                UpgradeEffectType.DemolishRefund, 0.10f, 5,
                new[]{ 30, 60, 120, 240, 480 },
                new[]{ ("efficient_layouts", 1) }, tier: 2),

            new UpgradeDef(
                "surplus_resale", "Surplus Brokerage",
                "Items a building can't use are sold automatically for +10% more of the Demon price per level (base 50%, max 100%).",
                UpgradeEffectType.SurplusResale, 0.10f, 5,
                new[]{ 20, 40, 80, 160, 320 }, tier: 2),

            // ── Tier 3: require deeper investment ────────────────────────────
            new UpgradeDef(
                "turnkey_builder", "Turnkey Builder",
                "Your first harvester each run is free, +1 per level (any world's harvester).",
                UpgradeEffectType.BuildingStartPrePlaced, 1f, 3,
                new[]{ 150, 750, 3750 },
                new[]{ ("efficient_layouts", 2) }),

            // 15 levels since #641 (improvements reset on prestige, so their timers come back every run): levels
            // 11-15 take the cut from -50% to -75%, each x1.3 the last (ResearchService.MaxTimerCut).
            new UpgradeDef(
                "research_overdrive", "Research Overdrive",
                "Research timers complete 5% faster per level (max -75%).",
                UpgradeEffectType.ResearchSpeed, 0.05f, 15,
                new[]{ 30, 50, 85, 140, 230, 380, 625, 1030, 1700, 2800,
                       3600, 4700, 6100, 7900, 10000 },
                new[]{ ("memory_resonance", 2) }, tier: 2),

            // #491: N research a run skip their timer (still paid in entropy). Since #641 the player picks which:
            // a running research shows "Finish free" while the run has some left, so they go on the long timers.
            new UpgradeDef(
                "free_research", "Free Research",
                "Each level lets you finish one more running research at once, every run (you still pay its entropy).",
                UpgradeEffectType.FreeResearch, 1f, 10,
                new[]{ 25, 45, 75, 120, 190, 300, 470, 740, 1150, 1800 },
                new[]{ ("research_overdrive", 1) }, tier: 2),

            // #641: one research lab to start; each level runs one more research at the same time. Lab 2 lands
            // around the Silicon wall (~130 ✦ a run, docs r1 "Prestige by tier"), lab 3 near Iron, lab 4 late.
            new UpgradeDef(
                "parallel_labs", "Parallel Labs",
                "One more research lab per level: run one more research at the same time.",
                UpgradeEffectType.ResearchLabSlots, 1f, 3,
                new[]{ 300, 2000, 8000 },
                new[]{ ("research_overdrive", 2) }, tier: 2),

            new UpgradeDef(
                "entropy_echo", "Entropy Echo",
                "Earn +5% more prestige currency per run per level.",
                UpgradeEffectType.PrestigeGainMultiplier, 0.05f, 10,
                new[]{ 200, 600, 1800, 5400, 7000, 9100, 12000, 16000, 21000, 27000 },
                new[]{ ("entropy_headstart", 3), ("memory_resonance", 3) }, tier: 3),

            // ── World tracks (Item Timeline, 2026-11-23) ─────────────────────
            // Each world has its own track, bought at its walls: the research there costs more than one run
            // earns, so the player prestiges at the same spot and buys a level or two each time. A level costs
            // about half a run's prestige currency at its wall (docs/item-timeline.html, Prestige upgrades).
            new UpgradeDef(
                "fission_yield", "Fission Yield",
                "Physics buildings produce +15% more output per level.",
                UpgradeEffectType.WorldOutput, 0.15f, 15,
                new[]{ 95, 140, 190, 270, 370, 520, 680, 880, 1100, 1400,
                       1800, 2300, 3000, 3900, 5100 }, null, WorldGate.Physics, tier: 3),
            new UpgradeDef(
                "neutron_economy", "Neutron Economy",
                "Physics buildings craft 10% faster per level.",
                UpgradeEffectType.WorldCraftSpeed, 0.10f, 15,
                new[]{ 130, 180, 250, 340, 480, 620, 810, 1100, 1400, 1800,
                       2300, 3000, 3900, 5100, 6600 },
                new[]{ ("fission_yield", 1) }, WorldGate.Physics, tier: 3),
            new UpgradeDef(
                "spring_pressure", "Spring Pressure",
                "Chemistry Springs pour +20% more water per level, so more buildings run at full speed.",
                UpgradeEffectType.WorldStreamFlow, 0.20f, 12,
                new[]{ 89, 130, 180, 250, 340, 480, 620, 810, 1100, 1400,
                       1800, 2300 }, null, WorldGate.Chemistry, tier: 3),
            new UpgradeDef(
                "catalysis", "Catalysis",
                "Chemistry buildings react 15% faster per level.",
                UpgradeEffectType.WorldCraftSpeed, 0.15f, 15,
                new[]{ 120, 170, 230, 320, 450, 630, 870, 1300, 1700, 2200,
                       2900, 3800, 4900, 6400, 8300 },
                new[]{ ("spring_pressure", 1) }, WorldGate.Chemistry, tier: 3),
            new UpgradeDef(
                "growth_media", "Growth Media",
                "Biology buildings produce +15% more output per level.",
                UpgradeEffectType.WorldOutput, 0.15f, 15,
                new[]{ 180, 250, 350, 480, 680, 940, 1400, 1900, 2500, 3200,
                       4200, 5500, 7200, 9400, 12000 }, null, WorldGate.Biology, tier: 4),
            new UpgradeDef(
                "furnace_heat", "Furnace Heat",
                "Engineering buildings work 15% faster per level.",
                UpgradeEffectType.WorldCraftSpeed, 0.15f, 15,
                new[]{ 220, 310, 440, 610, 850, 1200, 1700, 2400, 3100, 4000,
                       5200, 6800, 8800, 11000, 14000 }, null, WorldGate.Engineering, tier: 5),
            new UpgradeDef(
                "precision", "Precision",
                "Engineering buildings produce +10% more output per level.",
                UpgradeEffectType.WorldOutput, 0.10f, 15,
                new[]{ 240, 330, 460, 650, 900, 1300, 1800, 2500, 3200, 4200,
                       5500, 7200, 9400, 12000, 16000 }, null, WorldGate.Engineering, tier: 5),
            // ── Idle collection ───────────────────────────────────────────────
            // A short 30 min base cap brings players back to collect; the first levels are cheap and have
            // no prerequisite so the first prestige (~50✦) buys the first four levels (2.5 h) straight away.
            // 23 levels take the cap from 30 min to the 12 h absolute max.
            new UpgradeDef(
                "idle_time_cap", "Dormant Resonance",
                "Idle harvesters keep running for +30 min longer per level (base 30 min, max 12 h).",
                UpgradeEffectType.IdleTimeCap, 1800f, 23,
                new[]{ 5, 10, 15, 20, 25, 30, 40, 50, 60, 75,
                       90, 110, 130, 155, 185, 220, 260, 305, 360, 425,
                       500, 590, 700 }),

            new UpgradeDef(
                "idle_collection_rate", "Idle Efficiency",
                "Idle harvesters collect +5% more output per level (base 20%, max 100%).",
                UpgradeEffectType.IdleCollectionRate, 0.05f, 10,
                new[]{ 80, 120, 180, 270, 405, 608, 912, 1368, 2052, 3078 },
                new[]{ ("idle_time_cap", 1) }),
        };
        // loc:end

        // ── State ─────────────────────────────────────────────────────────────

        private readonly Dictionary<string, int> _levels = new();

        // ── Public API ────────────────────────────────────────────────────────

        public int GetLevel(string id) => _levels.TryGetValue(id, out int lvl) ? lvl : 0;

        /// <summary>
        /// Returns the sum of effectPerLevel × purchasedLevels across all upgrades of the given type.
        /// </summary>
        public float GetEffect(UpgradeEffectType type)
        {
            float total = 0f;
            foreach (var def in All)
                if (def.effectType == type)
                    total += def.effectPerLevel * GetLevel(def.id);
            return total;
        }

        /// <summary>
        /// Sum of the world-only upgrades of <paramref name="type"/> (WorldCraftSpeed / WorldOutput) that apply in
        /// <paramref name="worldId"/> (null = Physics). An upgrade with no world applies everywhere.
        /// </summary>
        public float GetWorldEffect(UpgradeEffectType type, string worldId)
        {
            worldId = string.IsNullOrEmpty(worldId) ? WorldGate.Physics : worldId;
            float total = 0f;
            foreach (var def in All)
                if (def.effectType == type && (def.world == null || def.world == worldId))
                    total += def.effectPerLevel * GetLevel(def.id);
            return total;
        }

        /// <summary>True if all prerequisites for <paramref name="def"/> are satisfied.</summary>
        public bool PrereqsMet(UpgradeDef def)
        {
            foreach (var (reqId, minLevel) in def.prereqs)
                if (GetLevel(reqId) < minLevel) return false;
            return true;
        }

        /// <summary>Cost of the next level, or -1 if already maxed.</summary>
        public int NextLevelCost(UpgradeDef def)
        {
            int lvl = GetLevel(def.id);
            if (lvl >= def.maxLevel) return -1;
            return def.levelCosts[lvl]; // index 0 = level 1
        }

        /// <summary>
        /// Records one level purchase. Does NOT deduct currency — the caller is responsible.
        /// Fires <see cref="OnUpgradePurchased"/>.
        /// </summary>
        public bool AddLevel(string id)
        {
            var def = FindDef(id);
            if (def == null) return false;
            int cur = GetLevel(id);
            if (cur >= def.maxLevel) return false;
            _levels[id] = cur + 1;
            if (def.effectType == UpgradeEffectType.WorldCraftSpeed || def.effectType == UpgradeEffectType.WorldOutput
                || def.effectType == UpgradeEffectType.WorldStreamFlow)
                WorldRules.RefreshWorldBonus();
            if (def.effectType == UpgradeEffectType.OpeningChainSpeed)
                RecipeSpeedTable.Refresh();
            OnUpgradePurchased?.Invoke();
            return true;
        }

        // ── Save / load ───────────────────────────────────────────────────────

        /// <summary>
        /// Populates level data from the save list (format: "id:level").
        /// </summary>
        public void LoadFromSave(List<string> permanentUpgrades)
        {
            _levels.Clear();
            if (permanentUpgrades == null) return;
            foreach (var entry in permanentUpgrades)
            {
                int colon = entry.LastIndexOf(':');
                if (colon < 1) continue;
                string upId  = entry.Substring(0, colon);
                string lvlStr = entry.Substring(colon + 1);
                if (int.TryParse(lvlStr, out int lvl) && lvl > 0)
                    _levels[upId] = lvl;
            }
        }

        /// <summary>
        /// Serialises purchased levels back into the save list.
        /// </summary>
        public void FlushToSave(List<string> permanentUpgrades)
        {
            permanentUpgrades.Clear();
            foreach (var kv in _levels)
                if (kv.Value > 0)
                    permanentUpgrades.Add($"{kv.Key}:{kv.Value}");
        }

        /// <summary>
        /// Computes aggregate multiplier fields and writes them into the save.
        /// Called after any purchase so ECSLoadBridge can apply them on the next load.
        /// </summary>
        public void FlushEffectsToSave(SaveData save)
        {
            save.prestigeSpeedMultiplier  = 1f + GetEffect(UpgradeEffectType.CraftSpeedMultiplier);
            save.prestigeOutputMultiplier = 1f + GetEffect(UpgradeEffectType.OutputQuantityMultiplier);
            save.prestigeCostReduction    = GetEffect(UpgradeEffectType.BuildingCostReduction);
        }

        // ── Helpers ──────────────────────────────────────────────────────────

        public static UpgradeDef FindDef(string id)
        {
            foreach (var def in All)
                if (def.id == id) return def;
            return null;
        }
    }
}
