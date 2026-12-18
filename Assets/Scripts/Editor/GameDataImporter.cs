using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using MobileIdleBuilder;

namespace MobileIdleBuilder.Editor
{
    /// <summary>
    /// Reads Assets/Data/game_data.json and generates or updates all ScriptableObject assets.
    ///
    /// Run via: MobileIdleBuilder → Import Game Data
    /// Safe to re-run — existing assets are updated in place.
    ///
    /// Generation order (strict dependency chain):
    ///   1. GameConfigSO
    ///   2. TierSO          (pass 1: scalars only)
    ///   3. ResearchSO      (pass 1: scalars only — cross-refs resolved in pass 2)
    ///   4. ItemSO          (resolves tier_ref → TierSO)
    ///   5. RecipeSO        (resolves inputs/output → ItemSO, required_research → ResearchSO)
    ///   6. BuildingSO      (resolves supported_recipes → RecipeSO[], required_research → ResearchSO)
    ///   6.5 Wire RecipeSO.validBuildings (now that BuildingSO exist)
    ///   7. ResearchSO      (pass 2: resolves unlocks_items/recipes/buildings)
    ///   8. FieldSO         (resolves drops → ItemSO)
    ///   9. DialogueSO      (resolves portrait_path → Sprite)
    ///  10. TierSO          (pass 2: resolves unlock_research → ResearchSO[], starter_items → ItemSO[])
    /// </summary>
    public static class GameDataImporter
    {
        internal const string DataPath     = "Assets/Data/game_data.json";
        private const string SettingsDir   = "Assets/Data/settings";
        private const string TiersDir      = "Assets/Data/tiers";
        private const string ResearchDir   = "Assets/Data/research";
        private const string ItemsDir      = "Assets/Resources/Items";
        private const string RecipesDir    = "Assets/Data/recipes";
        private const string BuildingsDir  = "Assets/Data/buildings";
        private const string FieldsDir     = "Assets/Data/fields";
        private const string SitesDir      = "Assets/Data/sites";
        private const string WorldsDir     = "Assets/Data/worlds";
        private const string DialogueDir   = "Assets/Data/dialogue";
        private const string TutorialDir   = "Assets/Data/tutorial";
        private const string ResourcesDir  = "Assets/Resources";

        // ── Entry point ───────────────────────────────────────────────────────

        /// <summary>
        /// Automatically re-runs the importer after every script compilation if:
        /// - any generated asset is missing, OR
        /// - game_data.json has been modified more recently than the last generated asset.
        /// </summary>
        [InitializeOnLoadMethod]
        private static void AutoImportIfMissing()
        {
            bool needsImport = false;

            // Check for missing tutorial flow asset or research database
            if (AssetDatabase.LoadAssetAtPath<TutorialFlowSO>($"{TutorialDir}/tutorial_flow.asset") == null)
                needsImport = true;
            if (AssetDatabase.LoadAssetAtPath<ResearchDatabaseSO>($"{ResourcesDir}/ResearchDatabase.asset") == null)
                needsImport = true;
            if (AssetDatabase.LoadAssetAtPath<SiteDatabaseSO>($"{ResourcesDir}/SiteDatabase.asset") == null)
                needsImport = true;
            if (AssetDatabase.LoadAssetAtPath<WorldDatabaseSO>($"{ResourcesDir}/WorldDatabase.asset") == null)
                needsImport = true;
            if (AssetDatabase.LoadAssetAtPath<BuildingDatabaseSO>($"{ResourcesDir}/BuildingDatabase.asset") == null)
                needsImport = true;
            if (AssetDatabase.LoadAssetAtPath<RecipeDatabaseSO>($"{ResourcesDir}/RecipeDatabase.asset") == null)
                needsImport = true;
            if (AssetDatabase.LoadAssetAtPath<DialogueDatabaseSO>($"{ResourcesDir}/DialogueDatabase.asset") == null)
                needsImport = true;
            if (AssetDatabase.LoadAssetAtPath<GameDataIndexSO>($"{ResourcesDir}/{GameDataIndexSO.ResourcePath}.asset") == null)
                needsImport = true;

            // Check if game_data.json is newer than the tutorial flow asset (proxy for last full import)
            if (!needsImport)
            {
                string jsonPath  = $"Assets/Data/game_data.json";
                string assetPath = $"{TutorialDir}/tutorial_flow.asset";
                string jsonFull  = Path.GetFullPath(jsonPath);
                string assetFull = Path.GetFullPath(assetPath);
                if (File.Exists(jsonFull) && File.Exists(assetFull))
                {
                    if (File.GetLastWriteTimeUtc(jsonFull) > File.GetLastWriteTimeUtc(assetFull))
                        needsImport = true;
                }
            }

            if (!needsImport) return;

            // Delay one frame so the AssetDatabase has finished its own post-compile refresh.
            EditorApplication.delayCall += () =>
            {
                var data = LoadJson();
                if (data != null) RunImport(data);
            };
        }

        [MenuItem("MobileIdleBuilder/Import Game Data")]
        public static void Import()
        {
            var data = LoadJson();
            if (data == null) return;
            RunImport(data);
        }

        internal static GameDataJson LoadJson()
        {
            var jsonAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(DataPath);
            if (jsonAsset == null)
            {
                GameLogger.Error($"[GameDataImporter] Could not find {DataPath}");
                return null;
            }
            GameDataJson data;
            try { data = JsonUtility.FromJson<GameDataJson>(jsonAsset.text); }
            catch (Exception e)
            {
                GameLogger.Error($"[GameDataImporter] JSON parse error: {e}");
                return null;
            }
            if (data == null)
            {
                GameLogger.Error("[GameDataImporter] JSON root object was null.");
                return null;
            }
            data.Initialize();
            return data;
        }

