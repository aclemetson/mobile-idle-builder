using System;
using System.Collections.Generic;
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
            CrewRules.Operator    => Loc.Ui("Operators"),
            CrewRules.Transporter => Loc.Ui("Transporters"),
            CrewRules.Loader      => Loc.Ui("Loaders"),
            CrewRules.Builder     => Loc.Ui("Builders"),
            _                 => RoleName(role),
        };

        /// <summary>The refusal reason in words, for a disabled button.</summary>
        public static string Reason(CrewResult r) => r switch
        {
            CrewResult.Ok              => "",
            CrewResult.NotLive         => Loc.Ui("The crew world is not running."),
            CrewResult.NotFound        => Loc.Ui("No such worker."),
            CrewResult.UnknownRole     => Loc.Ui("Unknown role."),
            CrewResult.NoBed           => Loc.Ui("No free bed: build crew quarters."),
            CrewResult.CantCoverPayday => Loc.Ui("Can't cover the next payday."),
            CrewResult.NotEnoughMoney  => Loc.Ui("Not enough money."),
            CrewResult.MaxLevel        => Loc.Ui("Already at the top level."),
            CrewResult.SlotsFull       => Loc.Ui("Every slot is taken."),
            CrewResult.WrongRole       => Loc.Ui("This building needs another role."),
            CrewResult.NoBuilding      => Loc.Ui("Nothing to staff here."),
            _                          => "",
        };

        /// <summary>"3 workers on strike until payday is covered", or "" when nobody strikes.</summary>
        public static string StrikeBanner(int strikers) =>
            strikers <= 0 ? "" :
            strikers == 1 ? Loc.Ui("1 worker on strike until payday is covered.")
                          : Loc.Ui("{0} workers on strike until payday is covered.", strikers);

        // Under its "Beds" caption in the panel header, so only the numbers (it read "Beds / Beds 0 / 10").
        public static string BedsText(int used, int total) => Loc.Ui("{0} / {1}", used, total);

        /// <summary>Net income per minute with its sign ("+$12/min", "-$8/min"), or a dash before the first payday.</summary>
        public static string NetText(double perMinute, bool hasData)
        {
            if (!hasData) return "-";
            string m = MoneyFormat.Format(System.Math.Abs(perMinute));
            return perMinute < 0d ? "-" + m + Loc.Ui("/min") : "+" + m + Loc.Ui("/min");
        }

        public static string LevelText(int level) => "L" + level.ToString(CultureInfo.InvariantCulture);

        /// <summary>
        /// A transporter's line on the Routes tab: what it carries now, or why its route has nothing for it. <paramref name="name"/> names a
        /// building key, <paramref name="item"/> an ECS item id.
        /// </summary>
        public static string RouteStatus(CrewWorkerSaveData w, CrewJobBoard.RouteWait why, int about, int item,
                                         Func<int, string> name, Func<int, string> itemName)
        {
            if (w == null) return "";
            if (w.haulPhase != 0)
                return w.haulPhase == 2 ? Loc.Ui("Carrying {0} to {1}.", itemName(CrewItems.EcsId(w.haulItem)), name(w.haulDest))
                                        : Loc.Ui("Going to {0} for {1}.", name(w.haulSource), itemName(CrewItems.EcsId(w.haulItem)));
            if (!CrewRoutes.HasRoute(w)) return Loc.Ui("Waiting for work.");
            switch (why)
            {
                case CrewJobBoard.RouteWait.EndGone:         return Loc.Ui("Waiting: a building on its route is gone.");
                case CrewJobBoard.RouteWait.EndOff:          return Loc.Ui("Waiting: {0} is set to Off.", name(about));
                case CrewJobBoard.RouteWait.NothingToPickUp: return Loc.Ui("Waiting: nothing to pick up at {0}.", name(about));
                case CrewJobBoard.RouteWait.NoNeedAtTo:      return Loc.Ui("Waiting: {0} needs nothing right now.", name(about));
                case CrewJobBoard.RouteWait.LabOnAuto:       return Loc.Ui("Waiting: the lab wants {0} but is on Auto until you have the money. Set it to Now to send it.", itemName(item));
                case CrewJobBoard.RouteWait.LabOnHold:       return Loc.Ui("Waiting: the lab is on Hold.");
                case CrewJobBoard.RouteWait.NeedsOtherItems: return Loc.Ui("Waiting: {0} needs {1}, which its pick-up building does not have.", name(about), itemName(item));
                default:                                     return Loc.Ui("Waiting for work on its route.");
            }
        }

        /// <summary>What a worker does now, for the slot's Assign picker: "Idle", or the building it is posted to.</summary>
        public static string WorkStatus(string buildingName, int posKey, bool striking)
        {
            string s = posKey < 0 ? Loc.Ui("Idle")
                     : string.IsNullOrEmpty(buildingName) ? Loc.Ui("Posted elsewhere") : buildingName;
            return striking ? Loc.Ui("{0} (on strike)", s) : s;
        }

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

        // ── Truck dock and storage pile (C5a) ───────────────────────────────

        /// <summary>A count-down as minutes and seconds: 42 s is "0:42", 75 s is "1:15".</summary>
        public static string Clock(float seconds)
        {
            int s = seconds <= 0f ? 0 : (int)System.Math.Ceiling(seconds);
            return (s / 60).ToString(CultureInfo.InvariantCulture) + ":" + (s % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// One dock bay's line: "Bay 1: Iron Oxide 12/20, pays $5,000" for a truck at the dock, "Bay 2: away 0:42" while it is on the
        /// road, or "Bay 3: no truck yet" for a bay that has just opened.
        /// </summary>
        public static string BayText(int bay, CrewTruckSaveData t, string itemName, double pay)
        {
            if (t == null) return Loc.Ui("Bay {0}: no truck yet", bay + 1);
            if (t.away > 0f || string.IsNullOrEmpty(t.item)) return Loc.Ui("Bay {0}: away {1}", bay + 1, Clock(t.away));
            return Loc.Ui("Bay {0}: {1} {2}/{3}, pays {4}", bay + 1, itemName, t.loaded, t.qty, MoneyFormat.Format(pay));
        }

        /// <summary>The loaders' load rate line, or "No loaders" when there is none.</summary>
        public static string LoadRateText(float rate, int loaders) =>
            loaders <= 0 ? Loc.Ui("No loaders: hire one to load the trucks.") : Loc.Ui("Loaders load {0} items/s.", rate.ToString("0.0", CultureInfo.InvariantCulture));

        /// <summary>
        /// The Ecosystem supply truck's line on the dock (C11c): "Supply truck: 2:14 away, 10 Ecosystems for $103,000", "Unloading 4",
        /// "No Ecosystems in stock: make them in Biology", or why it waits. Empty when no recipe takes Ecosystems yet.
        /// </summary>
        public static string SupplyText(CrewSupplyPhase phase, float timer, int count, double cost, int atDock)
        {
            switch (phase)
            {
                case CrewSupplyPhase.OnTheRoad:
                    return Loc.Ui("Supply truck: {0} away, {1} Ecosystems for {2}", Clock(timer), count, MoneyFormat.Format(cost));
                case CrewSupplyPhase.Unloading:
                    return Loc.Ui("Unloading {0}", count);
                case CrewSupplyPhase.NoStock:
                    return Loc.Ui("No Ecosystems in stock: make them in Biology");
                case CrewSupplyPhase.WaitingMoney:
                    return Loc.Ui("Supply truck: waiting for {0} (and the payroll)", MoneyFormat.Format(cost));
                case CrewSupplyPhase.Idle:
                    return Loc.Ui("Supply truck: {0} Ecosystems at the dock, none needed yet", atDock);
                default:
                    return "";
            }
        }

        /// <summary>A storage pile's fill line.</summary>
        public static string PileText(int held, int capacity) => Loc.Ui("Holds {0} / {1} items.", held, capacity);

        // ── Power (C6a) ──────────────────────────────────────────────────────
        // The crew world shows power in kW (owner 2026-12-10: it is power, not energy); the data keys keep their eV names.

        /// <summary>"⚡ 120 / 200 kW": what the crew world's networks draw against what their plants make (the HUD strip).</summary>
        public static string PowerStrip(float drawn, float made) =>
            made > 0f ? Loc.Ui("⚡ {0} / {1} kW", drawn.ToString("0", CultureInfo.InvariantCulture), made.ToString("0", CultureInfo.InvariantCulture))
                      : Loc.Ui("⚡ No power");

        /// <summary>"Output: 400 kW", a crew plant's output row.</summary>
        public static string PlantOutput(float kw) => Loc.Ui("Output: {0} kW", kw.ToString("0", CultureInfo.InvariantCulture));

        /// <summary>A plant's headline: why it makes nothing ("no operators" first, then "no coal"), else the kW it makes.</summary>
        public static string PlantStatus(float operatorUnits, int coal, float supply) =>
            operatorUnits <= 0f ? Loc.Ui("no operators")
          : coal <= 0 ? Loc.Ui("no coal")
          : Loc.Ui("{0} kW", supply.ToString("0", CultureInfo.InvariantCulture));

        /// <summary>The plant's operator line: how many are posted (of the slots) and the work units standing at their post.</summary>
        public static string PlantOperators(int posted, int slots, float units) =>
            Loc.Ui("Operators: {0} of {1} posted, x{2} at work.", posted, slots, units.ToString("0.0", CultureInfo.InvariantCulture));

        /// <summary>The coal a plant holds, with what it wants kept in stock.</summary>
        public static string PlantCoalText(int coal) => Loc.Ui("Coal: {0} held (kept at {1}).", coal, CrewPower.CoalStock);

        /// <summary>The network a plant is on: what it makes against what the working buildings draw.</summary>
        public static string NetworkText(float supply, float demand) =>
            Loc.Ui("Network: {0} kW made, {1} kW drawn.", supply.ToString("0", CultureInfo.InvariantCulture), demand.ToString("0", CultureInfo.InvariantCulture));

        /// <summary>
        /// A crew building's power line: "no power" when it needs power and sits on no network (or one with no supply), else its network's
        /// ratio ("power 64%") and its draw. Empty for a building that needs none.
        /// </summary>
        public static string BuildingPowerText(int powerClass, bool onNetwork, float ratio, float draw, float hand = 0f)
        {
            if (powerClass <= 0) return "";
            string drawText = Loc.Ui("draws {0} kW", draw.ToString("0", CultureInfo.InvariantCulture));
            bool byHand = CrewPower.WorksByHand(powerClass) && hand > 0f;
            // Owner 2026-12-10: a harvester or the dock short of power works by hand; say how fast instead of "no power".
            if ((!onNetwork || ratio <= 0f) && byHand)
                return Loc.Ui("Power: none, by hand at {0}% ({1})", (hand * 100f).ToString("0", CultureInfo.InvariantCulture), drawText);
            if (!onNetwork || ratio <= 0f) return Loc.Ui("Power: no power ({0})", drawText);
            if (byHand && ratio < hand)
                return Loc.Ui("Power: {0}%, by hand at {1}% ({2})", (ratio * 100f).ToString("0", CultureInfo.InvariantCulture),
                              (hand * 100f).ToString("0", CultureInfo.InvariantCulture), drawText);
            return Loc.Ui("Power: {0}% ({1})", (ratio * 100f).ToString("0", CultureInfo.InvariantCulture), drawText);
        }

        // ── Construction (C6b) ───────────────────────────────────────────────

        /// <summary>A site's headline: "Under construction: 63%".</summary>
        public static string SiteProgress(int percent) => Loc.Ui("Under construction: {0}%", percent);

        /// <summary>
        /// The builders at a site: "No builders yet" with none hired, "Builders: 2 working (x3.0), 1 on the way, about 0:40 left", or that they
        /// are all on the way or idle. <paramref name="hired"/> is every builder on the roster, the rest are what the last tick saw at this site.
        /// </summary>
        public static string SiteBuilders(int hired, int heading, int working, float rate, float secondsLeft)
        {
            if (hired <= 0) return Loc.Ui("No builders yet: hire one to put this up.");
            if (heading <= 0) return Loc.Ui("{0} builders hired, none on this site yet.", hired);
            if (working <= 0) return Loc.Ui("Builders: {0} on the way.", heading);
            string time = float.IsInfinity(secondsLeft) ? "" : Loc.Ui(", about {0} left", Clock(secondsLeft));
            string onTheWay = heading > working ? Loc.Ui(", {0} on the way", heading - working) : "";
            return Loc.Ui("Builders: {0} working (x{1}){2}{3}", working, rate.ToString("0.0", CultureInfo.InvariantCulture), onTheWay, time);
        }

        public static string HireBuilder => Loc.Ui("Hire a builder");

        // ── The Dyson Sphere (C11d) ──────────────────────────────────────────

        /// <summary>One part of the current stage: "Dyson Node: 4 / 10 on site".</summary>
        public static string MegaPartText(string name, int held, int need) => Loc.Ui("{0}: {1} / {2} on site", name, held, need);

        /// <summary>The stage's headline: "Scaffold Ring (stage 1 of 5)".</summary>
        public static string MegaStageText(string stage, int index, int count) => Loc.Ui("{0} (stage {1} of {2})", stage, index + 1, count);

        /// <summary>The stage's build progress once every part is on site.</summary>
        public static string MegaWorkText(int percent) => Loc.Ui("Stage work: {0}%", percent);

        public static string MegaWaitingForParts => Loc.Ui("Waiting for every part to reach the site.");
        public static string MegaNeedsSite => Loc.Ui("Build the megastructure site to start the Dyson Sphere.");

        /// <summary>The panel's line in the crew world, where the Contribute buttons are gone.</summary>
        public static string MegaHauled => Loc.Ui("Your crew hauls the parts to the megastructure site.");

        // ── Wear and maintenance (C6c) ───────────────────────────────────────

        /// <summary>The condition line: "Condition: 72%", or that the building is broken and how to fix it.</summary>
        /// <summary>The header's short condition: "Condition 72%" or "Broken".</summary>
        public static string ConditionFact(float condition) =>
            CrewWear.IsBroken(condition) ? Loc.Ui("Broken") : Loc.Ui("Condition {0}%", CrewWear.Percent(condition));

        public static string ConditionText(float condition) =>
            CrewWear.IsBroken(condition) ? Loc.Ui("Condition: broken. Put a builder on Maintain to repair it.")
                                         : Loc.Ui("Condition: {0}%", CrewWear.Percent(condition));

        // ── Heat (C7) ────────────────────────────────────────────────────────

        /// <summary>The hot-input line of a building's inspector: "Needs hot: Pig Iron".</summary>
        public static string NeedsHotText(string items) => Loc.Ui("Needs hot: {0}", items);

        /// <summary>How many loads the building refused because they went cold on the way.</summary>
        public static string RefusedColdText(int refused) => Loc.Ui("Loads refused cold: {0}", refused);

        /// <summary>A builder's mode as a button label: what it does now.</summary>
        public static string BuilderMode(int mode) => mode == CrewWear.ModeMaintain ? Loc.Ui("Maintain") : Loc.Ui("Build");

        /// <summary>What the two modes mean, under the toggle.</summary>
        public static string BuilderModeHint => Loc.Ui("Build: put up new sites, and keep buildings up when there are none. Maintain: always keep buildings up.");

        /// <summary>One slot line: "Miner #2 L2" (just "Miner L2" without the roster), or "empty".</summary>
        public static string SlotText(CrewWorkerSaveData w, IReadOnlyList<CrewWorkerSaveData> roster = null)
        {
            if (w == null) return Loc.Ui("empty");
            string name = roster != null ? WorkerName(roster, w) : Loc.Ui("{0} {1}", RoleName(w.role), LevelText(w.level));
            return w.striking ? Loc.Ui("{0} (on strike)", name) : name;
        }

        /// <summary>
        /// A worker's number within its role, 1-based in hire order (ids rise with each hire), so two miners read
        /// "Miner #1" and "Miner #2" (owner 2026-12-10: two "Miner L1" rows looked the same). Renumbers after a firing.
        /// </summary>
        public static int NumberInRole(IReadOnlyList<CrewWorkerSaveData> roster, CrewWorkerSaveData w)
        {
            if (roster == null || w == null) return 0;
            int n = 0;
            foreach (var o in roster)
                if (o != null && o.role == w.role && o.id <= w.id) n++;
            return n;
        }

        /// <summary>"Miner #2 L1": the role, its number within the role, and its level.</summary>
        public static string WorkerName(IReadOnlyList<CrewWorkerSaveData> roster, CrewWorkerSaveData w) =>
            Loc.Ui("{0} #{1}", RoleName(w.role), NumberInRole(roster, w)) + " " + LevelText(w.level);
    }
}
