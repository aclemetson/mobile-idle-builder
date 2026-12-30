using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The Research panel (research-panel in GameHUD.uxml) (#286, moved out of HUDController): the tree and the
    /// list (toggle remembered in PlayerPrefs), one tab per unlocked world, research cards with cost / Start, the
    /// live countdown, two-tap Skip and Finish free on each running research, and the 1 Hz affordability refresh.
    /// HUDController still owns the drawer: it closes other panels before <see cref="Open"/>, raises
    /// OnResearchPanelOpened for the tutorial, and keeps the shared formatters (FormatResearchTimer,
    /// ResearchTimeText, ShortNumber). Sibling MonoBehaviour on the HUD GameObject (added at runtime when missing).
    /// </summary>
    [RequireComponent(typeof(HUDController))]
    public class ResearchPanelSubController : MonoBehaviour
    {
        const string ViewPref = "research_view_mode";

        HUDController   _hud;
        // Live: after a scene reload the HUD's serialized reference is a doomed duplicate (BindLiveServices).
        ResearchService _service => _hud != null ? _hud.Research : null;
        EntityManager   _em;
        EntityQuery     _progressQuery, _tutorialQuery;
        bool            _ecsReady;

        VisualElement   _panel;
        ScrollView      _list;
        // Running research cards on screen (one per lab, #641): live countdown + skip button, refreshed at 1 Hz.
        readonly List<(ResearchSO research, Label countdown, Button skip)> _activeRows = new();
        ResearchTreeView _tree;              // #337: shown instead of the list once the tutorial is done
        Button          _modeBtn;
        bool            _treeMode = true;
        VisualElement   _tabs;               // one tab per unlocked world (Physics / Chemistry / Biology)
        string          _worldTab;           // world id whose research is shown; set to the live world on open
        VisualElement   _trackTabs;          // Main / Improvements inside the selected world (#641)
        ResearchTrack   _trackTab = ResearchTrack.Main;
        string          _selectedId;
        bool            _focusPending;
        bool            _focusGlide;    // the pending focus glides there: a tab switch, not a first open
        ResearchBlock[] _blocks;
        bool            _skipConfirming;
        IVisualElementScheduledItem _ticker;

        // A Start button that was unaffordable at panel-open stayed dead until the panel was reopened. Rows are
        // captured in BuildList and re-evaluated by the 1 Hz ticker. The research is stored rather than a bool
        // because CanPurchase() is the authority on unlocked + prereqs + affordability; labBusy is tracked too
        // so buttons revive when the lab frees up.
        readonly List<(Button btn, Label costLabel, ResearchSO research)> _affordRows = new();
        long _lastAffordEntropy = long.MinValue;
        bool _lastAffordLabBusy;

        public bool IsOpen => _panel != null && !_panel.ClassListContains("hidden");

        public void Initialize(VisualElement root, HUDController hud)
        {
            _hud     = hud;
            _panel   = root.Q("research-panel");
            _list    = root.Q<ScrollView>("research-list");
            SetUpTree();
        }

        public void SetECSContext(EntityManager em)
        {
            _em            = em;
            _progressQuery = em.CreateEntityQuery(ComponentType.ReadOnly<PlayerProgressData>());
            _tutorialQuery = em.CreateEntityQuery(ComponentType.ReadOnly<TutorialStateData>());
            _ecsReady      = true;
        }

        bool TutorialActive => _ecsReady && !_tutorialQuery.IsEmpty && _tutorialQuery.GetSingleton<TutorialStateData>().IsActive;

        long CurrentEntropy => _ecsReady && !_progressQuery.IsEmpty
            ? _em.GetComponentData<PlayerProgressData>(_progressQuery.GetSingletonEntity()).BaseCurrency : 0;

        void SetUpTree()
        {
            if (_panel == null || _list == null || _tree != null) return;
            _treeMode = PlayerPrefs.GetInt(ViewPref, 1) == 1;
            _blocks   = Resources.Load<ResearchDatabaseSO>("ResearchDatabase")?.blocks ?? System.Array.Empty<ResearchBlock>();

            _tree = new ResearchTreeView();
            _tree.NodeSelected += r => { _selectedId = r.id; BuildList(); };
            int at = _panel.IndexOf(_list);
            _panel.Insert(at + 1, _tree);

            // Tree / List toggle in the panel header, left of the close button.
            var header = _panel.Q("panel-header");
            _modeBtn = new Button { name = "btn-research-view" };
            _modeBtn.AddToClassList("research-view-btn");
            _modeBtn.clicked += () =>
            {
                _treeMode = !_treeMode;
                PlayerPrefs.SetInt(ViewPref, _treeMode ? 1 : 0);
                _focusPending = _treeMode;
                BuildList();
            };
            var close = header?.Q<Button>("btn-close-research");
            if (header != null) header.Insert(close != null ? header.IndexOf(close) : header.childCount, _modeBtn);

            // World tabs under the header: each world's research on its own page.
            _tabs = new VisualElement { name = "research-world-tabs" };
            _tabs.AddToClassList("research-tabs");
            _panel.Insert(_panel.IndexOf(_list), _tabs);

            // Main / Improvements under the world tabs (#641).
            _trackTabs = new VisualElement { name = "research-track-tabs" };
            _trackTabs.AddToClassList("research-tabs");
            _panel.Insert(_panel.IndexOf(_list), _trackTabs);
        }

        /// <summary>
        /// The research a tab shows: the world's, on the chosen track. The tutorial's target always shows. A world
        /// with no improvement research has no Improvements tab, so its research all shows (any track).
        /// </summary>
        internal static bool Shows(ResearchSO r, string worldTab, ResearchTrack trackTab, bool worldHasImprovements,
                                   string tutorialTarget)
        {
            if (r == null || WorldGate.ResearchHidden(r)) return false;   // crew-world research (c13)
            if (r.id == tutorialTarget) return true;
            if (TabOf(r) != worldTab) return false;
            return !worldHasImprovements || r.track == trackTab;
        }

        /// <summary>Improvements tab label: "Improvements", with the count ready to start when any are.</summary>
        internal static string ImprovementsTabText(int available) =>
            available > 0 ? Loc.Ui("Improvements ({0})", available) : Loc.Ui("Improvements");

        void RefreshTrackTabs(bool show, int improvementsAvailable)
        {
            if (_trackTabs == null) return;
            _trackTabs.Clear();
            HUDController.SetElementVisible(_trackTabs, show);
            if (!show) return;
            foreach (var track in new[] { ResearchTrack.Main, ResearchTrack.Improvement })
            {
                var t = track;
                var tab = new Button(() =>
                {
                    if (_trackTab == t) return;
                    _trackTab     = t;
                    _selectedId   = null;
                    _focusPending = true;
                    _focusGlide   = true;
                    BuildList();
                })
                {
                    text = t == ResearchTrack.Main ? Loc.Ui("Main") : ImprovementsTabText(improvementsAvailable),
                    name = t == ResearchTrack.Main ? "research-track-main" : "research-track-improvement",
                };
                tab.AddToClassList("research-tab");
                if (t == _trackTab) tab.AddToClassList("research-tab--selected");
                _trackTabs.Add(tab);
            }
        }

        /// <summary>World a research belongs to for the tabs (ResearchSO.world; empty = Physics).</summary>
        internal static string TabOf(ResearchSO r) =>
            string.IsNullOrEmpty(r?.world) ? WorldGate.Physics : r.world;

        /// <summary>"◈ 750", or "◈ 750 (-25%)" when Memory Resonance discounts it.</summary>
        internal static string CostText(long cost, long baseCost)
        {
            if (baseCost <= 0 || cost >= baseCost) return $"◈ {cost:N0}";
            int pct = (int)System.Math.Round(100d * (baseCost - cost) / baseCost);
            return pct > 0 ? $"◈ {cost:N0} (-{pct}%)" : $"◈ {cost:N0}";
        }

        /// <summary>Shows the panel on the world the player is in. The caller closes other panels first.</summary>
        public void Open()
        {
            _focusPending = true;
            // Open on the world the player is in: its research first, the others one tap away.
            _worldTab = WorldGate.ActiveWorldId() ?? WorldGate.Physics;
            BuildList();
            HUDController.SetElementVisible(_panel, true);

            // Drive the live research countdown while the panel is open (paused when it closes).
            if (_list == null) return;
            if (_ticker == null) _ticker = _list.schedule.Execute(UpdateCountdown).Every(1000);
            else                 _ticker.Resume();
        }

        public void Close()
        {
            _tree?.StopMotion();
            HUDController.SetElementVisible(_panel, false);
        }

        /// <summary>
        /// A research finished. During the tutorial the panel closes: every step after a tutorial research needs
        /// the world or another panel, and a Research panel left open silently blocked field taps (2026-11-07
        /// playtest: 18 turns lost at gather_for_hydrogen). Otherwise an open panel rebuilds.
        /// </summary>
        public void OnResearchUnlocked()
        {
            if (!IsOpen) return;
            if (TutorialActive) Close();
            else                BuildList();
        }

        void RefreshTabs()
        {
            if (_tabs == null) return;
            _tabs.Clear();
            var ws = WorldService.Instance;
            var worlds = ws?.AllWorlds;
            int shown = 0;
            if (worlds != null)
                for (int i = 0; i < worlds.Count; i++)
                {
                    var w = worlds[i];
                    if (w == null || !ws.IsUnlocked(i) || WorldGate.IsHidden(w.id)) continue;
                    shown++;
                    string id = w.id;
                    var tab = new Button(() =>
                    {
                        if (_worldTab == id) return;
                        _worldTab     = id;
                        _selectedId   = null;
                        _focusPending = true;
                        _focusGlide   = true;
                        BuildList();
                    }) { text = w.DisplayName, name = "research-tab-" + id };
                    tab.AddToClassList("research-tab");
                    if (id == _worldTab) tab.AddToClassList("research-tab--selected");
                    _tabs.Add(tab);
                }
            HUDController.SetElementVisible(_tabs, shown > 1);
        }

        // Updates just the running cards' countdowns + skip costs each second, so an open inline
        // skip confirm is not blown away by a full rebuild.
        int _deliveryRevision = -1;

        void UpdateCountdown()
        {
            if (!IsOpen) { _ticker?.Pause(); return; }

            // Items reached the Demon toward a research pack (lattice L5): redraw the cards' delivery lines.
            if (_deliveryRevision != ResearchDeliveries.Revision)
            {
                _deliveryRevision = ResearchDeliveries.Revision;
                BuildList();
                return;
            }

            // MUST run before the HasActiveResearch guard below: "no research running" is exactly
            // the state where Start buttons matter.
            RefreshAffordability();

            if (_service == null || !_service.HasActiveResearch) return;

            long crystals = SaveManager.Instance?.Current?.paidCurrency ?? 0;
            foreach (var (research, countdown, skip) in _activeRows)
            {
                if (research == null) continue;
                if (countdown != null)
                    countdown.text = $"⏳ {HudText.FormatResearchTimer(_service.RemainingSeconds(research.id))}";
                if (skip != null && !_skipConfirming)
                {
                    long cost = _service.SkipCost(research.id);
                    skip.text = Loc.Ui("Skip  ♦{0:N0}", cost);
                    skip.SetEnabled(crystals >= cost);
                }
            }
        }

        /// <summary>
        /// Re-evaluates Start-button state for the open panel: BuildList only runs on open / purchase / skip /
        /// cancel / research-unlock, never on an entropy change, so automation earning the cost had no visible
        /// effect until the panel was reopened. Driven by the 1 Hz ticker.
        /// </summary>
        void RefreshAffordability()
        {
            if (_service == null || _affordRows.Count == 0) return;
            if (!_ecsReady || _progressQuery.IsEmpty) return;

            long entropy = CurrentEntropy;
            bool labBusy = _service.LabsFull;

            // labBusy is part of the key, not just entropy: when a research finishes the lab frees
            // up and every other Start button becomes live again at unchanged entropy.
            // Money rides the same key (a crew-world research is paid in $, C2b): held dollars fold into the compared value.
            entropy += (long)_service.MoneyBalance * 1_000_003L;
            if (entropy == _lastAffordEntropy && labBusy == _lastAffordLabBusy) return;
            _lastAffordEntropy = entropy;
            _lastAffordLabBusy = labBusy;

            foreach (var (btn, costLabel, research) in _affordRows)
            {
                if (btn == null || research == null) continue;
                // CanPurchase is the authority, so this cannot drift from what Purchase() will accept.
                btn.SetEnabled(!labBusy && _service.CanPurchase(research));
                btn.text = StartText(labBusy, research);
                // Research cost has only an --unaffordable class; there is no --affordable pair.
                costLabel?.EnableInClassList("research-card-cost--unaffordable", !_service.CanAffordCost(research));
            }
        }

        /// <summary>The Start button's label: "Lab busy" ("Labs busy" with Parallel Labs), "Later" while the
        /// tutorial holds this research back (TutorialResearchPolicy), else "Start".</summary>
        string StartText(bool labBusy, ResearchSO research) =>
            labBusy ? (_service.LabCount > 1 ? Loc.Ui("Labs busy") : Loc.Ui("Lab busy"))
            : !TutorialResearchPolicy.CanBuy(research.id, _service.IsUnlocked) ? Loc.Ui("Later")
            : Loc.Ui("Start");

        void BuildList()
        {
            if (_list == null) return;
            _list.Clear();

            // Reset per-build references for the running-research cards (re-added below if present).
            _activeRows.Clear();
            _skipConfirming = false;

            // The rows about to be discarded must not be refreshed after their elements are gone, and the entropy
            // cache is reset so the next tick re-evaluates rather than short-circuiting on an unchanged value.
            _affordRows.Clear();
            _lastAffordEntropy = long.MinValue;

            if (_service == null || _service.AllResearch == null || _service.AllResearch.Count == 0)
            {
                _list.Add(new Label(Loc.Ui("No research available.")));
                return;
            }

            long currentEntropy = CurrentEntropy;
            bool tutorialActive = TutorialActive;

            _worldTab ??= WorldGate.ActiveWorldId() ?? WorldGate.Physics;
            RefreshTabs();
            // Only the selected world's research on the selected track (the tabs); the tutorial's target always shows.
            // The tutorial never asks for an improvement, so it keeps one plain list without the track tabs.
            string tutorialTarget = tutorialActive ? TutorialTargetId() : null;
            var improvements = _service.AllResearch
                .Where(r => r != null && !WorldGate.ResearchHidden(r) && TabOf(r) == _worldTab && r.track == ResearchTrack.Improvement).ToList();
            bool trackTabs = improvements.Count > 0 && !tutorialActive;
            if (!trackTabs) _trackTab = ResearchTrack.Main;
            RefreshTrackTabs(trackTabs, improvements.Count(r => !_service.IsUnlocked(r.id) && _service.CanPurchase(r)));
            var shown = _service.AllResearch
                .Where(r => Shows(r, _worldTab, _trackTab, trackTabs, tutorialTarget)).ToList();

            bool treeMode = _tree != null && _treeMode;
            HUDController.SetElementVisible(_list, !treeMode);
            if (_tree != null) HUDController.SetElementVisible(_tree, treeMode);
            if (_modeBtn != null)
            {
                HUDController.SetElementVisible(_modeBtn, _tree != null);
                _modeBtn.text = treeMode ? Loc.Ui("List") : Loc.Ui("Tree");
            }

            if (treeMode)
            {
                BuildTree(shown, currentEntropy, tutorialTarget);
                return;
            }

            foreach (var research in shown)
            {
                bool unlocked   = _service.IsUnlocked(research.id);
                bool prereqsMet = PrereqsMet(research);
                // During the tutorial, only show research that is already unlocked or on the immediate frontier.
                if (tutorialActive && !unlocked && !prereqsMet) continue;
                _list.Add(BuildCard(research, currentEntropy));
            }
        }

        // Prerequisite research done AND its world (WorldGate) open AND, for a wall, its shop levels owned (WallGate).
        bool PrereqsMet(ResearchSO research) =>
            _service.WorldOpen(research) && _service.ShopGateMet(research) && ResearchDone(research) &&
            _service.DeliveriesMet(research);

        bool ResearchDone(ResearchSO research) =>
            research.prerequisites == null || research.prerequisites.Length == 0 ||
            System.Array.TrueForAll(research.prerequisites, p => p == null || _service.IsUnlocked(p.id));

        /// <summary>"Opens with Chemistry" while the research's world is still locked, else the wall's missing shop
        /// levels ("Needs Catalysis VII (prestige shop)"), else null.</summary>
        string WorldLockText(ResearchSO research) =>
            !_service.WorldOpen(research) ? Loc.Ui("Opens with {0}", WorldGate.DisplayName(research.requiredWorld))
            : _service.ShopGateText(research)
              // its pack (lattice L5), once the research before it is done: until then "Requires: ..." says more
              ?? (ResearchDone(research) ? _service.DeliveryText(research) : null);

        /// <summary>The research the current tutorial step is waiting for, or null when it waits for something else.</summary>
        string TutorialTargetId()
        {
            var steps = TutorialFlowSO.Current?.steps;
            int index = _tutorialQuery.GetSingleton<TutorialStateData>().CurrentStepIndex;
            if (steps == null || index < 0 || index >= steps.Length) return null;
            var condition = steps[index].advanceCondition;
            return condition.type == ConditionType.ResearchUnlocked ? condition.researchId : null;
        }

        void BuildTree(IReadOnlyList<ResearchSO> all, long currentEntropy, string tutorialTargetId)
        {
            ResearchTreeView.NodeState State(ResearchSO r) =>
                _service.IsUnlocked(r.id) ? ResearchTreeView.NodeState.Done
                : _service.IsActive(r.id) ? ResearchTreeView.NodeState.Active
                : PrereqsMet(r) ? ResearchTreeView.NodeState.Available
                : ResearchTreeView.NodeState.Locked;
            // Tiles carry no text (p15): an improvement line's level is the only thing written on one.
            var allIds = new HashSet<string>(_service.AllResearch.Where(r => r != null).Select(r => r.id));
            int Level(ResearchSO r) => r.track == ResearchTrack.Improvement ? ResearchIcons.LineLevel(r.id, allIds) : 0;

            // Every open, tab switch and switch to the tree centres on and selects the research the player is
            // working toward (ResearchTreeView.PickFocus, #811); the tutorial's target first, so its Start button is
            // on screen. Rebuild centres once the new tab's layout exists.
            string focusId = null;
            bool glide = _focusGlide;
            _focusGlide = false;
            if (_focusPending)
            {
                _focusPending = false;
                var target = ResearchTreeView.PickFocus(all, _blocks, State, tutorialTargetId);
                if (target != null) _selectedId = focusId = target.id;
            }

            _tree.Rebuild(all, _blocks, State, Level, _selectedId, focusId, glide);

            var detail = _tree.Detail;
            detail.Clear();
            var selected = all.FirstOrDefault(r => r != null && r.id == _selectedId);
            if (selected == null)
            {
                var hint = new Label(Loc.Ui("Tap a research to see what it unlocks and start it. Drag to move around, pinch to zoom."));
                hint.AddToClassList("research-card-desc");
                detail.Add(hint);
                return;
            }
            detail.Add(BuildCard(selected, currentEntropy, details: true));
        }

        /// <summary>"Physics · Ignition": the research's world and its block (game phase), for the details card.</summary>
        string WhereText(ResearchSO research)
        {
            string world = WorldGate.DisplayName(TabOf(research));
            var block = System.Array.Find(_blocks ?? System.Array.Empty<ResearchBlock>(), b => b.id == research.block);
            return block != null ? $"{world} · {block.DisplayName}" : world;
        }

        /// <summary>"Unlocks: Helium-4, Fusion Reactor": the items and buildings a research opens, or null for none.</summary>
        internal static string UnlocksText(ResearchSO research)
        {
            var names = new List<string>();
            foreach (var i in research?.unlocksItems ?? System.Array.Empty<ItemSO>())
                if (i != null && !names.Contains(i.DisplayName)) names.Add(i.DisplayName);
            foreach (var b in research?.unlocksBuildings ?? System.Array.Empty<BuildingSO>())
                if (b != null && !names.Contains(b.DisplayName)) names.Add(b.DisplayName);
            return names.Count == 0 ? null : Loc.Ui("Unlocks: {0}", string.Join(", ", names));
        }

        /// <summary>The research's picture for a card: its sprite, else its fallback glyph (ResearchIcons).</summary>
        internal static VisualElement MakeIcon(ResearchSO research, bool large)
        {
            var icon = new VisualElement { name = "research-card-icon", pickingMode = PickingMode.Ignore };
            icon.AddToClassList("research-card-icon");
            if (large) icon.AddToClassList("research-card-icon--large");
            if (research.icon != null) icon.style.backgroundImage = new StyleBackground(research.icon);
            else icon.Add(new GlyphIcon(ResearchIcons.FallbackGlyph(research)));
            return icon;
        }

        /// <summary>One research card: picture and name, description, and cost/Start, the live timer + skip, or what it
        /// requires. The list shows one per research; the tree shows the selected node's as its details card
        /// (<paramref name="details"/>: a larger picture, world and phase, what it unlocks, and the price and time
        /// even while it is locked).</summary>
        VisualElement BuildCard(ResearchSO research, long currentEntropy, bool details = false)
        {
            bool unlocked    = _service.IsUnlocked(research.id);
            bool prereqsMet  = PrereqsMet(research);
            bool canPurchase = !unlocked && prereqsMet && _service.CanPurchase(research);

            var card = new VisualElement();
            card.AddToClassList("research-card");
            if (unlocked) card.AddToClassList("research-card--unlocked");

            var nameLabel = new Label(research.DisplayName) { name = "research-card-name" };
            nameLabel.AddToClassList("research-card-name");
            var head = new VisualElement();
            head.AddToClassList("research-card-head");
            head.Add(MakeIcon(research, details));
            var titles = new VisualElement();
            titles.AddToClassList("research-card-titles");
            titles.Add(unlocked ? GlyphIcon.TitleRow(GlyphIcon.Kind.Check, nameLabel) : nameLabel);
            if (details)
            {
                var where = new Label(WhereText(research)) { name = "research-card-where" };
                where.AddToClassList("research-card-where");
                titles.Add(where);
            }
            head.Add(titles);
            card.Add(head);

            if (!string.IsNullOrEmpty(research.Description))
            {
                var descLabel = new Label(research.Description);
                descLabel.AddToClassList("research-card-desc");
                card.Add(descLabel);
            }

            if (research.effects != null)
                foreach (var effect in research.effects)
                {
                    var effectLabel = new Label(ResearchEffectText.Describe(effect));
                    effectLabel.AddToClassList("research-card-effect");
                    card.Add(effectLabel);
                }

            string unlocks = details ? UnlocksText(research) : null;
            if (unlocks != null)
            {
                var unlocksLabel = new Label(unlocks) { name = "research-card-unlocks" };
                unlocksLabel.AddToClassList("research-card-unlocks");
                card.Add(unlocksLabel);
            }

            bool isActive = _service.IsActive(research.id);
            bool labBusy  = _service.LabsFull && !isActive;
            if (isActive) card.AddToClassList("research-card--in-progress");

            if (unlocked) return card;

            var footer = new VisualElement();
            footer.AddToClassList("research-card-footer");

            if (!prereqsMet)
            {
                // Show what's blocking this research: its world first, else the missing prerequisites
                var prereqNames = string.Join(", ",
                    System.Array.ConvertAll(research.prerequisites ?? System.Array.Empty<ResearchSO>(),
                        p => p != null ? p.DisplayName : "?"));
                string lockText = WorldLockText(research) ?? Loc.Ui("Requires: {0}", prereqNames);
                if (details)
                {
                    // The details card always says what it will cost and take; the lock (which can be two
                    // delivery lines) goes on its own line under the price, never squeezed beside it.
                    footer.Add(PriceAndTime(research, out _));
                    card.Add(footer);
                    var lockLabel = new Label(lockText) { name = "research-card-lock" };
                    lockLabel.AddToClassList("research-card-lock");
                    card.Add(lockLabel);
                    return card;
                }
                var prereqLabel = new Label(lockText);
                prereqLabel.AddToClassList("research-card-prereq");
                footer.Add(prereqLabel);
            }
            else if (isActive)
            {
                // In-progress: live countdown, Finish free (while the run has some, #641) and skip-for-crystals
                var countdown = new Label($"⏳ {HudText.FormatResearchTimer(_service.RemainingSeconds(research.id))}");
                countdown.AddToClassList("research-card-cost");
                footer.Add(countdown);
                BuildFreeUi(footer, research);
                _activeRows.Add((research, countdown, BuildSkipUi(footer, research)));
            }
            else
            {
                // Cost + effective research time, stacked so the Start button stays on the right.
                footer.Add(PriceAndTime(research, out var costLabel));

                // Start button (disabled while the lab is busy with another research)
                var startBtn = new Button { text = StartText(labBusy, research) };
                startBtn.AddToClassList("craft-btn");
                startBtn.SetEnabled(!labBusy && canPurchase);
                _affordRows.Add((startBtn, costLabel, research));   // live affordability refresh

                var captured = research;
                startBtn.clicked += () =>
                {
                    _service.Purchase(captured);
                    BuildList();
                };
                footer.Add(startBtn);
            }

            card.Add(footer);
            return card;
        }

        /// <summary>Cost (red while unaffordable) over the effective research time (after the Research Overdrive
        /// discount).</summary>
        VisualElement PriceAndTime(ResearchSO research, out Label costLabel)
        {
            var info = new VisualElement();
            info.AddToClassList("research-card-info");

            long cost = _service.EffectiveCost(research);
            costLabel = new Label(_service.PaysMoney(research) ? _service.CostText(research) : CostText(cost, research.costBaseCurrency))
                { name = "research-card-cost" };
            costLabel.AddToClassList("research-card-cost");
            if (!_service.CanAffordCost(research)) costLabel.AddToClassList("research-card-cost--unaffordable");
            info.Add(costLabel);

            var timeLabel = new Label(HudText.ResearchTimeText(_service.EffectiveDurationSeconds(research),
                                                              _service.FreeResearchLeft)) { name = "research-card-time" };
            timeLabel.AddToClassList("research-card-time");
            info.Add(timeLabel);
            return info;
        }

        // Free Research (#491): shown on a running research while the run has free ones left, so the player
        // spends them on the timers they choose (#641). One tap: the entropy is already paid, nothing else is spent.
        void BuildFreeUi(VisualElement footer, ResearchSO research)
        {
            int left = _service.FreeResearchLeft;
            if (left <= 0) return;
            var free = new Button { text = FreeButtonText(left), name = "btn-research-free" };
            free.AddToClassList("craft-btn");
            free.clicked += () =>
            {
                _service.FinishFree(research.id); // completion fires OnResearchUnlocked → rebuild
                BuildList();
            };
            footer.Add(free);
        }

        /// <summary>The Finish free button: "Finish free (2)" with the free research this run has left.</summary>
        internal static string FreeButtonText(int left) => Loc.Ui("Finish free ({0})", left);

        // Skip button for a running research. First tap reveals a Confirm/Cancel row so
        // spending crystals is always a deliberate two-tap action (no generic confirm modal exists).
        Button BuildSkipUi(VisualElement footer, ResearchSO research)
        {
            long cost     = _service.SkipCost(research.id);
            long crystals = SaveManager.Instance?.Current?.paidCurrency ?? 0;

            var skipBtn = new Button { text = Loc.Ui("Skip  ♦{0:N0}", cost) };
            skipBtn.AddToClassList("craft-btn");
            skipBtn.SetEnabled(crystals >= cost);
            skipBtn.clicked += () =>
            {
                _skipConfirming = true;
                footer.Remove(skipBtn);

                var confirm = new Button { text = Loc.Ui("Confirm  ♦{0:N0}", _service.SkipCost(research.id)) };
                confirm.AddToClassList("craft-btn");
                confirm.clicked += () =>
                {
                    _service.Skip(research.id); // completion fires OnResearchUnlocked → rebuild
                    BuildList();
                };

                var cancel = new Button();
                cancel.AddToClassList("craft-btn");
                GlyphIcon.SetOn(cancel, GlyphIcon.Kind.Close);
                cancel.clicked += BuildList;

                footer.Add(confirm);
                footer.Add(cancel);
            };
            footer.Add(skipBtn);
            return skipBtn;
        }
    }
}
