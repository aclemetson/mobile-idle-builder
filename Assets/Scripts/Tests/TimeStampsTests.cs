using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Stored times are read the same way on every phone (#971). ar-SA and th-TH use other calendars by default.
    /// </summary>
    [TestFixture("ar-SA")]
    [TestFixture("th-TH")]
    [TestFixture("en-US")]
    public class TimeStampsTests
    {
        readonly string _culture;
        CultureInfo _previous;

        public TimeStampsTests(string culture) => _culture = culture;

        [SetUp]
        public void SetUp()
        {
            _previous = Thread.CurrentThread.CurrentCulture;
            Thread.CurrentThread.CurrentCulture = new CultureInfo(_culture);
        }

        [TearDown]
        public void TearDown() => Thread.CurrentThread.CurrentCulture = _previous;

        [Test]
        public void ReadsBackWhatTheGameWrites()
        {
            var t = new DateTime(2026, 12, 18, 23, 59, 58, 123, DateTimeKind.Utc);
            Assert.IsTrue(TimeStamps.TryParseUtc(t.ToString("o"), out var back));
            Assert.AreEqual(t, back);
            Assert.AreEqual(DateTimeKind.Utc, back.Kind);
        }

        [Test]
        public void OffsetsAreConverted_AndAMissingZoneIsUtc()
        {
            var noon = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);
            Assert.IsTrue(TimeStamps.TryParseUtc("2026-12-18T14:00:00.0000000+02:00", out var offset));
            Assert.AreEqual(noon, offset);
            Assert.IsTrue(TimeStamps.TryParseUtc("2026-12-18T12:00:00", out var bare));
            Assert.AreEqual(noon, bare);
            Assert.AreEqual(DateTimeKind.Utc, bare.Kind);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("not a time")]
        public void Garbage_IsFalse(string stamp) => Assert.IsFalse(TimeStamps.TryParseUtc(stamp, out _));

        [Test]
        public void OfflinePay_CountsTheRealTimeAway()
        {
            var cfg = ScriptableObject.CreateInstance<GameConfigSO>();
            try
            {
                cfg.idleBaseMaxSeconds = 7200f;
                cfg.idleAbsoluteMaxSeconds = 43200f;
                cfg.idleBaseCollectionRate = 0.5f;
                var save = new SaveData
                {
                    lastSaved = DateTime.UtcNow.AddSeconds(-100).ToString("o"),
                    idleSnapshot = new IdleCollectionSnapshot
                    {
                        chains = new List<IdleChainEntry>
                            { new IdleChainEntry { itemId = 7, itemsPerSecond = 2f, endsAtEntropySink = true, baseSellValue = 3f } }
                    }
                };
                var result = OfflineCollectionService.CalculateAndApply(save, cfg, null);
                Assert.IsNotNull(result);
                Assert.AreEqual(100f, result.ElapsedSeconds, 2f);
                Assert.AreEqual(300L, result.EntropyEarned, 9L);
            }
            finally { UnityEngine.Object.DestroyImmediate(cfg); }
        }

        [Test]
        public void SpeedBoost_IsActive_AndExtends()
        {
            string hour = DateTime.UtcNow.AddHours(1).ToString("o");
            Assert.IsTrue(PremiumShopCalculator.IsBoostActive(hour));
            Assert.IsFalse(PremiumShopCalculator.IsBoostActive(DateTime.UtcNow.AddHours(-1).ToString("o")));
            Assert.IsTrue(TimeStamps.TryParseUtc(PremiumShopCalculator.CalcSpeedBoostExpiry(hour, TimeSpan.FromHours(1)), out var end));
            Assert.AreEqual(2d, (end - DateTime.UtcNow).TotalHours, 0.01);
        }

        [Test]
        public void NoGameCode_ParsesATimeWithTheDeviceCulture()
        {
            var deviceCulture = new Regex(@"Parse(Exact)?\([^;]*?,\s*null\s*,\s*(System\.Globalization\.)?DateTimeStyles");
            var bad = Directory.GetFiles(Path.Combine(Application.dataPath, "Scripts"), "*.cs", SearchOption.AllDirectories)
                .Where(f => !Path.GetFileName(f).EndsWith("Tests.cs"))
                .Where(f => deviceCulture.IsMatch(File.ReadAllText(f)))
                .Select(Path.GetFileName).ToArray();
            CollectionAssert.IsEmpty(bad, "use TimeStamps.TryParseUtc");
        }
    }
}
