using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>Changing the phone's clock must not pay; time zones, daylight saving and wrong clocks must not cost.</summary>
    public class ClockGuardTests
    {
        GameConfigSO _cfg;
        TimeSpan _skew;

        [SetUp]
        public void Setup()
        {
            _skew = ServerClock.LastSkew;
            ServerClock.Invalidate();
            ServerClock.LastSkew = TimeSpan.Zero;
            _cfg = ScriptableObject.CreateInstance<GameConfigSO>();
            _cfg.idleBaseMaxSeconds     = 7200f;
            _cfg.idleAbsoluteMaxSeconds = 43200f;
            _cfg.idleBaseCollectionRate = 0.5f;
        }

        [TearDown]
        public void Teardown()
        {
            ServerClock.LastSkew = _skew;
            UnityEngine.Object.DestroyImmediate(_cfg);
        }

        // Moves the phone's clock relative to real time while the game has no server answer.
        static void PhoneMoves(double hours) => ServerClock.LastSkew -= TimeSpan.FromHours(hours);

        static SaveData Save(double leftHoursAgo) => new SaveData
        {
            lastSaved    = GameClock.UtcNow.AddHours(-leftHoursAgo).ToString("o"),
            idleSnapshot = new IdleCollectionSnapshot
            {
                chains = new List<IdleChainEntry>
                    { new IdleChainEntry { itemId = 7, itemsPerSecond = 2f, endsAtEntropySink = true, baseSellValue = 3f } }
            }
        };

        float Paid(SaveData save) => OfflineCollectionService.CalculateAndApply(save, _cfg, null)?.CappedSeconds ?? 0f;

        static void Leave(SaveData save) => save.lastSaved = GameClock.UtcNow.ToString("o");

        [Test]
        public void GameTime_TakesOutTheMeasuredClockError()
        {
            ServerClock.LastSkew = TimeSpan.FromHours(8);   // the phone is 8 h ahead of the server
            Assert.AreEqual(-8d, (GameClock.RealUtcNow - DateTime.UtcNow).TotalHours, 0.01);
            ServerClock.LastSkew = TimeSpan.FromHours(-3);
            Assert.AreEqual(3d, (GameClock.RealUtcNow - DateTime.UtcNow).TotalHours, 0.01);
            Assert.AreEqual(DateTimeKind.Utc, GameClock.UtcNow.Kind);
        }

        [Test]
        public void Online_ClockMovedForward_PaysNothing()
        {
            var save = Save(0);
            PhoneMoves(8);
            ServerClock.LastSkew = TimeSpan.Zero;   // the resume check measured the jump and took it out again
            Assert.AreEqual(0f, Paid(save));
        }

        [Test]
        public void Offline_ClockMovedForwardAndBack_IsPaidOnlyOnce()
        {
            var save = Save(0);
            PhoneMoves(1);
            Assert.AreEqual(3600f, Paid(save), 5f, "with no connection the phone's clock is all there is");

            PhoneMoves(-1);
            Leave(save);
            PhoneMoves(1);   // the hour that really passes now was paid already
            Assert.AreEqual(0f, Paid(save), 5f);

            Leave(save);
            PhoneMoves(1);
            Assert.AreEqual(3600f, Paid(save), 5f, "and then it is settled");
        }

        [Test]
        public void ClockYearsAhead_OwesADayAtMost()
        {
            var save = Save(0);
            PhoneMoves(24 * 900);
            Assert.Greater(Paid(save), 0f);
            PhoneMoves(-24 * 900);
            Leave(save);
            PhoneMoves(1);
            Assert.AreEqual(0f, Paid(save));
            Leave(save);
            PhoneMoves(25);
            Assert.Greater(Paid(save), 0f, "honest players with a broken clock are paid again within a day");
        }

        [Test]
        public void HonestAbsences_ArePaidInFull_EachTime()
        {
            var save = Save(10);
            Assert.AreEqual(7200f, Paid(save), 5f, "capped");
            for (int i = 0; i < 3; i++)
            {
                Leave(save);
                PhoneMoves(0.5);   // half an hour passes
                Assert.AreEqual(1800f, Paid(save), 5f);
            }
        }

        [TestCase("+02:00")]   // summer time
        [TestCase("+01:00")]   // winter time, same place
        [TestCase("-08:00")]   // after a flight
        public void SameMomentInAnyTimeZone_PaysTheSame(string zone)
        {
            var save = Save(1);
            TimeStamps.TryParseUtc(save.lastSaved, out var left);
            var offset = TimeSpan.Parse(zone.TrimStart('+'));
            save.lastSaved = new DateTimeOffset(left).ToOffset(offset).ToString("o");
            Assert.AreEqual(3600f, Paid(save), 5f);
        }

        [Test]
        public void SaveStamps_AreUtc()
        {
            Assert.That(GameClock.RealUtcNow.ToString("o"), Does.EndWith("Z"));
        }

        [Test]
        public void ClampTimers_PullsBackStampsFromAClockThatRanAhead()
        {
            var now = DateTime.UtcNow;
            string far = now.AddDays(30).ToString("o");
            var save = new SaveData
            {
                speedBoostExpiryUtc = far, adsIdleBoostExpiryUtc = far, cyclotronBoostExpiryUtc = far,
                cyclotronLastRunUtc = far, adWatchResetUtc = far,
            };
            save.currentRun.craftQueue = new CraftQueueSaveData { activeCompleteUtc = far };
            save.currentRun.craftQueue.entries.Add(new CraftQueueEntry { recipeId = "x", count = 2, unitSeconds = 10f });

            ClockGuard.ClampTimers(save, now);

            Assert.AreEqual(24d, HoursLeft(save.speedBoostExpiryUtc, now), 0.01);
            Assert.AreEqual(4d, HoursLeft(save.adsIdleBoostExpiryUtc, now), 0.01);
            Assert.AreEqual(CyclotronProgress.BoostMinutes(save) / 60d, HoursLeft(save.cyclotronBoostExpiryUtc, now), 0.01);
            Assert.AreEqual(0d, HoursLeft(save.cyclotronLastRunUtc, now), 0.01);
            Assert.LessOrEqual(HoursLeft(save.adWatchResetUtc, now), 24d);
            Assert.AreEqual(10d / 3600d, HoursLeft(save.currentRun.craftQueue.activeCompleteUtc, now), 0.001);
        }

        [Test]
        public void ClampTimers_LeavesNormalTimersAlone()
        {
            var now = DateTime.UtcNow;
            string speed = now.AddHours(23).ToString("o"), ran = now.AddMinutes(-10).ToString("o");
            var save = new SaveData { speedBoostExpiryUtc = speed, cyclotronLastRunUtc = ran };
            ClockGuard.ClampTimers(save, now);
            Assert.AreEqual(speed, save.speedBoostExpiryUtc);
            Assert.AreEqual(ran, save.cyclotronLastRunUtc);
            Assert.IsTrue(string.IsNullOrEmpty(save.adsIdleBoostExpiryUtc));
        }

        [Test]
        public void LongestBoosts_CoverEveryBoostTheGameSells()
        {
            foreach (var t in PremiumShopCalculator.SpeedUpTiers)
                Assert.LessOrEqual(t.Duration, ClockGuard.LongestSpeedBoost, t.Name);
            foreach (var d in AdRewardCalculator.Placements)
                if (d.Kind == AdRewardKind.IdleRateBoost)
                    Assert.LessOrEqual(TimeSpan.FromHours(d.DurationHours), ClockGuard.LongestIdleBoost, d.Name);
        }

        static double HoursLeft(string iso, DateTime now)
        {
            Assert.IsTrue(TimeStamps.TryParseUtc(iso, out var t), iso);
            return (t - now).TotalHours;
        }
    }
}
