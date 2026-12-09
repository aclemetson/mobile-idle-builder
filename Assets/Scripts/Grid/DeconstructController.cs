using System;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Manages deconstruct mode.
    ///
    /// Flow:
    ///   1. HUDController calls BeginDeconstructMode() from the Buildings panel.
    ///   2. While IsDeconstructing, tapping a conveyor segment removes it; tapping a building asks to
    ///      confirm (ConfirmPrompt), then destroys it. Mode stays active for repeated removals.
    ///      A removed building refunds part of the entropy spent on it (DemolishRefund); the grid's
    ///      only Maxwell's Demon cannot be removed.
    ///   3. CancelDeconstructMode() exits (cancel button or Escape).
    ///
    /// When a conveyor segment is removed its chain neighbors are re-linked:
    ///   - The predecessor becomes a tail (NextSegment = Null).
    ///   - The successor becomes a chain head (PrevSegment = Null, IsChainHead = true).
    /// </summary>
    public class DeconstructController : MonoBehaviour
    {
        [Header("Scene references")]
        [SerializeField] private GridRenderer       gridRenderer;
        [SerializeField] private BuildingVisualizer buildingVisualizer;
        [SerializeField] private ConveyorVisualizer conveyorVisualizer;
        [SerializeField] private ConveyorPlacer     conveyorPlacer;
        [SerializeField] private UIDocument         hudDocument;

        public bool IsDeconstructing { get; private set; }
        public event Action<bool> OnDeconstructingChanged;

        private EntityManager _em;
        private EntityQuery   _buildingQuery;
        private EntityQuery   _conveyorQuery;
        private EntityQuery   _sinkQuery;
        private EntityQuery   _progressQuery;
        private EntityQuery   _prestigeQuery;
        private bool          _ecsReady;
        private Vector2Int    _hoveredCell = new(-1, -1);
        private readonly TapGesture _tap = new();

        // ================================================================
        // Unity lifecycle
        // ================================================================

        void Awake()
        {
            if (gridRenderer       == null) gridRenderer       = FindAnyObjectByType<GridRenderer>();
            if (buildingVisualizer == null) buildingVisualizer = FindAnyObjectByType<BuildingVisualizer>();
            if (conveyorVisualizer == null) conveyorVisualizer = FindAnyObjectByType<ConveyorVisualizer>();
            if (conveyorPlacer     == null) conveyorPlacer     = FindAnyObjectByType<ConveyorPlacer>();
            if (hudDocument        == null) hudDocument        = FindAnyObjectByType<UIDocument>();
        }

        void Start()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null) return;

            _em = world.EntityManager;
            _buildingQuery = _em.CreateEntityQuery(
                ComponentType.ReadOnly<BuildingData>(),
                ComponentType.ReadOnly<GridPosition>()
            );
            _conveyorQuery = _em.CreateEntityQuery(
                ComponentType.ReadOnly<ConveyorSegmentData>(),
                ComponentType.ReadOnly<GridPosition>()
            );
            _sinkQuery     = _em.CreateEntityQuery(ComponentType.ReadOnly<DemonTag>(),
                                                   ComponentType.ReadOnly<BuildingData>());
            _progressQuery = _em.CreateEntityQuery(ComponentType.ReadWrite<PlayerProgressData>());
            _prestigeQuery = _em.CreateEntityQuery(ComponentType.ReadOnly<PrestigeData>());
            _ecsReady = true;
        }

        void OnDestroy()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            if (world != null && world.IsCreated && _ecsReady)
            {
                _buildingQuery.Dispose();
                _conveyorQuery.Dispose();
                _sinkQuery.Dispose();
                _progressQuery.Dispose();
                _prestigeQuery.Dispose();
            }
        }

        // ================================================================
        // Public API
        // ================================================================

        public void BeginDeconstructMode()
        {
            _tap.Cancel();
            IsDeconstructing = true;
            OnDeconstructingChanged?.Invoke(true);
        }

        public void CancelDeconstructMode()
        {
            ConfirmPrompt.Dismiss();
            gridRenderer?.ClearDeconstructHover();
            _hoveredCell = new(-1, -1);
            IsDeconstructing = false;
            OnDeconstructingChanged?.Invoke(false);
        }

        // ================================================================
        // Update loop
        // ================================================================

        void Update()
        {
            if (!IsDeconstructing) return;

            if (InputUtils.WasCancelPressed())
            {
                CancelDeconstructMode();
                return;
            }

            // Waiting on "Remove?": keep the target highlighted and ignore the grid.
            if (ConfirmPrompt.IsOpen) { _tap.Cancel(); return; }

            Vector2 screenPos = InputUtils.GetPointerPosition();
            bool    overUI    = IsPointerOverUI(screenPos);

            // Update hover highlight every frame based on pointer position
            UpdateHoverHighlight(overUI || gridRenderer == null
                ? new Vector2Int(-1, -1)
                : WorldToCell(screenPos));

            // Act on a deliberate tap (on release), never on a press: a pan, pinch or glide stop that began
            // over a belt used to remove it the moment the finger touched down.
            if (!InputUtils.PumpTap(_tap, IsPointerOverUI, out Vector2 tapPos)) return;

            if (gridRenderer == null || IsPointerOverUI(tapPos)) return;
            Vector2Int cell = WorldToCell(tapPos);
            if (!gridRenderer.IsInBounds(cell.x, cell.y)) return;
            if (GridOccupancy.Instance == null || !GridOccupancy.Instance.IsOccupied(cell.x, cell.y)) return;

            TryDeconstructAt(cell.x, cell.y);
        }

        private void UpdateHoverHighlight(Vector2Int cell)
        {
            if (cell == _hoveredCell) return;

            gridRenderer?.ClearDeconstructHover();
            _hoveredCell = cell;

            if (gridRenderer == null) return;
            if (!gridRenderer.IsInBounds(cell.x, cell.y)) return;
            if (GridOccupancy.Instance == null || !GridOccupancy.Instance.IsOccupied(cell.x, cell.y)) return;

            var (fx, fy, fw, fh) = FindBuildingFootprintAt(cell.x, cell.y);
            gridRenderer.SetDeconstructHover(fx, fy, fw, fh);
        }

        /// <summary>
        /// Returns the origin and size of the building whose footprint contains (x, y).
        /// Falls back to 1×1 for conveyors or if ECS isn't ready.
        /// </summary>
        private (int fx, int fy, int fw, int fh) FindBuildingFootprintAt(int x, int y)
        {
            if (!_ecsReady) return (x, y, 1, 1);

            var entities = _buildingQuery.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < entities.Length; i++)
            {
                var e   = entities[i];
                var pos = _em.GetComponentData<GridPosition>(e);
                int fx = pos.Cell.x, fy = pos.Cell.y;
                int fw = 1, fh = 1;

                if (_em.HasComponent<BuildingFootprint>(e))
                {
                    var fp = _em.GetComponentData<BuildingFootprint>(e);
                    fw = fp.Width;
                    fh = fp.Height;
                }

                if (x >= fx && x < fx + fw && y >= fy && y < fy + fh)
                {
                    entities.Dispose();
                    return (fx, fy, fw, fh);
                }
            }
            entities.Dispose();

            return (x, y, 1, 1); // conveyor or unknown — 1×1
        }

        private static bool IsPointerOverUI(Vector2 screenPos) => UIInputBlocker.IsPointerOverUI(screenPos);

        // ================================================================
        // Private helpers
        // ================================================================

        private void TryDeconstructAt(int x, int y)
        {
            if (!_ecsReady) return;

            // ---- Buildings ----
            var bldgEntities = _buildingQuery.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < bldgEntities.Length; i++)
            {
                var e = bldgEntities[i];
                var (fx, fy, fw, fh) = Footprint(e);
                if (x < fx || x >= fx + fw || y < fy || y >= fy + fh) continue;
                bldgEntities.Dispose();
                ConfirmBuildingRemoval(e);
                return;
            }
            bldgEntities.Dispose();

            // ---- Conveyor segments (shared removal logic) ----
            // Belts are free to replace, so they go without a confirmation (only buildings ask).
            if (IsConveyorAt(x, y)) RemoveConveyorAt(x, y);
        }

        /// <summary>
        /// Asks "Remove {name}?" for one building (with its refund) and removes it on confirm, the same as a
        /// tap in deconstruct mode. Used by building edit mode's Remove button. <paramref name="onRemoved"/>
        /// runs after the building is gone; nothing runs if the player cancels or the building is protected.
        /// </summary>
        public void ConfirmRemove(Entity e, Action onRemoved)
        {
            if (!_ecsReady || !_em.Exists(e) || !_em.HasComponent<BuildingData>(e)) return;
            ConfirmBuildingRemoval(e, onRemoved);
        }

        private void ConfirmBuildingRemoval(Entity e, Action onRemoved = null)
        {
            var bd = _em.GetComponentData<BuildingData>(e);
            var so = FindBuildingSO(bd.BuildingType);
            string name = so != null && !string.IsNullOrEmpty(so.DisplayName) ? so.DisplayName : Loc.Ui("this building");

            // A base building (the truck dock, C5a) is never demolished.
            var removeCell = _em.HasComponent<GridPosition>(e) ? _em.GetComponentData<GridPosition>(e).Cell : new Unity.Mathematics.int2(-1, -1);
            if (!BaseBuildingRules.CanRemoveAt(so, removeCell.x, removeCell.y, BaseBuildingRules.ActiveSiteBase()))
            {
                InventoryPopupController.NotifyWarning(BaseBuildingRules.RefusalText(so));
                ClearHover();
                return;
            }

            // Crew quarters hold the beds: it can't go while the crew would be left without a bed (C2c).
            if (so != null && so.id == CrewService.QuartersId && CrewService.Instance != null && !CrewService.Instance.IsUnderConstruction(e) && !CrewService.Instance.CanRemoveQuarters())   // a site has given no beds yet
            {
                InventoryPopupController.NotifyWarning(
                    Loc.Ui("{0} can't be removed: the crew would be left without beds. Fire workers first.", name));
                ClearHover();
                return;
            }

            if (DemolishRefund.IsProtected(_em.HasComponent<DemonTag>(e), _sinkQuery.CalculateEntityCount()))
            {
                InventoryPopupController.NotifyWarning(
                    Loc.Ui("{0} can't be removed: it's your only way to turn items into entropy.", name));
                ClearHover();
                return;
            }

            float frac   = DemolishRefund.Fraction(
                PersistentUpgradeService.Instance?.GetEffect(UpgradeEffectType.DemolishRefund) ?? 0f);

            // Physics lattice L3: a stack loses its top layer first, refunded like one building.
            var (height, stackLevel) = StackRules.Read(_em, e);
            if (height > 1)
            {
                long layer       = EntropyWallet.ReducedCost(so.entropyCost, CostReduction());
                long layerRefund = DemolishRefund.Amount(layer, frac);
                ConfirmPrompt.Show(Loc.Ui("Remove a layer of {0}?", name),
                    Loc.Ui("The stack drops to {0} layers. You get back {1:N0} entropy.", height - 1, layerRefund),
                    Loc.Ui("Remove"),
                    () => { if (RemoveStackLayer(e, so, layer, layerRefund, DemolishRefund.PlacementDiscount(so, CostReduction())))
                                onRemoved?.Invoke(); },
                    ClearHover);
                return;
            }

            // Crew world: the building was bought with money, and demolishing refunds money (C2b).
            bool crew = MoneyWallet.IsLive(_em);
            long  spent  = crew
                ? DemolishRefund.MoneySpent(so, bd.UpgradeLevel, bd.StorageUpgradeLevel, bd.InputUpgradeLevel, CostReduction())
                : DemolishRefund.EntropySpent(so, bd.UpgradeLevel, bd.StorageUpgradeLevel,
                                              bd.InputUpgradeLevel, CostReduction())
                  + StackRules.StackSpent(so, 1, stackLevel, CostReduction());
            long  refund = DemolishRefund.Amount(spent, frac);

            string message = refund > 0
                ? (crew ? Loc.Ui("You get back {0} ({1}% of the {2} spent on it).", MoneyFormat.Format(refund), Mathf.RoundToInt(frac * 100f), MoneyFormat.Format(spent))
                        : Loc.Ui("You get back {0:N0} entropy ({1}% of the {2:N0} spent on it).", refund, Mathf.RoundToInt(frac * 100f), spent))
                : Loc.Ui("Nothing was spent on it, so there is nothing to refund.");
            long  discount = crew ? 0L : DemolishRefund.PlacementDiscount(so, CostReduction());
            ConfirmPrompt.Show(Loc.Ui("Remove {0}?", name), message, Loc.Ui("Remove"),
                () => { if (RemoveBuilding(e, spent, refund, discount, crew)) onRemoved?.Invoke(); }, ClearHover);
        }

        /// <summary>
        /// Takes the top layer off a stack. A stacked recipe that needs more layers than are left falls back to the
        /// tallest stack of the same base recipe that fits (<see cref="StackRules.AfterHeight"/>); inputs it does not use
        /// are sold and outputs it does not make go to the inventory, as on a recipe change.
        /// </summary>
        private bool RemoveStackLayer(Entity e, BuildingSO so, long spent, long refund, long discount)
        {
            if (!_ecsReady || !_em.Exists(e) || !_em.HasComponent<BuildingStack>(e)) return false;
            var st = _em.GetComponentData<BuildingStack>(e);
            if (st.Height <= 1) return false;
            st.Height--;
            _em.SetComponentData(e, st);

            if (_em.HasComponent<RecipeProcessData>(e) && so?.supportedRecipes != null)
            {
                int id = _em.GetComponentData<RecipeProcessData>(e).RecipeID;
                var current = Array.Find(so.supportedRecipes, r => r != null && r.recipeId == id);
                var next    = current != null ? StackRules.AfterHeight(so, current, st.Height) : null;
                if (current != null && next != current)
                {
                    if (next != null) StackRules.ApplyRecipe(_em, e, so, next);
                    SellUnusedAndMoveOutputs(e);
                }
            }

            ApplyRefund(spent, refund, discount);
            if (refund > 0) InventoryPopupController.NotifyEntropy(refund);
            Sfx.Play(SfxId.Remove);
            ClearHover();
            SaveManager.Instance?.SaveLocal();
            return true;
        }

        private void SellUnusedAndMoveOutputs(Entity e)
        {
            if (_em.HasBuffer<BuildingInputSlot>(e) && _em.HasBuffer<RecipeInputSlot>(e) && !_progressQuery.IsEmpty)
            {
                long earned = SurplusSale.SellUnusedInputs(_em.GetBuffer<BuildingInputSlot>(e), _em.GetBuffer<RecipeInputSlot>(e),
                                                           SurplusSale.DemonPrice, SurplusSale.CurrentFraction());
                if (earned > 0)
                {
                    var p = _progressQuery.GetSingleton<PlayerProgressData>();
                    p.BaseCurrency += earned;
                    _progressQuery.SetSingleton(p);
                    InventoryPopupController.NotifyEntropy(earned);
                }
            }
            if (!_em.HasBuffer<BuildingOutputSlot>(e) || !_em.HasBuffer<RecipeOutputSlot>(e)) return;
            using var invQuery = _em.CreateEntityQuery(ComponentType.ReadOnly<PlayerInventoryTag>(),
                                                    ComponentType.ReadWrite<InventorySlot>());
            if (invQuery.IsEmpty) return;
            var inv = _em.GetBuffer<InventorySlot>(invQuery.GetSingletonEntity());
            RecipeSwitch.MoveUnproducedOutputsToInventory(_em.GetBuffer<BuildingOutputSlot>(e),
                                                          _em.GetBuffer<RecipeOutputSlot>(e), ref inv);
        }

        private bool RemoveBuilding(Entity e, long spent, long refund, long discount, bool crewMoney = false)
        {
            if (!_ecsReady || !_em.Exists(e)) return false; // gone while the prompt was open
            var (fx, fy, fw, fh) = Footprint(e);

            CrewService.Instance?.OnBuildingRemoved(fx, fy);   // its crew workers lose their post (C2c)
            _em.DestroyEntity(e);
            GridOccupancy.Instance.ReleaseRect(fx, fy, fw, fh);
            Crew.CrewNavHost.SetFootprint(fx, fy, fw, fh, false);   // workers may walk there now (C4a)
            buildingVisualizer?.RemoveBuilding(fx, fy);
            // A belt tail that fed this building now feeds something else or nothing: redraw it (#223).
            conveyorVisualizer?.RefreshAll();
            if (crewMoney)
            {
                using var money = MoneyWallet.CreateQuery(_em);
                MoneyWallet.Refund(money, refund, spent);   // money back, whole price off Spent, Lifetime untouched
            }
            else
            {
                ApplyRefund(spent, refund, discount);
                if (refund > 0) InventoryPopupController.NotifyEntropy(refund);
            }
            Sfx.Play(SfxId.Remove);
            ClearHover();
            SaveManager.Instance?.SaveLocal();
            GameLogger.Develop($"[Deconstruct] Removed building at ({fx},{fy}), refund {refund} of {spent}.");
            return true;
        }

        /// <summary>
        /// Gives back the refund and takes the building's whole cost out of TotalEntropySpent (and its
        /// placement discount out of TotalEntropyDiscounted), so net worth drops by exactly the
        /// unrefunded part plus the discount: placing and removing can never raise it.
        /// </summary>
        private void ApplyRefund(long spent, long refund, long discount)
        {
            if (_progressQuery.IsEmpty) return;
            var entity   = _progressQuery.GetSingletonEntity();
            var progress = _em.GetComponentData<PlayerProgressData>(entity);
            progress.BaseCurrency      += refund;
            progress.TotalEntropySpent  = System.Math.Max(0L, progress.TotalEntropySpent - spent);
            progress.TotalEntropyDiscounted = System.Math.Max(0L, progress.TotalEntropyDiscounted - discount);
            _em.SetComponentData(entity, progress);
        }

        private void RemoveConveyorAt(int x, int y)
        {
            if (conveyorPlacer != null && conveyorPlacer.RemoveSegmentAt(x, y))
            {
                Sfx.Play(SfxId.Remove, volumeScale: 0.6f);
                SaveManager.Instance?.SaveLocal();
                GameLogger.Develop($"[Deconstruct] Removed conveyor segment at ({x},{y}).");
            }
            ClearHover();
        }

        private bool IsConveyorAt(int x, int y)
        {
            using var cells = _conveyorQuery.ToComponentDataArray<GridPosition>(Allocator.Temp);
            foreach (var p in cells)
                if (p.Cell.x == x && p.Cell.y == y) return true;
            return false;
        }

        private (int fx, int fy, int fw, int fh) Footprint(Entity e)
        {
            var pos = _em.GetComponentData<GridPosition>(e);
            int fw = 1, fh = 1;
            if (_em.HasComponent<BuildingFootprint>(e))
            {
                var fp = _em.GetComponentData<BuildingFootprint>(e);
                fw = fp.Width;
                fh = fp.Height;
            }
            return (pos.Cell.x, pos.Cell.y, fw, fh);
        }

        private float CostReduction() =>
            _prestigeQuery.IsEmpty ? 0f
                : _em.GetComponentData<PrestigeData>(_prestigeQuery.GetSingletonEntity()).CostReduction;

        private void ClearHover()
        {
            gridRenderer?.ClearDeconstructHover();
            _hoveredCell = new(-1, -1);
        }

        private static BuildingSO FindBuildingSO(int buildingId)
        {
            var db = Resources.Load<BuildingDatabaseSO>("BuildingDatabase");
            if (db == null || db.allBuildings == null) return null;
            foreach (var b in db.allBuildings)
                if (b != null && b.buildingId == buildingId) return b;
            return null;
        }

        private Vector2Int WorldToCell(Vector2 screenPos)
        {
            var ray = Camera.main.ScreenPointToRay(new Vector3(screenPos.x, screenPos.y, 0));
            if (Mathf.Abs(ray.direction.y) < 0.0001f) return new(-1, -1);

            float t     = -ray.origin.y / ray.direction.y;
            var   world = ray.origin + ray.direction * t;

            return GridRenderer.WorldToCell(world, gridRenderer.CellSize);
        }
    }
}