        internal static void RunImport(GameDataJson data)
        {
            s_renderedItemIcons = null;     // re-read rendered_icons.txt: icons may have been rendered since
            EnsureDirectory(SettingsDir);
            EnsureDirectory(TiersDir);
            EnsureDirectory(ResearchDir);
            EnsureDirectory(ItemsDir);
            EnsureDirectory(RecipesDir);
            EnsureDirectory(BuildingsDir);
            EnsureDirectory(FieldsDir);
            EnsureDirectory(SitesDir);
            EnsureDirectory(WorldsDir);
            EnsureDirectory(DialogueDir);
            EnsureDirectory(TutorialDir);
            EnsureDirectory(ResourcesDir);

            // ── Step 1: GameConfigSO ─────────────────────────────────────────
            GenerateGameConfig(data.game_config, data.crew_roles);

            // ── Step 2: TierSO (pass 1 — scalars) ───────────────────────────
            var tierLookup = new Dictionary<string, TierSO>();
            foreach (var t in data.tiers)
                tierLookup[t.id] = GenerateTierPass1(t);

            // ── Step 3: ResearchSO (pass 1 — scalars) ───────────────────────
            var researchLookup = new Dictionary<string, ResearchSO>();
            foreach (var r in data.research)
                researchLookup[r.id] = GenerateResearchPass1(r);

            // ── Step 4: ItemSO ───────────────────────────────────────────────
            var itemLookup = new Dictionary<string, ItemSO>();
            foreach (var item in data.items)
                itemLookup[item.id] = GenerateItem(item, tierLookup);

            // ── Step 5: RecipeSO ─────────────────────────────────────────────
            var recipeLookup = new Dictionary<string, RecipeSO>();
            foreach (var recipe in data.recipes)
                recipeLookup[recipe.id] = GenerateRecipe(recipe, itemLookup, researchLookup);

            // ── Step 6: BuildingSO ───────────────────────────────────────────
            var buildingLookup = new Dictionary<string, BuildingSO>();
            foreach (var building in data.buildings)
                buildingLookup[building.id] = GenerateBuilding(building, recipeLookup, researchLookup);

            // ── Step 6.5: Wire RecipeSO.validBuildings ───────────────────────
            foreach (var recipe in data.recipes)
                if (recipeLookup.TryGetValue(recipe.id, out var recipeSO) && recipe.valid_buildings != null)
                {
                    recipeSO.validBuildings = ResolveArray(recipe.valid_buildings, buildingLookup,
                        $"RecipeSO '{recipe.id}'.validBuildings");
                    EditorUtility.SetDirty(recipeSO);
                }

            // ── Step 7: ResearchSO (pass 2 — cross-refs) ────────────────────
            foreach (var r in data.research)
                if (researchLookup.TryGetValue(r.id, out var so))
                    ResolveResearchCrossRefs(so, r, itemLookup, recipeLookup, buildingLookup, researchLookup);

            // ── Step 8: FieldSO ──────────────────────────────────────────────
            var fieldLookup = new Dictionary<string, FieldSO>();
            foreach (var field in data.fields)
                fieldLookup[field.id] = GenerateField(field, itemLookup);

            // ── Step 8.5: SiteSO (resolves field_overrides → FieldSO) ────────
            var siteLookup = new Dictionary<string, SiteSO>();
            foreach (var site in data.sites)
                siteLookup[site.id] = GenerateSite(site, fieldLookup);

            // ── Step 9: DialogueSO ───────────────────────────────────────────
            var dialogueLookup = new Dictionary<string, DialogueSO>();
            foreach (var dlg in data.dialogues)
            {
                if (string.IsNullOrEmpty(dlg.id)) continue;
                dialogueLookup[dlg.id] = GenerateDialogue(dlg);
            }

            // ── Step 10: TierSO (pass 2 — cross-refs) ───────────────────────
            foreach (var t in data.tiers)
                if (tierLookup.TryGetValue(t.id, out var so))
                    ResolveTierCrossRefs(so, t, researchLookup, itemLookup);

            // ── Step 11: TutorialFlowSO ──────────────────────────────────────
            var mainTutorial = GenerateTutorialFlow(data.tutorial_steps, dialogueLookup, buildingLookup,
                completionMessage: "Tutorial complete! The Foundry is yours.");

            // ── Step 12: ResearchDatabaseSO ──────────────────────────────────
            GenerateResearchDatabase(data.research, data.research_blocks, researchLookup);

            // ── Step 12.4: CycleDatabaseSO (chem cycles) ─────────────────────
            GenerateCycleDatabase(data.cycles, recipeLookup, itemLookup, researchLookup);

            // ── Step 12.5: SiteDatabaseSO ────────────────────────────────────
            GenerateSiteDatabase(data.sites, siteLookup);

            // ── Step 12.51: WorldSO + WorldDatabaseSO (resolves site_ids / prereq_unlock_ids) ──
            // Worlds cross-ref site ids (from Step 8.5) and prereq research/item ids, so this
            // must run after those lookups are populated.
            var worldPrereqIds = new HashSet<string>();
            foreach (var key in researchLookup.Keys) worldPrereqIds.Add(key);
            foreach (var key in itemLookup.Keys)     worldPrereqIds.Add(key);
            var worldLookup = new Dictionary<string, WorldSO>();
            foreach (var world in data.worlds)
                worldLookup[world.id] = GenerateWorld(world, siteLookup, worldPrereqIds);
            // ── Step 12.52: per-world tutorials (run the first time the player is in that world) ──
            foreach (var w in worldLookup.Values) if (w != null) w.tutorialFlow = null;
            foreach (var wt in data.world_tutorials)
            {
                if (wt == null || string.IsNullOrEmpty(wt.id)) continue;
                if (!worldLookup.TryGetValue(wt.world ?? "", out var wso) || wso == null)
                {
                    GameLogger.Warning($"[GameDataImporter] world_tutorials '{wt.id}': world '{wt.world}' not found.");
                    continue;
                }
                wso.tutorialFlow = GenerateTutorialFlow(wt.steps, dialogueLookup, buildingLookup,
                    $"{TutorialDir}/{wt.id}.asset", wt.world, wt.completion_message);
                if (wso.tutorialFlow != null)
                {
                    var chapters = new List<TutorialChapter>();
                    foreach (var ch in wt.chapters ?? new List<TutorialChapterJson>())
                    {
                        if (ch == null || string.IsNullOrEmpty(ch.id)) continue;
                        if (wso.tutorialFlow.steps == null || !System.Array.Exists(wso.tutorialFlow.steps, s => s.id == ch.first_step))
                        { GameLogger.Warning($"[GameDataImporter] world_tutorials '{wt.id}' chapter '{ch.id}': step '{ch.first_step}' not found."); continue; }
                        int requires = -1;
                        if (!string.IsNullOrEmpty(ch.requires_building))
                        {
                            if (buildingLookup.TryGetValue(ch.requires_building, out var rb) && rb != null) requires = rb.buildingId;
                            else GameLogger.Warning($"[GameDataImporter] world_tutorials '{wt.id}' chapter '{ch.id}': building '{ch.requires_building}' not found.");
                        }
                        chapters.Add(new TutorialChapter { id = ch.id, firstStepId = ch.first_step, requiresBuildingId = requires });
                    }
                    wso.tutorialFlow.chapters = chapters.ToArray();
                    EditorUtility.SetDirty(wso.tutorialFlow);
                }
                EditorUtility.SetDirty(wso);
            }
            if (mainTutorial != null) TutorialFlowSO.EditorResetStatics(mainTutorial);
            GenerateWorldDatabase(data.worlds, worldLookup);

            // ── Step 12.59: RecipeDatabaseSO (runtime recipe list, #336/#287) ─
            GenerateRecipeDatabase(data.recipes, recipeLookup);

            // ── Step 12.6: BuildingDatabaseSO (data-driven build menu) ───────
            GenerateBuildingDatabase(data.buildings, buildingLookup);

            // ── Step 12.6: DialogueDatabaseSO ────────────────────────────────
            GenerateDialogueDatabase(data.dialogues, dialogueLookup);

            // ── Step 13: DailyContentSO (no cross-refs) ──────────────────────
            GenerateDailyContent(data.daily_rewards);

            // ── Step 14: MegastructureSO (resolves stage costs → ItemSO; needs itemLookup) ──
            GenerateMegastructure(data.megastructure, itemLookup);

            // ── Step 15: WorldTaskSO (Chemistry gate delivery stages; needs itemLookup) ──
            GenerateWorldTasks(data.world_tasks, itemLookup);
            // The other worlds' tasks (Engineering): one asset each under Resources/WorldTaskSets.
            foreach (var more in data.more_world_tasks)
                GenerateWorldTasks(more, itemLookup, $"{ResourcesDir}/WorldTaskSets", $"WorldTasks_{more?.world}");

            // ── Step 16: GameDataIndexSO (data hash + assets a live-ops pack needs, #765) ──
            GenerateIndex(data.fields.Select(f => fieldLookup[f.id]).ToArray());

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            GameLogger.Info(
                $"[GameDataImporter] Done — " +
                $"{data.tiers.Count} tiers, {data.research.Count} research, {data.items.Count} items, " +
                $"{data.recipes.Count} recipes, {data.buildings.Count} buildings, " +
                $"{data.fields.Count} fields, {data.sites.Count} sites, {data.worlds.Count} worlds, " +
                $"{data.dialogues.Count} dialogues, " +
                $"{data.tutorial_steps.Count} tutorial steps, " +
                $"{data.daily_rewards.Count} daily rewards."
            );
        }

        // ── Generators ────────────────────────────────────────────────────────

        private static void GenerateIndex(FieldSO[] fields)
        {
            var so = LoadOrCreate<GameDataIndexSO>($"{ResourcesDir}/{GameDataIndexSO.ResourcePath}.asset");
            so.dataHash = GameDataHash.OfGameData(File.ReadAllBytes(Path.GetFullPath(DataPath)));
            so.config   = AssetDatabase.LoadAssetAtPath<GameConfigSO>($"{SettingsDir}/game_config.asset");
            so.fields   = fields;
            EditorUtility.SetDirty(so);
        }

