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
            registry.Register("crew hire <role>", "Crew world: hire a worker (miner, smelter or forger)",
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
