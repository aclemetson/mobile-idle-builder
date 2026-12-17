using System.Linq;
using NUnit.Framework;
using UnityEditor;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// 2026-11-20: the Daily panel's rotating challenges were merged into the Daily achievements (four of the six
    /// were the same task as a Daily achievement, paying about 5x more). These guard the merged set on the real
    /// AchievementDatabase asset.
    /// </summary>
    [TestFixture]
    public class DailyMergeTests
    {
        AchievementSO[] _all;

        [OneTimeSetUp]
        public void Load()
        {
            var db = AssetDatabase.LoadAssetAtPath<AchievementDatabase>("Assets/Data/AchievementDatabase.asset");
            Assert.IsNotNull(db, "AchievementDatabase asset missing");
            _all = db.All.Where(a => a != null).ToArray();
        }

        AchievementSO[] Daily => _all.Where(a => a.category == AchievementCategory.Daily).ToArray();

        [Test]
        public void NoTwoAchievementsInACategory_AskForTheSameThing()
        {
            var dupes = _all.GroupBy(a => (a.category, a.triggerType, a.triggerTargetId ?? "", a.triggerQuantity))
                            .Where(g => g.Count() > 1)
                            .Select(g => string.Join(" = ", g.Select(a => a.id)))
                            .ToList();
            Assert.IsEmpty(dupes, "Duplicate achievements:\n" + string.Join("\n", dupes));
        }

        [Test]
        public void DailyTab_HasEveryTask_SizedForADay()
        {
            // The six old challenge tasks plus Daily's own, retuned 2026-12-17 so they take a day's play, not minutes.
            void Has(AchievementTrigger t, int qty) =>
                Assert.IsTrue(Daily.Any(a => a.triggerType == t && a.triggerQuantity == qty), $"no daily {t} x{qty}");
            Has(AchievementTrigger.Login, 1);
            Has(AchievementTrigger.CraftItem, 300);
            Has(AchievementTrigger.CraftItem, 1500);
            Has(AchievementTrigger.PlaceBuilding, 10);
            Has(AchievementTrigger.CompleteResearch, 10);
            Has(AchievementTrigger.SpendEntropy, 100_000);
            Has(AchievementTrigger.Prestige, 1);
            Assert.IsTrue(Daily.Any(a => a.id == "daily_complete"), "the Day Well Spent bonus");
        }

        [Test]
        public void DailyTab_PaysAboutWhatTheOldPanelPaid()
        {
            // The old panel paid 3 challenges x 15 crystals = 45 a day; the merged tab keeps that income.
            Assert.AreEqual(45, Daily.Sum(a => a.paidCurrencyReward));
        }

        [Test]
        public void JsonSource_MatchesTheAssets()
        {
            // The server pays from achievements.json and the app shows the assets; they drifted apart once (2026-12-17).
            var json = System.IO.File.ReadAllText("Assets/Data/achievements.json");
            var list = UnityEngine.JsonUtility.FromJson<JsonList>(json).achievements;
            CollectionAssert.AreEquivalent(list.Select(j => j.id), _all.Select(a => a.id), "run Import Achievements");
            foreach (var j in list)
            {
                var a = _all.First(x => x.id == j.id);
                Assert.AreEqual(j.paidCurrencyReward, a.paidCurrencyReward, $"{j.id} reward");
                Assert.AreEqual(j.triggerQuantity, a.triggerQuantity, $"{j.id} target");
                Assert.AreEqual(j.lastRunShare, a.lastRunShare, $"{j.id} share");
                Assert.AreEqual(j.optionalForBonus, a.optionalForBonus, $"{j.id} optional");
                Assert.AreEqual(j.description, a.description, $"{j.id} description");
            }
        }

        [System.Serializable] class JsonList { public JsonRow[] achievements; }
        [System.Serializable] class JsonRow
        {
            public string id, description;
            public int triggerQuantity, paidCurrencyReward;
            public float lastRunShare;
            public bool optionalForBonus;
        }

        // Daily counting before the first prestige (and the rest waiting) is covered by AchievementResetTests.
    }
}
