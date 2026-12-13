using System;
using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Reads a saved crew-world grid into <see cref="CrewIdleAnalyzer"/>'s input and runs it (C9). The Unity-side half of the crew
    /// idle snapshot: <see cref="GridSaveService.BuildSiteSnapshot"/> calls <see cref="Build"/> for the crew world.
    /// </summary>
    public static class CrewIdleBuilder
    {
        /// <summary>The snapshot of one saved crew grid at today's multipliers.</summary>
        public static IdleCollectionSnapshot Build(SaveData save, GridSaveData grid,
                                                   Func<int, (BuildingSO building, RecipeSO recipe)> lookup,
                                                   float globalSpeed, float outputMult, string timestampUtc)
        {
            var input = ReadInput(save, grid, lookup, globalSpeed, outputMult);
            return CrewIdleAnalyzer.Analyze(input).ToSnapshot(timestampUtc);
        }

        /// <summary>The analyzer input for a saved crew grid (public for the tests and the dev console).</summary>
        public static CrewIdleInput ReadInput(SaveData save, GridSaveData grid,
                                              Func<int, (BuildingSO building, RecipeSO recipe)> lookup,
                                              float globalSpeed, float outputMult)
        {
            var cfg = CrewConfig.Current;
            var input = new CrewIdleInput
            {
                Config      = cfg,
                Roster      = (IReadOnlyList<CrewWorkerSaveData>)save?.currentRun?.crew ?? Array.Empty<CrewWorkerSaveData>(),
                GlobalSpeed = globalSpeed > 0f ? globalSpeed : 1f,
                OutputMult  = outputMult > 0f ? outputMult : 1f,
                WearReduction = CrewService.Instance != null ? CrewService.Instance.WearReduction : 0f,
                MoneyValue  = CrewItems.MoneyValue,
                Depth       = CrewItems.Depth,
                Hold        = item => CrewService.Instance != null ? CrewService.Instance.SphereHold(item) : 0,
            };
            input.OrderItems = CrewTrucks.OrderItems(cfg, UnlockedProducts(RecipesFromDatabase()));
            input.SupplyStock = SupplyStockIn(save);
            if (grid?.buildings == null || lookup == null) return input;

            foreach (var bsd in grid.buildings)
            {
                if (bsd?.position == null || bsd.position.Length < 2) continue;
                var (so, defaultRecipe) = lookup(bsd.buildingId);
                if (so == null || so.world != WorldGate.Engineering) continue;
                input.Buildings.Add(Read(bsd, so, defaultRecipe));
            }
            return input;
        }

        /// <summary>C11c: the Ecosystems in the player's Biology stock as the save holds them (the supply truck buys from it).</summary>
        public static double SupplyStockIn(SaveData save)
        {
            var run = save?.currentRun;
            if (run?.inventoryKeys == null || run.inventoryValues == null) return 0d;
            string key = CrewItems.EcsId(CrewSupply.Item).ToString(System.Globalization.CultureInfo.InvariantCulture);
            for (int i = 0; i < run.inventoryKeys.Count && i < run.inventoryValues.Count; i++)
                if (run.inventoryKeys[i] == key) return Math.Max(0, run.inventoryValues[i]);
            return 0d;
        }

        /// <summary>One saved building as the analyzer sees it.</summary>
        public static CrewIdleBuilding Read(BuildingSaveData bsd, BuildingSO so, RecipeSO defaultRecipe)
        {
            var fp = PortUtils.RotatedFootprint(new Vector2Int(Mathf.Max(1, so.footprint.x), Mathf.Max(1, so.footprint.y)), bsd.rotation);
            int x = bsd.position[0], y = bsd.position[1];
            bool site = bsd.buildWork > 0f;
            var b = new CrewIdleBuilding
            {
                Key = CrewRules.PosKey(x, y),
                MinX = x, MinY = y, MaxX = x + fp.x - 1, MaxY = y + fp.y - 1,
                BuildingId = so.id,
                IsDock  = so.id == CrewService.DockId,
                IsPlant = so.id == CrewService.PlantId,
                IsPole  = so.id == CrewService.PoleId,
                UnderConstruction = site,
                Off     = bsd.inputOff,
                Wears   = CrewWear.Wears(so.id),
                Condition = CrewWear.Full - Mathf.Clamp(bsd.crewWear, 0f, CrewWear.Full),
                Role    = !string.IsNullOrEmpty(so.crewRole) ? so.crewRole : null,
            };
            if (b.IsPlant) b.Role = CrewRules.Operator;
            // Owner 2026-12-10: every building that works draws a little; an upgraded one draws more.
            b.DrawSpeed = BuildingSO.ProductionSpeedForLevel(so, Mathf.Max(1, bsd.level));
            if (b.IsDock) b.PowerClass = CrewPower.Dock;
            else if (so.id == CrewService.LabId) b.PowerClass = CrewPower.Lab;
            else if (so.id == CrewService.QuartersId) b.PowerClass = CrewPower.Quarters;
            if (b.IsPlant || b.IsPole)
            {
                b.Influence = BuildingSO.InfluenceRadiusForLevel(so, 1);
                b.Link      = BuildingSO.LinkRadiusForLevel(so, 1);
            }

            var recipe = BuildingSO.SupportedRecipe(so, bsd.recipeId) ?? defaultRecipe;
            if (recipe?.outputItem == null) return b;
            if (!string.IsNullOrEmpty(recipe.crewRole)) b.Role = recipe.crewRole;
            b.OutputItem = recipe.outputItem.id;

            if (so.placementRule == PlacementRule.MustBeOnField)
            {
                b.IsCollector = true;
                b.PowerClass = CrewPower.Harvester;
                b.OutputQty = 1;
                b.CraftsPerSecond = GridSaveService.CollectorIdleRate(so, bsd);
                return b;
            }

            b.OutputQty = Mathf.Max(1, recipe.outputQuantity);
            b.PowerClass = recipe.crewPower;
            var ingredients = recipe.inputs ?? Array.Empty<RecipeIngredient>();
            var items = new List<string>();
            var qtys = new List<int>();
            var hot = new List<bool>();
            foreach (var ing in ingredients)
            {
                if (ing.item == null || ing.quantity <= 0) continue;
                items.Add(ing.item.id);
                qtys.Add(ing.quantity);
                hot.Add(recipe.crewHotInput && ing.item.crewHot);   // C7
            }
            b.InputItems = items.ToArray();
            b.InputQty = qtys.ToArray();
            b.InputHot = hot.ToArray();
            b.OutputHot = recipe.outputItem.crewHot;
            float craftTime = recipe.baseCraftTime > 0f ? recipe.baseCraftTime : 1f;
            b.CraftsPerSecond = GridSaveService.CraftIdleSpeed(so, bsd) * RecipeSpeedTable.For(recipe) / craftTime;
            return b;
        }

        /// <summary>
        /// The crew products the player has unlocked (a crew recipe whose research is done), with their chain depth: what trucks may order.
        /// Shared with <see cref="CrewService"/>.
        /// </summary>
        public static List<CrewProduct> UnlockedProducts(IEnumerable<RecipeSO> recipes)
        {
            var list = new List<CrewProduct>();
            if (recipes == null) return list;
            foreach (var r in recipes)
            {
                if (r == null || r.outputItem == null || r.validBuildings == null || !RecipeAvailability.IsAvailable(r)) continue;
                bool crew = false;
                foreach (var b in r.validBuildings) if (b != null && b.world == WorldGate.Engineering && !b.baseOnly) { crew = true; break; }
                if (crew) list.Add(new CrewProduct { Item = r.outputItem.id, Depth = r.outputItem.crewDepth });
            }
            return list;
        }

        static IEnumerable<RecipeSO> RecipesFromDatabase()
        {
            var db = Resources.Load<RecipeDatabaseSO>("RecipeDatabase");
            return db?.allRecipes;
        }
    }
}
