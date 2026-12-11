using System;
using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Codex layout (#910): the Recipes panel's item-type tabs (<see cref="RecipeMenu.Tabs"/>) with the Elements
    /// sub-tabs (<see cref="RecipeMenu.ElementGroups"/>), so the two panels read as one system. Pure helpers live
    /// here; CodexPanelSubController builds the rows. No second copy of the category -> tab mapping: it is
    /// <see cref="RecipeMenu.TabOf"/> and <see cref="RecipeMenu.ElementGroupOf"/>.
    /// </summary>
    public static class CodexMenu
    {
        /// <summary>Tab buttons "codex-tab-{tab}", pages "codex-page-{tab}" (<see cref="MenuTabs"/>).</summary>
        public const string Prefix = "codex";

        /// <summary>Elements sub-tab buttons "codex-el-tab-{group}", pages "codex-el-page-{group}".</summary>
        public const string ElementPrefix = "codex-el";

        /// <summary>The tab an entry goes in, and on Elements its sub-tab (null on every other tab).</summary>
        public static (string tab, string sub) Slot(ItemCategory? category, int atomicNumber)
        {
            string tab = RecipeMenu.TabOf(category);
            return (tab, tab == "elements" ? RecipeMenu.ElementGroupOf(atomicNumber) : null);
        }

        /// <summary>
        /// Sorts <paramref name="entries"/> into their tab (and Elements sub-tab), keeping their order inside each:
        /// every entry lands in exactly one slot. Keys are the tab, or "elements/{group}" for an element.
        /// </summary>
        public static Dictionary<string, List<T>> Partition<T>(IEnumerable<T> entries, Func<T, (string tab, string sub)> slotOf)
        {
            var slots = new Dictionary<string, List<T>>();
            if (entries == null || slotOf == null) return slots;
            foreach (var e in entries)
            {
                string key = Key(slotOf(e));
                if (!slots.TryGetValue(key, out var list)) slots[key] = list = new List<T>();
                list.Add(e);
            }
            return slots;
        }

        /// <summary>The <see cref="Partition{T}"/> key for a slot.</summary>
        public static string Key((string tab, string sub) slot) =>
            string.IsNullOrEmpty(slot.sub) ? slot.tab : slot.tab + "/" + slot.sub;

        /// <summary>The tabs that have at least one entry (an Elements sub-tab with entries fills Elements).</summary>
        public static HashSet<string> TabsWithEntries<T>(Dictionary<string, List<T>> slots)
        {
            var tabs = new HashSet<string>();
            if (slots == null) return tabs;
            foreach (var kv in slots)
            {
                if (kv.Value == null || kv.Value.Count == 0) continue;
                int slash = kv.Key.IndexOf('/');
                tabs.Add(slash < 0 ? kv.Key : kv.Key.Substring(0, slash));
            }
            return tabs;
        }

        /// <summary>The Elements sub-tabs that have at least one entry.</summary>
        public static HashSet<string> ElementGroupsWithEntries<T>(Dictionary<string, List<T>> slots)
        {
            var groups = new HashSet<string>();
            if (slots == null) return groups;
            foreach (var g in RecipeMenu.ElementGroups)
                if (slots.TryGetValue("elements/" + g, out var list) && list.Count > 0) groups.Add(g);
            return groups;
        }
    }
}