        private static void GenerateGameConfig(GameConfigJson data, List<CrewRoleJson> roles = null)
        {
            if (data == null) return;
            string path = $"{SettingsDir}/game_config.asset";
            var so = LoadOrCreate<GameConfigSO>(path);

            so.baseCraftTimeMultiplier            = data.base_craft_time_multiplier;
            so.manualCraftTimeBase                = data.manual_craft_time_base;
            so.atomicAssemblerEVPerMassUnit       = data.atomic_assembler_ev_per_mass_unit;
            so.isotopicManipulatorEVPerNeutron    = data.isotopic_manipulator_ev_per_neutron;
            so.netWorthToPrestigeCurrencyRate     = data.net_worth_to_prestige_currency_rate;
            so.prestigeBaseValue                  = data.prestige_base_value;
            so.prestigeWallMultiplier             = data.prestige_wall_multiplier;
            so.prestigeCurrencyScale              = data.prestige_currency_scale;
            so.alphaParticleEVValue               = data.alpha_particle_ev_value;
            so.betaParticleEVValue                = data.beta_particle_ev_value;
            so.startingEntropy                    = data.starting_entropy;
            so.beltItemsPerTile                   = BeltSettings.Clamp(data.belt_items_per_tile);
            so.crewMoneyScale                     = data.crew_money_scale;
            so.crewDepthBonus                     = data.crew_depth_bonus;
            so.crewSeedGrant                      = data.crew_seed_grant;
            so.crewPrestigeConv                   = data.crew_prestige_conv;
            so.crewVeinPrice                      = data.crew_vein_price;
            so.crewVeinCooldown                   = data.crew_vein_cooldown;
            so.crewPaydaySeconds                  = data.crew_payday_seconds;
            so.crewSalaryGrowth                   = data.crew_salary_growth;
            so.crewPromoPaydays                   = data.crew_promo_paydays;
            so.crewPromoEffect                    = data.crew_promo_effect;
            so.crewMaxLevel                       = data.crew_max_level;
            so.crewSlotsPerBuilding               = data.crew_slots_per_building;
            so.crewBaseBeds                       = data.crew_base_beds;
            so.crewBedsPerQuarters                = data.crew_beds_per_quarters;
            so.crewCap                            = data.crew_cap;
            so.crewWalkSpeed                      = data.crew_walk_speed;
            so.crewHaulSpeed                      = data.crew_haul_speed;
            so.crewWalkBonusPerLevel              = data.crew_walk_bonus_per_level;
            so.crewWorkRate                       = data.crew_work_rate;
            so.crewCartCapacity                   = data.crew_cart_capacity;
            so.crewBufferUnits                    = data.crew_buffer_units;
            so.crewTruckTurnaround                = data.crew_truck_turnaround;
            so.crewOrderSize                      = data.crew_order_size;
            so.crewOrderSpan                      = data.crew_order_span;
            so.crewLoadRate                       = data.crew_load_rate;
            so.crewOrderPremium                   = data.crew_order_premium;
            so.crewLoadersPerBay                  = data.crew_loaders_per_bay;
            so.crewPileCapacity                   = data.crew_pile_capacity;
            so.crewGoodsShare                     = data.crew_goods_share;
            so.crewGoodsStartAt                   = data.crew_goods_start_at;
            so.crewEvPerOperator                  = data.crew_ev_per_operator;
            so.crewDrawEv                         = data.crew_draw_ev;
            so.crewDrawEvElectro                  = data.crew_draw_ev_electro;
            so.crewDrawEvAntimatter               = data.crew_draw_ev_antimatter;
            so.crewDrawEvHarvester                = data.crew_draw_ev_harvester;
            so.crewDrawEvDock                     = data.crew_draw_ev_dock;
            so.crewDrawEvLab                      = data.crew_draw_ev_lab;
            so.crewDrawEvQuarters                 = data.crew_draw_ev_quarters;
            so.crewDrawLevelShare                 = data.crew_draw_level_share;
            so.crewHandRatio                      = data.crew_hand_ratio;
            so.crewCoalUse                        = data.crew_coal_use;
            so.crewPlantSlots                     = data.crew_plant_slots;
            so.crewPlantCost                      = data.crew_plant_cost;
            so.crewBuildWork                      = data.crew_build_work;
            so.crewWearRate                       = data.crew_wear_rate;
            so.crewMaintainRate                   = data.crew_maintain_rate;
            so.crewHeatSeconds                    = data.crew_heat_seconds;
            so.crewSupplyTrip                     = data.crew_supply_trip;
            so.crewSupplyBatch                    = data.crew_supply_batch;
            so.crewSupplyPrice                    = data.crew_supply_price;
            so.crewStageBuildWork                 = data.crew_stage_build_work;
            so.crewOutCap                         = data.crew_out_cap;
            so.crewRoles                          = (roles ?? new List<CrewRoleJson>())
                .Select(r => new CrewRoleDef { id = r.id, salary = r.salary, hireable = r.hireable }).ToArray();
            so.buildingPurchaseMultiplierT1       = data.building_purchase_multiplier_t1;
            so.buildingPurchaseMultiplierT2       = data.building_purchase_multiplier_t2;
            so.buildingPurchaseMultiplierT3Plus   = data.building_purchase_multiplier_t3_plus;
            so.nameFilterPatterns                 = data.name_filter_patterns ?? System.Array.Empty<string>();
            so.pve                                = data.pve ?? new PveConfig();

            if (TryParseEnum<BuildEnvironment>(data.environment, "GameConfig.environment", out var env))
                so.environment = env;
            if (!IsTodo(data.api_base_url))
                so.apiBaseUrl = data.api_base_url;

            EditorUtility.SetDirty(so);
        }

        private static TierSO GenerateTierPass1(TierJson data)
        {
            string path = $"{TiersDir}/{Sanitize(data.id)}.asset";
            var so = LoadOrCreate<TierSO>(path);

            so.tierNumber  = data.tier_number;
            so.displayName = data.display_name;
            so.description = data.description;

            if (ColorUtility.TryParseHtmlString(data.tier_color, out var color))
                so.tierColor = color;
            so.tierIcon = LoadAssetOrWarn<Sprite>(data.tier_icon_path, $"TierSO '{data.id}'.tierIcon");

            EditorUtility.SetDirty(so);
            return so;
        }

        private static void ResolveTierCrossRefs(TierSO so, TierJson data,
            Dictionary<string, ResearchSO> researchLookup, Dictionary<string, ItemSO> itemLookup)
        {
            so.unlockResearch = ResolveArray(data.unlock_research, researchLookup, $"TierSO '{data.id}'.unlockResearch");
            so.starterItems   = ResolveArray(data.starter_items,   itemLookup,     $"TierSO '{data.id}'.starterItems");
            EditorUtility.SetDirty(so);
        }

        private static ResearchTrack ParseResearchTrack(string value, string id)
        {
            if (!ResearchTracks.TryParse(value, out var track))
                Debug.LogWarning($"[GameDataImporter] ResearchSO '{id}'.track: unknown track '{value}', using Main.");
            return track;
        }

        /// <summary>The research's wall gate (P6, WallGate); unknown upgrade ids or levels below 1 are skipped with a warning.</summary>
        private static UpgradeRequirement[] ParseUpgradeRequirements(ResearchJson data)
        {
            var list = new List<UpgradeRequirement>();
            foreach (var req in data.required_upgrades ?? Array.Empty<UpgradeRequirementJson>())
            {
                if (req == null) continue;
                var def = PersistentUpgradeService.All.FirstOrDefault(u => u.id == req.upgrade);
                if (def == null || req.level < 1 || req.level > def.maxLevel)
                {
                    Debug.LogWarning($"[GameDataImporter] ResearchSO '{data.id}'.required_upgrades: " +
                                     $"'{req.upgrade}' level {req.level} is not a shop level; skipped.");
                    continue;
                }
                list.Add(new UpgradeRequirement { upgradeId = req.upgrade, level = req.level });
            }
            return list.ToArray();
        }

        private static ResearchEffect[] ParseResearchEffects(ResearchJson data)
        {
            var list = new List<ResearchEffect>();
            if (data.effects == null) return list.ToArray();
            foreach (var e in data.effects)
            {
                if (e == null) continue;
                if (!Enum.TryParse<ResearchEffectType>(e.type, out var type) ||
                    !Enum.IsDefined(typeof(ResearchEffectType), type))
                {
                    Debug.LogError($"[GameDataImporter] Research '{data.id}': unknown effect type '{e.type}', skipped.");
                    continue;
                }
                list.Add(new ResearchEffect { type = type, value = e.value });
            }
            return list.ToArray();
        }

        private static ResearchSO GenerateResearchPass1(ResearchJson data)
        {
            string path = $"{ResearchDir}/{Sanitize(data.id)}.asset";
            var so = LoadOrCreate<ResearchSO>(path);

            so.id                   = data.id;
            so.displayName          = data.display_name;
            so.description          = data.description;
            so.depthInTree          = data.depth_in_tree;
            so.costBaseCurrency     = data.cost_base_currency;
            so.moneyCost            = data.money_cost;
            so.costPrestigeCurrency = data.cost_prestige_currency;
            so.durationSeconds      = data.duration_seconds;
            so.fieldCooldownMult    = data.field_cooldown_mult;
            so.effects              = ParseResearchEffects(data);
            so.unlocksGridExpansion = data.unlocks_grid_expansion;
            so.resetsOnPrestige     = data.resets_on_prestige;
            so.codexEntry           = data.codex_entry;
            so.block                = data.block ?? "";
            so.treeX                = data.tree_x;
            so.treeY                = data.tree_y;
            so.requiredWorld        = data.required_world ?? "";
            so.world                = data.world ?? "";
            so.track                = ParseResearchTrack(data.track, data.id);
            so.requiredUpgrades     = ParseUpgradeRequirements(data);
            so.introDialogueId      = data.intro_dialogue ?? "";

            if (TryParseEnum<ResearchBranch>(data.branch, $"ResearchSO '{data.id}'.branch", out var branch))
                so.branch = branch;
            so.icon = LoadAssetOrWarn<Sprite>(data.icon_path, $"ResearchSO '{data.id}'.icon");

            EditorUtility.SetDirty(so);
            return so;
        }

        private static void ResolveResearchCrossRefs(ResearchSO so, ResearchJson data,
            Dictionary<string, ItemSO> itemLookup, Dictionary<string, RecipeSO> recipeLookup,
            Dictionary<string, BuildingSO> buildingLookup, Dictionary<string, ResearchSO> researchLookup)
        {
            so.prerequisites    = ResolveArray(data.prerequisites,     researchLookup, $"ResearchSO '{data.id}'.prerequisites");
            so.unlocksItems     = ResolveArray(data.unlocks_items,     itemLookup,     $"ResearchSO '{data.id}'.unlocksItems");
            so.unlocksRecipes   = ResolveArray(data.unlocks_recipes,   recipeLookup,   $"ResearchSO '{data.id}'.unlocksRecipes");
            so.unlocksBuildings = ResolveArray(data.unlocks_buildings, buildingLookup, $"ResearchSO '{data.id}'.unlocksBuildings");
            so.unlocksResearch  = ResolveArray(data.unlocks_research,  researchLookup, $"ResearchSO '{data.id}'.unlocksResearch");
            so.deliveries       = BuildIngredients(data.deliveries,    itemLookup,     $"ResearchSO '{data.id}'.deliveries");
            so.worldDeliveries  = BuildIngredients(data.world_deliveries, itemLookup,  $"ResearchSO '{data.id}'.worldDeliveries");
            so.icon             = PickResearchIcon(so, data, itemLookup, buildingLookup);
            EditorUtility.SetDirty(so);
        }

