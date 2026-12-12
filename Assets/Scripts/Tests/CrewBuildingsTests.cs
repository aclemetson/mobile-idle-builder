using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// C3 (2026-12-08): the Materials Forge split into six metalworking buildings (Roaster, Blast Furnace, Rolling Mill,
    /// Electrolysis Cell, Alloy Forge, Fab) and the chain grew four items (pig iron, alumina, copper, silicon metal).
    /// Run Import Game Data first.
    /// </summary>
    [TestFixture]
    public class CrewBuildingsTests
    {
        BuildingSO[] _buildings;
        RecipeSO[]   _recipes;

        static readonly string[] Six = { "roaster", "blast_furnace", "rolling_mill", "electrolysis_cell", "alloy_forge", "fab" };
        static readonly string[] CrewBuildings = { "metal_harvester", "roaster", "blast_furnace", "rolling_mill", "electrolysis_cell",
                                                   "alloy_forge", "fab", "assembly_line", "clean_room", "antimatter_lab" };

        [OneTimeSetUp]
        public void Load()
        {
            _buildings = Resources.Load<BuildingDatabaseSO>("BuildingDatabase").allBuildings.Where(b => b != null).ToArray();
            _recipes   = Resources.Load<RecipeDatabaseSO>("RecipeDatabase").allRecipes.Where(r => r != null).ToArray();
        }

        BuildingSO B(string id) => _buildings.Single(b => b.id == id);
        RecipeSO   R(string id) => _recipes.Single(r => r.id == id);

        IEnumerable<RecipeSO> CrewRecipes() =>
            _recipes.Where(r => r.validBuildings != null && r.validBuildings.Any(b => b != null && CrewBuildings.Contains(b.id)));

        [TestCase("roaster",           1500,  "roasting",       "HearthRoaster",         new[] { "iron_oxide", "alumina" })]
        [TestCase("blast_furnace",     3000,  "steelmaking",    "BlastFurnace",   new[] { "pig_iron", "copper_cathode", "metallurgical_silicon" })]
        [TestCase("rolling_mill",      4000,  "steelmaking",    "RodMill",        new[] { "steel", "copper_wire" })]
        [TestCase("electrolysis_cell", 6000,  "electrolysis",   "HoodedCell",         new[] { "aluminium_ingot" })]
        [TestCase("alloy_forge",       15000, "light_alloys",   "MaterialsForge", new[] { "titanium_alloy", "carbon_fiber", "superconductor", "metamaterial" })]
        [TestCase("fab",               20000, "semiconductors", "DiffusionFurnace",         new[] { "semiconductor_wafer", "aerogel" })]
        public void TheSixBuildings_HavePriceWorldResearchKindAndRecipes(string id, int price, string research, string kind, string[] recipes)
        {
            var b = B(id);
            Assert.AreEqual(price, b.moneyCost, id);
            Assert.AreEqual(WorldGate.Engineering, b.world, id);
            Assert.AreEqual(research, b.requiredResearch.id, id);
            Assert.AreEqual(kind, b.structureKind.ToString(), id);
            CollectionAssert.AreEquivalent(recipes, b.supportedRecipes.Select(r => r.id).ToArray(), id);
            Assert.AreEqual(new Vector2Int(1, 1), b.footprint, $"{id}: 1x1 until C4");
            Assert.IsFalse(b.requiresPower, id);
            foreach (var r in b.supportedRecipes)
                CollectionAssert.Contains(r.validBuildings.Select(v => v.id).ToArray(), id, $"{r.id} lists {id}");
        }

        [Test]
        public void TheSixBuildings_KeepTheForgesStats_AndTheirOwnBuildingIds()
        {
            foreach (var id in Six)
            {
                var b = B(id);
                Assert.AreEqual(0.5f, b.baseOutputRate, id);
                Assert.AreEqual(50000, b.entropyCost, id);
                Assert.AreEqual(0f, b.flowDraw, $"{id}: the Foundry has no streams, so a flow draw would leave it dry (ratio 0) and stopped");
                Assert.AreEqual(1, b.inputSlotCount, id);
                Assert.AreEqual(3, b.upgradeLevels.Length, id);
                Assert.Greater(b.buildingId, 37, $"{id}: appended after the highest id");
                Assert.AreEqual(1, _buildings.Count(x => x.buildingId == b.buildingId), $"{id}: building id is unique");
            }
        }

        /// <summary>
        /// 2026-12-09: the Metal Harvester (and every crew building) kept a Chemistry-era flow_draw, so BuildingPlacer gave it a
        /// StreamStatus that stays at ratio 0 in the Foundry (no streams) and CollectorSystem never advanced it: a staffed
        /// harvester harvested nothing. No Engineering building may draw flow.
        /// </summary>
        [Test]
        public void NoEngineeringBuilding_DrawsStreamFlow()
        {
            foreach (var b in _buildings.Where(x => x.world == WorldGate.Engineering))
                Assert.AreEqual(0f, b.flowDraw, $"{b.id}: the Foundry has no streams");
        }

        [Test]
        public void MaterialsForge_IsGone_AndNothingPointsAtIt()
        {
            Assert.IsFalse(_buildings.Any(b => b.id == "materials_forge"));
            Assert.IsFalse(_buildings.Any(b => b.buildingId == 9), "its building id (9) is free: a save holding it finds nothing");
            foreach (var r in _recipes)
                Assert.IsFalse(r.validBuildings != null && r.validBuildings.Any(b => b == null), $"{r.id} has a missing building");
            foreach (var res in Resources.Load<ResearchDatabaseSO>("ResearchDatabase").allResearch.Where(x => x != null))
                Assert.IsFalse(res.unlocksBuildings != null && res.unlocksBuildings.Any(b => b == null), $"{res.id} unlocks a missing building");
        }

        [TestCase("pig_iron",              "blast_furnace", 150f, "smelter", "steelmaking",    68315000f,  new[] { "iron_oxide:3", "coal:1" })]
        [TestCase("alumina",               "roaster",       120f, "smelter", "electrolysis",   14794000f,  new[] { "bauxite:2" })]
        [TestCase("copper_cathode",        "blast_furnace", 120f, "smelter", "electrolysis",   19136000f,  new[] { "chalcopyrite:2" })]
        [TestCase("metallurgical_silicon", "blast_furnace", 300f, "smelter", "semiconductors", 21125000f,  new[] { "silica:4", "coal:1" })]
        [TestCase("steel",                 "rolling_mill",  150f, "forger",  "steelmaking",    82900000f,  new[] { "pig_iron:1" })]
        [TestCase("aluminium_ingot",       "electrolysis_cell", 120f, "smelter", "electrolysis", 37800000f, new[] { "alumina:1" })]
        [TestCase("copper_wire",           "rolling_mill",  120f, "forger",  "electrolysis",   44000000f,  new[] { "copper_cathode:1" })]
        [TestCase("semiconductor_wafer",   "fab",           300f, "forger",  "semiconductors", 203000000f, new[] { "metallurgical_silicon:1" })]
        public void TheChain_HasItsInputsTimesAndRoles(string item, string building, float time, string role, string research,
                                                       float sell, string[] inputs)
        {
            var made = _recipes.Where(r => r.outputItem != null && r.outputItem.id == item && r.validBuildings.Any(b => b != null && CrewBuildings.Contains(b.id))).ToArray();
            Assert.AreEqual(1, made.Length, $"{item} is made by exactly one crew recipe");
            var r = made[0];
            CollectionAssert.AreEqual(new[] { building }, r.validBuildings.Select(b => b.id).ToArray(), item);
            Assert.AreEqual(time, r.baseCraftTime, 1e-3f, item);
            Assert.AreEqual(role, r.crewRole, item);
            Assert.AreEqual(research, r.requiredResearch.id, item);
            CollectionAssert.AreEquivalent(inputs, r.inputs.Select(i => $"{i.item.id}:{i.quantity}").ToArray(), item);
            Assert.AreEqual(sell, r.outputItem.baseSellValue, 1f, item);
            Assert.AreEqual(WorldGate.Engineering, r.outputItem.world, item);
        }

        [Test]
        public void TheOtherForgeRecipes_KeepTheirInputsAndTimes_OnTheirNewBuildings()
        {
            Assert.AreEqual(90f,   R("iron_oxide").baseCraftTime);
            Assert.AreEqual(400f,  R("carbon_fiber").baseCraftTime);
            Assert.AreEqual(480f,  R("titanium_alloy").baseCraftTime);
            Assert.AreEqual(700f,  R("aerogel").baseCraftTime);
            Assert.AreEqual(900f,  R("superconductor").baseCraftTime);
            Assert.AreEqual(1200f, R("metamaterial").baseCraftTime);
            Assert.AreEqual("fab", R("aerogel").validBuildings.Single().id);
            foreach (var id in new[] { "carbon_fiber", "titanium_alloy", "superconductor", "metamaterial" })
                Assert.AreEqual("alloy_forge", R(id).validBuildings.Single().id, id);
        }

        [Test]
        public void TheChain_IsClosed_EveryInputIsMinedOrMade_EcosystemFromBiology()
        {
            var mined = new HashSet<string>(_recipes.Where(r => r.validBuildings != null && r.validBuildings.Any(b => b.id == "metal_harvester"))
                                                    .Select(r => r.outputItem.id));
            var made = new HashSet<string>(CrewRecipes().Where(r => r.inputs != null && r.inputs.Length > 0).Select(r => r.outputItem.id));
            foreach (var r in CrewRecipes())
                foreach (var i in r.inputs ?? new RecipeIngredient[0])
                    if (i.item.id != "ecosystem")
                        Assert.IsTrue(mined.Contains(i.item.id) || made.Contains(i.item.id), $"{r.id}: {i.item.id} is neither mined nor made in the crew world");
        }

        static bool IsSameOrLater(ResearchSO building, ResearchSO recipe)
        {
            if (building == null) return true;
            var seen = new HashSet<string>();
            bool Up(ResearchSO r)
            {
                if (r == null || !seen.Add(r.id)) return false;
                if (r.id == building.id) return true;
                return r.prerequisites != null && r.prerequisites.Any(Up);
            }
            return Up(recipe);
        }

        [Test]
        public void EveryCrewRecipe_IsUnlockedByTheSameResearchAsItsBuilding_OrLater()
        {
            foreach (var r in CrewRecipes())
                foreach (var b in r.validBuildings.Where(b => CrewBuildings.Contains(b.id)))
                    Assert.IsTrue(IsSameOrLater(b.requiredResearch, r.requiredResearch),
                        $"{r.id} ({r.requiredResearch?.id}) opens before its building {b.id} ({b.requiredResearch?.id})");
        }

        [Test]
        public void ResearchUnlocks_NameTheNewBuildingsAndItems()
        {
            var research = Resources.Load<ResearchDatabaseSO>("ResearchDatabase").allResearch.Where(x => x != null).ToDictionary(x => x.id);
            string[] Bs(string id) => research[id].unlocksBuildings.Select(b => b.id).OrderBy(s => s).ToArray();
            CollectionAssert.AreEqual(new[] { "roaster" }, Bs("roasting"));
            CollectionAssert.AreEqual(new[] { "blast_furnace", "rolling_mill" }, Bs("steelmaking"));
            CollectionAssert.AreEqual(new[] { "electrolysis_cell" }, Bs("electrolysis"));
            CollectionAssert.AreEqual(new[] { "alloy_forge" }, Bs("light_alloys"));
            CollectionAssert.AreEqual(new[] { "fab" }, Bs("semiconductors"));
            Assert.IsEmpty(Bs("superconductors"));
            Assert.IsEmpty(Bs("metamaterials"));
            CollectionAssert.AreEquivalent(new[] { "pig_iron", "steel" }, research["steelmaking"].unlocksItems.Select(i => i.id).ToArray());
            CollectionAssert.AreEquivalent(new[] { "alumina", "copper_cathode", "aluminium_ingot", "copper_wire" },
                                           research["electrolysis"].unlocksItems.Select(i => i.id).ToArray());
            CollectionAssert.AreEquivalent(new[] { "metallurgical_silicon", "semiconductor_wafer", "aerogel" },
                                           research["semiconductors"].unlocksItems.Select(i => i.id).ToArray());
        }

        [Test]
        public void ChainDepth_PricesSteelAtThreeSteps()
        {
            // steel = pig iron (iron oxide (hematite) + coal): depth 3, so +30% three times on base / 100,000.
            var steel = Resources.Load<ItemSO>("Items/steel");
            Assert.AreEqual(steel.baseSellValue / 100_000f * Mathf.Pow(1.3f, 3), steel.moneyValue, 0.01f);
            Assert.Greater(Resources.Load<ItemSO>("Items/pig_iron").moneyValue, 0f);
        }

        // ── A save that holds a building the database no longer has ──────────

        [Test]
        public void SavedBuildingIdTheDatabaseLacks_IsSkippedWithOneWarning_AndNothingThrows()
        {
            var lookup = new Dictionary<int, BuildingPlacementController.BuildingEntry>();
            foreach (var b in _buildings) lookup[b.buildingId] = new BuildingPlacementController.BuildingEntry { building = b };

            const int OldMaterialsForgeId = 9;
            Assert.IsFalse(lookup.ContainsKey(OldMaterialsForgeId));
            using var _ = new LogLevelScope(LogLevel.Warning);
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex(@"buildingId 9 not in availableBuildings"));
            BuildingPlacementController.BuildingEntry entry = default;
            Assert.DoesNotThrow(() => Assert.IsFalse(GridSaveService.TryFindEntry(lookup, OldMaterialsForgeId, out entry)));
            Assert.IsNull(entry.building, "no half-made entry");

            // A known id resolves and logs nothing (an unexpected log would fail this test).
            Assert.IsTrue(GridSaveService.TryFindEntry(lookup, B("roaster").buildingId, out var roaster));
            Assert.AreEqual("roaster", roaster.building.id);
        }
    }
}
