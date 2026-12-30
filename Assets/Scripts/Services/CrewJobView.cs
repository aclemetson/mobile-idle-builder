using System;
using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>One transporter as the Jobs view sees it: its number, whether it has a haul and where that haul stands.</summary>
    public struct CrewViewWorker
    {
        public int  Number;        // 1-based, in worker id order
        public bool HasHaul;
        public bool Carrying;      // false: walking to the pickup
        public bool Confused;
        public int  Source, Dest;  // building anchor keys
        public int  Item;          // ECS item id
        public int  Qty;           // what it carries, or is to pick up
    }

    /// <summary>
    /// The Jobs section of the Crew panel (C4c), as a pure view-model so it is tested without a UI: the summary line, the open
    /// needs in board order (cap <see cref="MaxWaiting"/>, then "+N more") and the hauls under way. The UI only renders it.
    /// </summary>
    public static class CrewJobView
    {
        public const int MaxWaiting = 20;

        public sealed class WaitingRow
        {
            public int Building, Item;
            public string BuildingName, ItemName;
            public CrewPriority Priority;
            public int Wanted, OnTheWay;
            /// <summary>C5a: a waiting truck's order at the dock (shown with a truck badge instead of a priority).</summary>
            public bool IsOrder;
            /// <summary>C5b: research goods wanted at the lab (shown with a lab badge).</summary>
            public bool IsLab;
            /// <summary>C11d: a Dyson Sphere part wanted at the megastructure site (shown with a Sphere badge).</summary>
            public bool IsSite;
            /// <summary>C6a: coal wanted at a power plant (shown with a coal badge).</summary>
            public bool IsCoal;
            /// <summary>C7: the building needs the item hot and no furnace is near enough for a level-1 transporter to arrive hot.</summary>
            public bool TooFar;
            public string Text => TooFar
                ? Loc.Ui("{0}: wants {1}, {2} on the way (too far to arrive hot)", ItemName, Wanted, OnTheWay)
                : Loc.Ui("{0}: wants {1}, {2} on the way", ItemName, Wanted, OnTheWay);
            public string TruckBadge => Loc.Ui("Truck");
            public string LabBadge => Loc.Ui("Lab");
            public string CoalBadge => Loc.Ui("Coal");
            public string SiteBadge => Loc.Ui("Sphere");
        }

        public sealed class MovingRow
        {
            public int Number, Item, Qty;
            public string ItemName, FromName, ToName;
            public bool Confused, Carrying;
            /// <summary>"to pickup", "delivering", or "?" when Confused.</summary>
            public string PhaseText => Confused ? "?" : Carrying ? Loc.Ui("delivering") : Loc.Ui("to pickup");
            public string RouteText => Loc.Ui("{0} > {1}", FromName, ToName);
        }

        public sealed class Model
        {
            public int Transporters, Busy, Idle, JobsWaiting;
            public bool HireMore;
            public string Summary = "";
            public string HireMoreText = "";
            public readonly List<WaitingRow> Waiting = new List<WaitingRow>();
            public int WaitingMore;     // open needs past the cap
            public readonly List<MovingRow> Moving = new List<MovingRow>();
            public string MoreText => WaitingMore > 0 ? Loc.Ui("+{0} more", WaitingMore) : "";

            /// <summary>Everything the Jobs tab shows, so it rebuilds its cards only when this changes.</summary>
            public string Key()
            {
                var sb = new System.Text.StringBuilder();
                sb.Append(Loc.Language).Append('|').Append(Summary).Append('|').Append(HireMore ? HireMoreText : "").Append('|').Append(JobsWaiting).Append('|').Append(WaitingMore);
                foreach (var r in Waiting)
                    sb.Append('|').Append(r.Building).Append(',').Append(r.BuildingName).Append(',').Append(r.Item).Append(',').Append((int)r.Priority).Append(',').Append(r.Wanted).Append(',').Append(r.OnTheWay)
                      .Append(r.IsOrder ? 'o' : '-').Append(r.IsLab ? 'l' : '-').Append(r.IsSite ? 's' : '-').Append(r.IsCoal ? 'c' : '-').Append(r.TooFar ? 'f' : '-');
                sb.Append("||");
                foreach (var r in Moving)
                    sb.Append('|').Append(r.Number).Append(',').Append(r.Item).Append(',').Append(r.Qty).Append(',').Append(r.FromName).Append('>').Append(r.ToName).Append(r.Confused ? '?' : r.Carrying ? 'd' : 'p');
                return sb.ToString();
            }
        }

        /// <summary>
        /// Builds the view from the board snapshot (with its reservations set), the transporters and two name lookups.
        /// </summary>
        public static Model Build(IReadOnlyList<CrewBoardBuilding> buildings, CrewConfig cfg, IReadOnlyList<CrewViewWorker> workers,
                                  Func<int, string> buildingName, Func<int, string> itemName, Func<int, int, int, int, int> dist = null)
        {
            var m = new Model();
            buildingName ??= k => "";
            itemName ??= k => "";

            if (workers != null)
            {
                m.Transporters = workers.Count;
                foreach (var w in workers)
                {
                    if (w.HasHaul)
                    {
                        m.Busy++;
                        m.Moving.Add(new MovingRow
                        {
                            Number = w.Number, Item = w.Item, Qty = w.Qty, ItemName = itemName(w.Item),
                            FromName = buildingName(w.Source), ToName = buildingName(w.Dest),
                            Confused = w.Confused, Carrying = w.Carrying,
                        });
                    }
                }
                m.Moving.Sort((a, b) => a.Number.CompareTo(b.Number));
            }
            m.Idle = m.Transporters - m.Busy;

            var needs = CrewJobBoard.OpenNeeds(buildings, cfg ?? CrewConfig.Default, dist);
            m.JobsWaiting = needs.Count;
            for (int i = 0; i < needs.Count; i++)
            {
                if (i >= MaxWaiting) { m.WaitingMore = needs.Count - MaxWaiting; break; }
                var n = needs[i];
                m.Waiting.Add(new WaitingRow
                {
                    Building = n.Dest.Key, BuildingName = buildingName(n.Dest.Key), Priority = n.Dest.EffectivePriority,
                    Item = n.Item, ItemName = itemName(n.Item), Wanted = n.Wanted, OnTheWay = n.OnTheWay, IsOrder = n.IsOrder, IsLab = n.IsLab, IsSite = n.IsSite, IsCoal = n.IsCoal, TooFar = n.TooFar,
                });
            }

            m.Summary = m.Transporters == 1
                ? Loc.Ui("{0} transporter: {1} busy, {2} idle. {3} jobs waiting.", m.Transporters, m.Busy, m.Idle, m.JobsWaiting)
                : Loc.Ui("{0} transporters: {1} busy, {2} idle. {3} jobs waiting.", m.Transporters, m.Busy, m.Idle, m.JobsWaiting);
            m.HireMore = m.JobsWaiting > 0 && m.Idle == 0;
            m.HireMoreText = m.HireMore ? Loc.Ui("Hire more transporters to keep up.") : "";
            return m;
        }
    }
}
