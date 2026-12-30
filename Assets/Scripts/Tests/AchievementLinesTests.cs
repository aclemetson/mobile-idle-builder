using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Milestone lines (g20, 2026-12-22): one stage of each line is listed at a time, and the data keeps every line
    /// a clean ladder (scripts/milestone_lines.py writes it).
    /// </summary>
    public class AchievementLinesTests
    {
        readonly List<Object> _made = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _made) Object.DestroyImmediate(o);
            _made.Clear();
        }

        AchievementSO Make(string id, string line = "", int stage = 0)
        {
            var a = ScriptableObject.CreateInstance<AchievementSO>();
            a.id = id; a.line = line; a.stage = stage;
            _made.Add(a);
            return a;
        }

        static List<string> Ids(IEnumerable<AchievementSO> list) => list.Select(a => a.id).ToList();

        [Test]
        public void ShowsTheFirstUnclaimedStage_InTheLinesPlace()
        {
            var all = new[] { Make("single_a"), Make("atp_2", "atp", 2), Make("atp_1", "atp", 1), Make("single_b"), Make("atp_3", "atp", 3) };
            var done = new HashSet<string>();
            var claimable = new HashSet<string>();

            Assert.AreEqual(new[] { "single_a", "atp_1", "single_b" }, Ids(AchievementLines.Visible(all, done.Contains, claimable.Contains)));

            done.Add("atp_1"); claimable.Add("atp_1");     // finished, not claimed: still shown so it can be claimed
            done.Add("atp_2"); claimable.Add("atp_2");
            Assert.AreEqual("atp_1", AchievementLines.Visible(all, done.Contains, claimable.Contains)[1].id);

            claimable.Remove("atp_1");                     // claimed: the next stage shows
            Assert.AreEqual("atp_2", AchievementLines.Visible(all, done.Contains, claimable.Contains)[1].id);

            claimable.Remove("atp_2");
            Assert.AreEqual("atp_3", AchievementLines.Visible(all, done.Contains, claimable.Contains)[1].id);

            done.Add("atp_3");                             // all claimed: the last stage stays, as done
            Assert.AreEqual("atp_3", AchievementLines.Visible(all, done.Contains, claimable.Contains)[1].id);
            Assert.AreEqual(3, AchievementLines.StageCounts(all)["atp"]);
        }

        [Test]
        public void EveryLine_IsALadder_InTheData()
        {
            var db = AssetDatabase.LoadAssetAtPath<AchievementDatabase>("Assets/Data/AchievementDatabase.asset");
            Assert.IsNotNull(db);
            var lines = db.All.Where(a => a != null && !string.IsNullOrEmpty(a.line)).GroupBy(a => a.line).ToList();
            Assert.GreaterOrEqual(lines.Count, 10, "milestone lines are in the database (Import Achievements)");
            // Owner 2026-12-22: every Progression achievement is a stage of a line (scripts/milestone_lines.py STAGED).
            var single = db.All.Where(a => a != null && a.category == AchievementCategory.Progression && string.IsNullOrEmpty(a.line))
                               .Select(a => a.id).ToList();
            Assert.IsEmpty(single, "Progression achievements outside a line: " + string.Join(", ", single));
            foreach (var line in lines)
            {
                var stages = line.OrderBy(a => a.stage).ToList();
                CollectionAssert.AreEqual(Enumerable.Range(1, stages.Count).ToList(), stages.Select(a => a.stage).ToList(), line.Key + ": stages 1..n");
                foreach (var s in stages)
                {
                    Assert.AreEqual(AchievementCategory.Progression, s.category, s.id);
                    Assert.AreEqual(stages[0].triggerType, s.triggerType, s.id);
                    // ReachTier names a tier per stage; every other line counts one thing (an item, or "" for any).
                    if (s.triggerType != AchievementTrigger.ReachTier)
                        Assert.AreEqual(stages[0].triggerTargetId, s.triggerTargetId, s.id + ": one thing per line");
                    Assert.IsFalse(s.isHidden, s.id + ": a line's next stage is always shown");
                }
                for (int i = 1; i < stages.Count; i++)
                {
                    Assert.Greater(stages[i].triggerQuantity, stages[i - 1].triggerQuantity, stages[i].id + ": needs more than the stage before");
                    Assert.GreaterOrEqual(stages[i].paidCurrencyReward, stages[i - 1].paidCurrencyReward, stages[i].id + ": pays no less");
                }
            }
        }

        [Test]
        public void InHiddenWorld_HidesOnlyCraftGoalsForItemsOfAHiddenWorld()
        {
            var steel = Make("prog_line_steel_1", "steel", 1);
            steel.triggerType = AchievementTrigger.CraftItem; steel.triggerTargetId = "steel";
            var water = Make("prog_line_water_1", "water", 1);
            water.triggerType = AchievementTrigger.CraftItem; water.triggerTargetId = "water";
            var research = Make("prog_first_research");
            research.triggerType = AchievementTrigger.CompleteResearch;
            System.Func<string, string> world = id => id == "steel" ? "world_engineering" : "";

            Assert.IsTrue(AchievementLines.InHiddenWorld(steel, world, w => w == "world_engineering"));
            Assert.IsFalse(AchievementLines.InHiddenWorld(steel, world, w => false), "shown once the world is on");
            Assert.IsFalse(AchievementLines.InHiddenWorld(water, world, w => true), "shared items always show");
            Assert.IsFalse(AchievementLines.InHiddenWorld(research, world, w => true));
            Assert.IsFalse(AchievementLines.InHiddenWorld(null, world, w => true));
        }
    }
}