        // Research tree tiles (p15). Runs in pass 2, after items and buildings have their icons.
        private static HashSet<string> s_renderedItemIcons;

        /// <summary>
        /// The research's tile picture: icon_path; else the "icon" field (item id, building id, asset path, or a file
        /// name in Assets/Art/Icons/Research); else Assets/Art/Icons/Research/{id}.png; else ResearchIcons.DefaultSource
        /// (last unlocked item with a real render, else first unlocked building with an icon). Null = the UI glyph.
        /// </summary>
        private static Sprite PickResearchIcon(ResearchSO so, ResearchJson data,
            Dictionary<string, ItemSO> itemLookup, Dictionary<string, BuildingSO> buildingLookup)
        {
            if (!IsTodo(data.icon_path) && so.icon != null) return so.icon;
            string ctx = $"ResearchSO '{data.id}'.icon";
            if (!string.IsNullOrEmpty(data.icon))
            {
                if (data.icon.StartsWith("Assets/", StringComparison.Ordinal)) return LoadAssetOrWarn<Sprite>(data.icon, ctx);
                if (itemLookup.TryGetValue(data.icon, out var item) && item != null && item.icon != null) return item.icon;
                if (buildingLookup.TryGetValue(data.icon, out var bld) && bld != null && bld.icon != null) return bld.icon;
                var named = AssetDatabase.LoadAssetAtPath<Sprite>($"{ResearchIcons.Dir}/{Sanitize(data.icon)}.png");
                if (named != null) return named;
                GameLogger.Warning($"[GameDataImporter] {ctx}: '{data.icon}' is not an item or building with an icon, nor a sprite; using the default rule.");
            }
            var own = AssetDatabase.LoadAssetAtPath<Sprite>($"{ResearchIcons.Dir}/{Sanitize(data.id)}.png");
            if (own != null) return own;

            if (s_renderedItemIcons == null)
            {
                s_renderedItemIcons = ElementIconGenerator.LoadRenderedIconIds();
                foreach (var id in ParticleIconRenderer.Ids) s_renderedItemIcons.Add(id);
            }
            var items = so.unlocksItems ?? Array.Empty<ItemSO>();
            var buildings = so.unlocksBuildings ?? Array.Empty<BuildingSO>();
            var (kind, pick) = ResearchIcons.DefaultSource(
                items.Where(i => i != null).Select(i => i.id).ToList(),
                // Escaping byproducts (neutrino, gamma photon) are never the picture: Stellar Fusion is its products.
                id => s_renderedItemIcons.Contains(id) && itemLookup.TryGetValue(id, out var it) && it.icon != null && !it.escapesAsEntropy,
                buildings.Where(b => b != null).Select(b => b.id).ToList(),
                id => buildingLookup.TryGetValue(id, out var b) && b.icon != null);
            return kind switch
            {
                ResearchIcons.SourceKind.Item     => itemLookup[pick].icon,
                ResearchIcons.SourceKind.Building => buildingLookup[pick].icon,
                _ => null,
            };
        }

        private static ItemSO GenerateItem(ItemJson data, Dictionary<string, TierSO> tierLookup)
        {
            string path = $"{ItemsDir}/{Sanitize(data.id)}.asset";
            var so = LoadOrCreate<ItemSO>(path);

            so.id                  = data.id;
            so.displayName         = data.display_name;
            so.symbol              = data.symbol;
            so.itemId              = data.item_id;
            so.tier                = data.tier;
            so.atomicNumber        = data.atomic_number;
            so.atomicMass          = data.atomic_mass;
            so.charge              = data.charge;
            so.isRadioactive       = data.is_radioactive;
            so.halfLifeNote        = data.half_life_note;
            so.isFissile           = data.is_fissile;
            so.isHarvested         = data.is_harvested;
            so.isSecondaryParticle = data.is_secondary_particle;
            so.particleUses        = (ParticleUse)data.particle_uses;
            so.codexEntry          = data.codex_entry;
            so.baseSellValue       = data.base_sell_value;
            so.moneyValue          = data.money_value;
            so.crewDepth           = data.crew_depth;
            so.crewHot             = data.crew_hot;
            so.isotopeSellMultiplier = data.isotope_sell_multiplier;
            so.escapesAsEntropy    = data.escapes_as_entropy;

            so.icon = LoadAssetOrWarn<Sprite>(data.icon_path, $"ItemSO '{data.id}'.icon")
                      ?? LoadGeneratedIcon(data.id);

            if (TryParseEnum<ItemCategory>(data.category, $"ItemSO '{data.id}'.category", out var cat))
                so.category = cat;
            if (TryParseEnum<DecayType>(data.decay_type, $"ItemSO '{data.id}'.decayType", out var decay))
                so.decayType = decay;
            so.fieldType = FieldTypes.Normalize(data.field_type);
            so.world     = data.world ?? "";

            if (!string.IsNullOrEmpty(data.tier_ref) && tierLookup.TryGetValue(data.tier_ref, out var tier))
                so.tierData = tier;
            else if (!string.IsNullOrEmpty(data.tier_ref))
                GameLogger.Warning($"[GameDataImporter] ItemSO '{data.id}': tier_ref '{data.tier_ref}' not found.");

            EditorUtility.SetDirty(so);
            return so;
        }

        private static RecipeSO GenerateRecipe(RecipeJson data,
            Dictionary<string, ItemSO> itemLookup, Dictionary<string, ResearchSO> researchLookup)
        {
            string path = $"{RecipesDir}/{Sanitize(data.id)}.asset";
            var so = LoadOrCreate<RecipeSO>(path);

            so.id               = data.id;
            so.displayName      = data.display_name;
            so.methodLabel      = data.method_label ?? "";
            so.crewRole         = data.crew_role ?? "";
            so.crewPower        = data.crew_power;
            so.crewHotInput     = data.crew_hot_input;
            so.recipeId         = data.recipe_id;
            so.tier             = data.tier;
            so.outputQuantity   = data.output_quantity;
            so.baseCraftTime    = data.base_craft_time;
            so.manualCraftTime  = data.manual_craft_time;
            so.collectorSeconds = data.collector_seconds;
            so.atpPerMinute     = data.atp_per_minute;
            so.openingChain     = data.opening_chain;
            so.evolvesFrom       = data.evolves_from ?? "";
            so.evolveGenerations = data.evolve_generations;
            so.stackOf           = data.stack_of ?? "";
            so.minStack          = Mathf.Max(1, data.min_stack);
            so.powerCostIsDynamic = data.power_cost_is_dynamic;
            so.fixedPowerCostEV = data.fixed_power_cost_ev;
            so.canCraftManually = data.can_craft_manually;
            so.knownFromStart   = data.known_from_start;
            so.isSimplified     = data.is_simplified;
            so.simplificationNote = data.simplification_note;
            so.heat               = data.heat;
            so.loopEntropy        = data.loop_entropy;

            if (TryParseEnum<RecipeCategory>(data.category, $"RecipeSO '{data.id}'.category", out var cat))
                so.category = cat;

            so.outputItem        = ResolveRef(data.output_item,        itemLookup,     $"RecipeSO '{data.id}'.outputItem");
            so.inputs            = BuildIngredients(data.inputs,        itemLookup,     $"RecipeSO '{data.id}'");
            so.byproducts        = BuildIngredients(data.byproducts,    itemLookup,     $"RecipeSO '{data.id}' byproducts");
            so.neutronAdjustment = ResolveArray(data.neutron_adjustment, itemLookup,    $"RecipeSO '{data.id}'.neutronAdjustment");
            so.requiredResearch  = ResolveRef(data.required_research,   researchLookup, $"RecipeSO '{data.id}'.requiredResearch");
            so.unlocksResearch   = ResolveRef(data.unlocks_research,    researchLookup, $"RecipeSO '{data.id}'.unlocksResearch");

            EditorUtility.SetDirty(so);
            return so;
        }

