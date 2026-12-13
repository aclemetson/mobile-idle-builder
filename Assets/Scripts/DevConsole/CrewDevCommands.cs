#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Text;
using Unity.Entities;

namespace MobileIdleBuilder.Dev
{
    /// <summary>Dev console commands for the crew world's workers and payroll (C2c): hire, fire, promote, post, pay.</summary>
    internal static class CrewDevCommands
    {
        public static void Register(DevCommandRegistry registry)
        {
            registry.Register("crew hire <role>", "Crew world: hire a worker (miner, smelter, forger, operator, transporter, loader or builder)",
                a => Hire(a[0]));
            registry.Register("crew fire <id>", "Crew world: dismiss a worker (frees the bed, no refund)",
                a => WithId(a[0], id => Show(Svc()?.Fire(id) ?? CrewResult.NotLive, $"Fired #{id}.")));
            registry.Register("crew promote <id>", "Crew world: promote a worker one level for 10 paydays of the new salary",
                a => WithId(a[0], id => Show(Svc()?.Promote(id) ?? CrewResult.NotLive, $"Promoted #{id}.")));
            registry.Register("crew assign <id>", "Crew world: post a worker on the building open in the inspector",
                a => WithId(a[0], AssignInspected));
            registry.Register("crew assign <id> <x> <y>", "Crew world: post a worker on the building at grid cell x,y",
                a => WithId(a[0], id =>
                {
                    if (!int.TryParse(a[1], out int x) || !int.TryParse(a[2], out int y)) return "Error: <x> and <y> must be whole numbers.";
                    return Show(Svc()?.AssignAt(id, x, y) ?? CrewResult.NotLive, $"Posted #{id} on the building at ({x},{y}).");
                }));
            registry.Register("crew unassign <id>", "Crew world: take a worker off its post",
                a => WithId(a[0], id => Show(Svc()?.Unassign(id) ?? CrewResult.NotLive, $"#{id} has no post.")));
            registry.Register("crew retrain <id> <role>", "Crew world: retrain a worker to another role (free, keeps its level, drops its post)",
                a => WithId(a[0], id => Show(Svc()?.Retrain(id, a[1]) ?? CrewResult.NotLive, $"#{id} is now a {a[1]}.")));
            registry.Register("crew list", "Crew world: the roster, payroll, beds, money and time to payday",
                _ => List());
            registry.Register("crew payday", "Crew world: settle a payday now (strikes included)",
                _ => Payday());
            // C7: playtest helpers for the crew checklist.
            registry.Register("crew money <amount>", "Crew world: add money ($, held and lifetime)",
                a => Money(a[0]));
            registry.Register("crew wear <percent>", "Crew world: set the condition (0-100) of every building that wears, to test wear and maintenance",
                a => Wear(a[0]));
            registry.Register("crew build done", "Crew world: finish every construction site now",
                _ => BuildDone());
            registry.Register("crew trucks now", "Crew world: bring every away truck in now (they arrive with an order)",
                _ => TrucksNow());
            registry.Register("crew supply now", "Crew world: bring the Ecosystem supply truck in now (it takes what Biology has in stock)",
                _ => SupplyNow());
            registry.Register("crew stage now", "Crew world: put the current Dyson Sphere stage's missing parts on the megastructure site and finish its work (the stage completes)",
                _ => StageNow());
            registry.Register("crew perf <n>", "Crew world: hire up to n workers of mixed roles at no cost and show the performance readout (frame ms avg/p95, crew ms, GC, flow-field rebuilds); 'crew perf off' hides it",
                a => Perf(a[0]));
            registry.Register("crew ecosystems <n>", "Crew world: add Ecosystems to your inventory (Biology's stock) for the supply truck",
                a => Ecosystems(a[0]));
        }

        static CrewService Svc() => CrewService.Instance;

        static string WithId(string text, System.Func<int, string> run) =>
            int.TryParse(text, out int id) ? run(id) : "Error: <id> must be a whole number (see 'crew list').";

        static string Show(CrewResult r, string ok) => r == CrewResult.Ok ? ok : $"Refused: {r}.";

        static string Hire(string role)
        {
            var s = Svc();
            if (s == null) return "Error: CrewService is not running.";
            var r = s.Hire(role, out var w);
            return r == CrewResult.Ok ? $"Hired #{w.id} {w.role} (salary ${CrewRules.Salary(s.Config, w.role, 1):0.##}/min)." : $"Refused: {r}.";
        }

        static string AssignInspected(int id)
        {
            var s = Svc();
            if (s == null) return "Error: CrewService is not running.";
            var inspector = UnityEngine.Object.FindAnyObjectByType<HUDBuildingInspectorSubController>();
            var world = World.DefaultGameObjectInjectionWorld;
            if (inspector == null || world == null || inspector.InspectedEntity == Entity.Null) return "Error: open a building in the inspector first, or give its grid cell: crew assign <id> <x> <y>.";
            var em = world.EntityManager;
            var e = inspector.InspectedEntity;
            if (!em.Exists(e) || !em.HasComponent<GridPosition>(e)) return "Error: the inspected building is gone.";
            var cell = em.GetComponentData<GridPosition>(e).Cell;
            return Show(s.Assign(id, CrewRules.PosKey(cell.x, cell.y)), $"Posted #{id} on the building at ({cell.x},{cell.y}).");
        }

