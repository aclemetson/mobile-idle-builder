using System;
using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Writes a pack's numbers onto the loaded ScriptableObjects. Like <see cref="GameDataOverrides"/>, every field
    /// has an explicit setter (no reflection, so IL2CPP keeps them), and the list is the same one the pack builder
    /// uses: live-ops/pack_fields.json. Remembers the built-in values, so a pack can be taken off again.
    ///
    /// Holds references to every asset it changes: a scene load unloads assets nothing refers to, and they would
    /// come back with the built-in numbers.
    /// </summary>
    public class GameDataPackValues
    {
        /// <summary>One changeable number on a loaded asset.</summary>
        public class Slot
        {
            public Func<double>   Get;
            public Action<double> Set;
            /// <summary>The highest whole number the field holds; 0 = the field takes fractions.</summary>
            public double MaxWhole;
        }

        public readonly GameDataIndexSO Index;
        public readonly ResearchSO[]    Research;
        readonly MegastructureSO _megastructure;
        readonly Dictionary<string, ItemSO>     _items     = new();
        readonly Dictionary<string, ResearchSO> _research  = new();
        readonly Dictionary<string, RecipeSO>   _recipes   = new();
        readonly Dictionary<string, BuildingSO> _buildings = new();
        readonly Dictionary<string, FieldSO>    _fields    = new();
        readonly Dictionary<string, SiteSO>     _sites     = new();
        readonly Dictionary<string, WorldSO>    _worlds    = new();

        readonly Dictionary<string, (Slot slot, double value)> _builtIn = new();

        public GameDataPackValues(GameDataIndexSO index)
        {
            Index          = index;
            Research       = Resources.Load<ResearchDatabaseSO>("ResearchDatabase")?.allResearch ?? Array.Empty<ResearchSO>();
            _megastructure = Resources.Load<MegastructureSO>("Megastructure");
            Fill(_items,     Resources.LoadAll<ItemSO>("Items"), x => x.id);
            Fill(_research,  Research, x => x.id);
            Fill(_recipes,   Resources.Load<RecipeDatabaseSO>("RecipeDatabase")?.allRecipes, x => x.id);
            Fill(_buildings, Resources.Load<BuildingDatabaseSO>("BuildingDatabase")?.allBuildings, x => x.id);
            Fill(_fields,    index.fields, x => x.id);
            Fill(_sites,     Resources.Load<SiteDatabaseSO>("SiteDatabase")?.allSites, x => x.id);
            Fill(_worlds,    Resources.Load<WorldDatabaseSO>("WorldDatabase")?.allWorlds, x => x.id);
        }

        static void Fill<T>(Dictionary<string, T> map, T[] assets, Func<T, string> id) where T : UnityEngine.Object
        {
            if (assets == null) return;
            foreach (var a in assets)
                if (a != null && !string.IsNullOrEmpty(id(a))) map[id(a)] = a;
        }

        // ── Apply ────────────────────────────────────────────────────────────

        /// <summary>
        /// Why this pack can't be used, or null when every change fits. Checked against the built-in numbers, whatever
        /// is applied now. One bad change refuses the whole pack: half a rebalance is worse than none.
        /// </summary>
        public string Problem(GameDataPack pack)
        {
            if (pack == null) return "not a pack";
            if (pack.@base != Index.dataHash) return $"made for data {pack.@base}, this build has {Index.dataHash}";
            foreach (var c in pack.changes)
            {
                if (c == null) return "empty change";
                string at = $"{c.s}.{c.id}.{c.p}";
                var slot = Resolve(c.s, c.id, c.p);
                if (slot == null) return $"{at}: no such number in this build";
                double old = _builtIn.TryGetValue(c.Key, out var b) ? b.value : slot.Get();
                if (double.IsNaN(c.v) || double.IsInfinity(c.v) || c.v < 0 || c.v > float.MaxValue) return $"{at}: bad value {c.v}";
                if ((old == 0) != (c.v == 0)) return $"{at}: {old} -> {c.v} moves between 0 and non-zero";
                if (slot.MaxWhole > 0 && (c.v != Math.Floor(c.v) || c.v > slot.MaxWhole)) return $"{at}: {c.v} must be a whole number";
            }
            return null;
        }

        /// <summary>Puts the built-in numbers back, then writes the pack's. The caller has checked <see cref="Problem"/>.</summary>
        public void Apply(GameDataPack pack)
        {
            Restore();
            foreach (var c in pack.changes)
            {
                var slot = Resolve(c.s, c.id, c.p);
                if (slot == null) continue;
                if (!_builtIn.ContainsKey(c.Key)) _builtIn[c.Key] = (slot, slot.Get());
                slot.Set(c.v);
            }
        }

        /// <summary>Puts back the numbers the build shipped with.</summary>
        public void Restore()
        {
            foreach (var b in _builtIn.Values) b.slot.Set(b.value);
            _builtIn.Clear();
        }

        // ── Fields (live-ops/pack_fields.json) ───────────────────────────────

        /// <summary>The number at a pack path, or null when this build has none there.</summary>
        public Slot Resolve(string section, string id, string path)
        {
            if (string.IsNullOrEmpty(section) || string.IsNullOrEmpty(path)) return null;
            id ??= "";
            switch (section)
            {
                case "game_config":   return Index.config != null ? Config(Index.config, path) : null;
                case "megastructure": return _megastructure != null ? Megastructure(_megastructure, path) : null;
                case "items":         return _items.TryGetValue(id, out var item)         ? Item(item, path)              : null;
                case "research":      return _research.TryGetValue(id, out var research)  ? ResearchField(research, path) : null;
                case "recipes":       return _recipes.TryGetValue(id, out var recipe)     ? Recipe(recipe, path)          : null;
                case "buildings":     return _buildings.TryGetValue(id, out var building) ? Building(building, path)      : null;
                case "fields":        return _fields.TryGetValue(id, out var field)       ? Field(field, path)            : null;
                case "sites":
                    return path == "unlock_cost" && _sites.TryGetValue(id, out var site)
                        ? Long(() => site.unlockCost, v => site.unlockCost = v) : null;
                case "worlds":
                    return path == "unlock_cost" && _worlds.TryGetValue(id, out var world)
                        ? Long(() => world.unlockCost, v => world.unlockCost = v) : null;
                default: return null;
            }
        }

        static Slot Float(Func<float> get, Action<float> set) => new Slot { Get = () => get(), Set = v => set((float)v) };
        static Slot Int(Func<int> get, Action<int> set) =>
            new Slot { Get = () => get(), Set = v => set((int)Math.Round(v)), MaxWhole = int.MaxValue };
        // Above 2^53 a JSON number no longer holds every whole number exactly.
        static Slot Long(Func<long> get, Action<long> set) =>
            new Slot { Get = () => get(), Set = v => set((long)Math.Round(v)), MaxWhole = 9007199254740992d };

        /// <summary>Splits "upgrade_levels[3].output_rate" into the list, the key and the rest. False for a plain field.</summary>
        static bool Split(string path, out string list, out string key, out string rest)
        {
            list = key = rest = null;
            int open = path.IndexOf('['), close = path.IndexOf(']');
            if (open <= 0 || close < open || close + 2 >= path.Length || path[close + 1] != '.') return false;
            list = path.Substring(0, open);
            key  = path.Substring(open + 1, close - open - 1);
            rest = path.Substring(close + 2);
            return true;
        }

        static Slot Config(GameConfigSO c, string path) => path switch
        {
            "base_craft_time_multiplier"           => Float(() => c.baseCraftTimeMultiplier, v => c.baseCraftTimeMultiplier = v),
            "manual_craft_time_base"               => Float(() => c.manualCraftTimeBase, v => c.manualCraftTimeBase = v),
            "atomic_assembler_ev_per_mass_unit"    => Float(() => c.atomicAssemblerEVPerMassUnit, v => c.atomicAssemblerEVPerMassUnit = v),
            "isotopic_manipulator_ev_per_neutron"  => Float(() => c.isotopicManipulatorEVPerNeutron, v => c.isotopicManipulatorEVPerNeutron = v),
            "net_worth_to_prestige_currency_rate"  => Float(() => c.netWorthToPrestigeCurrencyRate, v => c.netWorthToPrestigeCurrencyRate = v),
            "prestige_wall_multiplier"             => Float(() => c.prestigeWallMultiplier, v => c.prestigeWallMultiplier = v),
            "prestige_base_value"                  => Float(() => c.prestigeBaseValue, v => c.prestigeBaseValue = v),
            "prestige_currency_scale"              => Float(() => c.prestigeCurrencyScale, v => c.prestigeCurrencyScale = v),
            "alpha_particle_ev_value"              => Float(() => c.alphaParticleEVValue, v => c.alphaParticleEVValue = v),
            "beta_particle_ev_value"               => Float(() => c.betaParticleEVValue, v => c.betaParticleEVValue = v),
            "starting_entropy"                     => Long(() => c.startingEntropy, v => c.startingEntropy = v),
            "building_purchase_multiplier_t1"      => Float(() => c.buildingPurchaseMultiplierT1, v => c.buildingPurchaseMultiplierT1 = v),
            "building_purchase_multiplier_t2"      => Float(() => c.buildingPurchaseMultiplierT2, v => c.buildingPurchaseMultiplierT2 = v),
            "building_purchase_multiplier_t3_plus" => Float(() => c.buildingPurchaseMultiplierT3Plus, v => c.buildingPurchaseMultiplierT3Plus = v),
            _ => null,
        };

        static Slot Item(ItemSO it, string path) => path switch
        {
            "base_sell_value"         => Float(() => it.baseSellValue, v => it.baseSellValue = v),
            "isotope_sell_multiplier" => Float(() => it.isotopeSellMultiplier, v => it.isotopeSellMultiplier = v),
            _ => null,
        };

        static Slot ResearchField(ResearchSO r, string path)
        {
            if (Split(path, out var list, out var key, out var rest))
            {
                if (list == "deliveries" && rest == "quantity") return Ingredient(r.deliveries, key);
                if (list == "world_deliveries" && rest == "quantity") return Ingredient(r.worldDeliveries, key);
                if (list == "effects" && rest == "value" && r.effects != null
                    && Enum.TryParse<ResearchEffectType>(key, true, out var type))
                {
                    var effects = r.effects;
                    int i = Array.FindIndex(effects, e => e.type == type);
                    if (i >= 0) return Float(() => effects[i].value, v => effects[i].value = v);
                }
                return null;
            }
            return path switch
            {
                "cost_base_currency"     => Long(() => r.costBaseCurrency, v => r.costBaseCurrency = v),
                "cost_prestige_currency" => Int(() => r.costPrestigeCurrency, v => r.costPrestigeCurrency = v),
                "duration_seconds"       => Int(() => r.durationSeconds, v => r.durationSeconds = v),
                _ => null,
            };
        }

        static Slot Ingredient(RecipeIngredient[] list, string itemId)
        {
            int i = list == null ? -1 : Array.FindIndex(list, x => x.item != null && x.item.id == itemId);
            return i < 0 ? null : Int(() => list[i].quantity, v => list[i].quantity = v);
        }

        static Slot Recipe(RecipeSO r, string path)
        {
            if (Split(path, out var list, out var key, out var rest))
                return rest != "quantity" ? null
                     : list == "inputs" ? Ingredient(r.inputs, key)
                     : list == "byproducts" ? Ingredient(r.byproducts, key) : null;
            return path switch
            {
                "base_craft_time"     => Float(() => r.baseCraftTime, v => r.baseCraftTime = v),
                "manual_craft_time"   => Float(() => r.manualCraftTime, v => r.manualCraftTime = v),
                "output_quantity"     => Int(() => r.outputQuantity, v => r.outputQuantity = v),
                "heat"                => Float(() => r.heat, v => r.heat = v),
                "loop_entropy"        => Float(() => r.loopEntropy, v => r.loopEntropy = v),
                "fixed_power_cost_ev" => Float(() => r.fixedPowerCostEV, v => r.fixedPowerCostEV = v),
                "atp_per_minute"      => Float(() => r.atpPerMinute, v => r.atpPerMinute = v),
                "collector_seconds"   => Float(() => r.collectorSeconds, v => r.collectorSeconds = v),
                "evolve_generations"  => Int(() => r.evolveGenerations, v => r.evolveGenerations = v),
                _ => null,
            };
        }

        static Slot Building(BuildingSO b, string path)
        {
            if (Split(path, out var list, out var key, out var rest))
            {
                if (!int.TryParse(key, out int level)) return null;
                switch (list)
                {
                    case "upgrade_levels":
                    {
                        var a = b.upgradeLevels;
                        int i = a == null ? -1 : Array.FindIndex(a, x => x.level == level);
                        return i < 0 ? null : rest switch
                        {
                            "cost_base_currency"     => Long(() => a[i].costBaseCurrency, v => a[i].costBaseCurrency = v),
                            "cost_prestige_currency" => Int(() => a[i].costPrestigeCurrency, v => a[i].costPrestigeCurrency = v),
                            "output_rate"            => Float(() => a[i].outputRate, v => a[i].outputRate = v),
                            "output_ev"              => Float(() => a[i].outputEV, v => a[i].outputEV = v),
                            "power_cost_ev"          => Float(() => a[i].powerCostEV, v => a[i].powerCostEV = v),
                            _ => null,
                        };
                    }
                    case "input_upgrade_levels":
                    {
                        var a = b.inputUpgradeLevels;
                        int i = a == null ? -1 : Array.FindIndex(a, x => x.level == level);
                        return i < 0 ? null : rest switch
                        {
                            "cost_base_currency"     => Long(() => a[i].costBaseCurrency, v => a[i].costBaseCurrency = v),
                            "cost_prestige_currency" => Int(() => a[i].costPrestigeCurrency, v => a[i].costPrestigeCurrency = v),
                            "max_input_items"        => Int(() => a[i].maxInputItems, v => a[i].maxInputItems = v),
                            _ => null,
                        };
                    }
                    case "storage_upgrade_levels":
                    {
                        var a = b.storageUpgradeLevels;
                        int i = a == null ? -1 : Array.FindIndex(a, x => x.level == level);
                        return i < 0 ? null : rest switch
                        {
                            "cost_base_currency"     => Long(() => a[i].costBaseCurrency, v => a[i].costBaseCurrency = v),
                            "cost_prestige_currency" => Int(() => a[i].costPrestigeCurrency, v => a[i].costPrestigeCurrency = v),
                            "max_output_items"       => Int(() => a[i].maxOutputItems, v => a[i].maxOutputItems = v),
                            _ => null,
                        };
                    }
                    case "stack_efficiency_levels":
                    {
                        var a = b.stackEfficiencyLevels;
                        int i = a == null ? -1 : Array.FindIndex(a, x => x.level == level);
                        return i < 0 || rest != "cost_base_currency" ? null
                             : Long(() => a[i].costBaseCurrency, v => a[i].costBaseCurrency = v);
                    }
                    default: return null;
                }
            }
            return path switch
            {
                "entropy_cost"                  => Int(() => b.entropyCost, v => b.entropyCost = v),
                "base_output_rate"              => Float(() => b.baseOutputRate, v => b.baseOutputRate = v),
                "base_output_ev"                => Float(() => b.baseOutputEV, v => b.baseOutputEV = v),
                "base_power_cost_ev"            => Float(() => b.basePowerCostEV, v => b.basePowerCostEV = v),
                "base_max_input_items_per_slot" => Int(() => b.baseMaxInputItemsPerSlot, v => b.baseMaxInputItemsPerSlot = v),
                "base_max_output_items"         => Int(() => b.baseMaxOutputItems, v => b.baseMaxOutputItems = v),
                "decay_collection_rate"         => Float(() => b.decayCollectionRate, v => b.decayCollectionRate = v),
                "atp_per_craft"                 => Int(() => b.atpPerCraft, v => b.atpPerCraft = v),
                "flow_draw"                     => Float(() => b.flowDraw, v => b.flowDraw = v),
                "stream_flow"                   => Float(() => b.streamFlow, v => b.streamFlow = v),
                _ => null,
            };
        }

        static Slot Field(FieldSO f, string path)
        {
            if (Split(path, out var list, out var key, out var rest))
            {
                var drop = list == "drops" && rest == "weight" ? f.drops?.Find(d => d?.item != null && d.item.id == key) : null;
                return drop == null ? null : Float(() => drop.weight, v => drop.weight = v);
            }
            return path switch
            {
                "purchase_cost_base"       => Long(() => f.purchaseCostBase, v => f.purchaseCostBase = v),
                "purchase_cost_multiplier" => Float(() => f.purchaseCostMultiplier, v => f.purchaseCostMultiplier = v),
                "tap_cooldown_seconds"     => Float(() => f.tapCooldownSeconds, v => f.tapCooldownSeconds = v),
                _ => null,
            };
        }

        static Slot Megastructure(MegastructureSO m, string path)
        {
            if (!Split(path, out var list, out var key, out var rest) || list != "stages") return null;
            var stage = m.stages == null ? null : Array.Find(m.stages, x => x != null && x.id == key);
            if (stage == null) return null;
            if (rest == "reward_value") return Float(() => stage.rewardValue, v => stage.rewardValue = v);
            if (!Split(rest, out var inner, out var itemId, out var leaf) || inner != "costs" || leaf != "quantity") return null;
            int i = Array.FindIndex(stage.costItems, x => x != null && x.id == itemId);
            return i < 0 ? null : Int(() => stage.costQuantities[i], v => stage.costQuantities[i] = v);
        }
    }
}