        private static BuildingSO GenerateBuilding(BuildingJson data,
            Dictionary<string, RecipeSO> recipeLookup, Dictionary<string, ResearchSO> researchLookup)
        {
            string path = $"{BuildingsDir}/{Sanitize(data.id)}.asset";
            var so = LoadOrCreate<BuildingSO>(path);

            so.id                  = data.id;
            so.displayName         = data.display_name;
            so.description         = data.description;
            so.buildingId          = data.building_id;
            so.tier                = data.tier;
            so.isObsoleteable      = data.is_obsoleteable;
            so.obsoleteCondition   = data.obsolete_condition;
            so.obsoletedByResearch = data.obsoleted_by_research;
            so.requiresPower       = data.requires_power;
            so.isPowerSource       = data.is_power_source;
            so.basePowerCostEV     = data.base_power_cost_ev;
            so.powerCostIsDynamic  = data.power_cost_is_dynamic;
            so.baseOutputEV        = data.base_output_ev;
            so.reachTiles          = data.reach_tiles;
            so.atpPerCraft         = data.atp_per_craft;
            so.influenceRadiusTiles= data.influence_radius_tiles;
            so.linkRadiusTiles     = data.link_radius_tiles;
            so.baseOutputRate      = data.base_output_rate;
            so.inputSlotCount      = data.input_slot_count;
            so.inputSlotLabels     = data.input_slot_labels ?? Array.Empty<string>();
            so.isEntropySink       = data.is_entropy_sink;
            so.isPlacedSink        = data.is_placed_sink;
            so.isSpring            = data.is_spring;
            so.streamFlow          = data.stream_flow;
            so.flowDraw            = data.flow_draw;
            so.world               = data.world ?? "";
            so.isItemFilter        = data.is_item_filter;
            so.isStorage           = data.is_storage;
            so.assignableOutputs   = data.assignable_outputs;
            so.recipeModeLabels    = data.recipe_mode_labels;
            so.recipeModePrefixes  = data.recipe_mode_prefixes;
            so.entropyCost                = data.entropy_cost;
            so.moneyCost                  = data.money_cost;
            so.crewRole                   = data.crew_role ?? "";
            so.baseOnly                   = data.base_only;
            so.onePerWorld                = data.one_per_world;
            so.baseMaxOutputItems         = data.base_max_output_items;
            so.baseMaxInputItemsPerSlot   = data.base_max_input_items_per_slot;
            so.availableFromStart         = data.available_from_start;
            so.tutorialNote        = data.tutorial_note;
            so.collectsDecayParticles = data.collects_decay_particles;
            so.decayCollectionRate = data.decay_collection_rate;
            so.codexEntry          = data.codex_entry;
            so.hasSpecialUpgrade   = data.has_special_upgrade;

            so.icon   = LoadAssetOrWarn<Sprite>(data.icon_path,    $"BuildingSO '{data.id}'.icon")
                        ?? LoadBuildingIcon(data.id);
            so.prefab = LoadAssetOrWarn<GameObject>(data.prefab_path, $"BuildingSO '{data.id}'.prefab");

            if (TryParseEnum<BuildingCategory>(data.category, $"BuildingSO '{data.id}'.category", out var cat))
                so.category = cat;
            if (TryParseEnum<PlacementRule>(data.placement_rule, $"BuildingSO '{data.id}'.placementRule", out var pr))
                so.placementRule = pr;

            if (data.footprint?.Length >= 2)
                so.footprint = new Vector2Int(data.footprint[0], data.footprint[1]);

            so.structureKind = BuildingStructureKind.None;
            if (!string.IsNullOrEmpty(data.structure_kind) &&
                TryParseEnum<BuildingStructureKind>(data.structure_kind, $"BuildingSO '{data.id}'.structureKind", out var sk))
                so.structureKind = sk;

            so.compatibleAdjacentCategories = ParseEnumArray<BuildingCategory>(
                data.compatible_adjacent_categories, $"BuildingSO '{data.id}'.compatibleAdjacentCategories");
            so.compatibleFields = data.compatible_fields ?? System.Array.Empty<string>();
            so.fieldLayout = data.field_layout ?? System.Array.Empty<string>();

            so.stackCap = data.stack_cap;
            so.stackEffect = default;
            if (!string.IsNullOrEmpty(data.stack_effect) &&
                TryParseEnum<ResearchEffectType>(data.stack_effect, $"BuildingSO '{data.id}'.stackEffect", out var se))
                so.stackEffect = se;
            so.stackEfficiencyLevels = data.stack_efficiency_levels == null
                ? System.Array.Empty<BuildingStackEfficiencyLevel>()
                : data.stack_efficiency_levels.ConvertAll(x => new BuildingStackEfficiencyLevel
                    { level = x.level, factor = x.factor, costBaseCurrency = x.cost_base_currency }).ToArray();

            if (data.upgrade_levels != null)
            {
                so.upgradeLevels = new BuildingUpgradeLevel[data.upgrade_levels.Count];
                for (int i = 0; i < data.upgrade_levels.Count; i++)
                {
                    var ul = data.upgrade_levels[i];
                    so.upgradeLevels[i] = new BuildingUpgradeLevel
                    {
                        level                = ul.level,
                        outputRate           = ul.output_rate,
                        powerCostEV          = ul.power_cost_ev,
                        outputEV             = ul.output_ev,
                        influenceRadiusTiles = ul.influence_radius_tiles,
                        linkRadiusTiles      = ul.link_radius_tiles,
                        costBaseCurrency     = ul.cost_base_currency,
                        costPrestigeCurrency = ul.cost_prestige_currency
                    };
                }
            }

            if (data.storage_upgrade_levels != null)
            {
                so.storageUpgradeLevels = new BuildingStorageUpgradeLevel[data.storage_upgrade_levels.Count];
                for (int i = 0; i < data.storage_upgrade_levels.Count; i++)
                {
                    var sl = data.storage_upgrade_levels[i];
                    so.storageUpgradeLevels[i] = new BuildingStorageUpgradeLevel
                    {
                        level                = sl.level,
                        maxOutputItems       = sl.max_output_items,
                        costBaseCurrency     = sl.cost_base_currency,
                        costPrestigeCurrency = sl.cost_prestige_currency
                    };
                }
            }

            if (data.input_upgrade_levels != null)
            {
                so.inputUpgradeLevels = new BuildingInputUpgradeLevel[data.input_upgrade_levels.Count];
                for (int i = 0; i < data.input_upgrade_levels.Count; i++)
                {
                    var il = data.input_upgrade_levels[i];
                    so.inputUpgradeLevels[i] = new BuildingInputUpgradeLevel
                    {
                        level                = il.level,
                        maxInputItems        = il.max_input_items,
                        costBaseCurrency     = il.cost_base_currency,
                        costPrestigeCurrency = il.cost_prestige_currency
                    };
                }
            }

            if (data.ports != null)
            {
                so.ports = new BuildingPort[data.ports.Count];
                for (int i = 0; i < data.ports.Count; i++)
                {
                    var pd   = data.ports[i];
                    var port = new BuildingPort();
                    if (TryParseEnum<PortType>(pd.port_type, $"BuildingSO '{data.id}' port[{i}]", out var portType))
                        port.portType = portType;
                    if (pd.local_cell?.Length >= 2)
                        port.localCell = new Vector2Int(pd.local_cell[0], pd.local_cell[1]);
                    if (TryParseEnum<OutputDirection>(pd.local_facing, $"BuildingSO '{data.id}' port[{i}]", out var facing))
                        port.localFacing = facing;
                    so.ports[i] = port;
                }
            }

            so.supportedRecipes = ResolveArray(data.supported_recipes, recipeLookup,   $"BuildingSO '{data.id}'.supportedRecipes");
            so.requiredResearch = ResolveRef(data.required_research,   researchLookup, $"BuildingSO '{data.id}'.requiredResearch");

            EditorUtility.SetDirty(so);
            return so;
        }

        private static FieldSO GenerateField(FieldJson data, Dictionary<string, ItemSO> itemLookup)
        {
            string path = $"{FieldsDir}/{Sanitize(data.id)}.asset";
            var so = LoadOrCreate<FieldSO>(path);

            so.id            = data.id;
            so.displayName   = data.display_name;
            so.tapCooldownSeconds = data.tap_cooldown_seconds;
            so.codexEntry    = data.codex_entry;

            so.world                  = data.world ?? "";
            so.purchaseResearchId     = data.purchase_research ?? "";
            so.purchaseCostBase       = data.purchase_cost_base;
            so.purchaseCostMultiplier = data.purchase_cost_multiplier;
            so.purchaseGroupSize      = Mathf.Max(1, data.purchase_group_size);

            so.fieldType = FieldTypes.Normalize(data.field_type);
            if (ColorUtility.TryParseHtmlString(data.field_color, out var color))
                so.fieldColor = color;
            so.fieldIcon = LoadAssetOrWarn<Sprite>(data.field_icon_path, $"FieldSO '{data.id}'.fieldIcon");

            if (data.drops != null)
            {
                so.drops.Clear();
                foreach (var drop in data.drops)
                    so.drops.Add(new FieldDropEntry
                    {
                        weight = drop.weight,
                        item   = ResolveRef(drop.item, itemLookup, $"FieldSO '{data.id}' drop '{drop.item}'")
                    });
            }

            EditorUtility.SetDirty(so);
            return so;
        }

