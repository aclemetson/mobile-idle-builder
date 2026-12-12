using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The Codex panel (codex-panel in GameHUD.uxml) (#286, moved out of HUDController): one entry (tile icon,
    /// name, lore) for every item whose crafting recipe the player has discovered, using the same known-recipe
    /// gate as the recipe list. Rebuilt each time the panel opens. HUDController closes other panels first.
    /// #910: entries sit in the Recipes panel's item-type tabs, Elements split into its sub-tabs (<see cref="CodexMenu"/>),
    /// built in code like the Recipes bars (a rail on the left in landscape). Tabs with no entries hide; the panel
    /// opens on the last tab and sub-tab used this session.
    /// </summary>
    [RequireComponent(typeof(HUDController))]
    public class CodexPanelSubController : MonoBehaviour
    {
        VisualElement _panel;
        ScrollView    _list;
        VisualElement _tabs, _elementTabs, _subRow;

        readonly Dictionary<string, VisualElement> _pages        = new();
        readonly Dictionary<string, VisualElement> _elementPages = new();

        // This session's last choices (static: the HUD is rebuilt on a scene reload; not saved across launches).
        static string s_tab, s_elementTab;

        public void Initialize(VisualElement root)
        {
            _panel = root.Q("codex-panel");
            _list  = root.Q<ScrollView>("codex-list");
        }

        /// <summary>Shows the panel. The caller closes other panels first.</summary>
        public void Open()
        {
            BuildList();
            HUDController.SetElementVisible(_panel, true);
        }

        void EnsureTabs()
        {
            if (_tabs != null || _panel == null || _list == null) return;
            _tabs = MenuTabs.MakeTabBar(CodexMenu.Prefix, RecipeMenu.Tabs, RecipeMenu.TabLabel, tab =>
            {
                s_tab = tab;
                ShowTabs();
                _list.scrollOffset = Vector2.zero;
            });
            // Same body as the Recipes panel: tabs on top in portrait, a rail on the left in landscape (.menu-body).
            var body = new VisualElement { name = "codex-body" };
            body.AddToClassList("menu-body");
            var main = new VisualElement { name = "codex-main" };
            main.AddToClassList("menu-body__main");
            _panel.Insert(_panel.IndexOf(_list), body);
            body.Add(_tabs);
            body.Add(main);

            _elementTabs = MenuTabs.MakeTabBar(CodexMenu.ElementPrefix, RecipeMenu.ElementGroups, RecipeMenu.ElementGroupLabel, group =>
            {
                s_elementTab = group;
                ShowTabs();
                _list.scrollOffset = Vector2.zero;
            });
            _elementTabs.AddToClassList("recipes-subtabs");
            _subRow = new VisualElement { name = "codex-filter-row" };
            _subRow.AddToClassList("recipes-filter-row");
            _subRow.Add(_elementTabs);
            main.Add(_subRow);
            main.Add(_list);
        }

        void BuildList()
        {
            if (_list == null) return;
            EnsureTabs();
            _list.Clear();
            _pages.Clear();
            _elementPages.Clear();

            var recipes = RecipeDatabase.Instance?.Recipes;
            if (recipes == null) return;

            // One entry per discovered item, in recipe-database order (the order the Recipes cards use).
            var items = new List<ItemSO>();
            var seen  = new HashSet<int>();
            foreach (var recipe in recipes)
            {
                if (!(RecipeKnowledgeService.Instance?.IsKnown(recipe.id) ?? false)) continue;
                var item = recipe.output != null ? ItemDatabase.Instance?.Get(recipe.output.id) : null;
                if (item == null || !seen.Add(item.itemId)) continue;
                items.Add(item);
            }

            if (items.Count == 0)
            {
                HUDController.SetElementVisible(_tabs, false);
                HUDController.SetElementVisible(_subRow, false);
                _list.Add(new Label(Loc.Ui("Craft items to fill your codex.")));
                return;
            }
            HUDController.SetElementVisible(_tabs, true);

            var slots = CodexMenu.Partition(items, i => CodexMenu.Slot(i.category, i.atomicNumber));
            foreach (var tab in RecipeMenu.Tabs)
            {
                var page = MenuTabs.MakePage(CodexMenu.Prefix, tab, "codex-page");
                _pages[tab] = page;
                _list.Add(page);
            }
            foreach (var group in RecipeMenu.ElementGroups)
            {
                var sub = MenuTabs.MakePage(CodexMenu.ElementPrefix, group, "codex-page");
                _elementPages[group] = sub;
                _pages["elements"].Add(sub);
            }
            foreach (var kv in slots)
            {
                int slash = kv.Key.IndexOf('/');
                var page = slash < 0 ? _pages[kv.Key] : _elementPages[kv.Key.Substring(slash + 1)];
                foreach (var item in kv.Value) page.Add(MakeRow(item));
            }

            // Empty sub-pages leave, so an Elements page counts as filled only when a sub-page has entries.
            foreach (var kv in _elementPages)
                if (kv.Value.childCount == 0) kv.Value.RemoveFromHierarchy();

            s_elementTab = MenuTabs.PickTab(s_elementTab, CodexMenu.ElementGroupsWithEntries(slots), RecipeMenu.ElementGroups);
            s_tab        = MenuTabs.PickTab(s_tab, CodexMenu.TabsWithEntries(slots), RecipeMenu.Tabs);
            ShowTabs();
        }

        static VisualElement MakeRow(ItemSO item)
        {
            var row = new VisualElement();
            row.AddToClassList("codex-row");

            var icon = HudText.MakeItemIcon(item.icon, "codex-icon");
            if (icon != null) row.Add(icon);

            var infoCol = new VisualElement();
            infoCol.AddToClassList("codex-info");

            var name = new Label(item.DisplayName ?? item.symbol ?? item.id);
            name.AddToClassList("codex-name");
            infoCol.Add(name);

            if (!string.IsNullOrEmpty(item.CodexEntry))
            {
                var entry = new Label(item.CodexEntry);
                entry.AddToClassList("codex-entry");
                infoCol.Add(entry);
            }

            row.Add(infoCol);
            return row;
        }

        // Shows the chosen tab, and on Elements the chosen sub-tab; tabs and sub-tabs with no entries hide.
        void ShowTabs()
        {
            MenuTabs.ShowTab(CodexMenu.Prefix, _tabs, _pages, s_tab);
            MenuTabs.ShowTab(CodexMenu.ElementPrefix, _elementTabs, _elementPages, s_elementTab);
            HUDController.SetElementVisible(_subRow, s_tab == "elements");
        }
    }
}
