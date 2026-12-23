using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    public class SeasonRulesTests
    {
        static readonly DateTime Start = new(2026, 12, 21, 0, 0, 0, DateTimeKind.Utc);   // a Monday

        static SeasonDefinition Def() => new()
        {
            id = "s_test", name = "Test", startUtc = "2026-12-21", days = 14, tierPoints = 100,
            tiers = Enumerable.Range(1, 20).Select(t => new SeasonTier
            {
                tier = t,
                free = t == 2 ? new SeasonReward() : new SeasonReward { crystals = 10 * t },
            }).ToArray(),
            tasks = new[]
            {
                new SeasonTask { id = "w1_craft", trigger = "CraftItem", week = 1, text = "Make {0} items", stages = new long[] { 10, 50 }, points = new[] { 20, 40 } },
                new SeasonTask { id = "w2_place", trigger = "PlaceBuilding", week = 2, text = "Place {0}", stages = new long[] { 2 }, points = new[] { 30 } },
                new SeasonTask { id = "w1_login", trigger = "Login", week = 1, text = "Play on {0} days", stages = new long[] { 2 }, points = new[] { 50 } },
                new SeasonTask { id = "s_h", trigger = "CraftItem", target = "hydrogen", week = 0, text = "Make {0} Hydrogen", stages = new long[] { 5 }, points = new[] { 15 } },
            },
            daily = new[]
            {
                new SeasonTask { id = "a", trigger = "CraftItem",        stages = new long[] { 3 }, points = new[] { 25 } },
                new SeasonTask { id = "b", trigger = "PlaceBuilding",    stages = new long[] { 1 }, points = new[] { 25 } },
                new SeasonTask { id = "c", trigger = "CompleteResearch", stages = new long[] { 1 }, points = new[] { 25 } },
                new SeasonTask { id = "d", trigger = "Prestige",         stages = new long[] { 1 }, points = new[] { 25 } },
            },
            dailyCount = 3,
        };

        static SeasonSaveData Fresh(SeasonDefinition def, DateTime now)
        {
            var s = new SeasonSaveData();
            SeasonRules.Prepare(s, def, now);
            return s;
        }

        [Test]
        public void Dates_DayAndWeek_FromTheStart()
        {
            Assert.AreEqual(1, SeasonRules.Day(Start, Start.AddHours(5)));
            Assert.AreEqual(1, SeasonRules.Week(Start, Start.AddDays(6.9)));
            Assert.AreEqual(8, SeasonRules.Day(Start, Start.AddDays(7)));
            Assert.AreEqual(2, SeasonRules.Week(Start, Start.AddDays(7)));
            var def = Def();
            Assert.IsFalse(SeasonRules.IsLive(def, new SeasonSaveData(), Start.AddSeconds(-1)), "not before the start");
            Assert.IsTrue(SeasonRules.IsLive(def, new SeasonSaveData(), Start));
            Assert.IsFalse(SeasonRules.IsLive(def, new SeasonSaveData(), Start.AddDays(14)), "over at the end of day 14");
        }

        [Test]
        public void DevStart_WinsOverTheDefinitionsStart()
        {
            var def = Def();
            var state = new SeasonSaveData { devStartUtc = "2027-03-01" };
            Assert.IsTrue(SeasonRules.TryStart(def, state, out var start));
            Assert.AreEqual(new DateTime(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc), start);
            Assert.IsTrue(SeasonRules.IsLive(def, state, new DateTime(2027, 3, 5, 0, 0, 0, DateTimeKind.Utc)));
        }

        [Test]
        public void Count_PaysEachStageOnce_AndCarriesOverflow()
        {
            var def = Def();
            var now = Start.AddHours(1);
            var state = Fresh(def, now);
            var done = SeasonRules.Count(def, state, now, AchievementTrigger.CraftItem, "proton", 60, false);
            var chapter = done.Where(d => !d.daily && d.task.id == "w1_craft").ToList();
            Assert.AreEqual(2, chapter.Count, "60 crafts clear both stages (10 and 50) at once");
            Assert.AreEqual(60, chapter.Sum(d => d.points));
            done = SeasonRules.Count(def, state, now, AchievementTrigger.CraftItem, "proton", 100, false);
            Assert.IsFalse(done.Any(d => d.task.id == "w1_craft"), "a finished task pays nothing more");
        }

        [Test]
        public void Count_Target_OnlyMatchingIdCounts()
        {
            var def = Def();
            var now = Start.AddHours(1);
            var state = Fresh(def, now);
            SeasonRules.Count(def, state, now, AchievementTrigger.CraftItem, "proton", 10, false);
            Assert.AreEqual(0, SeasonRules.Get(state.progress, "s_h"));
            var done = SeasonRules.Count(def, state, now, AchievementTrigger.CraftItem, "hydrogen", 5, false);
            Assert.IsTrue(done.Any(d => d.task.id == "s_h"));
        }

        [Test]
        public void Count_WeekTwoTask_WaitsForWeekTwo_WeekOneStaysOpen()
        {
            var def = Def();
            var state = Fresh(def, Start);
            Assert.IsEmpty(SeasonRules.Count(def, state, Start.AddDays(1), AchievementTrigger.PlaceBuilding, "x", 5, false)
                .Where(d => d.task.id == "w2_place"), "week 2 is closed in week 1");
            var later = Start.AddDays(8);
            Assert.IsTrue(SeasonRules.Count(def, state, later, AchievementTrigger.PlaceBuilding, "x", 5, false).Any(d => d.task.id == "w2_place"));
            Assert.IsTrue(SeasonRules.Count(def, state, later, AchievementTrigger.CraftItem, "x", 10, false).Any(d => d.task.id == "w1_craft"),
                "week 1's chapter stays open in week 2");
        }

        [Test]
        public void Login_CountsDaysNotSessions()
        {
            var def = Def();
            var state = Fresh(def, Start);
            SeasonRules.Count(def, state, Start.AddHours(1), AchievementTrigger.Login, "", 1, false);
            SeasonRules.Count(def, state, Start.AddHours(9), AchievementTrigger.Login, "", 1, false);
            Assert.AreEqual(1, SeasonRules.Get(state.progress, "w1_login"), "two sessions on one day = one day");
            var done = SeasonRules.Count(def, state, Start.AddDays(1).AddHours(1), AchievementTrigger.Login, "", 1, false);
            Assert.IsTrue(done.Any(d => d.task.id == "w1_login"), "the second day clears the stage");
        }

        [Test]
        public void Dailies_SameEveryCall_ChangeByDay_AndResetAtMidnight()
        {
            var def = Def();
            var a = SeasonRules.DailyFor(def, Start).Select(t => t.id).ToArray();
            CollectionAssert.AreEqual(a, SeasonRules.DailyFor(def, Start.AddHours(23)).Select(t => t.id).ToArray());
            Assert.AreEqual(3, a.Length);
            CollectionAssert.AreNotEqual(a, SeasonRules.DailyFor(def, Start.AddDays(1)).Select(t => t.id).ToArray());

            var state = Fresh(def, Start);
            var today = SeasonRules.DailyFor(def, Start).First(t => t.trigger == "CraftItem" || t.trigger == "PlaceBuilding");
            var trig = (AchievementTrigger)Enum.Parse(typeof(AchievementTrigger), today.trigger);
            SeasonRules.Count(def, state, Start.AddHours(2), trig, "x", 1, false);
            Assert.AreEqual(1, SeasonRules.Get(state.progress, SeasonRules.DailyPrefix + today.id));
            SeasonRules.Prepare(state, def, Start.AddDays(1));
            Assert.AreEqual(0, SeasonRules.Get(state.progress, SeasonRules.DailyPrefix + today.id), "a new day starts the dailies over");
        }

        [Test]
        public void Track_TiersFromPoints_ClaimOnce_EmptyTierNotClaimable()
        {
            var def = Def();
            var state = Fresh(def, Start);
            state.points = 250;
            Assert.AreEqual(2, SeasonRules.TierReached(def, state.points));
            Assert.AreEqual(50, SeasonRules.PointsToNext(def, state.points));
            Assert.IsTrue(SeasonRules.CanClaim(def, state, 1));
            Assert.IsFalse(SeasonRules.CanClaim(def, state, 2), "tier 2 has no free reward");
            Assert.IsFalse(SeasonRules.CanClaim(def, state, 3), "not reached");
            Assert.AreEqual(1, SeasonRules.ClaimableCount(def, state));
            Assert.AreEqual(10, SeasonRules.Claim(def, state, 1).crystals);
            Assert.IsNull(SeasonRules.Claim(def, state, 1), "claimed once");
            state.points = 99999;
            Assert.AreEqual(20, SeasonRules.TierReached(def, state.points), "capped at the tier count");
            Assert.AreEqual(0, SeasonRules.PointsToNext(def, state.points));
        }

        [Test]
        public void Roll_ClosedPlayedDay_ReportsDailiesDone_Once()
        {
            var def = Def();
            var state = Fresh(def, Start.AddHours(1));
            var first = SeasonRules.DailyFor(def, Start)[0];
            state.stagesDone.Add(new SeasonCount { id = SeasonRules.DailyPrefix + first.id, count = 1 });
            if (first.stages.Length > 1) state.stagesDone[0].count = first.stages.Length;
            var same = SeasonRules.Roll(state, def, Start.AddHours(20));
            Assert.IsFalse(same.dayClosed, "the same day is still open");

            var r = SeasonRules.Roll(state, def, Start.AddDays(1).AddHours(2));
            Assert.IsTrue(r.dayClosed);
            Assert.AreEqual(1, r.closedDay);
            Assert.AreEqual(1, r.dailiesDone);
            Assert.AreEqual(3, r.dailiesTotal);
            Assert.IsFalse(SeasonRules.Roll(state, def, Start.AddDays(1).AddHours(3)).dayClosed, "reported once");
        }

        [Test]
        public void Roll_SeasonOver_ReportsEndedOnce_OnlyForPlayersWhoTookPart()
        {
            var def = Def();
            var idle = Fresh(def, Start);
            Assert.IsFalse(SeasonRules.Roll(idle, def, Start.AddDays(15)).ended, "no points, no claims: not a participant");

            var state = Fresh(def, Start);
            state.points = 430;
            state.claimed.Add(1);
            Assert.IsFalse(SeasonRules.Roll(state, def, Start.AddDays(13)).ended, "still running");
            var r = SeasonRules.Roll(state, def, Start.AddDays(14).AddHours(1));
            Assert.IsTrue(r.ended);
            Assert.AreEqual("s_test", r.endedId);
            Assert.AreEqual(4, r.endedTier);
            Assert.AreEqual(430, r.endedPoints);
            Assert.AreEqual(1, r.endedClaimed);
            Assert.IsFalse(SeasonRules.Roll(state, def, Start.AddDays(15)).ended, "sent once");
        }

        [Test]
        public void Roll_NewSeasonReplacesAnUnreportedOne_ReportsTheOldOne()
        {
            var def = Def();
            var state = new SeasonSaveData { id = "old", points = 250, dailyDay = "2026-12-01" };
            var r = SeasonRules.Roll(state, def, Start);
            Assert.IsTrue(r.ended);
            Assert.AreEqual("old", r.endedId);
            Assert.AreEqual(250, r.endedPoints);
            Assert.IsFalse(r.dayClosed, "the old season's day is not this season's");
            Assert.AreEqual("s_test", state.id);
            Assert.IsFalse(state.endReported);
        }

        [Test]
        public void CraftRate_FirstSampleSets_ThenMovesTowardNewSamples()
        {
            Assert.AreEqual(2.0, SeasonRules.UpdateCraftRate(0d, 120, 60d), 1e-9, "first sample: 120 items in 60 s");
            double r = SeasonRules.UpdateCraftRate(2.0, 600, 60d);   // 10/s for a minute
            Assert.Greater(r, 2.0);
            Assert.Less(r, 3.0, "one minute barely moves a half-hour average");
            Assert.AreEqual(2.0, SeasonRules.UpdateCraftRate(2.0, 50, 0d), 1e-9, "no time, no sample");
            double settled = 2.0;
            for (int i = 0; i < 300; i++) settled = SeasonRules.UpdateCraftRate(settled, 600, 60d);
            Assert.AreEqual(10.0, settled, 0.01, "five hours at 10/s settles on 10/s");
        }

        [Test]
        public void IdleCrafts_RateTimesCappedTimeTimesCollectionRate()
        {
            Assert.AreEqual(7200, SeasonRules.IdleCrafts(2.0, 18000, 0.2), "2/s x 5 h x 20%");
            Assert.AreEqual(0, SeasonRules.IdleCrafts(0d, 18000, 0.2), "no rate measured yet");
            Assert.AreEqual(0, SeasonRules.IdleCrafts(2.0, 0, 0.2));
            Assert.AreEqual(1, SeasonRules.IdleCrafts(0.5, 3, 1.0), "whole items only");
        }

        [Test]
        public void IdleCrafts_CountTowardAnyItemTasks_NotTargetedOnes()
        {
            var def = Def();
            var state = Fresh(def, Start);
            SeasonRules.Count(def, state, Start.AddHours(1), AchievementTrigger.CraftItem, "", SeasonRules.IdleCrafts(2.0, 1800, 0.2), false);
            Assert.AreEqual(720, SeasonRules.Get(state.progress, "w1_craft"));
            Assert.AreEqual(0, SeasonRules.Get(state.progress, "s_h"), "a task for one item doesn't take idle items");
        }

        [Test]
        public void SiteRates_PerSite_AddUpOverTheRunningSites()
        {
            var rates = new System.Collections.Generic.List<SeasonRate>();
            SeasonRules.SetRate(rates, 0, 2.0);
            SeasonRules.SetRate(rates, 3, 4.0);
            SeasonRules.SetRate(rates, 0, 2.5);
            Assert.AreEqual(2, rates.Count, "one entry a site");
            Assert.AreEqual(2.5, SeasonRules.RateOf(rates, 0), 1e-9);
            Assert.AreEqual(0d, SeasonRules.RateOf(rates, 7), 1e-9, "not measured yet");
            Assert.AreEqual(6.5, SeasonRules.TotalRate(rates, new[] { 0, 3, 7 }), 1e-9);
        }

        [Test]
        public void RunningSites_EverySnapshotWithAFactory_PlusTheActiveSite()
        {
            var save = new SaveData();
            save.currentRun.activeSiteIndex = 2;
            save.siteSnapshots.Add(new IdleCollectionSnapshot { chains = { new IdleChainEntry() } });
            save.siteSnapshots.Add(new IdleCollectionSnapshot());                                   // no factory
            save.siteSnapshots.Add(null);
            save.siteSnapshots.Add(new IdleCollectionSnapshot { chains = { new IdleChainEntry() } });
            CollectionAssert.AreEquivalent(new[] { 0, 3, 2 }, SeasonService.RunningSites(save));
        }

        [Test]
        public void Prepare_NewSeasonId_StartsOver_KeepsDevStart()
        {
            var def = Def();
            var state = new SeasonSaveData { id = "old", points = 500, devStartUtc = "2026-12-21" };
            state.claimed.Add(3);
            SeasonRules.Prepare(state, def, Start);
            Assert.AreEqual("s_test", state.id);
            Assert.AreEqual(0, state.points);
            Assert.IsEmpty(state.claimed);
            Assert.AreEqual("2026-12-21", state.devStartUtc);
        }

        [Test]
        public void Count_OutsideTheSeason_DoesNothing()
        {
            var def = Def();
            var state = new SeasonSaveData();
            Assert.IsEmpty(SeasonRules.Count(def, state, Start.AddDays(-1), AchievementTrigger.CraftItem, "x", 100, false));
            Assert.AreEqual(0, state.points);
        }

        [Test]
        public void Validate_CatchesBrokenDefinitions()
        {
            Assert.IsEmpty(SeasonRules.Validate(Def()));
            var bad = Def();
            bad.tasks[0].trigger = "Dance";
            bad.tasks[1].stages = new long[] { 5, 3 };
            bad.tasks[1].points = new[] { 10, 10 };
            bad.startUtc = "soon";
            var errors = SeasonRules.Validate(bad);
            Assert.IsTrue(errors.Any(e => e.Contains("unknown trigger")));
            Assert.IsTrue(errors.Any(e => e.Contains("stages must rise")));
            Assert.IsTrue(errors.Any(e => e.Contains("startUtc")));
        }

        [Test]
        public void Season0_InTheBuild_IsValid_AndOffersMoreThanTheTrackNeeds()
        {
            var asset = Resources.Load<TextAsset>("Seasons/" + SeasonService.DefaultSeasonId);
            Assert.IsNotNull(asset, "Resources/Seasons/season_0.json");
            var def = SeasonService.Parse(asset.text, "test", out _);
            Assert.IsNotNull(def, "season_0 must pass SeasonRules.Validate");
            Assert.AreEqual(20, SeasonRules.TierCount(def));
            Assert.AreEqual(14, def.days);
            int needed = def.tierPoints * SeasonRules.TierCount(def);
            int onOffer = SeasonRules.PointsOnOffer(def);
            Assert.Greater(onOffer, needed, "an engaged player finishes with days to spare");
            Assert.Less(needed, onOffer * 0.85, "the track needs at most about 85% of the points on offer");
            Assert.IsTrue(SeasonRules.TryParseDay(def.startUtc, out var start) && start.DayOfWeek == DayOfWeek.Monday,
                "seasons start on a Monday, with the weekly achievements");
        }

        [Test]
        public void SaveData_OldSaveWithoutSeason_LoadsEmpty()
        {
            var save = JsonUtility.FromJson<SaveData>("{\"playerId\":\"p\"}");
            Assert.IsNotNull(save.season);
            Assert.AreEqual(0, save.season.points);
            Assert.AreEqual("", save.season.id);
            var round = JsonUtility.FromJson<SaveData>(JsonUtility.ToJson(new SaveData { season = new SeasonSaveData { id = "s", points = 120 } }));
            Assert.AreEqual(120, round.season.points);
        }
    }
}
