using System;
using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    /// <summary>Panels and building feeds that refresh only when what they show has changed (audit #958).</summary>
    public class PanelRefreshTests
    {
        [Test]
        public void SinkFeeds_LookAgain_OnABeltChange_OrAfterAWhile()
        {
            int seen = 3, idle = 0;
            Assert.IsTrue(SinkFeeds.CheckDue(4, ref seen, ref idle), "a belt changed");
            for (int i = 1; i < SinkFeeds.IdleChecks; i++)
                Assert.IsFalse(SinkFeeds.CheckDue(4, ref seen, ref idle), $"idle check {i}");
            Assert.IsTrue(SinkFeeds.CheckDue(4, ref seen, ref idle), "the fallback look");
            Assert.IsFalse(SinkFeeds.CheckDue(4, ref seen, ref idle));
            Assert.IsTrue(SinkFeeds.CheckDue(5, ref seen, ref idle), "changed again");
        }

        static CrewJobView.Model Jobs()
        {
            var m = new CrewJobView.Model { JobsWaiting = 1, Summary = "1 of 2 busy" };
            m.Waiting.Add(new CrewJobView.WaitingRow { Building = 7, Item = 3, BuildingName = "Roaster", ItemName = "Ore", Wanted = 4, OnTheWay = 1 });
            m.Moving.Add(new CrewJobView.MovingRow { Number = 1, Item = 3, Qty = 2, ItemName = "Ore", FromName = "Drill", ToName = "Roaster" });
            return m;
        }

        [Test]
        public void JobsKey_IsTheSame_ForTheSameJobs() => Assert.AreEqual(Jobs().Key(), Jobs().Key());

        [Test]
        public void JobsKey_Changes_WithEverythingACardShows()
        {
            string was = Jobs().Key();
            foreach (var change in new Action<CrewJobView.Model>[]
                     {
                         m => m.Summary = "2 of 2 busy", m => m.JobsWaiting = 2, m => m.WaitingMore = 1,
                         m => { m.HireMore = true; m.HireMoreText = "Hire more"; },
                         m => m.Waiting[0].Wanted = 5, m => m.Waiting[0].OnTheWay = 2, m => m.Waiting[0].Priority = m.Waiting[0].Priority + 1,
                         m => m.Waiting[0].TooFar = true, m => m.Waiting[0].IsOrder = true, m => m.Waiting[0].IsCoal = true,
                         m => m.Moving[0].Carrying = true, m => m.Moving[0].Confused = true, m => m.Moving[0].Qty = 3,
                         m => m.Moving[0].ToName = "Forge", m => m.Waiting.Clear(), m => m.Moving.Clear(),
                     })
            {
                var m = Jobs();
                change(m);
                Assert.AreNotEqual(was, m.Key());
            }
        }
    }
}
