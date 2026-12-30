using System.Collections.Generic;
using Unity.Entities;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Manages the building inspector panel: opening, closing, periodic refresh, recipe switching,
    /// and speed/storage upgrade purchasing.
    /// Sibling MonoBehaviour to HUDController on the HUD GameObject.
    /// Call Init(root, placement, hud) then SetECSContext(em) before use.
    /// </summary>
    public class HUDBuildingInspectorSubController : MonoBehaviour
    {

        private VisualElement _buildingInspectorPanel;
        // The card's tabs (owner 2026-12-10, InspectorTabs): one pane each, only the picked one shown. Each pane is its own
        // ScrollView because ListTapRouter must listen on the scroll itself (a touch scroll stops the event below it).
        private ScrollView    _inspectorStatic;    // Status: progress, buffers, power, feeding, stream stack, evolving
        private ScrollView    _inspectorRecipes;   // Recipe: the recipe picker (and a harvester's field recipes)
        private ScrollView    _inspectorLoop;      // Loop / Filter: a Storage's cycles, a filter's outputs
        private ScrollView    _inspectorCrew;      // Crew: the crew world's jobs, slots, sites, docks, plants, hauling
        private ScrollView    _inspectorUpgrades;  // Upgrades: speed / storage / input, stacks, merges, managers
        private ScrollView    _inspectorInfo;      // Info: description, Active, Cell, Produces, values
        private VisualElement _inspectorTabBar;
        private readonly InspectorTabs.Memory _tabMemory = new();
        private string        _tabBuildingId;      // the building type the bar was drawn for
        private bool          _tabStorage;         // its Loop tab reads "Loop" (a Storage) rather than "Filter"
        private string        _tabBarKey;          // the visible tabs + selection last drawn
        private Label         _inspectorBuildingName;
        private Label         _inspectorFacts;     // crew-world facts beside the subtitle: "Condition 99% · Needs: Miner · Work: x1.0"
        private readonly List<string> _facts = new();   // filled while the content builds, shown after it
        private Label         _inspectorSubtitle;  // what the recipe makes, under the title; hidden without a recipe
        private Toggle        _onToggle;           // On/off: an off building stops altogether (InputOff, #827)

        private Entity _inspectorEntity      = Entity.Null;
        private float  _inspectorRefreshTimer;

        /// <summary>
        /// Seconds between full rebuilds of the open card (#958 item 5). Was 0.5: on a Galaxy S25+ each rebuild was a
        /// 3-5 ms frame, and at 30 fps one frame in 15 lands inside the p95. Once a second keeps those frames under 5%;
        /// the progress bar still moves every frame (UpdateCraftProgressBar) and every tap rebuilds at once.
        /// </summary>
        internal const float RefreshSeconds = 1f;

        // Profiler markers so a capture shows which part of a rebuild costs what (Inspector.* in the Profiler).
        // Only the outermost rebuild is marked: a nested one (a recipe auto-assigned mid-build) would cross the sections.
        private static readonly ProfilerMarker s_Refresh  = new("Inspector.Refresh");
        private static readonly ProfilerMarker s_Header   = new("Inspector.Header");
        private static readonly ProfilerMarker s_Status   = new("Inspector.Status");
        private static readonly ProfilerMarker s_Values   = new("Inspector.Values");
        private static readonly ProfilerMarker s_Recipes  = new("Inspector.Recipes");
        private static readonly ProfilerMarker s_Sections = new("Inspector.Sections");
        private static readonly ProfilerMarker s_End      = new("Inspector.End");
        private static readonly ProfilerMarker s_Tabs     = new("Inspector.Tabs");
        private int             _refreshDepth;
        private ProfilerMarker? _openSection;

        /// <summary>Ends the open section marker and begins <paramref name="next"/> (outermost rebuild only).</summary>
        private void Section(ProfilerMarker next)
        {
            if (_refreshDepth != 1) return;
            _openSection?.End();
            next.Begin();
            _openSection = next;
        }

        private void EndSection()
        {
            if (_refreshDepth != 1) return;
            _openSection?.End();
            _openSection = null;
        }
        // Live craft-progress bar fill (recreated each rebuild; updated per-frame in Tick).
        private VisualElement _craftProgressFill;

        private EntityManager              _em;
        private EntityQuery                _playerQuery;
        private EntityQuery                _moneyQuery;   // crew world money (C2b)
        private EntityQuery                _inventoryQuery;
        private bool                       _ecsReady;
        private BuildingPlacementController _placement;
        private HUDController              _hud;
        private GridRenderer              _gridRenderer;
        private BuildingVisualizer        _buildingVisualizer;
        private PlacementRadiusIndicator  _radiusIndicator;
        private PowerConnectionRenderer   _connectionRenderer;

        // Matches BuildingVisualizer's in-range tint / the placement ring colour.
        private static readonly Color PowerRadiusColor = new Color(0.35f, 1f, 0.75f, 0.9f);
        // Matches the placement connection-preview colour (warm amber, reads as "wired").
        private static readonly Color PowerConnectionColor = new Color(1f, 0.9f, 0.3f, 0.95f);

        private GridRenderer GetGridRenderer()
        {
            if (_gridRenderer == null) _gridRenderer = FindAnyObjectByType<GridRenderer>();
            return _gridRenderer;
        }

        private BuildingVisualizer GetBuildingVisualizer()
        {
            if (_buildingVisualizer == null) _buildingVisualizer = FindAnyObjectByType<BuildingVisualizer>();
            return _buildingVisualizer;
        }

        /// <summary>Lazily creates the selection radius ring (runtime GameObject, no scene wiring).</summary>
        private PlacementRadiusIndicator EnsureRadiusIndicator()
        {
            if (_radiusIndicator == null)
            {
                var gr = GetGridRenderer();
                if (gr == null) return null;
                var go = new GameObject("InspectorPowerRadius");
                go.transform.SetParent(gr.transform, worldPositionStays: false);
                _radiusIndicator = go.AddComponent<PlacementRadiusIndicator>();
            }
            return _radiusIndicator;
        }

        /// <summary>Lazily creates the selection connection-lines renderer (runtime GameObject, no scene wiring).</summary>
        private PowerConnectionRenderer EnsureConnectionRenderer()
        {
            if (_connectionRenderer == null)
            {
                var gr = GetGridRenderer();
                if (gr == null) return null;
                var go = new GameObject("InspectorPowerConnections");
                go.transform.SetParent(gr.transform, worldPositionStays: false);
                _connectionRenderer = go.AddComponent<PowerConnectionRenderer>();
            }
            return _connectionRenderer;
        }

        /// <summary>
        /// Draws the selected power building's reach as a circular ring, lights up the buildings it powers
        /// (all placed buildings whose footprint overlaps its radius, excluding the source itself), and
        /// dashes a line to every power building it links to within its connection range.
        /// Mirrors the placement preview; the ring radius equals the powered area exactly.
        /// </summary>
        private void ShowSelectedPowerRadius(int cellX, int cellY, int fw, int fh, float radius, float linkRange)
        {
            var gr = GetGridRenderer();
            if (gr == null || cellX < 0) return;

            float cs     = gr.CellSize;
            var   center = new Vector3((cellX + (fw - 1) * 0.5f) * cs, 0f, (cellY + (fh - 1) * 0.5f) * cs);
            float worldRadius = radius * cs + Mathf.Max(fw, fh) * 0.5f * cs;

            EnsureRadiusIndicator()?.Show(center, worldRadius, PowerRadiusColor);
            GetBuildingVisualizer()?.HighlightBuildingsInRange(cellX, cellY, fw, fh, radius, (cellX, cellY));
            ShowSelectedConnections(cellX, cellY, fw, fh, linkRange, center, cs);
        }

        /// <summary>Dashes lines from the selected power node to each power building within its link range.</summary>
        private void ShowSelectedConnections(int cellX, int cellY, int fw, int fh, float linkRange,
                                             Vector3 center, float cs)
        {
            if (!_ecsReady || linkRange <= 0f) { _connectionRenderer?.Hide(); return; }

            var nodes = PowerConnectionGraph.GatherFromEcs(_em, cs);
            var lines = new List<(Vector3, Vector3, Color)>();
            int sMaxX = cellX + fw - 1, sMaxY = cellY + fh - 1;

            foreach (var n in nodes)
            {
                if (n.AnchorX == cellX && n.AnchorY == cellY) continue; // skip self
                if (PowerCoverageMath.NodesLinked(
                        cellX, cellY, sMaxX, sMaxY,
                        n.AnchorX, n.AnchorY, n.AnchorX + n.Width - 1, n.AnchorY + n.Height - 1,
                        linkRange, n.LinkRange))
                {
                    lines.Add((center, n.WorldCenter, PowerConnectionColor));
                }
            }

            EnsureConnectionRenderer()?.Show(lines);
        }

        /// <summary>Hides the selection ring/connections and reverts the buildings it lit.</summary>
        private void ClearSelectedPowerVisual()
        {
            _radiusIndicator?.Hide();
            _connectionRenderer?.Hide();
            GetBuildingVisualizer()?.ClearRangeHighlight();
        }

        // Compact-card modifier: a selected power building shows a small top-right card (instead of the
        // full-width bottom slab) so the influence-radius ring on the grid stays visible.
        private const string PowerCardClass = "output-selector--power";

        private void SetPowerCardCompact(bool compact)
        {
            if (_buildingInspectorPanel == null) return;
            if (compact) _buildingInspectorPanel.AddToClassList(PowerCardClass);
            else         _buildingInspectorPanel.RemoveFromClassList(PowerCardClass);
        }

        public void Init(VisualElement root, BuildingPlacementController placement, HUDController hud)
        {
            _buildingInspectorPanel = root.Q("building-inspector-panel");
            _inspectorStatic        = root.Q<ScrollView>("inspector-static");
            _inspectorRecipes       = root.Q<ScrollView>("inspector-recipes");
            _inspectorLoop          = root.Q<ScrollView>("inspector-loop");
            _inspectorCrew          = root.Q<ScrollView>("inspector-crew");
            _inspectorUpgrades      = root.Q<ScrollView>("inspector-upgrades");
            _inspectorInfo          = root.Q<ScrollView>("inspector-info");
            _inspectorTabBar        = root.Q("inspector-tabs");
            _inspectorBuildingName  = root.Q<Label>("inspector-building-name");
            _inspectorSubtitle      = root.Q<Label>("inspector-building-subtitle");
            _inspectorFacts         = root.Q<Label>("inspector-building-facts");
            _onToggle               = root.Q<Toggle>("toggle-inspector-on");
            _onToggle?.RegisterValueChangedCallback(evt => SetInputOn(_inspectorEntity, evt.newValue));
            _placement              = placement;
            _hud                   = hud;
        }

        public void SetECSContext(EntityManager em)
        {
            _em             = em;
            _playerQuery    = em.CreateEntityQuery(ComponentType.ReadWrite<PlayerProgressData>());
            _moneyQuery     = MoneyWallet.CreateQuery(em);
            _inventoryQuery = em.CreateEntityQuery(
                ComponentType.ReadOnly<PlayerInventoryTag>(),
                ComponentType.ReadWrite<InventorySlot>());
            _ecsReady    = true;
        }

        public void Tick()
        {
            _autoRecipeTimer += Time.deltaTime;
            if (_autoRecipeTimer >= 1f) { _autoRecipeTimer = 0f; AssignWaitingLivingRecipes(); }

            if (_inspectorEntity == Entity.Null) return;
            UpdateCraftProgressBar(); // smooth per-frame fill between the full rebuilds
            _inspectorRefreshTimer += Time.deltaTime;
            if (_inspectorRefreshTimer < RefreshSeconds) return;
            // Hold the rebuild while a finger is down: it replaces every button, so a tap that
            // straddled it was lost (the "finicky" Empty output button). Runs on release instead.
            if (ListTapRouter.GestureInProgress) return;
            _inspectorRefreshTimer = 0f;
            RefreshInspectorContent();
        }

        /// <summary>A crew building's numbered name ("Roaster 2", owner 2026-12-09), or null outside the crew world.</summary>
        private string CrewTitle(Entity entity)
        {
            if (!CrewLive || CrewService.Instance == null || !_em.HasComponent<GridPosition>(entity)) return null;
            var cell = _em.GetComponentData<GridPosition>(entity).Cell;
            return CrewService.Instance.NumberedNameAt(CrewRules.PosKey(cell.x, cell.y));
        }

        public void ShowBuildingInspector(Entity entity, string buildingName)
        {
            GameLogger.Develop($"[InspectorUI] ShowBuildingInspector: '{buildingName}' ecsReady={_ecsReady} panel={((_buildingInspectorPanel == null) ? "NULL" : "ok")}");
            if (!_ecsReady) return;
            _inspectorEntity = entity;
            if (_inspectorBuildingName != null) _inspectorBuildingName.text = CrewTitle(entity) ?? buildingName;
            RefreshInspectorContent();
            HUDController.SetElementVisible(_buildingInspectorPanel, true);
            GameLogger.Develop($"[InspectorUI] Panel shown — entity={entity}");
        }

        /// <summary>True while a building is selected in the inspector.</summary>
        public bool IsOpen => _inspectorEntity != Entity.Null;

        /// <summary>The card's panel while it is open (the HUD keeps the tutorial dialogue off it), else null.</summary>
        public VisualElement OpenPanel => IsOpen && _buildingInspectorPanel != null && !_buildingInspectorPanel.ClassListContains("hidden") ? _buildingInspectorPanel : null;

        /// <summary>The building the inspector shows (Entity.Null when closed); the dev console's "crew assign" posts a worker on it.</summary>
        public Entity InspectedEntity => _inspectorEntity;

        /// <summary>Fires when an open inspector closes, however that happened (X button, back, building gone).</summary>
        public event System.Action Hidden;

        public void HideBuildingInspector()
        {
            bool wasOpen = IsOpen;
            HUDController.SetElementVisible(_buildingInspectorPanel, false);
            _inspectorEntity = Entity.Null;
            ClearSelectedPowerVisual();
            SetPowerCardCompact(false);
            if (wasOpen) Hidden?.Invoke();
        }

        // Reuses the inspector's elements across its refreshes (once a second, RefreshSeconds) instead of rebuilding them (#282).
        private readonly ElementReuse _ui = new();

        /// <summary>Elements the last refresh had to create (0 when the layout did not change). For tests.</summary>
        internal int LastRefreshCreated => _ui.Created;

        private void RefreshInspectorContent()
        {
            if (_inspectorStatic == null || _inspectorRecipes == null || _inspectorUpgrades == null
                || _inspectorLoop == null || _inspectorCrew == null || _inspectorInfo == null || !_ecsReady) return;
            if (_inspectorEntity == Entity.Null) return;
            if (!_em.Exists(_inspectorEntity)) { HideBuildingInspector(); return; }

            // The build below asks _ui for each element; End drops whatever it no longer asked for.
            _refreshDepth++;
            if (_refreshDepth == 1) s_Refresh.Begin();
            try
            {
                _ui.Begin(_inspectorStatic, _inspectorInfo, _inspectorRecipes, _inspectorLoop, _inspectorCrew, _inspectorUpgrades);
                _craftProgressFill = null; // re-taken below if this building crafts
                _facts.Clear();
                try { BuildInspectorContent(); }
                finally
                {
                    Section(s_End);
                    _ui.End();
                }
                Section(s_Tabs);
                ShowFacts();
                RefreshTabs();
            }
            finally
            {
                EndSection();
                if (_refreshDepth == 1) s_Refresh.End();
                _refreshDepth--;
            }
        }

        private void BuildInspectorContent()
        {
            Section(s_Header);
            // Clear any radius visual from a previously-selected generator; re-shown below if this one is a source.
            ClearSelectedPowerVisual();

            bool hasBuildingData = _em.HasComponent<BuildingData>(_inspectorEntity);
            BuildingData buildingData = hasBuildingData
                ? _em.GetComponentData<BuildingData>(_inspectorEntity) : default;

            int buildingCellX = -1, buildingCellY = -1;
            if (_em.HasComponent<GridPosition>(_inspectorEntity))
            {
                var p = _em.GetComponentData<GridPosition>(_inspectorEntity);
                buildingCellX = p.Cell.x;
                buildingCellY = p.Cell.y;
            }

            var buildingSO = GetBuildingSO(_inspectorEntity);
            UpdateHeader(_inspectorEntity);
            _tabBuildingId = buildingSO != null ? buildingSO.id : null;
            _tabStorage    = buildingSO != null && buildingSO.isStorage;
            if (buildingSO != null && !string.IsNullOrEmpty(buildingSO.Description))
                _ui.Label(_inspectorInfo, "description", buildingSO.Description, "inspector-description");

            // A crew-world construction site (C6b) shows only its progress and the builders; nothing else about it works yet.
            if (buildingCellX >= 0 && CrewService.Instance != null && CrewService.Instance.IsLive
                && CrewService.Instance.TryGetSite(CrewRules.PosKey(buildingCellX, buildingCellY), out var site))
            {
                SetPowerCardCompact(false);
                if (buildingCellX >= 0)
                    AddInspectorRow(_inspectorInfo, Loc.Ui("Cell: ({0}, {1})", buildingCellX, buildingCellY));
                AddSiteRows(CrewService.Instance, site);
                return;
            }

            // Power sources (generators, relays) get a MINIMAL top-right card so the on-grid influence
            // ring stays visible: Output/Coverage + the coverage upgrade only. Grid-wide power totals live
            // in the top-bar power readout; Active/Cell rows are omitted for power buildings.
            if (UsesPowerCard(buildingSO))
            {
                SetPowerCardCompact(true);
                AddPowerSection(buildingSO, buildingData, buildingCellX, buildingCellY);
                AddSpeedUpgradeSection(_inspectorEntity, buildingSO, buildingData);
                return;
            }
            SetPowerCardCompact(false);

            Section(s_Status);
            // Info: the building's facts as tiles (mockup), then its value lines.
            var facts = _ui.Take<VisualElement>(_inspectorInfo, "facts");
            _ui.Class(facts, "inspector-facts");
            if (buildingCellX >= 0)
                AddTile(facts, "cell", Loc.Ui("Position"), $"{buildingCellX}, {buildingCellY}", "inspector-fact");
            // Status: up to three tiles under the In -> Out boxes (filled below the buffers).
            var tiles = new List<(string key, string label, string value)>(3);
            if (hasBuildingData && _em.HasComponent<RecipeProcessData>(_inspectorEntity))
                tiles.Add(("state", Loc.Ui("State"),
                           _em.HasComponent<InputOff>(_inspectorEntity) ? Loc.Ui("Off")
                           : buildingData.IsActive ? Loc.Ui("Running") : Loc.Ui("Idle")));

            // Crafter creation timer: live progress toward the next output cycle. Harvesters run on
            // their collector timer instead (RecipeProcessData never advances for them), so their bar
            // is added in the Collector section below.
            bool isCollector = _em.HasComponent<CollectorData>(_inspectorEntity);
            if (!isCollector && _em.HasComponent<RecipeProcessData>(_inspectorEntity))
            {
                var rp = _em.GetComponentData<RecipeProcessData>(_inspectorEntity);
                if (rp.CraftTime > 0f && rp.RecipeID >= 0)   // no recipe yet: nothing is crafting
                {
                    if (FirstOutputName() is { } made) AddDoingLine(Loc.Ui("Making {0}", made));
                    _craftProgressFill = AddCraftProgressBar(_inspectorStatic, rp);
                    tiles.Add(("time", Loc.Ui("Craft time"), Loc.Ui("{0:0.#}s", rp.CraftTime)));
                    if (_em.HasComponent<PowerStatus>(_inspectorEntity))
                        tiles.Add(("power", Loc.Ui("Power"),
                                   Loc.Ui("{0}%", Mathf.RoundToInt(_em.GetComponentData<PowerStatus>(_inspectorEntity).ThrottleRatio * 100f))));
                }
            }

            if (_em.HasComponent<CollectorData>(_inspectorEntity))
            {
                var col    = _em.GetComponentData<CollectorData>(_inspectorEntity);
                float rate = col.OutputRate > 0f ? col.OutputRate : 1f;
                float next = Mathf.Max(0f, (1f / rate) - col.Timer);
                if (FirstOutputName() is { } got) AddDoingLine(Loc.Ui("Collecting {0}", got));
                _craftProgressFill = AddProgressBar(_inspectorStatic, CollectorFraction(col));
                tiles.Add(("rate", Loc.Ui("Rate"), Loc.Ui("{0:F1} /s", col.OutputRate)));
                tiles.Add(("next", Loc.Ui("Next item"), Loc.Ui("{0:F1}s", next)));
                // The crew world earns from trucks, not from what a building makes: no value rows there (owner 2026-12-09).
                if (ShowsValueRows(CrewLive) && _em.HasBuffer<RecipeOutputSlot>(_inspectorEntity))
                {
                    var outBuf = _em.GetBuffer<RecipeOutputSlot>(_inspectorEntity, isReadOnly: true);
                    if (outBuf.Length > 0)
                    {
                        ReadOutputMult(_inspectorEntity, out float cOutMult, out float cSpeed);
                        // Powered collectors (Nucleon Harvester, Deuterium Extractor) earn at the grid's throttle.
                        if (_em.HasComponent<PowerStatus>(_inspectorEntity))
                            cSpeed *= _em.GetComponentData<PowerStatus>(_inspectorEntity).ThrottleRatio;
                        AddInspectorRow(_inspectorInfo, CollectorValueLine(
                            ItemValue.CollectorPerSecond(SurplusSale.DemonPrice(outBuf[0].ItemID), col.OutputRate,
                                                         cOutMult, cSpeed)));
                    }
                }
            }

            // Buffers: one line of item chips, IN then OUT, each with a small "empty to inventory" button.
            // They keep a stable shape across the 1 s rebuilds: one chip per item the recipe expects (shown
            // at x0 when absent) and an always-present Empty button that is merely disabled when there is
            // nothing to empty. Adding/removing chips as items flow in and out moved buttons out from
            // under the finger.
            // The creation buffer: how much of the next craft is gathered, e.g. Neutron 112/146 (#268).
            if (_em.HasBuffer<CraftStagingSlot>(_inspectorEntity) && _em.HasBuffer<RecipeInputSlot>(_inspectorEntity)
                && !_em.HasComponent<EntropySinkTag>(_inspectorEntity))
            {
                var recipeIn = _em.GetBuffer<RecipeInputSlot>(_inspectorEntity, isReadOnly: true);
                var stage    = _em.GetBuffer<CraftStagingSlot>(_inspectorEntity, isReadOnly: true);
                if (recipeIn.Length > 0)
                {
                    var craftLine = _ui.Take<VisualElement>(_inspectorStatic, "craft-line");
                    _ui.Class(craftLine, "inspector-buffers");
                    var group = _ui.Take<VisualElement>(craftLine, "group");
                    _ui.Class(group, "inspector-buffer-group");
                    _ui.Label(group, "title", Loc.Ui("CRAFT"), "inspector-buffer-label");
                    for (int i = 0; i < recipeIn.Length; i++)
                    {
                        int have = CraftStaging.Count(stage, recipeIn[i].ItemID);
                        MakeItemChip(group, recipeIn[i].ItemID, have, StagedCountText(have, recipeIn[i].Quantity));
                    }
                }
            }

            List<int> expectedIn = null;
            bool showIn = false;
            if (_em.HasBuffer<BuildingInputSlot>(_inspectorEntity))
            {
                expectedIn = RecipeInputIds(_inspectorEntity);
                showIn = ShowInputBufferSection(_em.GetBuffer<BuildingInputSlot>(_inspectorEntity, isReadOnly: true).Length,
                                                expectedIn.Count, _em.HasComponent<EntropySinkTag>(_inspectorEntity));
            }
            bool showOut = _em.HasBuffer<BuildingOutputSlot>(_inspectorEntity) && !_em.HasComponent<AtpSource>(_inspectorEntity);

            // In -> Out (mockup): a raised box per side, one row per item the recipe expects (x0 when absent, so the
            // layout holds still), an arrow between; then the tiles, then the two Empty buttons, always present and
            // disabled when there is nothing to empty.
            bool inHas = false, outHas = false;
            if (showIn || showOut)
            {
                var io = _ui.Take<VisualElement>(_inspectorStatic, "io");
                _ui.Class(io, "inspector-io");

                if (showIn)
                {
                    var buf      = _em.GetBuffer<BuildingInputSlot>(_inspectorEntity, isReadOnly: true);
                    var contents = new List<(int itemId, int quantity)>(buf.Length);
                    for (int i = 0; i < buf.Length; i++) contents.Add((buf[i].ItemID, buf[i].Quantity));
                    inHas = contents.Count > 0;
                    MakeIoBox(io, "in", Loc.Ui("IN"), StableBufferRows(expectedIn, contents));
                }
                if (showIn && showOut)
                    _ui.Label(io, "arrow", "→", "inspector-io__arrow").pickingMode = PickingMode.Ignore;
                if (showOut)
                {
                    var buf      = _em.GetBuffer<BuildingOutputSlot>(_inspectorEntity, isReadOnly: true);
                    var contents = new List<(int itemId, int quantity)>(buf.Length);
                    for (int i = 0; i < buf.Length; i++) contents.Add((buf[i].ItemID, buf[i].Quantity));
                    outHas = contents.Count > 0;
                    MakeIoBox(io, "out", Loc.Ui("OUT"), StableBufferRows(RecipeOutputIds(_inspectorEntity), contents));
                }
            }

            if (tiles.Count > 0)
            {
                var row = _ui.Take<VisualElement>(_inspectorStatic, "tiles");
                _ui.Class(row, "inspector-tiles");
                foreach (var (key, label, value) in tiles) AddTile(row, key, label, value, "inspector-tile");
            }

            if (showIn || showOut)
            {
                var empties = _ui.Take<VisualElement>(_inspectorStatic, "empties");
                _ui.Class(empties, "inspector-empties");
                var captured = _inspectorEntity;
                if (showIn)
                    MakeEmptyButton(empties, "empty-in", Loc.Ui("Empty input"), inHas,
                        () => { if (EmptyInputToInventory(captured)) _hud?.ShowNotification("📥", EmptiedMessage(input: true)); });
                if (showOut)
                    MakeEmptyButton(empties, "empty-out", Loc.Ui("Empty output"), outHas,
                        () => { if (EmptyOutputToInventory(captured)) _hud?.ShowNotification("📦", EmptiedMessage(input: false)); });
            }

            Section(s_Values);
            if (_em.HasBuffer<RecipeOutputSlot>(_inspectorEntity))
            {
                var buf = _em.GetBuffer<RecipeOutputSlot>(_inspectorEntity, isReadOnly: true);
                if (buf.Length > 0)
                {
                    for (int i = 0; i < buf.Length; i++)
                        AddTile(facts, "makes", Loc.Ui("Makes"), $"{ItemName(buf[i].ItemID)} ×{buf[i].Quantity}", "inspector-fact");

                    // Three fixed rows for a crafter with a recipe (stable across rebuilds).
                    if (!isCollector && hasBuildingData && _em.HasComponent<RecipeProcessData>(_inspectorEntity)
                        && ShowsValueRows(CrewLive))
                    {
                        var outs = new List<(int itemId, int quantity)>(buf.Length);
                        for (int i = 0; i < buf.Length; i++) outs.Add((buf[i].ItemID, buf[i].Quantity));
                        foreach (var line in CrafterValueLines(outs, buildingData))
                            AddInspectorRow(_inspectorInfo, line);
                        // Always present so the 1 s rebuild keeps its layout.
                        var (sold, paid) = SurplusSaleLog.Rate(_inspectorEntity, Time.time);
                        if (!_em.HasComponent<LivingBuilding>(_inspectorEntity))
                            AddInspectorRow(_inspectorInfo, SurplusLine(sold, paid, SurplusSale.CurrentFraction()));
                    }
                }
            }

            if (_em.HasComponent<RecipeProcessData>(_inspectorEntity))
            {
                float bonus = _em.GetComponentData<RecipeProcessData>(_inspectorEntity).ByproductEntropy;
                if (bonus > 0f && ShowsValueRows(CrewLive)) AddInspectorRow(_inspectorInfo, "  " + HudText.EscapeBonusText(bonus));
            }

            // buildingSO fetched above (before the power-source early-out).
            Section(s_Recipes);

            // Field-collector recipe display: show what the underlying field produces.
            // If the field has exactly one drop item (or only one matching recipe), skip the
            // chooser. If multiple relevant recipes exist, show the selection buttons.
            FieldSO fieldOnTile = buildingCellX >= 0
                ? FieldGenerator.GetFieldAt(buildingCellX, buildingCellY)
                : null;
            bool isFieldCollector = fieldOnTile != null &&
                                    _em.HasComponent<CollectorData>(_inspectorEntity);

            if (buildingSO != null)
            {
                if (isFieldCollector)
                {
                    AddFieldCollectorRecipeSection(_inspectorEntity, buildingSO, fieldOnTile);
                    AddNucleonMergeSection(_inspectorEntity, buildingSO, buildingCellX, buildingCellY);
                }
                else if (buildingSO.isItemFilter)
                {
                    AddFilterSection(_inspectorEntity);
                }
                else if (buildingSO.isStorage)
                {
                    AddStorageSection(_inspectorEntity);
                }
                else if (buildingSO.supportedRecipes != null)
                {
                    // Only offer recipes whose gating research has been purchased. Research-gating
                    // the picker here is what makes the element/material research tree actually
                    // limit what a crafter can produce (see IsRecipeAvailable).
                    // A stack offers each recipe once, as its tallest stack that fits (StackRules.PickerList).
                    var available = new List<RecipeSO>();
                    foreach (var r in buildingSO.supportedRecipes)
                        if (IsRecipeAvailable(r)) available.Add(r);
                    available = StackRules.PickerList(available, StackRules.Read(_em, _inspectorEntity).height);
                    // #908: the header goes first, above the mode row, so the tab reads header -> modes -> cards.
                    bool picker = available.Count > 1;
                    if (picker) RecipeHeader(Loc.Ui("Pick what it makes."));
                    available = FilterByRecipeMode(_inspectorEntity, buildingSO, available);

                    // Exactly one usable recipe and none set yet: assign it instead of leaving the
                    // building idle at "No recipe" with no chooser to fix it (#186).
                    if (available.Count == 1
                        && _em.HasComponent<RecipeProcessData>(_inspectorEntity)
                        && _em.GetComponentData<RecipeProcessData>(_inspectorEntity).RecipeID < 0)
                    {
                        SetBuildingRecipe(_inspectorEntity, available[0], auto: true);
                        // Re-render with the recipe applied; the RecipeID check keeps this from recursing.
                        // (A nested refresh: it begins and ends its own pass; the outer End then has nothing left.)
                        if (_em.GetComponentData<RecipeProcessData>(_inspectorEntity).RecipeID >= 0)
                        {
                            RefreshInspectorContent();
                            return;
                        }
                    }

                    if (available.Count == 0 && buildingSO.supportedRecipes.Length > 0 && RecipeAvailability.NextToEvolve(buildingSO) == null)
                    {
                        AddInspectorRow(_inspectorRecipes, Loc.Ui("No recipes unlocked yet."));
                        var gate = FirstGatingResearch(buildingSO);
                        if (gate != null)
                            AddInspectorRow(_inspectorRecipes, Loc.Ui("Research {0} to unlock one.", gate.DisplayName));
                    }

                    var toEvolve = RecipeAvailability.NextToEvolve(buildingSO);
                    if (toEvolve != null) AddEvolveProgress(toEvolve);

                    if (picker && available.Count > 0)
                    {
                        var grid = RecipeGrid();
                        foreach (var r in available)
                        {
                            var captured = r;
                            var btn = MakeRecipeButton(grid, r, SharesOutput(available, r));
                            // Routed from the list: a Button's own Clickable consumes the
                            // pointer-down before any manipulator added later. See ListTapRouter.
                            ListTapRouter.Register(_inspectorRecipes, btn, () =>
                            {
                                SetBuildingRecipe(_inspectorEntity, captured);
                                RefreshInspectorContent();
                            });
                        }
                        PadRecipeGrid(grid, available.Count);
                    }
                }

                Section(s_Sections);
                if (buildingSO.assignableOutputs && !buildingSO.isItemFilter)
                    AddFilterSection(_inspectorEntity);

                AddStreamStackSection(_inspectorEntity);
                AddBuildingStackSection(_inspectorEntity, buildingSO);
                AddFeedingSection(_inspectorEntity, buildingCellX, buildingCellY);

                AddPowerSection(buildingSO, buildingData, buildingCellX, buildingCellY);
                AddSpeedUpgradeSection(_inspectorEntity, buildingSO, buildingData);
                if (!_em.HasComponent<AtpSource>(_inspectorEntity))   // an ATP harvester stores nothing
                    AddStorageUpgradeSection(_inspectorEntity, buildingSO, buildingData);
                AddInputUpgradeSection(_inspectorEntity, buildingSO, buildingData);
                AddCrewSection(buildingSO, buildingCellX, buildingCellY);
            }
        }

        // ── Crew UI (crew world, C2d) ─────────────────────────────────────────

        /// <summary>
        /// Crew-world buildings: the role this building needs now, its job slots (worker and level with Unassign, or
        /// "empty" with Assign, which opens <see cref="CrewAssignPicker"/>), the work multiplier ("x2.0" or why it is
        /// stopped) and Hire into this slot (hire + post in one tap). Crew quarters show their beds. Every row is always present, so the section never changes
        /// height between refreshes (no layout bounce). Rules: <see cref="CrewRules"/>; words: <see cref="CrewText"/>.
        /// </summary>
        /// <summary>
        /// Power sources get the compact power card, except the crew world's (owner 2026-12-10): its coal plant is staffed by
        /// operators and its pole says what it does, so they take the full inspector with the crew section.
        /// </summary>
        internal static bool UsesPowerCard(BuildingSO so) =>
            so != null && so.isPowerSource && so.world != WorldGate.Engineering;

        private void AddCrewSection(BuildingSO so, int cellX, int cellY)
        {
            var crew = CrewService.Instance;
            if (so == null || crew == null || cellX < 0 || so.world != WorldGate.Engineering || !crew.IsLive) return;
            if (!crew.TryFindBuilding(cellX, cellY, out var found)) return;
            var cfg = crew.Config;

            if (so.id == CrewService.QuartersId)
            {
                AddInspectorRow(_inspectorCrew, Loc.Ui("Beds: {0} here, {1} in all, {2} in use.", cfg.BedsPerQuarters, crew.Beds, crew.Roster.Count));
                return;
            }
            if (so.id == CrewService.PileId)
            {
                AddPileRows(crew, cfg, found.PosKey);
                return;
            }
            if (so.id == CrewService.LabId)
            {
                AddLabRows(crew, cfg);
                return;
            }
            if (so.id == CrewService.SiteId)
            {
                AddMegasiteRows(crew);
                return;
            }
            bool isPlant = so.id == CrewService.PlantId;
            if (so.id == CrewService.PoleId)
            {
                AddInspectorRow(_inspectorCrew, Loc.Ui("Carries power from the plants to the buildings around it."));
                return;
            }
            if (!isPlant && !_em.HasComponent<RecipeProcessData>(_inspectorEntity) && !_em.HasComponent<CollectorData>(_inspectorEntity)) return;

            int posKey = found.PosKey;
            bool isDock = so.id == CrewService.DockId;
            int slots = crew.SlotsFor(posKey);   // the dock has 2 per bay, the rest crew_slots_per_building
            if (crew.TryGetCondition(posKey, out float condition)) _facts.Add(CrewText.ConditionFact(condition));   // C6c, in the header
            if (!isDock) AddPriorityToggle(crew, posKey);   // first in the scroll; the dock is always Normal
            if (isDock) AddDockRows(crew, cfg, posKey);
            if (isPlant) AddPlantRows(crew, posKey);
            if (crew.TryGetCondition(posKey, out float worn) && CrewWear.IsBroken(worn))
                AddInspectorRow(_inspectorCrew, CrewText.ConditionText(worn));   // broken: the repair hint stays in view
            if (crew.TryGetHotNeed(posKey, out string hotItems, out int refusedCold))   // C7: the Rolling Mill only works hot metal
            {
                AddInspectorRow(_inspectorCrew, CrewText.NeedsHotText(hotItems));
                AddInspectorRow(_inspectorCrew, CrewText.RefusedColdText(refusedCold));
            }
            string role = found.Role;
            var onBuilding = new List<CrewWorkerSaveData>();
            bool strikers = false;
            foreach (var w in crew.Roster)
                if (w.postPosKey == posKey) { onBuilding.Add(w); strikers |= w.striking; }

            _facts.Add(CrewText.NeededRole(role));
            if (!isPlant)
            {
                _facts.Add(Loc.Ui("Work: {0}", CrewText.WorkText(CrewRules.WorkUnits(cfg, onBuilding, role), role, strikers)));
                // C6a: a building that needs power says what it draws and what its network gives it ("power 64%" or "no power").
                if (crew.TryGetBuildingPower(posKey, out var bp))
                    AddInspectorRow(_inspectorCrew, CrewText.BuildingPowerText(bp.Class, bp.OnNetwork,
                        bp.OnNetwork ? CrewPower.Ratio(bp.Supply, bp.Demand) : 0f, bp.Draw, cfg.HandRatio));   // the network's share; by hand below it
            }


            // A filled slot says Unassign (clears it); an empty one says Assign, which opens a picker of every worker of
            // the role with what it does now, so one can be moved here from another post (owner 2026-12-10).
            int candidates = role == null ? 0 : CrewAssignPicker.Candidates(crew.Roster, role, posKey).Count;
            string slotRole = role;
            for (int i = 0; i < slots; i++)
            {
                var worker = i < onBuilding.Count ? onBuilding[i] : null;
                var row = _ui.Take<VisualElement>(_inspectorCrew, "crew-slot-" + i);
                _ui.Class(row, "crew-slot");
                _ui.Label(row, "name", Loc.Ui("Slot {0}: {1}", i + 1, CrewText.SlotText(worker, crew.Roster)), "recipe-inputs");
                var btn = _ui.Take<Button>(row, "unassign");
                string text = worker != null ? Loc.Ui("Unassign") : Loc.Ui("Assign");
                if (btn.text != text) btn.text = text;
                _ui.Class(btn, "craft-btn");
                btn.SetEnabled(worker != null || candidates > 0);
                int id = worker != null ? worker.id : -1;
                if (worker != null)
                    ListTapRouter.Register(_inspectorCrew, btn, () =>
                    {
                        if (CrewService.Instance?.Unassign(id) == CrewResult.Ok) SaveManager.Instance?.SaveLocal();
                        RefreshInspectorContent();
                    });
                else
                    ListTapRouter.Register(_inspectorCrew, btn, () => CrewAssignPicker.Show(slotRole, posKey, RefreshInspectorContent));
            }

            // Hire into this slot: the main way to hire.
            var why = role == null ? CrewResult.WrongRole : crew.CanHireInto(role, posKey);
            var hire = _ui.Take<Button>(_inspectorCrew, "crew-hire");
            string hireText = role == null ? Loc.Ui("Hire into this slot") : Loc.Ui("Hire {0} into this slot", CrewText.RoleName(role).ToLowerInvariant());
            if (hire.text != hireText) hire.text = hireText;
            _ui.Class(hire, "craft-btn");
            hire.SetEnabled(why == CrewResult.Ok);
            string hireRole = role;
            ListTapRouter.Register(_inspectorCrew, hire, () =>
            {
                var c = CrewService.Instance;
                if (c == null || hireRole == null) return;
                var r = c.HireInto(hireRole, posKey, out _);
                if (r != CrewResult.Ok) InventoryPopupController.NotifyWarning(CrewText.Reason(r));
                else SaveManager.Instance?.SaveLocal();
                RefreshInspectorContent();
            });
            AddInspectorRow(_inspectorCrew, why == CrewResult.Ok
                ? Loc.Ui("Hires one and posts it here.")
                : (role == null ? CrewText.Reason(CrewResult.WrongRole) : CrewText.Reason(why)));
        }



        /// <summary>
        /// A construction site (C6b): "Under construction: 63%", the builders working it and, with no builder hired, a Hire a builder button.
        /// Wrapping rows with no fixed heights, so nothing clips.
        /// </summary>
        private void AddSiteRows(CrewService crew, CrewService.SiteInfo site)
        {
            AddInspectorRow(_inspectorCrew, Loc.Ui("—— Construction ——"));
            AddInspectorRow(_inspectorCrew, CrewText.SiteProgress(site.Percent));
            AddInspectorRow(_inspectorCrew, CrewText.SiteBuilders(site.Builders, site.Heading, site.Working, site.Rate, site.SecondsLeft));
            if (site.Builders > 0) return;   // Build / Maintain is set in the Crew panel's Builders area

            var why = crew.CanHire(CrewRules.Builder);
            var hire = _ui.Take<Button>(_inspectorCrew, "crew-hire-builder");
            string hireText = CrewText.HireBuilder;
            if (hire.text != hireText) hire.text = hireText;
            _ui.Class(hire, "craft-btn");
            hire.SetEnabled(why == CrewResult.Ok);
            ListTapRouter.Register(_inspectorCrew, hire, () =>
            {
                var c = CrewService.Instance;
                if (c == null) return;
                var r = c.Hire(CrewRules.Builder, out _);
                if (r != CrewResult.Ok) InventoryPopupController.NotifyWarning(CrewText.Reason(r));
                else SaveManager.Instance?.SaveLocal();
                RefreshInspectorContent();
            });
            if (why != CrewResult.Ok) AddInspectorRow(_inspectorCrew, CrewText.Reason(why));
        }

        /// <summary>
        /// The truck dock (C5a): one row per bay (the item icon and name, loaded/qty and the pay, or "away 0:42"), then the loaders'
        /// load rate or "No loaders". Rows have no fixed height, so a long item name wraps instead of clipping.
        /// </summary>
        private void AddDockRows(CrewService crew, CrewConfig cfg, int posKey)
        {
            int bays = crew.Bays;
            for (int i = 0; i < Mathf.Max(1, bays); i++)
            {
                var t = crew.TruckAt(i);
                bool waiting = t != null && t.away <= 0f && !string.IsNullOrEmpty(t.item);
                var row = _ui.Take<VisualElement>(_inspectorCrew, "crew-bay-" + i);
                _ui.Class(row, "upgrade-row");
                _ui.Class(row, "crew-job-row");
                var icon = _ui.Take<VisualElement>(row, "icon");
                _ui.Class(icon, "crew-job-icon");
                var sprite = waiting ? ItemDatabase.Instance?.Get(CrewItems.EcsId(t.item))?.icon : null;
                icon.style.backgroundImage = sprite != null ? new StyleBackground(sprite) : new StyleBackground(StyleKeyword.None);
                icon.style.display = sprite != null ? DisplayStyle.Flex : DisplayStyle.None;
                string name = waiting ? (ItemDatabase.Instance?.Get(CrewItems.EcsId(t.item))?.DisplayName ?? t.item) : "";
                double pay = waiting ? CrewTrucks.OrderPay(cfg, t.qty, CrewItems.MoneyValue(t.item), CrewItems.Depth(t.item)) : 0d;
                _ui.Label(row, "text", CrewText.BayText(i, t, name, pay), "crew-job-text");
            }
            int loaders = CrewTrucks.LoadersAt(crew.Roster, posKey);
            AddInspectorRow(_inspectorCrew, CrewText.LoadRateText(crew.LoadRate, loaders));
            // C11c: the Ecosystem supply truck (the Dyson Node's Ecosystem comes from Biology's stock).
            if (crew.TryGetSupply(out var supply))
            {
                string line = CrewText.SupplyText(supply.Phase, supply.Timer, supply.Count, supply.Cost, supply.AtDock);
                if (line.Length > 0) AddInspectorRow(_inspectorCrew, line);
            }
        }

        /// <summary>
        /// A coal power plant (C6a): why it makes nothing or the eV it makes, its operators, the coal it holds and its network's supply
        /// against the draw. Four fixed rows (wrapping text, no fixed heights), so the section never changes height between refreshes.
        /// </summary>
        private void AddPlantRows(CrewService crew, int posKey)
        {
            crew.TryGetPlantPower(posKey, out var p);
            AddInspectorRow(_inspectorCrew, Loc.Ui("Power: {0}", CrewText.PlantStatus(p.OperatorUnits, p.Coal, p.Supply)));
            AddInspectorRow(_inspectorCrew, CrewText.PlantOperators(p.Posted, crew.Config.PlantSlots, p.OperatorUnits));
            AddInspectorRow(_inspectorCrew, CrewText.PlantCoalText(p.Coal));
            AddInspectorRow(_inspectorCrew, CrewText.NetworkText(p.NetworkSupply, p.NetworkDemand));
        }

        /// <summary>
        /// The research lab (C5b): the goods the available research wants, with their progress, then the Auto / Now / Hold toggle and a
        /// line saying what the mode does. The goods rows are the only part that changes length; they sit last-but-one and wrap, with no
        /// fixed height, so nothing clips.
        /// </summary>
        // C11d: the megastructure site: the current stage, the parts on site against what it needs, the stage's progress and the builders on it.
        private void AddMegasiteRows(CrewService crew)
        {
            if (!crew.TryGetMegasite(out var m))
            {
                AddInspectorRow(_inspectorCrew, Loc.Ui("The Dyson Sphere is complete."));
                return;
            }
            AddInspectorRow(_inspectorCrew, CrewText.MegaStageText(m.StageName, m.StageIndex, m.StageCount));
            for (int i = 0; i < m.Parts.Count; i++)
                AddInspectorRow(_inspectorCrew, CrewText.MegaPartText(m.Parts[i].Name, m.Parts[i].Held, m.Parts[i].Need));
            AddInspectorRow(_inspectorCrew, m.Ready ? CrewText.MegaWorkText(m.Percent) : CrewText.MegaWaitingForParts);
            if (m.Ready) AddInspectorRow(_inspectorCrew, CrewText.SiteBuilders(m.Builders, m.Heading, m.Working, m.Rate, m.SecondsLeft));
        }

        private void AddLabRows(CrewService crew, CrewConfig cfg)
        {
            var save = SaveManager.Instance?.Current;
            var research = crew.LabResearch();
            AddInspectorRow(_inspectorCrew, research.Count > 0 ? Loc.Ui("Wanted at the lab:") : Loc.Ui("No research is waiting for goods."));
            foreach (var r in research)
            {
                foreach (var d in r.deliveries)
                {
                    if (d.item == null) continue;
                    var row = _ui.Take<VisualElement>(_inspectorCrew, "crew-lab-" + r.id + "-" + d.item.itemId);
                    _ui.Class(row, "upgrade-row");
                    _ui.Class(row, "crew-job-row");
                    var icon = _ui.Take<VisualElement>(row, "icon");
                    _ui.Class(icon, "crew-job-icon");
                    var sprite = d.item.icon;
                    icon.style.backgroundImage = sprite != null ? new StyleBackground(sprite) : new StyleBackground(StyleKeyword.None);
                    icon.style.display = sprite != null ? DisplayStyle.Flex : DisplayStyle.None;
                    int req = ResearchDeliveries.Required(r, d.item.itemId);
                    _ui.Label(row, "text", Loc.Ui("{0}: {1}", r.DisplayName,
                              CrewLab.ProgressText(d.item.DisplayName, ResearchDeliveries.Delivered(save, r, d.item.itemId), req)), "crew-job-text");
                }
            }

            var current = crew.LabMode;
            AddInspectorRow(_inspectorCrew, Loc.Ui("Bring goods:"));
            var seg = _ui.Take<VisualElement>(_inspectorCrew, "crew-lab-mode");
            _ui.Class(seg, "crew-priority");
            foreach (var m in new[] { CrewLabMode.Auto, CrewLabMode.Now, CrewLabMode.Hold })
            {
                var btn = _ui.Take<Button>(seg, "crew-lab-mode-" + m.ToString().ToLowerInvariant());
                string text = CrewLab.ModeName(m);
                if (btn.text != text) btn.text = text;
                _ui.Class(btn, "craft-btn");
                _ui.Class(btn, "crew-priority__btn");
                _ui.Class(btn, "crew-priority__btn--on", m == current);
                var pick = m;
                ListTapRouter.Register(_inspectorCrew, btn, () =>
                {
                    CrewService.Instance?.SetLabModeAndSave(pick);
                    RefreshInspectorContent();
                });
            }
            _ui.Label(_inspectorCrew, "crew-lab-mode-note", CrewLab.ModeNote(current, cfg.GoodsStartAt), "crew-priority-note");
        }

        /// <summary>A storage pile (C5a): what it holds against its capacity, one row per item, and the hauling priority.</summary>
        private void AddPileRows(CrewService crew, CrewConfig cfg, int posKey)
        {
            var stock = new SortedDictionary<int, int>();
            if (_em.HasBuffer<BuildingOutputSlot>(_inspectorEntity))
            {
                var outs = _em.GetBuffer<BuildingOutputSlot>(_inspectorEntity, true);
                for (int i = 0; i < outs.Length; i++)
                    if (outs[i].Quantity > 0) stock[outs[i].ItemID] = (stock.TryGetValue(outs[i].ItemID, out int q) ? q : 0) + outs[i].Quantity;
            }
            int held = 0;
            foreach (var kv in stock) held += kv.Value;
            AddInspectorRow(_inspectorCrew, CrewText.PileText(held, cfg.PileCapacity));
            AddInspectorRow(_inspectorCrew, Loc.Ui("Transporters stack surplus here and take from it for building needs and truck orders."));
            foreach (var kv in stock)
            {
                var row = _ui.Take<VisualElement>(_inspectorCrew, "crew-pile-" + kv.Key);
                _ui.Class(row, "upgrade-row");
                _ui.Class(row, "crew-job-row");
                var sprite = ItemDatabase.Instance?.Get(kv.Key)?.icon;
                var icon = _ui.Take<VisualElement>(row, "icon");
                _ui.Class(icon, "crew-job-icon");
                icon.style.backgroundImage = sprite != null ? new StyleBackground(sprite) : new StyleBackground(StyleKeyword.None);
                icon.style.display = sprite != null ? DisplayStyle.Flex : DisplayStyle.None;
                _ui.Label(row, "text", Loc.Ui("{0} x{1}", ItemDatabase.Instance?.Get(kv.Key)?.DisplayName ?? CrewItems.Name(kv.Key), kv.Value), "crew-job-text");
            }
            AddPriorityToggle(crew, posKey);
        }

        /// <summary>
        /// The hauling priority (C4c): a 3-way segmented toggle, High / Normal / Off, and a note when Off. Both rows are always
        /// present (the note keeps its height), so the section does not bounce when the setting changes.
        /// </summary>
        private void AddPriorityToggle(CrewService crew, int posKey)
        {
            var current = crew.GetPriority(posKey);
            AddInspectorRow(_inspectorCrew, Loc.Ui("Hauling priority:"));
            var seg = _ui.Take<VisualElement>(_inspectorCrew, "crew-priority");
            _ui.Class(seg, "crew-priority");
            foreach (var p in new[] { CrewPriority.High, CrewPriority.Normal, CrewPriority.Off })
            {
                var btn = _ui.Take<Button>(seg, "crew-priority-" + p.ToString().ToLowerInvariant());
                string text = CrewPriorities.Label(p);
                if (btn.text != text) btn.text = text;
                _ui.Class(btn, "craft-btn");
                _ui.Class(btn, "crew-priority__btn");
                _ui.Class(btn, "crew-priority__btn--on", p == current);
                var pick = p;
                ListTapRouter.Register(_inspectorCrew, btn, () =>
                {
                    CrewService.Instance?.SetPriority(posKey, pick);
                    SaveManager.Instance?.SaveLocal();
                    RefreshInspectorContent();
                });
            }
            _ui.Label(_inspectorCrew, "crew-priority-note",
                      current == CrewPriority.Off ? Loc.Ui("Transporters ignore this building.") : "", "crew-priority-note");
        }

        // ── Power UI ──────────────────────────────────────────────────────────

        /// <summary>
        /// Shows power info for the selected building. For a generator: output eV + coverage radius,
        /// and tints the covered tiles. For a consumer: draw eV + connection/brownout status.
        /// </summary>
        private void AddPowerSection(BuildingSO so, BuildingData bd, int cellX, int cellY)
        {
            int level = bd.UpgradeLevel < 1 ? 1 : bd.UpgradeLevel;

            if (so.isPowerSource)
            {
                float outputEV  = BuildingSO.PowerOutputForLevel(so, level);
                // A crew plant makes what its operators and coal give it now (C6a), not the data's static 0.
                if (so.id == CrewService.PlantId && CrewService.Instance != null && CrewService.Instance.TryGetPlantPower(CrewRules.PosKey(cellX, cellY), out var plant))
                    outputEV = plant.Supply;
                float radius    = BuildingSO.InfluenceRadiusForLevel(so, level);
                float linkRange = BuildingSO.LinkRadiusForLevel(so, level);
                AddInspectorRow(_inspectorStatic, Loc.Ui("—— Power ——"));
                AddInspectorRow(_inspectorStatic, so.id == CrewService.PlantId ? CrewText.PlantOutput(outputEV)   // the crew world reads kW
                                                                                : Loc.Ui("Output: {0:0.#} eV", outputEV));
                AddInspectorRow(_inspectorStatic, Loc.Ui("Coverage: {0:0.#} tiles", radius));
                AddInspectorRow(_inspectorStatic, Loc.Ui("Link range: {0:0.#} tiles", linkRange));

                int fw = 1, fh = 1;
                if (_em.HasComponent<BuildingFootprint>(_inspectorEntity))
                {
                    var f = _em.GetComponentData<BuildingFootprint>(_inspectorEntity);
                    fw = f.Width; fh = f.Height;
                }
                // Show the reach as a circular ring, light up the buildings this source powers, and dash
                // lines to the power buildings it links to.
                ShowSelectedPowerRadius(cellX, cellY, fw, fh, radius, linkRange);
            }
            else if (so.requiresPower && _em.HasComponent<PowerStatus>(_inspectorEntity))
            {
                var status = _em.GetComponentData<PowerStatus>(_inspectorEntity);
                float draw = _em.HasComponent<PowerConsumer>(_inspectorEntity)
                    ? _em.GetComponentData<PowerConsumer>(_inspectorEntity).DrawEV
                    : 0f;
                AddInspectorRow(_inspectorStatic, Loc.Ui("—— Power ——"));
                AddInspectorRow(_inspectorStatic, Loc.Ui("Draw: {0:0.#} eV", draw));
                string statusText = status.IsConnected == 0
                    ? Loc.Ui("UNPOWERED (no generator in range)")
                    : (status.ThrottleRatio < 0.999f
                        ? Loc.Ui("Brownout — {0:0}% power", status.ThrottleRatio * 100f)
                        : Loc.Ui("Powered"));
                AddInspectorRow(_inspectorStatic, Loc.Ui("Status: {0}", statusText));
                // A power problem stops the building, so it stays in view instead of hiding behind (i).
                if (statusText != Loc.Ui("Powered")) AddInspectorRow(_inspectorStatic, $"⚡ {statusText}");
            }

            // Streams (Chemistry): a Spring's flow, or the share a bank building gets from its stream.
            if (so.isSpring)
            {
                AddInspectorRow(_inspectorStatic, Loc.Ui("—— Stream ——"));
                AddInspectorRow(_inspectorStatic, Loc.Ui("Flow: {0:0.#} L/s, shared by the buildings downstream, nearest first", so.streamFlow * WorldRules.SpringFlowMultiplier(WorldRules.CurrentWorldId)));
            }
            else if (_em.HasComponent<StreamStatus>(_inspectorEntity))
            {
                var st   = _em.GetComponentData<StreamStatus>(_inspectorEntity);
                string s = StreamStatusText(st);
                AddInspectorRow(_inspectorStatic, Loc.Ui("—— Stream ——"));
                AddInspectorRow(_inspectorStatic, Loc.Ui("Draw: {0:0.#} L/s", so.flowDraw));
                AddInspectorRow(_inspectorStatic, Loc.Ui("Status: {0}", s));
                if (st.OnStream != 0) AddInspectorRow(_inspectorStatic, StreamTotalsText(st));
                if (st.OnStream == 0 || st.Ratio < 0.999f) AddInspectorRow(_inspectorStatic, $"💧 {s}");
            }
        }

        /// <summary>This building's own stream: what its buildings draw against what its Springs give.</summary>
        internal static string StreamTotalsText(StreamStatus st)
        {
            string text = Loc.Ui("This stream: {0:0.#} / {1:0.#} L/s from {2|# Spring|# Springs}", st.StreamDraw, st.StreamSupply, st.StreamSprings);
            return st.StreamDraw > st.StreamSupply + 1e-4f ? Loc.Ui("⚠ {0}: add a Spring or move buildings", text) : text;
        }

        internal static string StreamStatusText(StreamStatus st) =>
            st.OnStream == 0  ? Loc.Ui("Not beside a stream")
            : st.Ratio <= 0f  ? Loc.Ui("Dry: the stream ran out of water upstream")
            : st.Ratio < 0.999f ? Loc.Ui("Short of water, {0:0}% speed", st.Ratio * 100f)
            : Loc.Ui("Flowing");

        // ── Upgrade UI ────────────────────────────────────────────────────────

        private void AddSpeedUpgradeSection(Entity entity, BuildingSO so, BuildingData bd)
        {
            if (so.upgradeLevels == null || so.upgradeLevels.Length == 0) return;

            int  currentLevel = bd.UpgradeLevel < 1 ? 1 : bd.UpgradeLevel;
            int  maxLevel     = so.MaxSpeedLevel();
            bool isMaxed      = currentLevel >= maxLevel;
            var  next         = isMaxed ? (BuildingUpgradeLevel?)null : so.NextSpeedUpgrade(currentLevel);

            string descText = null;
            if (next.HasValue)
            {
                if (so.isPowerSource)
                    // Generators grow their eV, not their reach (#831): a Power Relay carries power further.
                    descText = next.Value.outputEV > 0f
                        ? Loc.Ui("→ {0:0.#} eV", next.Value.outputEV)
                        : Loc.Ui("→ {0:0.#} tiles coverage", next.Value.influenceRadiusTiles);
                else
                    descText = Loc.Ui("{0:F1}× production speed", next.Value.outputRate);

                // Warn when the next level would outrun its belts (it pays off once belt research is done).
                string beltWarning = NextLevelBeltWarning(entity, so, currentLevel + 1);
                if (beltWarning != null) descText += "\n" + beltWarning;
            }

            int capturedNextLevel = currentLevel + 1;
            // Power sources upgrade coverage/output, not craft speed — label it accordingly.
            AddUpgradeRow(so.isPowerSource ? Loc.Ui("Coverage Upgrade") : Loc.Ui("Speed Upgrade"),
                          currentLevel, maxLevel, isMaxed, descText, next?.costBaseCurrency ?? 0,
                          () => OnSpeedUpgradeBought(entity, so, capturedNextLevel));
        }

        /// <summary>
        /// The belt warning for buying <paramref name="nextLevel"/>, or null when belts keep up (or the building
        /// moves nothing on belts). Collectors need their level's output rate; crafters their busiest input or output.
        /// </summary>
        private string NextLevelBeltWarning(Entity entity, BuildingSO so, int nextLevel)
        {
            if (!_ecsReady || !_em.Exists(entity) || so.isPowerSource) return null;

            float needed = 0f;
            if (_em.HasComponent<CollectorData>(entity))
                needed = BuildingSO.CollectorRateForLevel(so, nextLevel, CollectorRecipe(entity, so));
            else if (_em.HasComponent<RecipeProcessData>(entity) && _em.HasBuffer<RecipeInputSlot>(entity))
            {
                var process = _em.GetComponentData<RecipeProcessData>(entity);
                if (process.RecipeID < 0) return null;
                var ins = _em.GetBuffer<RecipeInputSlot>(entity, isReadOnly: true);
                var qtys = new List<int>(ins.Length);
                for (int i = 0; i < ins.Length; i++) qtys.Add(ins[i].Quantity);
                int outQty = 1;
                if (_em.HasBuffer<RecipeOutputSlot>(entity))
                {
                    var outs = _em.GetBuffer<RecipeOutputSlot>(entity, isReadOnly: true);
                    if (outs.Length > 0) outQty = outs[0].Quantity;
                }
                needed = BeltCapacity.PeakItemsPerSecond(qtys, outQty, process.CraftTime,
                                                         BuildingSO.ProductionSpeedForLevel(so, nextLevel));
            }
            if (needed <= 0f) return null;

            int   itemsPerTile = BeltSettings.DefaultItemsPerTile;
            float speedMult    = 1f;
            using (var q = _em.CreateEntityQuery(ComponentType.ReadOnly<BeltSettings>()))
                if (!q.IsEmpty) itemsPerTile = q.GetSingleton<BeltSettings>().ItemsPerTile;
            using (var q = _em.CreateEntityQuery(ComponentType.ReadOnly<ResearchEffects>()))
                if (!q.IsEmpty) speedMult = q.GetSingleton<ResearchEffects>().ConveyorSpeedMult;
            return BeltCapacity.Warning(needed, nextLevel, itemsPerTile, speedMult);
        }

        /// <summary>
        /// Builds one upgrade row. A row with no next level (maxed, or a data gap) keeps its description
        /// line and footer, with the button disabled, so buying the last level doesn't collapse the row
        /// and pull the rows below it up under the finger. <paramref name="nextDesc"/> null = no next level.
        /// </summary>
        private void AddUpgradeRow(string title, int currentLevel, int maxLevel, bool isMaxed,
                                   string nextDesc, long nextCost, System.Action onBuy, string lockedText = null)
        {
            // lockedText: the next level exists but research hasn't opened it yet ("Needs Surplus Containment III").
            bool locked     = !isMaxed && lockedText != null;
            bool canUpgrade = !isMaxed && !locked && nextDesc != null;

            var row = _ui.Take<VisualElement>(_inspectorUpgrades, "upgrade-row");
            _ui.Class(row, "upgrade-row");
            _ui.Class(row, "inspector-card");
            _ui.Class(row, "inspector-upgrade-card");
            if (isMaxed) _ui.Class(row, "upgrade-row--maxed");

            var header = _ui.Take<VisualElement>(row, "header");
            _ui.Class(header, "upgrade-row-header");
            _ui.Label(header, "name", title, "upgrade-row-name");
            _ui.Label(header, "level", isMaxed ? Loc.Ui("Level {0} · MAX", currentLevel) : Loc.Ui("Level {0} → {1}", currentLevel, currentLevel + 1),
                      "upgrade-row-level");

            _ui.Label(row, "desc", locked ? $"{nextDesc} · {lockedText}" : canUpgrade ? nextDesc : Loc.Ui("Maximum level reached"),
                      "upgrade-row-desc");

            bool canAfford = canUpgrade && GetBaseCurrency() >= CostIn(nextCost);

            var footer = _ui.Take<VisualElement>(row, "footer");
            _ui.Class(footer, "upgrade-row-footer");

            var btn = _ui.Take<Button>(footer, "buy");
            // The button is the price (mockup); red when it can't be afforded yet.
            string btnText = canUpgrade ? CostText(nextCost) : locked ? Loc.Ui("Locked") : Loc.Ui("Maxed");
            if (btn.text != btnText) btn.text = btnText;
            _ui.Class(btn, "craft-btn");
            _ui.Class(btn, "inspector-upgrade-card__buy--short", canUpgrade && !canAfford);
            btn.SetEnabled(canAfford);
            // Routed from the scroll: on touch the ScrollView swallows a Button's own Clickable, and the
            // 1 s rebuild would drop a press held across it. See ListTapRouter.
            ListTapRouter.Register(_inspectorUpgrades, btn, onBuy);
        }

        /// <summary>
        /// The Surplus Containment line's CapacityLevel total (0 with no research or no service): level N of the line
        /// opens capacity level N + 1 (<see cref="CapacityRules"/>).
        /// </summary>
        private static float CapacityEffect()
        {
            var svc = ResearchService.Instance;
            return svc != null ? svc.GetEffectTotal(ResearchEffectType.CapacityLevel) : 0f;
        }

        /// <summary>
        /// A crafter recipe is selectable only once its gating research is unlocked. Recipes flagged
        /// knownFromStart (or with no required research) are always available; a missing research
        /// service is treated as "nothing unlocked" so gated recipes stay hidden.
        /// </summary>
        private static bool IsRecipeAvailable(RecipeSO r) => RecipeAvailability.IsAvailable(r);

        private static ResearchSO FirstGatingResearch(BuildingSO so)
        {
            foreach (var r in so.supportedRecipes)
                if (r != null && r.requiredResearch != null) return r.requiredResearch;
            return null;
        }

        private void AddStorageUpgradeSection(Entity entity, BuildingSO so, BuildingData bd)
        {
            if (so.storageUpgradeLevels == null || so.storageUpgradeLevels.Length == 0) return;
            float capacity = CapacityEffect();
            if (CapacityRules.OpenLevel(capacity) <= 1) return;   // the Surplus Containment line opens these

            int  currentLevel = bd.StorageUpgradeLevel < 1 ? 1 : bd.StorageUpgradeLevel;
            int  maxLevel     = so.MaxStorageLevel();
            bool isMaxed      = currentLevel >= maxLevel;
            var  next         = isMaxed ? (BuildingStorageUpgradeLevel?)null : so.NextStorageUpgrade(currentLevel);

            int capturedNextLevel = currentLevel + 1;
            AddUpgradeRow(Loc.Ui("Storage Upgrade"), currentLevel, maxLevel, isMaxed,
                          next.HasValue ? Loc.Ui("{0} item output buffer", next.Value.maxOutputItems) : null,
                          next?.costBaseCurrency ?? 0,
                          () => OnStorageUpgradeBought(entity, so, capturedNextLevel),
                          isMaxed ? null : CapacityRules.LockedText(capturedNextLevel, capacity));
        }

        private void OnSpeedUpgradeBought(Entity entity, BuildingSO so, int nextLevel)
        {
            if (!_ecsReady || !_em.Exists(entity)) return;
            var next = so.NextSpeedUpgrade(nextLevel - 1);
            if (!next.HasValue) return;

            long cost = next.Value.costBaseCurrency;
            if (!TryDeductCurrency(cost)) return;

            var bd = _em.GetComponentData<BuildingData>(entity);
            bd.UpgradeLevel    = nextLevel;
            bd.ProductionSpeed = BuildingSO.ProductionSpeedForLevel(so, nextLevel);
            _em.SetComponentData(entity, bd);
            Sfx.Play(SfxId.Upgrade);
            TelemetryService.Instance?.RecordBuildingUpgraded(so.id, "speed", nextLevel, cost);

            // Field collectors run on CollectorData.OutputRate, not ProductionSpeed: without this a
            // Harvester's speed upgrade cost entropy and changed nothing.
            if (_em.HasComponent<CollectorData>(entity))
            {
                var col = _em.GetComponentData<CollectorData>(entity);
                col.OutputRate = BuildingSO.CollectorRateForLevel(so, nextLevel, CollectorRecipe(entity, so));
                _em.SetComponentData(entity, col);
            }

            // Re-bake power values for the new level (generator output/radius, consumer draw).
            if (so.isPowerSource && _em.HasComponent<PowerNodeData>(entity))
            {
                var node = _em.GetComponentData<PowerNodeData>(entity);
                float outputEV       = BuildingSO.PowerOutputForLevel(so, nextLevel);
                node.MaxEV           = outputEV;
                node.CurrentEV       = outputEV;
                node.InfluenceRadius = BuildingSO.InfluenceRadiusForLevel(so, nextLevel);
                _em.SetComponentData(entity, node);
            }
            else if (so.requiresPower && _em.HasComponent<PowerConsumer>(entity))
            {
                var pc = _em.GetComponentData<PowerConsumer>(entity);
                pc.DrawEV = StackRules.DrawEV(so, nextLevel, CurrentRecipe(entity, so), StackRules.Read(_em, entity).level);
                _em.SetComponentData(entity, pc);
            }

            SaveManager.Instance?.SaveLocal();
            _hud?.ShowNotification("⚡", Loc.Ui("Speed upgraded to Lv {0}!", nextLevel));
            RefreshInspectorContent();
        }

        /// <summary>
        /// Physics lattice L3: a stackable building's layers ("Stack: 3 of 5 layers") and its stack efficiency upgrade,
        /// which lowers a stacked recipe's time and power from 80% of its layers' total to 50%.
        /// </summary>
        private void AddBuildingStackSection(Entity entity, BuildingSO so)
        {
            if (!StackRules.IsStackable(so) || !_em.HasComponent<BuildingStack>(entity)) return;
            int max = StackRules.MaxHeightNow(so);
            if (max <= 1) return;   // no stacking research yet
            var (height, level) = StackRules.Read(_em, entity);
            AddInspectorRow(_inspectorInfo, Loc.Ui("Stack: {0} of {1} layers", height, max));
            if (height < max)
                AddInspectorRow(_inspectorInfo, Loc.Ui("Build another {0} on it to add a layer.", so.DisplayName));

            int  maxLevel = StackRules.MaxEfficiencyLevel(so);
            if (maxLevel <= 1) return;
            bool isMaxed  = level >= maxLevel;
            var  next     = isMaxed ? null : StackRules.NextEfficiency(so, level);
            int  captured = level + 1;
            AddUpgradeRow(Loc.Ui("Stack Efficiency"), level, maxLevel, isMaxed,
                          next.HasValue ? Loc.Ui("Stacked recipes take {0}% of their layers' time and power",
                                                 Mathf.RoundToInt(next.Value.factor * 100f)) : null,
                          next?.costBaseCurrency ?? 0,
                          () => OnStackEfficiencyBought(entity, so, captured));
        }

        private void OnStackEfficiencyBought(Entity entity, BuildingSO so, int nextLevel)
        {
            if (!_ecsReady || !_em.Exists(entity) || !_em.HasComponent<BuildingStack>(entity)) return;
            var next = StackRules.NextEfficiency(so, nextLevel - 1);
            if (!next.HasValue || !TryDeductCurrency(next.Value.costBaseCurrency)) return;

            var st = _em.GetComponentData<BuildingStack>(entity);
            st.Level = nextLevel;
            _em.SetComponentData(entity, st);
            TelemetryService.Instance?.RecordBuildingUpgraded(so.id, "stack", nextLevel, next.Value.costBaseCurrency);

            var recipe = CurrentRecipe(entity, so);
            if (recipe != null && _em.HasComponent<RecipeProcessData>(entity))
            {
                var rp = _em.GetComponentData<RecipeProcessData>(entity);
                float old = rp.CraftTime;
                rp.CraftTime = StackRules.CraftTime(recipe, so, nextLevel);
                if (old > 0f) rp.Progress *= rp.CraftTime / old;   // keep the share of the craft already done
                _em.SetComponentData(entity, rp);
            }
            StackRules.RebakeDraw(_em, entity, so, recipe);

            SaveManager.Instance?.SaveLocal();
            _hud?.ShowNotification("⚡", Loc.Ui("Stack efficiency upgraded to Lv {0}!", nextLevel));
            RefreshInspectorContent();
        }

        private void OnStorageUpgradeBought(Entity entity, BuildingSO so, int nextLevel)
        {
            if (!_ecsReady || !_em.Exists(entity)) return;
            var next = so.NextStorageUpgrade(nextLevel - 1);
            if (!next.HasValue) return;

            long cost = next.Value.costBaseCurrency;
            if (!TryDeductCurrency(cost)) return;

            var bd = _em.GetComponentData<BuildingData>(entity);
            bd.StorageUpgradeLevel = nextLevel;
            _em.SetComponentData(entity, bd);
            Sfx.Play(SfxId.Upgrade);
            TelemetryService.Instance?.RecordBuildingUpgraded(so.id, "storage", nextLevel, cost);

            if (_em.HasComponent<BuildingInventoryConfig>(entity))
            {
                var cfg = _em.GetComponentData<BuildingInventoryConfig>(entity);
                cfg.OutputCapacity = BuildingSO.OutputCapacityForLevel(so, nextLevel);
                _em.SetComponentData(entity, cfg);
            }

            SaveManager.Instance?.SaveLocal();
            _hud?.ShowNotification("📦", Loc.Ui("Storage upgraded to Lv {0}!", nextLevel));
            RefreshInspectorContent();
        }

        private void AddInputUpgradeSection(Entity entity, BuildingSO so, BuildingData bd)
        {
            if (so.inputUpgradeLevels == null || so.inputUpgradeLevels.Length == 0) return;
            float capacity = CapacityEffect();
            if (CapacityRules.OpenLevel(capacity) <= 1) return;   // the Surplus Containment line opens these

            int  currentLevel = bd.InputUpgradeLevel < 1 ? 1 : bd.InputUpgradeLevel;
            int  maxLevel     = so.MaxInputLevel();
            bool isMaxed      = currentLevel >= maxLevel;
            var  next         = isMaxed ? (BuildingInputUpgradeLevel?)null : so.NextInputUpgrade(currentLevel);

            int capturedNextLevel = currentLevel + 1;
            AddUpgradeRow(Loc.Ui("Input Upgrade"), currentLevel, maxLevel, isMaxed,
                          next.HasValue ? Loc.Ui("{0} item input buffer", next.Value.maxInputItems) : null,
                          next?.costBaseCurrency ?? 0,
                          () => OnInputUpgradeBought(entity, so, capturedNextLevel),
                          isMaxed ? null : CapacityRules.LockedText(capturedNextLevel, capacity));
        }

        private void OnInputUpgradeBought(Entity entity, BuildingSO so, int nextLevel)
        {
            if (!_ecsReady || !_em.Exists(entity)) return;
            var next = so.NextInputUpgrade(nextLevel - 1);
            if (!next.HasValue) return;

            long cost = next.Value.costBaseCurrency;
            if (!TryDeductCurrency(cost)) return;

            var bd = _em.GetComponentData<BuildingData>(entity);
            bd.InputUpgradeLevel = nextLevel;
            _em.SetComponentData(entity, bd);
            Sfx.Play(SfxId.Upgrade);
            TelemetryService.Instance?.RecordBuildingUpgraded(so.id, "input", nextLevel, cost);

            if (_em.HasComponent<BuildingInventoryConfig>(entity))
            {
                var cfg = _em.GetComponentData<BuildingInventoryConfig>(entity);
                cfg.InputCapacity = BuildingSO.InputCapacityForLevel(so, nextLevel);
                _em.SetComponentData(entity, cfg);
            }

            SaveManager.Instance?.SaveLocal();
            _hud?.ShowNotification("📥", Loc.Ui("Input buffer upgraded to Lv {0}!", nextLevel));
            RefreshInspectorContent();
        }

        // ── Field-collector recipe section ────────────────────────────────────

        private void AddFieldCollectorRecipeSection(Entity entity, BuildingSO so, FieldSO field)
        {
            if (field.drops == null || field.drops.Count == 0) return;

            // Same list the placement chooser offered (FieldRecipes covers the Nucleon Harvester too).
            var relevantRecipes = FieldRecipes.For(so, field);

            // Single (or no) relevant recipe: static "Collects" display, no chooser.
            if (relevantRecipes.Count <= 1)
            {
                AddInspectorRow(_inspectorStatic, Loc.Ui("—— Collects ——"));
                if (relevantRecipes.Count == 1)
                {
                    var r = relevantRecipes[0];
                    AddInspectorRow(_inspectorStatic, $"  {r.outputItem.DisplayName ?? r.outputItem.name}");
                }
                else
                {
                    // No matching recipe in the SO — fall back to raw field drops.
                    foreach (var drop in field.drops)
                        if (drop?.item != null)
                            AddInspectorRow(_inspectorStatic, $"  {drop.item.DisplayName ?? drop.item.name}");
                }
                return;
            }

            // Multiple relevant recipes: let the player choose what to collect (same header + grid as crafters, #908).
            RecipeHeader(Loc.Ui("—— Set Collection Target ——"));
            var grid  = RecipeGrid();
            int cards = 0;
            foreach (var r in relevantRecipes)
            {
                if (r == null) continue;
                var captured = r;
                var btn = MakeRecipeButton(grid, r, SharesOutput(relevantRecipes, r));
                cards++;
                ListTapRouter.Register(_inspectorRecipes, btn, () =>
                {
                    SetBuildingRecipe(entity, captured);
                    RefreshInspectorContent();
                });
            }
            PadRecipeGrid(grid, cards);
        }

        // ── Recipe tab layout (#908): a full-width header, then an even grid of cards ──────────────────

        /// <summary>The Recipe tab's heading, full width on its own line above the mode row and the cards.</summary>
        private void RecipeHeader(string text) =>
            _ui.Label(_inspectorRecipes, "recipe-header", text, "inspector-recipes-header");

        /// <summary>The container that holds only the recipe cards, so they line up in even columns.</summary>
        private VisualElement RecipeGrid()
        {
            var grid = _ui.Take<VisualElement>(_inspectorRecipes, "recipe-grid");
            _ui.Class(grid, "recipe-grid");
            return grid;
        }

        /// <summary>
        /// Fills the last row with invisible cards so <c>space-between</c> keeps every column the same width and
        /// position: a row of 1 or 2 cards then sits under the columns above instead of spreading out.
        /// </summary>
        private void PadRecipeGrid(VisualElement grid, int cards)
        {
            int fillers = RecipeGridLayout.Fillers(cards, RecipeGridLayout.Columns);
            for (int i = 0; i < fillers; i++)
            {
                var f = _ui.Take<VisualElement>(grid, "filler");
                _ui.Class(f, "recipe-grid__filler");
                f.pickingMode = PickingMode.Ignore;
            }
        }

        // ── Recipe buttons (#336) ──────────────────────────────────────────────

        /// <summary>True when another recipe in the list makes the same output item as <paramref name="r"/>.</summary>
        private static bool SharesOutput(List<RecipeSO> list, RecipeSO r)
        {
            if (r == null || r.outputItem == null) return false;
            foreach (var other in list)
                if (other != null && other != r && other.outputItem == r.outputItem) return true;
            return false;
        }

        /// <summary>
        /// A recipe card: the product's icon on top, its name, a method line when several cards make the same product
        /// (<paramref name="withMethodLine"/>), then the ingredient table (owner 2026-12-29; the one-line summary ran off
        /// the card). In counts what the building has gathered for its next craft, on the set recipe only; the other
        /// cards show a dash. In Chemistry a line under the table gives what the reaction makes ("→ CH₄N₂O + H₂O").
        /// The set recipe is outlined.
        /// </summary>
        private Button MakeRecipeButton(VisualElement parent, RecipeSO r, bool withMethodLine)
        {
            string name   = r.outputItem?.DisplayName ?? r.DisplayName ?? r.name;
            string method = withMethodLine ? RecipeText.MethodLine(r, withInputs: false) : null;
            // In Chemistry the products also tell apart recipes making the same thing (the Combustor's CO₂ burns).
            string makes  = InChemistry() ? RecipeText.ChemProducts(r) : null;
            var btn = _ui.Take<Button>(parent, "recipe-card");
            _ui.Class(btn, "craft-btn");
            _ui.Class(btn, "inspector-card");
            _ui.Class(btn, "inspector-recipe-card");
            bool set = _em.HasComponent<RecipeProcessData>(_inspectorEntity)
                       && _em.GetComponentData<RecipeProcessData>(_inspectorEntity).RecipeID == r.recipeId;
            _ui.Class(btn, "inspector-recipe-card--set", set);
            if (btn.text != "") btn.text = "";
            _ui.Own(btn);   // drops an icon left from a recipe that had one
            ItemIcon(btn, r.outputItem?.icon)?.AddToClassList("inspector-recipe-card__icon");
            var nameLabel = _ui.Label(btn, "name", name, "inspector-recipe-card__name");
            nameLabel.pickingMode = PickingMode.Ignore;
            if (!string.IsNullOrEmpty(method))
                _ui.Label(btn, "method", method, "inspector-recipe-card__sub").pickingMode = PickingMode.Ignore;

            bool staged = _em.HasBuffer<CraftStagingSlot>(_inspectorEntity);
            var rows = new List<HudText.IngredientRow>();
            if (r.inputs != null)
            {
                DynamicBuffer<CraftStagingSlot> stage = default;
                if (staged && set) stage = _em.GetBuffer<CraftStagingSlot>(_inspectorEntity, isReadOnly: true);
                foreach (var i in r.inputs)
                {
                    if (i.item == null || i.quantity <= 0) continue;
                    long have = staged && set ? CraftStaging.Count(stage, i.item.itemId) : -1;
                    rows.Add(new HudText.IngredientRow(i.item.icon, string.IsNullOrEmpty(i.item.symbol) ? i.item.DisplayName : i.item.symbol, have, i.quantity));
                }
            }
            var table = _ui.Take<VisualElement>(btn, "ingredients");
            _ui.Class(table, "inspector-recipe-card__table");
            HudText.FillIngredientTable(_ui, table, rows, staged ? Loc.Ui("In") : null);

            if (!string.IsNullOrEmpty(makes))
                _ui.Label(btn, "makes", makes, "inspector-recipe-card__sub").pickingMode = PickingMode.Ignore;
            return btn;
        }

        /// <summary>An item's icon as the next child of <paramref name="parent"/>; nothing when it has none.</summary>
        private VisualElement ItemIcon(VisualElement parent, Sprite icon)
        {
            if (icon == null) return null;
            var el = _ui.Take<VisualElement>(parent, "icon");
            _ui.Class(el, "item-icon");
            el.style.backgroundImage = new StyleBackground(icon);
            return el;
        }

        // ── Recipe modes (#322: Neutron Capture Slow / Fast) ───────────────────

        // The mode each building's picker shows. Not saved: it opens on the mode of the building's recipe.
        private readonly Dictionary<Entity, int> _recipeMode = new();

        /// <summary>
        /// For a building with recipe modes, adds a row of mode buttons and returns only that mode's recipes.
        /// Modes with nothing researched yet are hidden; with one mode left there is no row at all.
        /// </summary>
        private List<RecipeSO> FilterByRecipeMode(Entity entity, BuildingSO so, List<RecipeSO> available)
        {
            if (so.recipeModePrefixes == null || so.recipeModePrefixes.Length == 0) return available;

            var modes = new List<int>();
            for (int m = 0; m < so.recipeModePrefixes.Length; m++)
                if (available.Exists(r => so.RecipeModeOf(r.id) == m)) modes.Add(m);
            if (modes.Count == 0) return available;

            if (!_recipeMode.TryGetValue(entity, out int mode) || !modes.Contains(mode))
            {
                int current = so.RecipeModeOf(CurrentRecipe(entity, so)?.id);
                mode = modes.Contains(current) ? current : modes[0];
                _recipeMode[entity] = mode;
            }

            if (modes.Count > 1)
            {
                var row = _ui.Take<VisualElement>(_inspectorRecipes, "mode-row");
                _ui.Class(row, "filter-row");
                foreach (int m in modes)
                {
                    int captured = m;
                    string label = so.recipeModeLabels != null && m < so.recipeModeLabels.Length ? Loc.Data(so.recipeModeLabels[m]) : Loc.Ui("Mode {0}", m + 1);
                    var btn = _ui.Take<Button>(row, "mode");
                    if (btn.text != label) btn.text = label;
                    _ui.Class(btn, "filter-side-btn");
                    _ui.Class(btn, "recipe-mode-btn");
                    _ui.Class(btn, "filter-side-btn--on", m == mode);
                    ListTapRouter.Register(_inspectorRecipes, btn, () =>
                    {
                        _recipeMode[entity] = captured;
                        RefreshInspectorContent();
                    });
                }
            }
            return available.FindAll(r => so.RecipeModeOf(r.id) == mode);
        }

        private RecipeSO CurrentRecipe(Entity entity, BuildingSO so)
        {
            if (so?.supportedRecipes == null || !_em.HasComponent<RecipeProcessData>(entity)) return null;
            int id = _em.GetComponentData<RecipeProcessData>(entity).RecipeID;
            return System.Array.Find(so.supportedRecipes, r => r != null && r.recipeId == id);
        }

        private BuildingSO FindBuildingSOForEntity(Entity entity)
        {
            if (!_em.HasComponent<BuildingData>(entity) || _placement?.availableBuildings == null) return null;
            int type = _em.GetComponentData<BuildingData>(entity).BuildingType;
            foreach (var entry in _placement.availableBuildings)
                if (entry.building != null && entry.building.buildingId == type) return entry.building;
            return null;
        }

        // ── Filter (#321) ─────────────────────────────────────────────────────

        private static readonly string[] SideArrows = { "\u2191", "\u2192", "\u2193", "\u2190" }; // N E S W

        /// <summary>
        /// One row per output side with a box (2026-12-08, the belt split card's side boxes): the item that side
        /// sends, or Any (everything no other side names). Tapping the box opens <see cref="SideItemPicker"/>,
        /// suggesting the building's products (or what reached the Filter). Sides may share an item or Any; their
        /// belts take turns.
        /// </summary>
        private void AddFilterSection(Entity entity)
        {
            if (!_em.HasBuffer<OutputPortFilter>(entity)) return;
            var rules = FilterSystem.ReadRules(_em.GetBuffer<OutputPortFilter>(entity, isReadOnly: true));

            var sides = new List<int>();
            var ports = _em.GetBuffer<PlacedPortData>(entity, isReadOnly: true);
            for (int i = 0; i < ports.Length; i++)
                if (ports[i].PortType == (int)PortType.Output && !sides.Contains(ports[i].Facing)) sides.Add(ports[i].Facing);
            sides.Sort();

            var items = new List<int>();
            if (_em.HasBuffer<FilterSeenItem>(entity))
            {
                var seen = _em.GetBuffer<FilterSeenItem>(entity, isReadOnly: true);
                for (int i = 0; i < seen.Length; i++) if (!items.Contains(seen[i].ItemID)) items.Add(seen[i].ItemID);
            }
            // A building with assignable outputs (#322) sorts its own products.
            bool isFilter = _em.HasComponent<ItemFilterTag>(entity);
            if (!isFilter && _em.HasBuffer<RecipeOutputSlot>(entity))
            {
                var products = _em.GetBuffer<RecipeOutputSlot>(entity, isReadOnly: true);
                for (int i = 0; i < products.Length; i++)
                    if (!items.Contains(products[i].ItemID)) items.Add(products[i].ItemID);
            }

            AddInspectorRow(_inspectorLoop, isFilter ? Loc.Ui("—— Sorting ——") : Loc.Ui("—— Output sides ——"));
            AddInspectorRow(_inspectorLoop, Loc.Ui("Tap a side's box to send only one item that way. Sides on Any take everything else."));
            var named = new int[4];
            foreach (int side in sides)
            {
                int item = PortFilterRules.BoxItem(rules, side, out int more);
                if (item != PortFilterRules.Everything && side >= 0 && side < 4) named[side] = item;
                AddSideBoxRow(entity, side, item, more, items);
            }
            int outMask = 0;
            foreach (int side in sides) if (side >= 0 && side < 4) outMask |= 1 << side;
            if (SideBoxText.NoEmptyBox(outMask, named))
                AddInspectorRow(_inspectorLoop, SideBoxText.AllNamedWarning);
        }

        private void AddSideBoxRow(Entity entity, int side, int item, int more, List<int> suggested)
        {
            var row = _ui.Take<VisualElement>(_inspectorLoop, "side-box-row");
            _ui.Class(row, "side-box-row");
            string sideName = BeltSplitCard.SideNames[side & 3];
            string text = SideArrows[side & 3] + " " + sideName + ": "
                        + (item == PortFilterRules.Everything ? Loc.Ui("Anything") : ItemName(item))
                        + (more > 0 ? Loc.Ui(" (+{0} more)", more) : "");
            _ui.Label(row, "name", text, "side-box-row__name");

            var box = _ui.Take<Button>(row, "box");
            _ui.Class(box, "side-box");
            bool set = item != PortFilterRules.Everything;
            _ui.Class(box, "side-box--set", set);
            var icon = set ? ItemDatabase.Instance?.Get(item)?.icon : null;
            box.style.backgroundImage = icon != null ? new StyleBackground(icon) : new StyleBackground(StyleKeyword.None);
            string label = icon != null ? "" : SideBoxText.BoxLabel(set ? item : 0);
            if (box.text != label) box.text = label;
            ListTapRouter.Register(_inspectorLoop, box, () =>
            {
                if (!_ecsReady || !_em.Exists(entity) || !_em.HasBuffer<OutputPortFilter>(entity)) return;
                var onMap = SideItemPicker.ItemsOnMap(_em);
                SideItemPicker.Show(SideItemPicker.HudRoot(), SideBoxText.PickerTitle(sideName), suggested, onMap,
                                    set ? item : 0, picked =>
                {
                    if (!_ecsReady || !_em.Exists(entity) || !_em.HasBuffer<OutputPortFilter>(entity)) return;
                    var live = FilterSystem.ReadRules(_em.GetBuffer<OutputPortFilter>(entity, isReadOnly: true));
                    PortFilterRules.SetSide(live, side, picked > 0 ? picked : PortFilterRules.Everything);
                    FilterSystem.WriteRules(_em.GetBuffer<OutputPortFilter>(entity), live);
                    SaveManager.Instance?.SaveLocal();
                    RefreshInspectorContent();
                });
            });
        }

        // ── Storage (chem cycles, docs/agents/tasks/feature-chem-cycles.md) ────

        /// <summary>
        /// A Storage's loop list: one row per listed or arrived item with a count stepper (0 = not kept), whether
        /// Loop out leads back to Loop in, and what the loop holds against the list's budget (elements for
        /// chemistry items).
        /// </summary>
        private void AddStorageSection(Entity entity)
        {
            if (!_em.HasBuffer<StorageTarget>(entity)) return;
            var targets = StorageSystem.ReadTargets(_em, entity);

            AddInspectorRow(_inspectorLoop, Loc.Ui("—— Loop ——"));
            var status = _em.HasComponent<StorageStatus>(entity) ? _em.GetComponentData<StorageStatus>(entity) : default;
            if (status.Closed != 0)
                AddInspectorRow(_inspectorLoop, Loc.Ui("Closed loop past {0|# building|# buildings}.", status.Buildings));
            else
                AddInspectorRow(_inspectorLoop, StorageBreakText((StorageRules.Break)status.Broken));
            if (targets.Count == 0)
                AddInspectorRow(_inspectorLoop, Loc.Ui("Nothing kept: everything goes on by Overflow. Set counts below."));
            if (status.OverList != 0)
                AddInspectorRow(_inspectorLoop, Loc.Ui("The loop holds more than its setting: something on the loop adds material. " +
                                                   "Put sources on the stream above the Cycle Filter instead."));

            if (_em.HasBuffer<StorageLoopCount>(entity))
            {
                var counts = _em.GetBuffer<StorageLoopCount>(entity, isReadOnly: true);
                var parts  = new List<string>();
                for (int i = 0; i < counts.Length; i++)
                    parts.Add($"{StorageRules.KeyName(counts[i].Key)} {counts[i].Have}/{counts[i].Want}");
                if (parts.Count > 0) AddInspectorRow(_inspectorLoop, Loc.Ui("In the loop: {0}", string.Join(" · ", parts)));
            }
            if (status.Overflowed > 0) AddInspectorRow(_inspectorLoop, Loc.Ui("Sent to Overflow: {0}", status.Overflowed));
            AddStorageCycleRows(entity, status);

            // One row per key set, then the atoms (or items) of everything that has arrived.
            var keys = new List<int>();
            foreach (var (key, _) in targets) keys.Add(key);
            if (_em.HasBuffer<FilterSeenItem>(entity))
            {
                var seen = _em.GetBuffer<FilterSeenItem>(entity, isReadOnly: true);
                for (int i = 0; i < seen.Length; i++)
                    foreach (var (key, _) in StorageRules.KeysOfItem(seen[i].ItemID))
                        if (!keys.Contains(key)) keys.Add(key);
            }
            AddInspectorRow(_inspectorLoop, Loc.Ui("—— Keep in the loop ——"));
            if (keys.Count == 0)
                AddInspectorRow(_inspectorLoop, Loc.Ui("Run the stream into the Cycle Filter. Each element that arrives gets a row here."));
            foreach (int key in keys)
                AddStorageRow(entity, targets, key);
        }

        internal static string StorageBreakText(StorageRules.Break broken) => broken switch
        {
            StorageRules.Break.NoChannel     => Loc.Ui("No loop yet: draw a channel from the Cycle Filter's side output."),
            StorageRules.Break.EndsElsewhere => Loc.Ui("The loop ends somewhere else: bring its channel back onto the stream above the Cycle Filter."),
            StorageRules.Break.SplitsOff     => Loc.Ui("The loop splits off: a split on the loop's channel sends material away."),
            _                                => Loc.Ui("The loop does not come back: join its channel onto the stream above the Cycle Filter."),
        };

        /// <summary>
        /// Chem cycles: which cycle the loop runs (or which steps it still lacks), and a button per researched cycle
        /// that fills the loop list with what that cycle keeps going round.
        /// </summary>
        private void AddStorageCycleRows(Entity entity, StorageStatus status)
        {
            var complete = Cycles.At(status.Cycle - 1);
            if (complete != null)
                AddInspectorRow(_inspectorLoop, status.Closed == 0
                    ? Loc.Ui("{0}: every step is here, but the loop is not closed.", complete.DisplayName)
                    : status.OverList != 0 || !_em.HasBuffer<StorageTarget>(entity) || _em.GetBuffer<StorageTarget>(entity, isReadOnly: true).Length == 0
                        ? Loc.Ui("{0}: every step is here. Keep it on its list to earn loop entropy.", complete.DisplayName)
                        : LoopHoldsAnything(entity)
                            ? Loc.Ui("{0}: running. Its steps pay loop entropy every craft.", complete.DisplayName)
                            : Loc.Ui("{0}: ready. Send its elements down the stream to start it.", complete.DisplayName));
            else if (Cycles.At(status.NearCycle - 1) is { } near && _em.HasBuffer<StorageLoopRecipe>(entity))
            {
                var onLoop = new HashSet<int>();
                var buf = _em.GetBuffer<StorageLoopRecipe>(entity, isReadOnly: true);
                for (int i = 0; i < buf.Length; i++) onLoop.Add(buf[i].RecipeID);
                var missing = new List<string>();
                foreach (var s in near.steps)
                    if (!onLoop.Contains(s.recipeId))
                        missing.Add(string.IsNullOrEmpty(s.building) ? s.DisplayName : $"{s.DisplayName} ({s.BuildingName})");
                AddInspectorRow(_inspectorLoop, Loc.Ui("{0}: missing {1}.", near.DisplayName, string.Join(", ", missing)));
            }

            var research = ResearchService.Instance;
            foreach (var c in Cycles.All)
            {
                if (c?.loopTarget == null || c.loopTarget.Length == 0) continue;
                if (!string.IsNullOrEmpty(c.research) && (research == null || !research.IsUnlocked(c.research))) continue;
                var captured = c;
                var btn = _ui.Take<Button>(_inspectorLoop, "use-cycle");
                string text = Loc.Ui("Use {0}", c.DisplayName);
                if (btn.text != text) btn.text = text;
                _ui.Class(btn, "craft-btn");
                _ui.Class(btn, "inspector-card");
                ListTapRouter.Register(_inspectorLoop, btn, () =>
                {
                    if (!_ecsReady || !_em.Exists(entity) || !_em.HasBuffer<StorageTarget>(entity)) return;
                    // The cycle's loop target is items; WriteTargets turns them into atoms.
                    var list = new List<(int, int)>();
                    foreach (var t in captured.loopTarget)
                        if (t.itemId >= 0) list.Add((t.itemId, t.quantity));
                    StorageSystem.WriteTargets(_em.GetBuffer<StorageTarget>(entity), list);
                    SaveManager.Instance?.SaveLocal();
                    RefreshInspectorContent();
                });
            }
        }

        private bool LoopHoldsAnything(Entity entity)
        {
            if (!_em.HasBuffer<StorageLoopCount>(entity)) return false;
            var counts = _em.GetBuffer<StorageLoopCount>(entity, isReadOnly: true);
            for (int i = 0; i < counts.Length; i++) if (counts[i].Have > 0) return true;
            return false;
        }

        private void AddStorageRow(Entity entity, List<(int key, int count)> targets, int itemId)
        {
            int count = StorageRules.CountOf(targets, itemId);
            var row = _ui.Take<VisualElement>(_inspectorLoop, "storage-row");
            _ui.Class(row, "filter-row");
            ItemIcon(row, itemId >= 0 ? ItemDatabase.Instance?.Get(itemId)?.icon : null);
            _ui.Label(row, "name", StorageRules.KeyName(itemId), "filter-row__name");
            foreach (int delta in new[] { -1, 0, 1 })
            {
                int captured = delta;
                var btn = _ui.Take<Button>(row, "step");
                string text = delta < 0 ? "-" : delta > 0 ? "+" : count.ToString();
                if (btn.text != text) btn.text = text;
                _ui.Class(btn, "filter-side-btn");
                _ui.Class(btn, "filter-side-btn--on", delta == 0 && count > 0);
                if (delta == 0) continue;
                ListTapRouter.Register(_inspectorLoop, btn, () =>
                {
                    if (!_ecsReady || !_em.Exists(entity) || !_em.HasBuffer<StorageTarget>(entity)) return;
                    var live = StorageSystem.ReadTargets(_em, entity);
                    if (!StorageRules.SetCount(live, itemId, StorageRules.CountOf(live, itemId) + captured))
                    {
                        InventoryPopupController.NotifyWarning(Loc.Ui("A Cycle Filter keeps up to {0} elements or items.", StorageRules.MaxTargets));
                        return;
                    }
                    StorageSystem.WriteTargets(_em.GetBuffer<StorageTarget>(entity), live);
                    SaveManager.Instance?.SaveLocal();
                    RefreshInspectorContent();
                });
            }
        }

        // ── Feeding by reach (Biology) ─────────────────────────────────────────

        /// <summary>The selected building's ring (if it eats) and lines to what it eats from and feeds.</summary>
        private void ShowSelectedFeeding(Entity entity, LivingBuilding living, int cellX, int cellY)
        {
            var gr = GetGridRenderer();
            if (gr == null || cellX < 0) return;
            float cs   = gr.CellSize;
            int   type = _em.GetComponentData<BuildingData>(entity).BuildingType;
            if (living.Reach > 0f)
                EnsureRadiusIndicator()?.Show(new Vector3(cellX * cs, 0f, cellY * cs), (living.Reach + 0.5f) * cs, FeedLines.ColorOf(type));
            EnsureConnectionRenderer()?.Show(FeedLines.ForPlaced(_em, cs, entity, feeds: true));
        }

        /// <summary>
        /// In a living world: shows on the map how far this building takes food from, and lets the player choose what
        /// happens to items nothing needs: sold to Maxwell's Demon, or kept in the inventory.
        /// </summary>
        private void AddFeedingSection(Entity entity, int cellX, int cellY)
        {
            if (!_em.HasComponent<LivingBuilding>(entity)) return;
            var living = _em.GetComponentData<LivingBuilding>(entity);
            ShowSelectedFeeding(entity, living, cellX, cellY);

            if (_em.HasComponent<AtpSource>(entity))
            {
                AddInspectorRow(_inspectorStatic, Loc.Ui("Makes {0:0.#} ATP a minute", _em.GetComponentData<AtpSource>(entity).PerMinute));
                return;   // no items to sell or keep
            }
            // Nothing in reach makes an ingredient: say so, or the building just sits there (feeding has no belts to see).
            if (_em.HasBuffer<RecipeInputSlot>(entity))
                foreach (int item in FeedLines.Unfed(_em, entity))
                {
                    var so = ItemDatabase.GetStatic(item);
                    var warn = _ui.Label(_inspectorStatic, "row", Loc.Ui("Nothing within {0:0} tiles makes {1}. Move it closer to one that does.",
                        living.Reach, so != null ? so.DisplayName : item.ToString()), "recipe-inputs");
                    warn.style.whiteSpace = WhiteSpace.Normal;   // a sentence: wrap instead of running off the panel
                }

            if (living.AtpPerCraft > 0)
                AddInspectorRow(_inspectorStatic, living.Wants != 0
                    ? Loc.Ui("Waiting for ATP ({0} / {1})", living.Atp, living.AtpPerCraft)
                    : Loc.Ui("Each craft uses {0:0.#} ATP", living.AtpPerCraft * (1f - living.AtpSaving)));

            var row = _ui.Take<VisualElement>(_inspectorStatic, "spare-row");
            _ui.Class(row, "filter-row");
            _ui.Label(row, "name", Loc.Ui("Spare items"), "filter-row__name");
            foreach (bool keep in new[] { false, true })
            {
                var btn = _ui.Take<Button>(row, "spare");
                string text = keep ? Loc.Ui("Keep") : Loc.Ui("Sell");
                if (btn.text != text) btn.text = text;
                _ui.Class(btn, "filter-side-btn");
                _ui.Class(btn, "recipe-mode-btn");
                _ui.Class(btn, "filter-side-btn--on", keep == (living.Keep != 0));
                ListTapRouter.Register(_inspectorStatic, btn, () =>
                {
                    if (!_ecsReady || !_em.Exists(entity) || !_em.HasComponent<LivingBuilding>(entity)) return;
                    var now = _em.GetComponentData<LivingBuilding>(entity);
                    now.Keep = (byte)(keep ? 1 : 0);
                    _em.SetComponentData(entity, now);
                    SaveManager.Instance?.SaveLocal();
                    RefreshInspectorContent();
                });
            }
        }

        // ── Stream stacks (Chemistry, 2026-11-27) ──────────────────────────────

        /// <summary>
        /// On a Chemistry harvester (<see cref="StreamStack"/>, #829) once Gas Compression is researched: how many of its
        /// products ride the stream as one item (1 up to what research allows). A stack waits in the harvester until
        /// it is full; a building downstream takes as many as it has room for and leaves the rest.
        /// </summary>
        private void AddStreamStackSection(Entity entity)
        {
            if (!_em.HasComponent<StreamStack>(entity)) return;
            int max = StreamStackRules.MaxUnlocked(ResearchService.Instance != null
                ? 1 + (int)ResearchService.Instance.GetEffectTotal(ResearchEffectType.StreamStack) : 1);
            if (max <= 1) return;
            int current = StreamStackRules.Effective(_em.GetComponentData<StreamStack>(entity).Size, max);

            AddInspectorRow(_inspectorStatic, Loc.Ui("—— Stream stacks ——"));
            var row = _ui.Take<VisualElement>(_inspectorStatic, "stack-row");
            _ui.Class(row, "filter-row");
            _ui.Label(row, "name", Loc.Ui("Items per stack"), "filter-row__name");
            for (int size = 1; size <= max; size++)
            {
                int captured = size;
                var btn = _ui.Take<Button>(row, "stack");
                string text = size.ToString();
                if (btn.text != text) btn.text = text;
                _ui.Class(btn, "filter-side-btn");
                _ui.Class(btn, "filter-side-btn--on", size == current);
                StyleStackButton(btn, size, size == current);
                ListTapRouter.Register(_inspectorStatic, btn, () =>
                {
                    if (!_ecsReady || !_em.Exists(entity) || !_em.HasComponent<StreamStack>(entity)) return;
                    _em.SetComponentData(entity, new StreamStack { Size = (byte)StreamStackRules.Clamp(captured) });
                    SaveManager.Instance?.SaveLocal();
                    RefreshInspectorContent();
                });
            }
            if (current > 1)
                AddInspectorRow(_inspectorStatic, Loc.Ui("Drops {0} at a time; buildings downstream take what they have room for.", current));
        }

        /// <summary>
        /// A stack button in its stack colour (<see cref="StreamStackRules.StackColor"/>), the same colour its stacks
        /// glow on the stream: an outline, filled when chosen. Size 1 has no colour and keeps the default look.
        /// </summary>
        private static void StyleStackButton(Button btn, int size, bool chosen)
        {
            var c = StreamStackRules.StackColor(size);
            if (c.a <= 0f)
            {
                btn.style.borderTopColor = btn.style.borderBottomColor = btn.style.borderLeftColor = btn.style.borderRightColor = StyleKeyword.Null;
                btn.style.backgroundColor = StyleKeyword.Null;
                return;
            }
            btn.style.borderTopColor = btn.style.borderBottomColor = btn.style.borderLeftColor = btn.style.borderRightColor = c;
            btn.style.borderTopWidth = btn.style.borderBottomWidth = btn.style.borderLeftWidth = btn.style.borderRightWidth = 2f;
            btn.style.backgroundColor = chosen ? new StyleColor(new Color(c.r, c.g, c.b, 0.55f)) : new StyleColor(StyleKeyword.Null);
        }

        // ── Nucleon Harvester merge (#313) ────────────────────────────────────

        /// <summary>
        /// On a Harvester next to an opposite-polarity Harvester (Up beside Down Quarks), once Nucleon
        /// Harvesting is researched: a Merge row. The fee makes two Harvesters + merge cost exactly one placed
        /// Nucleon Harvester (NucleonHarvesterMerge.Fee).
        /// </summary>
        private void AddNucleonMergeSection(Entity entity, BuildingSO so, int cellX, int cellY)
        {
            if (so == null || so.id != NucleonHarvesterMerge.HarvesterId || cellX < 0) return;
            if (!(ResearchService.Instance?.IsUnlocked(NucleonHarvesterMerge.ResearchId) ?? false)) return;
            var nucleon = FindPlaceableBuilding(NucleonHarvesterMerge.NucleonHarvesterId);
            if (nucleon == null) return;
            if (!TryFindMergePartner(entity, so, new Vector2Int(cellX, cellY), out var partner)) return;

            long fee     = NucleonHarvesterMerge.Fee(nucleon, so, CostReduction());
            long listFee = NucleonHarvesterMerge.Fee(nucleon, so, 0f);
            bool canAfford = GetBaseCurrency() >= CostIn(fee);

            var row = _ui.Take<VisualElement>(_inspectorUpgrades, "merge-row");
            _ui.Class(row, "upgrade-row");
            _ui.Label(row, "name", Loc.Ui("Nucleon Harvester"), "upgrade-row-name");
            _ui.Label(row, "desc", Loc.Ui("Merge with the neighbouring Harvester into one Nucleon Harvester. " +
                                   "It makes protons or neutrons straight from the fields, no Combiner needed."), "upgrade-row-desc");

            var footer = _ui.Take<VisualElement>(row, "footer");
            _ui.Class(footer, "upgrade-row-footer");
            var costLabel = _ui.Label(footer, "cost", CostText(fee), "upgrade-row-cost");
            if (!canAfford) _ui.Class(costLabel, "upgrade-row-cost--unaffordable");
            var btn = _ui.Take<Button>(footer, "merge");
            if (btn.text != Loc.Ui("Merge")) btn.text = Loc.Ui("Merge");
            _ui.Class(btn, "craft-btn");
            btn.SetEnabled(canAfford);
            ListTapRouter.Register(_inspectorUpgrades, btn,
                () => MergeIntoNucleonHarvester(entity, partner, so, nucleon, fee, listFee));
        }

        /// <summary>An orthogonally adjacent Harvester on a quark field collecting the opposite quark.</summary>
        private bool TryFindMergePartner(Entity self, BuildingSO harvester, Vector2Int cell, out Entity partner)
        {
            partner = Entity.Null;
            if (!IsQuarkField(cell)) return false;
            string mine = RecipeIdOf(self, harvester);

            using var query = _em.CreateEntityQuery(ComponentType.ReadOnly<BuildingData>(),
                                                    ComponentType.ReadOnly<GridPosition>(),
                                                    ComponentType.ReadOnly<RecipeProcessData>());
            using var entities = query.ToEntityArray(Unity.Collections.Allocator.Temp);
            foreach (var e in entities)
            {
                if (e == self || _em.GetComponentData<BuildingData>(e).BuildingType != harvester.buildingId) continue;
                var c = _em.GetComponentData<GridPosition>(e).Cell;
                var other = new Vector2Int(c.x, c.y);
                if (!NucleonHarvesterMerge.TryPlacement(cell, other, out _, out _) || !IsQuarkField(other)) continue;
                if (!NucleonHarvesterMerge.OpposingPolarity(mine, RecipeIdOf(e, harvester))) continue;
                partner = e;
                return true;
            }
            return false;
        }

        private void MergeIntoNucleonHarvester(Entity a, Entity b, BuildingSO harvester, BuildingSO nucleon, long fee, long listFee)
        {
            if (!_ecsReady || !_em.Exists(a) || !_em.Exists(b)) return; // changed while the panel was open
            var ca = _em.GetComponentData<GridPosition>(a).Cell;
            var cb = _em.GetComponentData<GridPosition>(b).Cell;
            if (!NucleonHarvesterMerge.TryPlacement(new Vector2Int(ca.x, ca.y), new Vector2Int(cb.x, cb.y),
                                                    out var anchor, out int rotation)) return;
            var placer = FindAnyObjectByType<BuildingPlacer>();
            if (placer == null || !TryDeductCurrency(fee, listFee)) return;

            var bdA = _em.GetComponentData<BuildingData>(a);
            var bdB = _em.GetComponentData<BuildingData>(b);
            int speed   = NucleonHarvesterMerge.CarriedLevel(bdA.UpgradeLevel, bdB.UpgradeLevel);
            int storage = NucleonHarvesterMerge.CarriedLevel(bdA.StorageUpgradeLevel, bdB.StorageUpgradeLevel);

            RemoveForMerge(a);
            RemoveForMerge(b);
            rotation = NucleonHarvesterMerge.PreferBeltedRotation(nucleon, anchor, rotation, IsBeltAt);

            var recipe = System.Array.Find(nucleon.supportedRecipes,
                                           r => r != null && r.id == NucleonHarvesterMerge.DefaultRecipeId);
            if (!placer.PlaceBuilding(anchor.x, anchor.y, nucleon, recipe, null, rotation, false, speed, storage))
                GameLogger.Warning($"[Inspector] Nucleon Harvester merge could not place at ({anchor.x},{anchor.y}).");

            GetBuildingVisualizer()?.Refresh();
            FindAnyObjectByType<ConveyorVisualizer>()?.RefreshAll();
            SaveManager.Instance?.SaveLocal();
            HideBuildingInspector();
            _hud?.ShowNotification("\u269B", Loc.Ui("Merged into a Nucleon Harvester. Tap it to choose protons or neutrons."));
        }

        private void RemoveForMerge(Entity e)
        {
            var c = _em.GetComponentData<GridPosition>(e).Cell;
            _em.DestroyEntity(e);
            GridOccupancy.Instance?.ReleaseRect(c.x, c.y, 1, 1);
            Crew.CrewNavHost.SetFootprint(c.x, c.y, 1, 1, false);
            GetBuildingVisualizer()?.RemoveBuilding(c.x, c.y);
        }

        private bool IsBeltAt(Vector2Int cell)
        {
            using var q = _em.CreateEntityQuery(ComponentType.ReadOnly<ConveyorSegmentData>());
            using var segs = q.ToComponentDataArray<ConveyorSegmentData>(Unity.Collections.Allocator.Temp);
            foreach (var s in segs)
                if (s.Cell.x == cell.x && s.Cell.y == cell.y) return true;
            return false;
        }

        private static bool IsQuarkField(Vector2Int cell) =>
            FieldGenerator.GetFieldAt(cell.x, cell.y)?.fieldType == "Quark";

        private string RecipeIdOf(Entity e, BuildingSO so)
        {
            int id = _em.GetComponentData<RecipeProcessData>(e).RecipeID;
            var r = so.supportedRecipes == null ? null
                : System.Array.Find(so.supportedRecipes, x => x != null && x.recipeId == id);
            return r?.id;
        }

        private BuildingSO FindPlaceableBuilding(string id)
        {
            if (_placement?.availableBuildings == null) return null;
            foreach (var entry in _placement.availableBuildings)
                if (entry.building != null && entry.building.id == id) return entry.building;
            return null;
        }

        // outMult / global speed exactly as ProductionSystem and CollectorSystem read them: the
        // megastructure's GlobalProductionBonus times the prestige shop's PrestigeData multipliers.
        private void ReadOutputMult(Entity entity, out float outMult, out float globalSpeed)
        {
            outMult = 1f;
            if (_em.HasComponent<LivingBuilding>(entity) && _em.GetComponentData<LivingBuilding>(entity).OutputMult > 0f)
                outMult *= _em.GetComponentData<LivingBuilding>(entity).OutputMult;   // Biology: genes
            globalSpeed = 1f;
            using (var q = _em.CreateEntityQuery(ComponentType.ReadOnly<GlobalProductionBonus>()))
            {
                if (!q.IsEmpty)
                {
                    var gb = q.GetSingleton<GlobalProductionBonus>();
                    outMult *= gb.OutputMult;
                    globalSpeed = gb.SpeedMult;
                }
            }
            // The recipe's own speed (Ignition Drive on the opening chain), as both systems read it.
            if (_em.HasComponent<RecipeProcessData>(entity))
                globalSpeed *= RecipeSpeedTable.For(_em.GetComponentData<RecipeProcessData>(entity).RecipeID);
            using (var wq = _em.CreateEntityQuery(ComponentType.ReadOnly<ActiveWorldRules>()))
            {
                if (!wq.IsEmpty)
                {
                    var wr = wq.GetSingleton<ActiveWorldRules>();
                    if (wr.OutputMult > 0f) outMult     *= wr.OutputMult;
                    if (wr.SpeedMult  > 0f) globalSpeed *= wr.SpeedMult;
                }
            }
            using (var pq = _em.CreateEntityQuery(ComponentType.ReadOnly<PrestigeData>()))
            {
                if (pq.IsEmpty) return;
                var pd = pq.GetSingleton<PrestigeData>();
                if (pd.OutputMultiplier > 0f) outMult     *= pd.OutputMultiplier;
                if (pd.SpeedMultiplier  > 0f) globalSpeed *= pd.SpeedMultiplier;
            }
        }

        private string[] CrafterValueLines(List<(int itemId, int quantity)> outs, BuildingData building)
        {
            var process = _em.GetComponentData<RecipeProcessData>(_inspectorEntity);
            ReadOutputMult(_inspectorEntity, out float outMult, out float globalSpeed);
            bool hasPower = _em.HasComponent<PowerStatus>(_inspectorEntity);
            float powerRatio = hasPower ? _em.GetComponentData<PowerStatus>(_inspectorEntity).ThrottleRatio : 1f;

            float price = SurplusSale.DemonPrice(outs[0].itemId);
            double perCraft = ItemValue.PerCraft(outs, SurplusSale.DemonPrice, outMult, process.ByproductEntropy);
            float speed = building.ProductionSpeed * powerRatio * globalSpeed;
            double perSecond = ItemValue.PerSecond(perCraft, process.CraftTime, speed);
            return ValueLines(price, perCraft, outMult, perSecond, hasPower && powerRatio <= 0f,
                              ItemStars.Count(outs[0].itemId));
        }

        /// <summary>
        /// The inspector's surplus row: what reaches a full input and is sold, and what it pays. Pure (unit-tested).
        /// </summary>
        internal static string SurplusLine(float itemsPerSecond, double entropyPerSecond, float fraction)
        {
            if (itemsPerSecond <= 0f) return Loc.Ui("Surplus: none (inputs keep up)");
            return Loc.Ui("Selling surplus: {0:0.##}/s for {1:0.##} ◈/s ({2:0}% of value)", itemsPerSecond, entropyPerSecond, fraction * 100f);
        }

        /// <summary>
        /// The inspector's value rows for a crafter: price each, value per craft, value per second. Always three
        /// rows so the 1 s rebuild keeps its layout.
        /// </summary>
        internal static string[] ValueLines(float price, double perCraft, float outMult, double perSecond, bool noPower,
                                            int stars = 0)
        {
            string craft = outMult > 1.001f
                ? Loc.Ui("×{0:0.##} output → {1} per craft", outMult, NumberFormat.Entropy(perCraft))
                : Loc.Ui("{0} per craft", NumberFormat.Entropy(perCraft));
            string rate = noPower
                ? Loc.Ui("≈ ◈ 0 /s (no power)")
                : Loc.Ui("≈ {0} /s at current speed", NumberFormat.Entropy(perSecond));
            return new[] { HudText.WorthEachText(price, stars), craft, rate };
        }

        /// <summary>
        /// Whether the inspector shows what a building's output is worth (entropy a second, per craft, surplus sales).
        /// Not in the crew world: money comes from trucks and the dock, not from a building, so its rows are the item
        /// rates only (owner 2026-12-09). Pure (unit-tested).
        /// </summary>
        internal static bool ShowsValueRows(bool crewLive) => !crewLive;

        /// <summary>The collector's value row, e.g. "≈ ◈ 2.5 /s".</summary>
        internal static string CollectorValueLine(double perSecond) =>
            $"≈ {NumberFormat.Entropy(perSecond)} /s";

        private float CostReduction()
        {
            using var q = _em.CreateEntityQuery(ComponentType.ReadOnly<PrestigeData>());
            return q.IsEmpty ? 0f : q.GetSingleton<PrestigeData>().CostReduction;
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        // Every price in the inspector is an entropy price; while the crew world is live it is charged and shown in $
        // (cost / crew_money_scale) through MoneyWallet, which picks the currency.
        private bool CrewLive => _ecsReady && MoneyWallet.IsLive(_moneyQuery);

        /// <summary>What the player holds in the currency the live world charges: whole $ in the crew world, else entropy.</summary>
        private long GetBaseCurrency() =>
            !_ecsReady ? 0L : CrewLive ? (long)System.Math.Floor(MoneyWallet.Balance(_moneyQuery)) : EntropyWallet.Balance(_playerQuery);

        /// <summary>An entropy price in the live world's currency (what to compare with <see cref="GetBaseCurrency"/>).</summary>
        private long CostIn(long entropyCost) => CrewLive ? MoneyWallet.UpgradeMoney(entropyCost) : entropyCost;

        private string CostText(long entropyCost) =>
            CrewLive ? MoneyFormat.Format(MoneyWallet.UpgradeMoney(entropyCost)) : $"{NumberFormat.Compact(entropyCost)} e";

        private bool TryDeductCurrency(long cost, long listPrice = 0) => MoneyWallet.Spend(_playerQuery, _moneyQuery, cost, listPrice);

        private BuildingSO GetBuildingSO(Entity entity)
        {
            if (!_ecsReady || !_em.HasComponent<BuildingData>(entity)) return null;
            int buildingType = _em.GetComponentData<BuildingData>(entity).BuildingType;
            if (_placement?.availableBuildings == null) return null;
            foreach (var entry in _placement.availableBuildings)
            {
                if (entry.building != null && entry.building.buildingId == buildingType)
                    return entry.building;
            }
            return null;
        }

        float _autoRecipeTimer;

        /// <summary>
        /// Biology: a building placed before its life form evolved has no recipe it can use, so it is placed without one.
        /// Once that form evolves (live, offline or on load), give it the recipe when it is the only one it can use, as
        /// placement does; otherwise it sat idle until the player happened to open it.
        /// </summary>
        private void AssignWaitingLivingRecipes()
        {
            if (!_ecsReady || ECSLoadBridge.Instance == null || !ECSLoadBridge.Instance.IsLoaded) return;
            using var query = _em.CreateEntityQuery(ComponentType.ReadOnly<LivingBuilding>(),
                ComponentType.ReadOnly<RecipeProcessData>(), ComponentType.ReadOnly<BuildingData>());
            if (query.IsEmpty) return;
            using var entities = query.ToEntityArray(Unity.Collections.Allocator.Temp);
            foreach (var e in entities)
            {
                if (_em.GetComponentData<RecipeProcessData>(e).RecipeID >= 0) continue;
                if (_em.HasComponent<CollectorData>(e)) continue;   // a harvester's recipe comes from its pool
                var recipe = RecipeAvailability.SoleAvailable(GetBuildingSO(e));
                if (recipe == null) continue;
                SetBuildingRecipe(e, recipe, auto: true);
                if (e == _inspectorEntity) RefreshInspectorContent();
            }
        }

        private void SetBuildingRecipe(Entity entity, RecipeSO recipe, bool auto = false)
        {
            if (!_ecsReady || !_em.Exists(entity) || recipe == null) return;
            bool changed = !_em.HasComponent<RecipeProcessData>(entity) ||
                           _em.GetComponentData<RecipeProcessData>(entity).RecipeID != recipe.recipeId;

            // Process data (a stack's craft time), recipe slots, staged inputs back to the input, and the power draw
            // (Neutron Capture Slow/Fast follow their recipe; a stack draws its layers' power). Then the rule below sells
            // what the new recipe does not use and the new recipe re-gathers the rest.
            var so = FindBuildingSOForEntity(entity);
            StackRules.ApplyRecipe(_em, entity, so, recipe);
            if (changed) TelemetryService.Instance?.RecordRecipeSet(so != null ? so.id : "", recipe.id, auto);
            SellInputsTheRecipeDoesNotUse(entity);
            MoveOutputsTheRecipeDoesNotMake(entity);

            // Drives the tutorial's "set the Combiner to Proton" step (combiner_recipe_set).
            _hud?.NotifyBuildingRecipeSet();
        }

        private void AddInspectorRow(VisualElement target, string text)
        {
            if (target == null) return;
            _ui.Label(target, "row", text, "recipe-inputs");
        }

        // ── Stable buffer rows ────────────────────────────────────────────────

        /// <summary>
        /// Rows for a building buffer whose count doesn't change as items flow: every expected item id
        /// first (in recipe order, quantity 0 when absent), then any unexpected items the buffer holds
        /// (e.g. leftovers from a previous recipe). Duplicate ids are merged into one row.
        /// </summary>
        internal static List<(int itemId, int quantity)> StableBufferRows(
            IReadOnlyList<int> expectedItemIds, IReadOnlyList<(int itemId, int quantity)> contents)
        {
            var rows = new List<(int itemId, int quantity)>();
            if (expectedItemIds != null)
                foreach (var id in expectedItemIds)
                    if (IndexOfItem(rows, id) < 0) rows.Add((id, 0));

            if (contents != null)
                foreach (var (id, qty) in contents)
                {
                    int i = IndexOfItem(rows, id);
                    if (i >= 0) rows[i] = (id, rows[i].quantity + qty);
                    else        rows.Add((id, qty));
                }
            return rows;
        }

        private static int IndexOfItem(List<(int itemId, int quantity)> rows, int itemId)
        {
            for (int i = 0; i < rows.Count; i++)
                if (rows[i].itemId == itemId) return i;
            return -1;
        }

        /// <summary>
        /// The input buffer section is shown whenever the building can hold inputs at all (a recipe with
        /// inputs, or a sink), not only while items happen to be sitting in it.
        /// </summary>
        internal static bool ShowInputBufferSection(int bufferLength, int recipeInputCount, bool isSink)
            => bufferLength > 0 || recipeInputCount > 0 || isSink;

        private List<int> RecipeInputIds(Entity entity)
        {
            var ids = new List<int>();
            if (!_em.HasBuffer<RecipeInputSlot>(entity)) return ids;
            var buf = _em.GetBuffer<RecipeInputSlot>(entity, isReadOnly: true);
            for (int i = 0; i < buf.Length; i++) ids.Add(buf[i].ItemID);
            return ids;
        }

        private List<int> RecipeOutputIds(Entity entity)
        {
            var ids = new List<int>();
            if (!_em.HasBuffer<RecipeOutputSlot>(entity)) return ids;
            var buf = _em.GetBuffer<RecipeOutputSlot>(entity, isReadOnly: true);
            for (int i = 0; i < buf.Length; i++) ids.Add(buf[i].ItemID);
            return ids;
        }

        // ── Craft progress bar ────────────────────────────────────────────────

        private static float CraftFraction(RecipeProcessData rp)
            => rp.CraftTime > 0f ? Mathf.Clamp01(rp.Progress / rp.CraftTime) : 0f;

        /// <summary>A harvester's progress toward its next item: its timer counts up to 1 / OutputRate. Pure (unit-tested).</summary>
        // The recipe a field collector runs (its pace: collector_seconds), from the entity's RecipeProcessData.
        RecipeSO CollectorRecipe(Entity entity, BuildingSO so) =>
            _em.HasComponent<RecipeProcessData>(entity)
                ? BuildingSO.SupportedRecipe(so, _em.GetComponentData<RecipeProcessData>(entity).RecipeID)
                : null;

        internal static float CollectorFraction(CollectorData c)
        {
            float rate = c.OutputRate > 0f ? c.OutputRate : 1f;
            return Mathf.Clamp01(c.Timer * rate);
        }

        private VisualElement AddCraftProgressBar(VisualElement parent, RecipeProcessData rp)
            => AddProgressBar(parent, CraftFraction(rp));

        /// <summary>
        /// A recipe waiting to evolve (Biology): "Waiting to evolve: Worm", a gold bar of its parent's generations and
        /// "Complex Cell made: 12 / 30 (Tissue Culture)", so a building with nothing to make yet shows why.
        /// </summary>
        private void AddEvolveProgress(LifeForm form)
        {
            var save = SaveManager.Instance != null ? SaveManager.Instance.Current : null;
            int need = Evolution.Needed(save, form);
            int made = Mathf.Min(need, Evolution.Generations(save, form.Parent));
            AddInspectorRow(_inspectorStatic, Loc.Ui("Waiting to evolve: {0}", form.Recipe.DisplayName));
            AddProgressBar(_inspectorStatic, need <= 0 ? 1f : (float)made / need, EvolveColor);
            var maker = form.Parent.Recipe.validBuildings != null && form.Parent.Recipe.validBuildings.Length > 0
                ? form.Parent.Recipe.validBuildings[0] : null;
            AddInspectorRow(_inspectorStatic, maker != null
                ? Loc.Ui("{0} made: {1} / {2} ({3})", form.Parent.Recipe.DisplayName, made, need, maker.DisplayName)
                : Loc.Ui("{0} made: {1} / {2}", form.Parent.Recipe.DisplayName, made, need));
        }

        /// <summary>Evolving progress: gold, apart from the blue craft bar (also the map's waiting bar).</summary>
        internal static readonly Color EvolveColor = new(1.00f, 0.78f, 0.25f);

        private VisualElement AddProgressBar(VisualElement parent, float fraction) =>
            AddProgressBar(parent, fraction, new Color(0.30f, 0.80f, 1.00f)); // crest blue

        private VisualElement AddProgressBar(VisualElement parent, float fraction, Color color)
        {
            var bar = _ui.Take<VisualElement>(parent, "progress");
            bar.style.height              = 10;
            bar.style.marginTop           = 2;
            bar.style.marginBottom        = 4;
            bar.style.backgroundColor     = new Color(0f, 0f, 0f, 0.35f);
            bar.style.borderTopLeftRadius = 3; bar.style.borderTopRightRadius = 3;
            bar.style.borderBottomLeftRadius = 3; bar.style.borderBottomRightRadius = 3;
            bar.style.overflow            = Overflow.Hidden;

            var fill = _ui.Take<VisualElement>(bar, "fill");
            fill.style.height          = Length.Percent(100);
            fill.style.width           = Length.Percent(100);
            fill.style.transformOrigin = new TransformOrigin(Length.Percent(0), Length.Percent(50));
            fill.style.backgroundColor = color;
            SetFill(fill, fraction);
            return fill;
        }

        /// <summary>
        /// Shows a fill's fraction by scaling it from its left edge. A width percent forced a layout pass on every frame the bar
        /// moved (#958 item 5); scale is a transform, so it skips layout. Skips the write when the bar would not visibly change.
        /// </summary>
        internal static void SetFill(VisualElement fill, float fraction)
        {
            float f = Mathf.Clamp01(fraction);
            var now = fill.style.scale.value.value;
            if (fill.style.scale.keyword == StyleKeyword.Undefined && Mathf.Abs(now.x - f) < 0.001f && Mathf.Approximately(now.y, 1f)) return;
            fill.style.scale = new Scale(new Vector2(f, 1f));
        }

        private void UpdateCraftProgressBar()
        {
            if (_craftProgressFill == null || !_ecsReady) return;
            if (_inspectorEntity == Entity.Null || !_em.Exists(_inspectorEntity)) return;
            float fraction;
            if (_em.HasComponent<CollectorData>(_inspectorEntity))
                fraction = CollectorFraction(_em.GetComponentData<CollectorData>(_inspectorEntity));
            else if (_em.HasComponent<RecipeProcessData>(_inspectorEntity))
                fraction = CraftFraction(_em.GetComponentData<RecipeProcessData>(_inspectorEntity));
            else return;
            SetFill(_craftProgressFill, fraction);
        }

        // ── Empty buffer into player inventory ────────────────────────────────

        /// <summary>The banner shown after an Empty button moves a buffer into the inventory. Pure (tested).</summary>
        internal static string EmptiedMessage(bool input) =>
            input ? Loc.Ui("Input emptied to inventory") : Loc.Ui("Output emptied to inventory");

        /// <summary>
        /// "IN [chip][chip] [empty]": a label, one chip per buffer row, and a small icon button that empties
        /// the buffer into the player inventory. The button is disabled (not removed) when there is
        /// nothing to empty, so the line keeps its shape between rebuilds.
        /// </summary>
        /// <summary>"Making Proton" above the progress bar (Status, mockup).</summary>
        private void AddDoingLine(string text) => _ui.Label(_inspectorStatic, "doing", text, "inspector-doing");

        private string FirstOutputName()
        {
            var ids = RecipeOutputIds(_inspectorEntity);
            return ids != null && ids.Count > 0 ? ItemName(ids[0]) : null;
        }

        /// <summary>A small raised tile: a muted label over a bold value (Status tiles, Info facts).</summary>
        private void AddTile(VisualElement parent, string key, string label, string value, string cls)
        {
            var tile = _ui.Take<VisualElement>(parent, key);
            _ui.Class(tile, "inspector-tile-base");
            _ui.Class(tile, cls);
            _ui.Label(tile, "k", label, "inspector-tile__label");
            _ui.Label(tile, "v", value, "inspector-tile__value");
        }

        /// <summary>One side of In -> Out: its title, then a row per item (icon, name, count).</summary>
        private void MakeIoBox(VisualElement parent, string key, string label, List<(int itemId, int quantity)> rows)
        {
            var box = _ui.Take<VisualElement>(parent, key);
            _ui.Class(box, "inspector-io__box");
            _ui.Label(box, "title", label, "inspector-io__title");
            foreach (var (itemId, quantity) in rows)
            {
                var row = _ui.Take<VisualElement>(box, "row");
                row.pickingMode = PickingMode.Ignore;
                _ui.Class(row, "inspector-io__row");
                _ui.Class(row, "inspector-io__row--empty", quantity <= 0);
                _ui.Own(row);
                var icon = ItemDatabase.Instance?.Get(itemId)?.icon;
                if (icon != null)
                {
                    var img = _ui.Take<VisualElement>(row, "icon");
                    img.pickingMode = PickingMode.Ignore;
                    _ui.Class(img, "inspector-chip__icon");
                    img.style.backgroundImage = new StyleBackground(icon);
                }
                _ui.Label(row, "name", ItemName(itemId), "inspector-io__name").pickingMode = PickingMode.Ignore;
                _ui.Label(row, "count", $"×{quantity}", "inspector-io__count").pickingMode = PickingMode.Ignore;
            }
        }

        /// <summary>"Empty input" / "Empty output": always present, disabled when there is nothing to empty.</summary>
        private void MakeEmptyButton(VisualElement parent, string key, string text, bool enabled, System.Action onEmpty)
        {
            var btn = _ui.Take<Button>(parent, key);
            _ui.Class(btn, "inspector-empty-btn");
            if (btn.text != text) btn.text = text;
            btn.SetEnabled(enabled);
            // Routed from the pane (a ScrollView): on touch it swallows a Button's own Clickable. See ListTapRouter.
            ListTapRouter.Register(_inspectorStatic, btn, onEmpty);
        }

        /// <summary>A creation-buffer chip's count: gathered of needed, e.g. "112/146".</summary>
        internal static string StagedCountText(int have, int need) => $"{have}/{need}";

        /// <summary>An item's periodic-table tile (or its name when it has no icon) and its count.</summary>
        private VisualElement MakeItemChip(VisualElement parent, int itemId, int quantity, string countText = null)
        {
            var chip = _ui.Take<VisualElement>(parent, "chip");
            chip.pickingMode = PickingMode.Ignore;
            _ui.Class(chip, "inspector-chip");
            if (quantity <= 0) _ui.Class(chip, "inspector-chip--empty");

            var icon = ItemDatabase.Instance?.Get(itemId)?.icon;
            if (icon != null)
            {
                var img = _ui.Take<VisualElement>(chip, "icon");
                img.pickingMode = PickingMode.Ignore;
                _ui.Class(img, "inspector-chip__icon");
                img.style.backgroundImage = new StyleBackground(icon);
            }
            else
            {
                _ui.Label(chip, "name", ItemName(itemId), "inspector-chip__name").pickingMode = PickingMode.Ignore;
            }

            _ui.Label(chip, "count", countText ?? $"×{quantity}", "inspector-chip__count").pickingMode = PickingMode.Ignore;
            return chip;
        }

        // ── Tabs (owner 2026-12-10, InspectorTabs) ─────────────────────────────

        /// <summary>
        /// Shows the tabs whose panes the build filled, picks the remembered one for this building type (else the first),
        /// and shows only its pane. The bar is rebuilt only when the tabs or the pick change, so a tab tapped mid-refresh
        /// is never replaced under the finger.
        /// </summary>
        private void RefreshTabs()
        {
            var visible = InspectorTabs.Visible(HasContent(_inspectorStatic), HasContent(_inspectorRecipes),
                                                HasContent(_inspectorLoop), HasContent(_inspectorCrew), HasContent(_inspectorUpgrades),
                                                HasContent(_inspectorInfo));
            var shown = InspectorTabs.Resolve(_tabMemory.Get(_tabBuildingId), visible);

            SetPaneShown(_inspectorStatic,   shown == InspectorTabs.Tab.Status);
            SetPaneShown(_inspectorRecipes,  shown == InspectorTabs.Tab.Recipe);
            SetPaneShown(_inspectorLoop,     shown == InspectorTabs.Tab.Loop);
            SetPaneShown(_inspectorCrew,     shown == InspectorTabs.Tab.Crew);
            SetPaneShown(_inspectorUpgrades, shown == InspectorTabs.Tab.Upgrades);
            SetPaneShown(_inspectorInfo,     shown == InspectorTabs.Tab.Info);

            if (_inspectorTabBar == null) return;
            // One tab needs no bar (a filter with nothing set, a bare pole).
            _inspectorTabBar.style.display = visible.Count > 1 ? DisplayStyle.Flex : DisplayStyle.None;
            string key = string.Join(",", visible) + "|" + shown + "|" + _tabStorage + "|" + Loc.Ui("Status");
            if (key == _tabBarKey) return;
            _tabBarKey = key;
            _inspectorTabBar.Clear();
            foreach (var tab in visible)
            {
                var captured = tab;
                var btn = new Button(() => PickTab(captured)) { name = "inspector-tab-" + tab.ToString().ToLowerInvariant() };
                _ui.Class(btn, "inspector-tab");
                _ui.Class(btn, "inspector-tab--selected", tab == shown);
                var icon = new GlyphIcon(InspectorTabs.Icon(tab));
                _ui.Class(icon, "inspector-tab__icon");
                btn.Add(icon);
                var label = new Label(InspectorTabs.Label(tab, _tabStorage)) { pickingMode = PickingMode.Ignore };
                _ui.Class(label, "inspector-tab__label");
                btn.Add(label);
                _inspectorTabBar.Add(btn);
            }
        }

        private void PickTab(InspectorTabs.Tab tab)
        {
            _tabMemory.Set(_tabBuildingId, tab);
            RefreshTabs();
        }

        private static bool HasContent(ScrollView pane) => pane != null && pane.contentContainer.childCount > 0;

        private static void SetPaneShown(VisualElement pane, bool shown)
        {
            if (pane != null) pane.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
        }


        /// <summary>Moves the building's output buffer into the player inventory. True when anything moved.</summary>
        private bool EmptyOutputToInventory(Entity building)
        {
            if (!_ecsReady || _inventoryQuery.IsEmpty || !_em.Exists(building)) return false;
            if (!_em.HasBuffer<BuildingOutputSlot>(building)) return false;

            var outBuf = _em.GetBuffer<BuildingOutputSlot>(building);
            if (outBuf.Length == 0) return false;

            var inv = _em.GetBuffer<InventorySlot>(_inventoryQuery.GetSingletonEntity());
            for (int i = 0; i < outBuf.Length; i++)
                if (outBuf[i].Quantity > 0)
                    SlotBufferUtils.AddToInventory(ref inv, outBuf[i].ItemID, outBuf[i].Quantity);
            outBuf.Clear();

            RefreshInspectorContent();
            return true;
        }

        /// <summary>
        /// After a recipe change, inputs the new recipe doesn't use would sit in the buffer forever. Sell
        /// them at the surplus price (#312) and say so.
        /// </summary>
        private void SellInputsTheRecipeDoesNotUse(Entity entity)
        {
            if (!_em.HasBuffer<BuildingInputSlot>(entity) || _playerQuery.IsEmpty) return;
            long earned = SurplusSale.SellUnusedInputs(_em.GetBuffer<BuildingInputSlot>(entity),
                                                       _em.GetBuffer<RecipeInputSlot>(entity),
                                                       SurplusSale.DemonPrice, SurplusSale.CurrentFraction());
            if (earned <= 0) return;

            var progress = _playerQuery.GetSingleton<PlayerProgressData>();
            progress.BaseCurrency += earned;
            _playerQuery.SetSingleton(progress);
            InventoryPopupController.NotifyEntropy(earned);
        }

        /// <summary>
        /// After a recipe change, outputs made under the old recipe that the new one doesn't produce would leave
        /// on the belt (#341). Move them to the player's inventory instead and say so; outputs the new recipe
        /// also makes stay and keep shipping.
        /// </summary>
        private void MoveOutputsTheRecipeDoesNotMake(Entity entity)
        {
            if (!_ecsReady || _inventoryQuery.IsEmpty || !_em.Exists(entity)) return;
            if (!_em.HasBuffer<BuildingOutputSlot>(entity) || !_em.HasBuffer<RecipeOutputSlot>(entity)) return;

            var outBuf = _em.GetBuffer<BuildingOutputSlot>(entity);
            if (outBuf.Length == 0) return;

            var recipeOut = _em.GetBuffer<RecipeOutputSlot>(entity);
            var leaving = new System.Collections.Generic.List<(int id, int qty)>();
            for (int i = 0; i < outBuf.Length; i++)
                if (outBuf[i].Quantity > 0 && !RecipeSwitch.RecipeMakes(recipeOut, outBuf[i].ItemID))
                    leaving.Add((outBuf[i].ItemID, outBuf[i].Quantity));

            var inv = _em.GetBuffer<InventorySlot>(_inventoryQuery.GetSingletonEntity());
            int moved = RecipeSwitch.MoveUnproducedOutputsToInventory(outBuf, recipeOut, ref inv);
            if (moved <= 0) return;

            foreach (var (id, qty) in leaving)
                InventoryPopupController.Notify(ItemName(id), qty);
        }

        /// <summary>Moves the building's input buffer into the player inventory. True when anything moved.</summary>
        private bool EmptyInputToInventory(Entity building)
        {
            if (!_ecsReady || _inventoryQuery.IsEmpty || !_em.Exists(building)) return false;
            if (!_em.HasBuffer<BuildingInputSlot>(building)) return false;

            var inBuf = _em.GetBuffer<BuildingInputSlot>(building);
            if (inBuf.Length == 0) return false;

            var inv = _em.GetBuffer<InventorySlot>(_inventoryQuery.GetSingletonEntity());
            for (int i = 0; i < inBuf.Length; i++)
                if (inBuf[i].Quantity > 0)
                    SlotBufferUtils.AddToInventory(ref inv, inBuf[i].ItemID, inBuf[i].Quantity);
            inBuf.Clear();

            RefreshInspectorContent();
            return true;
        }

        // ── Header: recipe subtitle + On checkbox ─────────────────────────────

        /// <summary>
        /// The subtitle under the building name: what its recipe makes and what it takes ("Worm → 2Org",
        /// "Carbon → 3He"), so a building with a fixed recipe shows it too. Empty when no recipe is set or the
        /// building makes nothing. In Chemistry it is the reaction in formulas instead (<see cref="ChemSubtitle"/>).
        /// </summary>
        /// <summary>
        /// What a building puts out, each item once: the harvested item for a harvester, the recipe's products for a crafter.
        /// Empty with no output (or a crafter with no recipe yet).
        /// </summary>
        internal static List<string> OutputNames(EntityManager em, Entity entity)
        {
            var names = new List<string>();
            if (entity == Entity.Null || !em.Exists(entity) || !em.HasBuffer<RecipeOutputSlot>(entity)) return names;
            if (em.HasComponent<RecipeProcessData>(entity) && em.GetComponentData<RecipeProcessData>(entity).RecipeID < 0
                && !em.HasComponent<CollectorData>(entity))
                return names;
            var outs = em.GetBuffer<RecipeOutputSlot>(entity, isReadOnly: true);
            for (int i = 0; i < outs.Length; i++)
            {
                string name = ItemName(outs[i].ItemID);
                if (!string.IsNullOrEmpty(name) && !names.Contains(name)) names.Add(name);
            }
            return names;
        }

        internal static string ProductsSubtitle(EntityManager em, Entity entity, bool chemistry = false)
        {
            if (chemistry) return ChemSubtitle(em, entity);
            if (em.HasComponent<RecipeProcessData>(entity) && em.GetComponentData<RecipeProcessData>(entity).RecipeID < 0
                && !em.HasComponent<CollectorData>(entity))
                return "";
            var names = OutputNames(em, entity);
            if (names.Count == 0) return "";

            // Then what it takes, in the picker's short form: "Worm → 2Org".
            var terms = new List<string>();
            if (em.HasBuffer<RecipeInputSlot>(entity))
            {
                var ins = em.GetBuffer<RecipeInputSlot>(entity, isReadOnly: true);
                for (int i = 0; i < ins.Length; i++)
                {
                    if (ins[i].Quantity <= 0) continue;
                    var item = ItemDatabase.Instance?.Get(ins[i].ItemID);
                    terms.Add(RecipeText.Term(item?.symbol, item?.DisplayName ?? ItemName(ins[i].ItemID), ins[i].Quantity));
                }
            }
            return SubtitleText(names, RecipeText.Formula(terms));
        }

        /// <summary>
        /// Chemistry's subtitle: the set recipe as an equation in formulas, inputs first, as the recipe buttons write it
        /// ("CO₂ + 2NH₃ → CH₄N₂O + H₂O"). Empty when no recipe is set or the building makes nothing.
        /// </summary>
        internal static string ChemSubtitle(EntityManager em, Entity entity)
        {
            if (em.HasComponent<RecipeProcessData>(entity) && em.GetComponentData<RecipeProcessData>(entity).RecipeID < 0
                && !em.HasComponent<CollectorData>(entity))
                return "";
            if (!em.HasBuffer<RecipeOutputSlot>(entity)) return "";
            var outs = em.GetBuffer<RecipeOutputSlot>(entity, isReadOnly: true);
            var products = new List<string>(outs.Length);
            for (int i = 0; i < outs.Length; i++) products.Add(FormulaTermFor(outs[i].ItemID, outs[i].Quantity));
            if (products.Count == 0) return "";

            var inputs = new List<string>();
            if (em.HasBuffer<RecipeInputSlot>(entity))
            {
                var ins = em.GetBuffer<RecipeInputSlot>(entity, isReadOnly: true);
                for (int i = 0; i < ins.Length; i++)
                    if (ins[i].Quantity > 0) inputs.Add(FormulaTermFor(ins[i].ItemID, ins[i].Quantity));
            }
            return RecipeText.Equation(RecipeText.Formula(inputs), RecipeText.Formula(products));
        }

        static string FormulaTermFor(int itemId, int quantity)
        {
            var item = ItemDatabase.Instance?.Get(itemId);
            return RecipeText.FormulaTerm(item?.symbol, item?.DisplayName ?? ItemName(itemId), quantity);
        }

        /// <summary>True while the player is in Chemistry, where recipe lines are written as equations.</summary>
        static bool InChemistry() => WorldGate.ActiveWorldId() == "world_chemistry";

        /// <summary>"Worm → 2Org"; just the products when the recipe takes nothing.</summary>
        internal static string SubtitleText(IList<string> products, string inputs)
        {
            string made = string.Join(" + ", products);
            return string.IsNullOrEmpty(inputs) ? made : $"{made} → {inputs}";
        }

        /// <summary>True when the building takes input at all, so switching it off means something.</summary>
        internal static bool CanSwitchOff(EntityManager em, Entity entity) =>
            em.HasBuffer<BuildingInputSlot>(entity) && !em.HasComponent<EntropySinkTag>(entity);

        /// <summary>
        /// The header's facts line, beside the subtitle (owner 2026-12-10: the header has room, so the Crew tab's scroll
        /// starts at Hauling priority). Joined with a middle dot; hidden when there are none.
        /// </summary>
        private void ShowFacts()
        {
            if (_inspectorFacts == null) return;
            string text = FactsText(_facts);
            if (_inspectorFacts.text != text) _inspectorFacts.text = text;
            _inspectorFacts.EnableInClassList("hidden", text.Length == 0);
        }

        internal static string FactsText(IList<string> facts) => facts == null ? "" : string.Join("  ·  ", facts);

        private void UpdateHeader(Entity entity)
        {
            if (_inspectorSubtitle != null)
            {
                string sub = ProductsSubtitle(_em, entity, InChemistry());
                if (_inspectorSubtitle.text != sub) _inspectorSubtitle.text = sub;
                _inspectorSubtitle.EnableInClassList("hidden", string.IsNullOrEmpty(sub));
            }
            if (_onToggle != null)
            {
                bool can = CanSwitchOff(_em, entity);
                _onToggle.style.display = can ? DisplayStyle.Flex : DisplayStyle.None;
                if (_onToggle.label != Loc.Ui("On")) _onToggle.label = Loc.Ui("On");
                // Without a notification, so showing the state never writes it back.
                _onToggle.SetValueWithoutNotify(!_em.HasComponent<InputOff>(entity));
            }
        }

        /// <summary>Switches a building's input on or off (the inspector's On checkbox) and saves.</summary>
        internal static bool ApplyInputOn(EntityManager em, Entity entity, bool on)
        {
            if (entity == Entity.Null || !em.Exists(entity)) return false;
            bool isOff = em.HasComponent<InputOff>(entity);
            if (on == !isOff) return false;
            if (on) em.RemoveComponent<InputOff>(entity);
            else    em.AddComponent<InputOff>(entity);
            return true;
        }

        private void SetInputOn(Entity entity, bool on)
        {
            if (!_ecsReady || !ApplyInputOn(_em, entity, on)) return;
            SaveManager.Instance?.SaveLocal();
            RefreshInspectorContent();
        }

        private static string ItemName(int itemID)
        {
            var item = ItemDatabase.Instance?.Get(itemID);
            return item?.DisplayName ?? item?.symbol ?? Loc.Ui("Item {0}", itemID);
        }
    }
}