        private static SiteSO GenerateSite(SiteJson data, Dictionary<string, FieldSO> fieldLookup)
        {
            string path = $"{SitesDir}/{Sanitize(data.id)}.asset";
            var so = LoadOrCreate<SiteSO>(path);

            so.id          = data.id;
            so.displayName = data.display_name;
            so.unlockCost  = data.unlock_cost;
            so.retired     = data.retired;

            so.fieldOverrides.Clear();
            if (data.field_overrides != null)
                foreach (var ov in data.field_overrides)
                    so.fieldOverrides.Add(new SiteFieldOverride
                    {
                        field             = ResolveRef(ov.field, fieldLookup, $"SiteSO '{data.id}' field_override '{ov.field}'"),
                        densityMultiplier = ov.density_multiplier
                    });

            so.baseFields.Clear();
            if (data.base_fields != null)
                foreach (var bf in data.base_fields)
                    so.baseFields.Add(new SiteBaseField
                    {
                        field = ResolveRef(bf.field, fieldLookup, $"SiteSO '{data.id}' base_field '{bf.field}'"),
                        x     = bf.x,
                        y     = bf.y
                    });

            so.baseBuildings.Clear();
            if (data.base_buildings != null)
                foreach (var bb in data.base_buildings)
                    if (!string.IsNullOrEmpty(bb.building))
                        so.baseBuildings.Add(new SiteBaseBuilding { buildingId = bb.building, x = bb.x, y = bb.y });

            so.hasCrewSpawn = data.crew_spawn != null && data.crew_spawn.x >= 0 && data.crew_spawn.y >= 0;
            so.crewSpawn    = so.hasCrewSpawn ? new Vector2Int(data.crew_spawn.x, data.crew_spawn.y) : Vector2Int.zero;

            so.startingBuildings.Clear();
            if (data.starting_buildings != null)
                foreach (var sb in data.starting_buildings)
                    if (!string.IsNullOrEmpty(sb.building))
                        so.startingBuildings.Add(new SiteStartingBuilding
                            { buildingId = sb.building, x = sb.x, y = sb.y, rotation = sb.rotation });

            EditorUtility.SetDirty(so);
            return so;
        }

        private static void GenerateSiteDatabase(List<SiteJson> sites,
            Dictionary<string, SiteSO> siteLookup)
        {
            EnsureDirectory(ResourcesDir);
            string path = $"{ResourcesDir}/SiteDatabase.asset";
            var db = LoadOrCreate<SiteDatabaseSO>(path);

            var list = new System.Collections.Generic.List<SiteSO>(sites.Count);
            foreach (var s in sites)
                if (siteLookup.TryGetValue(s.id, out var so))
                    list.Add(so);

            db.allSites = list.ToArray();
            EditorUtility.SetDirty(db);
        }

        private static WorldSO GenerateWorld(WorldJson data,
            Dictionary<string, SiteSO> siteLookup, HashSet<string> validPrereqIds)
        {
            string path = $"{WorldsDir}/{Sanitize(data.id)}.asset";
            var so = LoadOrCreate<WorldSO>(path);

            so.id          = data.id;
            so.displayName = data.display_name;
            so.unlockCost  = data.unlock_cost;

            so.unlockByTasks   = data.unlock_by_tasks;
            so.streamTransport = data.stream_transport;
            so.livingWorld     = data.living_world;
            so.prereqUnlockIds = new List<string>(data.prereq_unlock_ids ?? new List<string>());
            foreach (var pid in so.prereqUnlockIds)
                if (!string.IsNullOrEmpty(pid) && !validPrereqIds.Contains(pid))
                    GameLogger.Warning($"[GameDataImporter] WorldSO '{data.id}' prereq_unlock_id '{pid}' " +
                                       "matches no research or item id.");

            so.siteIds = new List<string>(data.site_ids ?? new List<string>());
            foreach (var sid in so.siteIds)
                if (!string.IsNullOrEmpty(sid) && !siteLookup.ContainsKey(sid))
                    GameLogger.Warning($"[GameDataImporter] WorldSO '{data.id}' site_id '{sid}' matches no site.");

            // Phase 5: per-world map theme. Empty/invalid hex keeps the WorldTheme default (Physics look).
            so.theme ??= new WorldTheme();
            if (data.theme != null)
            {
                if (ColorUtility.TryParseHtmlString(data.theme.background_color, out var bg))   so.theme.backgroundColor = bg;
                if (ColorUtility.TryParseHtmlString(data.theme.tile_color, out var tile))       so.theme.tileColor       = tile;
                if (ColorUtility.TryParseHtmlString(data.theme.field_tint, out var tint))       so.theme.fieldTint       = tint;
                so.theme.backdrop = data.theme.backdrop?.Trim() ?? "";
            }

            EditorUtility.SetDirty(so);
            return so;
        }

        private static void GenerateCycleDatabase(List<CycleJson> cycles, Dictionary<string, RecipeSO> recipeLookup,
            Dictionary<string, ItemSO> itemLookup, Dictionary<string, ResearchSO> researchLookup)
        {
            EnsureDirectory(ResourcesDir);
            var db = LoadOrCreate<CycleDatabaseSO>($"{ResourcesDir}/CycleDatabase.asset");
            var list = new List<CycleDef>();
            foreach (var c in cycles)
            {
                if (c == null || string.IsNullOrEmpty(c.id)) continue;
                if (!string.IsNullOrEmpty(c.research) && !researchLookup.ContainsKey(c.research))
                    GameLogger.Warning($"[GameDataImporter] cycle '{c.id}': research '{c.research}' not found.");
                var steps = new List<CycleStep>();
                foreach (var s in c.steps ?? new List<CycleStepJson>())
                {
                    if (!recipeLookup.TryGetValue(s.recipe ?? "", out var r))
                    { GameLogger.Warning($"[GameDataImporter] cycle '{c.id}': recipe '{s.recipe}' not found."); continue; }
                    string building = r.validBuildings != null && r.validBuildings.Length > 0 && r.validBuildings[0] != null
                        ? r.validBuildings[0].displayName : "";
                    steps.Add(new CycleStep { recipe = s.recipe, recipeId = r.recipeId, craftsPerLoop = Mathf.Max(1, s.crafts_per_loop),
                                              displayName = r.displayName, building = building });
                }
                var targets = new List<CycleTarget>();
                foreach (var t in c.loop_target ?? new List<CycleTargetJson>())
                {
                    if (!itemLookup.TryGetValue(t.item ?? "", out var it))
                    { GameLogger.Warning($"[GameDataImporter] cycle '{c.id}': item '{t.item}' not found."); continue; }
                    targets.Add(new CycleTarget { item = t.item, itemId = it.itemId, quantity = Mathf.Max(1, t.quantity) });
                }
                list.Add(new CycleDef
                {
                    id = c.id, displayName = c.display_name, description = c.description, research = c.research,
                    steps = steps.ToArray(), loopTarget = targets.ToArray()
                });
            }
            db.cycles = list.ToArray();
            EditorUtility.SetDirty(db);
        }

        private static void GenerateWorldDatabase(List<WorldJson> worlds,
            Dictionary<string, WorldSO> worldLookup)
        {
            EnsureDirectory(ResourcesDir);
            string path = $"{ResourcesDir}/WorldDatabase.asset";
            var db = LoadOrCreate<WorldDatabaseSO>(path);

            var list = new List<WorldSO>(worlds.Count);
            foreach (var w in worlds)
                if (worldLookup.TryGetValue(w.id, out var so))
                    list.Add(so);

            db.allWorlds = list.ToArray();
            EditorUtility.SetDirty(db);
        }

        private static void GenerateRecipeDatabase(List<RecipeJson> recipes,
            Dictionary<string, RecipeSO> recipeLookup)
        {
            EnsureDirectory(ResourcesDir);
            string path = $"{ResourcesDir}/RecipeDatabase.asset";
            var db = LoadOrCreate<RecipeDatabaseSO>(path);

            var list = new List<RecipeSO>(recipes.Count);
            foreach (var r in recipes)
                if (recipeLookup.TryGetValue(r.id, out var so))
                    list.Add(so);

            db.allRecipes = list.ToArray();
            EditorUtility.SetDirty(db);
        }

        private static void GenerateBuildingDatabase(List<BuildingJson> buildings,
            Dictionary<string, BuildingSO> buildingLookup)
        {
            EnsureDirectory(ResourcesDir);
            string path = $"{ResourcesDir}/BuildingDatabase.asset";
            var db = LoadOrCreate<BuildingDatabaseSO>(path);

            var list = new System.Collections.Generic.List<BuildingSO>(buildings.Count);
            foreach (var b in buildings)
                if (buildingLookup.TryGetValue(b.id, out var so))
                    list.Add(so);

            db.allBuildings = list.ToArray();
            EditorUtility.SetDirty(db);
        }

        private static void GenerateDialogueDatabase(List<DialogueJson> dialogues,
            Dictionary<string, DialogueSO> dialogueLookup)
        {
            EnsureDirectory(ResourcesDir);
            string path = $"{ResourcesDir}/DialogueDatabase.asset";
            var db = LoadOrCreate<DialogueDatabaseSO>(path);

            var list = new List<DialogueDatabaseSO.Entry>(dialogues?.Count ?? 0);
            if (dialogues != null)
                foreach (var d in dialogues)
                    if (!string.IsNullOrEmpty(d.id) && dialogueLookup.TryGetValue(d.id, out var so))
                        list.Add(new DialogueDatabaseSO.Entry { id = d.id, dialogue = so });

            db.entries = list.ToArray();
            EditorUtility.SetDirty(db);
        }

