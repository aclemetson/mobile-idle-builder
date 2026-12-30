using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The hauling priorities of the crew buildings (C4c; docs/agents/tasks/archive/crew-c4c-priorities-job-board.md), pure over
    /// <see cref="CurrentRunData.crewPriorities"/>. Only High and Off are stored: setting Normal removes the entry. A prestige
    /// replaces <see cref="CurrentRunData"/>, so the list clears with the run.
    /// </summary>
    public static class CrewPriorities
    {
        public static CrewPriority Get(CurrentRunData run, int posKey)
        {
            if (run?.crewPriorities == null) return CrewPriority.Normal;
            foreach (var e in run.crewPriorities)
                if (e != null && e.posKey == posKey) return Clean(e.priority);
            return CrewPriority.Normal;
        }

        /// <summary>Sets a building's priority (Normal removes the entry). Returns true when the stored value changed.</summary>
        public static bool Set(CurrentRunData run, int posKey, CrewPriority p)
        {
            if (run == null) return false;
            run.crewPriorities ??= new List<CrewPriorityEntry>();
            if (Get(run, posKey) == p) return false;
            run.crewPriorities.RemoveAll(e => e == null || e.posKey == posKey);
            if (p != CrewPriority.Normal) run.crewPriorities.Add(new CrewPriorityEntry { posKey = posKey, priority = (int)p });
            return true;
        }

        /// <summary>A building moved: its entry follows it to the new key. Returns true when there was one.</summary>
        public static bool Move(CurrentRunData run, int fromKey, int toKey)
        {
            if (run?.crewPriorities == null || fromKey == toKey) return false;
            var p = Get(run, fromKey);
            if (p == CrewPriority.Normal) return false;
            Remove(run, fromKey);
            Set(run, toKey, p);
            return true;
        }

        /// <summary>A building was demolished: its entry goes. Returns true when there was one.</summary>
        public static bool Remove(CurrentRunData run, int posKey) =>
            run?.crewPriorities != null && run.crewPriorities.RemoveAll(e => e == null || e.posKey == posKey) > 0;

        static CrewPriority Clean(int v) => v == (int)CrewPriority.High ? CrewPriority.High : v == (int)CrewPriority.Off ? CrewPriority.Off : CrewPriority.Normal;

        public static string Label(CrewPriority p) => p switch
        {
            CrewPriority.High => Loc.Ui("High"),
            CrewPriority.Off  => Loc.Ui("Off"),
            _                 => Loc.Ui("Normal"),
        };
    }
}
