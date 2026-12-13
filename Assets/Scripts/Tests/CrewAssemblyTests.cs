using System.Collections.Generic;
using System.Linq;
using MobileIdleBuilder.Crew;
using NUnit.Framework;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// C11c (2026-12-08): the Component Fabricator split into the Assembly Line, Clean Room and Antimatter Lab, and the Dyson Node's Ecosystem comes by a
    /// supply truck from Biology's stock. Data first (run Import Game Data), then the saved Fabricator, the pure supply rules, the board, the offline
    /// numbers and the save round trip.
    /// </summary>
    [TestFixture]
    public class CrewAssemblyTests
    {
        static readonly CrewConfig Cfg = new CrewConfig { WorkRate = 1f };   // rates pinned at one work unit (crew_work_rate has its own test)
        const double EcoValue = 10300d;   // the Ecosystem's money_value (1,030,000,000 e / 100,000)

        BuildingSO[] _buildings;
        RecipeSO[]   _recipes;

        [OneTimeSetUp]
        public void Load()
        {
            _buildings = Resources.Load<BuildingDatabaseSO>("BuildingDatabase").allBuildings.Where(b => b != null).ToArray();
            _recipes   = Resources.Load<RecipeDatabaseSO>("RecipeDatabase").allRecipes.Where(r => r != null).ToArray();
        }

        BuildingSO B(string id) => _buildings.Single(b => b.id == id);
        RecipeSO   R(string id) => _recipes.Single(r => r.id == id);

        // ── Data ─────────────────────────────────────────────────────────────

        [TestCase("assembly_line",  30000, "circuitry",  "Gantry",       new[] { "circuit_board", "plasma_containment_ring", "orbital_frame", "dyson_node" })]
        [TestCase("clean_room",     50000, "circuitry",  "PressureDome", new[] { "quantum_processor", "graviton_lens" })]
        [TestCase("antimatter_lab", 80000, "antimatter", "StorageRing",  new[] { "antimatter_cell" })]
        public void TheThreeBuildings_HavePriceWorldResearchRecipesAndTheirLook(string id, int price, string research, string kind, string[] recipes)
        {
            var b = B(id);
            Assert.AreEqual(price, b.moneyCost, id);
            Assert.AreEqual(WorldGate.Engineering, b.world, id);
            Assert.AreEqual(research, b.requiredResearch.id, id);
            Assert.AreEqual(kind, b.structureKind.ToString(), $"{id}: its Forge glow look (owner pick 2026-12-09)");
            Assert.AreEqual(new Vector2Int(1, 1), b.footprint, id);
            Assert.IsFalse(b.requiresPower, id);
            CollectionAssert.AreEquivalent(recipes, b.supportedRecipes.Select(r => r.id).ToArray(), id);
            foreach (var r in b.supportedRecipes)
            {
                CollectionAssert.AreEqual(new[] { id }, r.validBuildings.Select(v => v.id).ToArray(), $"{r.id} is made in {id} only");
                Assert.AreEqual("forger", r.crewRole, $"{r.id}: forgers staff assembly");
            }
            Assert.AreEqual(Cfg.SlotsPerBuilding, 2, "crew slots as other production buildings: crew_slots_per_building");
        }

        [Test]
        public void TheThreeBuildings_HaveNewUniqueBuildingIds_AfterTheHighestOfC3()
        {
            var ids = new[] { "assembly_line", "clean_room", "antimatter_lab" }.Select(id => B(id).buildingId).ToArray();
            CollectionAssert.AreEqual(new[] { 49, 50, 51 }, ids);
            foreach (var id in ids) Assert.AreEqual(1, _buildings.Count(b => b.buildingId == id));
        }

        [Test]
        public void TheFabricator_IsGone_AndItsIdIsFree_AndNothingPointsAtIt()
        {
            Assert.IsFalse(_buildings.Any(b => b.id == "component_fabricator"), "removed from the build menu and the data");
            Assert.IsFalse(_buildings.Any(b => b.buildingId == CrewAssemblyMigration.FabricatorBuildingId), "its building id (10) is free: the migration finds it in saves");
            foreach (var r in _recipes) Assert.IsFalse(r.validBuildings != null && r.validBuildings.Any(b => b == null), $"{r.id} has a missing building");
            foreach (var res in Resources.Load<ResearchDatabaseSO>("ResearchDatabase").allResearch.Where(x => x != null))
                Assert.IsFalse(res.unlocksBuildings != null && res.unlocksBuildings.Any(b => b == null), $"{res.id} unlocks a missing building");
        }

        [Test]
        public void ResearchUnlocks_TheBuildingsTogetherWithTheirFirstRecipes()
        {
            var research = Resources.Load<ResearchDatabaseSO>("ResearchDatabase").allResearch.Where(x => x != null).ToDictionary(x => x.id);
            CollectionAssert.AreEquivalent(new[] { "assembly_line", "clean_room" }, research["circuitry"].unlocksBuildings.Select(b => b.id).ToArray());
            CollectionAssert.AreEquivalent(new[] { "antimatter_lab" }, research["antimatter"].unlocksBuildings.Select(b => b.id).ToArray());
            // every recipe's building opens with its own research, or earlier
            foreach (var id in new[] { "circuit_board", "quantum_processor", "plasma_containment_ring", "orbital_frame", "antimatter_cell", "graviton_lens", "dyson_node" })
            {
                var b = R(id).validBuildings.Single();
                Assert.IsTrue(b.requiredResearch == R(id).requiredResearch || IsBefore(b.requiredResearch, R(id).requiredResearch), $"{id} opens before {b.id}");
            }
        }

        static bool IsBefore(ResearchSO earlier, ResearchSO later)
        {
            var seen = new HashSet<string>();
            bool Up(ResearchSO r)
            {
                if (r == null || !seen.Add(r.id)) return false;
                if (r.id == earlier.id) return true;
                return r.prerequisites != null && r.prerequisites.Any(Up);
            }
            return Up(later);
        }

        [Test]
        public void PowerClasses_AntimatterCellIs3_TheRestAre1()
        {
            Assert.AreEqual(3, R("antimatter_cell").crewPower);
            foreach (var id in new[] { "circuit_board", "quantum_processor", "plasma_containment_ring", "orbital_frame", "graviton_lens", "dyson_node" })
                Assert.AreEqual(1, R(id).crewPower, id);
            Assert.AreEqual(500f, Cfg.DrawEvAntimatter, "the antimatter cell draws 500 eV");
            Assert.AreEqual(100f, Cfg.DrawEv);
        }

        [Test]
        public void TheSupplyConstants_AreInTheData()
        {
            var so = UnityEditor.AssetDatabase.LoadAssetAtPath<GameConfigSO>("Assets/Data/settings/game_config.asset");
            Assert.IsNotNull(so);
            var c = CrewConfig.From(so);
            Assert.AreEqual(300f, c.SupplyTrip);
            Assert.AreEqual(10, c.SupplyBatch);
            Assert.AreEqual(1f, c.SupplyPrice);
            Assert.AreEqual(5, CrewSupply.RestockAt(c), "half a batch");
        }

        [Test]
        public void TheEcosystem_IsPricedFromItsValue_AndIsNotACrewProduct()
        {
            var eco = Resources.Load<ItemSO>("Items/ecosystem");
            Assert.AreEqual(EcoValue, eco.moneyValue, 0.01);
            Assert.AreEqual(0, eco.crewDepth);
            Assert.AreEqual(WorldGate.Biology, eco.world, "it comes from Biology");
            // the only crew recipe that takes it is the Dyson Node's
            var takers = _recipes.Where(r => r.validBuildings != null && r.validBuildings.Any(b => b.world == WorldGate.Engineering)
                                          && r.inputs != null && r.inputs.Any(i => i.item != null && i.item.id == CrewSupply.Item)).Select(r => r.id).ToArray();
            CollectionAssert.AreEqual(new[] { "dyson_node" }, takers);
        }

        // ── The saved Fabricator (migration) ─────────────────────────────────

        const int LineId = 49;
        static readonly HashSet<int> LineRecipes = new HashSet<int> { 43, 45, 47, 48 };   // circuit_board, ring, node, frame (recipe ids as in the data)

        static SaveData SaveWith(params BuildingSaveData[] bs)
        {
            var save = new SaveData();
            var g = new GridSaveData();
            g.buildings.AddRange(bs);
            save.currentRun.grids = new List<GridSaveData> { new GridSaveData(), g };
            return save;
        }

        static BuildingSaveData Placed(int id, int x, int y, int recipe = -1, int rotation = 0) =>
            new BuildingSaveData { buildingId = id, recipeId = recipe, position = new[] { x, y }, level = 2, rotation = rotation };

        [Test]
        public void ASavedFabricator_BecomesAnAssemblyLine_AtTheSameCell_KeepingItsLevelAndWorkers()
        {
            var save = SaveWith(Placed(10, 8, 9, recipe: 47, rotation: 1));
            save.currentRun.crew.Add(new CrewWorkerSaveData { id = 1, role = CrewRules.Forger, postPosKey = CrewRules.PosKey(8, 9) });
            var r = CrewAssemblyMigration.Migrate(save, LineId, Vector2Int.one, _ => Vector2Int.one, LineRecipes);
            var b = save.currentRun.grids[1].buildings.Single();
            Assert.AreEqual(1, r.Replaced);
            Assert.AreEqual(0, r.Refunded);
            Assert.AreEqual(LineId, b.buildingId);
            CollectionAssert.AreEqual(new[] { 8, 9 }, b.position, "same cell");
            Assert.AreEqual(1, b.rotation, "same rotation");
            Assert.AreEqual(2, b.level, "level kept");
            Assert.AreEqual(47, b.recipeId, "a recipe the line makes is kept");
            Assert.AreEqual(CrewRules.PosKey(8, 9), save.currentRun.crew[0].postPosKey, "the forger keeps its post");
            Assert.AreEqual(0d, save.currentRun.money, "no refund");
        }

        [Test]
        public void TheFabricatorsRecipe_IsClearedWhenTheLineDoesNotMakeIt()
        {
            var save = SaveWith(Placed(10, 3, 3, recipe: 44));   // quantum processor: the Clean Room's
            CrewAssemblyMigration.Migrate(save, LineId, Vector2Int.one, _ => Vector2Int.one, LineRecipes);
            Assert.AreEqual(-1, save.currentRun.grids[1].buildings.Single().recipeId);
        }

        [Test]
        public void IfTheLineDoesNotFit_TheFabricatorIsRemoved_ItsPriceRefunded_AndItsWorkersLoseTheirPost()
        {
            var save = SaveWith(Placed(10, 5, 5), Placed(11, 6, 5));        // a neighbour sits where a 2x1 line would reach
            save.currentRun.money = 100d;
            save.currentRun.crew.Add(new CrewWorkerSaveData { id = 1, role = CrewRules.Forger, postPosKey = CrewRules.PosKey(5, 5) });
            save.currentRun.crewPriorities.Add(new CrewPriorityEntry { posKey = CrewRules.PosKey(5, 5), priority = 1 });
            var r = CrewAssemblyMigration.Migrate(save, LineId, new Vector2Int(2, 1), id => Vector2Int.one, LineRecipes);
            Assert.AreEqual(0, r.Replaced);
            Assert.AreEqual(1, r.Refunded);
            Assert.AreEqual(30000d, r.RefundMoney);
            Assert.AreEqual(30100d, save.currentRun.money, "the price comes back as money");
            Assert.AreEqual(new[] { 11 }, save.currentRun.grids[1].buildings.Select(b => b.buildingId).ToArray(), "the neighbour stays");
            Assert.AreEqual(CrewRules.NoPost, save.currentRun.crew[0].postPosKey);
            Assert.IsEmpty(save.currentRun.crewPriorities);
        }

        [Test]
        public void TheMigration_RunsOnce_AndLeavesOtherBuildingsAlone()
        {
            var save = SaveWith(Placed(10, 2, 2), Placed(42, 4, 4, recipe: 12));
            CrewAssemblyMigration.Migrate(save, LineId, Vector2Int.one, _ => Vector2Int.one, LineRecipes);
            var again = CrewAssemblyMigration.Migrate(save, LineId, Vector2Int.one, _ => Vector2Int.one, LineRecipes);
            Assert.IsFalse(again.Changed, "idempotent: the old id is gone");
            Assert.AreEqual(new[] { LineId, 42 }, save.currentRun.grids[1].buildings.Select(b => b.buildingId).ToArray());
            Assert.AreEqual(12, save.currentRun.grids[1].buildings[1].recipeId);
            Assert.IsFalse(CrewAssemblyMigration.Migrate(null, LineId, Vector2Int.one, null, null).Changed);
        }

        [Test]
        public void TheMigration_UsesTheRealAssemblyLineFromTheData()
        {
            var line = B("assembly_line");
            var recipeIds = new HashSet<int>(line.supportedRecipes.Select(r => r.recipeId));
            var save = SaveWith(Placed(10, 8, 9, recipe: R("dyson_node").recipeId), Placed(10, 1, 1, recipe: R("graviton_lens").recipeId));
            var r = CrewAssemblyMigration.Migrate(save, line.buildingId, line.footprint, id => _buildings.FirstOrDefault(b => b.buildingId == id)?.footprint ?? Vector2Int.one, recipeIds);
            Assert.AreEqual(2, r.Replaced);
            var placed = save.currentRun.grids[1].buildings;
            Assert.AreEqual(R("dyson_node").recipeId, placed[0].recipeId);
            Assert.AreEqual(-1, placed[1].recipeId, "the lens is the Clean Room's");
            Assert.IsTrue(GridSaveService.TryFindEntry(
                _buildings.ToDictionary(b => b.buildingId, b => new BuildingPlacementController.BuildingEntry { building = b }), placed[0].buildingId, out var entry));
            Assert.AreEqual("assembly_line", entry.building.id);
        }

        // ── CrewSupply: the pure rules ───────────────────────────────────────

        sealed class Host : ICrewSupplyHost
        {
            public double Money { get; set; } = 1e9;
            public double Payroll { get; set; }
            public int Bio, Dock;
            public double Spent;
            public bool TrySpend(double amount) { if (Money < amount) return false; Money -= amount; Spent += amount; return true; }
            public int  InStock(string item) => item == CrewSupply.Item ? Bio : 0;
            public void TakeFromStock(string item, int qty) => Bio -= qty;
            public int  AtDock(string item) => item == CrewSupply.Item ? Dock : 0;
            public void AddToDock(string item, int qty) => Dock += qty;
        }

        static CrewSupplyStep Step(CrewSupplySaveData s, Host h, float dt, float load = 0f, bool needed = true, CrewConfig cfg = null) =>
            CrewSupply.Step(cfg ?? Cfg, s, dt, load, needed, EcoValue, h);

        [Test]
        public void BeforeTheDysonNodeIsUnlocked_NoTruckIsSent()
        {
            var s = new CrewSupplySaveData();
            var h = new Host { Bio = 50 };
            Step(s, h, 1000f, needed: false);
            Assert.IsFalse(s.active);
            Assert.AreEqual(0, s.trips);
            Assert.AreEqual(CrewSupplyPhase.Off, CrewSupply.Phase(Cfg, s, false, EcoValue, h));
        }

        [TestCase(0, 0, true)] [TestCase(5, 0, true)] [TestCase(6, 0, false)] [TestCase(3, 2, true)] [TestCase(3, 3, false)] [TestCase(0, 10, false)]
        public void ATruckIsSent_WhenTheDockPlusWhatWaitsIsAtMostHalfABatch(int atDock, int waiting, bool sent)
        {
            var s = new CrewSupplySaveData { waiting = waiting };
            var h = new Host { Dock = atDock, Bio = 99 };
            Step(s, h, 0.25f);
            Assert.AreEqual(sent, s.active, $"{atDock} at the dock + {waiting} waiting");
            if (sent) Assert.AreEqual(300f - 0.25f, s.timer, 1e-4, "its timer starts at crew_supply_trip");
        }

        [Test]
        public void TheTruckArrivesAfter300Seconds_WithABatchOfTen_ForTenTimesTheValue()
        {
            var s = new CrewSupplySaveData();
            var h = new Host { Bio = 25 };
            Step(s, h, 0.25f);
            var r = Step(s, h, 299f);
            Assert.AreEqual(0, r.Arrived, "still on the road at 299.25 s");
            Assert.IsTrue(s.active);
            Assert.AreEqual(CrewSupplyPhase.OnTheRoad, CrewSupply.Phase(Cfg, s, true, EcoValue, h));
            r = Step(s, h, 0.75f);
            Assert.AreEqual(10, r.Arrived);
            Assert.AreEqual(10 * EcoValue, r.Cost, 1e-6, "count x price (1.0) x value");
            Assert.AreEqual(10 * EcoValue, h.Spent, 1e-6);
            Assert.AreEqual(10, s.waiting);
            Assert.AreEqual(15, h.Bio, "Biology's stock goes down by what the truck took");
            Assert.IsFalse(s.active);
            Assert.AreEqual(1, s.trips);
        }

        [Test]
        public void TheTruckTakesWhatBiologyHas_WhenThatIsLessThanABatch_AndChargesOnlyThat()
        {
            var s = new CrewSupplySaveData { active = true, timer = 0.1f };
            var h = new Host { Bio = 4 };
            var r = Step(s, h, 1f);
            Assert.AreEqual(4, r.Arrived);
            Assert.AreEqual(4 * EcoValue, r.Cost, 1e-6);
            Assert.AreEqual(0, h.Bio);
            Assert.AreEqual(4, s.waiting);
        }

        [Test]
        public void ThePriceMultiplier_ScalesTheCost()
        {
            var cfg = new CrewConfig { SupplyPrice = 2f };
            var s = new CrewSupplySaveData { active = true, timer = 0.1f };
            var h = new Host { Bio = 99 };
            var r = Step(s, h, 1f, cfg: cfg);
            Assert.AreEqual(10 * 2f * EcoValue, r.Cost, 1e-6);
        }

        [Test]
        public void WithNoStock_TheTruckWaits_ThenArrivesWhenBiologyMakesSome()
        {
            var s = new CrewSupplySaveData { active = true, timer = 0.1f };
            var h = new Host { Bio = 0 };
            Step(s, h, 1f);
            Assert.IsTrue(s.active, "it waits at the stop");
            Assert.AreEqual(0, s.waiting);
            Assert.AreEqual(0d, h.Spent);
            Assert.AreEqual(CrewSupplyPhase.NoStock, CrewSupply.Phase(Cfg, s, true, EcoValue, h));
            Step(s, h, 100f);
            Assert.IsTrue(s.active, "and keeps waiting");
            h.Bio = 3;
            var r = Step(s, h, 0.25f);
            Assert.AreEqual(3, r.Arrived);
            Assert.IsFalse(s.active);
        }

        [Test]
        public void TheTruckWaitsForMoney_PriceAndPayroll_AndChargesOnArrival()
        {
            var s = new CrewSupplySaveData { active = true, timer = 0.1f };
            var h = new Host { Bio = 50, Money = 10 * EcoValue + 89d, Payroll = 90d };
            Step(s, h, 1f);
            Assert.IsTrue(s.active, "$1 short of the price plus the payroll");
            Assert.AreEqual(0d, h.Spent, "nothing is charged while it waits");
            Assert.AreEqual(50, h.Bio);
            Assert.AreEqual(CrewSupplyPhase.WaitingMoney, CrewSupply.Phase(Cfg, s, true, EcoValue, h));
            h.Money += 1d;
            var r = Step(s, h, 0.25f);
            Assert.AreEqual(10, r.Arrived);
            Assert.AreEqual(90d, h.Money, 1e-6, "the payroll is left");
        }

        [Test]
        public void TheLoaders_UnloadAtTheirRate_AndTheTrucksGetNothingWhileTheyDo()
        {
            var s = new CrewSupplySaveData { waiting = 10, active = false };
            var h = new Host { Bio = 0, Dock = 9 };       // 9 at the dock is above half a batch: no new truck
            float load = 0.5f;                           // one level-1 loader
            var r = Step(s, h, 3f, load);
            Assert.AreEqual(1, r.Unloaded, "1.5 items of loading in 3 s = 1 item, 0.5 carried over");
            Assert.AreEqual(0f, r.LoadLeft, "the loaders are busy");
            Assert.AreEqual(10, h.Dock);
            Assert.AreEqual(9, s.waiting);
            for (int i = 0; i < 4; i++) Step(s, h, 1f, load);   // 0.5 items a second: 2 more in 4 s
            Assert.AreEqual(7, s.waiting);
            Assert.AreEqual(12, h.Dock, "what the loaders unload lands in the dock's stock");
            Assert.AreEqual(CrewSupplyPhase.Unloading, CrewSupply.Phase(Cfg, s, true, EcoValue, h));

            var idle = new CrewSupplySaveData();
            var r2 = Step(idle, new Host { Dock = 9 }, 1f, 0.75f);
            Assert.AreEqual(0.75f, r2.LoadLeft, "nothing to unload: the trucks keep the whole rate");
        }

        [Test]
        public void WithNoLoaders_NothingIsUnloaded()
        {
            var s = new CrewSupplySaveData { waiting = 10 };
            var h = new Host { Dock = 9 };
            Step(s, h, 100f, 0f);
            Assert.AreEqual(10, s.waiting);
            Assert.AreEqual(9, h.Dock);
        }

        [Test]
        public void TheSupplyRate_IsBatchOverTrip()
        {
            Assert.AreEqual(10d / 300d, CrewSupply.PerSecond(Cfg), 1e-12);
            Assert.AreEqual(3 * EcoValue, CrewSupply.Cost(Cfg, 3, EcoValue), 1e-9);
        }

        // ── Never ordered, never spot-sold ───────────────────────────────────

        sealed class Stock : ICrewStock
        {
            public readonly Dictionary<string, int> D = new Dictionary<string, int>();
            public int Count(string item) => D.TryGetValue(item, out int v) ? v : 0;
            public void Take(string item, int qty) => D[item] = Count(item) - qty;
        }

        [Test]
        public void Ecosystems_AreNeverAnOrderItem_NeverPicked()
        {
            var items = CrewTrucks.OrderItems(Cfg, new[] { new CrewProduct { Item = "ecosystem", Depth = 9 }, new CrewProduct { Item = "steel", Depth = 9 } });
            CollectionAssert.AreEqual(new[] { "steel" }, items);
            var rng = new CrewRng(3u);
            for (int i = 0; i < 20; i++)
            {
                Assert.AreEqual("steel", CrewTrucks.PickItem(new List<string> { "ecosystem", "steel" }, new HashSet<string> { "ecosystem", "steel" }, null, ref rng));
                Assert.IsNull(CrewTrucks.PickItem(new List<string> { "ecosystem" }, null, null, ref rng));
            }
        }

        [Test]
        public void TheSpotSale_SkipsEcosystems()
        {
            var dock = new Stock();
            dock.D["ecosystem"] = 7; dock.D["steel"] = 10;
            double total = CrewTrucks.SpotSale(Cfg, dock, new[] { "ecosystem", "steel" }, new HashSet<string>(), null, k => k == "steel" ? 100d : 1e6, out int sold);
            Assert.AreEqual(10 * 100d * Cfg.VeinPrice, total, 1e-6);
            Assert.AreEqual(10, sold);
            Assert.AreEqual(7, dock.Count("ecosystem"), "kept for the Dyson Node");
        }

        // ── The board: the dock's Ecosystems are hauled to the Assembly Line ──

        const int Eco = 201, Steel = 202;

        static CrewBoardBuilding Bld(int key, int x, int y) => new CrewBoardBuilding { Key = key, SpotX = x, SpotY = y, OutputCapacity = 20 };

        static CrewBoardBuilding Line(int key, int x, int y, int have = 0)
        {
            var b = Bld(key, x, y); b.Running = true;
            b.Inputs.Add(new CrewBoardInput { Item = Eco, RecipeQty = 1, Have = have });
            return b;
        }

        static CrewBoardWorker W(int id) => new CrewBoardWorker { Id = id, X = 0, Y = 0, Level = 1 };

        [Test]
        public void Ecosystems_AtTheDock_AreHauledToTheAssemblyLineMakingDysonNodes()
        {
            var dock = Bld(1, 5, 0); dock.IsDock = true; dock.Out[Eco] = 10;
            var line = Line(2, 9, 0);
            var plans = CrewJobBoard.Plan(new[] { dock, line }, new[] { W(1) }, Cfg);
            Assert.AreEqual(1, plans.Count);
            Assert.AreEqual(1, plans[0].Source, "from the dock");
            Assert.AreEqual(2, plans[0].Dest, "to the line");
            Assert.AreEqual(Eco, plans[0].Item);
            Assert.AreEqual(5, plans[0].Qty, "its need: max(5, 2 x 1) - 0 held");
            Assert.AreEqual(CrewJobBoard.PrioInput, plans[0].Priority);
        }

        [Test]
        public void TheDocksTruckStock_IsNeverASource_AndNeitherIsAnEmptyDock()
        {
            var dock = Bld(1, 5, 0); dock.IsDock = true;
            dock.DockStock[Eco] = 10;                      // the trucks' input stock: a Dock does not give it away
            dock.DockStock[Steel] = 10;
            var line = Line(2, 9, 0);
            Assert.IsEmpty(CrewJobBoard.Plan(new[] { dock, line }, new[] { W(1) }, Cfg), "only the output buffer is a source");
        }

        [Test]
        public void TheDock_NeverSendsItsEcosystemsToTheSurplusSink()
        {
            var dock = Bld(1, 5, 0); dock.IsDock = true; dock.Out[Eco] = 20;
            var pile = Bld(2, 9, 0); pile.IsPile = true; pile.PileCapacity = 100;
            Assert.IsEmpty(CrewJobBoard.Plan(new[] { dock, pile }, new[] { W(1) }, Cfg), "no consumer: the Ecosystems stay at the dock");
        }

        [Test]
        public void ARealHaul_CarriesEcosystemsFromTheDocksOutputToTheLinesInput()
        {
            var eco = Resources.Load<ItemSO>("Items/ecosystem").itemId;
            using var world = new World("CrewSupplyHaulTest");
            var em = world.EntityManager;
            using var cache = new CrewFlowFieldCache(20, 20, 64);
            var sync = new CrewAgentSync(em);
            var hauler = new CrewHauler(em, sync);
            var infos = new List<CrewBuildingInfo>();
            var defs = new List<(Entity e, int key, bool dock, bool line)>();

            Entity Add(int x, int y, bool dock, bool line, int stockOut)
            {
                var e = em.CreateEntity();
                em.AddComponentData(e, new BuildingInventoryConfig { OutputCapacity = 20, InputCapacity = 20 });
                em.AddBuffer<BuildingInputSlot>(e);
                var outs = em.AddBuffer<BuildingOutputSlot>(e);
                if (stockOut > 0) outs.Add(new BuildingOutputSlot { ItemID = eco, Quantity = stockOut });
                if (line)
                {
                    var ri = em.AddBuffer<RecipeInputSlot>(e);
                    ri.Add(new RecipeInputSlot { ItemID = eco, Quantity = 1 });
                }
                cache.SetBlocked(x, y, true);
                var info = new CrewBuildingInfo { PosKey = CrewRules.PosKey(x, y), Box = new CrewBox(x, y, 1, 1) };
                infos.Add(info);
                defs.Add((e, info.PosKey, dock, line));
                return e;
            }

            List<CrewHaulBuilding> Snapshot()
            {
                var list = new List<CrewHaulBuilding>();
                foreach (var d in defs)
                {
                    var hb = CrewHaulBuilding.Read(em, d.e, d.key, d.line);
                    int spot = sync.SpotCell(d.key);
                    hb.Board.HasSpot = spot >= 0;
                    if (spot >= 0) { hb.Board.SpotX = spot % cache.Width; hb.Board.SpotY = spot / cache.Width; }
                    hb.Board.IsDock = d.dock;
                    hb.Board.Running = d.line;
                    if (d.dock) CrewHaulBuilding.ReadDockStock(em, d.e, hb.Board);
                    list.Add(hb);
                }
                return list;
            }

            void Arrive(int id)
            {
                Assert.IsTrue(sync.TryGetAgent(id, out var ent));
                var a = em.GetComponentData<CrewAgent>(ent);
                int cell = cache.DestCells[a.Target];
                a.Position = new float2(cell % cache.Width + 0.5f, cell / cache.Width + 0.5f);
                a.State = CrewAgentState.Arrived;
                em.SetComponentData(ent, a);
            }

            var dockE = Add(4, 10, dock: true, line: false, stockOut: 8);
            var lineE = Add(14, 10, dock: false, line: true, stockOut: 0);
            var roster = new List<CrewWorkerSaveData> { new CrewWorkerSaveData { id = 1, role = CrewRules.Transporter, level = 1, postPosKey = CrewRules.NoPost } };
            sync.Sync(roster, infos, new Vector2Int(10, 3), true, Cfg, cache, true);

            Assert.AreEqual(1, hauler.Tick(roster, Cfg, cache, Snapshot()), "the Ecosystems are hauled");
            Arrive(1); hauler.Tick(roster, Cfg, cache, Snapshot());   // pickup at the dock
            Assert.AreEqual(3, SlotBufferUtils.CountInOutputBuffer(em.GetBuffer<BuildingOutputSlot>(dockE), eco), "5 left the dock's stock");
            Arrive(1); hauler.Tick(roster, Cfg, cache, Snapshot());   // drop at the line
            Assert.AreEqual(5, SlotBufferUtils.CountInInputBuffer(em.GetBuffer<BuildingInputSlot>(lineE), eco), "in the line's input");
            Assert.AreEqual(0, SlotBufferUtils.CountInInputBuffer(em.GetBuffer<BuildingInputSlot>(dockE), eco), "never in the trucks' stock");
        }

        // ── Offline ──────────────────────────────────────────────────────────

        static CrewIdleBuilding DockBuilding() => new CrewIdleBuilding
        {
            Key = CrewRules.PosKey(14, 3), MinX = 14, MinY = 3, MaxX = 16, MaxY = 4, BuildingId = CrewService.DockId, IsDock = true, Wears = true, Role = CrewRules.Loader,
        };

        static CrewIdleBuilding Node(float craftsPerSecond) => new CrewIdleBuilding
        {
            Key = CrewRules.PosKey(6, 5), MinX = 6, MinY = 5, MaxX = 6, MaxY = 5, BuildingId = "assembly_line", Wears = true, Role = CrewRules.Forger,
            OutputItem = "dyson_node", OutputQty = 1, InputItems = new[] { "ecosystem" }, InputQty = new[] { 1 }, CraftsPerSecond = craftsPerSecond, PowerClass = 0,
        };

        static CrewIdleInput NodeLine(float craftsPerSecond, double stock, int loaders = 2)
        {
            var dock = DockBuilding();
            var node = Node(craftsPerSecond);
            var roster = new List<CrewWorkerSaveData> { new CrewWorkerSaveData { id = 1, role = CrewRules.Forger, level = 1, postPosKey = node.Key } };
            for (int i = 0; i < 4; i++) roster.Add(new CrewWorkerSaveData { id = 30 + i, role = CrewRules.Transporter, level = 1, postPosKey = CrewRules.NoPost });
            for (int i = 0; i < loaders; i++) roster.Add(new CrewWorkerSaveData { id = 10 + i, role = CrewRules.Loader, level = 1, postPosKey = dock.Key });
            return new CrewIdleInput
            {
                Config = Cfg, Roster = roster, Buildings = new List<CrewIdleBuilding> { node, dock }, SupplyStock = stock,
                OrderItems = new[] { "dyson_node" },
                MoneyValue = k => k == "ecosystem" ? EcoValue : k == "dyson_node" ? 500000d : 0d,
                Depth = k => k == "dyson_node" ? 9 : 0,
            };
        }

        [Test]
        public void Offline_DysonNodesAreMadeFromTheSupply_AndTheEcosystemsArePaidFor()
        {
            var s = CrewIdleAnalyzer.Analyze(NodeLine(1f / 7200f, stock: 10000));
            Assert.AreEqual(1d / 7200d, s.SupplyPerSecond, 1e-9, "one Ecosystem a node");
            Assert.AreEqual(1d / 7200d * EcoValue, s.SupplySpendPerSecond, 1e-6);
            Assert.AreEqual(s.GrossPerSecond - s.PayrollPerSecond - s.SupplySpendPerSecond, s.MoneyPerSecond, 1e-9, "the supply comes off the net");
            Assert.Greater(s.GrossPerSecond, 0d);
        }

        [Test]
        public void Offline_DysonNodesAreCappedBySupplyRate_BatchOverTrip()
        {
            // a line that could make a node every 10 s wants 0.1 Ecosystems/s; the trucks bring 10 / 300 = 0.0333
            var s = CrewIdleAnalyzer.Analyze(NodeLine(0.1f, stock: 1e9));
            Assert.AreEqual(10d / 300d, s.SupplyPerSecond, 1e-9);
            Assert.AreEqual("supply", s.Limit);
            Assert.AreEqual(10d / 300d * EcoValue, s.SupplySpendPerSecond, 1e-6);
        }

        [Test]
        public void Offline_DysonNodesAreCappedByBiologyStockAtSaveTime()
        {
            // 432 Ecosystems spread over the 12 h idle cap: 0.01 a second, below both the line's wish and the truck rate
            var s = CrewIdleAnalyzer.Analyze(NodeLine(0.1f, stock: 432));
            Assert.AreEqual(432d / CrewSupply.OfflineHorizonSeconds, s.SupplyPerSecond, 1e-9);
            Assert.AreEqual("supply", s.Limit);
            var none = CrewIdleAnalyzer.Analyze(NodeLine(0.1f, stock: 0));
            Assert.AreEqual(0d, none.SupplyPerSecond, 1e-12);
            Assert.AreEqual(0d, none.GrossPerSecond, 1e-9, "no Ecosystems, no nodes");
            Assert.AreEqual(0d, none.SupplySpendPerSecond, 1e-12);
        }

        [Test]
        public void Offline_TheSupplyIsLimitedByWhatTheLoadersCanUnload_AndTakesTheirTimeFromTheTrucks()
        {
            var one = CrewIdleAnalyzer.Analyze(NodeLine(0.1f, stock: 1e9, loaders: 1));   // 0.5 items/s: more than 0.0333
            Assert.AreEqual(10d / 300d, one.SupplyPerSecond, 1e-9);
            Assert.AreEqual(0.5f - 10f / 300f, one.LoadRate, 1e-4f, "unloading takes its share of the loaders' time");
            var none = CrewIdleAnalyzer.Analyze(NodeLine(0.1f, stock: 1e9, loaders: 0));
            Assert.AreEqual(0d, none.SupplyPerSecond, 1e-12, "no loaders: nothing is unloaded");
        }

        [Test]
        public void Offline_ThePlayersStockIsReadFromTheSave()
        {
            var save = new SaveData();
            int id = CrewItems.EcsId(CrewSupply.Item);
            Assert.AreEqual(0d, CrewIdleBuilder.SupplyStockIn(save));
            save.currentRun.inventoryKeys.Add("5"); save.currentRun.inventoryValues.Add(99);
            save.currentRun.inventoryKeys.Add(id.ToString()); save.currentRun.inventoryValues.Add(42);
            Assert.AreEqual(42d, CrewIdleBuilder.SupplyStockIn(save));
            Assert.AreEqual(0d, CrewIdleBuilder.SupplyStockIn(null));
        }

        // ── Saves ────────────────────────────────────────────────────────────

        [Test]
        public void TheSupplyState_RoundTripsThroughTheSaveJson()
        {
            var run = new CurrentRunData();
            run.crewSupply = new CrewSupplySaveData { active = true, timer = 123.5f, waiting = 6, unloadAcc = 0.25f, trips = 4 };
            var back = JsonUtility.FromJson<CurrentRunData>(JsonUtility.ToJson(run)).crewSupply;
            Assert.IsTrue(back.active);
            Assert.AreEqual(123.5f, back.timer);
            Assert.AreEqual(6, back.waiting);
            Assert.AreEqual(0.25f, back.unloadAcc);
            Assert.AreEqual(4, back.trips);
        }

        [Test]
        public void AnOlderSave_WithoutTheSupplyState_LoadsIdle()
        {
            var back = JsonUtility.FromJson<CurrentRunData>("{\"money\":5}");
            Assert.IsNotNull(back.crewSupply);
            Assert.IsFalse(back.crewSupply.active);
            Assert.AreEqual(0, back.crewSupply.waiting);
        }

        [Test]
        public void TheStepResumesFromASavedState_WhereItLeftOff()
        {
            var s = new CrewSupplySaveData();
            var h = new Host { Bio = 30 };
            Step(s, h, 100f);
            var copy = JsonUtility.FromJson<CrewSupplySaveData>(JsonUtility.ToJson(s));
            Assert.IsTrue(copy.active);
            var r = Step(copy, h, 200.1f);
            Assert.AreEqual(10, r.Arrived, "300 s in all, across the save");
        }
    }
}