        private static DialogueSO GenerateDialogue(DialogueJson data)
        {
            string path = $"{DialogueDir}/{Sanitize(data.id)}.asset";
            var so = LoadOrCreate<DialogueSO>(path);

            if (data.lines != null)
            {
                so.lines = new DialogueLine[data.lines.Count];
                for (int i = 0; i < data.lines.Count; i++)
                {
                    var ld = data.lines[i];
                    so.lines[i] = new DialogueLine
                    {
                        speakerName     = ld.speaker_name,
                        text            = IsTodo(ld.text) ? "" : ld.text,
                        portrait        = LoadAssetOrWarn<Sprite>(ld.portrait_path, $"DialogueSO '{data.id}' line[{i}]"),
                        pauseGame       = ld.pause_game,
                        highlightTarget = ld.highlight_target ?? "",
                        action          = ld.action ?? ""
                    };
                }
            }

            EditorUtility.SetDirty(so);
            return so;
        }

        private static TutorialFlowSO GenerateTutorialFlow(List<TutorialStepJson> steps,
            Dictionary<string, DialogueSO> dialogueLookup,
            Dictionary<string, BuildingSO> buildingLookup,
            string path = null, string worldId = "", string completionMessage = "")
        {
            if (steps == null || steps.Count == 0) return null;

            path ??= $"{TutorialDir}/tutorial_flow.asset";
            var so = LoadOrCreate<TutorialFlowSO>(path);
            so.worldId           = worldId ?? "";
            so.completionMessage = completionMessage ?? "";

            var realSteps = steps.FindAll(s => !string.IsNullOrEmpty(s.id));
            so.steps = new TutorialStepDef[realSteps.Count];
            for (int i = 0; i < realSteps.Count; i++)
            {
                var s = realSteps[i];
                var def = new TutorialStepDef
                {
                    id        = s.id,
                    hintText  = s.hint,
                    isSubstep = s.is_substep,
                    rewardEntropy = s.reward_entropy,
                    crewSites     = s.crew_sites,
                    rewardItems   = (s.reward_items ?? new()).ConvertAll(r => new ItemCountReq { itemId = r.item_id, quantity = r.quantity }),
                };

                // Advance condition
                if (s.advance_condition != null)
                {
                    def.advanceCondition = new TutorialConditionDef
                    {
                        anyOf        = s.advance_condition.any_of,
                        uiEventId    = s.advance_condition.ui_event_id  ?? "",
                        researchId   = s.advance_condition.research_id  ?? "",
                        minCount     = s.advance_condition.min_count,
                        minLevel     = s.advance_condition.min_level,
                        fieldId      = s.advance_condition.field_id     ?? "",
                        recipeId     = s.advance_condition.recipe_id,
                        cycleId      = s.advance_condition.cycle_id     ?? "",
                        buildingType = -1,
                    };
                    if (!string.IsNullOrEmpty(s.advance_condition.cell))
                    {
                        var xy = s.advance_condition.cell.Split(',');
                        if (xy.Length == 2 && int.TryParse(xy[0], out int cx) && int.TryParse(xy[1], out int cy))
                        {
                            def.advanceCondition.requireCell = true;
                            def.advanceCondition.cell        = new Vector2Int(cx, cy);
                        }
                        else GameLogger.Warning($"[GameDataImporter] TutorialStep '{s.id}': bad cell '{s.advance_condition.cell}' (want \"x,y\").");
                    }
                    if (TryParseEnum<ConditionType>(s.advance_condition.type,
                            $"TutorialStep '{s.id}'.advance_condition.type", out var ct))
                        def.advanceCondition.type = ct;

                    // UiEvent steps advance in TutorialOverlayController, which never pays the reward.
                    if (s.reward_entropy > 0 && def.advanceCondition.type == ConditionType.UiEvent)
                        GameLogger.Warning($"[GameDataImporter] TutorialStep '{s.id}': reward_entropy " +
                            "is ignored on a UiEvent step; put it on a state-driven step.");

                    // Resolve BuildingMin's building_id string to the int BuildingType so the
                    // ECS system can filter the count. Empty/unknown id leaves buildingType at
                    // -1 (count all buildings).
                    if (!string.IsNullOrEmpty(s.advance_condition.building_id))
                    {
                        if (buildingLookup.TryGetValue(s.advance_condition.building_id, out var bso))
                        {
                            def.advanceCondition.buildingType          = bso.buildingId;
                            def.advanceCondition.buildingIsEntropySink = bso.isEntropySink;
                        }
                        else
                            GameLogger.Warning($"[GameDataImporter] TutorialStep '{s.id}': " +
                                $"advance_condition.building_id '{s.advance_condition.building_id}' not found.");
                    }

                    // ConveyorLinked's source building (empty = any building).
                    if (!string.IsNullOrEmpty(s.advance_condition.from_building_id))
                    {
                        if (buildingLookup.TryGetValue(s.advance_condition.from_building_id, out var fso))
                            def.advanceCondition.fromBuildingType = fso.buildingId;
                        else
                            GameLogger.Warning($"[GameDataImporter] TutorialStep '{s.id}': " +
                                $"advance_condition.from_building_id '{s.advance_condition.from_building_id}' not found.");
                    }

                    if (s.advance_condition.items != null && s.advance_condition.items.Count > 0)
                    {
                        def.advanceCondition.items = new System.Collections.Generic.List<ItemCountReq>(
                            s.advance_condition.items.Count);
                        foreach (var r in s.advance_condition.items)
                            def.advanceCondition.items.Add(new ItemCountReq
                                { itemId = r.item_id, quantity = r.quantity });
                    }
                }

                // Skip condition
                if (s.skip_condition != null && !string.IsNullOrEmpty(s.skip_condition.research_id))
                {
                    def.skipCondition = new TutorialSkipDef
                    {
                        researchId = s.skip_condition.research_id,
                        skipToId   = s.skip_condition.skip_to_id ?? ""
                    };
                }

                // On-enter actions
                if (s.on_enter != null)
                {
                    def.onEnter = new TutorialOnEnter
                    {
                        highlightTarget       = s.on_enter.highlight_target ?? "",
                        blockCollection       = s.on_enter.block_collection,
                        pulseButtonId         = s.on_enter.pulse_button_id  ?? "",
                        demonHighlightItemIds = s.on_enter.demon_highlight_item_ids,
                    };

                    if (TryParseEnum<HighlightMode>(s.on_enter.highlight_mode,
                            $"TutorialStep '{s.id}'.on_enter.highlight_mode", out var hm))
                        def.onEnter.highlightMode = hm;

                    def.onEnter.collectionFilter = FieldTypes.Normalize(s.on_enter.collection_filter);

                    if (TryParseEnum<BuildingInteractionGate>(s.on_enter.building_interaction_gate,
                            $"TutorialStep '{s.id}'.on_enter.building_interaction_gate", out var big))
                        def.onEnter.buildingInteractionGate = big;

                    if (s.on_enter.locked_messages is { Count: > 0 })
                    {
                        def.onEnter.lockedMessages = new InteractableMessage[s.on_enter.locked_messages.Count];
                        for (int m = 0; m < s.on_enter.locked_messages.Count; m++)
                        {
                            var lm = s.on_enter.locked_messages[m];
                            def.onEnter.lockedMessages[m] = new InteractableMessage
                            {
                                triggerId = lm.trigger_id ?? "",
                                message   = lm.message    ?? "",
                                icon      = string.IsNullOrEmpty(lm.icon) ? "⚠" : lm.icon,
                                modifier  = lm.modifier   ?? "warning"
                            };
                        }
                    }
                    else
                    {
                        def.onEnter.lockedMessages = System.Array.Empty<InteractableMessage>();
                    }

                    if (!string.IsNullOrEmpty(s.on_enter.dialogue_id))
                    {
                        if (dialogueLookup.TryGetValue(s.on_enter.dialogue_id, out var dlg))
                            def.onEnter.dialogue = dlg;
                        else
                            GameLogger.Warning($"[GameDataImporter] TutorialStep '{s.id}': " +
                                             $"dialogue_id '{s.on_enter.dialogue_id}' not found.");
                    }

                }
                else
                {
                    def.onEnter = new TutorialOnEnter();
                }

                def.lockedResearchIds = s.locked_research_ids ?? System.Array.Empty<string>();

                so.steps[i] = def;
            }

            EditorUtility.SetDirty(so);
            return so;
        }

        private static void GenerateDailyContent(List<DailyRewardJson> rewards)
        {
            EnsureDirectory(ResourcesDir);
            string path = $"{ResourcesDir}/DailyContent.asset";
            var so = LoadOrCreate<DailyContentSO>(path);

            var rewardList = new List<DailyRewardEntry>(rewards?.Count ?? 0);
            if (rewards != null)
                foreach (var r in rewards)
                    rewardList.Add(new DailyRewardEntry
                    {
                        day              = r.day,
                        crystals         = r.crystals,
                        entropy          = r.entropy,
                        entropyMinutes   = r.entropy_minutes,
                        prestigeCurrency = r.prestige_currency
                    });
            rewardList.Sort((a, b) => a.day.CompareTo(b.day)); // index by 0-based streak
            so.loginRewards = rewardList.ToArray();

            EditorUtility.SetDirty(so);
        }

