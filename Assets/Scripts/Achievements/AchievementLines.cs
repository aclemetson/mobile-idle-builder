using System;
using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Milestone lines (g20, 2026-12-22): a Progression milestone in stages, e.g. make 25, 200, 1,250 ... ATP. Each
    /// stage is its own achievement (own id, reward and server grant) with the same <see cref="AchievementSO.line"/>,
    /// and every stage counts from the start, so a later stage's progress is the whole game's total. The menu shows
    /// one stage per line: the first one not yet claimed, or the last once all are claimed. Pure, for the tests.
    /// </summary>
    public static class AchievementLines
    {
        /// <summary>The achievements to list, in order: singles as they are, each line once at its current stage.</summary>
        public static List<AchievementSO> Visible(IEnumerable<AchievementSO> all, Func<string, bool> isDone,
                                                  Func<string, bool> isClaimable)
        {
            var list = new List<AchievementSO>();
            var lines = new Dictionary<string, List<AchievementSO>>();
            var order = new List<object>();   // singles, or a line id where the line's first stage stood
            foreach (var a in all)
            {
                if (a == null) continue;
                if (string.IsNullOrEmpty(a.line)) { order.Add(a); continue; }
                if (!lines.TryGetValue(a.line, out var stages)) { lines[a.line] = stages = new List<AchievementSO>(); order.Add(a.line); }
                stages.Add(a);
            }
            foreach (var o in order)
            {
                if (o is AchievementSO single) { list.Add(single); continue; }
                var stages = lines[(string)o];
                stages.Sort((x, y) => x.stage.CompareTo(y.stage));
                AchievementSO pick = stages[stages.Count - 1];
                foreach (var s in stages)
                    if (!isDone(s.id) || isClaimable(s.id)) { pick = s; break; }   // claimed = done and not claimable
                list.Add(pick);
            }
            return list;
        }

        /// <summary>
        /// True for a "make N of an item" achievement whose item belongs to a world the player can't see (Engineering
        /// while engineering.enabled is off): the card would be a goal nobody can reach, so the menu leaves it out.
        /// <paramref name="worldOfItem"/> gives an item's world ("" = shared), <paramref name="worldHidden"/> says
        /// whether a world is hidden (<see cref="WorldGate.IsHidden(string)"/>).
        /// </summary>
        public static bool InHiddenWorld(AchievementSO a, Func<string, string> worldOfItem, Func<string, bool> worldHidden)
        {
            if (a == null || a.triggerType != AchievementTrigger.CraftItem || string.IsNullOrEmpty(a.triggerTargetId)) return false;
            string world = worldOfItem(a.triggerTargetId);
            return !string.IsNullOrEmpty(world) && worldHidden(world);
        }

        /// <summary>Stages in each line, for "Stage 2 of 5".</summary>
        public static Dictionary<string, int> StageCounts(IEnumerable<AchievementSO> all)
        {
            var counts = new Dictionary<string, int>();
            foreach (var a in all)
                if (a != null && !string.IsNullOrEmpty(a.line))
                    counts[a.line] = counts.TryGetValue(a.line, out var n) ? n + 1 : 1;
            return counts;
        }
    }
}
