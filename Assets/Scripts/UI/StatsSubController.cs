using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Populates the Statistics panel (stats-panel): net worth, value stored in buildings, automation income per
    /// second, the idle projection and the idle earnings cap. Sits as a component alongside HUDController on the same GameObject.
    /// With two or more worlds unlocked, world tabs (#782) split income and the idle projection by world
    /// (<see cref="WorldStats"/>); net worth and the cap stay totals.
    /// </summary>
    [RequireComponent(typeof(HUDController))]
    public class StatsSubController : MonoBehaviour
    {
        internal static string Footnote =>
            Loc.Ui("Idle payout is estimated from your factory layout when you leave, so it can differ slightly.");

        private VisualElement _panel;
        internal static string StoredSubtitle =>
            Loc.Ui("Items waiting in building inputs and outputs. If this keeps climbing, something downstream can't keep up.");

        private Label _netWorthValue, _storedValue, _storedSub, _incomeValue, _incomeSub, _idleValue, _idleSub, _capValue, _footnote;
        private HUDController _hud;
        private IncomeRateTracker _tracker;
        private IVisualElementScheduledItem _ticker;

        // World tabs (#782): -1 = All, else a world index. Rebuilt only when the unlocked set or the choice changes.
        private VisualElement _worldTabs;
        private Label _worldNote;
        private int _worldTab = -1;
        private string _tabsKey;
        private WorldDatabaseSO _worldDb;
        private SiteDatabaseSO _siteDb;

        public void Init(VisualElement root, HUDController hud)
        {
            _hud         = hud;
            _panel       = root.Q("stats-panel");
            _netWorthValue = root.Q<Label>("stats-networth-value");
            _storedValue = root.Q<Label>("stats-stored-value");
            _storedSub   = root.Q<Label>("stats-stored-sub");
            _incomeValue = root.Q<Label>("stats-income-value");
            _incomeSub   = root.Q<Label>("stats-income-sub");
            _idleValue   = root.Q<Label>("stats-idle-value");
            _idleSub     = root.Q<Label>("stats-idle-sub");
            _capValue    = root.Q<Label>("stats-cap-value");
            _footnote    = root.Q<Label>("stats-footnote");
            if (_panel == null) GameLogger.Warning("[Stats] stats-panel not found in GameHUD.uxml");
            _ticker = null; // the UI was rebuilt; schedule on the new panel

            // World tabs under the header, like the Research panel's.
            _worldTabs = null;
            _worldNote = null;
            _tabsKey   = null;
            var list = root.Q("stats-list");
            if (_panel != null && list != null)
            {
                _worldTabs = new VisualElement { name = "stats-world-tabs" };
                _worldTabs.AddToClassList("research-tabs");
                _panel.Insert(_panel.IndexOf(list), _worldTabs);
                _worldNote = new Label { name = "stats-world-note" };
                _worldNote.AddToClassList("upgrade-row-desc");
                list.Insert(0, _worldNote);
                HUDController.SetElementVisible(_worldTabs, false);
                HUDController.SetElementVisible(_worldNote, false);
            }
        }

        /// <summary>Opens on All, so the totals show first.</summary>
        public void ResetWorldTab() => _worldTab = -1;

        /// <summary>Fills the labels with current values.</summary>
        public void Refresh()
        {
            if (_panel == null) return;
            if (_tracker == null) _tracker = GetComponent<IncomeRateTracker>();

            double perSecond = _tracker != null ? _tracker.PerSecond : 0.0;

            var config   = GameBootstrap.Instance != null ? GameBootstrap.Instance.gameConfig : null;
            var upgrades = PersistentUpgradeService.Instance;
            var save     = SaveManager.Instance != null ? SaveManager.Instance.Current : null;

            float rate   = config != null ? OfflineCollectionService.GetEffectiveCollectionRate(config, upgrades) : 0f;
            float adMult = OfflineCollectionService.GetAdIdleMultiplier(save);
            float cap    = config != null ? OfflineCollectionService.GetEffectiveIdleCap(config, upgrades) : 0f;

            // Per world (#782): the world the player is in runs live; the others are paid from their layouts, in full
            // while the game is open (OtherWorldsIncome) and at the idle rate while it is closed.
            var worlds = UnlockedWorlds(out int activeWorld);
            RefreshWorldTabs(worlds);
            if (_worldTab >= 0 && IsCrewWorld(_worldTab))
            {
                RefreshCrewTab(save, _worldTab == activeWorld, rate, adMult, cap);
                return;
            }
            bool allTab    = _worldTab < 0;
            bool inThisTab = allTab || _worldTab == activeWorld;
            double paid    = OtherWorldsPaidMultiplier(save);
            var others = new List<double>();
            foreach (int w in worlds) if (w != activeWorld) others.Add(LayoutRate(save, w));
            double income  = allTab ? WorldStats.AllWorldsIncome(perSecond, Scaled(others, paid))
                                    : WorldStats.Income(inThisTab && _worldTab == activeWorld, perSecond, LayoutRate(save, _worldTab) * paid);
            double idleBase = allTab ? WorldStats.AllWorldsIncome(perSecond, others) : income;

            if (_netWorthValue != null) _netWorthValue.text = NetWorthText(ECSLoadBridge.Instance?.LiveNetWorth);
            if (_storedValue != null) _storedValue.text = inThisTab ? NetWorthText(ECSLoadBridge.Instance?.LiveStoredItemValue) : NetWorthText(null);
            if (_storedSub   != null) _storedSub.text   = inThisTab ? StoredSubtitle : AwayStoredSubtitle;
            if (_incomeValue != null) _incomeValue.text = IncomeText(income);
            if (_incomeSub   != null) _incomeSub.text   = allTab && others.Count > 0 ? AllIncomeSubtitle
                                                        : inThisTab ? Loc.Ui("Average over the last 60 s") : AwayIncomeSubtitle;
            if (_idleValue   != null) _idleValue.text   = IncomeText(IdleProjection(idleBase, rate, adMult));
            if (_idleSub     != null) _idleSub.text     = IdleSubtitle(rate, adMult);
            if (_capValue    != null) _capValue.text    = FormatCap(cap);
            if (_footnote    != null) _footnote.text    = Footnote;
        }

        // ---- The crew world's tab, in $ (owner 2026-12-10) ----

        private static bool IsCrewWorld(int world)
        {
            var w = WorldService.Instance?.GetWorld(world);
            return w != null && WorldGate.IsCrewWorld(w.id);
        }

        /// <summary>
        /// The crew world runs on money: its tab shows its lifetime money (what it adds to net worth), the goods held in its buildings, its
        /// income net of wages (the Crew panel's figure while you are there, the layout's away) and what that pays while away, all in $.
        /// </summary>
        private void RefreshCrewTab(SaveData save, bool here, float rate, float adMult, float cap)
        {
            var crew = CrewService.Instance;
            here &= crew != null && crew.IsLive;
            double perSecond = here ? (crew.HasNetIncome ? crew.NetIncomePerMinute / 60d : 0d) : LayoutMoneyRate(save, _worldTab);
            double lifetime  = ECSLoadBridge.Instance?.LiveLifetimeMoney ?? save?.currentRun?.lifetimeMoney ?? 0d;

            if (_netWorthValue != null) _netWorthValue.text = MoneyFormat.Format(lifetime);
            if (_storedValue != null) _storedValue.text = here ? MoneyFormat.Format(crew.StoredMoneyValue()) : NetWorthText(null);
            if (_storedSub   != null) _storedSub.text   = here ? StoredSubtitle : AwayStoredSubtitle;
            if (_incomeValue != null) _incomeValue.text = MoneyIncomeText(perSecond);
            if (_incomeSub   != null) _incomeSub.text   = !here ? AwayIncomeSubtitle
                                                        : crew.HasNetIncome ? CrewIncomeSubtitle : CrewIncomeWaitSubtitle;
            if (_idleValue   != null) _idleValue.text   = MoneyIncomeText(System.Math.Max(0d, IdleProjection(perSecond, rate, adMult)));
            if (_idleSub     != null) _idleSub.text     = IdleSubtitle(rate, adMult);
            if (_capValue    != null) _capValue.text    = FormatCap(cap);
            if (_footnote    != null) _footnote.text    = CrewFootnote;
        }

        private double LayoutMoneyRate(SaveData save, int world)
        {
            if (_worldDb == null) _worldDb = Resources.Load<WorldDatabaseSO>("WorldDatabase");
            if (_siteDb  == null) _siteDb  = Resources.Load<SiteDatabaseSO>("SiteDatabase");
            return WorldStats.LayoutMoneyRate(save, _worldDb, _siteDb, world);
        }

        /// <summary>"$2.40 /s", "$1.2K /s"; a crew paying more in wages than it earns shows "-$0.85 /s".</summary>
        internal static string MoneyIncomeText(double perSecond)
        {
            if (double.IsNaN(perSecond)) perSecond = 0d;
            double a = System.Math.Abs(perSecond);
            return (perSecond < 0d ? "-" : "") + MoneyFormat.Cents(a) + " /s";
        }

        internal static string CrewIncomeSubtitle => Loc.Ui("Earned minus wages, over the last 5 paydays");
        internal static string CrewIncomeWaitSubtitle => Loc.Ui("Measured from the first payday");
        internal static string CrewFootnote =>
            Loc.Ui("This world runs on money. Net worth here is what it has earned this run; it counts toward your total net worth.");

        /// <summary>Refresh once a second while the panel is open; pauses itself when it closes.</summary>
        public void StartTicker()
        {
            if (_panel == null) return;
            if (_ticker == null) _ticker = _panel.schedule.Execute(OnTick).Every(1000);
            else _ticker.Resume();
        }

        private void OnTick()
        {
            if (_panel == null || _panel.ClassListContains("hidden")) { _ticker?.Pause(); return; }
            Refresh();
        }

        // ---- World tabs (#782) ----

        // Unlocked world indices in order, and the one the player is in.
        private static List<int> UnlockedWorlds(out int active)
        {
            var list = new List<int>();
            var ws = WorldService.Instance;
            active = ws != null ? ws.ActiveIndex : 0;
            if (ws?.AllWorlds == null) return list;
            for (int i = 0; i < ws.AllWorlds.Count; i++)
                if (ws.AllWorlds[i] != null && ws.IsUnlocked(i) && !WorldGate.IsHidden(ws.AllWorlds[i].id)) list.Add(i);
            return list;
        }

        private double LayoutRate(SaveData save, int world)
        {
            if (_worldDb == null) _worldDb = Resources.Load<WorldDatabaseSO>("WorldDatabase");
            if (_siteDb  == null) _siteDb  = Resources.Load<SiteDatabaseSO>("SiteDatabase");
            return WorldStats.LayoutRate(save, _worldDb, _siteDb, world);
        }

        private void RefreshWorldTabs(List<int> worlds)
        {
            bool show = WorldStats.ShowTabs(worlds.Count);
            if (!show || !worlds.Contains(_worldTab)) _worldTab = -1;
            if (_worldNote != null)
            {
                _worldNote.text = WorldNote;
                HUDController.SetElementVisible(_worldNote, show && _worldTab >= 0);
            }
            if (_worldTabs == null) return;
            HUDController.SetElementVisible(_worldTabs, show);
            string key = show ? $"{string.Join(",", worlds)}|{_worldTab}|{Loc.Ui("All")}" : "";
            if (key == _tabsKey) return;
            _tabsKey = key;
            _worldTabs.Clear();
            if (!show) return;
            AddWorldTab(-1, Loc.Ui("All"));
            var ws = WorldService.Instance;
            foreach (int w in worlds) AddWorldTab(w, ws?.GetWorld(w)?.DisplayName ?? w.ToString());
        }

        private void AddWorldTab(int world, string label)
        {
            var tab = new Button(() =>
            {
                if (_worldTab == world) return;
                _worldTab = world;
                Refresh();
            })
            { text = label, name = world < 0 ? "stats-world-all" : $"stats-world-{world}" };
            tab.AddToClassList("research-tab");
            if (world == _worldTab) tab.AddToClassList("research-tab--selected");
            _worldTabs.Add(tab);
        }

        internal static string WorldNote =>
            Loc.Ui("Income and idle earnings for this world. Net worth and the idle cap count every world.");

        internal static string AwayIncomeSubtitle =>
            Loc.Ui("What its layout earns. It is paid in full while you play in another world.");

        internal static string AllIncomeSubtitle =>
            Loc.Ui("This world's last 60 s plus what your other worlds earn");

        /// <summary>What a world the player is not in is paid on top of its layout rate: Ad-Free and the speed burst.</summary>
        private static double OtherWorldsPaidMultiplier(SaveData save) =>
            AdFree.IncomeMultiplier(save) * PremiumShopCalculator.GetSpeedBoostMultiplier(save?.speedBoostExpiryUtc);

        private static IEnumerable<double> Scaled(List<double> rates, double by)
        {
            foreach (var r in rates) yield return r * by;
        }

        internal static string AwayStoredSubtitle =>
            Loc.Ui("Counted only for the world you are in.");

        // ---- Pure helpers (tested) ----

        internal static string IncomeText(double perSecond) => NumberFormat.Entropy(perSecond) + " /s";

        /// <summary>Live net worth, or a dash before the game has loaded.</summary>
        internal static string NetWorthText(double? netWorth) =>
            netWorth.HasValue ? NumberFormat.Entropy(netWorth.Value) : "—";

        internal static double IdleProjection(double perSecond, float rate, float adMult)
            => perSecond * rate * adMult;

        internal static string IdleSubtitle(float rate, float adMult)
        {
            string s = Loc.Ui("{0:P0} idle rate", rate);
            if (adMult > 1f) s += " " + Loc.Ui("(ad boost active)");
            return s;
        }

        internal static string FormatCap(float seconds)
        {
            int totalMinutes = Mathf.FloorToInt(Mathf.Max(0f, seconds) / 60f);
            return $"{totalMinutes / 60}h {totalMinutes % 60}m";
        }
    }
}
