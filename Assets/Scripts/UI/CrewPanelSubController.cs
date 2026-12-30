using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The Crew panel (crew-panel, C2d): the crew world's money, payroll, net income and beds, a strike banner, a Hire
    /// button per hireable role and the roster (promote, retrain, fire, go to the post). Also owns the Crew drawer tile
    /// (shown only while the crew world is live) and the payday wheel. Rules and words: <see cref="CrewRules"/>,
    /// <see cref="CrewText"/>; state: <see cref="CrewService"/>. Layout is built in code, like the other panels.
    /// Owner 2026-12-10: the four views sit in a rail on the left (crew-body, a menu-body like the Builder's), each view has
    /// sub-tabs to sort its rows by job (<see cref="CrewMenu"/>), and every view shows cards, three a row (BuilderGrid): roles,
    /// workers, jobs and transporters. A retrain or route picker opens full width at the top of its list.
    /// </summary>
    [RequireComponent(typeof(HUDController))]
    public class CrewPanelSubController : MonoBehaviour
    {
        const float PollSeconds = 0.25f;

        HUDController _hud;
        VisualElement _panel;
        Button        _tile;
        ScrollView    _list, _jobsList, _routesList;
        Button        _tabHire, _tabCrew, _tabJobs, _tabRoutes;
        CrewView      _view;
        bool          _showJobs => _view == CrewView.Jobs;
        float         _nextJobs;
        string        _jobsShown;   // the Jobs view on screen (CrewJobView.Model.Key + sub-tab + width)
        Label         _money, _payroll, _net, _beds, _banner;
        PaydayWheel   _wheel;
        float         _nextPoll;
        string        _shown;
        bool          _dirty;
        CrewService   _svc;
        readonly HashSet<int> _retrainOpen = new();
        int  _routeOpen = -1;        // the transporter whose route picker is open (-1 = none)
        bool _routePickUp;           // true = picking where it picks up, false = where it delivers
        readonly StringBuilder _keyBuilder = new StringBuilder();
        VisualElement _subTabs;                                            // the sub-tab row over the lists
        readonly Dictionary<CrewView, string> _sub = new();               // each view's chosen sub-tab
        readonly Dictionary<ScrollView, List<VisualElement>> _grids = new();   // each list's card pages, laid out three a row

        string Sub => _sub.TryGetValue(_view, out var t) ? t : CrewMenu.All;

        public void Init(VisualElement root, HUDController hud)
        {
            _hud     = hud;
            _panel   = root.Q("crew-panel");
            _tile    = root.Q<Button>("btn-crew");
            _list    = root.Q<ScrollView>("crew-list");
            _money   = root.Q<Label>("crew-money");
            _payroll = root.Q<Label>("crew-payroll");
            _net     = root.Q<Label>("crew-net");
            _beds    = root.Q<Label>("crew-beds");
            _banner  = root.Q<Label>("crew-strike-banner");
            _wheel   = root.Q<PaydayWheel>("payday-wheel");
            _jobsList = root.Q<ScrollView>("crew-jobs-list");
            _tabHire  = root.Q<Button>("crew-tab-hire");
            _tabCrew  = root.Q<Button>("crew-tab-crew");
            _tabJobs  = root.Q<Button>("crew-tab-jobs");
            _tabRoutes  = root.Q<Button>("crew-tab-routes");
            _routesList = root.Q<ScrollView>("crew-routes-list");
            var main = root.Q("crew-main");
            if (main != null && _list != null)
            {
                _subTabs = new VisualElement { name = "crew-subtabs" };
                _subTabs.AddToClassList("research-tabs");
                _subTabs.AddToClassList("crew-subtabs");
                main.Insert(main.IndexOf(_list), _subTabs);
            }
            foreach (var l in new[] { _list, _jobsList, _routesList })
            {
                if (l == null) continue;
                var list = l;
                list.AddToClassList("recipe-cards");   // cards in a row share the tallest one's height
                list.contentViewport.RegisterCallback<GeometryChangedEvent>(_ => LayOutGrids(list));
            }
            _shown   = null;
            _view    = CrewView.Hiring;
            if (_tabHire != null) { _tabHire.text = Loc.Ui("Hiring"); _tabHire.clicked += () => Show(CrewView.Hiring); }
            if (_tabCrew != null) { _tabCrew.text = Loc.Ui("Crew"); _tabCrew.clicked += () => Show(CrewView.Crew); }
            if (_tabJobs != null) { _tabJobs.text = Loc.Ui("Jobs"); _tabJobs.clicked += () => Show(CrewView.Jobs); }
            if (_tabRoutes != null) { _tabRoutes.text = Loc.Ui("Routes"); _tabRoutes.clicked += () => Show(CrewView.Routes); }
            ApplyTab();
            if (_panel == null || _tile == null || _list == null || _wheel == null)
                GameLogger.Warning("[CrewPanel] crew-panel, btn-crew, crew-list or payday-wheel missing from GameHUD.uxml.");
        }

        void OnDisable() => Detach();

        void Attach(CrewService svc)
        {
            Detach();
            _svc = svc;
            if (_svc == null) return;
            _svc.OnRosterChanged += MarkDirty;
            _svc.OnPayday += OnPayday;
        }

        void Detach()
        {
            if (_svc == null) return;
            _svc.OnRosterChanged -= MarkDirty;
            _svc.OnPayday -= OnPayday;
            _svc = null;
        }

        void MarkDirty() => _dirty = true;

        void OnPayday(PaydayResult r)
        {
            if (r.Strikers != null && r.Strikers.Count > 0) _wheel?.Flash();
        }

        void Update()
        {
            if (_tile == null) return;
            _wheel?.Tick(Time.unscaledDeltaTime);
            if (CrewService.Instance != _svc) Attach(CrewService.Instance);
            if (_svc != null && _wheel != null && !_wheel.ClassListContains("hidden")) _wheel.SetTime(_svc.SecondsToPayday, _svc.Config.PaydaySeconds);
            if (Time.unscaledTime < _nextPoll) return;
            _nextPoll = Time.unscaledTime + PollSeconds;

            bool loaded = ECSLoadBridge.Instance != null && ECSLoadBridge.Instance.IsLoaded;
            bool live   = loaded && _svc != null && _svc.IsLive;
            _tile.EnableInClassList("hidden", !CrewText.TileVisible(live, loaded));
            if (_wheel != null)
                _wheel.EnableInClassList("hidden", !CrewText.WheelVisible(live, live ? _svc.Payroll : 0d) || _hud.MenuOpen);
            if (!live || _panel == null || _panel.ClassListContains("hidden")) return;

            RefreshHeader();
            if (_showJobs && Time.unscaledTime >= _nextJobs && RefreshJobs(onlyIfChanged: true)) BuildSubTabs();
            string key = Key();
            if ((_dirty || key != _shown) && !ListTapRouter.GestureInProgress) Refresh();
        }

        /// <summary>Opens fresh: closes every retrain picker and rebuilds.</summary>
        public void Open()
        {
            _retrainOpen.Clear();
            _routeOpen = -1;
            Refresh();
            if (_showJobs) RefreshJobs();
        }

        // ── Jobs (C4c) ───────────────────────────────────────────────────────

        /// <summary>
        /// The panel's views: hiring, the current crew (builders' modes and every worker), the haul board, and the
        /// transporters' routes. Hiring and Crew share <c>crew-list</c> (owner 2026-12-10 split them).
        /// </summary>
        internal enum CrewView { Hiring, Crew, Jobs, Routes }

        /// <summary>True for the views drawn in the shared roster list.</summary>
        internal static bool InRosterList(CrewView v) => v == CrewView.Hiring || v == CrewView.Crew;

        void Show(CrewView view)
        {
            bool switched = view != _view;
            _view = view;
            ApplyTab();
            if (view == CrewView.Jobs) { RefreshJobs(); BuildSubTabs(); }
            else Refresh();
            if (switched && InRosterList(view) && _list != null) _list.scrollOffset = Vector2.zero;   // a new tab starts at the top
        }

        void ApplyTab()
        {
            _list?.EnableInClassList("hidden", !InRosterList(_view));
            _jobsList?.EnableInClassList("hidden", _view != CrewView.Jobs);
            _routesList?.EnableInClassList("hidden", _view != CrewView.Routes);
            _tabHire?.EnableInClassList("crew-tab--on", _view == CrewView.Hiring);
            _tabCrew?.EnableInClassList("crew-tab--on", _view == CrewView.Crew);
            _tabJobs?.EnableInClassList("crew-tab--on", _view == CrewView.Jobs);
            _tabRoutes?.EnableInClassList("crew-tab--on", _view == CrewView.Routes);
        }

        /// <summary>
        /// Rebuilds the Jobs view: summary, waiting needs, hauls under way. Checked once a second while open, when it
        /// rebuilds only if something it shows changed. Returns whether it did.
        /// </summary>
        bool RefreshJobs(bool onlyIfChanged = false)
        {
            _nextJobs = Time.unscaledTime + 1f;
            if (_jobsList == null || _svc == null || !_svc.IsLive) return false;
            var m = _svc.BuildJobView();
            var offset = _jobsList.scrollOffset;
            string sub = _sub.TryGetValue(CrewView.Jobs, out var js) ? js : CrewMenu.All;
            string key = $"{m?.Key()}|{sub}|{_jobsList.layout.width:0}";
            if (onlyIfChanged && key == _jobsShown) return false;
            _jobsShown = key;
            _jobsList.Clear();
            if (m == null) { _jobsList.Add(Hint(Loc.Ui("No transporters at work yet."))); return true; }

            var summary = Hint(m.Summary);
            summary.RemoveFromClassList("crew-hint");
            summary.AddToClassList("crew-job-text");
            _jobsList.Add(summary);
            if (m.HireMore)
            {
                var warn = Hint(m.HireMoreText);
                warn.AddToClassList("crew-job-warn");
                _jobsList.Add(warn);
            }

            bool waiting = CrewMenu.ShowsWaiting(sub), moving = CrewMenu.ShowsMoving(sub);
            ClearGrids(_jobsList);
            if (waiting)
            {
                _jobsList.Add(Title(Loc.Ui("Waiting ({0})", m.JobsWaiting)));
                if (m.Waiting.Count == 0) _jobsList.Add(Hint(Loc.Ui("Nothing is waiting.")));
                var page = Grid(_jobsList);
                foreach (var r in m.Waiting)
                {
                    var card = JobCard(r.Item, r.BuildingName);
                    card.Add(Lines(CardText(r.Text, "crew-card-text"), 3));
                    var badge = Text(r.IsOrder ? r.TruckBadge : r.IsLab ? r.LabBadge : r.IsSite ? r.SiteBadge : r.IsCoal ? r.CoalBadge : CrewPriorities.Label(r.Priority), "crew-job-badge");
                    badge.AddToClassList("crew-card-badge");
                    if (r.IsOrder) badge.AddToClassList("crew-job-badge--truck");   // C5a: a truck's order at the dock
                    else if (r.IsLab) badge.AddToClassList("crew-job-badge--lab");   // C5b: research goods wanted at the lab
                    else if (r.IsSite) badge.AddToClassList("crew-job-badge--lab");   // C11d: a Dyson Sphere part wanted at the megastructure site (the lab's look)
                    else if (r.IsCoal) badge.AddToClassList("crew-job-badge--coal");   // C6a: coal wanted at a power plant
                    else if (r.Priority == CrewPriority.High) badge.AddToClassList("crew-job-badge--high");
                    else if (r.Priority == CrewPriority.Off) badge.AddToClassList("crew-job-badge--off");
                    card.Add(Spacer());
                    card.Add(badge);
                    page.Add(card);
                }
                if (m.WaitingMore > 0) _jobsList.Add(Hint(m.MoreText));
            }

            if (moving)
            {
                _jobsList.Add(Title(Loc.Ui("Moving ({0})", m.Moving.Count)));
                if (m.Moving.Count == 0) _jobsList.Add(Hint(Loc.Ui("No hauls under way.")));
                var page = Grid(_jobsList);
                foreach (var r in m.Moving)
                {
                    var card = JobCard(r.Item, Loc.Ui("#{0}: {1} x{2}", r.Number, r.ItemName, r.Qty));
                    card.Add(Lines(CardText(r.RouteText, "crew-card-text"), 3));
                    card.Add(Spacer());
                    card.Add(Lines(CardText(r.PhaseText, "recipe-card__meta"), 1));
                    page.Add(card);
                }
            }
            LayOutGrids(_jobsList);
            _jobsList.scrollOffset = offset;
            return true;
        }

        static VisualElement JobCard(int ecsItem, string title)
        {
            var card = Card();
            var icon = ecsItem >= 0 ? HudText.MakeItemIcon(ItemDatabase.Instance?.Get(ecsItem)?.icon, "crew-card-icon") : null;
            if (icon != null) card.Add(icon);
            card.Add(Lines(CardName(title), 2));
            return card;
        }

        void RefreshHeader()
        {
            if (_svc == null) return;
            var cfg = _svc.Config;
            SetText(_money,   MoneyFormat.Format(_svc.Money));
            SetText(_payroll, Loc.Ui("{0} every {1}s", MoneyFormat.Format(_svc.Payroll), Mathf.RoundToInt(cfg.PaydaySeconds)));
            SetText(_net,     CrewText.NetText(_svc.NetIncomePerMinute, _svc.HasNetIncome));
            SetText(_beds,    CrewText.BedsText(_svc.Roster.Count, _svc.Beds));   // workers / the bed limit
            _beds?.EnableInClassList("crew-stat__value--full", _svc.Roster.Count >= _svc.Beds);   // no bed left: build Crew Quarters
            if (_net != null) _net.style.color = _svc.HasNetIncome && _svc.NetIncomePerMinute < 0d
                ? new StyleColor(new Color(1f, 0.09f, 0.27f)) : new StyleColor(StyleKeyword.Null);
            int strikers = _svc.StrikerCount;
            if (_banner != null)
            {
                _banner.EnableInClassList("hidden", strikers == 0);
                SetText(_banner, CrewText.StrikeBanner(strikers));
            }
        }

        static void SetText(Label l, string text)
        {
            if (l != null && l.text != text) l.text = text;
        }

        /// <summary>Everything that changes the list's layout or a button's state.</summary>
        string Key()
        {
            if (_svc == null) return "";
            var sb = _keyBuilder; sb.Clear();
            double money = _svc.Money, payroll = _svc.Payroll;   // once, not per worker (C10c)
            var cfg = _svc.Config;
            sb.Append(_svc.Beds).Append('|');
            foreach (var def in _svc.Config.Roles)
                if (def.hireable) sb.Append((int)_svc.CanHire(def.id)).Append(',');
            sb.Append('|');
            foreach (var w in _svc.Roster)
                sb.Append(w.id).Append(w.role).Append(w.level).Append(w.postPosKey).Append(w.striking ? 'S' : 's')
                  .Append(w.buildMode).Append((int)CrewRules.CanPromote(cfg, w, payroll, money)).Append(_retrainOpen.Contains(w.id) ? 'R' : 'r')
                  .Append(w.routeFrom).Append('>').Append(w.routeTo).Append(';');
            sb.Append(_routeOpen).Append(_routePickUp ? 'P' : 'D').Append((int)_view).Append(Sub);
            if (_view == CrewView.Routes)
            {
                // The status lines: what each carries, or why it waits (owner 2026-12-10).
                foreach (var w in _svc.Roster)
                    if (w.role == CrewRules.Transporter) sb.Append(w.haulPhase).Append(w.haulItem).Append(w.haulDest).Append(',');
                foreach (var kv in _svc.RouteWaits()) sb.Append(kv.Key).Append((int)kv.Value.why).Append(kv.Value.about).Append(kv.Value.item).Append(';');
            }
            return sb.ToString();
        }

        public void Refresh()
        {
            _dirty = false;
            if (_list == null || _svc == null || !_svc.IsLive) return;
            _shown = Key();
            _list.Clear();
            ClearGrids(_list);
            var cfg = _svc.Config;
            BuildSubTabs();
            string sub = Sub;

            if (_view == CrewView.Hiring)
            {
                // One card per role, three a row like the recipe cards (owner 2026-12-10).
                var page = Grid(_list);
                foreach (var def in cfg.Roles)
                {
                    if (!def.hireable || !CrewMenu.ShowsRole(sub, def.id)) continue;
                    page.Add(BuildRoleCard(def, cfg));
                }
                var tip = Hint(Loc.Ui("Tip: open a building and tap Hire there to hire and post a worker in one go."));
                tip.AddToClassList("crew-hire-tip");
                _list.Add(tip);
            }
            else
            {
                var shown = new List<CrewWorkerSaveData>();
                foreach (var w in _svc.Roster) if (CrewMenu.ShowsRole(sub, w.role)) shown.Add(w);
                BuildRetrainPicker(cfg);
                _list.Add(Title(Loc.Ui("Workers ({0})", shown.Count)));
                if (_svc.Roster.Count == 0) _list.Add(Hint(Loc.Ui("Nobody hired yet. Hire on the Hiring tab.")));
                bool anyBuilder = false;
                foreach (var w in shown) anyBuilder |= w.role == CrewRules.Builder;
                if (anyBuilder) _list.Add(Hint(CrewText.BuilderModeHint));   // what Build and Maintain mean, over the cards that switch them
                var page = Grid(_list);
                foreach (var w in shown) page.Add(BuildWorkerCard(w, cfg));
            }
            LayOutGrids(_list);
            RefreshRoutes();
        }

        /// <summary>The sub-tabs of the current view: by job on Hiring and Crew, Waiting / Moving on Jobs, On a route / Free on Routes.</summary>
        void BuildSubTabs()
        {
            if (_subTabs == null || _svc == null) return;
            IList<string> tabs;
            if (_view == CrewView.Jobs) tabs = CrewMenu.JobTabs;
            else if (_view == CrewView.Routes) tabs = CrewMenu.RouteTabs;
            else
            {
                var hireable = new List<string>();
                foreach (var def in _svc.Config.Roles) if (def.hireable) hireable.Add(def.id);
                HashSet<string> held = null;
                if (_view == CrewView.Crew)
                {
                    held = new HashSet<string>();
                    foreach (var w in _svc.Roster) held.Add(w.role);
                }
                tabs = CrewMenu.RoleTabs(hireable, held);
            }
            string pick = CrewMenu.Pick(Sub, tabs);
            _sub[_view] = pick;

            string sig = (int)_view + ":" + string.Join(",", tabs) + ":" + pick;
            if (_subTabs.userData as string == sig) return;
            _subTabs.userData = sig;
            _subTabs.Clear();
            foreach (var t in tabs)
            {
                string tab = t;
                var b = new Button(() => PickSub(tab)) { text = CrewMenu.TabLabel(tab), name = "crew-sub-" + tab };
                b.AddToClassList("research-tab");
                b.EnableInClassList("research-tab--selected", tab == pick);
                _subTabs.Add(b);
            }
        }

        void PickSub(string tab)
        {
            if (Sub == tab) return;
            _sub[_view] = tab;
            _retrainOpen.Clear();
            _routeOpen = -1;
            if (_view == CrewView.Jobs) { BuildSubTabs(); RefreshJobs(); }
            else Refresh();
            var list = _view == CrewView.Jobs ? _jobsList : _view == CrewView.Routes ? _routesList : _list;
            if (list != null) list.scrollOffset = Vector2.zero;
        }

        // ── Card grids (owner 2026-12-10) ───────────────────────────────────

        /// <summary>A new page of cards at the end of <paramref name="list"/>, laid out three a row by <see cref="LayOutGrids"/>.</summary>
        VisualElement Grid(ScrollView list)
        {
            var page = new VisualElement();
            page.AddToClassList("builder-page");
            page.AddToClassList("crew-cards");
            list.Add(page);
            if (!_grids.TryGetValue(list, out var pages)) _grids[list] = pages = new List<VisualElement>();
            pages.Add(page);
            return page;
        }

        void ClearGrids(ScrollView list)
        {
            if (list != null && _grids.TryGetValue(list, out var pages)) pages.Clear();
        }

        // Card widths for the list's width; runs after each rebuild and whenever the width changes (the scroller appearing, a rotation).
        void LayOutGrids(ScrollView list)
        {
            if (list == null || !_grids.TryGetValue(list, out var pages) || pages.Count == 0) return;
            float width = list.contentViewport.resolvedStyle.width;
            if (float.IsNaN(width) || width <= 0f) return;   // not laid out yet: the geometry event follows
            var layout = BuilderGrid.For(width, RecipeMenu.CardWidth);
            foreach (var page in pages) BuilderGrid.Apply(page, layout);
        }

        static VisualElement Card()
        {
            var card = new VisualElement();
            card.AddToClassList("recipe-card");
            card.AddToClassList("crew-card");
            return card;
        }

        static Label CardName(string text)
        {
            var l = Text(text, "recipe-name");
            l.AddToClassList("recipe-card__name");
            return l;
        }

        static VisualElement Spacer()
        {
            var spacer = new VisualElement();
            spacer.AddToClassList("recipe-card__spacer");
            return spacer;
        }

        // Fixed text heights (owner 2026-12-10): a card's text changes while the panel is open (a status, a route end, a fee),
        // and a line more or less moved every card in its row. Each changing text keeps room for a set number of lines at
        // its own font size (the Text size setting scales it), and longer text ends in "...".
        const float LineHeight = 1.32f;   // a line's height per pixel of font size
        static readonly Dictionary<string, float> _fontSizes = new();   // measured font size per text style, so a rebuilt card is right from its first frame

        static T Lines<T>(T el, int lines) where T : VisualElement
        {
            if (el == null) return el;
            string key = string.Join(".", el.GetClasses()) + "/" + lines;
            el.AddToClassList("crew-fixed-lines");
            if (_fontSizes.TryGetValue(key, out var known)) SetLines(el, lines, known);
            el.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                float size = el.resolvedStyle.fontSize;
                if (size <= 0f) return;
                _fontSizes[key] = size;
                SetLines(el, lines, size);
            });
            return el;
        }

        static void SetLines(VisualElement el, int lines, float fontSize)
        {
            var r = el.resolvedStyle;
            float pad = Pos(r.paddingTop) + Pos(r.paddingBottom) + Pos(r.borderTopWidth) + Pos(r.borderBottomWidth);
            float height = Mathf.Ceil(lines * fontSize * LineHeight + pad);
            if (el.style.height.keyword == StyleKeyword.Undefined && Mathf.Approximately(el.style.height.value.value, height)) return;
            el.style.height    = height;
            el.style.minHeight = height;
            el.style.maxHeight = height;
        }

        static float Pos(float v) => float.IsNaN(v) || v < 0f ? 0f : v;

        static Button CardButton(string text)
        {
            var b = new Button { text = text };
            b.AddToClassList("craft-btn");
            b.AddToClassList("crew-card-btn");
            return b;
        }

        /// <summary>
        /// The Routes view (menu rethink 2026-12-10): one card per transporter with its status and its From and To. An open
        /// picker shows full width above the cards (owner 2026-12-10: cards, three a row).
        /// </summary>
        void RefreshRoutes()
        {
            if (_routesList == null) return;
            var offset = _routesList.scrollOffset;
            _routesList.Clear();
            ClearGrids(_routesList);
            _routesList.Add(Hint(Loc.Ui("A transporter with a route works only that route and waits when it has nothing to carry. Leave both ends on Any to help wherever it is needed.")));
            // Numbered in id order, as the Jobs view numbers them (CrewService.BuildJobView), so #2 is the same worker in both.
            var transporters = new List<CrewWorkerSaveData>();
            foreach (var w in _svc.Roster) if (w.role == CrewRules.Transporter) transporters.Add(w);
            transporters.Sort((a, b) => a.id.CompareTo(b.id));
            var open = _routeOpen >= 0 ? CrewRules.Find(_svc.Roster, _routeOpen) : null;
            if (open != null) BuildRoutePicker(open);
            var waits = _svc.RouteWaits();
            string sub = _sub.TryGetValue(CrewView.Routes, out var rs) ? rs : CrewMenu.All;
            var page = Grid(_routesList);
            foreach (var w in transporters)
            {
                if (!CrewMenu.ShowsRoute(sub, w.routeFrom != CrewRoutes.Any || w.routeTo != CrewRoutes.Any)) continue;
                var card = Card();
                card.EnableInClassList("crew-worker--strike", w.striking);
                card.Add(Lines(CardName(CrewText.WorkerName(_svc.Roster, w)), 2));   // "Transporter #2 L1", as everywhere
                card.Add(Lines(CardText(w.striking ? Loc.Ui("On strike") : "", "recipe-lock-hint"), 1));   // its line is kept, so a strike moves nothing
                waits.TryGetValue(w.id, out var wait);
                var status = CardText(CrewText.RouteStatus(w, wait.why, wait.about, wait.item, RouteEndName,
                                                           id => id >= 0 ? (ItemDatabase.Instance?.Get(id)?.DisplayName ?? "") : "?"),
                                      "crew-route-status");
                status.EnableInClassList("crew-route-status--waiting", w.haulPhase == 0);
                card.Add(Lines(status, 3));   // the status changes every few seconds: a fixed three lines
                card.Add(Spacer());
                card.Add(Lines(RouteButton(w.id, true, Loc.Ui("From: {0}", RouteEndName(w.routeFrom))), 2));
                card.Add(Lines(RouteButton(w.id, false, Loc.Ui("To: {0}", RouteEndName(w.routeTo))), 2));
                page.Add(card);
            }
            if (transporters.Count == 0) _routesList.Add(Hint(Loc.Ui("No transporters hired yet. Hire one on the Hiring tab.")));
            else if (page.childCount == 0) _routesList.Add(Hint(sub == CrewMenu.Routed ? Loc.Ui("No transporter has a route yet.") : Loc.Ui("Every transporter has a route.")));
            LayOutGrids(_routesList);
            _routesList.scrollOffset = open != null ? Vector2.zero : offset;   // an open picker is at the top
        }

        /// <summary>A Hiring card: the role, what it does, its pay and how many are hired, and Hire at the bottom.</summary>
        VisualElement BuildRoleCard(CrewRoleDef def, CrewConfig cfg)
        {
            int hired = 0;
            foreach (var w in _svc.Roster) if (w.role == def.id) hired++;
            var card = Card();
            card.name = "crew-hire-" + def.id;
            card.Add(Lines(CardName(CrewText.RoleName(def.id)), 1));
            card.Add(Lines(CardText(CrewMenu.RoleBlurb(def.id), "recipe-card__method"), 3));
            card.Add(CardText(Loc.Ui("{0}/min at L1", MoneyFormat.Format(CrewRules.Salary(cfg, def.id, 1))), "recipe-card__meta"));
            card.Add(CardText(Loc.Ui("{0} hired", hired), "recipe-card__meta"));

            var why = _svc.CanHire(def.id);
            card.Add(Lines(CardText(why != CrewResult.Ok ? CrewText.Reason(why) : "", "recipe-lock-hint"), 2));   // kept when empty
            card.Add(Spacer());
            var hire = CardButton(Loc.Ui("Hire"));
            hire.SetEnabled(why == CrewResult.Ok);
            string role = def.id;
            ListTapRouter.Register(_list, hire, () => Act(_svc.Hire(role, out _)));
            card.Add(hire);
            return card;
        }

        static Label CardText(string text, string style)
        {
            var l = Text(text, "recipe-card__hint");
            l.AddToClassList(style);
            return l;
        }

        /// <summary>
        /// A worker card (owner 2026-12-10): name and level, pay or strike, its post (tap to go there), a builder's Build | Maintain
        /// switch (C6c, saved per builder), then Promote and Retrain / Fire.
        /// </summary>
        VisualElement BuildWorkerCard(CrewWorkerSaveData w, CrewConfig cfg)
        {
            var card = Card();
            card.EnableInClassList("crew-worker--strike", w.striking);
            card.Add(Lines(CardName(CrewText.WorkerName(_svc.Roster, w)), 2));
            card.Add(Lines(CardText(w.striking ? Loc.Ui("On strike") : MoneyFormat.Format(CrewRules.Salary(cfg, w.role, w.level)) + Loc.Ui("/min"),
                              w.striking ? "recipe-lock-hint" : "recipe-card__meta"), 1));

            // Where it stands. Tapping it selects (and pans to) the building.
            var post = CardButton(CrewText.PostText(w.postPosKey >= 0 ? _svc.BuildingNameAt(w.postPosKey) : null, w.postPosKey));
            post.AddToClassList("crew-card-post");
            post.SetEnabled(w.postPosKey >= 0);
            int posKey = w.postPosKey;
            ListTapRouter.Register(_list, post, () => _hud?.FocusCrewBuilding(posKey));
            card.Add(Lines(post, 2));

            int id = w.id;
            if (w.role == CrewRules.Builder)
            {
                var sw = new VisualElement();
                sw.AddToClassList("crew-mode-switch");
                sw.AddToClassList("crew-card-pair");
                foreach (int mode in new[] { CrewWear.ModeBuild, CrewWear.ModeMaintain })
                {
                    var b = new Button { text = CrewText.BuilderMode(mode) };
                    b.AddToClassList("craft-btn");
                    b.EnableInClassList("crew-mode--on", w.buildMode == mode);
                    int m = mode;
                    ListTapRouter.Register(_list, b, () =>
                    {
                        if (_svc.SetBuilderMode(id, m)) SaveManager.Instance?.SaveLocal();
                        Refresh();
                    });
                    sw.Add(b);
                }
                card.Add(sw);
            }

            var promoteWhy = _svc.CanPromote(id);
            bool promoteHint = promoteWhy != CrewResult.Ok && promoteWhy != CrewResult.MaxLevel;
            card.Add(Lines(CardText(promoteHint ? CrewText.Reason(promoteWhy) : "", "recipe-lock-hint"), 2));   // kept when empty
            card.Add(Spacer());
            string fee = promoteWhy == CrewResult.MaxLevel ? Loc.Ui("Top level")
                : Loc.Ui("Promote {0}", MoneyFormat.Format(CrewRules.PromotionFee(cfg, w.role, w.level)));
            var promote = CardButton(fee);
            promote.SetEnabled(promoteWhy == CrewResult.Ok);
            ListTapRouter.Register(_list, promote, () => Act(_svc.Promote(id)));
            card.Add(Lines(promote, 2));

            var pair = new VisualElement();
            pair.AddToClassList("crew-card-pair");
            var retrain = new Button { text = Loc.Ui("Retrain") };
            retrain.AddToClassList("craft-btn");
            retrain.EnableInClassList("crew-route--on", _retrainOpen.Contains(id));
            ListTapRouter.Register(_list, retrain, () =>
            {
                bool wasOpen = _retrainOpen.Contains(id);
                _retrainOpen.Clear();   // one picker at a time, at the top of the list
                if (!wasOpen) _retrainOpen.Add(id);
                Refresh();
                if (!wasOpen) _list.scrollOffset = Vector2.zero;
            });
            pair.Add(retrain);
            var fire = new Button { text = Loc.Ui("Fire") };
            fire.AddToClassList("craft-btn");
            ListTapRouter.Register(_list, fire, () =>
                ConfirmPrompt.Show(Loc.Ui("Fire this worker?"),
                    Loc.Ui("{0} {1} leaves the crew and frees a bed. There is no refund.", CrewText.RoleName(w.role), CrewText.LevelText(w.level)),
                    Loc.Ui("Fire"), () => Act(_svc.Fire(id))));
            pair.Add(fire);
            card.Add(pair);
            return card;
        }

        /// <summary>The open retrain picker, full width at the top of the Crew list: who, what it means, and the other roles.</summary>
        void BuildRetrainPicker(CrewConfig cfg)
        {
            CrewWorkerSaveData w = null;
            foreach (int id in _retrainOpen) { w = CrewRules.Find(_svc.Roster, id); break; }
            if (w == null) { _retrainOpen.Clear(); return; }
            var box = new VisualElement();
            box.AddToClassList("crew-picker");
            box.Add(Text(CrewText.WorkerName(_svc.Roster, w), "upgrade-row-name"));
            box.Add(Hint(Loc.Ui("Retrain to another role: free, keeps the level, drops the post.")));
            var picker = new VisualElement();
            picker.AddToClassList("crew-role-picker");
            int wid = w.id;
            foreach (var def in cfg.Roles)
            {
                if (!def.hireable || def.id == w.role) continue;
                string to = def.id;
                var b = new Button { text = CrewText.RoleName(to) };
                b.AddToClassList("craft-btn");
                ListTapRouter.Register(_list, b, () => { _retrainOpen.Remove(wid); Act(_svc.Retrain(wid, to)); });
                picker.Add(b);
            }
            box.Add(picker);
            _list.Add(box);
        }

        // ── Transporter routes (owner 2026-12-09) ───────────────────────────

        /// <summary>The open route picker, full width at the top of the Routes list: whose end it sets, then the buildings, "Any" first.</summary>
        void BuildRoutePicker(CrewWorkerSaveData w)
        {
            int id = w.id;
            var box = new VisualElement();
            box.AddToClassList("crew-picker");
            box.Add(Text(CrewText.WorkerName(_svc.Roster, w), "upgrade-row-name"));
            box.Add(Hint(_routePickUp
                ? Loc.Ui("Picks up only here.")
                : Loc.Ui("Delivers only here.")));
            var grid = new VisualElement();
            grid.AddToClassList("crew-route-grid");
            int current = _routePickUp ? w.routeFrom : w.routeTo;
            grid.Add(RouteTile(id, CrewRoutes.Any, Loc.Ui("Any"), null, current == CrewRoutes.Any, null));
            var world = Unity.Entities.World.DefaultGameObjectInjectionWorld;
            foreach (var c in _svc.RouteChoices(_routePickUp))
            {
                // Under the name, what it harvests or makes ("Coal", "Pig Iron"), so two harvesters tell apart (owner 2026-12-10).
                string item = world != null && world.IsCreated
                    ? string.Join(", ", HUDBuildingInspectorSubController.OutputNames(world.EntityManager, c.Entity)) : null;
                grid.Add(RouteTile(id, c.Key, c.Name, c.Building != null ? c.Building.icon : null, current == c.Key, item));
            }
            box.Add(grid);
            _routesList.Add(box);
        }

        Button RouteButton(int id, bool pickUp, string text)
        {
            var b = CardButton(text);
            b.EnableInClassList("crew-route--on", _routeOpen == id && _routePickUp == pickUp);
            ListTapRouter.Register(_routesList, b, () =>
            {
                bool same = _routeOpen == id && _routePickUp == pickUp;
                _routeOpen = same ? -1 : id;
                _routePickUp = pickUp;
                Refresh();
            });
            return b;
        }

        Button RouteTile(int id, int key, string name, Sprite icon, bool on, string item)
        {
            var tile = new Button { text = "" };
            tile.AddToClassList("crew-route-tile");
            tile.EnableInClassList("crew-route--on", on);
            var img = icon != null ? HudText.MakeItemIcon(icon, "crew-route-icon") : null;
            if (img != null) tile.Add(img);
            tile.Add(Text(name, "crew-route-name"));
            if (!string.IsNullOrEmpty(item)) tile.Add(Text(item, "crew-route-item"));
            bool pickUp = _routePickUp;
            ListTapRouter.Register(_routesList, tile, () =>
            {
                var w = CrewRules.Find(_svc.Roster, id);
                if (w != null && _svc.SetRoute(id, pickUp ? key : w.routeFrom, pickUp ? w.routeTo : key)) SaveManager.Instance?.SaveLocal();
                _routeOpen = -1;
                Refresh();
            });
            return tile;
        }

        string RouteEndName(int key) =>
            key == CrewRoutes.Any ? Loc.Ui("Any") : _svc.NumberedNameAt(key) ?? Loc.Ui("Any");

        void Act(CrewResult r)
        {
            if (r != CrewResult.Ok) InventoryPopupController.NotifyWarning(CrewText.Reason(r));
            else SaveManager.Instance?.SaveLocal();
            Refresh();
        }

        static Label Text(string text, string style)
        {
            var l = new Label(text);
            l.AddToClassList(style);
            return l;
        }

        static Label Title(string text) => Text(text, "crew-section-title");
        static Label Hint(string text)  => Text(text, "crew-hint");
    }
}
