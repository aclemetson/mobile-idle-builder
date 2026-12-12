using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Unity.Core;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>C6a: crew power. The pure rules (<see cref="CrewPower"/>), the board's coal needs, ProductionSystem and CollectorSystem reading <see cref="CrewPowered"/>, the data and the base plant.</summary>
    [TestFixture]
    public class CrewPowerTests
    {
        static readonly CrewConfig Cfg = CrewConfig.Default;

        static CrewPowerNode Plant(int key, int x, int y, float supply = 0f, int w = 2, int h = 2) =>
            new CrewPowerNode { Key = key, MinX = x, MinY = y, MaxX = x + w - 1, MaxY = y + h - 1, Influence = 5f, Link = 6f, IsPlant = true, Supply = supply };

        static CrewPowerNode Pole(int key, int x, int y) =>
            new CrewPowerNode { Key = key, MinX = x, MinY = y, MaxX = x, MaxY = y, Influence = 5f, Link = 6f };

        static CrewPowerUser User(int key, int x, int y, float draw, bool working = true) =>
            new CrewPowerUser { Key = key, MinX = x, MinY = y, MaxX = x, MaxY = y, Draw = draw, Working = working };

        // ── Supply, draw, ratio ──────────────────────────────────────────────

        [Test]
        public void Supply_Is200TimesTheOperatorLevels_OnlyWhileThePlantHoldsCoal()
        {
            Assert.AreEqual(200f, CrewPower.PlantSupply(Cfg, 1f, 5));
            Assert.AreEqual(600f, CrewPower.PlantSupply(Cfg, 3f, 1), "one level-1 and one level-2 operator is 3 work units");
            Assert.AreEqual(0f, CrewPower.PlantSupply(Cfg, 3f, 0), "no coal, no power");
            Assert.AreEqual(0f, CrewPower.PlantSupply(Cfg, 0f, 10), "no operators, no power");
        }

        [Test]
        public void Supply_StrikersAndWalkersGiveNothing()
        {
            var ops = new List<CrewWorkerSaveData>
            {
                new CrewWorkerSaveData { id = 1, role = CrewRules.Operator, level = 1, postPosKey = 9 },
                new CrewWorkerSaveData { id = 2, role = CrewRules.Operator, level = 2, postPosKey = 9 },
                new CrewWorkerSaveData { id = 3, role = CrewRules.Operator, level = 1, postPosKey = 9, striking = true },
            };
            var arrived = new HashSet<int> { 1, 3 };   // worker 2 is still walking, worker 3 is on strike
            float units = CrewRules.WorkUnits(Cfg, ops, CrewRules.Operator, arrived);
            Assert.AreEqual(1f, units, "only the arrived, non-striking operator counts");
            Assert.AreEqual(200f, CrewPower.PlantSupply(Cfg, units, 4));
            Assert.AreEqual(0f, CrewPower.PlantSupply(Cfg, CrewRules.WorkUnits(Cfg, ops, CrewRules.Operator, new HashSet<int>()), 4), "nobody has arrived");
            ops[0].striking = true;
            Assert.AreEqual(0f, CrewRules.WorkUnits(Cfg, ops, CrewRules.Operator, new HashSet<int> { 1 }), "a striker gives 0");
        }

        [TestCase(0, 0f)] [TestCase(1, 100f)] [TestCase(2, 300f)] [TestCase(3, 500f)]
        public void Draw_FollowsThePowerClass(int powerClass, float ev) => Assert.AreEqual(ev, CrewPower.Draw(Cfg, powerClass));

        [Test]
        public void Ratio_IsMinOfOneAndSupplyOverDemand()
        {
            Assert.AreEqual(1f, CrewPower.Ratio(400f, 300f));
            Assert.AreEqual(1f, CrewPower.Ratio(300f, 300f));
            Assert.AreEqual(0.5f, CrewPower.Ratio(150f, 300f), 1e-6f);
            Assert.AreEqual(0f, CrewPower.Ratio(0f, 300f));
            Assert.AreEqual(1f, CrewPower.Ratio(0f, 0f), "nothing drawn, nothing short");
        }

        [Test]
        public void CoalBurn_IsMinOfSupplyAndDemandOver100_TimesPointThree_PerMinute()
        {
            Assert.AreEqual(0.6f, CrewPower.CoalPerMinute(Cfg, 400f, 200f), 1e-5f, "200 eV used");
            Assert.AreEqual(0.6f, CrewPower.CoalPerMinute(Cfg, 200f, 500f), 1e-5f, "supply is the cap when short");
            Assert.AreEqual(0f, CrewPower.CoalPerMinute(Cfg, 400f, 0f), "nothing used burns nothing");
            Assert.AreEqual(0.6f / 60f, CrewPower.CoalPerSecond(Cfg, 400f, 200f), 1e-6f);
        }

        [Test]
        public void CoalBurn_IsSpreadOverThePlantsThatHoldCoal()
        {
            Assert.AreEqual(1, CrewPower.PickPlant(new[] { 2, 7, 3 }), "the one holding the most gives first");
            Assert.AreEqual(0, CrewPower.PickPlant(new[] { 5, 5 }), "the first of equals");
            Assert.AreEqual(-1, CrewPower.PickPlant(new[] { 0, 0 }), "nobody has coal");
            var held = new List<int> { 3, 3 };
            for (int i = 0; i < 4; i++) held[CrewPower.PickPlant(held)]--;
            CollectionAssert.AreEqual(new[] { 1, 1 }, held, "four units come off two plants evenly");
        }

        [Test]
        public void CoalNeed_KeepsTenInStock()
        {
            Assert.AreEqual(10, CrewPower.CoalNeed(0));
            Assert.AreEqual(4, CrewPower.CoalNeed(6));
            Assert.AreEqual(0, CrewPower.CoalNeed(12));
        }

        // ── Networks ─────────────────────────────────────────────────────────

        [Test]
        public void Networks_PlantAndUsersInRange_ShareTheSupplyAsOneRatio()
        {
            var sol = CrewPower.Solve(new[] { Plant(90005, 9, 5, 400f) },
                new[] { User(10008, 10, 8, 300f), User(12008, 12, 8, 300f) });
            Assert.AreEqual(1, sol.Networks.Count);
            Assert.AreEqual(400f, sol.Networks[0].Supply);
            Assert.AreEqual(600f, sol.Networks[0].Demand);
            Assert.AreEqual(400f / 600f, sol.Networks[0].Ratio, 1e-6f);
            Assert.AreSame(sol.Networks[0], sol.NetworkFor(10008));
        }

        [Test]
        public void Networks_OnlyWorkingBuildingsDraw()
        {
            var sol = CrewPower.Solve(new[] { Plant(90005, 9, 5, 200f) },
                new[] { User(10008, 10, 8, 100f), User(12008, 12, 8, 100f, working: false) });
            Assert.AreEqual(100f, sol.Networks[0].Demand, "the idle one draws nothing");
            Assert.AreEqual(2, sol.Networks[0].Users, "but it is still on the network");
        }

        [Test]
        public void Networks_ABuildingOutOfRangeSitsOnNoNetwork_AndDoesNotRun()
        {
            var sol = CrewPower.Solve(new[] { Plant(90005, 9, 5, 400f) }, new[] { User(40040, 40, 40, 100f) });
            Assert.IsNull(sol.NetworkFor(40040));
            Assert.AreEqual(0f, CrewPower.BuildingRatio(1, sol.NetworkFor(40040)), "needs power and has no network");
            Assert.IsFalse(CrewPower.Runs(1, null));
            Assert.AreEqual(1f, CrewPower.BuildingRatio(0, null), "a class 0 building needs none");
            Assert.IsTrue(CrewPower.Runs(0, null));
        }

        [Test]
        public void Networks_ABuildingOnANetworkWithNoSupplyDoesNotRun()
        {
            var sol = CrewPower.Solve(new[] { Plant(90005, 9, 5, 0f) }, new[] { User(10008, 10, 8, 100f) });
            var net = sol.NetworkFor(10008);
            Assert.IsNotNull(net);
            Assert.AreEqual(0f, CrewPower.BuildingRatio(1, net));
            Assert.IsFalse(CrewPower.Runs(1, net), "no coal or no operators: no power");
        }

        [Test]
        public void Networks_APoleCarriesPowerToAFarBuilding_AndAPoleAloneIsNoNetwork()
        {
            var far = User(10016, 10, 16, 100f);
            var withoutPole = CrewPower.Solve(new[] { Plant(90005, 9, 5, 200f) }, new[] { far });
            Assert.IsNull(withoutPole.NetworkFor(10016), "y 16 is out of the plant's reach");

            var withPole = CrewPower.Solve(new[] { Plant(90005, 9, 5, 200f), Pole(100012, 10, 12) }, new[] { far });
            Assert.IsNotNull(withPole.NetworkFor(10016), "the pole links to the plant and covers the building");
            Assert.AreEqual(1, withPole.Networks.Count);

            var lonely = CrewPower.Solve(new[] { Pole(100012, 10, 12) }, new[] { far });
            Assert.AreEqual(0, lonely.Networks.Count, "a network needs a plant");
            Assert.IsNull(lonely.NetworkFor(10016));
        }

        [Test]
        public void Networks_TwoSeparatePlants_AreTwoNetworks_AndABuildingJoinsTheOneWithMoreSupply()
        {
            var nodes = new[] { Plant(30030, 3, 3, 200f), Plant(160160, 16, 16, 600f) };
            var sol = CrewPower.Solve(nodes, new[] { User(30040, 3, 7, 100f), User(160170, 16, 17, 100f) });
            Assert.AreEqual(2, sol.Networks.Count);
            Assert.AreEqual(200f, sol.NetworkFor(30040).Supply);
            Assert.AreEqual(600f, sol.NetworkFor(160170).Supply);

            // A building both plants reach joins the bigger one (PowerGridSystem's rule).
            var between = CrewPower.Solve(new[] { Plant(30030, 3, 3, 200f), Plant(140030, 14, 3, 600f) }, new[] { User(80030, 8, 3, 100f) });
            Assert.AreEqual(2, between.Networks.Count, "the plants are 9 tiles apart: too far to link");
            Assert.AreEqual(600f, between.NetworkFor(80030).Supply);
        }

        [Test]
        public void WorkedExample_OnePlant_TwoOperators_ARoasterAndARollingMill()
        {
            // Two level-1 operators, coal on hand: 400 eV. A Roaster (iron oxide, class 1) and a Rolling Mill (steel, class 1) both work: 200 eV.
            float supply = CrewPower.PlantSupply(Cfg, 2f, 8);
            float demand = CrewPower.Draw(Cfg, 1) + CrewPower.Draw(Cfg, 1);
            Assert.AreEqual(400f, supply);
            Assert.AreEqual(200f, demand);
            Assert.AreEqual(1f, CrewPower.Ratio(supply, demand));
            Assert.AreEqual(0.6f, CrewPower.CoalPerMinute(Cfg, supply, demand), 1e-5f, "200 eV used burns 0.6 coal a minute");
            // With one operator the plant makes 200 eV and the same two buildings are exactly met; a third class-1 building would brown out to 2/3.
            Assert.AreEqual(1f, CrewPower.Ratio(CrewPower.PlantSupply(Cfg, 1f, 8), 200f));
            Assert.AreEqual(200f / 300f, CrewPower.Ratio(CrewPower.PlantSupply(Cfg, 1f, 8), 300f), 1e-6f);
        }

        // ── The board ────────────────────────────────────────────────────────

        const int Coal = 7, Ore = 3, LabItem = 9;

        static CrewBoardBuilding StaffedPlant(int key, int held, bool running = true) =>
            new CrewBoardBuilding { Key = key, SpotX = 1, SpotY = 1, Running = running, IsPlant = true, PlantCoalItem = Coal, PlantCoal = held };

        static CrewBoardBuilding Pile(int key, int item, int qty)
        {
            var b = new CrewBoardBuilding { Key = key, SpotX = 2, SpotY = 2, IsPile = true, PileCapacity = 100, Running = false };
            b.Out[item] = qty;
            return b;
        }

        [Test]
        public void Board_AStaffedPlantWantsCoalUpToTen_LessWhatItHoldsAndWhatIsOnItsWay()
        {
            var plant = StaffedPlant(10010, 4);
            plant.Incoming[Coal] = 2;
            var needs = CrewJobBoard.OpenNeeds(new[] { plant }, Cfg);
            Assert.AreEqual(1, needs.Count);
            Assert.AreEqual(Coal, needs[0].Item);
            Assert.AreEqual(4, needs[0].Wanted, "10 - 4 held - 2 incoming");
            Assert.IsTrue(needs[0].IsCoal);
            Assert.IsFalse(needs[0].IsLab);
        }

        [Test]
        public void Board_AnUnstaffedOrFullPlantWantsNothing()
        {
            Assert.IsEmpty(CrewJobBoard.OpenNeeds(new[] { StaffedPlant(10010, 0, running: false) }, Cfg), "no operator posted");
            Assert.IsEmpty(CrewJobBoard.OpenNeeds(new[] { StaffedPlant(10010, 10) }, Cfg), "already at 10");
            var off = StaffedPlant(10010, 0);
            off.Priority = CrewPriority.Off;
            Assert.IsEmpty(CrewJobBoard.OpenNeeds(new[] { off }, Cfg), "transporters ignore an Off plant");
        }

        [Test]
        public void Board_CoalComesAfterTheLabGoods_AndBeforeTheBuildingInputs()
        {
            var lab = new CrewBoardBuilding { Key = 20020, SpotX = 5, SpotY = 5, IsLab = true, LabMode = CrewLabMode.Now };
            lab.LabWants.Add(new CrewLabWant { Item = LabItem, Remaining = 3, MoneyCost = 0 });
            var roaster = new CrewBoardBuilding { Key = 30030, SpotX = 3, SpotY = 3, Running = true };
            roaster.Inputs.Add(new CrewBoardInput { Item = Ore, RecipeQty = 2, Have = 0 });
            var plant = StaffedPlant(10010, 0);
            var needs = CrewJobBoard.OpenNeeds(new[] { roaster, plant, lab }, Cfg);   // listed in the wrong order on purpose
            Assert.AreEqual(3, needs.Count);
            Assert.IsTrue(needs[0].IsLab, "lab goods first");
            Assert.IsTrue(needs[1].IsCoal, "then coal");
            Assert.AreEqual(Ore, needs[2].Item, "then the building inputs");
            Assert.Less(CrewJobBoard.PrioLab, CrewJobBoard.PrioCoal);
            Assert.Less(CrewJobBoard.PrioCoal, CrewJobBoard.PrioInput);
        }

        [Test]
        public void Board_ATransporterHaulsCoalFromAPileToThePlant_AtCoalPriority()
        {
            var plans = CrewJobBoard.Plan(new[] { StaffedPlant(10010, 0), Pile(20020, Coal, 50) },
                new[] { new CrewBoardWorker { Id = 1, X = 2, Y = 2, Level = 1 } }, Cfg);
            Assert.AreEqual(1, plans.Count);
            Assert.AreEqual(Coal, plans[0].Item);
            Assert.AreEqual(10010, plans[0].Dest);
            Assert.AreEqual(20020, plans[0].Source);
            Assert.AreEqual(CrewJobBoard.PrioCoal, plans[0].Priority);
            Assert.AreEqual(8, plans[0].Qty, "a level-1 cart carries 8");
        }

        // ── Production and harvesting read CrewPowered ───────────────────────

        [TestFixture]
        public class SystemTests
        {
            World _world; EntityManager _em;

            [SetUp] public void SetUp() { _world = new World("CrewPowerTest"); _em = _world.EntityManager; }
            [TearDown] public void TearDown() { if (_world.IsCreated) _world.Dispose(); }

            void Tick<T>(float dt) where T : unmanaged, ISystem
            {
                if (_world.GetExistingSystem<T>() == SystemHandle.Null)
                {
                    var sim = _world.CreateSystemManaged<SimulationSystemGroup>();
                    sim.AddSystemToUpdateList(_world.CreateSystem<T>());
                    sim.SortSystems();
                }
                _world.SetTime(new TimeData(0, dt));
                _world.Update();
            }

            // The CrewStaff test pattern (CrewStaffSystemTests): a crafter with its inputs in the global inventory, staffed at WorkMult 1.
            Entity Crafter(float? powerRatio)
            {
                var player = _em.CreateEntity();
                _em.AddComponent<PlayerInventoryTag>(player);
                var inv = _em.AddBuffer<InventorySlot>(player);
                SlotBufferUtils.AddToInventory(ref inv, 1, 50);
                var e = _em.CreateEntity();
                _em.AddComponentData(e, new BuildingData { IsActive = true, ProductionSpeed = 1f });
                _em.AddComponentData(e, new RecipeProcessData { RecipeID = 1, CraftTime = 10f });
                _em.AddBuffer<RecipeInputSlot>(e).Add(new RecipeInputSlot { ItemID = 1, Quantity = 2 });
                _em.AddBuffer<RecipeOutputSlot>(e).Add(new RecipeOutputSlot { ItemID = 4, Quantity = 1 });
                _em.AddBuffer<BuildingInputSlot>(e);
                _em.AddBuffer<BuildingOutputSlot>(e);
                _em.AddComponentData(e, new BuildingInventoryConfig { OutputCapacity = 20, InputCapacity = 20 });
                _em.AddComponentData(e, new CrewStaff { WorkMult = 1f });
                if (powerRatio.HasValue) _em.AddComponentData(e, new CrewPowered { Ratio = powerRatio.Value });
                return e;
            }

            Entity Harvester(float? powerRatio)
            {
                var e = _em.CreateEntity();
                _em.AddComponentData(e, new CollectorData { OutputRate = 1f, Timer = 0f });
                _em.AddComponentData(e, new BuildingData { IsActive = true });
                _em.AddBuffer<RecipeOutputSlot>(e).Add(new RecipeOutputSlot { ItemID = 3, Quantity = 1 });
                _em.AddBuffer<BuildingOutputSlot>(e);
                _em.AddComponentData(e, new BuildingInventoryConfig { OutputCapacity = 20 });
                _em.AddComponentData(e, new CrewStaff { WorkMult = 1f });
                if (powerRatio.HasValue) _em.AddComponentData(e, new CrewPowered { Ratio = powerRatio.Value });
                return e;
            }

            float Progress(Entity e) => _em.GetComponentData<RecipeProcessData>(e).Progress;

            [Test]
            public void Production_AtRatioOneHalf_RunsAtHalfSpeed()
            {
                var full = Crafter(1f);
                Tick<ProductionSystem>(1f);
                float one = Progress(full);
                Assert.AreEqual(1f, one, 1e-4f);

                _world.Dispose(); SetUp();
                var half = Crafter(0.5f);
                Tick<ProductionSystem>(1f);
                Assert.AreEqual(0.5f * one, Progress(half), 1e-4f, "work x ratio");
            }

            [Test]
            public void Production_WithNoNetwork_DoesNotRun()
            {
                var e = Crafter(0f);
                Tick<ProductionSystem>(1f);
                Assert.AreEqual(0f, Progress(e), "no power: no progress");
                Assert.IsFalse(_em.GetComponentData<RecipeProcessData>(e).IsCrafting, "and it never starts");
            }

            [Test]
            public void Production_WithoutCrewPowered_RunsAsBefore()
            {
                var e = Crafter(null);
                Tick<ProductionSystem>(1f);
                Assert.AreEqual(1f, Progress(e), 1e-4f, "other worlds carry no CrewPowered");
            }

            [Test]
            public void Collector_ARatioHoldsTheTimer_AndZeroStopsIt()
            {
                var half = Harvester(0.5f);
                Tick<CollectorSystem>(1f);
                Assert.AreEqual(0.5f, _em.GetComponentData<CollectorData>(half).Timer, 1e-4f);

                _world.Dispose(); SetUp();
                var none = Harvester(0f);
                Tick<CollectorSystem>(5f);
                Assert.AreEqual(0f, _em.GetComponentData<CollectorData>(none).Timer, 1e-5f);
                Assert.AreEqual(0, SlotBufferUtils.CountInOutputBuffer(_em.GetBuffer<BuildingOutputSlot>(none), 3));
            }
        }

        // ── Data ─────────────────────────────────────────────────────────────

        static SiteSO Foundry() => Resources.Load<SiteDatabaseSO>("SiteDatabase").allSites.Single(s => s.id == "site_foundry");
        static BuildingSO Building(string id) => Resources.Load<BuildingDatabaseSO>("BuildingDatabase").allBuildings.Single(b => b != null && b.id == id);
        static RecipeSO Recipe(string id) => Resources.Load<RecipeDatabaseSO>("RecipeDatabase").allRecipes.Single(r => r != null && r.id == id);

        static GameConfigSO Config()
        {
            var so = UnityEditor.AssetDatabase.LoadAssetAtPath<GameConfigSO>("Assets/Data/settings/game_config.asset");
            Assert.IsNotNull(so, "game config asset");
            return so;
        }

        [Test]
        public void Data_TheConstantsAreTheSimsDefaults()
        {
            var c = CrewConfig.From(Config());
            Assert.AreEqual(200f, c.EvPerOperator);
            Assert.AreEqual(100f, c.DrawEv);
            Assert.AreEqual(300f, c.DrawEvElectro);
            Assert.AreEqual(500f, c.DrawEvAntimatter);
            Assert.AreEqual(0.3f, c.CoalUse, 1e-6f);
            Assert.AreEqual(3, c.PlantSlots);
            Assert.AreEqual(5000, c.PlantCost);
        }

        // The crew sim's CHAIN "powered" column (docs/crew-plan crew_sim.py), by the game's recipe ids.
        static readonly Dictionary<string, int> SimChain = new Dictionary<string, int>
        {
            { "iron_oxide", 1 }, { "pig_iron", 1 }, { "steel", 1 }, { "alumina", 1 }, { "aluminium_ingot", 2 }, { "copper_cathode", 1 },
            { "copper_wire", 1 }, { "titanium_alloy", 1 }, { "carbon_fiber", 1 }, { "metallurgical_silicon", 1 }, { "semiconductor_wafer", 1 },
            { "aerogel", 1 }, { "superconductor", 1 }, { "metamaterial", 1 }, { "circuit_board", 1 }, { "plasma_containment_ring", 1 },
            { "orbital_frame", 1 }, { "quantum_processor", 1 }, { "antimatter_cell", 3 }, { "graviton_lens", 1 }, { "dyson_node", 1 },
        };

        [Test]
        public void Data_CrewPowerOnRecipes_MatchesTheSimsChain()
        {
            foreach (var kv in SimChain) Assert.AreEqual(kv.Value, Recipe(kv.Key).crewPower, kv.Key);
            foreach (var id in new[] { "collect_hematite", "collect_silica", "collect_coal", "collect_bauxite", "collect_chalcopyrite", "collect_rutile" })
                Assert.AreEqual(0, Recipe(id).crewPower, id + ": harvesters need no power");
        }

        [Test]
        public void Data_ThePlantIsAFreeBaseBuilding_AtItsCell_ClearOfTheDockLabVeinsAndSpawn()
        {
            var site = Foundry();
            var bb = site.baseBuildings.Single(b => b.buildingId == "coal_power_plant");
            Assert.AreEqual(new Vector2Int(9, 5), new Vector2Int(bb.x, bb.y), "the plant's cell");
            var plant = Building("coal_power_plant");
            Assert.AreEqual(new Vector2Int(2, 2), plant.footprint);
            Assert.AreEqual("operator", plant.crewRole, "site role operator");
            Assert.AreEqual(WorldGate.Engineering, plant.world);
            Assert.IsTrue(plant.isPowerSource);
            Assert.IsFalse(plant.baseOnly, "buildable: more plants can be placed");

            var area = BuildAreaRules.Area(0, 22, 22);
            var taken = new HashSet<Vector2Int>();
            foreach (var other in site.baseBuildings.Where(b => b.buildingId != "coal_power_plant"))
            {
                var fp = Building(other.buildingId).footprint;
                for (int x = 0; x < fp.x; x++) for (int y = 0; y < fp.y; y++) taken.Add(new Vector2Int(other.x + x, other.y + y));
            }
            for (int x = 0; x < plant.footprint.x; x++)
                for (int y = 0; y < plant.footprint.y; y++)
                {
                    var c = new Vector2Int(bb.x + x, bb.y + y);
                    Assert.IsTrue(area.Contains(c), $"{c} is inside the starting area");
                    Assert.IsFalse(taken.Contains(c), $"{c} is under the dock or the lab");
                    Assert.IsFalse(site.baseFields.Any(f => f.x == c.x && f.y == c.y), $"{c} is not a base vein");
                    Assert.AreNotEqual(site.crewSpawn, c, "not the spawn");
                }
        }

        [Test]
        public void Data_AnExtraPlantCosts5000_ThePoleCosts300_BothAreCrewWorldOnly()
        {
            Assert.AreEqual(5000, Building("coal_power_plant").moneyCost);
            Assert.AreEqual(300, Building("power_pole").moneyCost);
            Assert.AreEqual(WorldGate.Engineering, Building("power_pole").world);
            Assert.AreEqual(new Vector2Int(1, 1), Building("power_pole").footprint);
            Assert.IsTrue(Building("power_pole").isPowerSource);
            Assert.AreEqual(0f, Building("power_pole").baseOutputEV, "a relay makes no eV");
            var relay = Building("power_relay");
            // The pole kept the relay's old level-1 reach (5 / 6) when #909 shrank the Physics relay: it has no upgrades.
            Assert.AreEqual(5f, Building("power_pole").influenceRadiusTiles, "the pole's influence radius");
            Assert.AreEqual(6f, Building("power_pole").linkRadiusTiles, "the pole's link radius");
            Assert.AreEqual(WorldGate.Physics, relay.world, "the Physics relay is untouched");
        }

        [Test]
        public void Data_OperatorIsHireable_At15()
        {
            var cfg = CrewConfig.From(Config());
            Assert.IsTrue(cfg.TryRole(CrewRules.Operator, out var def));
            Assert.IsTrue(def.hireable);
            Assert.AreEqual(15f, def.salary);
            Assert.AreEqual(CrewResult.Ok, CrewRules.CanHire(cfg, new List<CrewWorkerSaveData>(), 0, 2000, CrewRules.Operator));
        }

        [Test]
        public void Data_ThePlantHasThreeOperatorSlots_AndTheOtherBuildingsKeepTwo()
        {
            Assert.AreEqual(3, CrewConfig.From(Config()).PlantSlots);
            Assert.AreEqual(2, CrewConfig.From(Config()).SlotsPerBuilding);
        }

        // ── The base plant can't be moved or removed; extras can ─────────────

        [Test]
        public void BasePlant_CantBeMovedOrRemoved_ButAnExtraCan()
        {
            var site = Foundry();
            var plant = Building("coal_power_plant");
            Assert.IsFalse(BaseBuildingRules.CanRemoveAt(plant, 9, 5, site.baseBuildings), "the base plant");
            Assert.IsFalse(BaseBuildingRules.CanMoveAt(plant, 9, 5, site.baseBuildings));
            Assert.IsTrue(BaseBuildingRules.CanRemoveAt(plant, 4, 12, site.baseBuildings), "an extra plant elsewhere");
            Assert.IsTrue(BaseBuildingRules.CanMoveAt(plant, 4, 12, site.baseBuildings));
            Assert.IsFalse(BaseBuildingRules.CanRemoveAt(Building("truck_dock"), 14, 3, site.baseBuildings), "the dock is still base-only");
            Assert.IsTrue(BaseBuildingRules.CanRemoveAt(Building("power_pole"), 9, 5, site.baseBuildings), "a pole on that cell is just a pole");
            Assert.IsTrue(BaseBuildingRules.CanRemoveAt(plant, 9, 5, null), "no site data, no protection");
        }

        [Test]
        public void MissingBaseBuildings_AddTheFirstPlant_OnAnOldSave()
        {
            var site = Foundry();
            var missing = BaseBuildingRules.Missing(site.baseBuildings, id => id != "coal_power_plant", bb => true);
            Assert.AreEqual(1, missing.Count);
            Assert.AreEqual("coal_power_plant", missing[0].BuildingId);
            Assert.AreEqual(new Vector2Int(9, 5), missing[0].Cell);
        }

        // ── The Jobs view ────────────────────────────────────────────────────

        [Test]
        public void JobsView_ACoalNeedCarriesTheCoalBadge()
        {
            var m = CrewJobView.Build(new[] { StaffedPlant(10010, 2) }, Cfg, new List<CrewViewWorker>(), k => "Plant", i => "Coal");
            Assert.AreEqual(1, m.Waiting.Count);
            Assert.IsTrue(m.Waiting[0].IsCoal);
            Assert.IsFalse(m.Waiting[0].IsLab || m.Waiting[0].IsOrder);
            Assert.AreEqual("Coal", m.Waiting[0].CoalBadge);
        }

        // ── The inspector words ──────────────────────────────────────────────

        [Test]
        public void Text_ThePlantSaysWhyItMakesNothing()
        {
            Assert.AreEqual("no operators", CrewText.PlantStatus(0f, 5, 0f));
            Assert.AreEqual("no operators", CrewText.PlantStatus(0f, 0, 0f), "no operators comes first");
            Assert.AreEqual("no coal", CrewText.PlantStatus(2f, 0, 0f));
            Assert.AreEqual("400 kW", CrewText.PlantStatus(2f, 3, 400f));
        }

        [Test]
        public void Text_ABuildingSaysItsPowerOrNoPower()
        {
            Assert.AreEqual("", CrewText.BuildingPowerText(0, true, 1f, 0f), "a building that needs none says nothing");
            Assert.AreEqual("Power: 64% (draws 100 kW)", CrewText.BuildingPowerText(1, true, 0.64f, 100f));
            Assert.AreEqual("Power: no power (draws 300 kW)", CrewText.BuildingPowerText(2, false, 0f, 300f));
            Assert.AreEqual("Power: no power (draws 100 kW)", CrewText.BuildingPowerText(1, true, 0f, 100f), "a network with no supply");
        }
    }
}
