using System;
using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder.Editor
{
    // ─────────────────────────────────────────────────────────────────────────
    // Shared JSON model classes for game_data.json.
    // Used by both GameDataImporter and GameDataEditorWindow.
    // All classes are [Serializable] so JsonUtility can round-trip them.
    // ─────────────────────────────────────────────────────────────────────────

    [Serializable]
    internal class CrewRoleJson
    {
        public string id       = "";
        public float  salary   = 0f;
        public bool   hireable = false;
    }

    [Serializable]
    internal class GameDataJson
    {
        public GameConfigJson            game_config     = new();
        public List<TierJson>            tiers           = new();
        public List<ResearchBlockJson>   research_blocks = new();
        public List<ResearchJson>        research        = new();
        public List<ItemJson>            items           = new();
        public List<RecipeJson>          recipes         = new();
        public List<BuildingJson>        buildings       = new();
        public List<FieldJson>           fields          = new();
        public List<SiteJson>            sites           = new();
        public List<WorldJson>           worlds          = new();
        public List<DialogueJson>        dialogues       = new();
        public List<DailyRewardJson>     daily_rewards   = new();
        public List<TutorialStepJson>    tutorial_steps  = new();
        public List<WorldTutorialJson>   world_tutorials = new();   // tutorials for worlds other than Physics
        public MegastructureJson         megastructure   = new();
        public WorldTasksJson            world_tasks     = new();
        public List<WorldTasksJson>      more_world_tasks = new();  // the other worlds' delivery tasks (2026-11-23)
        public List<CycleJson>           cycles          = new();   // closed reaction cycles (feature-chem-cycles.md)
        public List<CrewRoleJson>        crew_roles      = new();   // crew roles: salary and whether hireable (C2c)

        /// <summary>Ensures no list field is null after deserialization.</summary>
        public void Initialize()
        {
            game_config     ??= new GameConfigJson();
            tiers           ??= new List<TierJson>();
            research        ??= new List<ResearchJson>();
            items           ??= new List<ItemJson>();
            recipes         ??= new List<RecipeJson>();
            buildings       ??= new List<BuildingJson>();
            fields          ??= new List<FieldJson>();
            sites           ??= new List<SiteJson>();
            worlds          ??= new List<WorldJson>();
            dialogues       ??= new List<DialogueJson>();
            daily_rewards   ??= new List<DailyRewardJson>();
            tutorial_steps  ??= new List<TutorialStepJson>();
            world_tutorials ??= new List<WorldTutorialJson>();
            megastructure   ??= new MegastructureJson();
            megastructure.Initialize();
            world_tasks     ??= new WorldTasksJson();
            world_tasks.Initialize();
            more_world_tasks ??= new List<WorldTasksJson>();
            cycles          ??= new List<CycleJson>();
            foreach (var t in more_world_tasks) t?.Initialize();

            foreach (var r in research)       r?.Initialize();
            foreach (var rec in recipes)      rec?.Initialize();
            foreach (var b in buildings)      b?.Initialize();
            foreach (var f in fields)         f?.Initialize();
            foreach (var s in sites)          s?.Initialize();
            foreach (var w in worlds)         w?.Initialize();
            foreach (var d in dialogues)      d?.Initialize();
            foreach (var s in tutorial_steps) s?.Initialize();
            foreach (var wt in world_tutorials)
            {
                if (wt == null) continue;
                wt.steps ??= new List<TutorialStepJson>();
                foreach (var s in wt.steps) s?.Initialize();
            }
        }
    }

    /// <summary>A world's own tutorial (same step format as tutorial_steps), started on the first visit.</summary>
    [Serializable]
    internal class WorldTutorialJson
    {
        public string                 id                 = "";
        public string                 world              = "";
        public string                 completion_message = "";
        public List<TutorialStepJson> steps              = new();
        /// <summary>Chapters added later: players past <c>first_step</c> who have not reached it are taken back to it.</summary>
        public List<TutorialChapterJson> chapters        = new();
    }

    [Serializable]
    internal class TutorialChapterJson
    {
        public string id                = "";
        public string first_step        = "";
        public string requires_building = "";   // optional: a catch-up waits until the site has this building
    }

    [Serializable]
    internal class GameConfigJson
    {
        public float  base_craft_time_multiplier         = 1f;
        public float  manual_craft_time_base             = 1f;
        public float  atomic_assembler_ev_per_mass_unit  = 5f;
        public float  isotopic_manipulator_ev_per_neutron= 8f;
        public float  net_worth_to_prestige_currency_rate= 1f;
        public float  prestige_base_value                = 5000f;
        public float  prestige_wall_multiplier           = 10f;
        public float  prestige_currency_scale            = 50f;
        public float  alpha_particle_ev_value            = 20f;
        public float  beta_particle_ev_value             = 10f;
        public string environment                        = "Dev";
        public string api_base_url                       = "TODO";
        public long   starting_entropy                   = 0;
        public int    belt_items_per_tile                = 2;
        // Crew world money ($), C2b (scripts/crew_money.py writes the derived values).
        public float  crew_money_scale                   = 100000f;   // e per $
        public float  crew_depth_bonus                   = 0.3f;      // +30% per chain step
        public int    crew_seed_grant                    = 2000;      // $ once per run
        public float  crew_prestige_conv                 = 3000f;     // e of net worth per $ of lifetime money
        public float  crew_vein_price                    = 0.8f;      // base vein tap: share of money_value (C2d)
        public float  crew_vein_cooldown                 = 30f;       // s between taps of one base vein in the crew world (C2d)
        // Crew payroll (C2c): paydays, salaries growth, promotion, beds. The roles are the top-level crew_roles list.
        public float  crew_payday_seconds                = 60f;
        public float  crew_salary_growth                 = 1.25f;
        public float  crew_promo_paydays                 = 10f;
        public float  crew_promo_effect                  = 1f;
        public int    crew_max_level                     = 5;
        public int    crew_slots_per_building            = 2;
        public int    crew_base_beds                     = 10;
        public int    crew_beds_per_quarters             = 20;
        public int    crew_cap                           = 100;
        public float  crew_walk_speed                    = 0.4f;      // tiles/s a site worker walks (C4a)
        public float  crew_haul_speed                    = 0.2f;      // tiles/s a transporter walks (C4b)
        public float  crew_work_rate                     = 2f;        // site work per work unit on recipes and harvests (C10b, the sim's workRate)
        public float  crew_walk_bonus_per_level          = 0.25f;     // walk speed a promoted transporter gains per level above 1 (C10a)
        public int    crew_cart_capacity                 = 8;         // items a level-1 transporter carries per trip (C4b)
        public int    crew_buffer_units                  = 5;         // stock the job board keeps at a consumer before the rest is sold (C4b)
        // Trucks, orders and storage piles (C5a)
        public float  crew_truck_turnaround              = 60f;       // s a truck is away before it returns with a new order
        public int    crew_order_size                    = 20;        // items in one order
        public int    crew_order_span                    = 2;         // orders ask for products within this many chain steps of the newest
        public float  crew_load_rate                     = 0.5f;      // items/s a level-1 loader loads
        public float  crew_order_premium                 = 0.1f;      // order pay: qty x money_value x (1 + this x chain depth)
        public int    crew_loaders_per_bay               = 2;         // bays = min(4, 1 + loaders / this)
        public int    crew_pile_capacity                 = 100;       // items a storage pile holds
        // Research goods at the lab (C5b)
        public float  crew_goods_share                   = 0.1f;      // a research's goods are worth this share of its money cost (at base value)
        public float  crew_goods_start_at                = 0.2f;      // Auto lab mode: haul once money >= this x the research's money cost + 2 paydays
        // Crew power (C6a)
        public float  crew_ev_per_operator               = 200f;      // eV a level-1 operator makes at a plant that holds coal
        public float  crew_draw_ev                       = 100f;      // eV a working power-class-1 crew building draws
        public float  crew_draw_ev_electro               = 300f;      // class 2 (electrolysis)
        public float  crew_draw_ev_antimatter            = 500f;      // class 3 (antimatter cell)
        public float  crew_draw_ev_harvester             = 25f;       // a harvester while it mines (owner 2026-12-10)
        public float  crew_draw_ev_dock                  = 50f;       // the truck dock while loading
        public float  crew_draw_ev_lab                   = 50f;       // the lab while a crew research runs
        public float  crew_draw_ev_quarters              = 10f;       // crew quarters, always
        public float  crew_draw_level_share              = 0.5f;      // upgraded draw = 1 + this x (speed - 1)
        public float  crew_hand_ratio                    = 0.5f;      // a harvester or the dock with no power works at this speed
        public float  crew_coal_use                      = 0.3f;      // coal burned per 100 eV used, per minute
        public int    crew_plant_slots                   = 3;         // operator slots of a coal power plant
        public int    crew_plant_cost                    = 5000;      // $ for a plant past the free first one
        public float  crew_build_work                    = 30f;       // builder-seconds a new crew building takes to put up (C6b)
        public float  crew_wear_rate                     = 15f;       // condition % a built crew building loses an hour (C6c)
        public float  crew_maintain_rate                 = 2f;        // condition % a level-1 builder on Maintain repairs a minute (C6c)
        public float  crew_heat_seconds                  = 120f;      // seconds of heat a hot load picked up at a furnace starts with (C7)
        public float  crew_supply_trip                   = 300f;      // seconds between Ecosystem supply trucks (C11c)
        public int    crew_supply_batch                  = 10;        // Ecosystems one supply truck brings at most (C11c)
        public float  crew_supply_price                  = 1f;        // x the Ecosystem's money_value per Ecosystem, charged on arrival (C11c)
        public float  crew_stage_build_work              = 1800f;     // builder-seconds a Dyson Sphere stage takes once its parts are on site (C11d)
        public int    crew_out_cap                       = 20;        // output stock a sphere-part maker stops at, plus the parts still needed (C11d)
        public float  building_purchase_multiplier_t1       = 1.5f;
        public float  building_purchase_multiplier_t2       = 1.4f;
        public float  building_purchase_multiplier_t3_plus  = 1.3f;
        public string[] name_filter_patterns             = Array.Empty<string>();
        public PveConfig pve;
    }

    [Serializable]
    internal class TierJson
    {
        public string   id            = "";
        public int      tier_number   = 1;
        public string   display_name  = "";
        public string   description   = "";
        public string   tier_color    = "#FFFFFF";
        public string   tier_icon_path= "TODO";
        public string[] unlock_research = Array.Empty<string>();
        public string[] starter_items   = Array.Empty<string>();
    }

    /// <summary>A research block: one game phase (game_data.json research_blocks).</summary>
    [Serializable]
    internal class ResearchBlockJson
    {
        public string   id                              = "";
        public string   name                            = "";
        public int      order                           = 0;
        public float    target_hours                    = 0f;
        public bool     anchor                          = false;
        public string   description                     = "";
        public int      start_prestige_count            = 0;
        public long     start_prestige_currency_earned  = 0;
        public long     start_entropy                   = 0;
        public string[] start_permanent_upgrades        = Array.Empty<string>();   // "id:level"
        public string[] start_sites                     = Array.Empty<string>();
    }

    [Serializable]
    internal class ResearchEffectJson
    {
        public string type  = "";   // ResearchEffectType name, e.g. "ConveyorSpeed"
        public float  value = 0f;
    }

    /// <summary>A prestige shop level a wall's research needs (P6, WallGate): {"upgrade": "catalysis", "level": 7}.</summary>
    [Serializable]
    internal class UpgradeRequirementJson
    {
        public string upgrade = "";   // PersistentUpgradeService upgrade id
        public int    level   = 0;
    }

    [Serializable]
    internal class ResearchJson
    {
        public string   id                     = "";
        public string   display_name           = "";
        public string   description            = "";
        public string   branch                 = "Nuclear";
        public string[] prerequisites          = Array.Empty<string>();
        public int      depth_in_tree          = 0;
        public long     cost_base_currency     = 100;   // long: derived late-game research costs pass 2^31 (scripts/rebalance_curve.py)
        public long     money_cost             = 0;     // $ in the crew world (scripts/crew_money.py)
        public int      cost_prestige_currency = 0;
        public int      duration_seconds       = 0;
        public float    field_cooldown_mult    = 1f;
        public ResearchEffectJson[] effects = Array.Empty<ResearchEffectJson>();
        public string[] unlocks_items          = Array.Empty<string>();
        public string[] unlocks_recipes        = Array.Empty<string>();
        public string[] unlocks_buildings      = Array.Empty<string>();
        public bool     unlocks_grid_expansion = false;
        public string[] unlocks_research       = Array.Empty<string>();
        public bool     resets_on_prestige     = true;
        public string   codex_entry            = "";
        public string   icon_path              = "TODO";
        // Research tree tile picture (p15): an item or building id (its icon), or an asset path. Empty = the
        // default rule (ResearchIcons.DefaultSource) after Assets/Art/Icons/Research/{id}.png.
        public string   icon                   = "";
        public string   block                  = "";    // research_blocks id (game phase)
        public int      tree_x                 = -1;    // research tree layout from the editor; -1 = auto layout
        public int      tree_y                 = -1;
        public string   required_world         = "";    // world id that must be unlocked first ("" = none)
        public string   world                  = "";    // world whose Research tab lists it ("" = Physics)
        public string   track                  = "";    // "main" (default) or "improvement": the Research panel tab (#641)
        public UpgradeRequirementJson[] required_upgrades = Array.Empty<UpgradeRequirementJson>();   // wall gates (P6)
        public List<RecipeIngredientJson> deliveries = null;   // lattice L5: items the Demon must receive first
        public List<RecipeIngredientJson> world_deliveries = null;   // items another world must deliver this run (scripts/wall_gates.py)
        public string   intro_dialogue         = "";    // lattice L6: dialogue played once per save when it completes

        public void Initialize()
        {
            required_upgrades ??= Array.Empty<UpgradeRequirementJson>();
            prerequisites    ??= Array.Empty<string>();
            unlocks_items    ??= Array.Empty<string>();
            unlocks_recipes  ??= Array.Empty<string>();
            unlocks_buildings??= Array.Empty<string>();
            unlocks_research ??= Array.Empty<string>();
        }
    }

    [Serializable]
    internal class ItemJson
    {
        public string world                 = "";   // world whose buildings/fields make it ("" = shared)
        public string id                    = "";
        public string display_name          = "";
        public string symbol               = "";
        public string icon_path            = "TODO";
        public int    item_id              = 0;
        public int    tier                 = 1;
        public string tier_ref             = "tier_1";
        public string category             = "RawResource";
        public int    atomic_number        = 0;
        public int    atomic_mass          = 0;
        public string charge               = "0";
        public bool   is_radioactive       = false;
        public string decay_type           = "None";
        public string half_life_note       = "";
        public bool   is_fissile           = false;
        public bool   is_harvested         = false;
        public string field_type           = "None";
        public bool   is_secondary_particle= false;
        public int    particle_uses        = 0;
        public string codex_entry          = "";
        public float  base_sell_value      = 1f;
        public float  money_value          = 0f;   // $ in the crew world (scripts/crew_money.py); 0 = not sold there
        public int    crew_depth           = 0;    // chain depth in the crew world (scripts/crew_money.py); the truck order premium reads it
        public bool   crew_hot             = false; // crew world (C7): leaves the Blast Furnace hot (scripts/crew_money.py)
        public float  isotope_sell_multiplier = 1f;
        public bool   escapes_as_entropy   = false;
    }

    [Serializable]
    internal class RecipeIngredientJson
    {
        public string item     = "";
        public int    quantity = 1;
    }

    [Serializable]
    internal class RecipeJson
    {
        public string                     id                  = "";
        public string                     display_name        = "";
        public string                     method_label        = "";
        public int                        recipe_id           = 0;
        public int                        tier                = 1;
        public string                     category            = "Element";
        public List<RecipeIngredientJson> inputs              = new();
        public string[]                   neutron_adjustment  = Array.Empty<string>();
        public string                     output_item         = "";
        public int                        output_quantity     = 1;
        public List<RecipeIngredientJson> byproducts          = new();
        public float                      base_craft_time     = 1f;
        public float                      manual_craft_time   = 1f;
        public float                      collector_seconds;   // field collectors: seconds per item at level 1 (0 = 1 s)
        public float                      atp_per_minute;      // living worlds: the harvester lets out this much ATP a minute instead of items
        public string                     evolves_from        = "";   // life forms: recipe id of the form before it
        public int                        evolve_generations;         // generations of that form it takes
        public string                     stack_of;                   // Physics lattice L3: the plain recipe this stack folds
        public int                        min_stack           = 1;    // layers a stack needs to offer it (1 = any building)
        public bool                       opening_chain;       // quarks-to-Carbon recipe: the Ignition Drive prestige track speeds it up (#645)
        public bool                       power_cost_is_dynamic = false;
        public float                      fixed_power_cost_ev = 0f;
        public string[]                   valid_buildings     = Array.Empty<string>();
        public bool                       can_craft_manually  = false;
        public bool                       known_from_start    = false;
        public string                     required_research   = "";
        public string                     unlocks_research    = "";
        public bool                       is_simplified       = false;
        public string                     simplification_note = "";
        public float                      heat                = 0f;   // entropy per craft wherever it runs (cycle steps)
        public string                     crew_role           = "";   // crew world (C2c): the role that runs it (miner, smelter, forger)
        public int                        crew_power          = 0;    // crew world (C6a): power class 0 none, 1 draw, 2 electro, 3 antimatter (scripts/crew_money.py)
        public bool                       crew_hot_input      = false; // crew world (C7): the building only takes this recipe's inputs hot (scripts/crew_money.py)
        public float                      loop_entropy       = 0f;   // entropy per craft on a complete cycle loop, instead of heat

        public void Initialize()
        {
            inputs             ??= new List<RecipeIngredientJson>();
            byproducts         ??= new List<RecipeIngredientJson>();
            neutron_adjustment ??= Array.Empty<string>();
            valid_buildings    ??= Array.Empty<string>();
        }
    }

    [Serializable]
    internal class UpgradeLevelJson
    {
        public int   level                = 2;
        public float output_rate          = 0f;
        public float power_cost_ev        = 0f;
        public float output_ev            = 0f;
        public float influence_radius_tiles = 0f;
        public float link_radius_tiles    = 0f;
        public long  cost_base_currency   = 0;   // long: Biology/late upgrade costs pass 2^31 (Tissue Culture L4 = 3.2e9)
        public int   cost_prestige_currency = 0;
    }

    [Serializable]
    internal class StorageUpgradeLevelJson
    {
        public int level               = 2;
        public int max_output_items    = 0;
        public long cost_base_currency = 0;
        public int cost_prestige_currency = 0;
    }

    [Serializable]
    internal class InputUpgradeLevelJson
    {
        public int level               = 2;
        public int max_input_items     = 0;
        public long cost_base_currency = 0;
        public int cost_prestige_currency = 0;
    }

    [Serializable]
    internal class StackEfficiencyLevelJson
    {
        public int   level              = 1;
        public float factor             = 0.8f;
        public long  cost_base_currency = 0;
    }

    [Serializable]
    internal class PortJson
    {
        public string port_type   = "Input";
        public int[]  local_cell  = { 0, 0 };
        public string local_facing= "West";
    }

    [Serializable]
    internal class BuildingJson
    {
        public string                 id                          = "";
        public string                 display_name               = "";
        public string                 description                = "";
        public string                 icon_path                  = "TODO";
        public string                 prefab_path                = "TODO";
        public int                    building_id                = 0;
        public int                    tier                       = 1;
        public string                 category                   = "Core";
        public bool                   is_obsoleteable            = false;
        public string                 obsolete_condition         = "";
        public string                 obsoleted_by_research      = "";
        public bool                   requires_power             = false;
        public bool                   is_power_source            = false;
        public float                  base_power_cost_ev         = 0f;
        public bool                   power_cost_is_dynamic      = false;
        public float                  base_output_ev             = 0f;
        public float                  reach_tiles                = 0f;      // living worlds: how far it takes food from
        public int                    atp_per_craft              = 0;       // living worlds: ATP one craft takes
        public float                  influence_radius_tiles     = 0f;
        public float                  link_radius_tiles          = 0f;
        public float                  base_output_rate           = 1f;
        public string[]               supported_recipes          = Array.Empty<string>();
        public int                    input_slot_count           = 0;
        public string[]               input_slot_labels          = Array.Empty<string>();
        public bool                   is_entropy_sink            = false;
        public bool                   is_placed_sink             = false;   // placed sink (Calorimeter), saved/restored like any building
        public bool                   is_spring                  = false;   // stream source (stream worlds)
        public float                  stream_flow                = 0f;      // L/s a Spring supplies
        public float                  flow_draw                  = 0f;      // L/s a building takes from its stream
        public string                 world                      = "";      // world id it is built in ("" = every world)
        public bool                   is_item_filter             = false;
        public bool                   is_storage                 = false;   // Storage building (docs/agents/tasks/feature-chem-cycles.md)
        public bool                   assignable_outputs         = false;
        public string[]               recipe_mode_labels         = null;
        public string[]               recipe_mode_prefixes       = null;
        public int[]                  footprint                  = { 1, 1 };
        public string                 structure_kind             = "None";
        public List<PortJson>         ports                      = new();
        public string                 placement_rule             = "Anywhere";
        public string[]               compatible_adjacent_categories = Array.Empty<string>();
        public string[]               compatible_fields          = Array.Empty<string>();
        public string[]               field_layout               = null;
        public int                    stack_cap                  = 0;      // Physics lattice L3: highest stack (0 = not stackable)
        public string                 stack_effect               = null;   // ResearchEffectType that raises the stack
        public List<StackEfficiencyLevelJson> stack_efficiency_levels = null;
        public int                    entropy_cost               = 0;
        public int                    money_cost                 = 0;      // $ in the crew world (scripts/crew_money.py)
        public string                 crew_role                  = "";     // C5a: the role that staffs it when it has no recipe (the truck dock: loader)
        public bool                   one_per_world              = false;  // C11d: only one may stand in its world (the megastructure site)
        public bool                   base_only                  = false;  // C5a: a base building: placed from site data, not in the build menu, never moved or demolished
        public int                    base_max_output_items      = 0;
        public int                    base_max_input_items_per_slot = 0;
        public List<UpgradeLevelJson> upgrade_levels             = new();
        public List<StorageUpgradeLevelJson> storage_upgrade_levels = new();
        public List<InputUpgradeLevelJson>   input_upgrade_levels   = new();
        public bool                   has_special_upgrade        = false;
        public string                 special_upgrade_id         = "";
        public string                 required_research          = "";
        public bool                   available_from_start       = false;
        public string                 tutorial_note              = "";
        public bool                   collects_decay_particles   = false;
        public float                  decay_collection_rate      = 0f;
        public string                 codex_entry                = "";

        public void Initialize()
        {
            supported_recipes          ??= Array.Empty<string>();
            input_slot_labels          ??= Array.Empty<string>();
            footprint                  ??= new[] { 1, 1 };
            ports                      ??= new List<PortJson>();
            compatible_adjacent_categories ??= Array.Empty<string>();
            compatible_fields          ??= Array.Empty<string>();
            upgrade_levels             ??= new List<UpgradeLevelJson>();
            storage_upgrade_levels     ??= new List<StorageUpgradeLevelJson>();
            input_upgrade_levels       ??= new List<InputUpgradeLevelJson>();
        }
    }

    [Serializable]
    internal class FieldDropJson
    {
        public string item   = "";
        public float  weight = 1f;
    }

    [Serializable]
    internal class FieldJson
    {
        public string             id            = "";
        public string             display_name  = "";
        public string             field_type    = "Quark";
        public List<FieldDropJson>drops         = new();
        public float              tap_cooldown_seconds = 1.5f;
        public string             field_color   = "#FFFFFF";
        public string             field_icon_path = "TODO";
        public string             codex_entry   = "";
        public string             world         = "";
        public string             purchase_research        = "";
        public long               purchase_cost_base       = 0;
        public float              purchase_cost_multiplier = 10f;
        public int                purchase_group_size      = 1;

        public void Initialize() { drops ??= new List<FieldDropJson>(); }
    }

    [Serializable]
    internal class SiteFieldOverrideJson
    {
        public string field              = "";
        public float  density_multiplier = 1f;
    }

    [Serializable]
    internal class SiteJson
    {
        public string                        id              = "";
        public string                        display_name    = "";
        public long                          unlock_cost     = 0;
        public bool                          retired         = false;   // SiteSO.retired
        public List<SiteFieldOverrideJson>   field_overrides = new();
        public List<SiteStartingBuildingJson> starting_buildings = new();   // placed once per run on first load
        public List<SiteBaseFieldJson>        base_fields        = new();   // base ore veins (C2d), always present
        public List<SiteBaseBuildingJson>     base_buildings     = new();   // base buildings (C5a): the truck dock, added when missing
        public SiteCellJson                   crew_spawn         = new SiteCellJson { x = -1, y = -1 };   // C4a: -1 = none

        public void Initialize()
        {
            field_overrides    ??= new List<SiteFieldOverrideJson>();
            starting_buildings ??= new List<SiteStartingBuildingJson>();
            base_fields        ??= new List<SiteBaseFieldJson>();
            base_buildings     ??= new List<SiteBaseBuildingJson>();
        }
    }

    [Serializable]
    internal class SiteCellJson
    {
        public int x = -1;
        public int y = -1;
    }

    [Serializable]
    internal class SiteBaseBuildingJson
    {
        public string building = "";   // BuildingSO id
        public int    x;
        public int    y;
    }

    [Serializable]
    internal class SiteBaseFieldJson
    {
        public string field = "";   // FieldSO id
        public int    x;
        public int    y;
    }

    [Serializable]
    internal class SiteStartingBuildingJson
    {
        public string building = "";   // BuildingSO id
        public int    x;
        public int    y;
        public int    rotation;        // 0-3 clockwise
    }

    [Serializable]
    internal class WorldThemeJson
    {
        public string background_color = "";  // hex, e.g. "#0d1117" (empty = keep WorldTheme default)
        public string tile_color       = "";  // hex base tile colour
        public string field_tint       = "";  // hex multiplier applied to field-tile colours
        public string backdrop         = "";  // sky behind the map: "" = solid background_color, "space" = SpaceBackdrop
    }

    [Serializable]
    internal class WorldJson
    {
        public string         id                = "";
        public string         display_name      = "";
        public long           unlock_cost       = 0;
        public List<string>   prereq_unlock_ids = new();  // research/item ids that gate the unlock
        public bool           unlock_by_tasks   = false;  // world_tasks for this world must be finished (Chemistry gate)
        public bool           stream_transport  = false;  // belts become water streams: side pickup, flow budget, no eV power (Chemistry)
        public bool           living_world      = false;  // no belts: buildings feed by reach, pools produce by themselves (Biology)
        public List<string>   site_ids          = new();  // member site ids (flat global site list), in order
        public WorldThemeJson theme;                       // map palette/tint (optional; null = defaults)

        public void Initialize()
        {
            prereq_unlock_ids ??= new List<string>();
            site_ids          ??= new List<string>();
        }
    }

    [Serializable]
    internal class DialogueLineJson
    {
        public string speaker_name   = "";
        public string text           = "";
        public string portrait_path  = "TODO";
        /// <summary>Freeze Time.timeScale while this line is displayed.</summary>
        public bool   pause_game     = false;
        /// <summary>ID of a UI element or world object to highlight (e.g. "electron_field", "btn-research"). Empty = clear.</summary>
        public string highlight_target = "";
        /// <summary>One-shot directive for TutorialOverlayController (e.g. "pulse_field", "pulse_building"). Empty = none.</summary>
        public string action         = "";
    }

    [Serializable]
    internal class DialogueJson
    {
        public string                  id    = "";
        public List<DialogueLineJson>  lines = new();

        public void Initialize() { lines ??= new List<DialogueLineJson>(); }
    }

    // ── Daily-event JSON models ───────────────────────────────────────────────

    [Serializable]
    internal class DailyRewardJson
    {
        public int  day               = 0;
        public int  crystals          = 0;
        public long entropy           = 0;
        public int  entropy_minutes   = 0;
        public int  prestige_currency = 0;
    }

    // ── Megastructure JSON models ─────────────────────────────────────────────

    [Serializable]
    internal class StageCostJson
    {
        public string item     = "";
        public int    quantity = 1;
    }

    [Serializable]
    internal class MegastructureStageJson
    {
        public string             id           = "";
        public string             display_name = "";
        public List<StageCostJson> costs       = new();
        /// <summary>Must match a MegastructureRewardType enum value: OutputMultiplier | SpeedMultiplier | PrestigeGainMultiplier.</summary>
        public string             reward_type  = "OutputMultiplier";
        public float              reward_value = 0f;

        public void Initialize() { costs ??= new List<StageCostJson>(); }
    }

    [Serializable]
    internal class MegastructureJson
    {
        public string                       id                = "";
        public string                       display_name      = "";
        public string                       required_research = "";
        public List<MegastructureStageJson> stages            = new();

        public void Initialize()
        {
            stages ??= new List<MegastructureStageJson>();
            foreach (var s in stages) s?.Initialize();
        }
    }

    /// <summary>One delivery stage of world_tasks: items the Demon must receive.</summary>
    [Serializable]
    internal class WorldTaskStageJson
    {
        public string              id           = "";
        public string              display_name = "";
        public string              description  = "";
        public List<StageCostJson> items        = new();
        public string              dialogue     = "";

        public void Initialize() { items ??= new List<StageCostJson>(); }
    }

    /// <summary>world_tasks: the delivery stages that unlock a world (2026-11-19 Chemistry gate).</summary>
    [Serializable]
    internal class WorldTasksJson
    {
        public string                   world        = "";
        public string                   deliver_in   = "";   // world where the deliveries are made ("" = Physics)
        public string                   display_name = "";
        public List<WorldTaskStageJson> stages       = new();

        public void Initialize()
        {
            stages ??= new List<WorldTaskStageJson>();
            foreach (var s in stages) s?.Initialize();
        }
    }

    // ── Tutorial step JSON models ─────────────────────────────────────────────

    [Serializable]
    internal class TutorialStepJson
    {
        public string                 id                   = "";
        public string                 hint                 = "";
        public TutorialConditionJson  advance_condition    = new();
        public TutorialSkipJson       skip_condition;
        public TutorialOnEnterJson    on_enter             = new();
        public string[]               locked_research_ids  = new string[0];
        /// <summary>Marks a step as a substep of a larger beat. Within a contiguous run of
        /// substeps, TutorialSystem may skip forward when a LATER substep's advance condition
        /// is already satisfied (e.g. protons already consumed into hydrogen). Non-substep
        /// ("major") steps bound the run and are never auto-skipped.</summary>
        public bool                   is_substep           = false;
        /// <summary>Entropy granted once when this step advances. 0 = none.</summary>
        public long                   reward_entropy       = 0;
        /// <summary>Crew world: placements made while this step runs are construction sites (builders put them up). Default: instant.</summary>
        public bool                   crew_sites           = false;
        public List<ItemCountReqJson> reward_items         = new();   // living worlds: stocked in the harvester that makes them

        public void Initialize()
        {
            advance_condition    ??= new TutorialConditionJson();
            on_enter             ??= new TutorialOnEnterJson();
            on_enter.locked_messages ??= new List<InteractableMessageJson>();
            locked_research_ids  ??= new string[0];
        }
    }

    [Serializable]
    internal class TutorialConditionJson
    {
        /// <summary>Must match a ConditionType enum value (case-insensitive).</summary>
        public string   type       = "Auto";
        public bool     any_of     = false;
        public List<ItemCountReqJson> items = new();
        public string   ui_event_id  = "";
        public string   research_id  = "";
        public int      min_count    = 0;
        /// <summary>BuildingMin only: restrict the count to buildings of this building id
        /// (e.g. "strong_force_combiner"). Empty = count all buildings.</summary>
        public string   building_id  = "";
        /// <summary>ConveyorLinked only: source building id. Empty = any building.</summary>
        public string   from_building_id = "";
        /// <summary>BuildingUpgradeMin only: speed upgrade level to reach.</summary>
        public int      min_level    = 0;
        /// <summary>FieldPurchasedMin only: FieldSO id whose purchases are counted.</summary>
        public string   field_id     = "";
        /// <summary>BuildingRecipeSet only: recipe_id the building_id building must be set to.</summary>
        public int      recipe_id    = -1;
        /// <summary>BuildingRecipeSet only: "x,y" grid cell the building must stand on (a move step). Empty = anywhere.</summary>
        public string   cell         = "";
        /// <summary>CycleRunning only: the cycle id a Storage's loop must complete.</summary>
        public string   cycle_id     = "";
    }

    [Serializable]
    internal class CycleJson
    {
        public string                id           = "";
        public string                display_name = "";
        public string                description  = "";
        public string                research     = "";
        public List<CycleStepJson>   steps        = new();
        public List<CycleTargetJson> loop_target  = new();
    }

    [Serializable]
    internal class CycleStepJson
    {
        public string recipe          = "";
        public int    crafts_per_loop = 1;
    }

    [Serializable]
    internal class CycleTargetJson
    {
        public string item     = "";
        public int    quantity = 1;
    }

    [Serializable]
    internal class ItemCountReqJson
    {
        public int item_id   = 0;
        public int quantity  = 1;
    }

    [Serializable]
    internal class TutorialSkipJson
    {
        public string research_id = "";
        public string skip_to_id  = "";
    }

    [Serializable]
    internal class InteractableMessageJson
    {
        public string trigger_id = "";
        public string message    = "";
        public string icon       = "⚠";
        public string modifier   = "warning";
    }

    [Serializable]
    internal class TutorialOnEnterJson
    {
        public string   dialogue_id              = "";
        public string   highlight_target         = "";
        /// <summary>Must match a HighlightMode enum value (case-insensitive).</summary>
        public string   highlight_mode           = "None";
        public bool     block_collection         = false;
        /// <summary>Must match a FieldType enum value (case-insensitive). "None" = no restriction.</summary>
        public string   collection_filter        = "None";
        public string   pulse_button_id          = "";
        public int[]    demon_highlight_item_ids       = new int[0];
        /// <summary>Must match a BuildingInteractionGate enum value. "None" = no restriction.</summary>
        public string   building_interaction_gate      = "None";
        public List<InteractableMessageJson> locked_messages = new();
    }
}