        private static void GenerateWorldTasks(WorldTasksJson data, Dictionary<string, ItemSO> itemLookup,
            string dir = null, string fileName = "WorldTasks")
        {
            if (data == null || string.IsNullOrEmpty(data.world)) return;

            dir ??= ResourcesDir;
            EnsureDirectory(dir);
            var so = LoadOrCreate<WorldTaskSO>($"{dir}/{fileName}.asset");
            so.worldId     = data.world;
            so.deliverIn   = string.IsNullOrEmpty(data.deliver_in) ? WorldGate.Physics : data.deliver_in;
            so.displayName = data.display_name;

            var stages = data.stages ?? new List<WorldTaskStageJson>();
            so.stages = new WorldTaskStage[stages.Count];
            for (int i = 0; i < stages.Count; i++)
            {
                var sd    = stages[i];
                var costs = sd.items ?? new List<StageCostJson>();
                var items = new ItemSO[costs.Count];
                var qtys  = new int[costs.Count];
                for (int c = 0; c < costs.Count; c++)
                {
                    items[c] = ResolveRef(costs[c].item, itemLookup, $"World task stage '{sd.id}' items[{c}]");
                    qtys[c]  = costs[c].quantity;
                }
                so.stages[i] = new WorldTaskStage
                {
                    id          = sd.id,
                    displayName = sd.display_name,
                    description = sd.description,
                    items       = items,
                    quantities  = qtys,
                    dialogueId  = sd.dialogue ?? "",
                };
            }

            EditorUtility.SetDirty(so);
        }

        private static void GenerateMegastructure(MegastructureJson data,
            Dictionary<string, ItemSO> itemLookup)
        {
            if (data == null || string.IsNullOrEmpty(data.id)) return;

            EnsureDirectory(ResourcesDir);
            string path = $"{ResourcesDir}/Megastructure.asset";
            var so = LoadOrCreate<MegastructureSO>(path);

            so.id               = data.id;
            so.displayName      = data.display_name;
            so.requiredResearch = data.required_research;

            var stages = data.stages ?? new List<MegastructureStageJson>();
            so.stages = new MegastructureStage[stages.Count];
            for (int i = 0; i < stages.Count; i++)
            {
                var sd    = stages[i];
                var costs = sd.costs ?? new List<StageCostJson>();
                var items = new ItemSO[costs.Count];
                var qtys  = new int[costs.Count];
                for (int c = 0; c < costs.Count; c++)
                {
                    items[c] = ResolveRef(costs[c].item, itemLookup, $"Megastructure stage '{sd.id}' cost[{c}]");
                    qtys[c]  = costs[c].quantity;
                }

                var stage = new MegastructureStage
                {
                    id             = sd.id,
                    displayName    = sd.display_name,
                    costItems      = items,
                    costQuantities = qtys,
                    rewardValue    = sd.reward_value,
                };
                if (TryParseEnum<MegastructureRewardType>(sd.reward_type,
                        $"Megastructure stage '{sd.id}'.rewardType", out var rt))
                    stage.rewardType = rt;

                so.stages[i] = stage;
            }

            EditorUtility.SetDirty(so);
        }

        private static void GenerateResearchDatabase(List<ResearchJson> research, List<ResearchBlockJson> blocks,
            Dictionary<string, ResearchSO> researchLookup)
        {
            EnsureDirectory(ResourcesDir);
            string path = $"{ResourcesDir}/ResearchDatabase.asset";
            var db = LoadOrCreate<ResearchDatabaseSO>(path);

            var list = new System.Collections.Generic.List<ResearchSO>(research.Count);
            foreach (var r in research)
                if (researchLookup.TryGetValue(r.id, out var so))
                    list.Add(so);

            db.allResearch = list.ToArray();
            db.blocks = (blocks ?? new List<ResearchBlockJson>())
                .OrderBy(b => b.order)
                .Select(b => new ResearchBlock
                {
                    id = b.id, displayName = b.name, order = b.order, targetHours = b.target_hours, anchor = b.anchor,
                    description = b.description,
                    startPrestigeCount          = b.start_prestige_count,
                    startPrestigeCurrencyEarned = b.start_prestige_currency_earned,
                    startEntropy                = b.start_entropy,
                    startPermanentUpgrades      = b.start_permanent_upgrades ?? System.Array.Empty<string>(),
                    startSites                  = b.start_sites ?? System.Array.Empty<string>(),
                })
                .ToArray();
            EditorUtility.SetDirty(db);
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        internal static T LoadOrCreate<T>(string assetPath) where T : ScriptableObject
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(assetPath);
            if (existing != null) return existing;
            var so = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(so, assetPath);
            return so;
        }

        private static T LoadAssetOrWarn<T>(string path, string context) where T : UnityEngine.Object
        {
            if (IsTodo(path)) return null;
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset == null)
                GameLogger.Warning($"[GameDataImporter] {context}: could not load {typeof(T).Name} at '{path}'");
            return asset;
        }

        private static T ResolveRef<T>(string id, Dictionary<string, T> lookup, string context)
            where T : UnityEngine.Object
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (lookup.TryGetValue(id, out var result)) return result;
            GameLogger.Warning($"[GameDataImporter] {context}: ID '{id}' not found.");
            return null;
        }

        private static T[] ResolveArray<T>(string[] ids, Dictionary<string, T> lookup, string context)
            where T : UnityEngine.Object
        {
            if (ids == null || ids.Length == 0) return Array.Empty<T>();
            var list = new List<T>(ids.Length);
            foreach (var id in ids)
            {
                if (string.IsNullOrEmpty(id)) continue;
                if (lookup.TryGetValue(id, out var item)) list.Add(item);
                else GameLogger.Warning($"[GameDataImporter] {context}: ID '{id}' not found.");
            }
            return list.ToArray();
        }

        private static RecipeIngredient[] BuildIngredients(List<RecipeIngredientJson> inputs,
            Dictionary<string, ItemSO> itemLookup, string context)
        {
            if (inputs == null || inputs.Count == 0) return Array.Empty<RecipeIngredient>();
            var result = new RecipeIngredient[inputs.Count];
            for (int i = 0; i < inputs.Count; i++)
                result[i] = new RecipeIngredient
                {
                    item     = ResolveRef(inputs[i].item, itemLookup, $"{context} input[{i}]"),
                    quantity = inputs[i].quantity
                };
            return result;
        }

        private static bool TryParseEnum<TEnum>(string value, string context, out TEnum result)
            where TEnum : struct, Enum
        {
            if (string.IsNullOrEmpty(value)) { result = default; return false; }
            if (Enum.TryParse<TEnum>(value, ignoreCase: true, out result)) return true;
            GameLogger.Warning($"[GameDataImporter] {context}: could not parse '{value}' as {typeof(TEnum).Name}.");
            result = default;
            return false;
        }

        private static TEnum[] ParseEnumArray<TEnum>(string[] values, string context)
            where TEnum : struct, Enum
        {
            if (values == null || values.Length == 0) return Array.Empty<TEnum>();
            var list = new List<TEnum>(values.Length);
            foreach (var v in values)
                if (TryParseEnum<TEnum>(v, context, out var e)) list.Add(e);
            return list.ToArray();
        }

        private static void EnsureDirectory(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            string folder = Path.GetFileName(path);
            if (!string.IsNullOrEmpty(parent) && !string.IsNullOrEmpty(folder))
                AssetDatabase.CreateFolder(parent, folder);
        }

        internal static string Sanitize(string name) =>
            name.Replace(" ", "_").Replace("/", "-").Replace("\\", "-");

        internal static bool IsTodo(string value) =>
            string.IsNullOrEmpty(value) || value.Equals("TODO", StringComparison.OrdinalIgnoreCase);

        // Convention fallback: when an item's icon_path is still "TODO", pick up a tile
        // sprite generated by ElementIconGenerator at Assets/Art/Icons/Elements/{id}.png.
        // Durable across re-imports without editing the hand-maintained game_data.json.
        internal const string GeneratedIconsDir = "Assets/Art/Icons/Elements";

        // Same convention for buildings: a render from BuildingIconRenderer at Assets/Art/Icons/Buildings/{id}.png (#487).
        internal const string BuildingIconsDir = "Assets/Art/Icons/Buildings";

        private static Sprite LoadBuildingIcon(string id) =>
            string.IsNullOrEmpty(id)
                ? null
                : AssetDatabase.LoadAssetAtPath<Sprite>($"{BuildingIconsDir}/{Sanitize(id)}.png");

        private static Sprite LoadGeneratedIcon(string id) =>
            string.IsNullOrEmpty(id)
                ? null
                : AssetDatabase.LoadAssetAtPath<Sprite>($"{GeneratedIconsDir}/{Sanitize(id)}.png");
    }
}
