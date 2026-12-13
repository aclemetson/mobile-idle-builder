using System.Collections.Generic;
using MobileIdleBuilder.Crew;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Owner 2026-12-09: transporter routes (a building to pick up from, one to deliver to; strict since 2026-12-10: nothing else) and
    /// crew building names ("Roaster 2", numbered in creation order, never reused; creation order is the board's tie-break).
    /// </summary>
    [TestFixture]
    public class CrewRouteTests
    {
        static readonly CrewConfig Cfg = CrewConfig.Default;
        const int Ore = 101, Oxide = 102;

        static CrewBoardBuilding Bld(int key, int x, int y, bool running = false, int outCap = 20) =>
            new CrewBoardBuilding { Key = key, SpotX = x, SpotY = y, Running = running, OutputCapacity = outCap };

        static CrewBoardBuilding Source(int key, int x, int y, int item, int stock, int outCap = 20)
        {
            var b = Bld(key, x, y, false, outCap);
            b.Out[item] = stock;
            return b;
        }

        static CrewBoardBuilding Consumer(int key, int x, int y, int item, int recipeQty)
        {
            var b = Bld(key, x, y, true);
            b.Inputs.Add(new CrewBoardInput { Item = item, RecipeQty = recipeQty });
            return b;
        }

        static CrewBoardBuilding Dock(int key, int x, int y)
        {
            var b = Bld(key, x, y);
            b.IsDock = true;
            return b;
        }

        static CrewBoardWorker Worker(int id, int x, int y, int from = 0, int to = 0) =>
            new CrewBoardWorker { Id = id, X = x, Y = y, Level = 1, From = from, To = to };

        // ── The job board ───────────────────────────────────────────────────

        [Test]
        public void ARoutedTransporter_TakesItsRoute_EvenWhenAnotherJobIsNearer()
        {
            var near = Source(1, 1, 0, Ore, 20);
            var far = Source(2, 30, 0, Ore, 20);
            var roaster = Consumer(3, 2, 0, Ore, 2);
            // Unrouted, it takes the nearest harvester.
            var plain = CrewJobBoard.Plan(new[] { near, far, roaster }, new[] { Worker(7, 0, 0) }, Cfg);
            Assert.AreEqual(1, plain[0].Source);
            // From the far harvester: it walks there.
            var routed = CrewJobBoard.Plan(new[] { near, far, roaster }, new[] { Worker(7, 0, 0, from: 2) }, Cfg);
            Assert.AreEqual(1, routed.Count);
            Assert.AreEqual(2, routed[0].Source);
            Assert.AreEqual(3, routed[0].Dest);
        }

        [Test]
        public void OneHarvester_TwoRoutes_OreToTheRoaster_AndOreToTheDock()
        {
            var harvester = Source(1, 0, 0, Ore, 40);
            var roaster = Consumer(2, 5, 0, Ore, 2);
            var dock = Dock(3, 10, 0);
            var plans = CrewJobBoard.Plan(new[] { harvester, roaster, dock },
                new[] { Worker(7, 0, 0, from: 1, to: 3), Worker(8, 0, 0, from: 1, to: 2) }, Cfg);
            Assert.AreEqual(2, plans.Count);
            var toDock = plans.Find(p => p.WorkerId == 7);
            var toRoaster = plans.Find(p => p.WorkerId == 8);
            Assert.AreEqual(3, toDock.Dest, "no truck order: the harvester's surplus goes to the dock on this route");
            Assert.AreEqual(CrewJobBoard.PrioSurplus, toDock.Priority);
            Assert.AreEqual(2, toRoaster.Dest);
            Assert.AreEqual(5, toRoaster.Qty, "the roaster's need");
        }

        [Test]
        public void ARouteWithNothingOnIt_Waits_AndLeavesTheOtherJobToAnUnroutedTransporter()
        {
            var empty = Source(1, 0, 0, Ore, 0);
            var other = Source(2, 3, 0, Oxide, 20);
            var forge = Consumer(4, 6, 0, Oxide, 2);
            Assert.IsEmpty(CrewJobBoard.Plan(new[] { empty, other, forge }, new[] { Worker(7, 0, 0, from: 1) }, Cfg),
                "nothing to pick up at its building: it waits (owner 2026-12-10)");
            var plans = CrewJobBoard.Plan(new[] { empty, other, forge }, new[] { Worker(7, 0, 0, from: 1), Worker(8, 0, 0) }, Cfg);
            Assert.AreEqual(1, plans.Count);
            Assert.AreEqual(8, plans[0].WorkerId, "the unrouted one takes it");
        }

        [Test]
        public void ARoutedTransporter_NeverCarriesOffItsRoute()
        {
            // Owner 2026-12-10: Harvester 1 -> Roaster 1 was carrying to the dock, Harvester 2 -> Dock from Harvester 1.
            var h1 = Source(1, 0, 0, Ore, 40);
            var h2 = Source(2, 0, 4, Ore, 40);
            var roaster = Consumer(3, 5, 0, Oxide, 2);   // wants something the harvesters do not make
            var dock = Dock(4, 10, 0);
            var plans = CrewJobBoard.Plan(new[] { h1, h2, roaster, dock },
                new[] { Worker(7, 0, 0, from: 1, to: 3), Worker(8, 0, 0, from: 2, to: 4) }, Cfg);
            Assert.AreEqual(1, plans.Count, "the Roaster route has nothing on it");
            Assert.AreEqual(8, plans[0].WorkerId);
            Assert.AreEqual(2, plans[0].Source, "from its own harvester");
            Assert.AreEqual(4, plans[0].Dest);
        }

        [Test]
        public void AJobFitsARoute_OnlyWhenBothEndsMatch()
        {
            Assert.IsTrue(CrewRoutes.Fits(0, 0, 5, 9), "no route: anything");
            Assert.IsTrue(CrewRoutes.Fits(5, 0, 5, 9));
            Assert.IsFalse(CrewRoutes.Fits(5, 0, 6, 9), "from another building");
            Assert.IsTrue(CrewRoutes.Fits(0, 9, 6, 9));
            Assert.IsFalse(CrewRoutes.Fits(5, 9, 5, 8), "to another building");
        }

        [Test]
        public void AToRoute_FillsThatBuildingFirst_FromTheNearestSource()
        {
            var src = Source(1, 0, 0, Ore, 40);
            var first = Consumer(2, 2, 0, Ore, 2);
            var second = Consumer(3, 20, 0, Ore, 2);
            var plans = CrewJobBoard.Plan(new[] { src, first, second }, new[] { Worker(7, 0, 0, to: 3) }, Cfg);
            Assert.AreEqual(3, plans[0].Dest, "delivers to its building before the nearer one");
        }

        [Test]
        public void ARouteToAnOffOrMissingBuilding_IsIgnored()
        {
            var src = Source(1, 0, 0, Ore, 40);
            var roaster = Consumer(2, 2, 0, Ore, 2);
            Assert.IsEmpty(CrewJobBoard.Plan(new[] { src, roaster }, new[] { Worker(7, 0, 0, from: 99) }, Cfg),
                "its building is gone: it waits (demolishing clears the route, CrewRoutes.Drop)");
            src.Priority = CrewPriority.Off;
            Assert.IsEmpty(CrewJobBoard.Plan(new[] { src, roaster }, new[] { Worker(7, 0, 0, from: 1) }, Cfg), "an Off building is never a source");
        }

        [Test]
        public void ARouteNeverSendsSurplus_IntoAProductionBuilding_OrPileToPile()
        {
            var harvester = Source(1, 0, 0, Ore, 40);
            var roaster = Consumer(2, 5, 0, Oxide, 2);   // wants something else
            Assert.IsEmpty(CrewJobBoard.Plan(new[] { harvester, roaster }, new[] { Worker(7, 0, 0, from: 1, to: 2) }, Cfg));
            var pileA = Source(3, 0, 2, Ore, 10); pileA.IsPile = true; pileA.PileCapacity = 100;
            var pileB = Bld(4, 4, 2); pileB.IsPile = true; pileB.PileCapacity = 100;
            var plans = CrewJobBoard.Plan(new[] { pileA, pileB }, new[] { Worker(7, 0, 0, from: 3) }, Cfg);
            Assert.IsEmpty(plans, "a pile's stock goes on to the dock, never to another pile");
        }

        // ── Why a routed transporter waits (owner 2026-12-10, the Routes tab) ──

        static CrewJobBoard.RouteWait Why(CrewBoardWorker w, CrewBoardBuilding[] b, out int about, out int item) =>
            CrewJobBoard.WhyWaiting(w, b, Cfg, out about, out item);

        [Test]
        public void Waits_WhenItsDestinationNeedsNothing()
        {
            var h = Source(1, 0, 0, Ore, 20);
            var roaster = Consumer(2, 5, 0, Ore, 2);
            roaster.Inputs[0] = new CrewBoardInput { Item = Ore, RecipeQty = 2, Have = 50 };   // full
            Assert.AreEqual(CrewJobBoard.RouteWait.NoNeedAtTo, Why(Worker(7, 0, 0, 1, 2), new[] { h, roaster }, out int about, out _));
            Assert.AreEqual(2, about);
        }

        [Test]
        public void Waits_WhenThePickUpIsEmpty_OrHasTheWrongItem()
        {
            var empty = Source(1, 0, 0, Ore, 0);
            var roaster = Consumer(2, 5, 0, Ore, 2);
            Assert.AreEqual(CrewJobBoard.RouteWait.NothingToPickUp, Why(Worker(7, 0, 0, 1, 2), new[] { empty, roaster }, out int about, out _));
            Assert.AreEqual(1, about);
            var oxide = Source(3, 0, 2, Oxide, 20);
            Assert.AreEqual(CrewJobBoard.RouteWait.NeedsOtherItems, Why(Worker(7, 0, 0, 3, 2), new[] { oxide, roaster }, out about, out int item));
            Assert.AreEqual(2, about);
            Assert.AreEqual(Ore, item);
        }

        [Test]
        public void Waits_ForTheLab_OnAuto_WithoutTheMoney()
        {
            var roaster = Source(1, 0, 0, Oxide, 20);
            var lab = Bld(2, 5, 0);
            lab.IsLab = true; lab.LabMode = CrewLabMode.Auto; lab.LabMoney = 5987; lab.LabPayroll = 137.75;
            lab.LabWants.Add(new CrewLabWant { Item = Oxide, Remaining = 39, MoneyCost = 46275 });
            Assert.AreEqual(CrewJobBoard.RouteWait.LabOnAuto, Why(Worker(7, 0, 0, 1, 2), new[] { roaster, lab }, out _, out int item));
            Assert.AreEqual(Oxide, item);
            lab.LabMode = CrewLabMode.Now;
            Assert.AreEqual(CrewJobBoard.RouteWait.None, Why(Worker(7, 0, 0, 1, 2), new[] { roaster, lab }, out _, out _), "on Now it carries");
        }

        [Test]
        public void ARouteWithWork_OrNoRoute_IsNotWaiting()
        {
            var h = Source(1, 0, 0, Ore, 20);
            var roaster = Consumer(2, 5, 0, Ore, 2);
            Assert.AreEqual(CrewJobBoard.RouteWait.None, Why(Worker(7, 0, 0, 1, 2), new[] { h, roaster }, out _, out _));
            Assert.AreEqual(CrewJobBoard.RouteWait.None, Why(Worker(7, 0, 0), new[] { h, roaster }, out _, out _));
            Assert.AreEqual(CrewJobBoard.RouteWait.EndGone, Why(Worker(7, 0, 0, 99, 0), new[] { h, roaster }, out _, out _));
            h.Priority = CrewPriority.Off;
            Assert.AreEqual(CrewJobBoard.RouteWait.EndOff, Why(Worker(7, 0, 0, 1, 2), new[] { h, roaster }, out _, out _));
        }

        // ── Names ──────────────────────────────────────────────────────────

        [Test]
        public void BuildingsAreNumberedPerType_InCreationOrder_AndNumbersAreNeverReused()
        {
            var run = new CurrentRunData();
            Assert.AreEqual(1, CrewNames.Ensure(run, 30005, "roaster").number);
            Assert.AreEqual(1, CrewNames.Ensure(run, 50005, "metal_harvester").number);
            Assert.AreEqual(2, CrewNames.Ensure(run, 70005, "roaster").number);
            Assert.AreEqual(1, CrewNames.Ensure(run, 30005, "roaster").number, "asking again keeps it");
            Assert.Less(CrewNames.Seq(run, 30005), CrewNames.Seq(run, 70005), "creation order");
            CrewNames.Remove(run, 70005);
            Assert.AreEqual(3, CrewNames.Ensure(run, 90005, "roaster").number, "Roaster 2 was demolished: the next is 3");
            Assert.IsTrue(CrewNames.Move(run, 30005, 40006));
            Assert.AreEqual(1, CrewNames.Get(run, 40006).number, "a moved building keeps its name");
            Assert.IsNull(CrewNames.Ensure(run, 11111, CrewService.PoleId), "poles get no name");
            Assert.AreEqual("Roaster 3", CrewNames.Display("Roaster", "roaster", 3));
            Assert.AreEqual("Truck Dock", CrewNames.Display("Truck Dock", CrewService.DockId, 1), "single buildings show no number");
        }

        [Test]
        public void Routes_FollowAMovedBuilding_ClearWhenItIsDemolished_AndOnRetrain()
        {
            var t = new CrewWorkerSaveData { id = 1, role = CrewRules.Transporter };
            var roster = new List<CrewWorkerSaveData> { t };
            Assert.IsTrue(CrewRoutes.Set(t, 30005, 140003));
            Assert.AreEqual(1, CrewRoutes.Move(roster, 30005, 40006));
            Assert.AreEqual(40006, t.routeFrom);
            Assert.AreEqual(1, CrewRoutes.Drop(roster, 140003));
            Assert.AreEqual(CrewRoutes.Any, t.routeTo);
            var run = new CurrentRunData();
            run.crew.Add(t);
            Assert.AreEqual(CrewResult.Ok, CrewRules.Retrain(Cfg, run, 1, CrewRules.Builder));
            Assert.IsFalse(CrewRoutes.HasRoute(t), "a route is a transporter's");
        }
    }
}
