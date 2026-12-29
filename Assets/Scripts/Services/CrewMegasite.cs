using System;
using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>One line of a stage's bill: <see cref="Qty"/> of the item with the string id <see cref="Item"/>.</summary>
    public struct CrewPart
    {
        public string Item;
        public int    Qty;
    }

    /// <summary>
    /// The crew world's Dyson Sphere site (C11d), saved in <c>currentRun.crewMegasite</c>: the parts hauled to the megastructure site (they are
    /// held here, not in a building buffer, because buffers are not saved) and the builder-seconds left on the stage being put up. Run-scoped: a
    /// prestige rebuilds the run, so the site starts empty again (the completed stages themselves survive, in <see cref="MegastructureService"/>).
    /// <see cref="workLeft"/> only counts for the stage <see cref="stage"/>; anything else (0, an older save, a stage that moved on) means a full stage.
    /// </summary>
    [Serializable]
    public class CrewMegasiteSaveData
    {
        public List<string> items = new();   // item string ids
        public List<int>    qty   = new();   // how many of each are on site
        public int          stage;           // the stage index workLeft belongs to
        public float        workLeft;        // builder-seconds left on that stage; 0 = not started
    }

    /// <summary>
    /// The crew world's Dyson Sphere rules (C11d; docs/agents/tasks/archive/crew-c11d-megastructure-site.md) as plain static functions, no Unity,
    /// unit-tested. They mirror the crew sim's <c>EngSim</c> (<c>SphereNeed</c>, <c>OutLimit</c>, <c>StageReady</c>, <c>MegaSite</c>):
    /// <list type="bullet">
    /// <item><b>Needs.</b> The site wants the <i>current</i> stage's parts, less what it holds (<see cref="Remaining"/>) and what is on the way
    /// (the job board subtracts that), at <see cref="CrewJobBoard.PrioSite"/>.</item>
    /// <item><b>Holds.</b> Every part any remaining stage needs, less what the site holds, is never ordered or spot-sold (<see cref="Hold"/>); a
    /// building making one stops at <c>crew_out_cap</c> + that (<see cref="OutputLimit"/>).</item>
    /// <item><b>Stage work.</b> With every part on site, builders at the entrance remove dt x level of <c>crew_stage_build_work</c>
    /// (<see cref="CrewBuild.WorkDone"/>); at 0 the stage completes (<see cref="Complete"/>), and <see cref="MegastructureService"/> grants it.</item>
    /// </list>
    /// </summary>
    public static class CrewMegasite
    {
        public const string SiteId = "megastructure_site";

        // ── The parts on site (the save) ─────────────────────────────────────

        /// <summary>How many of <paramref name="item"/> the site holds.</summary>
        public static int Held(CrewMegasiteSaveData s, string item)
        {
            if (s?.items == null || string.IsNullOrEmpty(item)) return 0;
            for (int i = 0; i < s.items.Count && i < s.qty.Count; i++) if (s.items[i] == item) return s.qty[i];
            return 0;
        }

        /// <summary>Adds parts to the site.</summary>
        public static void Add(CrewMegasiteSaveData s, string item, int qty)
        {
            if (s == null || string.IsNullOrEmpty(item) || qty <= 0) return;
            s.items ??= new List<string>();
            s.qty   ??= new List<int>();
            while (s.qty.Count < s.items.Count) s.qty.Add(0);
            for (int i = 0; i < s.items.Count; i++) if (s.items[i] == item) { s.qty[i] += qty; return; }
            s.items.Add(item);
            s.qty.Add(qty);
        }

        /// <summary>Takes parts from the site (never below 0); an item that reaches 0 is dropped from the list.</summary>
        public static void Take(CrewMegasiteSaveData s, string item, int qty)
        {
            if (s?.items == null || qty <= 0) return;
            for (int i = 0; i < s.items.Count && i < s.qty.Count; i++)
            {
                if (s.items[i] != item) continue;
                s.qty[i] = Math.Max(0, s.qty[i] - qty);
                if (s.qty[i] == 0) { s.items.RemoveAt(i); s.qty.RemoveAt(i); }
                return;
            }
        }

        // ── Needs, holds, limit ──────────────────────────────────────────────

        /// <summary>
        /// The parts <paramref name="item"/> still to be made for the sphere: every remaining stage's cost of it (from <paramref name="stage"/> on),
        /// less the <paramref name="held"/> the site already has (EngSim <c>SphereNeed</c>). 0 once every stage is done or the stage is unknown.
        /// </summary>
        public static int Hold(IReadOnlyList<IReadOnlyList<CrewPart>> stages, int stage, int held, string item)
        {
            if (stages == null || stage < 0 || stage >= stages.Count || string.IsNullOrEmpty(item)) return 0;
            int n = 0;
            for (int i = stage; i < stages.Count; i++)
                if (stages[i] != null) foreach (var p in stages[i]) if (p.Item == item) n += p.Qty;
            return Math.Max(0, n - held);
        }

        /// <summary>
        /// What the current stage still lacks at the site: each part's quantity less what the site holds (only the parts above 0). The job
        /// board subtracts what is already on its way.
        /// </summary>
        public static List<CrewPart> Remaining(IReadOnlyList<CrewPart> current, Func<string, int> held)
        {
            var list = new List<CrewPart>();
            if (current == null) return list;
            foreach (var p in current)
            {
                int left = p.Qty - (held != null ? held(p.Item) : 0);
                if (left > 0) list.Add(new CrewPart { Item = p.Item, Qty = left });
            }
            return list;
        }

        /// <summary>
        /// The output stock a building making a sphere part stops at: <c>crew_out_cap</c> plus the parts still needed (EngSim <c>OutLimit</c>),
        /// never below the building's own capacity <paramref name="normal"/>. Any other output keeps <paramref name="normal"/>.
        /// </summary>
        public static int OutputLimit(CrewConfig cfg, int hold, int normal) =>
            hold > 0 ? Math.Max(normal, Math.Max(0, cfg.OutCap) + hold) : normal;

        // ── The stage ────────────────────────────────────────────────────────

        /// <summary>True when the site is built and holds every part of the current stage (EngSim <c>StageReady</c>).</summary>
        public static bool Ready(IReadOnlyList<CrewPart> current, Func<string, int> held, bool siteBuilt)
        {
            if (!siteBuilt || current == null || current.Count == 0) return false;
            foreach (var p in current) if ((held != null ? held(p.Item) : 0) < p.Qty) return false;
            return true;
        }

        /// <summary>The builder-seconds left on <paramref name="stage"/>: the saved figure while it belongs to this stage, else a full stage.</summary>
        public static float WorkLeft(CrewConfig cfg, CrewMegasiteSaveData s, int stage) =>
            s != null && s.stage == stage && s.workLeft > 0f ? s.workLeft : Math.Max(1f, cfg.StageBuildWork);

        /// <summary>Saves the work left on <paramref name="stage"/>.</summary>
        public static void SetWork(CrewMegasiteSaveData s, int stage, float workLeft)
        {
            if (s == null) return;
            s.stage = stage;
            s.workLeft = Math.Max(0f, workLeft);
        }

        /// <summary>The share of the stage that is up, 0 to 1 (a stage with no work left is up).</summary>
        public static float Fraction(CrewConfig cfg, float workLeft) => CrewBuild.Fraction(workLeft, Math.Max(1f, Math.Max(cfg.StageBuildWork, workLeft)));

        /// <summary>The percentage shown, 0 to 100, rounded down so "100%" means finished.</summary>
        public static int Percent(CrewConfig cfg, float workLeft) => CrewBuild.Percent(workLeft, Math.Max(1f, Math.Max(cfg.StageBuildWork, workLeft)));

        /// <summary>
        /// Spends the stage's parts and starts the next stage's work (EngSim <c>MegaSite</c>): each part's quantity is taken from the site,
        /// <paramref name="nextStage"/> becomes the saved stage and its work is a full stage again. Parts above the bill stay.
        /// </summary>
        public static void Complete(CrewMegasiteSaveData s, IReadOnlyList<CrewPart> current, int nextStage)
        {
            if (s == null) return;
            if (current != null) foreach (var p in current) Take(s, p.Item, p.Qty);
            s.stage = nextStage;
            s.workLeft = 0f;
        }

        /// <summary>
        /// True when the site can't be moved or demolished: once a stage is up (the completed stages are the megastructure's, they outlive a prestige).
        /// </summary>
        public static bool Locked(string buildingId, int completedStages) => buildingId == SiteId && completedStages > 0;

        /// <summary>True when a second site may not be placed: the world has one (a site that is still being built counts).</summary>
        public static bool BlocksSecond(bool onePerWorld, int placed) => onePerWorld && placed > 0;
    }
}
