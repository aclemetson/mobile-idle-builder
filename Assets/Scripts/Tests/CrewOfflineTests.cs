using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// C9: the crew world offline. The analyzer first (the C5a worked example, then each limit), then the wear floor, the payout paths and the
    /// saves, then the parity of the snapshot against a tick-by-tick run of the live truck rules.
    /// </summary>
    [TestFixture]
    public class CrewOfflineTests
    {
        static readonly CrewConfig Cfg = new CrewConfig { WorkRate = 1f };   // the rules below are pinned at one work unit; the work rate has its own test

        // ── The C5a worked example: one Roaster, 2 loaders, 3 transporters ───

        const double OxideValue = 209.3, HematiteValue = 34.8;

        static int Key(int x, int y) => CrewRules.PosKey(x, y);

        static CrewWorkerSaveData Worker(int id, string role, int post = CrewRules.NoPost, int level = 1, bool striking = false) =>
            new CrewWorkerSaveData { id = id, role = role, level = level, postPosKey = post, striking = striking };

        static CrewIdleBuilding Harvester(int x, int y, string item, float rate) => new CrewIdleBuilding
        {
            Key = Key(x, y), MinX = x, MinY = y, MaxX = x, MaxY = y, BuildingId = "metal_harvester", IsCollector = true, Wears = true,
            Role = CrewRules.Miner, OutputItem = item, CraftsPerSecond = rate,
        };

        static CrewIdleBuilding Roaster(int x, int y, int powerClass = 0) => new CrewIdleBuilding
        {
            Key = Key(x, y), MinX = x, MinY = y, MaxX = x + 1, MaxY = y + 1, BuildingId = "roaster", Wears = true,
            Role = CrewRules.Smelter, OutputItem = "iron_oxide", OutputQty = 1,
            InputItems = new[] { "hematite" }, InputQty = new[] { 2 }, CraftsPerSecond = 1f / 90f, PowerClass = powerClass,
        };

        static CrewIdleBuilding Dock() => new CrewIdleBuilding
        {
            Key = Key(14, 3), MinX = 14, MinY = 3, MaxX = 16, MaxY = 4, BuildingId = CrewService.DockId, IsDock = true, Wears = true, Role = CrewRules.Loader,
        };

        static CrewIdleBuilding Plant(int x, int y) => new CrewIdleBuilding
        {
            Key = Key(x, y), MinX = x, MinY = y, MaxX = x + 1, MaxY = y + 1, BuildingId = CrewService.PlantId, IsPlant = true, Wears = true,
            Role = CrewRules.Operator, Influence = 5f, Link = 6f,
        };

        /// <summary>
        /// Hematite harvester (1/45 s, exactly what the Roaster uses), the Roaster, the dock, a miner, a smelter, 2 loaders, 3 transporters.
        /// Only iron oxide is ordered (the example: hematite is not a product the company makes for orders).
        /// </summary>
        static CrewIdleInput Example(CrewConfig cfg = null)
        {
            var harvester = Harvester(3, 8, "hematite", 1f / 45f);
            var roaster = Roaster(6, 5);
            var dock = Dock();
            var roster = new List<CrewWorkerSaveData>
            {
                Worker(1, CrewRules.Miner, harvester.Key), Worker(2, CrewRules.Smelter, roaster.Key),
                Worker(3, CrewRules.Loader, dock.Key), Worker(4, CrewRules.Loader, dock.Key),
                Worker(5, CrewRules.Transporter), Worker(6, CrewRules.Transporter), Worker(7, CrewRules.Transporter),
            };
            return new CrewIdleInput
            {
                Config = cfg ?? Cfg,
                Roster = roster,
                Buildings = new List<CrewIdleBuilding> { harvester, roaster, dock },
                OrderItems = new[] { "iron_oxide" },
                MoneyValue = item => item == "iron_oxide" ? OxideValue : item == "hematite" ? HematiteValue : 0d,
                Depth = item => item == "iron_oxide" ? 1 : 0,
            };
        }

        static double Payroll(CrewIdleInput i) => CrewRules.Payroll(i.Config, i.Roster) / i.Config.PaydaySeconds;

        // ── Analyzer ─────────────────────────────────────────────────────────

        [Test]
        public void OneChainFactory_PaysTheOrderPrice_ForWhatItMakes()
        {
            var inp = Example();
            var s = CrewIdleAnalyzer.Analyze(inp);

            double oxidePerSecond = 1d / 90d;
            double orderPrice = OxideValue * (1d + Cfg.OrderPremium * 1);   // value x (1 + 0.1 x depth)
            Assert.AreEqual(oxidePerSecond * orderPrice, s.OrderPerSecond, 1e-5, "20 oxide pay 20 x 209.3 x 1.1 = $4,604.60");
            Assert.AreEqual(0d, s.SpotPerSecond, 1e-9, "nothing is left over: the harvester makes exactly what the Roaster uses");
            Assert.AreEqual(2, s.Bays, "two loaders open two bays");
            Assert.AreEqual(1f, s.LoadRate, 1e-6, "2 loaders x 0.5 items/s");
            Assert.AreEqual("none", s.Limit);
            var shipment = s.Shipments.Find(x => x.Item == "iron_oxide");
            Assert.IsNotNull(shipment);
            Assert.AreEqual(oxidePerSecond, shipment.PerSecond, 1e-7);
            Assert.IsFalse(shipment.Spot);
        }

        [Test]
        public void Payroll_IsSubtracted_PerSecond()
        {
            var inp = Example();
            var s = CrewIdleAnalyzer.Analyze(inp);
            // 1 miner 15 + 1 smelter 25 + 2 loaders 20 + 3 transporters 30 = $90 a payday of 60 s.
            Assert.AreEqual(90d / 60d, s.PayrollPerSecond, 1e-9);
            Assert.AreEqual(s.GrossPerSecond - 1.5d, s.MoneyPerSecond, 1e-9);
            Assert.Greater(s.MoneyPerSecond, 0d);
            Assert.IsFalse(s.Striking);
        }

        [Test]
        public void NetOfZeroOrLess_IsStriking_EarnsNothingAndOwesNothing()
        {
            var inp = Example();
            inp.MoneyValue = item => 1d;   // a few cents a second: the $90 payroll swamps it
            var s = CrewIdleAnalyzer.Analyze(inp);
            Assert.Greater(s.GrossPerSecond, 0d);
            Assert.Less(s.GrossPerSecond, s.PayrollPerSecond);
            Assert.AreEqual(0d, s.MoneyPerSecond, "no negative money: being away starts no debt");
            Assert.IsTrue(s.Striking);
            Assert.AreEqual("strike", s.Limit);
        }

        [Test]
        public void ABuildingStillUnderConstruction_MakesNothing()
        {
            var inp = Example();
            inp.Buildings[1].UnderConstruction = true;   // the Roaster is a site
            var s = CrewIdleAnalyzer.Analyze(inp);
            Assert.AreEqual(0d, s.OrderPerSecond, 1e-12);
            Assert.AreEqual(0d, s.MoneyPerSecond);
        }

        [Test]
        public void AnUnstaffedBuilding_DoesNotRun_AndAStrikingWorkerCountsNothing()
        {
            var inp = Example();
            ((List<CrewWorkerSaveData>)inp.Roster)[1].postPosKey = CrewRules.NoPost;   // the smelter leaves
            Assert.AreEqual(0d, CrewIdleAnalyzer.Analyze(inp).OrderPerSecond, 1e-12);

            inp = Example();
            ((List<CrewWorkerSaveData>)inp.Roster)[0].striking = true;                 // the miner is on strike: no hematite
            Assert.AreEqual(0d, CrewIdleAnalyzer.Analyze(inp).OrderPerSecond, 1e-12);
        }

        [Test]
        public void TransportShortage_ScalesEveryFlowDownEvenly()
        {
            var rich = Example();
            rich.MoneyValue = item => 1000d * (item == "iron_oxide" ? OxideValue : HematiteValue);   // pay swamps the payroll: no strike
            var full = CrewIdleAnalyzer.Analyze(rich);

            var cfg = new CrewConfig { WorkRate = 1f };
            cfg.CartCapacity = 1;       // a cart holds 1
            cfg.HaulSpeed = 0.02f;      // and they walk slowly
            var slowInput = Example(cfg);
            slowInput.MoneyValue = rich.MoneyValue;
            var slow = CrewIdleAnalyzer.Analyze(slowInput);

            Assert.AreEqual("transport", slow.Limit);
            Assert.Less(slow.TransportScale, 1f);
            Assert.Greater(slow.TransportScale, 0f);
            Assert.AreEqual(full.OrderPerSecond * slow.TransportScale, slow.OrderPerSecond, 1e-3, "the oxide shipped falls by the same share");
        }

        [Test]
        public void TheTransportLimit_IsCartsXSpeedOverTwiceTheTrip()
        {
            var cfg = new CrewConfig { WorkRate = 1f };
            cfg.CartCapacity = 1;
            cfg.HaulSpeed = 0.02f;
            var inp = Example(cfg);
            var s = CrewIdleAnalyzer.Analyze(inp);

            // Flows the example carries at full speed: 2/45 hematite to the Roaster and 1/90 oxide to the dock.
            double hematite = 1d / 45d, oxide = 1d / 90d;   // hematite: 2 per 90 s craft = 1/45
            double carry = hematite + oxide;
            double tripHematite = Math.Abs(3 - 6.5) + Math.Abs(8 - 5.5);   // harvester (3,8) to the Roaster's centre (6.5, 5.5)
            double tripOxide = Math.Abs(6.5 - 15) + Math.Abs(5.5 - 3.5);   // Roaster to the dock's centre (15, 3.5)
            double trip = (hematite * tripHematite + oxide * tripOxide) / carry;
            double capacity = 3 * 1 * 0.02 / (2 * trip);
            Assert.AreEqual(Math.Min(1d, capacity / carry), s.TransportScale, 1e-4);
        }

        [Test]
        public void NoTransporters_NothingMoves_SoNothingIsEarned()
        {
            var inp = Example();
            ((List<CrewWorkerSaveData>)inp.Roster).RemoveAll(w => w.role == CrewRules.Transporter);
            var s = CrewIdleAnalyzer.Analyze(inp);
            Assert.AreEqual(0f, s.TransportScale);
            Assert.AreEqual(0d, s.MoneyPerSecond);
        }

        [Test]
        public void SlowLoaders_CapTheTrucks_AndMoreLoadersLiftIt()
        {
            // Lots of surplus iron oxide (a big harvest of it) so the trucks, not the supply, are the limit.
            CrewIdleInput Rich(CrewConfig cfg, int loaders)
            {
                var inp = Example(cfg);
                inp.Buildings[0] = Harvester(3, 8, "iron_oxide", 5f);   // 5 oxide a second: far more than any truck takes
                inp.Buildings[0].Role = CrewRules.Miner;
                ((List<CrewWorkerSaveData>)inp.Roster).RemoveAll(w => w.role == CrewRules.Loader);
                for (int i = 0; i < loaders; i++) ((List<CrewWorkerSaveData>)inp.Roster).Add(Worker(20 + i, CrewRules.Loader, inp.Buildings[2].Key));
                return inp;
            }

            var cfgSlow = new CrewConfig { WorkRate = 1f };
            cfgSlow.LoadRate = 0.05f;   // each loader loads 1 item per 20 s: a 20-item truck takes 400 s to load
            cfgSlow.CartCapacity = 1000;
            var slow = CrewIdleAnalyzer.Analyze(Rich(cfgSlow, 1));
            Assert.AreEqual("loading", slow.Limit, "load time dominates the truck cycle");
            double expectedOrders = 1 * 20d / (60d + 20d / 0.05d);   // one bay: size / (turnaround + load time)
            Assert.AreEqual(expectedOrders, slow.OrderDemand, 1e-9);
            Assert.AreEqual(expectedOrders, slow.Shipments.Find(x => !x.Spot && x.Item == "iron_oxide").PerSecond, 1e-9);

            var cfgFast = new CrewConfig { WorkRate = 1f };
            cfgFast.CartCapacity = 1000;
            var fast = CrewIdleAnalyzer.Analyze(Rich(cfgFast, 2));
            Assert.Greater(fast.OrderDemand, slow.OrderDemand * 5d, "faster loaders and a second bay ship much more");
        }

        [Test]
        public void TheOrderDemand_CapsShipments_AndTheRestSellsAtTheSpotRate()
        {
            var cfg = new CrewConfig { WorkRate = 1f };
            cfg.CartCapacity = 1000;
            var inp = Example(cfg);
            inp.Buildings[0] = Harvester(3, 8, "iron_oxide", 5f);
            ((List<CrewWorkerSaveData>)inp.Roster).RemoveAll(w => w.role == CrewRules.Loader);
            ((List<CrewWorkerSaveData>)inp.Roster).Add(Worker(30, CrewRules.Loader, inp.Buildings[2].Key));
            ((List<CrewWorkerSaveData>)inp.Roster).Add(Worker(31, CrewRules.Loader, inp.Buildings[2].Key));
            var s = CrewIdleAnalyzer.Analyze(inp);

            double demand = 2 * 20d / (60d + 20d / 1d);   // 2 bays, loaded at 1 item/s
            Assert.AreEqual(demand, s.OrderDemand, 1e-9);
            Assert.AreEqual("orders", s.Limit);
            var order = s.Shipments.Find(x => x.Item == "iron_oxide" && !x.Spot);
            var spot = s.Shipments.Find(x => x.Item == "iron_oxide" && x.Spot);
            Assert.AreEqual(demand, order.PerSecond, 1e-9);
            Assert.AreEqual(5d - demand, spot.PerSecond, 1e-6, "everything beyond the order demand is surplus");
            Assert.AreEqual(spot.PerSecond * OxideValue * Cfg.VeinPrice, spot.PayPerSecond, 1e-6, "spot = 0.8 x money value, no premium");
            Assert.AreEqual(order.PerSecond * OxideValue * 1.1d, order.PayPerSecond, 1e-6);
        }

        [Test]
        public void SurplusOfAnItemNobodyOrders_SellsAtTheSpotRate()
        {
            var inp = Example();
            inp.OrderItems = Array.Empty<string>();   // no truck orders anything
            var s = CrewIdleAnalyzer.Analyze(inp);
            Assert.AreEqual(0d, s.OrderPerSecond, 1e-12);
            Assert.AreEqual(1d / 90d * OxideValue * Cfg.VeinPrice, s.SpotPerSecond, 1e-5);
        }

        [Test]
        public void ADockWithNoLoaders_ShipsNothing_ButSurplusStillSellsAtSpot()
        {
            var inp = Example();
            ((List<CrewWorkerSaveData>)inp.Roster).RemoveAll(w => w.role == CrewRules.Loader);
            var s = CrewIdleAnalyzer.Analyze(inp);
            Assert.AreEqual(0d, s.OrderPerSecond, 1e-12, "no loaders, no truck leaves");
            Assert.Greater(s.SpotPerSecond, 0d);
        }

        [Test]
        public void ItemsHeldForTheSphere_AreNeitherOrderedNorSold()
        {
            var inp = Example();
            inp.Hold = item => item == "iron_oxide" ? 100 : 0;
            var s = CrewIdleAnalyzer.Analyze(inp);
            Assert.AreEqual(0d, s.GrossPerSecond, 1e-12);
        }

        [Test]
        public void ConditionScalesTheOutput_AndABrokenBuildingMakesNothing()
        {
            double Oxide(float condition)
            {
                var inp = Example();
                inp.Buildings[1].Condition = condition;
                var s = CrewIdleAnalyzer.Analyze(inp);
                var sh = s.Shipments.Find(x => x.Item == "iron_oxide" && !x.Spot);
                return sh == null ? 0d : sh.PerSecond;
            }
            double full = Oxide(100f);
            Assert.AreEqual(full, Oxide(50f), 1e-12, "50% is still full speed");
            Assert.AreEqual(full * 0.5, Oxide(25f), 1e-9, "below 50% it is condition / 50");
            Assert.AreEqual(0d, Oxide(0f), "broken: stops");
        }

        [Test]
        public void ADockOfPoorCondition_LoadsSlower()
        {
            var inp = Example();
            inp.Buildings[2].Condition = 25f;
            var s = CrewIdleAnalyzer.Analyze(inp);
            Assert.AreEqual(0.5f, s.LoadRate, 1e-6, "2 loaders x 0.5/s x 0.5");
        }

        [Test]
        public void Power_ScalesTheBuildingsOnItsNetwork_ByTheNetworksRatio()
        {
            CrewIdleInput Powered(int powerClass, int operators)
            {
                var inp = Example();
                inp.Buildings[1] = Roaster(6, 5, powerClass);
                var plant = Plant(8, 5);                                             // beside the Roaster: inside its influence
                var coal = Harvester(1, 8, "coal", 0.02f);                            // staffed coal supply: the plant is stocked
                inp.Buildings.Add(plant);
                inp.Buildings.Add(coal);
                var roster = (List<CrewWorkerSaveData>)inp.Roster;
                for (int i = 0; i < operators; i++) roster.Add(Worker(40 + i, CrewRules.Operator, plant.Key));
                roster.Add(Worker(50, CrewRules.Miner, coal.Key));
                return inp;
            }
            double Oxide(CrewIdleInput inp) =>
                CrewIdleAnalyzer.Analyze(inp).Shipments.Find(x => x.Item == "iron_oxide" && !x.Spot)?.PerSecond ?? 0d;

            double unpowered = Oxide(Example());
            Assert.AreEqual(unpowered, Oxide(Powered(0, 0)), 1e-12, "a building that needs no power ignores the plant");
            Assert.AreEqual(unpowered, Oxide(Powered(1, 1)), 1e-12, "200 eV against a 100 eV draw: full speed");
            Assert.AreEqual(unpowered * 0.4, Oxide(Powered(3, 1)), 1e-9, "200 eV against a 500 eV draw: ratio 0.4");
            Assert.AreEqual(0d, Oxide(Powered(1, 0)), 1e-12, "a plant with no operator makes none: the building does not run");
        }

        [Test]
        public void ThePowerNeedsCoal_AStaffedHarvesterKeepsThePlantGoing()
        {
            var inp = Example();
            inp.Buildings[1] = Roaster(6, 5, 1);
            inp.Buildings.Add(Plant(8, 5));
            ((List<CrewWorkerSaveData>)inp.Roster).Add(Worker(40, CrewRules.Operator, inp.Buildings[3].Key));
            var s = CrewIdleAnalyzer.Analyze(inp);   // no coal harvester anywhere
            Assert.AreEqual(0d, s.OrderPerSecond, 1e-12, "no coal on hand: the plant makes no power, so the Roaster is stopped");
        }

        [Test]
        public void ABuildingSwitchedOff_AndGlobalMultipliers()
        {
            var off = Example();
            off.Buildings[1].Off = true;
            Assert.AreEqual(0d, CrewIdleAnalyzer.Analyze(off).OrderPerSecond, 1e-12);

            var fast = Example();
            fast.GlobalSpeed = 2f;   // prestige speed
            fast.OutputMult = 1f;
            var s = CrewIdleAnalyzer.Analyze(fast);
            Assert.AreEqual(2d / 90d * OxideValue * 1.1d, s.OrderPerSecond, 1e-5);
        }

        [Test]
        public void AnEmptyOrMissingFactory_IsZeroWithoutErrors()
        {
            Assert.AreEqual(0d, CrewIdleAnalyzer.Analyze(new CrewIdleInput()).MoneyPerSecond);
            Assert.AreEqual(0d, CrewIdleAnalyzer.Analyze(null).MoneyPerSecond);
        }

        // ── Wear ─────────────────────────────────────────────────────────────

        static CrewIdleInput Wearing(int buildings, params CrewWorkerSaveData[] workers)
        {
            var inp = new CrewIdleInput { Roster = new List<CrewWorkerSaveData>(workers) };
            for (int i = 0; i < buildings; i++) inp.Buildings.Add(Harvester(3 + i, 8, "hematite", 0.01f));
            return inp;
        }

        [Test]
        public void OfflineWear_IsTheWearRate_LessTheBuildersMaintainShare()
        {
            Assert.AreEqual(15f, CrewIdleAnalyzer.Analyze(Wearing(10)).WearLossPerHour, 1e-5, "no builders: 15 points an hour");
            // One level-1 builder repairs 2 %/min = 120 an hour, 12 each over ten buildings.
            Assert.AreEqual(3f, CrewIdleAnalyzer.Analyze(Wearing(10, BuilderW(1, 0))).WearLossPerHour, 1e-4, "no site open: a Build builder maintains too");
            Assert.AreEqual(0f, CrewIdleAnalyzer.Analyze(Wearing(10, BuilderW(1, 0), BuilderW(2, 0))).WearLossPerHour, 1e-4, "two builders hold ten at 15 %/h");
        }

        static CrewWorkerSaveData BuilderW(int id, int mode) =>
            new CrewWorkerSaveData { id = id, role = CrewRules.Builder, level = 1, postPosKey = CrewRules.NoPost, buildMode = mode };

        [Test]
        public void ABuildModeBuilder_WhileASiteIsOpen_DoesNotMaintain()
        {
            var inp = Wearing(10, BuilderW(1, 0));
            inp.Buildings.Add(new CrewIdleBuilding { Key = Key(1, 1), BuildingId = "roaster", UnderConstruction = true });
            Assert.AreEqual(15f, CrewIdleAnalyzer.Analyze(inp).WearLossPerHour, 1e-5);

            inp = Wearing(10, BuilderW(1, CrewWear.ModeMaintain));
            inp.Buildings.Add(new CrewIdleBuilding { Key = Key(1, 1), BuildingId = "roaster", UnderConstruction = true });
            Assert.AreEqual(3f, CrewIdleAnalyzer.Analyze(inp).WearLossPerHour, 1e-4, "a Maintain builder ignores the site");
        }

        [Test]
        public void ResearchedWearReduction_LowersTheLoss()
        {
            var inp = Wearing(10);
            inp.WearReduction = 0.4f;
            Assert.AreEqual(9f, CrewIdleAnalyzer.Analyze(inp).WearLossPerHour, 1e-5);
        }

        [Test]
        public void OfflineWear_NeverDropsBelowFiftyPercent_AndNeverRaisesAWornBuilding()
        {
            Assert.AreEqual(85f, CrewIdleWear.Floor(100f, 15f, 1f), 1e-5);
            Assert.AreEqual(50f, CrewIdleWear.Floor(100f, 15f, 100f), 1e-5, "a long absence stops at 50%, the last full-speed condition");
            Assert.AreEqual(50f, CrewIdleWear.Floor(60f, 15f, 10f), 1e-5);
            Assert.AreEqual(30f, CrewIdleWear.Floor(30f, 15f, 10f), 1e-5, "already below the floor: untouched, not repaired");
            Assert.AreEqual(100f, CrewIdleWear.Floor(100f, 0f, 10f), "a crew that keeps up loses nothing");
        }

        [Test]
        public void ApplyingTheWear_ToSavedBuildings_FloorsAtFiftyAndSkipsSitesAndOtherBuildings()
        {
            var worn   = new BuildingSaveData { position = new[] { 5, 5 }, crewWear = 10f };
            var other  = new BuildingSaveData { position = new[] { 9, 9 }, crewWear = 0f };
            var site   = new BuildingSaveData { position = new[] { 5, 6 }, buildWork = 12f };
            var buildings = new List<BuildingSaveData> { worn, other, site };
            int changed = CrewIdleWear.Apply(buildings, new[] { Key(5, 5), Key(5, 6) }, 15f, 10f);

            Assert.AreEqual(1, changed);
            Assert.AreEqual(50f, worn.crewWear, 1e-4, "10 points lost + 150 = capped at 50 lost");
            Assert.AreEqual(0f, other.crewWear, "not in the snapshot's list");
            Assert.AreEqual(0f, site.crewWear, "a construction site does not wear");
        }

        // ── Payout paths ─────────────────────────────────────────────────────

        GameConfigSO _cfg;

        [SetUp]
        public void SetUp()
        {
            _cfg = ScriptableObject.CreateInstance<GameConfigSO>();
            _cfg.idleBaseMaxSeconds = 36000f;
            _cfg.idleAbsoluteMaxSeconds = 43200f;
            _cfg.idleBaseCollectionRate = 0.5f;
        }

        [TearDown]
        public void TearDown() => UnityEngine.Object.DestroyImmediate(_cfg);

        static IdleCollectionSnapshot CrewSnapshot(double perSecond, float wearLoss = 0f, params int[] keys) => new IdleCollectionSnapshot
        {
            moneyPerSecond = perSecond, crewWearLossPerHour = wearLoss, crewWearKeys = new List<int>(keys),
        };

        static SaveData CrewSave(IdleCollectionSnapshot crew, float secondsAgo, GridSaveData grid = null)
        {
            var save = new SaveData
            {
                lastSaved = DateTime.UtcNow.AddSeconds(-secondsAgo).ToString("O"),
                currentRun = new CurrentRunData(),
                siteSnapshots = new List<IdleCollectionSnapshot> { crew },
            };
            save.currentRun.grids.Add(grid ?? new GridSaveData());
            return save;
        }

        [Test]
        public void TheOfflineReturn_PaysMoneyIntoMoneyAndLifetime_AtTheCollectionRate()
        {
            var save = CrewSave(CrewSnapshot(2d), 3600f);
            save.currentRun.money = 100d;
            save.currentRun.lifetimeMoney = 500d;
            var result = OfflineCollectionService.CalculateAndApply(save, _cfg, null);

            Assert.IsNotNull(result, "a crew-only save has no chains but still pays");
            Assert.AreEqual(2d * 3600d * 0.5d, result.MoneyEarned, 5d, "$2 a second for an hour at the 50% idle rate");
            Assert.AreEqual(100d + result.MoneyEarned, save.currentRun.money, 1e-6);
            Assert.AreEqual(500d + result.MoneyEarned, save.currentRun.lifetimeMoney, 1e-6, "lifetime money is the prestige input");
            Assert.AreEqual(0L, result.EntropyEarned);
            Assert.IsTrue(result.HasAnyOutput);
        }

        // ── C10b: lifetime money counts the gross ────────────────────────────

        [Test]
        public void TheOfflineReturn_PaysTheNetIntoMoney_AndTheGrossIntoLifetime()
        {
            var snap = CrewSnapshot(2d);           // net $2 a second
            snap.crewGrossPerSecond = 5d;          // before wages: $5 a second
            var save = CrewSave(snap, 3600f);
            save.currentRun.money = 100d;
            save.currentRun.lifetimeMoney = 500d;
            var result = OfflineCollectionService.CalculateAndApply(save, _cfg, null);

            Assert.AreEqual(2d * 3600d * 0.5d, result.MoneyEarned, 5d, "net of wages, at the 50% idle rate");
            Assert.AreEqual(5d * 3600d * 0.5d, result.MoneyGross, 5d, "gross at the same rate");
            Assert.AreEqual(100d + result.MoneyEarned, save.currentRun.money, 1e-6, "money is paid net");
            Assert.AreEqual(500d + result.MoneyGross, save.currentRun.lifetimeMoney, 1e-6, "lifetime (the prestige input) is paid gross");
        }

        [Test]
        public void AnOlderSnapshot_WithoutAGross_GrowsLifetimeByTheNet()
        {
            var save = CrewSave(CrewSnapshot(2d), 3600f);   // crewGrossPerSecond 0, as in a save from before C10b
            var result = OfflineCollectionService.CalculateAndApply(save, _cfg, null);
            Assert.AreEqual(result.MoneyEarned, result.MoneyGross, 1e-9);
            Assert.AreEqual(0d, result.LifetimeExtra, 1e-9);
            Assert.AreEqual(save.currentRun.money, save.currentRun.lifetimeMoney, 1e-9);
        }

        [Test]
        public void TimeWarp_AndTheWorldsEarner_AlsoCountTheGrossTowardLifetime()
        {
            var snap = CrewSnapshot(3d);
            snap.crewGrossPerSecond = 4d;
            var save = CrewSave(snap, 10f);
            var warp = OfflineCollectionService.ComputeForDuration(save, _cfg, null, 1800f);
            Assert.AreEqual(3d * 1800d, warp.MoneyEarned, 1e-6);
            Assert.AreEqual(1d * 1800d, warp.LifetimeExtra, 1e-6);
            OfflineCollectionService.ApplyResultToSave(save, warp);
            Assert.AreEqual(5400d, save.currentRun.money, 1e-6);
            Assert.AreEqual(7200d, save.currentRun.lifetimeMoney, 1e-6);

            var r = new OtherWorldsEarner().Tick(snap, 1, 10d);
            Assert.AreEqual(30d, r.MoneyEarned, 1e-9);
            Assert.AreEqual(10d, r.LifetimeExtra, 1e-9);
        }

        [Test]
        public void TheOfflineRate_FollowsTheWorkRate_LikeTheLiveProduction()
        {
            var slow = new CrewConfig { WorkRate = 1f };
            var fast = new CrewConfig { WorkRate = 2f };
            var a = CrewIdleAnalyzer.Analyze(Example(slow));
            var b = CrewIdleAnalyzer.Analyze(Example(fast));
            Assert.Greater(b.GrossPerSecond, a.GrossPerSecond, "twice the work units per worker earns more");
            Assert.LessOrEqual(b.GrossPerSecond, a.GrossPerSecond * 2d + 1e-9, "but never more than double");
        }

        [Test]
        public void TheOfflineReturn_RespectsTheIdleCap()
        {
            _cfg.idleBaseMaxSeconds = 600f;
            var save = CrewSave(CrewSnapshot(1d), 7200f);
            var result = OfflineCollectionService.CalculateAndApply(save, _cfg, null);
            Assert.AreEqual(600d * 0.5d, result.MoneyEarned, 1e-6);
        }

        [Test]
        public void TheOfflineReturn_AlsoWearsTheCrewBuildings_ForTheCappedTime_NeverBelowFifty()
        {
            var b = new BuildingSaveData { position = new[] { 5, 5 }, crewWear = 0f };
            var grid = new GridSaveData { buildings = new List<BuildingSaveData> { b } };
            var save = CrewSave(CrewSnapshot(1d, 15f, Key(5, 5)), 2 * 3600f, grid);
            var result = OfflineCollectionService.CalculateAndApply(save, _cfg, null);
            Assert.AreEqual(30f, b.crewWear, 0.1f, "2 hours at 15 points an hour");
            Assert.AreEqual(1, result.CrewWearOffline.Count);

            // Ten hours more of it: capped at 50% condition.
            save = CrewSave(CrewSnapshot(1d, 15f, Key(5, 5)), 10 * 3600f, grid);
            b.crewWear = 0f;
            OfflineCollectionService.CalculateAndApply(save, _cfg, null);
            Assert.AreEqual(50f, b.crewWear, 1e-3f);
        }

        [Test]
        public void TimeWarp_InTheCrewWorld_PaysMoney_AtTheFullRate()
        {
            var save = CrewSave(CrewSnapshot(3d), 10f);
            var result = OfflineCollectionService.ComputeForDuration(save, _cfg, null, 1800f);
            Assert.IsNotNull(result);
            Assert.AreEqual(3d * 1800d, result.MoneyEarned, 1e-6, "a warp banks real production: no collection-rate cut");

            // Not live: the save is paid. Live: ECSLoadBridge.AddMoney (the same amount) does the wallet.
            OfflineCollectionService.ApplyResultToSave(save, result);
            Assert.AreEqual(5400d, save.currentRun.money, 1e-6);
            Assert.AreEqual(5400d, save.currentRun.lifetimeMoney, 1e-6);
        }

        [Test]
        public void DoubleOffline_AppliesTheSameResultAgain_SoTheMoneyDoubles()
        {
            var save = CrewSave(CrewSnapshot(2d), 3600f);
            var result = OfflineCollectionService.CalculateAndApply(save, _cfg, null);
            double once = save.currentRun.money;
            OfflineCollectionService.ApplyResultToSave(save, result);   // AdService.ApplyCollectionResult's not-live path
            Assert.AreEqual(once * 2d, save.currentRun.money, 1e-6);
        }

        [Test]
        public void OtherWorlds_PayTheirEntropyAsBefore_AndTheCrewWorldBesidesIt()
        {
            var physics = new IdleCollectionSnapshot
            {
                chains = new List<IdleChainEntry> { new IdleChainEntry { itemId = 1, itemsPerSecond = 1f, endsAtEntropySink = true, baseSellValue = 10f } },
            };
            var save = new SaveData
            {
                lastSaved = DateTime.UtcNow.AddSeconds(-100f).ToString("O"),
                currentRun = new CurrentRunData(),
                siteSnapshots = new List<IdleCollectionSnapshot> { physics, CrewSnapshot(4d) },
            };
            var result = OfflineCollectionService.CalculateAndApply(save, _cfg, null);
            Assert.AreEqual(500L, result.EntropyEarned, "1/s x 100 s x 50% x 10 entropy: unchanged by the crew snapshot");
            Assert.AreEqual(save.currentRun.baseCurrency, result.EntropyEarned);
            Assert.AreEqual(4d * 100d * 0.5d, result.MoneyEarned, 1d);
        }

        [Test]
        public void AWorldWithoutMoney_PaysNone()
        {
            var save = new SaveData
            {
                lastSaved = DateTime.UtcNow.AddSeconds(-100f).ToString("O"),
                currentRun = new CurrentRunData(),
                idleSnapshot = new IdleCollectionSnapshot { chains = new List<IdleChainEntry> { new IdleChainEntry { itemId = 1, itemsPerSecond = 1f } } },
            };
            var result = OfflineCollectionService.CalculateAndApply(save, _cfg, null);
            Assert.AreEqual(0d, result.MoneyEarned);
            Assert.AreEqual(0d, save.currentRun.money);
        }

        [Test]
        public void TheWorldsEarnerPaysTheCrewWorldsMoney_WhileThePlayerIsElsewhere()
        {
            var earner = new OtherWorldsEarner();
            var r = earner.Tick(CrewSnapshot(3d), 1, 10d);
            Assert.AreEqual(30d, r.MoneyEarned, 1e-9);
            Assert.AreEqual(0L, r.EntropyEarned);
            Assert.AreEqual(0d, earner.Tick(new IdleCollectionSnapshot(), 1, 10d).MoneyEarned);
        }

        [Test]
        public void TheSurgeInTheCrewWorld_IsTenPercentOfItsOwnLifetimeMoney()
        {
            // Owner 2026-12-10: 10% of the crew world's own lifetime money, not of every world's net worth.
            Assert.AreEqual(10_000L, MobileIdleBuilder.AdService.CrewSurgeMoney(100_000d), "10% of $100,000 earned this run");
            Assert.AreEqual(1L, MobileIdleBuilder.AdService.CrewSurgeMoney(0d), "never less than $1");
            Assert.AreEqual(2L, MobileIdleBuilder.AdService.CrewSurgeMoney(11d), "rounded up");
        }

        [Test]
        public void TheReturnPopup_ShowsMoneyBesideEntropy()
        {
            var money = new IdleCollectionResult { MoneyEarned = 12345.9 };
            StringAssert.Contains("$12,345", IdleReturnSubController.EarningsText(money));
            StringAssert.Contains("while you were away", IdleReturnSubController.EarningsText(money));

            var both = new IdleCollectionResult { MoneyEarned = 50d, EntropyEarned = 700 };
            var lines = IdleReturnSubController.EarningsText(both).Split('\n');
            Assert.AreEqual(2, lines.Length);
            StringAssert.Contains("entropy", lines[0]);
            StringAssert.Contains("$50", lines[1]);

            Assert.AreEqual("", IdleReturnSubController.EarningsText(new IdleCollectionResult()));
            Assert.AreEqual("1.23M", IdleReturnSubController.MoneyText(1_234_567d));
        }

        // ── Saves ────────────────────────────────────────────────────────────

        [Test]
        public void TheSnapshot_RoundTripsThroughJson()
        {
            var snap = CrewSnapshot(12.5d, 3.5f, Key(5, 5), Key(6, 6));
            var back = JsonUtility.FromJson<IdleCollectionSnapshot>(JsonUtility.ToJson(snap));
            Assert.AreEqual(12.5d, back.moneyPerSecond, 1e-12);
            Assert.AreEqual(3.5f, back.crewWearLossPerHour, 1e-6);
            CollectionAssert.AreEqual(new[] { Key(5, 5), Key(6, 6) }, back.crewWearKeys);
        }

        [Test]
        public void AnOldSave_WithNoMoneyField_PaysZero_WithoutErrors()
        {
            var old = JsonUtility.FromJson<IdleCollectionSnapshot>(
                "{\"chains\":[{\"itemId\":1,\"itemsPerSecond\":1.0,\"endsAtEntropySink\":false,\"baseSellValue\":1.0}],\"lifeForms\":[],\"snapshotTimestampUtc\":\"x\"}");
            Assert.AreEqual(0d, old.moneyPerSecond);
            Assert.IsNotNull(old.crewWearKeys);
            Assert.AreEqual(0f, old.crewWearLossPerHour);

            var save = new SaveData { lastSaved = DateTime.UtcNow.AddSeconds(-100f).ToString("O"), currentRun = new CurrentRunData(), idleSnapshot = old };
            var result = OfflineCollectionService.CalculateAndApply(save, _cfg, null);
            Assert.IsNotNull(result);
            Assert.AreEqual(0d, result.MoneyEarned);
            Assert.AreEqual(0d, save.currentRun.money);

            var empty = JsonUtility.FromJson<IdleCollectionSnapshot>("{\"chains\":[],\"lifeForms\":[]}");
            var save2 = new SaveData { lastSaved = DateTime.UtcNow.AddSeconds(-100f).ToString("O"), currentRun = new CurrentRunData(), idleSnapshot = empty };
            Assert.IsNull(OfflineCollectionService.CalculateAndApply(save2, _cfg, null), "an empty old snapshot still pays nothing");
        }

        [Test]
        public void TheSavedSnapshot_IsWhatTheAnalyzerFound()
        {
            var s = CrewIdleAnalyzer.Analyze(Example());
            var snap = s.ToSnapshot("2026-12-08T00:00:00Z");
            Assert.AreEqual(s.MoneyPerSecond, snap.moneyPerSecond, 1e-12);
            Assert.AreEqual(s.GrossPerSecond, snap.crewGrossPerSecond, 1e-12, "C10b: the gross rides in the snapshot for lifetime money");
            Assert.Greater(snap.crewGrossPerSecond, snap.moneyPerSecond, "wages sit between the gross and the net");
            Assert.IsEmpty(snap.chains, "the crew world has no chains");
        }

        // ── Reading a saved grid ─────────────────────────────────────────────

        [Test]
        public void ABuildingIsReadFromItsSave_ConditionSiteAndFootprint()
        {
            var hematite = ScriptableObject.CreateInstance<ItemSO>(); hematite.id = "hematite";
            var oxide = ScriptableObject.CreateInstance<ItemSO>();    oxide.id = "iron_oxide";
            var recipe = ScriptableObject.CreateInstance<RecipeSO>();
            recipe.recipeId = 7; recipe.outputItem = oxide; recipe.outputQuantity = 1; recipe.baseCraftTime = 90f; recipe.crewRole = CrewRules.Smelter; recipe.crewPower = 1;
            recipe.inputs = new[] { new RecipeIngredient { item = hematite, quantity = 2 } };
            var so = ScriptableObject.CreateInstance<BuildingSO>();
            so.id = "roaster"; so.world = WorldGate.Engineering; so.footprint = new Vector2Int(2, 3); so.supportedRecipes = new[] { recipe };
            try
            {
                var bsd = new BuildingSaveData { buildingId = 1, recipeId = 7, position = new[] { 6, 5 }, level = 1, rotation = 1, crewWear = 30f };
                var b = CrewIdleBuilder.Read(bsd, so, null);
                Assert.AreEqual(Key(6, 5), b.Key);
                Assert.AreEqual(8, b.MaxX, "rotated: the 2x3 footprint turns into 3x2");
                Assert.AreEqual(6, b.MaxY);
                Assert.AreEqual(70f, b.Condition, 1e-4);
                Assert.AreEqual(CrewRules.Smelter, b.Role);
                Assert.AreEqual("iron_oxide", b.OutputItem);
                CollectionAssert.AreEqual(new[] { "hematite" }, b.InputItems);
                Assert.AreEqual(1, b.PowerClass);
                Assert.AreEqual(1f / 90f, b.CraftsPerSecond, 1e-6);
                Assert.IsFalse(b.UnderConstruction);

                bsd.buildWork = 12f;
                Assert.IsTrue(CrewIdleBuilder.Read(bsd, so, null).UnderConstruction);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(so); UnityEngine.Object.DestroyImmediate(recipe);
                UnityEngine.Object.DestroyImmediate(hematite); UnityEngine.Object.DestroyImmediate(oxide);
            }
        }

        // ── Parity ───────────────────────────────────────────────────────────

        sealed class Stock : ICrewStock
        {
            public int Oxide;
            public int Taken;
            public int Count(string item) => item == "iron_oxide" ? Oxide : 0;
            public void Take(string item, int qty) { Oxide -= qty; Taken += qty; }
        }

        /// <summary>
        /// The C5a example tick by tick: the harvester makes hematite, the Roaster crafts it at its pace, and the REAL truck rules
        /// (<see cref="CrewTrucks.Step"/>: bays, orders, loading, turnaround) load the oxide. Income counts every oxide loaded at the order
        /// price in the window (a truck that has not filled yet counts pro rata: the snapshot is a rate). Transporters are free here.
        /// Returns $/s gross over [<paramref name="from"/>, <paramref name="to"/>) seconds.
        /// </summary>
        static double SimulateGross(CrewIdleInput inp, int from, int to, out int loaded)
        {
            const float dt = 0.25f;
            var cfg = inp.Config;
            var stock = new Stock();
            var trucks = new List<CrewTruckSaveData>();
            double hematite = 0d, progress = 0d, paid = 0d;
            bool crafting = false;
            float load = CrewTrucks.LoadPerSecond(cfg, inp.Roster, Key(14, 3), null);
            int bays = CrewTrucks.Bays(cfg, CrewTrucks.LoadersAt(inp.Roster, Key(14, 3)));
            loaded = 0;
            for (int step = 0; step < to / dt; step++)
            {
                double t = step * dt;
                hematite += 1d / 45d * dt;                       // the miner's harvester
                if (!crafting && hematite >= 2d) { hematite -= 2d; crafting = true; progress = 0d; }
                if (crafting)
                {
                    progress += dt;                              // the smelter at work unit 1
                    if (progress >= 90d) { stock.Oxide++; crafting = false; }
                }
                int before = stock.Taken;
                CrewTrucks.Step(cfg, trucks, bays, dt, load, stock, null, () => "iron_oxide",
                                (item, qty) => CrewTrucks.OrderPay(cfg, qty, OxideValue, 1));
                if (t >= from) { paid += (stock.Taken - before) * CrewTrucks.OrderPay(cfg, 1, OxideValue, 1); loaded += stock.Taken - before; }
            }
            return paid / (to - from);
        }

        /// <summary>
        /// The C5a example over 30 minutes against the snapshot. A world comes back running (WorldPrimer), so the main run is the
        /// 30 minutes after a 5-minute warm-up; the snapshot is a steady-state rate and the example factory needs 180 s to make its first oxide.
        /// </summary>
        [Test]
        public void Parity_TheSnapshotsMoneyRate_MatchesATickByTickRun_ForTheC5aExample_Within20Percent()
        {
            var inp = Example();
            var snapshot = CrewIdleAnalyzer.Analyze(inp);

            double simGross = SimulateGross(inp, 300, 2100, out int loaded);
            double simNet = simGross - snapshot.PayrollPerSecond;
            TestContext.WriteLine($"[Parity] snapshot gross ${snapshot.GrossPerSecond:F4}/s net ${snapshot.MoneyPerSecond:F4}/s; 30 min after a warm-up: gross ${simGross:F4}/s net ${simNet:F4}/s ({loaded} oxide loaded)");
            Assert.AreEqual(snapshot.GrossPerSecond, simGross, snapshot.GrossPerSecond * 0.10, "gross within 10%");
            Assert.AreEqual(snapshot.MoneyPerSecond, simNet, snapshot.MoneyPerSecond * 0.20, "net $/s within 20%");
        }

        [Test]
        public void Parity_FromAnEmptyFactory_TheFirst30Minutes_RunBelowTheSnapshot_ByTheStartUpTime()
        {
            var inp = Example();
            var snapshot = CrewIdleAnalyzer.Analyze(inp);
            double cold = SimulateGross(inp, 0, 1800, out int loaded);
            TestContext.WriteLine($"[Parity] first 30 min from empty: gross ${cold:F4}/s vs snapshot ${snapshot.GrossPerSecond:F4}/s ({loaded} oxide loaded)");
            Assert.Less(cold, snapshot.GrossPerSecond, "180 s of the first half hour go to the first oxide");
            Assert.AreEqual(snapshot.GrossPerSecond, cold, snapshot.GrossPerSecond * 0.15, "about 10% under: the start-up, not the rate");
        }
    }
}
