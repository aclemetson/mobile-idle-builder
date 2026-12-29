using System;
using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>
    /// When the crew world's lab asks transporters for research goods (C5b). The numbers are what the save keeps in
    /// <see cref="CurrentRunData.crewLabMode"/>; Auto is 0 so an older save loads on Auto.
    /// </summary>
    public enum CrewLabMode
    {
        Auto = 0,   // haul a research's goods once money >= crew_goods_start_at x its money cost + 2 paydays
        Now  = 1,   // always haul
        Hold = 2,   // never haul
    }

    /// <summary>What the lab still wants of one item, for one available research: the board's lab need.</summary>
    public struct CrewLabWant
    {
        public int  Item;        // ECS item id
        public int  Remaining;   // required - delivered
        public long MoneyCost;   // the research's price in $, for the Auto rule
    }

    /// <summary>
    /// The crew research goods hauled to the lab (C5b; docs/agents/tasks/archive/crew-c5b-research-goods.md), as pure rules over the same
    /// delivery progress the Physics research packs use (<see cref="ResearchDeliveries"/>). The lab asks for the goods of every crew
    /// research that is <b>available</b> (prerequisites met, not owned, not running) and whose deliveries are not all in. It mirrors
    /// <c>EngSim.DeliverGoods</c> and the <c>PrioLab</c> need of its job board.
    /// </summary>
    public static class CrewLab
    {
        /// <summary>Paydays of payroll the Auto rule keeps in reserve (EngSim's 2).</summary>
        public const int ReservePaydays = 2;

        /// <summary>Whether the lab asks for goods now: Now always, Hold never, Auto once money covers the start share plus the reserve.</summary>
        public static bool Allows(CrewLabMode mode, double money, double moneyCost, double payroll, float startAt)
        {
            if (mode == CrewLabMode.Hold) return false;
            if (mode == CrewLabMode.Now) return true;
            return money >= startAt * moneyCost + ReservePaydays * payroll;
        }

        /// <summary>The number the save keeps, clamped to a real mode (an unknown number reads as Auto).</summary>
        public static CrewLabMode ModeFrom(int saved) => saved == (int)CrewLabMode.Now ? CrewLabMode.Now : saved == (int)CrewLabMode.Hold ? CrewLabMode.Hold : CrewLabMode.Auto;

        /// <summary>True for a crew research that can be worked on now: prerequisites met, not owned, not in a lab.</summary>
        public static bool IsAvailable(ResearchSO r, Func<string, bool> isUnlocked, Func<string, bool> isActive)
        {
            if (r == null || !ResearchService.IsCrewResearch(r)) return false;
            if (isUnlocked != null && isUnlocked(r.id)) return false;
            if (isActive != null && isActive(r.id)) return false;
            if (r.prerequisites != null)
                foreach (var p in r.prerequisites)
                    if (p != null && !(isUnlocked != null && isUnlocked(p.id))) return false;
            return true;
        }

        /// <summary>The available crew research that still has deliveries to make, in data order.</summary>
        public static List<ResearchSO> Wanted(IEnumerable<ResearchSO> all, SaveData save, Func<string, bool> isUnlocked, Func<string, bool> isActive)
        {
            var list = new List<ResearchSO>();
            if (all == null) return list;
            foreach (var r in all)
                if (ResearchDeliveries.Needs(r) && IsAvailable(r, isUnlocked, isActive) && !ResearchDeliveries.IsDone(save, r)) list.Add(r);
            return list;
        }

        /// <summary>The lab's wants: one per item still missing for the <paramref name="wanted"/> research, with that research's price.</summary>
        public static List<CrewLabWant> Wants(IEnumerable<ResearchSO> wanted, SaveData save, Func<ResearchSO, long> moneyCost)
        {
            var list = new List<CrewLabWant>();
            if (wanted == null) return list;
            foreach (var r in wanted)
            {
                var seen = new HashSet<int>();
                foreach (var d in r.deliveries)
                {
                    if (d.item == null || !seen.Add(d.item.itemId)) continue;
                    int left = ResearchDeliveries.Required(r, d.item.itemId) - ResearchDeliveries.Delivered(save, r, d.item.itemId);
                    if (left > 0) list.Add(new CrewLabWant { Item = d.item.itemId, Remaining = left, MoneyCost = moneyCost != null ? moneyCost(r) : r.moneyCost });
                }
            }
            return list;
        }

        /// <summary>
        /// A transporter's drop at the lab: credits <paramref name="quantity"/> of <paramref name="itemId"/> to the available crew research
        /// that still needs it, through the same <see cref="ResearchDeliveries.Credit"/> a Demon batch uses for a Physics pack. What a
        /// research no longer needs is not kept (the pack code ignores it too). Returns how many counted.
        /// </summary>
        public static long Drop(SaveData save, IEnumerable<ResearchSO> all, Func<string, bool> isUnlocked, Func<string, bool> isActive,
                                int itemId, long quantity)
        {
            if (save == null || all == null || quantity <= 0) return 0;
            var wanted = Wanted(all, save, isUnlocked, isActive);
            return ResearchDeliveries.Credit(save, wanted, isUnlocked, WorldGate.Engineering, itemId, quantity);
        }

        // ── Words ────────────────────────────────────────────────────────────

        public static string ModeName(CrewLabMode m) => m switch
        {
            CrewLabMode.Now  => Loc.Ui("Now"),
            CrewLabMode.Hold => Loc.Ui("Hold"),
            _                => Loc.Ui("Auto"),
        };

        /// <summary>The one-line explanation under the toggle.</summary>
        public static string ModeNote(CrewLabMode m, float startAt) => m switch
        {
            CrewLabMode.Now  => Loc.Ui("Transporters bring the goods at once."),
            CrewLabMode.Hold => Loc.Ui("Transporters bring no goods to the lab."),
            _                => Loc.Ui("Transporters bring the goods once you hold {0}% of the research price plus two paydays.", (int)Math.Round(startAt * 100f)),
        };

        /// <summary>The lab's need line: "Hematite 40/168".</summary>
        public static string ProgressText(string itemName, int delivered, int required) =>
            Loc.Ui("{0} {1}/{2}", itemName, Math.Min(required, delivered), required);
    }
}
