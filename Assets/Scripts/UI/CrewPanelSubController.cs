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
            if (_showJobs && Time.unscaledTime >= _nextJobs) RefreshJobs();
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
            if (view == CrewView.Jobs) RefreshJobs();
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

        /// <summary>Rebuilds the Jobs view (once a second while open): summary, waiting needs, hauls under way.</summary>
        void RefreshJobs()
        {
            _nextJobs = Time.unscaledTime + 1f;
            if (_jobsList == null || _svc == null || !_svc.IsLive) return;
            var m = _svc.BuildJobView();
            var offset = _jobsList.scrollOffset;
            _jobsList.Clear();
            if (m == null) { _jobsList.Add(Hint(Loc.Ui("No transporters at work yet."))); return; }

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

            _jobsList.Add(Title(Loc.Ui("Waiting ({0})", m.JobsWaiting)));
            if (m.Waiting.Count == 0) _jobsList.Add(Hint(Loc.Ui("Nothing is waiting.")));
            foreach (var r in m.Waiting)
            {
                var row = JobRow(r.Item);
                string name = r.BuildingName;
                row.Add(Text(Loc.Ui("{0}: {1}", name, r.Text), "crew-job-text"));
                var badge = Text(r.IsOrder ? r.TruckBadge : r.IsLab ? r.LabBadge : r.IsSite ? r.SiteBadge : r.IsCoal ? r.CoalBadge : CrewPriorities.Label(r.Priority), "crew-job-badge");
                if (r.IsOrder) badge.AddToClassList("crew-job-badge--truck");   // C5a: a truck's order at the dock
                else if (r.IsLab) badge.AddToClassList("crew-job-badge--lab");   // C5b: research goods wanted at the lab
                else if (r.IsSite) badge.AddToClassList("crew-job-badge--lab");   // C11d: a Dyson Sphere part wanted at the megastructure site (the lab's look)
                else if (r.IsCoal) badge.AddToClassList("crew-job-badge--coal");   // C6a: coal wanted at a power plant
                else if (r.Priority == CrewPriority.High) badge.AddToClassList("crew-job-badge--high");
                else if (r.Priority == CrewPriority.Off) badge.AddToClassList("crew-job-badge--off");
                row.Add(badge);
                _jobsList.Add(row);
            }
            if (m.WaitingMore > 0) _jobsList.Add(Hint(m.MoreText));

            _jobsList.Add(Title(Loc.Ui("Moving ({0})", m.Moving.Count)));
            if (m.Moving.Count == 0) _jobsList.Add(Hint(Loc.Ui("No hauls under way.")));
            foreach (var r in m.Moving)
            {
                var row = JobRow(r.Item);
                row.Add(Text(Loc.Ui("#{0}: {1} x{2}, {3}, {4}", r.Number, r.ItemName, r.Qty, r.RouteText, r.PhaseText), "crew-job-text"));
                _jobsList.Add(row);
            }
            _jobsList.scrollOffset = offset;
        }

        static VisualElement JobRow(int ecsItem)
        {
            var row = new VisualElement();
            row.AddToClassList("upgrade-row");
            row.AddToClassList("crew-job-row");
            var icon = ecsItem >= 0 ? HudText.MakeItemIcon(ItemDatabase.Instance?.Get(ecsItem)?.icon, "crew-job-icon") : null;
            if (icon != null) row.Add(icon);
            return row;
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
            sb.Append(_routeOpen).Append(_routePickUp ? 'P' : 'D').Append((int)_view);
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
            var cfg = _svc.Config;

            if (_view == CrewView.Hiring)
            {
                foreach (var def in cfg.Roles)
                {
                    if (!def.hireable) continue;
                    BuildRoleRow(def, cfg);
                }
                _list.Add(Hint(Loc.Ui("Tip: open a building and tap Hire there to hire and post a worker in one go.")));
            }
            else
            {
                BuildBuildersArea();
                _list.Add(Title(Loc.Ui("Workers ({0})", _svc.Roster.Count)));
                if (_svc.Roster.Count == 0) _list.Add(Hint(Loc.Ui("Nobody hired yet. Hire on the Hiring tab.")));
                foreach (var w in new List<CrewWorkerSaveData>(_svc.Roster))
                    BuildWorkerRow(w, cfg);
            }
            RefreshRoutes();
        }

        /// <summary>
        /// The Routes view (menu rethink 2026-12-10): one row per transporter with its From and To. Moved out of the worker
        /// rows, where the open picker pushed every row below it down the list.
        /// </summary>
        void RefreshRoutes()
        {
            if (_routesList == null) return;
            var offset = _routesList.scrollOffset;
            _routesList.Clear();
            _routesList.Add(Hint(Loc.Ui("A transporter with a route works only that route and waits when it has nothing to carry. Leave both ends on Any to help wherever it is needed.")));
            // Numbered in id order, as the Jobs view numbers them (CrewService.BuildJobView), so #2 is the same worker in both.
            var transporters = new List<CrewWorkerSaveData>();
            foreach (var w in _svc.Roster) if (w.role == CrewRules.Transporter) transporters.Add(w);
            transporters.Sort((a, b) => a.id.CompareTo(b.id));
            var waits = _svc.RouteWaits();
            foreach (var w in transporters)
            {
                var row = Row();
                row.EnableInClassList("crew-worker--strike", w.striking);
                var head = new VisualElement();
                head.AddToClassList("crew-row-head");
                head.Add(Text(CrewText.WorkerName(_svc.Roster, w), "upgrade-row-name"));   // "Transporter #2 L1", as everywhere
                if (w.striking) head.Add(Text(Loc.Ui("On strike"), "upgrade-row-desc"));
                row.Add(head);
                waits.TryGetValue(w.id, out var wait);
                var status = Text(CrewText.RouteStatus(w, wait.why, wait.about, wait.item, RouteEndName,
                                                       id => id >= 0 ? (ItemDatabase.Instance?.Get(id)?.DisplayName ?? "") : "?"),
                                  "crew-route-status");
                status.EnableInClassList("crew-route-status--waiting", w.haulPhase == 0);
                row.Add(status);
                BuildRoute(row, w);
                _routesList.Add(row);
            }
            if (transporters.Count == 0) _routesList.Add(Hint(Loc.Ui("No transporters hired yet. Hire one on the Hiring tab.")));
            _routesList.scrollOffset = offset;
        }

        void BuildRoleRow(CrewRoleDef def, CrewConfig cfg)
        {
            int hired = 0;
            foreach (var w in _svc.Roster) if (w.role == def.id) hired++;
            var row = Row();
            row.AddToClassList("crew-role-row");   // one line: name and pay, Hire at the end
            var head = new VisualElement();
            head.AddToClassList("crew-row-head");
            head.Add(Text(CrewText.RoleName(def.id), "upgrade-row-name"));
            head.Add(Text(Loc.Ui("{0}/min at L1, {1} hired", MoneyFormat.Format(CrewRules.Salary(cfg, def.id, 1)), hired), "upgrade-row-desc"));
            row.Add(head);

            var why = _svc.CanHire(def.id);
            var buttons = new VisualElement();
            buttons.AddToClassList("crew-row-buttons");
            var hire = new Button { text = Loc.Ui("Hire") };
            hire.AddToClassList("craft-btn");
            hire.SetEnabled(why == CrewResult.Ok);
            string role = def.id;
            ListTapRouter.Register(_list, hire, () => Act(_svc.Hire(role, out _)));
            buttons.Add(hire);
            row.Add(buttons);
            if (why != CrewResult.Ok) row.Add(Hint(CrewText.Reason(why)));
            _list.Add(row);
        }

        /// <summary>
        /// The Builders area (owner 2026-12-10: the one place builders are set, no longer on every building card): each
        /// builder with a Build | Maintain switch (C6c, saved per builder), and what the two mean.
        /// </summary>
        void BuildBuildersArea()
        {
            var builders = new List<CrewWorkerSaveData>();
            foreach (var w in _svc.Roster) if (w.role == CrewRules.Builder) builders.Add(w);
            if (builders.Count == 0) return;
            _list.Add(Title(Loc.Ui("Builders ({0})", builders.Count)));
            foreach (var w in builders)
            {
                var row = Row();
                row.AddToClassList("crew-builder-row");
                row.Add(Text(CrewText.WorkerName(_svc.Roster, w), "upgrade-row-name"));
                var sw = new VisualElement();
                sw.AddToClassList("crew-mode-switch");
                foreach (int mode in new[] { CrewWear.ModeBuild, CrewWear.ModeMaintain })
                {
                    var b = new Button { text = CrewText.BuilderMode(mode) };
                    b.AddToClassList("craft-btn");
                    b.EnableInClassList("crew-mode--on", w.buildMode == mode);
                    int id = w.id, m = mode;
                    ListTapRouter.Register(_list, b, () =>
                    {
                        if (_svc.SetBuilderMode(id, m)) SaveManager.Instance?.SaveLocal();
                        Refresh();
                    });
                    sw.Add(b);
                }
                row.Add(sw);
                _list.Add(row);
            }
            _list.Add(Hint(CrewText.BuilderModeHint));
        }

        void BuildWorkerRow(CrewWorkerSaveData w, CrewConfig cfg)
        {
            var row = Row();
            row.EnableInClassList("crew-worker--strike", w.striking);
            var head = new VisualElement();
            head.AddToClassList("crew-row-head");
            head.Add(Text(CrewText.WorkerName(_svc.Roster, w), "upgrade-row-name"));
            head.Add(Text(w.striking ? Loc.Ui("On strike") : MoneyFormat.Format(CrewRules.Salary(cfg, w.role, w.level)) + Loc.Ui("/min"),
                          "upgrade-row-desc"));
            row.Add(head);

            // Where it stands. Tapping it selects (and pans to) the building.
            var post = new Button { text = CrewText.PostText(w.postPosKey >= 0 ? _svc.BuildingNameAt(w.postPosKey) : null, w.postPosKey) };
            post.AddToClassList("craft-btn");
            post.SetEnabled(w.postPosKey >= 0);
            int posKey = w.postPosKey;
            ListTapRouter.Register(_list, post, () => _hud?.FocusCrewBuilding(posKey));
            row.Add(post);

            int id = w.id;
            var buttons = new VisualElement();
            buttons.AddToClassList("crew-row-buttons");

            var promoteWhy = _svc.CanPromote(id);
            string fee = promoteWhy == CrewResult.MaxLevel ? Loc.Ui("Top level")
                : Loc.Ui("Promote {0}", MoneyFormat.Format(CrewRules.PromotionFee(cfg, w.role, w.level)));
            var promote = new Button { text = fee };
            promote.AddToClassList("craft-btn");
            promote.SetEnabled(promoteWhy == CrewResult.Ok);
            ListTapRouter.Register(_list, promote, () => Act(_svc.Promote(id)));
            buttons.Add(promote);

            var retrain = new Button { text = Loc.Ui("Retrain") };
            retrain.AddToClassList("craft-btn");
            ListTapRouter.Register(_list, retrain, () =>
            {
                if (!_retrainOpen.Remove(id)) _retrainOpen.Add(id);
                Refresh();
            });
            buttons.Add(retrain);

            var fire = new Button { text = Loc.Ui("Fire") };
            fire.AddToClassList("craft-btn");
            ListTapRouter.Register(_list, fire, () =>
                ConfirmPrompt.Show(Loc.Ui("Fire this worker?"),
                    Loc.Ui("{0} {1} leaves the crew and frees a bed. There is no refund.", CrewText.RoleName(w.role), CrewText.LevelText(w.level)),
                    Loc.Ui("Fire"), () => Act(_svc.Fire(id))));
            buttons.Add(fire);
            row.Add(buttons);
            if (promoteWhy != CrewResult.Ok && promoteWhy != CrewResult.MaxLevel) row.Add(Hint(CrewText.Reason(promoteWhy)));

            if (_retrainOpen.Contains(id))
            {
                row.Add(Hint(Loc.Ui("Retrain to another role: free, keeps the level, drops the post.")));
                var picker = new VisualElement();
                picker.AddToClassList("crew-role-picker");
                foreach (var def in cfg.Roles)
                {
                    if (!def.hireable || def.id == w.role) continue;
                    string to = def.id;
                    var b = new Button { text = CrewText.RoleName(to) };
                    b.AddToClassList("craft-btn");
                    ListTapRouter.Register(_list, b, () => { _retrainOpen.Remove(id); Act(_svc.Retrain(id, to)); });
                    picker.Add(b);
                }
                row.Add(picker);
            }
            _list.Add(row);
        }

        // ── Transporter routes (owner 2026-12-09) ───────────────────────────

        /// <summary>A transporter's From and To buttons; the open one shows a grid of buildings to pick from, "Any" first.</summary>
        void BuildRoute(VisualElement row, CrewWorkerSaveData w)
        {
            int id = w.id;
            var ends = new VisualElement();
            ends.AddToClassList("crew-row-buttons");
            ends.Add(RouteButton(id, true, Loc.Ui("From: {0}", RouteEndName(w.routeFrom))));
            ends.Add(RouteButton(id, false, Loc.Ui("To: {0}", RouteEndName(w.routeTo))));
            row.Add(ends);
            if (_routeOpen != id) return;

            row.Add(Hint(_routePickUp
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
            row.Add(grid);
        }

        Button RouteButton(int id, bool pickUp, string text)
        {
            var b = new Button { text = text };
            b.AddToClassList("craft-btn");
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

        static VisualElement Row()
        {
            var row = new VisualElement();
            row.AddToClassList("upgrade-row");
            return row;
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
