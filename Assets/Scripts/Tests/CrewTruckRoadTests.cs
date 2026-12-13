using System.Collections.Generic;
using MobileIdleBuilder.Crew;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// 2026-12-10: trucks drive out over a bridge into a tunnel and back. The spacing rules (<see cref="CrewTrucks.Staggered"/>,
    /// <see cref="CrewTrucks.LeaveDelay"/>), the order picked as a truck leaves the tunnel, the route's poses and the road's
    /// reserved cells.
    /// </summary>
    [TestFixture]
    public class CrewTruckRoadTests
    {
        static readonly CrewConfig Cfg = CrewConfig.Default;

        sealed class Stock : ICrewStock
        {
            public readonly Dictionary<string, int> D = new Dictionary<string, int>();
            public int Count(string item) => D.TryGetValue(item, out int v) ? v : 0;
            public void Take(string item, int qty) => D[item] = Count(item) - qty;
        }

        static CrewTruckSaveData Waiting(int bay, string item, int loaded) =>
            new CrewTruckSaveData { bay = bay, item = item, qty = 20, loaded = loaded };

        // ── Spacing ──────────────────────────────────────────────────────────

        [Test]
        public void TwoTrucksFillingTogether_LeaveInAQueue_AndComeBackApart()
        {
            var trucks = new List<CrewTruckSaveData> { Waiting(0, "steel", 19), Waiting(1, "steel", 19) };
            var stock = new Stock(); stock.D["steel"] = 10;
            // one big load step fills both (one truck loads at a time, so two steps)
            CrewTrucks.Step(Cfg, trucks, 2, 1f, 5f, stock, null, () => "steel", (i, q) => 1d);
            CrewTrucks.Step(Cfg, trucks, 2, 1f, 5f, stock, null, () => "steel", (i, q) => 1d);
            Assert.That(trucks[0].away, Is.GreaterThan(0f));
            Assert.That(trucks[1].away, Is.GreaterThan(0f));
            Assert.GreaterOrEqual(Mathf.Abs(trucks[0].away - trucks[1].away), CrewTrucks.ArrivalGap - 1e-3f, "they come back apart");
            float start0 = trucks[0].away - (trucks[0].trip - trucks[0].leave);
            float start1 = trucks[1].away - (trucks[1].trip - trucks[1].leave);
            Assert.GreaterOrEqual(Mathf.Abs(start0 - start1), CrewTrucks.LeaveGap - 1e-3f, "they pull out one after the other");
        }

        [Test]
        public void Staggered_PushesPastEveryTruckTooClose_AndKeepsAFreeTime()
        {
            var me = new CrewTruckSaveData { bay = 3 };
            var trucks = new List<CrewTruckSaveData>
            {
                new CrewTruckSaveData { bay = 0, away = 60f }, new CrewTruckSaveData { bay = 1, away = 64f }, me,
            };
            Assert.AreEqual(70f, CrewTrucks.Staggered(trucks, me, 4, 60f), 1e-4f);
            Assert.AreEqual(30f, CrewTrucks.Staggered(trucks, me, 4, 30f), 1e-4f, "a free time is kept");
            var closed = new List<CrewTruckSaveData> { new CrewTruckSaveData { bay = 2, away = 60f }, new CrewTruckSaveData { bay = 3, away = 62f } };
            Assert.AreEqual(60f, CrewTrucks.Staggered(closed, me, 2, 60f), 1e-4f, "trucks of closed bays don't count");
        }

        [Test]
        public void LeaveDelay_WaitsWhileAReturningTruckTurnsOnThePad()
        {
            var me = new CrewTruckSaveData { bay = 0 };
            var back = new CrewTruckSaveData { bay = 1, away = 8f, trip = 60f, leave = 0f, next = "steel" };
            float d = CrewTrucks.LeaveDelay(new List<CrewTruckSaveData> { me, back }, me, 2);
            float inFrom = back.away - CrewTrucks.PadInFrom, inTo = back.away - CrewTrucks.PadInTo;
            Assert.That(d + CrewTrucks.PadOutTo <= inFrom || d + CrewTrucks.PadOutFrom >= inTo, $"pulls out at {d}: off the pad while the other turns");
            Assert.AreEqual(0f, CrewTrucks.LeaveDelay(new List<CrewTruckSaveData> { me }, me, 2), "an empty road: straight away");
        }

        // ── The order, picked as the truck leaves the tunnel ─────────────────

        [Test]
        public void Order_IsPickedAsTheTruckStartsItsDriveIn_AndItArrivesWithIt()
        {
            var t = new CrewTruckSaveData { bay = 0, away = CrewTrucks.ArriveDrive + 0.5f, trip = 60f, leave = 0f };
            var trucks = new List<CrewTruckSaveData> { t };
            int asked = 0;
            CrewTrucks.Step(Cfg, trucks, 1, 1f, 0f, new Stock(), null, () => { asked++; return "steel"; }, null);
            Assert.AreEqual("steel", t.next, "known while it drives in");
            Assert.AreEqual(1, asked);
            Assert.That(string.IsNullOrEmpty(t.item));
            CrewTrucks.Step(Cfg, trucks, 1, CrewTrucks.ArriveDrive, 0f, new Stock(), null, () => { asked++; return "copper"; }, null);
            Assert.AreEqual("steel", t.item, "arrives with the order it drove in with");
            Assert.AreEqual(1, asked, "no second pick");
            Assert.That(string.IsNullOrEmpty(t.next));
        }

        [Test]
        public void NewBays_TrucksComeInApart()
        {
            var trucks = new List<CrewTruckSaveData>();
            CrewTrucks.Step(Cfg, trucks, 3, 0f, 0f, new Stock(), null, () => "steel", null);
            Assert.AreEqual(3, trucks.Count);
            Assert.AreEqual(CrewTrucks.FirstArrival, trucks[0].away, 1e-4f);
            Assert.AreEqual(CrewTrucks.FirstArrival + CrewTrucks.ArrivalGap, trucks[1].away, 1e-4f);
            Assert.AreEqual(CrewTrucks.FirstArrival + 2f * CrewTrucks.ArrivalGap, trucks[2].away, 1e-4f);
        }

        // ── The route ────────────────────────────────────────────────────────

        static CrewTruckRoute Route() => new CrewTruckRoute(14, 3, 3, 2, 1.5f);

        [Test]
        public void Leaving_StartsAtTheBay_AndEndsGoneInTheTunnel()
        {
            var r = Route();
            for (int bay = 0; bay < CrewTrucks.MaxBays; bay++)
            {
                var a = r.Leaving(bay, 0f);
                Assert.AreEqual(r.Park(bay).x, a.Position.x, 1e-3f);
                Assert.AreEqual(r.Park(bay).y, a.Position.z, 1e-3f);
                Assert.IsTrue(a.Visible);
                var end = r.Leaving(bay, CrewTrucks.LeaveDrive);
                Assert.IsFalse(end.Visible, "gone into the tunnel");
                Assert.Less(end.Position.z, r.HillZ);
            }
        }

        [Test]
        public void Arriving_ComesOutOfTheTunnel_AndBacksIntoItsBay()
        {
            var r = Route();
            for (int bay = 0; bay < CrewTrucks.MaxBays; bay++)
            {
                Assert.IsFalse(r.Arriving(bay, 0f).Visible, "starts inside the tunnel");
                var end = r.Arriving(bay, CrewTrucks.ArriveDrive);
                Assert.AreEqual(r.Park(bay).x, end.Position.x, 1e-3f);
                Assert.AreEqual(r.Park(bay).y, end.Position.z, 1e-3f);
                Assert.AreEqual(-1f, end.Heading.y, 1e-3f, "parked cab south, tail at the dock");
            }
        }

        [Test]
        public void Drives_AreSmooth_NoJumpsOrSpins()
        {
            var r = Route();
            const float dt = 0.05f;
            for (int bay = 0; bay < CrewTrucks.MaxBays; bay++)
                foreach (bool arriving in new[] { false, true })
                {
                    float total = arriving ? CrewTrucks.ArriveDrive : CrewTrucks.LeaveDrive;
                    var prev = arriving ? r.Arriving(bay, 0f) : r.Leaving(bay, 0f);
                    for (float t = dt; t <= total + 1e-4f; t += dt)
                    {
                        var p = arriving ? r.Arriving(bay, t) : r.Leaving(bay, t);
                        Assert.Less((p.Position - prev.Position).magnitude, 0.5f, $"bay {bay} {(arriving ? "in" : "out")} at {t:0.00}: a jump");
                        Assert.Less(Vector2.Angle(prev.Heading, p.Heading), 12f, $"bay {bay} {(arriving ? "in" : "out")} at {t:0.00}: a spin");
                        prev = p;
                    }
                }
        }

        [Test]
        public void PadWindows_MatchTheRoute()
        {
            var r = Route();
            const float dt = 0.05f;
            for (int bay = 0; bay < CrewTrucks.MaxBays; bay++)
            {
                for (float t = 0f; t <= CrewTrucks.ArriveDrive; t += dt)
                {
                    var p = r.Arriving(bay, t);
                    bool onPad = p.Position.z < r.ShoreZ && p.Position.z > r.PadEndZ;
                    float before = CrewTrucks.ArriveDrive - t;
                    if (onPad && p.Position.x != r.InX)
                        Assert.That(before <= CrewTrucks.PadInFrom + 1e-3f && before >= CrewTrucks.PadInTo - 1e-3f, $"bay {bay}: off the inbound lane on the pad {before:0.00} s before docking");
                }
                for (float t = 0f; t <= CrewTrucks.LeaveDrive; t += dt)
                {
                    var p = r.Leaving(bay, t);
                    bool onPad = p.Position.z < r.ShoreZ && p.Position.z > r.PadEndZ;
                    if (onPad) Assert.That(t >= CrewTrucks.PadOutFrom - 1e-3f && t <= CrewTrucks.PadOutTo + 1e-3f, $"bay {bay}: on the pad {t:0.00} s after pulling out");
                }
            }
        }

        [Test]
        public void RoadCells_AreTheDockColumnsSouthOfIt()
        {
            var dock = new RectInt(14, 3, 3, 2);
            Assert.IsTrue(CrewTruckRoute.IsRoadCell(dock, 14, 0));
            Assert.IsTrue(CrewTruckRoute.IsRoadCell(dock, 16, 2));
            Assert.IsFalse(CrewTruckRoute.IsRoadCell(dock, 13, 1), "beside the road");
            Assert.IsFalse(CrewTruckRoute.IsRoadCell(dock, 17, 1));
            Assert.IsFalse(CrewTruckRoute.IsRoadCell(dock, 15, 3), "the dock itself");
        }
    }
}
