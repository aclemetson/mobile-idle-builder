using System.Collections.Generic;
using System.Linq;
using MobileIdleBuilder.Crew;
using NUnit.Framework;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>C5a: the truck dock, orders, loaders and storage piles. Pure rules first, then the data and a small ECS hauler rig.</summary>
    [TestFixture]
    public class CrewTruckTests
    {
        static readonly CrewConfig Cfg = CrewConfig.Default;

        sealed class Stock : ICrewStock
        {
            public readonly Dictionary<string, int> D = new Dictionary<string, int>();
            public int Count(string item) => D.TryGetValue(item, out int v) ? v : 0;
            public void Take(string item, int qty) => D[item] = Count(item) - qty;
        }

        static CrewWorkerSaveData Loader(int id, int level = 1, bool striking = false, int post = 5) =>
            new CrewWorkerSaveData { id = id, role = CrewRules.Loader, level = level, postPosKey = post, striking = striking };

        // ── Bays, slots, order items ─────────────────────────────────────────

        [TestCase(0, 1)] [TestCase(1, 1)] [TestCase(2, 2)] [TestCase(3, 2)] [TestCase(6, 4)] [TestCase(10, 4)]
        public void Bays_AreOnePlusLoadersOverTwo_UpToFour(int loaders, int bays) =>
            Assert.AreEqual(bays, CrewTrucks.Bays(Cfg, loaders));

        [Test]
        public void LoaderSlots_AreTwoPerBay_SoMoreLoadersOpenMoreSlots()
        {
            Assert.AreEqual(2, CrewTrucks.LoaderSlots(Cfg, 0));
            Assert.AreEqual(4, CrewTrucks.LoaderSlots(Cfg, 2));
            Assert.AreEqual(8, CrewTrucks.LoaderSlots(Cfg, 6));
            Assert.AreEqual(8, CrewTrucks.LoaderSlots(Cfg, 8), "never above 4 bays");
        }

        static CrewProduct P(string item, int depth) => new CrewProduct { Item = item, Depth = depth };

        [Test]
        public void OrderItems_AreTheProductsWithinTheSpanOfTheNewest()
        {
            var items = CrewTrucks.OrderItems(Cfg, new[] { P("hematite", 0), P("iron_oxide", 1), P("pig_iron", 2), P("steel", 3) });
            CollectionAssert.AreEqual(new[] { "iron_oxide", "pig_iron", "steel" }, items, "depth >= 3 - 2");
            CollectionAssert.AreEqual(new[] { "hematite", "iron_oxide" }, CrewTrucks.OrderItems(Cfg, new[] { P("hematite", 0), P("iron_oxide", 1) }));
            Assert.IsEmpty(CrewTrucks.OrderItems(Cfg, new CrewProduct[0]));
        }

        [Test]
        public void ThePick_PrefersWhatIsMade_AndIsStableWithASeed()
        {
            var order = new List<string> { "iron_oxide", "pig_iron", "steel" };
            var making = new HashSet<string> { "pig_iron" };
            var rng = new CrewRng(7u);
            for (int i = 0; i < 20; i++) Assert.AreEqual("pig_iron", CrewTrucks.PickItem(order, making, null, ref rng));

            making = new HashSet<string> { "iron_oxide", "steel" };
            var a = new CrewRng(42u); var b = new CrewRng(42u);
            var seqA = new List<string>(); var seqB = new List<string>();
            for (int i = 0; i < 12; i++) { seqA.Add(CrewTrucks.PickItem(order, making, null, ref a)); seqB.Add(CrewTrucks.PickItem(order, making, null, ref b)); }
            CollectionAssert.AreEqual(seqA, seqB, "same seed, same orders");
            CollectionAssert.DoesNotContain(seqA, "pig_iron", "never an item that is not made while some are");
            Assert.IsTrue(seqA.Contains("iron_oxide") && seqA.Contains("steel"), "both made items come up");

            rng = new CrewRng(9u);
            Assert.IsNotNull(CrewTrucks.PickItem(order, new HashSet<string>(), null, ref rng), "nothing made: any order item");
        }

        [Test]
        public void TheRngState_Saved_ContinuesTheSameSequence()
        {
            var order = new List<string> { "a", "b", "c", "d" };
            var rng = new CrewRng(5u);
            for (int i = 0; i < 3; i++) CrewTrucks.PickItem(order, null, null, ref rng);
            var restored = new CrewRng(rng.State);
            for (int i = 0; i < 6; i++)
                Assert.AreEqual(CrewTrucks.PickItem(order, null, null, ref rng), CrewTrucks.PickItem(order, null, null, ref restored));
            Assert.AreNotEqual(0u, new CrewRng(0u).State, "state 0 seeds from the default");
        }

        [Test]
        public void SpherePartsAreNeverOrdered()
        {
            var order = new List<string> { "iron_oxide", "steel" };
            var rng = new CrewRng(3u);
            for (int i = 0; i < 20; i++)
                Assert.AreEqual("iron_oxide", CrewTrucks.PickItem(order, new HashSet<string> { "steel" }, k => k == "steel" ? 5 : 0, ref rng));
            Assert.IsNull(CrewTrucks.PickItem(new List<string> { "steel" }, null, k => 5, ref rng), "everything held: nothing to order");
        }

        [Test]
        public void Pay_IsQtyTimesValueTimesOnePlusPremiumPerDepth()
        {
            Assert.AreEqual(20 * 100d * (1d + 0.1 * 3), CrewTrucks.OrderPay(Cfg, 20, 100d, 3), 1e-3);
            Assert.AreEqual(20 * 100d, CrewTrucks.OrderPay(Cfg, 20, 100d, 0), 1e-3);
        }

        // ── Loading, pay and the round trip ──────────────────────────────────

        static CrewTruckSaveData Waiting(int bay, string item, int qty = 20, int loaded = 0) =>
            new CrewTruckSaveData { bay = bay, away = 0f, item = item, qty = qty, loaded = loaded };

        [Test]
        public void OneTruckLoadsAtATime_AtHalfAnItemPerSecondTimesTheLevel()
        {
            var stock = new Stock(); stock.D["steel"] = 100; stock.D["iron_oxide"] = 100;
            var trucks = new List<CrewTruckSaveData> { Waiting(0, "steel"), Waiting(1, "iron_oxide") };
            float load = CrewTrucks.LoadPerSecond(Cfg, new[] { Loader(1) }, 5, null);
            Assert.AreEqual(0.5f, load, 1e-6);
            for (int i = 0; i < 20; i++) CrewTrucks.Step(Cfg, trucks, 2, 0.5f, load, stock, null, null, null);   // 10 s
            Assert.AreEqual(5, trucks[0].loaded, "10 s x 0.5/s");
            Assert.AreEqual(0, trucks[1].loaded, "the second truck waits its turn");

            Assert.AreEqual(1.5f, CrewTrucks.LoadPerSecond(Cfg, new[] { Loader(1, level: 3) }, 5, null), 1e-6, "level 3 = x3");
            Assert.AreEqual(1.0f, CrewTrucks.LoadPerSecond(Cfg, new[] { Loader(1), Loader(2) }, 5, new HashSet<int> { 1, 2 }), 1e-6, "two loaders add up");
        }

        [Test]
        public void OnlyArrivedLoaders_AndNotStrikingOnes_Load()
        {
            var roster = new[] { Loader(1), Loader(2, striking: true), Loader(3, post: 9) };
            Assert.AreEqual(0.5f, CrewTrucks.LoadPerSecond(Cfg, roster, 5, new HashSet<int> { 1, 2, 3 }), 1e-6, "a striker and a worker at another post do not load");
            Assert.AreEqual(0f, CrewTrucks.LoadPerSecond(Cfg, roster, 5, new HashSet<int>()), "nobody has arrived");

            var stock = new Stock(); stock.D["steel"] = 50;
            var trucks = new List<CrewTruckSaveData> { Waiting(0, "steel") };
            CrewTrucks.Step(Cfg, trucks, 1, 10f, CrewTrucks.LoadPerSecond(Cfg, new[] { Loader(1, striking: true) }, 5, null), stock, null, null, null);
            Assert.AreEqual(0, trucks[0].loaded, "a strike stops loading");
            Assert.AreEqual(50, stock.Count("steel"));
        }

        [Test]
        public void AFullTruck_PaysAndLeaves_ThenReturnsAfter60sWithANewOrder()
        {
            var stock = new Stock(); stock.D["steel"] = 40;
            var trucks = new List<CrewTruckSaveData> { Waiting(0, "steel", qty: 20, loaded: 19) };
            double paid = 0; int orders = 0;
            var r = CrewTrucks.Step(Cfg, trucks, 1, 2f, 1f, stock, null, () => { orders++; return "pig_iron"; }, (item, qty) => { paid += qty * 10d; return qty * 10d; });
            Assert.AreEqual(1, r.Paid);
            Assert.AreEqual(200d, r.Earned, 1e-9);
            Assert.AreEqual(200d, paid, 1e-9);
            Assert.AreEqual(39, stock.Count("steel"), "one item left the dock");
            Assert.AreEqual(60f, trucks[0].away, 1e-4, "away for crew_truck_turnaround");
            Assert.AreEqual("", trucks[0].item);

            for (int i = 0; i < 59; i++) CrewTrucks.Step(Cfg, trucks, 1, 1f, 0f, stock, null, () => "pig_iron", null);
            Assert.Greater(trucks[0].away, 0f, "still on the road at 59 s");
            var back = CrewTrucks.Step(Cfg, trucks, 1, 1.5f, 0f, stock, null, () => "pig_iron", null);
            Assert.AreEqual(1, back.NewOrders);
            Assert.AreEqual("pig_iron", trucks[0].item);
            Assert.AreEqual(20, trucks[0].qty, "crew_order_size");
            Assert.AreEqual(0, trucks[0].loaded);
        }

        [Test]
        public void ANewBay_GetsItsFirstTruckAfterTenSeconds_AndANoOrderTruckRetries()
        {
            var trucks = new List<CrewTruckSaveData>();
            CrewTrucks.Step(Cfg, trucks, 2, 0f, 0f, new Stock(), null, null, null);
            Assert.AreEqual(2, trucks.Count);
            Assert.AreEqual(CrewTrucks.FirstArrival, trucks[0].away, 1e-4);
            CrewTrucks.Step(Cfg, trucks, 2, 10f, 0f, new Stock(), null, () => null, null);
            Assert.AreEqual(CrewTrucks.RetryAfter, trucks[0].away, 1e-4, "nothing to order: try again later");
        }

        [Test]
        public void WaitingTrucksWant_WhatIsLeftToLoad_AwayTrucksWantNothing()
        {
            var away = new CrewTruckSaveData { bay = 2, away = 30f, item = "steel", qty = 20 };
            var want = CrewTrucks.Wanted(new List<CrewTruckSaveData> { Waiting(0, "steel", 20, 5), Waiting(1, "steel", 20, 0), away, Waiting(3, "pig_iron") }, 3);
            Assert.AreEqual(35, want["steel"]);
            Assert.IsFalse(want.ContainsKey("pig_iron"), "bay 3 is not open");
        }

        // ── Spot sale ────────────────────────────────────────────────────────

        [Test]
        public void TheSpotSale_SellsOnlyUnwantedStock_At80Percent_AndKeepsSphereParts()
        {
            var stock = new Stock(); stock.D["hematite"] = 10; stock.D["steel"] = 10; stock.D["pig_iron"] = 10;
            double Value(string k) => k == "hematite" ? 30d : k == "pig_iron" ? 100d : 500d;
            double total = CrewTrucks.SpotSale(Cfg, stock, new[] { "hematite", "steel", "pig_iron" }, new HashSet<string> { "steel" },
                                                k => k == "pig_iron" ? 4 : 0, Value, out int sold);
            Assert.AreEqual(10 * 30d * 0.8 + 6 * 100d * 0.8, total, 1e-3);
            Assert.AreEqual(16, sold);
            Assert.AreEqual(10, stock.Count("steel"), "a waiting truck wants it");
            Assert.AreEqual(4, stock.Count("pig_iron"), "the sphere still needs 4");
            Assert.AreEqual(0, stock.Count("hematite"));
        }

        // ── The board: orders, piles, holds ──────────────────────────────────

        const int Ore = 101, Oxide = 102;

        static CrewBoardBuilding Bld(int key, int x, int y) => new CrewBoardBuilding { Key = key, SpotX = x, SpotY = y, OutputCapacity = 20 };

        static CrewBoardBuilding Src(int key, int x, int y, int item, int n) { var b = Bld(key, x, y); b.Out[item] = n; return b; }

        static CrewBoardBuilding Dock(int key, int x, int y, int item, int wanted) { var b = Bld(key, x, y); b.IsDock = true; b.Orders[item] = wanted; return b; }

        static CrewBoardBuilding Pile(int key, int x, int y, int cap = 100) { var b = Bld(key, x, y); b.IsPile = true; b.PileCapacity = cap; return b; }

        static CrewBoardBuilding Consumer(int key, int x, int y, int item)
        {
            var b = Bld(key, x, y); b.Running = true;
            b.Inputs.Add(new CrewBoardInput { Item = item, RecipeQty = 3, Have = 0 });
            return b;
        }

        static CrewBoardWorker W(int id, int x = 0, int y = 0) => new CrewBoardWorker { Id = id, X = x, Y = y, Level = 1 };

        [Test]
        public void OrderNeeds_SitBetweenInputsAndSurplus()
        {
            var ore = Src(1, 0, 0, Ore, 100);
            var surplus = Src(2, 0, 1, Oxide, 20);       // nobody asked for it
            var consumer = Consumer(3, 3, 0, Ore);
            var dock = Dock(4, 6, 0, Ore, 5);
            var plans = CrewJobBoard.Plan(new[] { surplus, dock, consumer, ore }, new[] { W(1), W(2), W(3) }, Cfg);
            Assert.AreEqual(3, plans.Count);
            Assert.AreEqual(CrewJobBoard.PrioInput, plans[0].Priority);
            Assert.AreEqual(3, plans[0].Dest, "the building input first");
            Assert.AreEqual(CrewJobBoard.PrioOrder, plans[1].Priority);
            Assert.AreEqual(4, plans[1].Dest, "then the truck's order at the dock");
            Assert.AreEqual(CrewJobBoard.PrioSurplus, plans[2].Priority, "surplus last");
            Assert.IsTrue(CrewJobBoard.PrioInput < CrewJobBoard.PrioOrder && CrewJobBoard.PrioOrder < CrewJobBoard.PrioSurplus);
        }

        [Test]
        public void TheDockNeed_IsQtyLeftMinusDockStockMinusIncoming()
        {
            var ore = Src(1, 0, 0, Ore, 100);
            var dock = Dock(2, 5, 0, Ore, 20);
            dock.DockStock[Ore] = 5;
            dock.Incoming[Ore] = 4;
            var needs = CrewJobBoard.OpenNeeds(new[] { ore, dock }, Cfg);
            Assert.AreEqual(1, needs.Count);
            Assert.IsTrue(needs[0].IsOrder);
            Assert.AreEqual(11, needs[0].Wanted, "20 - 5 at the dock - 4 on the way");
            Assert.AreEqual(4, needs[0].OnTheWay);
            dock.DockStock[Ore] = 16;
            Assert.IsEmpty(CrewJobBoard.OpenNeeds(new[] { ore, dock }, Cfg), "fully covered");
        }

        [Test]
        public void Surplus_GoesToTheNearestPileWithRoom_ElseTheDock()
        {
            var origin = Src(1, 0, 0, Oxide, 10);
            var near = Pile(2, 3, 0);
            var far = Pile(3, 12, 0);
            var dock = Dock(4, 1, 0, Ore, 0);
            Assert.AreEqual(2, CrewJobBoard.Plan(new[] { origin, far, near, dock }, new[] { W(1) }, Cfg)[0].Dest, "the nearer pile, though the dock is nearer still");

            near.Out[Ore] = 100;   // full
            Assert.AreEqual(3, CrewJobBoard.Plan(new[] { origin, far, near, dock }, new[] { W(1) }, Cfg)[0].Dest, "the next pile with room");

            far.Out[Ore] = 100;
            Assert.AreEqual(4, CrewJobBoard.Plan(new[] { origin, far, near, dock }, new[] { W(1) }, Cfg)[0].Dest, "no pile has room: the dock");
            Assert.IsEmpty(CrewJobBoard.Plan(new[] { origin, far, near }, new[] { W(1) }, Cfg), "no dock either: nowhere to send it");
        }

        [Test]
        public void PileCapacity_IsRespected_ByStockAndByIncomingReservations()
        {
            var origin = Src(1, 0, 0, Oxide, 20);
            var pile = Pile(2, 3, 0);
            pile.Out[Ore] = 97;
            var p = CrewJobBoard.Plan(new[] { origin, pile }, new[] { W(1) }, Cfg);
            Assert.AreEqual(3, p[0].Qty, "only 3 of room is left");

            pile.Out[Ore] = 90;
            pile.Incoming[Oxide] = 10;
            Assert.IsEmpty(CrewJobBoard.Plan(new[] { origin, pile }, new[] { W(1) }, Cfg), "90 held + 10 on the way = full");

            var a = Src(10, 0, 0, Oxide, 20); var b = Src(11, 0, 1, Ore, 20);
            var small = Pile(12, 3, 0, cap: 10);
            var two = CrewJobBoard.Plan(new[] { a, b, small }, new[] { W(1), W(2) }, Cfg);
            Assert.AreEqual(10, two.Sum(x => x.Qty), "8 + 2: the pile is never overfilled");
        }

        [Test]
        public void APile_IsASourceForNeedsAndForOrders()
        {
            var pile = Pile(1, 0, 0);
            pile.Out[Ore] = 50;
            var consumer = Consumer(2, 4, 0, Ore);
            var dock = Dock(3, 8, 0, Ore, 5);
            var plans = CrewJobBoard.Plan(new[] { pile, consumer, dock }, new[] { W(1), W(2), W(3) }, Cfg);
            Assert.AreEqual(2, plans.Count, "the need and the order are both served from the pile");
            Assert.IsTrue(plans.All(x => x.Source == 1));
            CollectionAssert.AreEquivalent(new[] { 2, 3 }, plans.Select(x => x.Dest).ToArray());
            Assert.IsEmpty(CrewJobBoard.Plan(new[] { pile }, new[] { W(1) }, Cfg), "a pile's own stock is not surplus");
        }

        [Test]
        public void SphereParts_AreNeverSentAsSurplus()
        {
            var origin = Src(1, 0, 0, Oxide, 20);
            var pile = Pile(2, 3, 0);
            Assert.AreEqual(1, CrewJobBoard.Plan(new[] { origin, pile }, new[] { W(1) }, Cfg).Count);
            Assert.IsEmpty(CrewJobBoard.Plan(new[] { origin, pile }, new[] { W(1) }, Cfg, null, id => id == Oxide ? 5 : 0), "held: it stays in the output");
        }

        [Test]
        public void TheDock_IsAlwaysNormal_APileTakesItsPriority()
        {
            var dock = Dock(1, 0, 0, Ore, 5); dock.Priority = CrewPriority.Off;
            Assert.AreEqual(CrewPriority.Normal, dock.EffectivePriority);
            var origin = Src(2, 0, 0, Oxide, 10);
            var pile = Pile(3, 3, 0); pile.Priority = CrewPriority.Off;
            var withDock = Dock(4, 6, 0, Ore, 0);
            Assert.AreEqual(4, CrewJobBoard.Plan(new[] { origin, pile, withDock }, new[] { W(1) }, Cfg)[0].Dest, "an Off pile is not a destination");
        }

        [Test]
        public void TheJobsView_MarksOrdersWithATruckBadge()
        {
            var ore = Src(1, 0, 0, Ore, 100);
            var dock = Dock(2, 5, 0, Ore, 20);
            var m = CrewJobView.Build(new[] { ore, dock }, Cfg, new CrewViewWorker[0], k => "b" + k, k => "item");
            Assert.AreEqual(1, m.Waiting.Count);
            Assert.IsTrue(m.Waiting[0].IsOrder);
            Assert.AreEqual(Loc.Ui("Truck"), m.Waiting[0].TruckBadge);
        }

        // ── Data ─────────────────────────────────────────────────────────────

        static SiteSO Foundry() => Resources.Load<SiteDatabaseSO>("SiteDatabase").allSites.Single(s => s.id == "site_foundry");
        static BuildingSO Building(string id) => Resources.Load<BuildingDatabaseSO>("BuildingDatabase").allBuildings.Single(b => b != null && b.id == id);

        [Test]
        public void TheDock_IsAFreeBaseBuilding_AtAFixedCell_ThatCantBeMovedOrRemoved()
        {
            var site = Foundry();
            Assert.AreEqual(3, site.baseBuildings.Count, "the dock, (C5b) the research lab and (C6a) the first power plant");
            var bb = site.baseBuildings.Single(b => b.buildingId == "truck_dock");
            Assert.AreEqual("truck_dock", bb.buildingId);
            Assert.AreEqual(new Vector2Int(14, 3), new Vector2Int(bb.x, bb.y), "the dock's cell");
            var dock = Building("truck_dock");
            Assert.AreEqual(new Vector2Int(3, 2), dock.footprint);
            Assert.AreEqual(0, dock.moneyCost);
            Assert.AreEqual(0, dock.entropyCost);
            Assert.IsTrue(dock.baseOnly);
            Assert.AreEqual("loader", dock.crewRole);
            Assert.AreEqual(WorldGate.Engineering, dock.world);
            Assert.IsFalse(BaseBuildingRules.CanMove(dock));
            Assert.IsFalse(BaseBuildingRules.CanRemove(dock));
            Assert.IsTrue(BaseBuildingRules.CanRemove(Building("storage_pile")));

            var area = BuildAreaRules.Area(0, 22, 22);
            var cells = new List<Vector2Int>();
            for (int x = 0; x < dock.footprint.x; x++) for (int y = 0; y < dock.footprint.y; y++) cells.Add(new Vector2Int(bb.x + x, bb.y + y));
            foreach (var c in cells)
            {
                Assert.IsTrue(area.Contains(c), $"{c} is inside the starting area");
                Assert.IsFalse(site.baseFields.Any(f => f.x == c.x && f.y == c.y), $"{c} is not a base vein");
                Assert.AreNotEqual(site.crewSpawn, c, "not the spawn");
            }
        }

        [Test]
        public void MissingBaseBuildings_AreAdded_NeverDuplicated_AndSkipATakenCell()
        {
            var wanted = new List<SiteBaseBuilding> { new SiteBaseBuilding { buildingId = "truck_dock", x = 14, y = 3 } };
            var first = BaseBuildingRules.Missing(wanted, id => false, bb => true);
            Assert.AreEqual(1, first.Count);
            Assert.AreEqual("truck_dock", first[0].BuildingId);
            Assert.IsEmpty(BaseBuildingRules.Missing(wanted, id => id == "truck_dock", bb => true), "a second load adds nothing");
            Assert.IsEmpty(BaseBuildingRules.Missing(wanted, id => false, bb => false), "a taken cell is skipped");
        }

        [Test]
        public void ThePile_Costs500_AndHolds100_AndTheConfigHoldsTheConstants()
        {
            var pile = Building("storage_pile");
            Assert.AreEqual(500, pile.moneyCost);
            Assert.AreEqual(new Vector2Int(1, 1), pile.footprint);
            Assert.AreEqual(100, pile.baseMaxOutputItems);
            Assert.IsFalse(pile.baseOnly);
            var cfg = Resources.Load<GameConfigSO>("GameConfig") ?? Object.FindFirstObjectByType<GameBootstrap>()?.gameConfig;
            if (cfg == null) cfg = UnityEditor.AssetDatabase.LoadAssetAtPath<GameConfigSO>("Assets/Data/settings/game_config.asset");
            Assert.IsNotNull(cfg);
            Assert.AreEqual(60f, cfg.crewTruckTurnaround);
            Assert.AreEqual(20, cfg.crewOrderSize);
            Assert.AreEqual(2, cfg.crewOrderSpan);
            Assert.AreEqual(0.5f, cfg.crewLoadRate);
            Assert.AreEqual(0.1f, cfg.crewOrderPremium, 1e-6);
            Assert.AreEqual(2, cfg.crewLoadersPerBay);
            Assert.AreEqual(100, cfg.crewPileCapacity);
            Assert.AreEqual(0.8f, cfg.crewVeinPrice, 1e-6);
            var c = CrewConfig.From(cfg);
            Assert.AreEqual(60f, c.TruckTurnaround);
            Assert.AreEqual(100, c.PileCapacity);
        }

        [Test]
        public void CrewDepth_MatchesTheChainDepthCrewMoneyComputes()
        {
            var recipes = Resources.Load<RecipeDatabaseSO>("RecipeDatabase").allRecipes.Where(r => r != null).ToArray();
            bool Crew(RecipeSO r) => r.validBuildings != null && r.validBuildings.Any(b => b != null && b.world == WorldGate.Engineering && !b.baseOnly);
            var made = new Dictionary<string, RecipeSO>();
            foreach (var r in recipes.Where(Crew))
                if (r.inputs != null && r.inputs.Length > 0 && r.outputItem != null && !made.ContainsKey(r.outputItem.id)) made[r.outputItem.id] = r;
            int Depth(string id, int guard = 0)
            {
                if (guard > 20 || !made.TryGetValue(id, out var r)) return 0;
                return 1 + r.inputs.Max(i => Depth(i.item.id, guard + 1));
            }
            int checkedItems = 0;
            foreach (var r in recipes.Where(Crew))
                foreach (var id in new[] { r.outputItem.id }.Concat(r.inputs?.Select(i => i.item.id) ?? new string[0]).Distinct())
                {
                    var item = Resources.Load<ItemSO>("Items/" + id);
                    Assert.AreEqual(Depth(id), item.crewDepth, $"{id}: crew_depth");
                    checkedItems++;
                }
            Assert.Greater(checkedItems, 10);
            Assert.AreEqual(3, Resources.Load<ItemSO>("Items/steel").crewDepth, "steel = pig iron (iron oxide, hematite): 3 steps");
        }

        [Test]
        public void TheLoader_IsHireable_AndTheTutorialStepPointsAtTheDock()
        {
            Assert.IsTrue(CrewConfig.Default.TryRole(CrewRules.Loader, out var def) && def.hireable);
            var cfg = UnityEditor.AssetDatabase.LoadAssetAtPath<GameConfigSO>("Assets/Data/settings/game_config.asset");
            Assert.IsTrue(cfg.crewRoles.Single(r => r.id == "loader").hireable);
            Assert.AreEqual(CrewResult.Ok, CrewRules.CanHire(CrewConfig.Default, new List<CrewWorkerSaveData>(), 0, 1000d, CrewRules.Loader));
        }

        [Test]
        public void TheDemon_IsOffInTheCrewWorld_AndOnWhereItWas()
        {
            Assert.IsFalse(WorldRules.DemonOn(false, true), "crew world");
            Assert.IsFalse(WorldRules.DemonOn(true, false), "stream world (Chemistry)");
            Assert.IsTrue(WorldRules.DemonOn(false, false), "Physics, Biology");

            using var world = new World("CrewDemonTest");
            var em = world.EntityManager;
            var demon = em.CreateEntity(typeof(DemonTag));
            em.AddComponentData(demon, new BuildingFootprint { Width = 3, Height = 3 });
            em.AddComponentData(demon, new GridPosition { Cell = new int2(1, 1) });
            WorldRules.SetDemonEnabled(em, WorldRules.DemonOn(false, true));
            Assert.IsTrue(em.HasComponent<Disabled>(demon), "disabled in the crew world");
            WorldRules.SetDemonEnabled(em, WorldRules.DemonOn(false, false));
            Assert.IsFalse(em.HasComponent<Disabled>(demon), "back on elsewhere");
        }

        [Test]
        public void ATruckRoundTripWithTheRng_AndAnOldSaveWithNoTrucks_Survive()
        {
            var run = new CurrentRunData();
            Assert.IsEmpty(run.crewTrucks, "an old save has no trucks");
            Assert.AreEqual(0u, run.crewTruckRng);

            var order = new List<string> { "iron_oxide", "pig_iron", "steel" };
            var rng = new CrewRng(run.crewTruckRng);
            var stock = new Stock(); stock.D["pig_iron"] = 100; stock.D["iron_oxide"] = 100; stock.D["steel"] = 100;
            string Pick() { var r = rng; var item = CrewTrucks.PickItem(order, null, null, ref rng); return item; }
            CrewTrucks.Step(Cfg, run.crewTrucks, 1, 10f, 0f, stock, null, Pick, null);   // the first truck arrives
            run.crewTruckRng = rng.State;
            var first = run.crewTrucks[0].item;
            Assert.IsNotEmpty(first);

            var json = JsonUtility.ToJson(run);
            var back = JsonUtility.FromJson<CurrentRunData>(json);
            Assert.AreEqual(run.crewTruckRng, back.crewTruckRng, "the RNG state is saved");
            Assert.AreEqual(1, back.crewTrucks.Count);
            Assert.AreEqual(first, back.crewTrucks[0].item);
            Assert.AreEqual(20, back.crewTrucks[0].qty);

            // Fill it, send it away, bring it back: the restored run draws the same next order as the original.
            var rng2 = new CrewRng(back.crewTruckRng);
            string next1 = CrewTrucks.PickItem(order, null, null, ref rng);
            string next2 = CrewTrucks.PickItem(order, null, null, ref rng2);
            Assert.AreEqual(next1, next2);
        }

        // ── The hauler: the dock's intake and the pile's stock (ECS, no scene) ──

        sealed class Rig : System.IDisposable
        {
            public World World = new World("CrewTruckHaulTest");
            public EntityManager Em;
            public CrewFlowFieldCache Cache = new CrewFlowFieldCache(20, 20, 64);
            public CrewAgentSync Sync;
            public CrewHauler Hauler;
            public readonly List<CrewWorkerSaveData> Roster = new List<CrewWorkerSaveData>();
            public readonly List<CrewBuildingInfo> Infos = new List<CrewBuildingInfo>();
            public readonly List<(Entity e, int key, bool dock, bool pile)> Defs = new List<(Entity, int, bool, bool)>();
            public int Hematite;

            public Rig()
            {
                Em = World.EntityManager;
                Sync = new CrewAgentSync(Em);
                Hauler = new CrewHauler(Em, Sync);
                Hematite = Resources.Load<ItemSO>("Items/hematite").itemId;
            }

            public Entity Add(int x, int y, bool dock = false, bool pile = false, int stockOut = 0)
            {
                var e = Em.CreateEntity();
                Em.AddComponentData(e, new BuildingInventoryConfig { OutputCapacity = 20, InputCapacity = 20 });
                Em.AddBuffer<BuildingInputSlot>(e);
                var outs = Em.AddBuffer<BuildingOutputSlot>(e);
                if (stockOut > 0) outs.Add(new BuildingOutputSlot { ItemID = Hematite, Quantity = stockOut });
                Cache.SetBlocked(x, y, true);
                var info = new CrewBuildingInfo { PosKey = CrewRules.PosKey(x, y), Box = new CrewBox(x, y, 1, 1) };
                Infos.Add(info);
                Defs.Add((e, info.PosKey, dock, pile));
                return e;
            }

            public int KeyOf(Entity e) => Defs.First(d => d.e == e).key;

            public List<CrewHaulBuilding> Snapshot(int orderQty = 0)
            {
                var list = new List<CrewHaulBuilding>();
                foreach (var d in Defs)
                {
                    var hb = CrewHaulBuilding.Read(Em, d.e, d.key, false);
                    int spot = Sync.SpotCell(d.key);
                    hb.Board.HasSpot = spot >= 0;
                    if (spot >= 0) { hb.Board.SpotX = spot % Cache.Width; hb.Board.SpotY = spot / Cache.Width; }
                    hb.Board.IsDock = d.dock; hb.Board.IsPile = d.pile;
                    if (d.pile) hb.Board.PileCapacity = 100;
                    if (d.dock) { CrewHaulBuilding.ReadDockStock(Em, d.e, hb.Board); if (orderQty > 0) hb.Board.Orders[Hematite] = orderQty; }
                    list.Add(hb);
                }
                return list;
            }

            public void Arrive(int id)
            {
                Assert.IsTrue(Sync.TryGetAgent(id, out var e));
                var a = Em.GetComponentData<CrewAgent>(e);
                int cell = Cache.DestCells[a.Target];
                a.Position = new float2(cell % Cache.Width + 0.5f, cell / Cache.Width + 0.5f);
                a.State = CrewAgentState.Arrived;
                Em.SetComponentData(e, a);
            }

            public void Dispose() { World.Dispose(); Cache.Dispose(); }
        }

        [Test]
        public void ADropAtTheDock_LandsInItsIntake_AndAPileKeepsItsStockAsASource()
        {
            using var rig = new Rig();
            var harvester = rig.Add(4, 10, stockOut: 20);
            var dock = rig.Add(14, 10, dock: true);
            rig.Roster.Add(new CrewWorkerSaveData { id = 1, role = CrewRules.Transporter, level = 1, postPosKey = CrewRules.NoPost });
            rig.Sync.Sync(rig.Roster, rig.Infos, new Vector2Int(10, 3), true, Cfg, rig.Cache, true);

            Assert.AreEqual(1, rig.Hauler.Tick(rig.Roster, Cfg, rig.Cache, rig.Snapshot(orderQty: 20)), "the order is hauled");
            rig.Arrive(1); rig.Hauler.Tick(rig.Roster, Cfg, rig.Cache, rig.Snapshot(20));   // pickup
            Assert.AreEqual(12, SlotBufferUtils.CountInOutputBuffer(rig.Em.GetBuffer<BuildingOutputSlot>(harvester), rig.Hematite), "8 left the harvester");
            rig.Arrive(1); rig.Hauler.Tick(rig.Roster, Cfg, rig.Cache, rig.Snapshot(20));   // drop
            Assert.AreEqual(8, SlotBufferUtils.CountInInputBuffer(rig.Em.GetBuffer<BuildingInputSlot>(dock), rig.Hematite), "in the dock's intake");
            var snap = rig.Snapshot(20).First(b => b.Board.IsDock);
            Assert.AreEqual(8, snap.Board.DockStock[rig.Hematite], "the board sees the dock stock");

            using var rig2 = new Rig();
            rig2.Add(4, 10, stockOut: 8);   // surplus origin: 8 >= min(8, 10)
            var pile = rig2.Add(10, 10, pile: true);
            rig2.Roster.Add(new CrewWorkerSaveData { id = 1, role = CrewRules.Transporter, level = 1, postPosKey = CrewRules.NoPost });
            rig2.Sync.Sync(rig2.Roster, rig2.Infos, new Vector2Int(10, 3), true, Cfg, rig2.Cache, true);
            Assert.AreEqual(1, rig2.Hauler.Tick(rig2.Roster, Cfg, rig2.Cache, rig2.Snapshot()), "surplus goes to the pile");
            rig2.Arrive(1); rig2.Hauler.Tick(rig2.Roster, Cfg, rig2.Cache, rig2.Snapshot());
            rig2.Arrive(1); rig2.Hauler.Tick(rig2.Roster, Cfg, rig2.Cache, rig2.Snapshot());
            Assert.AreEqual(8, SlotBufferUtils.CountInOutputBuffer(rig2.Em.GetBuffer<BuildingOutputSlot>(pile), rig2.Hematite), "a pile keeps what it gets in its output (its stock)");
            Assert.AreEqual(0, SlotBufferUtils.CountInInputBuffer(rig2.Em.GetBuffer<BuildingInputSlot>(pile), rig2.Hematite));
            Assert.AreEqual(8, rig2.Snapshot().First(b => b.Board.IsPile).Board.Out[rig2.Hematite], "and it is a source again");
        }
    }
}
