using System.Globalization;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The Crew panel's and the inspector Crew section's words and small rules (C2d), as pure functions so they are
    /// tested without a UI. Every string goes through <see cref="Loc.Ui"/>.
    /// </summary>
    public static class CrewText
    {
        /// <summary>The Crew tile shows only while the crew world is the live world (and the save is in).</summary>
        public static bool TileVisible(bool crewLive, bool ecsLoaded) => crewLive && ecsLoaded;

        /// <summary>The payday wheel shows once the crew world is live and there is a payroll to pay.</summary>
        public static bool WheelVisible(bool crewLive, double payroll) => crewLive && payroll > 0d;

        public static string RoleName(string role) => role switch
        {
            CrewRules.Miner       => Loc.Ui("Miner"),
            CrewRules.Smelter     => Loc.Ui("Smelter"),
            CrewRules.Forger      => Loc.Ui("Forger"),
            CrewRules.Operator    => Loc.Ui("Operator"),
            CrewRules.Transporter => Loc.Ui("Transporter"),
            CrewRules.Loader      => Loc.Ui("Loader"),
            CrewRules.Builder     => Loc.Ui("Builder"),
            _                     => role ?? "",
        };

        public static string RolePlural(string role) => role switch
        {
            CrewRules.Miner   => Loc.Ui("Miners"),
            CrewRules.Smelter => Loc.Ui("Smelters"),
            CrewRules.Forger  => Loc.Ui("Forgers"),
            _                 => RoleName(role),
        };

        /// <summary>The refusal reason in words, for a disabled button.</summary>
        public static string Reason(CrewResult r) => r switch
        {
            CrewResult.Ok              => "",
            CrewResult.NotLive         => Loc.Ui("The crew world is not running."),
            CrewResult.NotFound        => Loc.Ui("No such worker."),
            CrewResult.UnknownRole     => Loc.Ui("Unknown role."),
            CrewResult.NotHireable     => Loc.Ui("No post for this role yet."),
            CrewResult.NoBed           => Loc.Ui("No free bed: build crew quarters."),
            CrewResult.CantCoverPayday => Loc.Ui("Can't cover the next payday."),
            CrewResult.NotEnoughMoney  => Loc.Ui("Not enough money."),
            CrewResult.MaxLevel        => Loc.Ui("Already at the top level."),
            CrewResult.SlotsFull       => Loc.Ui("Both slots are taken."),
            CrewResult.WrongRole       => Loc.Ui("This building needs another role."),
            CrewResult.NoBuilding      => Loc.Ui("Nothing to staff here."),
            _                          => "",
        };

        /// <summary>"3 workers on strike until payday is covered", or "" when nobody strikes.</summary>
        public static string StrikeBanner(int strikers) =>
            strikers <= 0 ? "" :
            strikers == 1 ? Loc.Ui("1 worker on strike until payday is covered.")
                          : Loc.Ui("{0} workers on strike until payday is covered.", strikers);

        public static string BedsText(int used, int total) => Loc.Ui("Beds {0} / {1}", used, total);

        /// <summary>Net income per minute with its sign ("+$12/min", "-$8/min"), or a dash before the first payday.</summary>
        public static string NetText(double perMinute, bool hasData)
        {
            if (!hasData) return "-";
            string m = MoneyFormat.Format(System.Math.Abs(perMinute));
            return perMinute < 0d ? "-" + m + Loc.Ui("/min") : "+" + m + Loc.Ui("/min");
        }

        public static string LevelText(int level) => "L" + level.ToString(CultureInfo.InvariantCulture);

        /// <summary>Where a worker stands: the building and its cell, or "unassigned".</summary>
        public static string PostText(string buildingName, int posKey)
        {
            if (posKey < 0) return Loc.Ui("unassigned");
            return string.IsNullOrEmpty(buildingName)
                ? Loc.Ui("post ({0}, {1})", posKey / 10000, posKey % 10000)
                : Loc.Ui("{0} ({1}, {2})", buildingName, posKey / 10000, posKey % 10000);
        }

        // ── Building inspector, Crew section ────────────────────────────────

        /// <summary>The role the building needs now: "Needs: Smelter", or that it has no jobs.</summary>
        public static string NeededRole(string role) =>
            string.IsNullOrEmpty(role) ? Loc.Ui("No jobs: set a recipe.") : Loc.Ui("Needs: {0}", RoleName(role));

        /// <summary>
        /// The work multiplier line: "x2.0" while it runs, else why it stands still: no recipe, the crew on strike, or no
        /// worker of the role.
        /// </summary>
        public static string WorkText(float mult, string role, bool strikers)
        {
            if (mult > 0f) return "x" + mult.ToString("0.0", CultureInfo.InvariantCulture);
            if (string.IsNullOrEmpty(role)) return Loc.Ui("stopped: no recipe");
            if (strikers) return Loc.Ui("stopped: on strike");
            return Loc.Ui("stopped: no {0}", RoleName(role).ToLowerInvariant());
        }

        /// <summary>One slot line: "Miner L2" with its work, or "empty".</summary>
        public static string SlotText(CrewWorkerSaveData w) =>
            w == null ? Loc.Ui("empty")
                      : w.striking ? Loc.Ui("{0} {1} (on strike)", RoleName(w.role), LevelText(w.level))
                                   : Loc.Ui("{0} {1}", RoleName(w.role), LevelText(w.level));
    }
}
