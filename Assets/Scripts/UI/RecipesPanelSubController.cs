using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The Recipes panel (recipe-panel in GameHUD.uxml) (#286, moved out of HUDController): item-type tabs over a
    /// grid of cards three a row that scrolls down, laid out like the Builder's (BuilderGrid, #812; a sideways row
    /// before, #488), one card per output item with its chosen method and the
    /// x1/x5/x10/Max craft buttons, the method drop-up, and the craft-queue strip floating over the panel bottom.
    /// HUDController still owns the drawer (closes other panels before <see cref="Open"/>, raises
    /// OnRecipePanelOpened for the tutorial) and the shared recipe text helpers (BuildIngredientsUI,
    /// WorthEachText, EscapeBonusText, ResearchLockText). Services are read live from the HUD (a scene reload
    /// leaves the serialized copies as doomed duplicates). Sibling MonoBehaviour on the HUD GameObject.
    /// The tabs sit with the cards in a <c>menu-body</c> like the Builder's (a rail on the left in landscape, owner 2026-12-10). In the
    /// Engineering world the panel follows <see cref="CrewRecipeMenu"/>: chain tabs, $ worth, mined ores, no craft buttons or queue.
    /// </summary>
    [RequireComponent(typeof(HUDController))]
    public class RecipesPanelSubController : MonoBehaviour
    {
        const string TabPref        = "recipes_tab";
        const string ElementTabPref = "recipes_element_tab";
        const string HideLockedPref = "recipes_hide_locked";
        const int CraftMax = -1;
        static readonly int[] CraftQuantities = { 1, 5, 10, CraftMax };

        HUDController _hud;
        VisualElement _panel;
        ScrollView    _list;
        VisualElement _tabs;
        readonly Dictionary<string, VisualElement> _pages = new();
        string _tab;
        bool   _crew;   // the Engineering world is live: CrewRecipeMenu's tabs and cards
        static readonly string[] AllTabs = Concat(RecipeMenu.Tabs, CrewRecipeMenu.Tabs);

        static string[] Concat(string[] a, string[] b)
        {
            var all = new string[a.Length + b.Length];
            a.CopyTo(all, 0);
            b.CopyTo(all, a.Length);
            return all;
        }

        static string AnyTabLabel(string tab) => Array.IndexOf(CrewRecipeMenu.Tabs, tab) >= 0 ? CrewRecipeMenu.TabLabel(tab) : RecipeMenu.TabLabel(tab);
        // The Elements tab's sub-tabs (RecipeMenu.ElementGroups): a second bar under the main one, shown on Elements.
        VisualElement _filterRow, _elementTabs;
        readonly Dictionary<string, VisualElement> _elementPages = new();
        string _elementTab;
        Toggle _hideLocked;
        string _openDropUp;   // output id of the card whose method drop-up is open
        float  _gridWidth;    // viewport width the grid was last laid out for
        bool   _dropUpScrolled;

        CraftQueueView     _queueView;
        ManualCraftService _queueSource;   // the service the strip and QueueChanged are bound to

        // Session-only memory of which method the player last picked per output item.
        readonly Dictionary<string, string> _methodChoice = new();
        Dictionary<string, string> _buildingNames, _researchNames;
        Dictionary<string, BuildingSO> _buildingsById;

        ManualCraftService Craft    => _hud != null ? _hud.Craft : null;
        ResearchService    Research => _hud != null ? _hud.Research : null;

        public bool IsOpen => _panel != null && !_panel.ClassListContains("hidden");

        public void Initialize(VisualElement root, HUDController hud)
        {
            _hud   = hud;
            _panel = root.Q("recipe-panel");
            _list  = root.Q<ScrollView>("recipe-list");
        }

        /// <summary>
        /// Creates the craft-queue strip for <paramref name="craft"/> and follows its queue. It floats over the
        /// bottom of the panel (added last so it draws and picks on top) instead of sitting above the list: above
        /// it, every show/hide shoved the rows ~230px, so a quick second tap on a 1s Proton landed on a label.
        /// </summary>
        public void AttachCraftService(ManualCraftService craft)
        {
            DetachCraftService();
            if (craft == null) return;
            _queueSource = craft;
            _queueView   = new CraftQueueView(craft);
            (_panel ?? _list?.parent)?.Add(_queueView.Root);   // floats over the panel's bottom, outside the tabs' body
            _queueView.Root.RegisterCallback<GeometryChangedEvent>(_ => UpdateListClearance());
            craft.QueueChanged += OnQueueChanged;
        }

        public void DetachCraftService()
        {
            if (_queueSource != null) _queueSource.QueueChanged -= OnQueueChanged;
            _queueSource = null;
            _queueView?.Root.RemoveFromHierarchy();
            _queueView = null;
        }

        /// <summary>Per-frame: the queue strip's countdowns while the panel is open.</summary>
        public void Tick(DateTime now)
        {
            if (_queueView != null && IsOpen) _queueView.Tick(now);
        }

        /// <summary>Shows the panel. The caller closes other panels first.</summary>
        public void Open()
        {
            BuildList();
            HUDController.SetElementVisible(_panel, true);
        }

        /// <summary>Rebuilds an open panel (a research taught new recipes).</summary>
        public void RefreshIfOpen()
        {
            if (IsOpen) BuildList();
        }

        void EnsureTabs()
        {
            if (_tabs != null || _panel == null || _list == null) return;
            _tab  = PlayerPrefs.GetString(TabPref, null);
            // Both worlds' tabs in one bar: a tab with no cards hides, so each world shows only its own.
            _tabs = MenuTabs.MakeTabBar(RecipeMenu.Prefix, AllTabs, AnyTabLabel, tab =>
            {
                _tab        = tab;
                _openDropUp = null;
                PlayerPrefs.SetString(TabPref, tab);
                ShowTabs();
                _list.scrollOffset = Vector2.zero;
            });
            // The tabs and the cards share a body like the Builder's (owner 2026-12-10): tabs on top in portrait, a rail on the left in
            // landscape (GameHUD.uss .menu-body). The filter row and the list stack in the body's main column.
            var body = new VisualElement { name = "recipes-body" };
            body.AddToClassList("menu-body");
            var main = new VisualElement { name = "recipes-main" };
            main.AddToClassList("menu-body__main");
            _panel.Insert(_panel.IndexOf(_list), body);
            body.Add(_tabs);
            body.Add(main);

            // Second row: the Elements sub-tabs (only on Elements) and the "Hide locked" switch (every tab).
            _elementTab  = PlayerPrefs.GetString(ElementTabPref, null);
            _elementTabs = MenuTabs.MakeTabBar(RecipeMenu.ElementPrefix, RecipeMenu.ElementGroups,
                RecipeMenu.ElementGroupLabel, group =>
                {
                    _elementTab = group;
                    _openDropUp = null;
                    PlayerPrefs.SetString(ElementTabPref, group);
                    ShowTabs();
                    _list.scrollOffset = Vector2.zero;
                });
            _elementTabs.AddToClassList("recipes-subtabs");
            _hideLocked = new Toggle(Loc.Ui("Hide locked")) { name = "recipes-hide-locked" };
            _hideLocked.AddToClassList("settings-toggle");
            _hideLocked.AddToClassList("recipes-hide-locked");
            _hideLocked.SetValueWithoutNotify(PlayerPrefs.GetInt(HideLockedPref, 1) == 1);
            _hideLocked.RegisterValueChangedCallback(e =>
            {
                PlayerPrefs.SetInt(HideLockedPref, e.newValue ? 1 : 0);
                _openDropUp = null;
                BuildList();
            });
            void Relabel()
            {
                if (_hideLocked.panel == null) { Loc.Changed -= Relabel; return; }
                _hideLocked.label = Loc.Ui("Hide locked");
            }
            Loc.Changed += Relabel;
            _filterRow = new VisualElement { name = "recipes-filter-row" };
            _filterRow.AddToClassList("recipes-filter-row");
            _filterRow.Add(_elementTabs);
            _filterRow.Add(_hideLocked);
            main.Add(_filterRow);
            main.Add(_list);
            // Three cards a row, scrolling down like the Builder (#812). Re-laid out whenever the viewport changes
            // size, including when the vertical scroller appears and takes its strip (#775).
            _list.mode = ScrollViewMode.Vertical;
            _list.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            _list.verticalScrollerVisibility   = ScrollerVisibility.Auto;
            _list.AddToClassList("recipe-cards");
            _list.contentViewport.RegisterCallback<GeometryChangedEvent>(_ => LayOutGrid(force: false));
        }

        // Card widths, gaps and side padding for the viewport width. Elements holds its cards one level down, in
        // the sub-pages, so the grid goes on those; the Elements page itself only stacks them.
        void LayOutGrid(bool force)
        {
            if (_list == null) return;
            float width = _list.contentViewport.resolvedStyle.width;
            if (float.IsNaN(width) || width <= 0f)
            {
                // Not laid out yet (BuildList runs before Open shows the panel): the geometry event follows. Forget
                // the last width, or that event brings back the same width, is skipped, and the new cards keep their
                // stylesheet width, which wraps every row to two.
                _gridWidth = float.NaN;
                return;
            }
            if (!force && Mathf.Approximately(width, _gridWidth)) return;
            _gridWidth = width;
            var layout = BuilderGrid.For(width, RecipeMenu.CardWidth);
            _list.EnableInClassList("recipe-cards--narrow", layout.TileWidth < RecipeMenu.NarrowCardWidth);
            foreach (var kv in _pages)
                if (kv.Key != "elements") BuilderGrid.Apply(kv.Value, layout);
            foreach (var sub in _elementPages.Values) BuilderGrid.Apply(sub, layout);
        }

        void BuildList()
        {
            if (_list == null) return;
            EnsureTabs();
            _list.Clear();
            _pages.Clear();
            _elementPages.Clear();
            _crew = WorldGate.ActiveWorldId() == WorldGate.Engineering;
            ShowQueue();

            var inventoryCounts = Craft?.GetInventoryCounts() ?? new Dictionary<int, int>();

            var recipes = RecipeDatabase.Instance?.Recipes;
            if (recipes == null) return;
            if (recipes.Count == 0)
            {
                _list.Add(new Label(Loc.Ui("No recipes available.")));
                return;
            }

            foreach (var tab in AllTabs)
            {
                var page = MenuTabs.MakePage(RecipeMenu.Prefix, tab, "builder-page");
                _pages[tab] = page;
                _list.Add(page);
            }
            // Elements holds one sub-page per group; only the chosen one shows. The Elements page only stacks them
            // (a column, no side padding), so a sub-page is as wide as the viewport the grid is worked out for.
            // As a wrapping row like the other pages, it stretched its sub-page and every card grew ~1800px tall.
            _pages["elements"].AddToClassList("recipes-elements-host");
            _pages["elements"].style.paddingLeft  = 0;
            _pages["elements"].style.paddingRight = 0;
            foreach (var group in RecipeMenu.ElementGroups)
            {
                var sub = MenuTabs.MakePage(RecipeMenu.ElementPrefix, group, "builder-page");
                sub.AddToClassList("recipes-element-page");
                _elementPages[group] = sub;
                _pages["elements"].Add(sub);
            }
            bool hideLocked = _hideLocked == null || _hideLocked.value;

            // One card per output item (#336): hide recipes the player has never unlocked or that are made in
            // another world (Chemistry's molecules stay out of the Physics list), then group the rest.
            var ws = WorldService.Instance;
            string activeWorldId = ws?.GetWorld(ws.ActiveIndex)?.id;
            var known = new List<RecipeJson>();
            foreach (var recipe in recipes)
                if ((RecipeKnowledgeService.Instance?.IsKnown(recipe.id) ?? false)
                    && WorldGate.RecipeInWorld(recipe.crafted_in, BuildingById, activeWorldId))
                    known.Add(recipe);

            (VisualElement card, Button toggle, VisualElement menu) dropUp = default;
            foreach (var group in RecipeGrouping.Group(known))
            {
                var chosen = RecipeGrouping.PickMethod(group,
                    _methodChoice.TryGetValue(group.outputId, out var rid) ? rid : null,
                    m => !IsLocked(m));
                bool anyUnlocked = false;
                foreach (var m in group.methods) if (!IsLocked(m)) { anyUnlocked = true; break; }
                if (!RecipeMenu.ShowCard(anyUnlocked, hideLocked)) continue;

                var outputItem = ItemDatabase.Instance?.Get(group.outputId);
                string tab = _crew
                    ? CrewRecipeMenu.TabOf(CrewItems.Depth(group.outputId), outputItem != null ? outputItem.category : (ItemCategory?)null)
                    : RecipeMenu.TabOf(outputItem != null ? outputItem.category : (ItemCategory?)null);
                var card = BuildCard(group, chosen, outputItem, inventoryCounts, out var waysToggle);
                var page = tab == "elements" ? _elementPages[RecipeMenu.ElementGroupOf(outputItem.atomicNumber)] : _pages[tab];
                page.Add(card);
                if (waysToggle != null && _openDropUp == group.outputId)
                    dropUp = (card, waysToggle, BuildMethodDropUp(group, chosen));
            }
            if (dropUp.menu != null) AddDropUp(dropUp.card, dropUp.toggle, dropUp.menu);
            if (_crew) AddOreCards(hideLocked);

            // An Elements page counts as filled when any of its sub-pages has a card.
            foreach (var kv in _elementPages)
                if (kv.Value.childCount == 0) kv.Value.RemoveFromHierarchy();
            var elementGroupsWithCards = new HashSet<string>();
            foreach (var kv in _elementPages) if (kv.Value.childCount > 0) elementGroupsWithCards.Add(kv.Key);
            _elementTab = MenuTabs.PickTab(_elementTab, elementGroupsWithCards, RecipeMenu.ElementGroups);

            var withCards = new HashSet<string>();
            foreach (var kv in _pages) if (kv.Value.childCount > 0) withCards.Add(kv.Key);
            _tab = MenuTabs.PickTab(_tab, withCards, _crew ? CrewRecipeMenu.Tabs : RecipeMenu.Tabs);
            ShowTabs();
            LayOutGrid(force: true);
        }

        // Shows the chosen tab, and on Elements the chosen sub-tab (empty sub-tabs hide, like empty tabs).
        void ShowTabs()
        {
            MenuTabs.ShowTab(RecipeMenu.Prefix, _tabs, _pages, _tab);
            MenuTabs.ShowTab(RecipeMenu.ElementPrefix, _elementTabs, _elementPages, _elementTab);
            HUDController.SetElementVisible(_elementTabs, _tab == "elements");
        }

        // Rebuilds the list in place, keeping the scroll position (after expand / method changes).
        void RebuildKeepingScroll()
        {
            var scroll = _list.scrollOffset;
            BuildList();
            _list.scrollOffset = scroll;
        }

        bool IsLocked(RecipeJson recipe) =>
            !string.IsNullOrEmpty(recipe.requires_research)
            && (Research == null || !Research.IsUnlocked(recipe.requires_research));

        BuildingSO BuildingById(string buildingId)
        {
            if (_buildingsById == null)
            {
                _buildingsById = new Dictionary<string, BuildingSO>();
                var all = Resources.Load<BuildingDatabaseSO>("BuildingDatabase")?.allBuildings;
                if (all != null)
                    foreach (var b in all)
                        if (b != null && !string.IsNullOrEmpty(b.id)) _buildingsById[b.id] = b;
            }
            return buildingId != null && _buildingsById.TryGetValue(buildingId, out var so) ? so : null;
        }

        string BuildingNameFor(string buildingId)
        {
            if (_buildingNames == null)
            {
                _buildingNames = new Dictionary<string, string>();
                var all = Resources.Load<BuildingDatabaseSO>("BuildingDatabase")?.allBuildings;
                if (all != null)
                    foreach (var b in all)
                        if (b != null && !string.IsNullOrEmpty(b.id)) _buildingNames[b.id] = b.displayName;   // English; translated on use
            }
            return _buildingNames.TryGetValue(buildingId, out var n) ? Loc.Data(n) : null;
        }

        string ResearchNameFor(string researchId)
        {
            if (_researchNames == null)
            {
                _researchNames = new Dictionary<string, string>();
                var all = Resources.Load<ResearchDatabaseSO>("ResearchDatabase")?.allResearch;
                if (all != null)
                    foreach (var r in all)
                        if (r != null && !string.IsNullOrEmpty(r.id)) _researchNames[r.id] = r.displayName;
            }
            return _researchNames.TryGetValue(researchId, out var n) && !string.IsNullOrEmpty(n) ? Loc.Data(n) : researchId;
        }

        // One card per item (#488): picture, name, inputs, hints, craft time and worth, then the x1/x5/x10/Max
        // buttons for the chosen method. An item with several methods shows the chosen one and a drop-up to pick
        // another (the choice is remembered for the session).
        VisualElement BuildCard(RecipeGroup group, RecipeJson recipe, ItemSO outputItem, Dictionary<int, int> inventoryCounts,
                                out Button waysToggle)
        {
            waysToggle = null;
            var craftService = Craft;
            bool isLocked = IsLocked(recipe);
            int  max      = isLocked || _crew ? 0 : (craftService?.MaxCraftable(recipe) ?? 0);

            var card = new VisualElement();
            card.AddToClassList("recipe-card");
            if (isLocked) card.AddToClassList("recipe-card--locked");   // fades the content, not the drop-up
            else if (max < 1 && !_crew) card.AddToClassList("recipe-card--unavailable");

            var pic = new VisualElement();
            pic.AddToClassList("recipe-card__icon");
            if (outputItem?.icon != null) pic.style.backgroundImage = new StyleBackground(outputItem.icon);
            else
            {
                var g = new GlyphIcon(GlyphIcon.Kind.Recipes);
                g.AddToClassList("building-tile__glyph");
                pic.Add(g);
            }
            card.Add(pic);

            var nameLabel = new Label(recipe.DisplayName);
            nameLabel.AddToClassList("recipe-name");
            nameLabel.AddToClassList("recipe-card__name");
            card.Add(nameLabel);

            // The item's own formula (C₂H₄ under Ethylene). Cards without one keep the line (a no-break space) so
            // every card in a row lines up.
            string formula = outputItem == null ? ""
                : RecipeMenu.FormulaText(outputItem.symbol, outputItem.category, outputItem.DisplayName);
            var formulaLabel = new Label(string.IsNullOrEmpty(formula) ? " " : formula);
            formulaLabel.AddToClassList("recipe-card__formula");
            card.Add(formulaLabel);

            // The crew world makes nothing from the inventory: its inputs are just what the building takes, no "have / need" counts.
            var inputs = HudText.BuildIngredientsUI(recipe, _crew ? null : inventoryCounts);
            inputs.AddToClassList("recipe-card__inputs");
            card.Add(inputs);

            // A building-only recipe needs one of its buildings placed (any recipe, busy or idle, #309).
            // Its speed sets the craft time, same as the building takes.
            float speed = 1f;
            string missingBuilding = null;
            bool hasBuilding = craftService == null
                || craftService.HasCraftingBuilding(recipe, out speed, out missingBuilding);
            if (isLocked)
                card.Add(CardHint(HudText.ResearchLockText(ResearchNameFor(recipe.requires_research)), "recipe-lock-hint"));
            else if (!hasBuilding)
                card.Add(CardHint(_crew ? CrewRecipeMenu.PlaceToMake(missingBuilding)
                                        : Loc.Ui("Place {0} to craft this", RecipeGrouping.WithArticle(missingBuilding)), "recipe-lock-hint"));

            // The crew world's buildings run at their crew's pace, so the card gives the recipe's own time and the worth in $.
            string meta = _crew ? $"{recipe.base_craft_time:0.#}s" : $"{ManualCraftService.UnitSeconds(recipe, speed):0.#}s";
            if (outputItem != null)
                meta += " · " + (_crew ? CrewRecipeMenu.WorthText(CrewItems.MoneyValue(outputItem.id))
                                       : HudText.WorthEachText(ItemValue.PricePerItem(outputItem), ItemStars.Count(outputItem.itemId)));
            card.Add(CardHint(meta, "recipe-card__meta"));

            float bonus = recipe.EscapeEntropyPerCraft(ItemDatabase.Instance);
            if (bonus > 0f) card.Add(CardHint(HudText.EscapeBonusText(bonus), "recipe-bonus-hint"));

            var spacer = new VisualElement();
            spacer.AddToClassList("recipe-card__spacer");
            card.Add(spacer);

            bool several = group != null && group.methods.Count > 1;
            string methodTitle = RecipeMenu.MethodTitle(recipe, BuildingNameFor);
            if (several || recipe.requiresBuilding)
                card.Add(CardHint(methodTitle, "recipe-card__method"));

            if (several)
            {
                bool open = _openDropUp == group.outputId;
                var toggle = new Button { text = RecipeMenu.WaysText(group.methods.Count, open) };
                toggle.AddToClassList("recipe-methods-toggle");
                toggle.AddToClassList("recipe-card__ways");
                string outId = group.outputId;
                ListTapRouter.Register(_list, toggle, () =>
                {
                    _openDropUp = _openDropUp == outId ? null : outId;
                    RebuildKeepingScroll();
                });
                card.Add(toggle);
                waysToggle = toggle;
            }

            if (_crew) return card;   // nothing is crafted from the inventory in the crew world
            var craft = BuildCraftButtons(recipe, isLocked, hasBuilding, max);
            craft.AddToClassList("recipe-card__craft");
            card.Add(craft);
            return card;
        }

        // The crew world's mined ores (owner 2026-12-10): the recipe list leaves out recipes with no inputs, so they come from their harvest
        // recipes. A base vein's ore always shows (it can be tapped); any other once its harvest research is done.
        void AddOreCards(bool hideLocked)
        {
            var db = Resources.Load<RecipeDatabaseSO>("RecipeDatabase");
            if (db?.allRecipes == null) return;
            var baseVeins = BaseVeinItems();
            var page = _pages[CrewRecipeMenu.Ores];
            var seen = new HashSet<string>();
            foreach (var so in db.allRecipes)
            {
                if (so == null || so.outputItem == null || (so.inputs != null && so.inputs.Length > 0)) continue;
                string harvester = null;
                if (so.validBuildings != null)
                    foreach (var b in so.validBuildings)
                        if (b != null && b.world == WorldGate.Engineering) { harvester = b.id; break; }
                if (harvester == null || !seen.Add(so.outputItem.id)) continue;
                bool researched = so.requiredResearch == null || (Research != null && Research.IsUnlocked(so.requiredResearch.id));
                bool vein = baseVeins.Contains(so.outputItem.id);
                if (!CrewRecipeMenu.OreShows(researched, vein))
                {
                    if (hideLocked) continue;
                }
                page.Add(BuildOreCard(so, harvester, researched, vein));
            }
        }

        static HashSet<string> BaseVeinItems()
        {
            var set = new HashSet<string>();
            var sites = Resources.Load<SiteDatabaseSO>("SiteDatabase")?.allSites;
            int idx = SaveManager.Instance?.Current?.currentRun?.activeSiteIndex ?? 0;
            var site = sites != null && idx >= 0 && idx < sites.Length ? sites[idx] : null;
            if (site?.baseFields == null) return set;
            foreach (var bf in site.baseFields)
                if (bf?.field?.drops != null)
                    foreach (var d in bf.field.drops)
                        if (d?.item != null) set.Add(d.item.id);
            return set;
        }

        VisualElement BuildOreCard(RecipeSO so, string harvesterId, bool researched, bool vein)
        {
            var item = so.outputItem;
            bool locked = !researched && !vein;
            var card = new VisualElement();
            card.AddToClassList("recipe-card");
            if (locked) card.AddToClassList("recipe-card--locked");
            var pic = new VisualElement();
            pic.AddToClassList("recipe-card__icon");
            if (item.icon != null) pic.style.backgroundImage = new StyleBackground(item.icon);
            card.Add(pic);
            var name = new Label(item.DisplayName);
            name.AddToClassList("recipe-name");
            name.AddToClassList("recipe-card__name");
            card.Add(name);
            if (locked) card.Add(CardHint(HudText.ResearchLockText(ResearchNameFor(so.requiredResearch.id)), "recipe-lock-hint"));
            float seconds = so.collectorSeconds > 0f ? so.collectorSeconds : so.baseCraftTime;
            card.Add(CardHint($"{seconds:0.#}s · " + CrewRecipeMenu.WorthText(CrewItems.MoneyValue(item.id)), "recipe-card__meta"));
            var spacer = new VisualElement();
            spacer.AddToClassList("recipe-card__spacer");
            card.Add(spacer);
            card.Add(CardHint(CrewRecipeMenu.MinedText(researched, BuildingNameFor(harvesterId)), "recipe-card__method"));
            return card;
        }

        // The craft-queue strip only belongs to worlds that craft from the inventory.
        void ShowQueue()
        {
            var strip = _queueView?.Root;
            if (strip == null) return;
            strip.style.display = _crew ? DisplayStyle.None : new StyleEnum<DisplayStyle>(StyleKeyword.Null);
            UpdateListClearance();
        }

        // The drop-up floats over the whole list, added last to the list's content: inside its card, the next card
        // in the grid painted over it; inside the wrapping page, Yoga counted it in the row height, so placing it
        // lower stretched the row and moved it lower again (cards grew ~1800px tall). Placed once it has a size.
        void AddDropUp(VisualElement card, VisualElement toggle, VisualElement menu)
        {
            menu.style.position   = Position.Absolute;
            menu.style.visibility = Visibility.Hidden;   // until placed, so it never flashes at the list's corner
            _dropUpScrolled = false;
            _list.contentContainer.Add(menu);
            menu.RegisterCallback<GeometryChangedEvent>(_ => PlaceDropUp(menu, card, toggle));
            card.RegisterCallback<GeometryChangedEvent>(_ => PlaceDropUp(menu, card, toggle));
        }

        // Opens up over the card when it fits above the toggle in the visible part of the list, else down over the
        // craft buttons, else toward the roomier side and scrolls the list so it shows in full (#812: a top-row
        // card's drop-up opened off the top of the list).
        void PlaceDropUp(VisualElement menu, VisualElement card, VisualElement toggle)
        {
            var page = menu.parent;
            float h = menu.layout.height;
            if (page == null || float.IsNaN(h) || h <= 0f || float.IsNaN(card.layout.width)) return;
            Rect view = _list.contentViewport.worldBound, t = toggle.worldBound;
            float above = t.yMin - view.yMin, below = view.yMax - t.yMax;
            bool up = RecipeMenu.DropUpOpensUp(above, below, h);

            Rect c = page.WorldToLocal(card.worldBound), tl = page.WorldToLocal(t);
            float left = c.x + 4f, width = Mathf.Max(0f, c.width - 8f);
            float top = up ? tl.yMin - h - 2f : tl.yMax + 2f;
            SetIfMoved(menu.style.left, left, v => menu.style.left = v);
            SetIfMoved(menu.style.width, width, v => menu.style.width = v);
            SetIfMoved(menu.style.top, top, v => menu.style.top = v);
            menu.style.visibility = Visibility.Visible;

            if (!_dropUpScrolled && h > (up ? above : below))
            {
                _dropUpScrolled = true;
                _list.ScrollTo(menu);
            }
        }

        // Only writes a style that actually moved, so placing the menu can't feed its own geometry event forever.
        static void SetIfMoved(StyleLength current, float value, Action<float> set)
        {
            if (current.keyword == StyleKeyword.Undefined && Mathf.Abs(current.value.value - value) < 0.5f) return;
            set(value);
        }

        static Label CardHint(string text, string ussClass)
        {
            var l = new Label(text);
            l.AddToClassList(ussClass);
            l.AddToClassList("recipe-card__hint");
            return l;
        }

        // The drop-up over a card: one button per method (where it is made, or locked behind what research).
        // Picking one makes it the card's method and closes the drop-up.
        VisualElement BuildMethodDropUp(RecipeGroup group, RecipeJson chosen)
        {
            var menu = new VisualElement();
            menu.AddToClassList("recipe-dropup");
            foreach (var method in group.methods)
            {
                string text = RecipeMenu.ShortMethodTitle(method, BuildingNameFor);
                if (IsLocked(method)) text += Loc.Ui(" · needs {0}", ResearchNameFor(method.requires_research));
                var option = new Button { text = text };
                option.AddToClassList("recipe-dropup__option");
                if (method == chosen) option.AddToClassList("recipe-dropup__option--selected");
                var m = method;
                ListTapRouter.Register(_list, option, () =>
                {
                    _methodChoice[group.outputId] = m.id;
                    _openDropUp = null;
                    RebuildKeepingScroll();
                });
                menu.Add(option);
            }
            return menu;
        }

        // x1 / x5 / x10 / Max (#310). One the inventory can't pay for (or with no building placed) is styled
        // unavailable but stays tappable: ListTapRouter swallows taps on disabled buttons, so a disabled one
        // looked pressed and did nothing. Tapping it says what is missing instead.
        VisualElement BuildCraftButtons(RecipeJson recipe, bool isLocked, bool hasBuilding, int max)
        {
            var group = new VisualElement();
            group.AddToClassList("craft-qty-group");

            if (isLocked)
            {
                var locked = new Button { text = Loc.Ui("Locked") };
                locked.AddToClassList("craft-btn");
                locked.SetEnabled(false);
                group.Add(locked);
                return group;
            }

            foreach (int qty in CraftQuantities)
            {
                bool isMax = qty == CraftMax;
                var btn = new Button { text = isMax ? Loc.Ui("Max") : $"x{qty}" };
                btn.AddToClassList("craft-btn");
                btn.AddToClassList("craft-qty-btn");
                btn.EnableInClassList("craft-btn--unavailable", !(hasBuilding && (isMax ? max >= 1 : max >= qty)));
                // Routed from the list, not the button: a Button's own Clickable consumes the pointer-down before
                // any manipulator added later. See ListTapRouter.
                ListTapRouter.Register(_list, btn, () => OnCraftPressed(recipe, qty));
                group.Add(btn);
            }
            return group;
        }

        void OnCraftPressed(RecipeJson recipe, int count)
        {
            var craftService = Craft;   // live: a destroyed reload duplicate reads as null
            if (craftService == null) return;
            if (count == CraftMax) count = craftService.MaxCraftable(recipe);
            int wanted = Mathf.Max(1, count);   // Max with nothing affordable: report what one craft needs

            switch (craftService.TryEnqueue(recipe, wanted, out string missingBuilding))
            {
                case ManualCraftService.EnqueueResult.NoBuilding:
                    InventoryPopupController.NotifyWarning(Loc.Ui("Place {0} first", RecipeGrouping.WithArticle(missingBuilding)));
                    break;
                case ManualCraftService.EnqueueResult.NotEnoughMaterials:
                case ManualCraftService.EnqueueResult.NotReady:
                    string missing = craftService.DescribeMissing(recipe, wanted);
                    InventoryPopupController.NotifyWarning(missing != null
                        ? Loc.Ui("Need {0} in your inventory", missing)
                        : Loc.Ui("Not enough materials"));
                    break;
            }
        }

        // Rebuild the queue strip, and the list (counts and button states moved) unless a finger is down on it:
        // replacing a button mid-press drops the tap (see ListTapRouter).
        void OnQueueChanged()
        {
            _queueView?.Rebuild();
            ShowQueue();
            if (IsOpen && !ListTapRouter.GestureInProgress) RebuildKeepingScroll();
        }

        // While the queue strip floats over the bottom of the panel, lift the bottom of the list by its height so
        // the last row's craft buttons stay clear of it.
        void UpdateListClearance()
        {
            var strip = _queueView?.Root;
            if (_list == null) return;
            bool shown = strip != null && !_crew && !strip.ClassListContains("hidden") && !float.IsNaN(strip.layout.height);
            _list.style.marginBottom = shown ? new StyleLength(strip.layout.height) : new StyleLength(StyleKeyword.Null);
        }
    }
}
