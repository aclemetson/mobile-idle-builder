using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The Crew panel's sub-tabs (owner 2026-12-10): the four views sit in a rail on the left like the Builder's, and each view sorts its
    /// rows with a second row of tabs. Hiring and Crew sort by job (All, then one tab per role: Crew only the roles someone holds), Jobs
    /// by Waiting / Moving, Routes by On a route / Free. Also the one-line blurb on each Hiring card. Pure helpers; CrewPanelSubController
    /// builds the rows.
    /// </summary>
    public static class CrewMenu
    {
        public const string All = "all", Waiting = "waiting", Moving = "moving", Routed = "routed", Free = "free";

        /// <summary>
        /// The sub-tabs of the job-sorted views: All, then each hireable role in data order. With <paramref name="onlyHeld"/> (the Crew
        /// view) a role nobody holds is left out.
        /// </summary>
        public static List<string> RoleTabs(IEnumerable<string> hireableRoles, ICollection<string> heldRoles = null)
        {
            var tabs = new List<string> { All };
            if (hireableRoles == null) return tabs;
            foreach (var r in hireableRoles)
                if (!string.IsNullOrEmpty(r) && !tabs.Contains(r) && (heldRoles == null || heldRoles.Contains(r))) tabs.Add(r);
            return tabs;
        }

        public static readonly string[] JobTabs   = { All, Waiting, Moving };
        public static readonly string[] RouteTabs = { All, Routed, Free };

        /// <summary>True when a worker of <paramref name="role"/> belongs on the sub-tab <paramref name="tab"/>.</summary>
        public static bool ShowsRole(string tab, string role) => string.IsNullOrEmpty(tab) || tab == All || tab == role;

        /// <summary>True when a transporter belongs on the Routes sub-tab: On a route has either end set, Free has both on Any.</summary>
        public static bool ShowsRoute(string tab, bool routed) => tab switch
        {
            Routed => routed,
            Free   => !routed,
            _      => true,
        };

        /// <summary>Which sections of the Jobs view show on the sub-tab.</summary>
        public static bool ShowsWaiting(string tab) => tab != Moving;
        public static bool ShowsMoving(string tab)  => tab != Waiting;

        /// <summary>The remembered sub-tab if it is still offered, else All.</summary>
        public static string Pick(string remembered, IList<string> tabs) =>
            !string.IsNullOrEmpty(remembered) && tabs != null && tabs.Contains(remembered) ? remembered : All;

        public static string TabLabel(string tab) => tab switch
        {
            All     => Loc.Ui("All"),
            Waiting => Loc.Ui("Waiting"),
            Moving  => Loc.Ui("Moving"),
            Routed  => Loc.Ui("On a route"),
            Free    => Loc.Ui("No route"),
            _       => CrewText.RolePlural(tab),
        };

        /// <summary>What a role does, on its Hiring card.</summary>
        public static string RoleBlurb(string role) => role switch
        {
            CrewRules.Miner       => Loc.Ui("Runs a Metal Harvester."),
            CrewRules.Smelter     => Loc.Ui("Works roasters, furnaces and electrolysis cells."),
            CrewRules.Forger      => Loc.Ui("Works forges, mills, fabs and assembly lines."),
            CrewRules.Operator    => Loc.Ui("Keeps a power plant running."),
            CrewRules.Transporter => Loc.Ui("Carries goods between buildings."),
            CrewRules.Loader      => Loc.Ui("Loads the trucks at the dock."),
            CrewRules.Builder     => Loc.Ui("Builds new buildings and keeps them in repair."),
            _                     => "",
        };
    }
}