        static string Money(string text)
        {
            var s = Svc();
            if (s == null) return "Error: CrewService is not running.";
            if (!double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double amount) || !(amount > 0d))
                return "Error: <amount> must be a number above 0.";
            if (!s.IsLive) return $"Refused: {CrewResult.NotLive}.";
            var r = s.DevAddMoney(amount);
            return r == CrewResult.Ok ? $"Added ${amount:0.##}; money now ${s.Money:0.##}." : $"Refused: {r}.";
        }

        static string Wear(string text)
        {
            var s = Svc();
            if (s == null) return "Error: CrewService is not running.";
            if (!float.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float pct) || pct < 0f || pct > 100f)
                return "Error: <percent> must be a number from 0 to 100.";
            int n = s.DevSetWear(pct);
            return n < 0 ? $"Refused: {CrewResult.NotLive}." : $"Set the condition of {n} building(s) to {pct:0.#}%.";
        }

        static string BuildDone()
        {
            var s = Svc();
            if (s == null) return "Error: CrewService is not running.";
            int n = s.DevFinishSites();
            return n < 0 ? $"Refused: {CrewResult.NotLive}." : $"Finished {n} construction site(s).";
        }

        static string TrucksNow()
        {
            var s = Svc();
            if (s == null) return "Error: CrewService is not running.";
            int n = s.DevBringTrucksIn();
            return n < 0 ? $"Refused: {CrewResult.NotLive}." : $"Brought in {n} away truck(s); they arrive with an order within a moment.";
        }

        static string SupplyNow()
        {
            var s = Svc();
            if (s == null) return "Error: CrewService is not running.";
            return s.DevBringSupplyIn() ? "The supply truck arrives within a moment." : "Refused: the crew world is not live, or no supply truck is on the road (it is sent once the Dyson Node recipe is unlocked and the dock runs low).";
        }

        static string StageNow()
        {
            var s = Svc();
            if (s == null) return "Error: CrewService is not running.";
            return s.DevFinishStage() ? "The current Dyson Sphere stage is up." : "Refused: the crew world is not live, no built megastructure site stands, or there is no stage to build (research Dyson Engineering, place the site and let the builders finish it).";
        }

        static string Perf(string text)
        {
            var s = Svc();
            if (s == null) return "Error: CrewService is not running.";
            if (text == "off") { CrewPerfOverlay.Hide(); return "Performance readout hidden."; }
            if (!int.TryParse(text, out int n) || n <= 0) return "Error: <n> must be a whole number above 0 (or 'off').";
            int size = s.DevPerfHire(n);
            if (size < 0) return $"Refused: {CrewResult.NotLive}.";
            CrewPerfOverlay.Show();
            return $"{size} workers on the roster. The readout is on screen ('crew perf off' hides it). Add money with 'crew money' so payday does not strike them.";
        }

        static string Ecosystems(string text)
        {
            var s = Svc();
            if (s == null) return "Error: CrewService is not running.";
            if (!int.TryParse(text, out int n) || n <= 0) return "Error: <n> must be a whole number above 0.";
            int now = s.DevAddEcosystems(n);
            return now < 0 ? $"Refused: {CrewResult.NotLive}." : $"Added {n} Ecosystem(s); you hold {now}.";
        }

        static string Payday()
        {
            var s = Svc();
            if (s == null) return "Error: CrewService is not running.";
            if (!s.ForcePayday(out var r)) return $"Refused: {CrewResult.NotLive}.";
            var sb = new StringBuilder($"Payday: paid ${r.Paid:0.##} of ${r.Payroll:0.##}; money now ${s.Money:0.##}.");
            if (r.Strikers.Count > 0) sb.Append($" On strike (newest first): #{string.Join(", #", r.Strikers)}.");
            return sb.ToString();
        }

        static string List()
        {
            var s = Svc();
            if (s == null) return "Error: CrewService is not running.";
            if (!s.IsLive) return "The crew world is not live.";
            var sb = new StringBuilder();
            sb.AppendLine($"Crew {s.Roster.Count}/{s.Beds} beds, payroll ${s.Payroll:0.##}/payday, money ${s.Money:0.##}, payday in {s.SecondsToPayday:0}s.");
            foreach (var w in s.Roster)
            {
                string post = w.postPosKey < 0 ? "no post" : $"post ({w.postPosKey / 10000},{w.postPosKey % 10000})";
                sb.AppendLine($"  #{w.id} {w.role} L{w.level}  ${CrewRules.Salary(s.Config, w.role, w.level):0.##}/min  {post}{(w.striking ? "  STRIKING" : "")}");
            }
            return sb.ToString().TrimEnd();
        }
    }
}
#endif
