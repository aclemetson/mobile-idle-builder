using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The crew world's tutorial events (C10a; docs/agents/tasks/archive/crew-c10a-tutorial.md), pure and unit-tested. A step waits on a
    /// <c>UiEvent</c> that is not a click but a state of the crew: <c>crew_&lt;role&gt;_hired</c> (anyone of that role is on the roster:
    /// <see cref="CrewRules.HasRole"/>) and <c>crew_first_sale</c> (the run has earned money: trucks, the dock's spot sale or a vein tap).
    /// <c>TutorialOverlayController</c> polls <see cref="IsMet"/> every frame for the current step, so a step whose event is already true
    /// when it starts advances at once, and an event can fire only once (the step then moves on).
    /// </summary>
    public static class CrewTutorial
    {
        public const string FirstSale = "crew_first_sale";
        static readonly Dictionary<string, string> _roleOf = new Dictionary<string, string>();
        const string HiredPrefix = "crew_", HiredSuffix = "_hired";

        /// <summary>The role of a <c>crew_&lt;role&gt;_hired</c> event id; false for any other id.</summary>
        public static bool TryRoleOf(string eventId, out string role)
        {
            role = null;
            if (string.IsNullOrEmpty(eventId)) return false;
            // C10c: the overlay asks every frame while a crew step waits: cached per id, ordinal compares (no Substring, no culture lookup).
            if (_roleOf.TryGetValue(eventId, out role)) return role != null;
            if (!eventId.StartsWith(HiredPrefix, System.StringComparison.Ordinal) || !eventId.EndsWith(HiredSuffix, System.StringComparison.Ordinal)
                || eventId.Length <= HiredPrefix.Length + HiredSuffix.Length) role = null;
            else role = eventId.Substring(HiredPrefix.Length, eventId.Length - HiredPrefix.Length - HiredSuffix.Length);
            _roleOf[eventId] = role;
            return role != null;
        }

        /// <summary>True for an event this class evaluates (and the overlay therefore fires).</summary>
        public static bool IsCrewEvent(string eventId) => eventId == FirstSale || TryRoleOf(eventId, out _);

        /// <summary>True when the crew event is already so: the role is on the roster, or the run has earned money (lifetime above 0).</summary>
        public static bool IsMet(string eventId, IReadOnlyList<CrewWorkerSaveData> roster, double lifetimeMoney)
        {
            if (eventId == FirstSale) return lifetimeMoney > 0d;
            return TryRoleOf(eventId, out var role) && CrewRules.HasRole(roster, role);
        }
    }

    /// <summary>
    /// First-time hints of the crew world (C10a): one short non-pausing line from the Architect, once per save, the first time the
    /// player meets power shortage, wear, the lab's goods, the heat rule or the megastructure site. Never while a tutorial runs.
    /// Pure rules here; <see cref="CrewHintService"/> reads the live state and plays the dialogue. Seen ids live in
    /// <see cref="SaveData.crewHintsSeen"/> (survives prestige). The dialogues are ordinary <c>dialogues</c> entries, so the dialogue
    /// editor and the Spanish tables cover them like the research intros.
    /// </summary>
    public static class CrewHints
    {
        public const string Power = "crew_hint_power", Wear = "crew_hint_wear", Lab = "crew_hint_lab",
                            Heat = "crew_hint_heat", Megastructure = "crew_hint_megastructure";

        /// <summary>Every hint, in the order they are offered when several are due at once.</summary>
        public static readonly string[] All = { Power, Wear, Lab, Heat, Megastructure };

        /// <summary>What the crew world shows right now.</summary>
        public struct Signals
        {
            public bool PowerShort;      // a building that needs power has a network ratio below 1
            public bool WornBuilding;    // a built building is below the repair line
            public bool LabAsksGoods;    // the lab wants goods for an available research
            public bool HeatTrouble;     // the Rolling Mill stands, or a hot-input building refused a cold load
            public bool DysonResearched; // dyson_engineering is done: the megastructure site is buildable
        }

        public static bool IsDue(string id, in Signals s) => id switch
        {
            Power => s.PowerShort,
            Wear => s.WornBuilding,
            Lab => s.LabAsksGoods,
            Heat => s.HeatTrouble,
            Megastructure => s.DysonResearched,
            _ => false
        };

        /// <summary>True when every hint is already in the save (the service then stops reading the live world for them).</summary>
        public static bool AllSeen(SaveData save)
        {
            foreach (var id in All) if (!WasSeen(save, id)) return false;
            return true;
        }

        public static bool WasSeen(SaveData save, string id) => save?.crewHintsSeen != null && save.crewHintsSeen.Contains(id);

        /// <summary>The first hint that is due and unseen, or null. Null as well while a tutorial runs or outside the live crew world.</summary>
        public static string Next(SaveData save, in Signals s, bool tutorialRunning, bool crewLive)
        {
            if (save == null || tutorialRunning || !crewLive) return null;
            foreach (var id in All)
                if (IsDue(id, s) && !WasSeen(save, id)) return id;
            return null;
        }

        public static void MarkSeen(SaveData save, string id)
        {
            if (save == null || string.IsNullOrEmpty(id)) return;
            save.crewHintsSeen ??= new List<string>();
            if (!save.crewHintsSeen.Contains(id)) save.crewHintsSeen.Add(id);
        }
    }
}
