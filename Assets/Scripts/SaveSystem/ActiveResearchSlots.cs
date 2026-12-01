using System;
using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The research running in each lab (#641). Lab 1 is <see cref="SaveData.activeResearchId"/> /
    /// <see cref="SaveData.activeResearchCompleteUtc"/> (as before Parallel Labs, so older saves and readers keep
    /// working); labs 2+ are <see cref="CurrentRunData.moreActiveResearch"/>, so a prestige clears them with the run.
    /// </summary>
    public static class ActiveResearchSlots
    {
        /// <summary>Every running research, lab 1 first. Entries are copies: change them, then <see cref="Write"/>.</summary>
        public static List<ActiveResearchEntry> Read(SaveData save)
        {
            var list = new List<ActiveResearchEntry>();
            if (save == null) return list;
            if (!string.IsNullOrEmpty(save.activeResearchId))
                list.Add(new ActiveResearchEntry { id = save.activeResearchId, completeUtc = save.activeResearchCompleteUtc });
            var more = save.currentRun?.moreActiveResearch;
            if (more != null)
                foreach (var e in more)
                    if (e != null && !string.IsNullOrEmpty(e.id) && !list.Exists(x => x.id == e.id))
                        list.Add(new ActiveResearchEntry { id = e.id, completeUtc = e.completeUtc });
            return list;
        }

        /// <summary>Stores <paramref name="entries"/>: the first in lab 1, the rest in labs 2+.</summary>
        public static void Write(SaveData save, IList<ActiveResearchEntry> entries)
        {
            if (save == null) return;
            var first = entries != null && entries.Count > 0 ? entries[0] : null;
            save.activeResearchId          = first?.id;
            save.activeResearchCompleteUtc = first?.completeUtc;
            if (save.currentRun == null) return;
            save.currentRun.moreActiveResearch ??= new List<ActiveResearchEntry>();
            save.currentRun.moreActiveResearch.Clear();
            if (entries == null) return;
            for (int i = 1; i < entries.Count; i++)
                if (entries[i] != null && !string.IsNullOrEmpty(entries[i].id))
                    save.currentRun.moreActiveResearch.Add(new ActiveResearchEntry { id = entries[i].id, completeUtc = entries[i].completeUtc });
        }

        /// <summary>Drops every running research whose id matches; the rest move up a lab.</summary>
        public static void RemoveWhere(SaveData save, Predicate<string> match)
        {
            if (save == null || match == null) return;
            var list = Read(save);
            if (list.RemoveAll(e => match(e.id)) > 0) Write(save, list);
        }

        /// <summary>Labs the player has: one, plus one per Parallel Labs level.</summary>
        public static int LabCount(float labEffect) => 1 + Math.Max(0, (int)Math.Round(labEffect));
    }
}
