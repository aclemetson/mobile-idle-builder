using System.Collections.Generic;
using Unity.Entities;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The Build menu (buildings-panel in GameHUD.uxml) (#286, moved out of HUDController): role tabs over a
    /// horizontal row of cards (BuilderMenu, #487), the belt / channel card, field purchases, every buildable
    /// building of the live world, the (i) detail cards, and the live affordability refresh.
    /// HUDController still owns the drawer (closes other panels before <see cref="Open"/>) and charges for a
    /// placed building. Sibling MonoBehaviour on the HUD GameObject (added at runtime when missing).
    /// </summary>
    [RequireComponent(typeof(HUDController))]
    public class BuildingsPanelSubController : MonoBehaviour
    {
        const string TabPref = "builder_tab";

        HUDController _hud;
        EntityManager _em;
        EntityQuery   _progressQuery, _prestigeQuery, _moneyQuery;
        bool          _ecsReady;

        VisualElement _panel;
        ScrollView    _list;
        VisualElement _tabs;
        readonly Dictionary<string, VisualElement> _pages = new();
        string        _tab;
        float         _gridWidth = float.NaN;   // viewport width the pages were last laid out for (#775)
        FieldGenerator _fieldGenerator;   // source of the fields sold here

        // Automation can raise entropy past a cost while the panel is open: buttons re-enable on an entropy
        // change instead of only at panel-open. Rows captured in BuildList, re-evaluated in Tick.
        readonly List<(Button btn, Label costLabel, long cost)> _affordRows = new();
        long _lastAffordEntropy = long.MinValue;

        public bool IsOpen => _panel != null && !_panel.ClassListContains("hidden");

        public void Initialize(VisualElement root, HUDController hud)
        {
            _hud   = hud;
            _panel = root.Q("buildings-panel");
            _list  = root.Q<ScrollView>("buildings-list");
        }

        public void SetECSContext(EntityManager em)
        {
            _em            = em;
            _progressQuery = em.CreateEntityQuery(ComponentType.ReadOnly<PlayerProgressData>());
            _prestigeQuery = em.CreateEntityQuery(ComponentType.ReadOnly<PrestigeData>());
            _moneyQuery    = MoneyWallet.CreateQuery(em);
            _ecsReady      = true;
        }

        long CurrentEntropy => _ecsReady && !_progressQuery.IsEmpty
            ? _em.GetComponentData<PlayerProgressData>(_progressQuery.GetSingletonEntity()).BaseCurrency : 0;

        /// <summary>True while the crew world is live: every price here is in $ (C2b).</summary>
        bool CrewLive => _ecsReady && MoneyWallet.IsLive(_moneyQuery);

        /// <summary>What the player can spend here: whole $ in the crew world, else entropy. Prices and the affordability checks all read this.</summary>
        long CurrentFunds => CrewLive ? (long)System.Math.Floor(MoneyWallet.Balance(_moneyQuery)) : CurrentEntropy;

        /// <summary>Shows the menu. The caller closes other panels first.</summary>
        public void Open()
        {
            BuildList();
            // A tutorial step sending the player to a building: open on that card's tab, not the remembered one.
            string tutorialTab = BuilderMenu.TabHolding(_pages, _hud != null ? _hud.TutorialPulseButtonId() : null);
            if (tutorialTab != null && tutorialTab != _tab)
            {
                _tab = tutorialTab;
                BuilderMenu.ShowTab(_tabs, _pages, _tab);
            }
            HUDController.SetElementVisible(_panel, true);
        }

        void Close() => HUDController.SetElementVisible(_panel, false);

        /// <summary>Rebuilds an open menu (a research unlocked new buildings).</summary>
        public void RefreshIfOpen()
        {
            if (IsOpen) BuildList();
        }

        /// <summary>
        /// Re-evaluates affordability for the open menu whenever entropy changes, so a button that was
        /// unaffordable at open becomes tappable the moment automation earns enough. Called every frame.
        /// </summary>
        public void Tick()
        {
            if (!IsOpen || !_ecsReady || _progressQuery.IsEmpty || _affordRows.Count == 0) return;
            long entropy = CurrentFunds;
            if (entropy == _lastAffordEntropy) return;
            _lastAffordEntropy = entropy;

            foreach (var (btn, costLabel, cost) in _affordRows)
            {
                bool afford = entropy >= cost;
                btn.SetEnabled(afford);
                costLabel.EnableInClassList("building-card-recipe--affordable", afford);
                costLabel.EnableInClassList("building-card-recipe--unaffordable", !afford);
            }
        }

        void EnsureTabs()
        {
            if (_tabs != null || _panel == null || _list == null) return;
            _tab  = PlayerPrefs.GetString(TabPref, null);
            _tabs = BuilderMenu.MakeTabBar(tab =>
            {
                _tab = tab;
                PlayerPrefs.SetString(TabPref, tab);
                BuilderMenu.ShowTab(_tabs, _pages, tab);
                _list.scrollOffset = Vector2.zero;
            });
            // The tabs and the cards share a body (menu rethink 2026-12-10): a column in portrait (tabs on top), a row in
            // landscape (tabs down a rail on the left; GameHUD.uss .menu-body).
            var body = new VisualElement { name = "buildings-body" };
            body.AddToClassList("menu-body");
            _panel.Insert(_panel.IndexOf(_list), body);
            body.Add(_tabs);
            body.Add(_list);
            // Tiles wrap onto new rows and the menu scrolls down, never sideways (#719, replaces #487's row).
            _list.mode = ScrollViewMode.Vertical;
            _list.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            _list.verticalScrollerVisibility   = ScrollerVisibility.Auto;
            _list.AddToClassList("builder-cards");
            // Three tiles a row at any width (#775): re-lay out whenever the viewport changes size, including when
            // the vertical scroller appears and takes its strip.
            _list.contentViewport.RegisterCallback<GeometryChangedEvent>(_ => LayOutGrid(force: false));
        }

        void LayOutGrid(bool force)
        {
            if (_list == null) return;
            float width = _list.contentViewport.resolvedStyle.width;
            if (float.IsNaN(width) || width <= 0f)
            {
                // Not laid out yet (BuildList runs before Open shows the panel): the geometry event follows. Forget
                // the last width, or that event brings back the same width, is skipped, and the new tiles keep the
                // stylesheet's 148px, which wraps every row to two.
                _gridWidth = float.NaN;
                return;
            }
            if (!force && Mathf.Approximately(width, _gridWidth)) return;
            _gridWidth = width;
            var layout = BuilderGrid.For(width);
            foreach (var page in _pages.Values) BuilderGrid.Apply(page, layout);
        }

        void BuildList()
        {
            if (_list == null) return;
            EnsureTabs();
            _list.Clear();
            _pages.Clear();
            _affordRows.Clear();
            _lastAffordEntropy = long.MinValue;   // force a re-evaluate on the next Tick
            foreach (var tab in BuilderMenu.Tabs)
            {
                var page = new VisualElement { name = BuilderMenu.PageName(tab) };
                page.AddToClassList(BuilderMenu.PageClass);
                page.AddToClassList("builder-page");
                _pages[tab] = page;
                _list.Add(page);
            }

            long currentEntropy = CurrentFunds;
            bool crew = CrewLive;
            var placement = _hud != null ? _hud.PlacementController : null;
            var research  = _hud != null ? _hud.Research : null;

            // The Conveyor Belt is not a card here: it has its own round HUD button (#649, ConveyorToggle).

            if (placement != null)
            {
                AddFieldPurchaseRows(placement, currentEntropy);

                var ws = WorldService.Instance;
                string activeWorldId = ws?.GetWorld(ws.ActiveIndex)?.id;
                float reduction = _ecsReady && !_prestigeQuery.IsEmpty
                    ? _em.GetComponentData<PrestigeData>(_prestigeQuery.GetSingletonEntity()).CostReduction
                    : 0f;
                bool living = WorldRules.LivingWorld(SaveManager.Instance?.Current);
                foreach (var entry in placement.availableBuildings)
                {
                    // Belt tools do nothing in a world without belts. (Storage is Chemistry-only through its world, #783.)
                    if (living && entry.building != null && entry.building.isItemFilter) continue;

                    // Skip buildings that belong to another world (the Molecular Synthesizer is built in Chemistry)
                    var bso = entry.building;
                    if (bso != null && !WorldGate.BuildingInWorld(bso, activeWorldId)) continue;

                    // The truck dock comes with the site: it is never built from the menu (C5a).
                    if (bso != null && bso.baseOnly) continue;

                    // Skip buildings whose required research has not been purchased yet
                    if (bso != null && !BuildingUnlocks.IsUnlocked(bso, research))
                        continue;

                    string detail = entry.defaultRecipe != null ? Loc.Ui("Produces: {0}", entry.defaultRecipe.DisplayName) : "";
                    if (!string.IsNullOrEmpty(bso?.Description))
                        detail = string.IsNullOrEmpty(detail) ? bso.Description : $"{detail}\n\n{bso.Description}";
                    if (IsObsolete(bso, research))
                        detail = Loc.Ui("Obsolete. {0}\n\n{1}", bso.ObsoleteCondition, detail);

                    long rawCost   = crew ? MoneyWallet.PlacementMoney(bso) : (entry.building?.entropyCost ?? 0);
                    long cost      = FreeHarvesters.PriceNow(bso, EntropyWallet.ReducedCost(rawCost, reduction));
                    bool canAfford = currentEntropy >= cost;
                    var costLabel  = MakeCostLabel(cost, canAfford, crew);

                    var placeBtn = new Button { text = Loc.Ui("Place") };
                    if (bso != null) placeBtn.name = TutorialPulseResolver.PlaceButtonName(bso.id);
                    // C11d: only one megastructure site per world.
                    bool second = bso != null && CrewService.Instance != null && CrewMegasite.BlocksSecond(bso.onePerWorld, CrewService.Instance.PlacedCount(bso.id));
                    placeBtn.SetEnabled(canAfford && !second);
                    if (second) detail = string.IsNullOrEmpty(detail) ? Loc.Ui("Only one fits in this world.") : Loc.Ui("Only one fits in this world.") + "\n\n" + detail;
                    if (cost > 0) _affordRows.Add((placeBtn, costLabel, cost));

                    var captured = entry;
                    ListTapRouter.Register(_list, placeBtn, () =>
                    {
                        Close();
                        placement.BeginPlacement(captured);
                    });

                    string name = entry.building?.DisplayName ?? Loc.Ui("Building");
                    _pages[BuilderMenu.TabOf(bso)].Add(BuilderMenu.MakeCard(name,
                        BuilderMenu.CardSprite(bso, entry.defaultRecipe), GlyphIcon.Kind.Build,
                        costLabel, placeBtn, InfoButton(name, detail)));
                }
            }

            var withCards = new HashSet<string>();
            foreach (var kv in _pages) if (kv.Value.childCount > 0) withCards.Add(kv.Key);
            _tab = BuilderMenu.PickTab(_tab, withCards);
            BuilderMenu.ShowTab(_tabs, _pages, _tab);
            LayOutGrid(force: true);
        }

        // The (i) on a Builder card: the building's details in a card (#487). Routed through ListTapRouter like
        // the Place button, since the ScrollView swallows a Button's own click on touch.
        Button InfoButton(string title, string detail)
        {
            if (string.IsNullOrEmpty(detail)) return null;
            var info = new Button();
            ListTapRouter.Register(_list, info, () =>
                ConfirmPrompt.Show(title, detail, Loc.Ui("OK"), onConfirm: null, cancelLabel: Loc.Ui("Close"), destructive: false));
            return info;
        }

        /// <summary>
        /// Fields for sale after Field Synthesis (see <see cref="FieldPurchaseService"/>). Quark fields
        /// sell as a pair. The price shown is the next one; it climbs steeply with every purchase.
        /// </summary>
        void AddFieldPurchaseRows(BuildingPlacementController placement, long currentEntropy)
        {
            _fieldGenerator ??= FindAnyObjectByType<FieldGenerator>();
            if (_fieldGenerator == null) return;

            var ws = WorldService.Instance;
            string activeWorldId = ws?.GetWorld(ws.ActiveIndex)?.id;
            foreach (var field in _fieldGenerator.KnownFields)
            {
                // Graphite and nitrogen are bought in Chemistry, quark pairs in Physics.
                if (!WorldGate.FieldInWorld(field, activeWorldId)) continue;
                if (!FieldPurchaseService.IsAvailable(field)) continue;

                bool crew      = CrewLive;
                long cost      = FieldPurchaseService.NextPrice(field);
                if (crew) cost = MoneyWallet.UpgradeMoney(cost);   // fields cost money in the crew world, cost_e / scale
                bool canAfford = currentEntropy >= cost;
                var costLabel  = MakeCostLabel(cost, canAfford, crew);

                var placeBtn = new Button { text = Loc.Ui("Place"), name = TutorialPulseResolver.PlaceButtonName(field.id) };
                placeBtn.SetEnabled(canAfford);
                _affordRows.Add((placeBtn, costLabel, cost));

                var captured = field;
                ListTapRouter.Register(_list, placeBtn, () =>
                {
                    Close();
                    placement.BeginFieldPlacement(captured);
                });

                string name = FieldPurchaseName(field);
                var drops = field.outputItems;
                var picture = field.fieldIcon != null ? field.fieldIcon
                            : drops.Count > 0 && drops[0] != null ? drops[0].icon : null;
                _pages["harvest"].Add(BuilderMenu.MakeCard(name, picture, GlyphIcon.Kind.Domains,
                    costLabel, placeBtn, InfoButton(name, FieldPurchaseDetail(field))));
            }
        }

        internal static string FieldPurchaseName(FieldSO field)
            => field.purchaseGroupSize > 1 ? Loc.Ui("{0} Pair", field.DisplayName) : field.DisplayName;

        internal static string FieldPurchaseDetail(FieldSO field)
        {
            string what = field.purchaseGroupSize > 1
                ? Loc.Ui("{0} fields side by side", field.purchaseGroupSize)
                : Loc.Ui("One field on an empty tile");
            return Loc.Ui("{0}. Each one costs {1:0.#}x the last.", what, field.purchaseCostMultiplier);
        }

        /// <summary>True once the research that replaces <paramref name="bso"/> is done (e.g. Nucleon Harvesting
        /// for the Strong Force Combiner). The building stays placeable; the menu just says so.</summary>
        static bool IsObsolete(BuildingSO bso, ResearchService research) =>
            bso != null && bso.isObsoleteable && !string.IsNullOrEmpty(bso.obsoletedByResearch)
            && research != null && research.IsUnlocked(bso.obsoletedByResearch);

        // Zero-cost buildings (conveyors, Maxwell's Demon) say "Free" rather than leaving the cost blank (#197).
        static Label MakeCostLabel(long cost, bool canAfford, bool money = false)
        {
            var costLabel = new Label(money && cost > 0 ? MoneyFormat.Format(cost) : HudText.FormatBuildCost(cost));
            costLabel.AddToClassList("building-card-cost");
            costLabel.AddToClassList(canAfford ? "building-card-recipe--affordable" : "building-card-recipe--unaffordable");
            return costLabel;
        }
    }
}
