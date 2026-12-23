using System;
using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    /// <summary>The rules the season server enforces (#642 phase 2), shared with CloudCode/PveModule.</summary>
    public class SeasonServerRulesTests
    {
        static readonly DateTime Start = new DateTime(2027, 1, 4, 0, 0, 0, DateTimeKind.Utc);   // a Monday

        static SeasonDefinition Def() => new SeasonDefinition
        {
            id = "s_test", startUtc = "2027-01-04", days = 14, tierPoints = 100, dailyCount = 2,
            tiers = new[]
            {
                new SeasonTier { tier = 1, free = new SeasonReward { crystals = 25 } },
                new SeasonTier { tier = 2, free = new SeasonReward() },   // nothing on the free row
                new SeasonTier { tier = 3, free = new SeasonReward { entropyMinutes = 30 } },
            },
            tasks = new[]
            {
                new SeasonTask { id = "w1_deliver", trigger = "DeliverItem", week = 1, stages = new long[] { 10, 50, 100 }, points = new[] { 40, 60, 80 } },
                new SeasonTask { id = "w2_deliver", trigger = "DeliverItem", week = 2, stages = new long[] { 10 }, points = new[] { 50 } },
                new SeasonTask { id = "w1_login", trigger = "Login", week = 1, stages = new long[] { 2, 4 }, points = new[] { 30, 30 } },
            },
            daily = new[]
            {
                new SeasonTask { id = "a", trigger = "DeliverItem", stages = new long[] { 5 }, points = new[] { 25 } },
                new SeasonTask { id = "b", trigger = "PlaceBuilding", stages = new long[] { 5 }, points = new[] { 25 } },
                new SeasonTask { id = "c", trigger = "Prestige", stages = new long[] { 1 }, points = new[] { 25 } },
            },
        };

        static SeasonStageReport R(string task, int stage, string day = "") => new SeasonStageReport { task = task, stage = stage, day = day };

        [Test]
        public void Report_PaysEachStageOnce_SkippedStagesToo()
        {
            var def = Def();
            var s = new SeasonServerState { id = def.id };
            var now = Start.AddHours(5);
            Assert.AreEqual(100, SeasonServerRules.Report(def, s, now, R("w1_deliver", 2), out var e1), "stages 1 and 2");
            Assert.IsNull(e1);
            Assert.AreEqual(0, SeasonServerRules.Report(def, s, now, R("w1_deliver", 2), out var e2), "a repeat pays nothing");
            Assert.IsNull(e2, "a repeat is not an error");
            Assert.AreEqual(80, SeasonServerRules.Report(def, s, now, R("w1_deliver", 3), out _));
            Assert.AreEqual(180, s.points);
        }

        [Test]
        public void Report_RefusesUnknownTasks_BadStages_ClosedChapters_AndOutsideTheSeason()
        {
            var def = Def();
            var s = new SeasonServerState { id = def.id };
            SeasonServerRules.Report(def, s, Start.AddDays(1), R("nope", 1), out var e);
            Assert.AreEqual(SeasonErrors.UnknownTask, e);
            SeasonServerRules.Report(def, s, Start.AddDays(1), R("w1_deliver", 4), out e);
            Assert.AreEqual(SeasonErrors.BadStage, e);
            SeasonServerRules.Report(def, s, Start.AddDays(6), R("w2_deliver", 1), out e);
            Assert.AreEqual(SeasonErrors.NotOpen, e, "week 2 opens on day 8");
            Assert.AreEqual(50, SeasonServerRules.Report(def, s, Start.AddDays(7), R("w2_deliver", 1), out _));
            SeasonServerRules.Report(def, s, Start.AddHours(-1), R("w1_deliver", 1), out e);
            Assert.AreEqual(SeasonErrors.NotStarted, e);
            Assert.AreEqual(40, SeasonServerRules.Report(def, s, Start.AddDays(14).AddHours(10), R("w1_deliver", 1), out _),
                "a late sync lands within a day of the end");
            SeasonServerRules.Report(def, s, Start.AddDays(15).AddHours(1), R("w1_deliver", 2), out e);
            Assert.AreEqual(SeasonErrors.Ended, e);
            Assert.AreEqual(90, s.points);
        }

        [Test]
        public void Report_Dailies_TodayOrYesterday_OnlyThatDaysPicks()
        {
            var def = Def();
            var s = new SeasonServerState { id = def.id };
            var now = Start.AddDays(2).AddHours(3);
            string today = SeasonServerRules.DayKey(now), yesterday = SeasonServerRules.DayKey(now.AddDays(-1));
            var picks = SeasonServerRules.DailyFor(def, now);
            string notPicked = "abc".Replace(picks[0].id, "").Replace(picks[1].id, "");

            Assert.AreEqual(25, SeasonServerRules.Report(def, s, now, R(picks[0].id, 1, today), out _));
            Assert.AreEqual(25, SeasonServerRules.Report(def, s, now, R(SeasonServerRules.DailyFor(def, now.AddDays(-1))[0].id, 1, yesterday), out _));
            SeasonServerRules.Report(def, s, now, R(notPicked, 1, today), out var e);
            Assert.AreEqual(SeasonErrors.UnknownTask, e, "not one of today's dailies");
            SeasonServerRules.Report(def, s, now, R(picks[0].id, 1, SeasonServerRules.DayKey(now.AddDays(1))), out e);
            Assert.AreEqual(SeasonErrors.BadDay, e, "never a future day");
            SeasonServerRules.Report(def, s, now, R(picks[0].id, 1, SeasonServerRules.DayKey(now.AddDays(-2))), out e);
            Assert.AreEqual(SeasonErrors.BadDay, e, "too late");
            Assert.AreEqual(0, SeasonServerRules.Report(def, s, now, R(picks[0].id, 1, today), out _), "each day's daily pays once");
        }

        [Test]
        public void Report_PlayOnNDays_NotBeforeDayN()
        {
            var def = Def();
            var s = new SeasonServerState { id = def.id };
            Assert.AreEqual(0, SeasonServerRules.Report(def, s, Start.AddHours(5), R("w1_login", 1), out var e));
            Assert.AreEqual(SeasonErrors.TooSoon, e, "2 days on day 1");
            Assert.AreEqual(30, SeasonServerRules.Report(def, s, Start.AddDays(1).AddHours(1), R("w1_login", 1), out _));
        }

        [Test]
        public void Claim_ReachedTiersWithAFreeReward_Once_Until28DaysAfterTheEnd()
        {
            var def = Def();
            var s = new SeasonServerState { id = def.id, points = 250 };
            var now = Start.AddDays(3);
            Assert.AreEqual(25, SeasonServerRules.Claim(def, s, now, 1, out _).crystals);
            Assert.IsNull(SeasonServerRules.Claim(def, s, now, 1, out var e));
            Assert.AreEqual(SeasonErrors.Claimed, e);
            Assert.IsNull(SeasonServerRules.Claim(def, s, now, 2, out e));
            Assert.AreEqual(SeasonErrors.BadTier, e, "nothing to pay on tier 2");
            Assert.IsNull(SeasonServerRules.Claim(def, s, now, 3, out e));
            Assert.AreEqual(SeasonErrors.NotReached, e);
            s.points = 300;
            Assert.IsNull(SeasonServerRules.Claim(def, s, Start.AddDays(14 + 28), 3, out e));
            Assert.AreEqual(SeasonErrors.Ended, e, "28 days after the end");
            Assert.IsNotNull(SeasonServerRules.Claim(def, s, Start.AddDays(14 + 27), 3, out _), "still open 27 days after the end");
            SeasonServerRules.Unclaim(s, 3);
            Assert.IsFalse(s.claimed.Contains(3));
        }

        [Test]
        public void ClientAndServer_PickTheSameDailies()
        {
            var def = Def();
            for (int d = 0; d < 14; d++)
            {
                var day = Start.AddDays(d);
                CollectionAssert.AreEqual(SeasonServerRules.DailyFor(def, day), SeasonRules.DailyFor(def, day));
            }
        }

        [Test]
        public void Bands_UseTheHighestEntryAtOrBelow_ElseTheTasksOwn()
        {
            var task = new SeasonTask
            {
                id = "t", stages = new long[] { 10, 20 }, points = new[] { 5, 5 },
                bands = new[]
                {
                    new SeasonBand { band = 1, stages = new long[] { 100, 200 } },
                    new SeasonBand { band = 3, stages = new long[] { 1000, 2000 } },
                    new SeasonBand { band = 2, stages = new long[] { 1 } },   // wrong stage count: ignored
                },
            };
            CollectionAssert.AreEqual(new long[] { 10, 20 }, SeasonServerRules.StagesFor(task, -1));
            CollectionAssert.AreEqual(new long[] { 10, 20 }, SeasonServerRules.StagesFor(task, 0));
            CollectionAssert.AreEqual(new long[] { 100, 200 }, SeasonServerRules.StagesFor(task, 1));
            CollectionAssert.AreEqual(new long[] { 100, 200 }, SeasonServerRules.StagesFor(task, 2));
            CollectionAssert.AreEqual(new long[] { 1000, 2000 }, SeasonServerRules.StagesFor(task, 4));
        }

        [Test]
        public void Band_IsFixedByTheFirstCallThatSendsOne()
        {
            var s = new SeasonServerState();
            Assert.IsFalse(SeasonServerRules.FixBand(s, -1));
            Assert.IsTrue(SeasonServerRules.FixBand(s, 9));
            Assert.AreEqual(SeasonServerRules.BandCount - 1, s.band, "clamped");
            Assert.IsFalse(SeasonServerRules.FixBand(s, 0), "staying low later changes nothing");
            Assert.AreEqual(4, s.band);
        }

        [Test]
        public void ClientCounting_UsesTheBandsTargets()
        {
            var def = Def();
            def.tasks[0].bands = new[] { new SeasonBand { band = 2, stages = new long[] { 1000, 5000, 10000 } } };
            var low = new SeasonSaveData { id = def.id, band = 0 };
            var high = new SeasonSaveData { id = def.id, band = 2 };
            var now = Start.AddHours(2);
            SeasonRules.Count(def, low, now, AchievementTrigger.DeliverItem, "", 60, false);
            SeasonRules.Count(def, high, now, AchievementTrigger.DeliverItem, "", 60, false);
            Assert.AreEqual(2, SeasonRules.Get(low.stagesDone, "w1_deliver"), "band 0: 10 and 50 reached");
            Assert.AreEqual(0, SeasonRules.Get(high.stagesDone, "w1_deliver"), "band 2 needs 1,000");
            Assert.IsEmpty(SeasonRules.Validate(def));
            def.tasks[0].bands = new[] { new SeasonBand { band = 2, stages = new long[] { 5, 3, 1 } } };
            Assert.IsNotEmpty(SeasonRules.Validate(def), "band stages must rise");
        }

        [Test]
        public void Reminders_Start_LastDay_AndAWaitingReward()
        {
            var def = Def();
            var st = new SeasonSaveData { id = def.id };
            SeasonRules.Reminders(def, st, Start.AddHours(-6), 0, out var start, out var last, out var reward);
            Assert.AreEqual(TimeSpan.FromHours(6), start);
            Assert.AreEqual(TimeSpan.FromDays(13).Add(TimeSpan.FromHours(6)), last);
            Assert.IsNull(reward, "nothing claimable");
            SeasonRules.Reminders(def, st, Start.AddDays(13).AddHours(1), 2, out start, out last, out reward);
            Assert.IsNull(start);
            Assert.IsNull(last, "the last day has begun");
            Assert.AreEqual(SeasonRules.RewardReminder, reward);
        }

        [Test]
        public void ResultsCard_DueOnceAfterTheEnd_WhenThePlayerTookPart()
        {
            var def = Def();
            var st = new SeasonSaveData { id = def.id, points = 120 };
            Assert.IsFalse(SeasonRules.ResultsDue(def, st, Start.AddDays(13)), "still running");
            Assert.IsTrue(SeasonRules.ResultsDue(def, st, Start.AddDays(15)));
            Assert.IsFalse(SeasonRules.ResultsDue(def, new SeasonSaveData { id = def.id }, Start.AddDays(15)), "no points: no card");
            st.resultsShown = true;
            Assert.IsFalse(SeasonRules.ResultsDue(def, st, Start.AddDays(15)));
            Assert.IsTrue(SeasonRules.ClaimOpen(def, st, Start.AddDays(14 + 27)));
            Assert.IsFalse(SeasonRules.ClaimOpen(def, st, Start.AddDays(14 + 28)));
        }

        [Test]
        public void SeasonReminders_GoToTheSeasonChannel()
        {
            var inputs = new NotificationInputs { NowUtc = Start.AddHours(12), SeasonRewardIn = TimeSpan.FromHours(4) };
            var plan = NotificationPlanner.Plan(inputs);
            Assert.AreEqual(1, plan.Count);
            Assert.AreEqual(NotificationKind.SeasonReward, plan[0].Kind);
            Assert.AreEqual(NotificationChannel.Season, plan[0].Channel);
        }
    }

}
