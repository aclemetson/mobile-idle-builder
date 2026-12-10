using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The building card's tabs (owner 2026-12-10, menu rethink; canvas HhAX44sTRv8vx6nHVTPmT8): Status, Recipe, Loop
    /// (a Storage's cycles, or a filter's outputs), Crew (the crew world's jobs, slots and
    /// hauling), Upgrades and Info. A tab shows only when its pane has something in it,
    /// in that fixed order; the card remembers the last tab per building type and falls back to the first tab shown.
    /// Pure, so the rules are tested without a HUD (<see cref="HUDBuildingInspectorSubController"/> draws them).
    /// </summary>
    public static class InspectorTabs
    {
        public enum Tab { Status, Recipe, Loop, Crew, Upgrades, Info }

        /// <summary>Every tab, in the order the bar shows them.</summary>
        public static readonly Tab[] Order = { Tab.Status, Tab.Recipe, Tab.Loop, Tab.Crew, Tab.Upgrades, Tab.Info };

        /// <summary>The tabs whose panes have content, in <see cref="Order"/>; Status alone when none has.</summary>
        public static List<Tab> Visible(bool status, bool recipe, bool loop, bool crew, bool upgrades, bool info)
        {
            var list = new List<Tab>(6);
            if (status)   list.Add(Tab.Status);
            if (recipe)   list.Add(Tab.Recipe);
            if (loop)     list.Add(Tab.Loop);
            if (crew)     list.Add(Tab.Crew);
            if (upgrades) list.Add(Tab.Upgrades);
            if (info)     list.Add(Tab.Info);
            if (list.Count == 0) list.Add(Tab.Status);
            return list;
        }

        /// <summary><paramref name="wanted"/> when it is shown, else the first tab shown.</summary>
        public static Tab Resolve(Tab wanted, IReadOnlyList<Tab> visible)
        {
            if (visible == null || visible.Count == 0) return Tab.Status;
            for (int i = 0; i < visible.Count; i++) if (visible[i] == wanted) return wanted;
            return visible[0];
        }

        /// <summary>The bar's label. The Loop tab is a Storage's cycles ("Loop") or a filter's outputs ("Filter").</summary>
        public static string Label(Tab tab, bool storage) => tab switch
        {
            Tab.Status   => Loc.Ui("Status"),
            Tab.Recipe   => Loc.Ui("Recipe"),
            Tab.Loop     => storage ? Loc.Ui("Loop") : Loc.Ui("Filter"),
            Tab.Crew     => Loc.Ui("Crew"),
            Tab.Upgrades => Loc.Ui("Upgrades"),
            _            => Loc.Ui("Info"),
        };

        /// <summary>The tab's icon (<see cref="GlyphIcon"/>).</summary>
        public static GlyphIcon.Kind Icon(Tab tab) => tab switch
        {
            Tab.Status   => GlyphIcon.Kind.Stats,
            Tab.Recipe   => GlyphIcon.Kind.Recipes,
            Tab.Loop     => GlyphIcon.Kind.Rotate,
            Tab.Crew     => GlyphIcon.Kind.Managers,
            Tab.Upgrades => GlyphIcon.Kind.Upgrades,
            _            => GlyphIcon.Kind.Info,
        };

        /// <summary>
        /// The last tab picked per building type, for this session: opening another Roaster shows the tab you left the
        /// last one on. A building type with no pick opens on Status.
        /// </summary>
        public sealed class Memory
        {
            readonly Dictionary<string, Tab> _byType = new();

            public Tab Get(string buildingId) =>
                buildingId != null && _byType.TryGetValue(buildingId, out var t) ? t : Tab.Status;

            public void Set(string buildingId, Tab tab)
            {
                if (buildingId != null) _byType[buildingId] = tab;
            }
        }
    }
}
