using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// C4c: hauling priorities (the board, the save, the run helpers) and the Jobs view-model. All pure: no ECS world.
    /// </summary>
    [TestFixture]
    public class CrewPriorityTests
    {
        static readonly CrewConfig Cfg = CrewConfig.Default;
        const int Ore = 101, Oxide = 102;

        static CrewBoardBuilding Bld(int key, int x, int y, bool running = false, CrewPriority prio = CrewPriority.Normal) =>
            new CrewBoardBuilding { Key = key, SpotX = x, SpotY = y, Running = running, OutputCapacity = 20, Priority = prio };

        static CrewBoardBuilding Source(int key, int x, int y, int item, int stock, CrewPriority prio = CrewPriority.Normal)
        {
            var b = Bld(key, x, y, false, prio);
            b.Out[item] = stock;
            return b;
        }

        static CrewBoardBuilding Consumer(int key, int x, int y, int item, int recipeQty, CrewPriority prio = CrewPriority.Normal, bool running = true)
        {
            var b = Bld(key, x, y, running, prio);
            b.Inputs.Add(new CrewBoardInput { Item = item, RecipeQty = recipeQty, Have = 0 });
            return b;
        }

        static CrewBoardBuilding Demon(int key, int x, int y, CrewPriority prio = CrewPriority.Normal)
        {
            var b = Bld(key, x, y, false, prio);
            b.IsDemon = true;
            return b;
        }

        static CrewBoardWorker Worker(int id, int x, int y) => new CrewBoardWorker { Id = id, X = x, Y = y, Level = 1 };

        static List<CrewHaulPlan> Plan(CrewBoardBuilding[] b, params CrewBoardWorker[] w) => CrewJobBoard.Plan(b, w, Cfg);

        // ── The board ────────────────────────────────────────────────────────

        [Test]
        public void AHighBuildingsInputNeed_IsPlannedBeforeANearerNormalOne()
        {
            var src = Source(1, 0, 0, Ore, 100);
            var nearNormal = Consumer(2, 2, 0, Ore, 3);
            var farHigh = Consumer(3, 15, 0, Ore, 3, CrewPriority.High);
            var p = Plan(new[] { src, nearNormal, farHigh }, Worker(1, 0, 0));
            Assert.AreEqual(1, p.Count, "one transporter, one job");
            Assert.AreEqual(3, p[0].Dest, "the High building first, though it is farther");

            // Without the setting the board's order (the nearer one listed first) wins.
            farHigh.Priority = CrewPriority.Normal;
            Assert.AreEqual(2, Plan(new[] { src, nearNormal, farHigh }, Worker(1, 0, 0))[0].Dest);
        }

        [Test]
        public void DistanceStillBreaksTiesInsideAPriority()
        {
            var nearSrc = Source(1, 2, 0, Ore, 100);
            var farSrc = Source(2, 12, 0, Ore, 100);
            var high = Consumer(3, 0, 0, Ore, 3, CrewPriority.High);
            var p = Plan(new[] { farSrc, nearSrc, high }, Worker(1, 0, 0));
            Assert.AreEqual(1, p[0].Source, "the nearest source still feeds the High building");
        }

        [Test]
        public void HighSurplus_GoesBeforeNormalSurplus()
        {
            var normal = Source(1, 0, 0, Oxide, 8);
            var high = Source(2, 9, 0, Oxide, 8, CrewPriority.High);
            var demon = Demon(3, 5, 0);
            var p = Plan(new[] { normal, high, demon }, Worker(1, 0, 0));
            Assert.AreEqual(1, p.Count);
            Assert.AreEqual(CrewJobBoard.PrioSurplus, p[0].Priority);
            Assert.AreEqual(2, p[0].Source, "the High building's surplus first");

            p = Plan(new[] { normal, high, demon }, Worker(1, 0, 0), Worker(2, 0, 0));
            Assert.AreEqual(new[] { 2, 1 }, new[] { p[0].Source, p[1].Source });
        }

        [Test]
        public void InputsStillComeBeforeAnySurplus_EvenHighSurplus()
        {
            var highSurplus = Source(1, 0, 0, Oxide, 8, CrewPriority.High);
            var oreSource = Source(2, 9, 0, Ore, 20);
            var normalNeed = Consumer(3, 10, 0, Ore, 3);
            var demon = Demon(4, 1, 0);
            var p = Plan(new[] { highSurplus, oreSource, normalNeed, demon }, Worker(1, 0, 0));
            Assert.AreEqual(1, p.Count);
            Assert.AreEqual(CrewJobBoard.PrioInput, p[0].Priority, "the Normal input need beats the High surplus");
            Assert.AreEqual(3, p[0].Dest);
        }

        [Test]
        public void AnOffBuilding_GetsNoDeliveries()
        {
            var src = Source(1, 0, 0, Ore, 100);
            var off = Consumer(2, 5, 0, Ore, 3, CrewPriority.Off);
            Assert.IsEmpty(Plan(new[] { src, off }, Worker(1, 0, 0)));
            Assert.IsEmpty(CrewJobBoard.OpenNeeds(new[] { src, off }, Cfg), "it posts no needs either");
        }

        [Test]
        public void AnOffBuildingsOutput_IsNeverPickedUp_ForANeedOrAsSurplus()
        {
            var offSource = Source(1, 0, 0, Ore, 100, CrewPriority.Off);
            var consumer = Consumer(2, 5, 0, Ore, 3);
            var demon = Demon(3, 1, 0);
            Assert.IsEmpty(Plan(new[] { offSource, consumer, demon }, Worker(1, 0, 0)), "not for the need, not as surplus");

            // A Normal source beside it does serve the need.
            var other = Source(4, 20, 0, Ore, 100);
            Assert.AreEqual(4, Plan(new[] { offSource, other, consumer, demon }, Worker(1, 0, 0))[0].Source);
        }

        [Test]
        public void AnOffBuildingsExistingReservations_AreKept()
        {
            // A haul already under way to a building that turns Off: its incoming booking still counts (it finishes), so the board
            // neither cancels it nor books a second one.
            var src = Source(1, 0, 0, Ore, 100);
            var off = Consumer(2, 5, 0, Ore, 3, CrewPriority.Off);
            off.Incoming[Ore] = 5;
            Assert.IsEmpty(Plan(new[] { src, off }, Worker(1, 0, 0)));
            Assert.AreEqual(5, off.Incoming[Ore], "the board reads the reservations, never changes them");
        }

        [Test]
        public void TheDemon_IsAlwaysNormal()
        {
            var surplus = Source(1, 0, 0, Oxide, 8);
            var demon = Demon(2, 5, 0, CrewPriority.Off);   // even if the data said Off
            Assert.AreEqual(CrewPriority.Normal, demon.EffectivePriority);
            var p = Plan(new[] { surplus, demon }, Worker(1, 0, 0));
            Assert.AreEqual(1, p.Count, "the Demon still takes the surplus");
            Assert.AreEqual(2, p[0].Dest);
            Assert.AreEqual(CrewPriority.Normal, Demon(2, 5, 0, CrewPriority.High).EffectivePriority);
        }

        // ── The run helpers and the save ─────────────────────────────────────

        [Test]
        public void SetAndGet_AndNormalIsNotStored()
        {
            var run = new CurrentRunData();
            Assert.AreEqual(CrewPriority.Normal, CrewPriorities.Get(run, 40010), "default");
            Assert.IsTrue(CrewPriorities.Set(run, 40010, CrewPriority.High));
            Assert.AreEqual(CrewPriority.High, CrewPriorities.Get(run, 40010));
            Assert.IsFalse(CrewPriorities.Set(run, 40010, CrewPriority.High), "no change");
            CrewPriorities.Set(run, 40010, CrewPriority.Off);
            Assert.AreEqual(CrewPriority.Off, CrewPriorities.Get(run, 40010));
            Assert.AreEqual(1, run.crewPriorities.Count, "one entry per building");
            CrewPriorities.Set(run, 40010, CrewPriority.Normal);
            Assert.AreEqual(0, run.crewPriorities.Count, "Normal clears the entry");
            Assert.AreEqual(CrewPriority.Normal, CrewPriorities.Get(null, 1), "no run: Normal");
        }

        [Test]
        public void Save_RoundTripsThePriorities_AndAnOldSaveLoadsAllNormal()
        {
            var run = new CurrentRunData();
            CrewPriorities.Set(run, 40010, CrewPriority.High);
            CrewPriorities.Set(run, 100020, CrewPriority.Off);
            var back = JsonUtility.FromJson<CurrentRunData>(JsonUtility.ToJson(run));
            Assert.AreEqual(CrewPriority.High, CrewPriorities.Get(back, 40010));
            Assert.AreEqual(CrewPriority.Off, CrewPriorities.Get(back, 100020));
            Assert.AreEqual(CrewPriority.Normal, CrewPriorities.Get(back, 5));

            var old = JsonUtility.FromJson<CurrentRunData>("{\"baseCurrency\":5}");
            Assert.IsNotNull(old.crewPriorities);
            Assert.AreEqual(0, old.crewPriorities.Count);
        }

        [Test]
        public void AMove_KeepsTheSettingAtTheNewKey()
        {
            var run = new CurrentRunData();
            CrewPriorities.Set(run, 40010, CrewPriority.Off);
            Assert.IsTrue(CrewPriorities.Move(run, 40010, 70012));
            Assert.AreEqual(CrewPriority.Normal, CrewPriorities.Get(run, 40010));
            Assert.AreEqual(CrewPriority.Off, CrewPriorities.Get(run, 70012));
            Assert.AreEqual(1, run.crewPriorities.Count);
            Assert.IsFalse(CrewPriorities.Move(run, 1, 2), "a Normal building has nothing to carry");
        }

        [Test]
        public void ADemolish_RemovesTheEntry()
        {
            var run = new CurrentRunData();
            CrewPriorities.Set(run, 40010, CrewPriority.High);
            Assert.IsTrue(CrewPriorities.Remove(run, 40010));
            Assert.AreEqual(0, run.crewPriorities.Count);
            Assert.IsFalse(CrewPriorities.Remove(run, 40010));
        }

        [Test]
        public void APrestige_ClearsThePriorities()
        {
            var save = new SaveData();
            CrewPriorities.Set(save.currentRun, 40010, CrewPriority.Off);
            PrestigeRunReset.ResetRun(save, 250);
            Assert.AreEqual(CrewPriority.Normal, CrewPriorities.Get(save.currentRun, 40010));
            Assert.AreEqual(0, save.currentRun.crewPriorities.Count);
        }

        // ── The Jobs view-model ──────────────────────────────────────────────

        static string B(int key) => "B" + key;
        static string I(int item) => "I" + item;

        static CrewViewWorker Idle(int n) => new CrewViewWorker { Number = n };
        static CrewViewWorker Busy(int n, bool carrying = false, bool confused = false) =>
            new CrewViewWorker { Number = n, HasHaul = true, Carrying = carrying, Confused = confused, Source = 1, Dest = 2, Item = Ore, Qty = 5 };

        static CrewJobView.Model View(CrewBoardBuilding[] b, params CrewViewWorker[] w) => CrewJobView.Build(b, Cfg, w, B, I);

        [Test]
        public void TheSummaryNumbers_CountBusyIdleAndWaiting()
        {
            var need = Consumer(2, 5, 0, Ore, 3);
            var m = View(new[] { need }, Busy(1), Idle(2), Idle(3));
            Assert.AreEqual(3, m.Transporters);
            Assert.AreEqual(1, m.Busy);
            Assert.AreEqual(2, m.Idle);
            Assert.AreEqual(1, m.JobsWaiting);
            StringAssert.Contains("3 transporters: 1 busy, 2 idle. 1 jobs waiting.", m.Summary);
        }

        [Test]
        public void TheSummary_SaysTransporterForOne()
        {
            var m = View(new[] { Consumer(2, 5, 0, Ore, 3) }, Idle(1));
            StringAssert.Contains("1 transporter: 0 busy, 1 idle.", m.Summary);
        }

        [Test]
        public void AMovedBuilding_KeepsItsCrew_PostsFollowTheNewKey()
        {
            var roster = new List<CrewWorkerSaveData>
            {
                new CrewWorkerSaveData { id = 1, role = "miner",   postPosKey = 40010 },
                new CrewWorkerSaveData { id = 2, role = "miner",   postPosKey = 40010 },
                new CrewWorkerSaveData { id = 3, role = "smelter", postPosKey = 70010 },
                new CrewWorkerSaveData { id = 4, role = "transporter" },
            };
            Assert.AreEqual(2, CrewRules.MovePosts(roster, 40010, 90012));
            Assert.AreEqual(90012, roster[0].postPosKey);
            Assert.AreEqual(90012, roster[1].postPosKey);
            Assert.AreEqual(70010, roster[2].postPosKey, "other buildings' crews stay");
            Assert.AreEqual(-1, roster[3].postPosKey, "no post stays no post");
            Assert.AreEqual(0, CrewRules.MovePosts(roster, 90012, 90012));
            Assert.AreEqual(0, CrewRules.MovePosts(roster, -1, 5), "an unposted key never moves");
        }

        [Test]
        public void TheHireMoreLine_ShowsOnlyWhenJobsWaitWithNoIdleTransporter()
        {
            var need = Consumer(2, 5, 0, Ore, 3);
            Assert.IsTrue(View(new[] { need }, Busy(1)).HireMore, "jobs wait, nobody idle");
            Assert.IsTrue(View(new[] { need }).HireMore, "no transporters at all");
            Assert.IsFalse(View(new[] { need }, Busy(1), Idle(2)).HireMore, "somebody is idle");
            Assert.IsFalse(View(new CrewBoardBuilding[0], Busy(1)).HireMore, "no jobs waiting");
            StringAssert.Contains("Hire more", View(new[] { need }, Busy(1)).HireMoreText);
            Assert.AreEqual("", View(new[] { need }, Idle(1)).HireMoreText);
        }

        [Test]
        public void TheWaitingRows_FollowTheBoardOrder_WithAHighBuildingFirst()
        {
            var a = Consumer(10, 0, 0, Ore, 3);
            var b = Consumer(20, 1, 0, Ore, 3, CrewPriority.High);
            var c = Consumer(30, 2, 0, Ore, 3, CrewPriority.Off);   // Off: no row
            b.Incoming[Ore] = 2;
            var m = View(new[] { a, b, c });
            Assert.AreEqual(2, m.Waiting.Count);
            Assert.AreEqual(20, m.Waiting[0].Building, "High first");
            Assert.AreEqual(CrewPriority.High, m.Waiting[0].Priority);
            Assert.AreEqual(10, m.Waiting[1].Building);
            Assert.AreEqual(4, m.Waiting[0].Wanted, "max(5, 2 x 3) = 6, minus the 2 on the way");
            Assert.AreEqual(2, m.Waiting[0].OnTheWay);
            Assert.AreEqual("B20", m.Waiting[0].BuildingName);
            Assert.AreEqual("I" + Ore, m.Waiting[0].ItemName);
        }

        [Test]
        public void TheWaitingRows_AreCappedAtTwenty_WithAMoreLine()
        {
            var list = new List<CrewBoardBuilding>();
            for (int i = 0; i < 25; i++) list.Add(Consumer(100 + i, i, 0, Ore, 3));
            var m = View(list.ToArray());
            Assert.AreEqual(25, m.JobsWaiting);
            Assert.AreEqual(CrewJobView.MaxWaiting, m.Waiting.Count);
            Assert.AreEqual(20, m.Waiting.Count);
            Assert.AreEqual(5, m.WaitingMore);
            StringAssert.Contains("5 more", m.MoreText);
            Assert.AreEqual("", View(new[] { Consumer(1, 0, 0, Ore, 3) }).MoreText);
        }

        [Test]
        public void TheMovingRows_ShowThePhase_AndAConfusedTransporterShowsAQuestionMark()
        {
            var m = View(new CrewBoardBuilding[0], Busy(2, carrying: true), Busy(1), Busy(3, confused: true));
            Assert.AreEqual(3, m.Moving.Count);
            Assert.AreEqual(new[] { 1, 2, 3 }, new[] { m.Moving[0].Number, m.Moving[1].Number, m.Moving[2].Number }, "by transporter number");
            Assert.AreEqual("to pickup", m.Moving[0].PhaseText);
            Assert.AreEqual("delivering", m.Moving[1].PhaseText);
            Assert.AreEqual("?", m.Moving[2].PhaseText, "Confused");
            Assert.AreEqual("B1", m.Moving[0].FromName);
            Assert.AreEqual("B2", m.Moving[0].ToName);
            Assert.AreEqual(5, m.Moving[0].Qty);
            Assert.AreEqual(3, m.Busy);
        }

        // ── The UXML ─────────────────────────────────────────────────────────

        [Test]
        public void TheCrewPanelUxml_HasTheTabsAndTheJobsList()
        {
            var uxml = UnityEditor.AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/GameHUD.uxml");
            Assert.IsNotNull(uxml);
            var root = uxml.Instantiate();
            foreach (var name in new[] { "crew-tabs", "crew-tab-hire", "crew-tab-crew", "crew-tab-jobs", "crew-tab-routes", "crew-jobs-list", "crew-routes-list" })
                Assert.IsNotNull(root.Q(name), name + " is in GameHUD.uxml");
            Assert.IsTrue(root.Q("crew-jobs-list").ClassListContains("hidden"), "the Jobs view starts hidden");
            Assert.IsTrue(root.Q("crew-routes-list").ClassListContains("hidden"), "the Routes view starts hidden");
            Assert.IsFalse(root.Q("crew-list").ClassListContains("hidden"));
        }

        [Test]
        public void HiringAndCrew_ShareTheRosterList_AndHiringIsFirst()
        {
            Assert.IsTrue(CrewPanelSubController.InRosterList(CrewPanelSubController.CrewView.Hiring));
            Assert.IsTrue(CrewPanelSubController.InRosterList(CrewPanelSubController.CrewView.Crew));
            Assert.IsFalse(CrewPanelSubController.InRosterList(CrewPanelSubController.CrewView.Jobs));
            Assert.IsFalse(CrewPanelSubController.InRosterList(CrewPanelSubController.CrewView.Routes));
            var root = UnityEditor.AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/GameHUD.uxml").Instantiate();
            var tabs = root.Q("crew-tabs");
            Assert.AreEqual("crew-tab-hire", tabs[0].name, "Hiring is the first tab");
            Assert.IsTrue(tabs[0].ClassListContains("crew-tab--on"));
            Assert.IsFalse(root.Q("crew-tab-crew").ClassListContains("crew-tab--on"));
        }
    }
}
