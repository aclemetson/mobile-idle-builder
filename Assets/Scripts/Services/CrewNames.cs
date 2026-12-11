using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Crew building names (owner 2026-12-09): each crew building gets a number within its type in creation order ("Roaster 1",
    /// "Roaster 2"), kept for the run and never reused, so two buildings of one type can be told apart on the map, in the
    /// inspector, the Jobs tab and a transporter's route picker. The creation order (<see cref="CrewNameEntry.seq"/>) is also the job
    /// board's tie-break: older buildings are served before newer ones. Stored in <c>currentRun.crewNames</c>, keyed by the anchor
    /// key like the hauling priorities (moved with the building, dropped when it is demolished). Pure.
    /// </summary>
    public static class CrewNames
    {
        /// <summary>Crew buildings that get a name: everything transporters work with (not poles or quarters).</summary>
        public static bool Named(string buildingId) =>
            !string.IsNullOrEmpty(buildingId) && buildingId != CrewService.PoleId && buildingId != CrewService.QuartersId;

        /// <summary>Single buildings (the dock, the lab, the megastructure site) are named without a number.</summary>
        public static bool ShowsNumber(string buildingId) =>
            buildingId != CrewService.DockId && buildingId != CrewService.LabId && buildingId != CrewService.SiteId;

        /// <summary>The building's entry, or null.</summary>
        public static CrewNameEntry Get(CurrentRunData run, int posKey)
        {
            if (run?.crewNames == null) return null;
            foreach (var e in run.crewNames)
                if (e != null && e.posKey == posKey) return e;
            return null;
        }

        /// <summary>
        /// The building's entry, numbering it now if it has none (or holds another type's entry at that key, after a demolish
        /// that was not reported). Called in board order, so an older save is numbered the way the board lists its buildings.
        /// </summary>
        public static CrewNameEntry Ensure(CurrentRunData run, int posKey, string buildingId)
        {
            if (run == null || !Named(buildingId)) return null;
            run.crewNames ??= new List<CrewNameEntry>();
            run.crewNameCounters ??= new List<CrewNameCounter>();
            var e = Get(run, posKey);
            if (e != null && e.building == buildingId) return e;
            if (e != null) run.crewNames.Remove(e);
            var counter = run.crewNameCounters.Find(c => c != null && c.building == buildingId);
            if (counter == null) { counter = new CrewNameCounter { building = buildingId, next = 1 }; run.crewNameCounters.Add(counter); }
            e = new CrewNameEntry { posKey = posKey, building = buildingId, number = counter.next++, seq = ++run.crewNameSeq };
            run.crewNames.Add(e);
            return e;
        }

        /// <summary>A building moved: its name follows it. Returns true when it had one.</summary>
        public static bool Move(CurrentRunData run, int fromKey, int toKey)
        {
            var e = Get(run, fromKey);
            if (e == null || fromKey == toKey) return false;
            run.crewNames.RemoveAll(x => x != null && x.posKey == toKey);
            e.posKey = toKey;
            return true;
        }

        /// <summary>A building was demolished: its name goes (its number is not given out again).</summary>
        public static bool Remove(CurrentRunData run, int posKey) =>
            run?.crewNames != null && run.crewNames.RemoveAll(e => e == null || e.posKey == posKey) > 0;

        /// <summary>"Roaster 2"; the plain name for a single building or one with no number yet.</summary>
        public static string Display(string displayName, string buildingId, int number) =>
            number > 0 && ShowsNumber(buildingId) ? displayName + " " + number : displayName ?? "";

        /// <summary>The board's order: creation order (unnamed last, keeping their order).</summary>
        public static int Seq(CurrentRunData run, int posKey) => Get(run, posKey)?.seq ?? int.MaxValue;
    }

    /// <summary>
    /// A transporter's route (owner 2026-12-09): the building it picks up from first (<see cref="CrewWorkerSaveData.routeFrom"/>) and the
    /// one it delivers to first (<see cref="CrewWorkerSaveData.routeTo"/>), 0 = any. Either, both or neither may be set: "Metal Harvester 1
    /// to Roaster 1" and "Metal Harvester 1 to the Truck Dock" can be two different transporters. The job board gives a routed
    /// transporter jobs only on its route (<see cref="CrewJobBoard.Plan"/>); with nothing there it waits (owner 2026-12-10). Keys follow a
    /// moved building and clear when it is demolished. Pure.
    /// </summary>
    public static class CrewRoutes
    {
        public const int Any = 0;

        public static bool HasRoute(CrewWorkerSaveData w) => w != null && (w.routeFrom != Any || w.routeTo != Any);

        /// <summary>
        /// True when a job from <paramref name="source"/> to <paramref name="dest"/> is on the route (an end set to Any takes any building).
        /// A route change drops the job it no longer fits (owner 2026-12-10: the change takes effect now, not after the current trip).
        /// </summary>
        public static bool Fits(int routeFrom, int routeTo, int source, int dest) =>
            (routeFrom == Any || routeFrom == source) && (routeTo == Any || routeTo == dest);

        /// <summary>Sets a transporter's route. Returns true when it changed.</summary>
        public static bool Set(CrewWorkerSaveData w, int from, int to)
        {
            if (w == null || (w.routeFrom == from && w.routeTo == to)) return false;
            w.routeFrom = from;
            w.routeTo = to;
            return true;
        }

        /// <summary>A building moved: every route through it follows. Returns how many ends moved.</summary>
        public static int Move(IList<CrewWorkerSaveData> roster, int oldKey, int newKey)
        {
            if (roster == null || oldKey == newKey || oldKey == Any) return 0;
            int n = 0;
            foreach (var w in roster)
            {
                if (w == null) continue;
                if (w.routeFrom == oldKey) { w.routeFrom = newKey; n++; }
                if (w.routeTo == oldKey) { w.routeTo = newKey; n++; }
            }
            return n;
        }

        /// <summary>A building was demolished: routes through it go back to any. Returns how many ends cleared.</summary>
        public static int Drop(IList<CrewWorkerSaveData> roster, int key)
        {
            if (roster == null || key == Any) return 0;
            int n = 0;
            foreach (var w in roster)
            {
                if (w == null) continue;
                if (w.routeFrom == key) { w.routeFrom = Any; n++; }
                if (w.routeTo == key) { w.routeTo = Any; n++; }
            }
            return n;
        }

        /// <summary>A building can be picked as where a transporter picks up: it has an output (harvesters, makers, piles, the dock's supply).</summary>
        public static bool CanPickUpFrom(CrewBoardBuilding b) =>
            b != null && !b.IsLab && !b.IsSite && !b.IsDemon && !b.IsPlant && !b.UnderConstruction;

        /// <summary>A building can be picked as where a transporter delivers: it takes inputs, goods, parts, coal or stock.</summary>
        public static bool CanDeliverTo(CrewBoardBuilding b) =>
            b != null && !b.IsDemon && !b.UnderConstruction && (b.IsLab || b.IsSite || b.IsPlant || b.IsDock || b.IsPile || b.Inputs.Count > 0);
    }
}
