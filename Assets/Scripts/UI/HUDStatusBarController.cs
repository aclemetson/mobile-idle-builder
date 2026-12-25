using System.Collections.Generic;
using Unity.Entities;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Handles per-frame status bar refresh: inventory labels, entropy, power, prestige button.
    /// Sibling MonoBehaviour to HUDController on the HUD GameObject.
    /// Uses dirty flags to skip DOM writes on stable frames.
    /// Call Init(root) then SetECSContext(...) before use.
    /// </summary>
    public class HUDStatusBarController : MonoBehaviour
    {
        private VisualElement _drawerInventory;
        private Label         _entropyLabel;
        private Label         _prestigeTopbarLabel;
        private Label         _crystalLabel;
        private VisualElement _powerStatus;
        private Label         _powerLabel;
        private Button        _btnPrestige;
        private VisualElement _researchStatus;
        private Label         _researchStatusLabel;
        private VisualElement _craftStatus;
        private Label         _craftStatusLabel;

        private readonly Dictionary<int, Label> _inventoryLabels = new();
        private readonly Dictionary<int, Button> _sellButtons = new();   // crew world only: sell all of one item

        private EntityManager _em;
        private EntityQuery   _inventoryQuery;
        private EntityQuery   _progressQuery;
        private EntityQuery   _powerQuery;
        private EntityQuery   _moneyQuery;     // crew world money (C2b); default = none
        private bool          _hasMoneyQuery;
        private bool          _ecsReady;

        // Dirty-flag state
        private int   _lastInventoryHash      = int.MinValue;
        private long  _lastBaseCurrency       = long.MinValue;
        private long  _lastMoney              = long.MinValue;   // whole $ last drawn while the crew world is live
        private bool  _lastCrewLive;
        private float _lastPowerDraw          = -1f;
        private float _lastPowerSupply        = -1f;
        private int   _lastDisconnected       = -1;
        private int   _lastShortGrids;
        private bool  _lastPrestigeAvailable  = false;
        private long  _lastHeldPC             = long.MinValue;
        private long  _lastCrystals           = long.MinValue;
        private string _lastResearchId        = null;
        private int    _lastResearchRemaining = int.MinValue;
        private string _lastCraftRecipeId     = null;
        private int    _lastCraftItems        = int.MinValue;
        private int    _lastCraftRemaining    = int.MinValue;

        public void Init(VisualElement root)
        {
            _drawerInventory     = root.Q("drawer-inventory");
            _entropyLabel        = root.Q<Label>("entropy-label");
            _prestigeTopbarLabel = root.Q<Label>("prestige-topbar-label");
            _crystalLabel        = root.Q<Label>("crystal-label");
            _powerStatus         = root.Q("power-status");
            _powerLabel          = root.Q<Label>("power-label");
            _btnPrestige         = root.Q<Button>("btn-prestige");
            _researchStatus      = root.Q("research-status");
            _researchStatusLabel = root.Q<Label>("research-status-label");
            _craftStatus         = root.Q("craft-status");
            _craftStatusLabel    = root.Q<Label>("craft-status-label");
        }

        public void SetECSContext(EntityManager em, EntityQuery inventoryQuery,
                                  EntityQuery progressQuery, EntityQuery powerQuery, EntityQuery moneyQuery = default)
        {
            _moneyQuery     = moneyQuery;
            _hasMoneyQuery  = moneyQuery != default;
            _em             = em;
            _inventoryQuery = inventoryQuery;
            _progressQuery  = progressQuery;
            _powerQuery     = powerQuery;
            _ecsReady       = true;
        }

        public void Tick()
        {
            if (!_ecsReady) return;
            if (!_inventoryQuery.IsEmpty) RefreshInventoryBar();
            if (!_progressQuery.IsEmpty)
            {
                RefreshEntropyLabel();
                RefreshPrestigeButton();
                RefreshPrestigeTopbarLabel();
            }
            if (!_powerQuery.IsEmpty) RefreshPowerLabel();
            RefreshCrystalLabel();
            RefreshResearchStatus();
            RefreshCraftStatus();
        }

        private readonly HashSet<int> _seenItems = new();

        private void RefreshInventoryBar()
        {
            if (_drawerInventory == null) return;

            var buffer = _em.GetBuffer<InventorySlot>(
                _inventoryQuery.GetSingletonEntity(), isReadOnly: true);

            // Items made only in another world are not listed here (WorldGate.ItemInWorld).
            string worldId = WorldGate.ActiveWorldId();

            // The crew world sells from here (owner 2026-12-09): each row gets a Sell button.
            bool crew = _hasMoneyQuery && MoneyWallet.IsLive(_moneyQuery);

            // Cheap hash over non-zero slots — skip DOM writes if nothing changed
            int hash = (worldId?.GetHashCode() ?? 0) * 31 + (crew ? 1 : 0);
            for (int i = 0; i < buffer.Length; i++)
                if (buffer[i].Quantity > 0)
                    hash = hash * 397 ^ (buffer[i].ItemID * 1000 + buffer[i].Quantity);

            if (hash == _lastInventoryHash) return;
            _lastInventoryHash = hash;

            var seen = _seenItems;   // reused: this runs on every inventory change (#282)
            seen.Clear();
            for (int i = 0; i < buffer.Length; i++)
            {
                var slot = buffer[i];
                if (slot.Quantity <= 0) continue;

                var item = ItemDatabase.GetStatic(slot.ItemID);
                if (item != null && !WorldGate.ItemInWorld(item, worldId)) continue;
                seen.Add(slot.ItemID);
                string label = item != null
                    ? $"{item.symbol ?? item.DisplayName}  ×{slot.Quantity}"
                    : $"#{slot.ItemID}  ×{slot.Quantity}";

                if (!_inventoryLabels.TryGetValue(slot.ItemID, out var lbl))
                {
                    var row = new VisualElement();
                    row.AddToClassList("drawer-inventory-row");
                    lbl = new Label();
                    lbl.AddToClassList("drawer-inventory-item");
                    row.Add(lbl);
                    int id = slot.ItemID;
                    var sell = new Button(() => SellAll(id));
                    sell.AddToClassList("drawer-sell-btn");
                    row.Add(sell);
                    _drawerInventory.Add(row);
                    _inventoryLabels[slot.ItemID] = lbl;
                    _sellButtons[slot.ItemID] = sell;
                }

                lbl.text = label;
                lbl.parent.style.display = DisplayStyle.Flex;

                double worth = crew && item != null
                    ? CrewInventorySale.Value(slot.Quantity, item.moneyValue, BaseFieldRules.VeinPrice) : 0d;
                var btn = _sellButtons[slot.ItemID];
                btn.text = worth > 0d ? Loc.Ui("Sell {0}", MoneyFormat.Cents(worth)) : "";
                btn.style.display = worth > 0d ? DisplayStyle.Flex : DisplayStyle.None;
            }

            foreach (var (itemId, lbl) in _inventoryLabels)
            {
                if (!seen.Contains(itemId))
                    lbl.parent.style.display = DisplayStyle.None;
            }
        }

        /// <summary>The drawer's Sell button: every one of <paramref name="itemId"/> held, at the crew vein price.</summary>
        private void SellAll(int itemId)
        {
            if (!_ecsReady || !_hasMoneyQuery) return;
            var item = ItemDatabase.GetStatic(itemId);
            if (item == null) return;
            double paid = CrewInventorySale.SellAll(_em, _inventoryQuery, _moneyQuery, itemId, item.moneyValue,
                                                    BaseFieldRules.VeinPrice);
            if (paid <= 0d) return;
            GetComponent<HUDController>()?.ShowNotification("$", Loc.Ui("Sold {0} for {1}", item.DisplayName, MoneyFormat.Cents(paid)));
            _lastInventoryHash = int.MinValue;   // redraw now
        }

        private void RefreshEntropyLabel()
        {
            if (_entropyLabel == null) return;

            // The crew world runs on money: the top readout shows $ with the usual short number (C2b).
            bool crew = _hasMoneyQuery && MoneyWallet.IsLive(_moneyQuery);
            if (crew)
            {
                long whole = (long)System.Math.Floor(MoneyWallet.Balance(_moneyQuery));
                if (_lastCrewLive && whole == _lastMoney) return;
                _lastCrewLive = true;
                _lastMoney    = whole;
                _entropyLabel.text = MoneyFormat.Format(whole);
                return;
            }
            if (_lastCrewLive) { _lastCrewLive = false; _lastBaseCurrency = long.MinValue; }   // back to entropy: redraw it

            var progress = _em.GetComponentData<PlayerProgressData>(_progressQuery.GetSingletonEntity());
            if (progress.BaseCurrency == _lastBaseCurrency) return;
            _lastBaseCurrency      = progress.BaseCurrency;
            // Compact: the full number pushed the Settings button off a phone screen.
            _entropyLabel.text = NumberFormat.Entropy(progress.BaseCurrency);
        }

        /// <summary>The power strip stays hidden until there is a generator or a building waiting for one.</summary>
        internal static bool ShowsPowerStrip(float supply, int disconnected) => supply > 0f || disconnected > 0;

        private void RefreshPowerLabel()
        {
            if (_powerLabel == null) return;

            // Stream worlds (Chemistry) have no eV: the strip shows stream flow instead.
            if (WorldRules.IsStreamWorld(_em)) { RefreshFlowLabel(); return; }

            // Living worlds (Biology): the ATP floating on the map and who waits for some.
            if (WorldRules.IsLivingWorld(_em)) { RefreshAtpLabel(); return; }

            // The crew world: its buildings draw through the coal plants' own networks, not the eV grid (owner 2026-12-10).
            var crew = CrewService.Instance;
            if (crew != null && WorldGate.ActiveWorldId() == WorldGate.Engineering && crew.IsLive && crew.TryGetPowerTotals(out var totals))
            {
                RefreshCrewPowerLabel(totals);
                return;
            }

            // PowerGridState is the singleton written each frame by PowerGridSystem: global eV draw
            // (connected consumers) vs supply (all generators), plus the unpowered consumer count.
            var state = _powerQuery.GetSingleton<PowerGridState>();

            if (Mathf.Approximately(state.Draw, _lastPowerDraw) &&
                Mathf.Approximately(state.Supply, _lastPowerSupply) &&
                state.DisconnectedCount == _lastDisconnected &&
                state.ShortGridCount == _lastShortGrids) return;
            _lastShortGrids   = state.ShortGridCount;
            _lastPowerDraw    = state.Draw;
            _lastPowerSupply  = state.Supply;
            _lastDisconnected = state.DisconnectedCount;

            // A grid short of power browns out even when the totals look fine: grids don't share (#831).
            bool brownout = state.Draw > state.Supply + 0.001f || state.ShortGridCount > 0;
            bool warn     = brownout || state.DisconnectedCount > 0;

            string text = HudText.FormatPowerLabel(state.Draw, state.Supply);
            if (state.DisconnectedCount > 0) text += Loc.Ui("  ({0} unpowered)", state.DisconnectedCount);
            if (warn) text = "⚠ " + text;

            _powerLabel.text = text;
            _powerLabel.EnableInClassList("power-brownout", warn);
            HUDController.SetElementVisible(_powerStatus, ShowsPowerStrip(state.Supply, state.DisconnectedCount));
        }

        private void RefreshCrewPowerLabel(CrewService.PowerTotals t)
        {
            // Shares the power cache fields: only one strip shows at a time.
            if (Mathf.Approximately(t.Demand, _lastPowerDraw) && Mathf.Approximately(t.Supply, _lastPowerSupply) &&
                t.Unpowered == _lastDisconnected && t.ShortNetworks == _lastShortGrids) return;
            _lastPowerDraw    = t.Demand;
            _lastPowerSupply  = t.Supply;
            _lastDisconnected = t.Unpowered;
            _lastShortGrids   = t.ShortNetworks;
            _powerLabel.text = CrewPowerText(t);
            _powerLabel.EnableInClassList("power-brownout", CrewPowerWarns(t));
            HUDController.SetElementVisible(_powerStatus, ShowsPowerStrip(t.Supply, t.Unpowered));
        }

        /// <summary>"⚡ 120 / 200 kW", with the unpowered count, and a warning when any network draws more than it makes.</summary>
        internal static string CrewPowerText(CrewService.PowerTotals t)
        {
            string text = CrewText.PowerStrip(t.Demand, t.Supply);
            if (t.Unpowered > 0) text += Loc.Ui("  ({0} unpowered)", t.Unpowered);
            return CrewPowerWarns(t) ? "⚠ " + text : text;
        }

        internal static bool CrewPowerWarns(CrewService.PowerTotals t) => t.ShortNetworks > 0 || t.Unpowered > 0;

        private void RefreshAtpLabel()
        {
            if (!_atpQueryReady)
            {
                _atpQuery      = _em.CreateEntityQuery(ComponentType.ReadOnly<AtpPool>());
                _atpQueryReady = true;
            }
            if (_atpQuery.IsEmpty) return;
            var pool  = _atpQuery.GetSingleton<AtpPool>();
            var shown = (pool.Floating, pool.Cap, pool.Waiting, pool.PerMinute > 0f, Loc.Language);
            // AtpShown marks the shared power cache as ours: any other strip writes its own draw there, so coming back redraws.
            if (_lastPowerDraw == AtpShown && shown == _lastAtp) return;
            _lastAtp       = shown;
            _lastPowerDraw = AtpShown;
            bool low = pool.Waiting > 0;
            string text = Loc.Ui("ATP {0} / {1}", pool.Floating, pool.Cap);
            if (low) text += Loc.Ui("  ({0} waiting)", pool.Waiting);
            _powerLabel.text = low ? "⚠ " + text : text;
            _powerLabel.EnableInClassList("power-brownout", low);
            HUDController.SetElementVisible(_powerStatus, pool.PerMinute > 0f || pool.Floating > 0 || low);
        }

        private const float AtpShown = -2f;   // no strip draws less than nothing, so the power and flow strips redraw after Biology
        private EntityQuery _atpQuery;
        private bool        _atpQueryReady;
        private (int floating, int cap, int waiting, bool making, string language) _lastAtp;

        private EntityQuery _flowQuery;
        private bool        _flowQueryReady;

        /// <summary>"Flow used / supplied L/s" from StreamGridState; warns while any stream building is stalled.</summary>
        private void RefreshFlowLabel()
        {
            if (!_flowQueryReady)
            {
                _flowQuery      = _em.CreateEntityQuery(ComponentType.ReadOnly<StreamGridState>());
                _flowQueryReady = true;
            }
            if (_flowQuery.IsEmpty) return;
            var state = _flowQuery.GetSingleton<StreamGridState>();
            // Shares the power cache fields: only one of the two strips shows at a time.
            if (Mathf.Approximately(state.Draw, _lastPowerDraw) &&
                Mathf.Approximately(state.Supply, _lastPowerSupply) &&
                state.StalledCount == _lastDisconnected && state.OverdrawnCount == _lastOverdrawn) return;
            _lastPowerDraw    = state.Draw;
            _lastPowerSupply  = state.Supply;
            _lastDisconnected = state.StalledCount;
            _lastOverdrawn    = state.OverdrawnCount;

            _powerLabel.text = FormatFlowLabel(state.Draw, state.Supply, state.StalledCount, state.OverdrawnCount);
            _powerLabel.EnableInClassList("power-brownout", state.StalledCount > 0 || state.OverdrawnCount > 0);
            HUDController.SetElementVisible(_powerStatus, state.Supply > 0f || state.Draw > 0f);
        }

        private int _lastOverdrawn;
        private int _lastResearchOthers = -1;

        /// <summary>
        /// The site total, warning when buildings are short of water and when any one stream draws more than its own
        /// Springs give (each stream is shared on its own, so the total can look fine while one stream runs dry).
        /// </summary>
        internal static string FormatFlowLabel(float draw, float supply, int stalled, int overdrawnStreams = 0)
        {
            string text = Loc.Ui("Flow {0:0.#} / {1:0.#} L/s", draw, supply);
            if (stalled <= 0 && overdrawnStreams <= 0) return text;
            var notes = new System.Collections.Generic.List<string>(2);
            if (overdrawnStreams > 0)
                notes.Add(overdrawnStreams == 1 ? Loc.Ui("1 stream over its Springs") : Loc.Ui("{0} streams over their Springs", overdrawnStreams));
            if (stalled > 0) notes.Add(Loc.Ui("{0} short of water", stalled));
            return $"⚠ {text}  ({string.Join(", ", notes)})";
        }

        private static string PrestigeButtonText => Loc.Ui("⬆ Prestige");
        private string _lastPrestigeText;
        private long   _lastRunKey = -1L;   // TournamentRules.SpanKey of the run's time left; -1 outside a run
        private string _lastRunLanguage;

        private void RefreshPrestigeButton()
        {
            if (_btnPrestige == null) return;
            var progress = _em.GetComponentData<PlayerProgressData>(_progressQuery.GetSingletonEntity());
            // During a tournament run prestige stays available (it asks first, then ends the run) and shows the time left.
            var tournament = TournamentService.Instance;
            bool inRun   = tournament != null && tournament.PrestigeLeavesRun;
            var  left    = inRun ? tournament.RunRemaining : System.TimeSpan.Zero;
            long key     = inRun ? TournamentRules.SpanKey(left) : -1L;
            string text  = !inRun ? PrestigeButtonText
                : key == _lastRunKey && _lastRunLanguage == Loc.Language ? _lastPrestigeText   // reads the same: don't format it every frame
                : TournamentRules.PrestigeInRunText(left);
            _lastRunKey      = key;
            _lastRunLanguage = Loc.Language;
            if (progress.PrestigeAvailable == _lastPrestigeAvailable && text == _lastPrestigeText) return;
            _lastPrestigeAvailable         = progress.PrestigeAvailable;
            _lastPrestigeText              = text;
            _btnPrestige.text              = text;
            _btnPrestige.style.display = progress.PrestigeAvailable
                ? DisplayStyle.Flex
                : DisplayStyle.None;
        }

        private void RefreshPrestigeTopbarLabel()
        {
            if (_prestigeTopbarLabel == null) return;
            var entity   = _progressQuery.GetSingletonEntity();
            var prestige = _em.GetComponentData<PrestigeData>(entity);
            long held    = prestige.PrestigeCurrency - prestige.PrestigeCurrencySpent;
            if (held == _lastHeldPC) return;
            _lastHeldPC                  = held;
            _prestigeTopbarLabel.text    = $"✦ {NumberFormat.Compact(held)}";
        }

        private void RefreshCrystalLabel()
        {
            if (_crystalLabel == null) return;
            long crystals = SaveManager.Instance?.Current?.paidCurrency ?? 0L;
            if (crystals == _lastCrystals) return;
            _lastCrystals     = crystals;
            _crystalLabel.text = $"♦ {NumberFormat.Compact(crystals)}";
        }

        // Shows the active research name + remaining time in a strip under the top bar; hides it
        // when nothing is in progress. Dirty-flagged on (id, whole-second remaining) so it only
        // writes the DOM once per second.
        private void RefreshResearchStatus()
        {
            if (_researchStatus == null) return;

            var rs = ResearchService.Instance;
            if (rs == null || !rs.HasActiveResearch)
            {
                if (_lastResearchId != null)
                {
                    _lastResearchId        = null;
                    _lastResearchRemaining = int.MinValue;
                    _researchStatus.style.display = DisplayStyle.None;
                }
                return;
            }

            // Parallel Labs (#641): the research that finishes first, and how many more are running.
            int    remaining = Mathf.CeilToInt((float)rs.ActiveRemainingSeconds);
            int    others    = rs.ActiveResearchCount - 1;
            string id        = rs.ActiveResearchId;
            if (id == _lastResearchId && others == _lastResearchOthers && remaining == _lastResearchRemaining) return;
            _lastResearchOthers    = others;
            _lastResearchId        = id;
            _lastResearchRemaining = remaining;

            string name = rs.ActiveResearch != null ? rs.ActiveResearch.DisplayName : Loc.Ui("Research");
            string more = others > 0 ? "   " + Loc.Ui("+{0} more", others) : "";
            _researchStatusLabel.text = $"🔬 {name}   ⏳ {HudText.FormatResearchTimer(remaining)}{more}";
            _researchStatus.style.display = DisplayStyle.Flex;
        }

        // Shows the recipe craft queue (Recipes panel) in a strip under the research strip, so a
        // cook is visible from anywhere; hides it when the queue is empty. Dirty-flagged like the
        // research strip: front recipe, items left, whole seconds left.
        private void RefreshCraftStatus()
        {
            if (_craftStatus == null) return;

            var queue = ManualCraftService.Instance != null ? ManualCraftService.Instance.Queue : null;
            if (CraftQueue.IsEmpty(queue))
            {
                if (_lastCraftRecipeId != null)
                {
                    _lastCraftRecipeId  = null;
                    _lastCraftItems     = int.MinValue;
                    _lastCraftRemaining = int.MinValue;
                    _craftStatus.style.display = DisplayStyle.None;
                }
                return;
            }

            var    front     = queue.entries[0];
            int    items     = CraftQueue.TotalItems(queue);
            int    remaining = Mathf.CeilToInt((float)CraftQueue.SecondsRemaining(queue, GameClock.UtcNow));
            if (front.recipeId == _lastCraftRecipeId && items == _lastCraftItems && remaining == _lastCraftRemaining) return;
            _lastCraftRecipeId  = front.recipeId;
            _lastCraftItems     = items;
            _lastCraftRemaining = remaining;

            string name = ManualCraftService.FindRecipe(front.recipeId)?.name ?? front.recipeId;
            _craftStatusLabel.text = FormatCraftStatus(name, front.count, items - front.count, remaining);
            _craftStatus.style.display = DisplayStyle.Flex;
        }

        /// <summary>"⚗ Helium ×3   ⏳ 12s", with "+N more" when other recipes wait behind the front one.</summary>
        internal static string FormatCraftStatus(string recipeName, int frontCount, int itemsBehind, double secondsLeft)
        {
            string more = itemsBehind > 0 ? "  " + Loc.Ui("+{0} more", itemsBehind) : "";
            return $"⚗ {recipeName} ×{frontCount}{more}   ⏳ {HudText.FormatResearchTimer(secondsLeft)}";
        }
    }
}
