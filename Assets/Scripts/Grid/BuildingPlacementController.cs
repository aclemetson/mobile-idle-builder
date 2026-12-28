using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Manages building placement mode.
    ///
    /// Flow:
    ///   1. HUDController calls BeginPlacement(entry) when player taps a building card.
    ///   2. While IsPlacing, a ghost tile follows the pointer.
    ///      Cyan = valid cell.  Red = occupied, out of bounds, or wrong field type.
    ///   3. Player taps a valid cell → building is placed (with optional output-selector for fields).
    ///      Build mode stays on with the same building and orientation, so several can go down in a row
    ///      (<see cref="KeepsBuilding"/>): it ends when the next one can't be afforded, and during the tutorial.
    ///   4. CancelPlacement() exits at any point (cancel button or Escape).
    ///
    /// Port-layout buildings (those with BuildingSO.ports defined):
    ///   R  /  Rotate button  →  rotate 90° CW
    ///   F  /  Flip button    →  mirror chirality (horizontal flip)
    ///
    /// Legacy field-collector buildings (no ports, MustBeOnField):
    ///   R  /  Rotate button  →  cycle output direction (original behaviour)
    ///
    /// Belts and channels don't block a building (#648): the tiles under its footprint turn red in the preview
    /// and are removed when it is placed or moved there. Other buildings, fields and tiles under an overpass
    /// still block.
    ///
    /// Edit mode (<see cref="BeginEdit"/>, from a press-and-hold on a placed building): the same flow
    /// moves, turns or flips that building in place, keeping its entity and everything in it. The bar's
    /// Remove button deletes it after a confirmation.
    /// </summary>
    public class BuildingPlacementController : MonoBehaviour
    {
        [Serializable]
        public struct BuildingEntry
        {
            public BuildingSO building;
            public RecipeSO   defaultRecipe;
        }

        private BuildingEntry[] _availableBuildings;

        /// <summary>
        /// Every placeable building, built from the generated <see cref="BuildingDatabaseSO"/>
        /// (Resources/BuildingDatabase) rather than hand-wired in the scene — a building added to
        /// game_data.json appears here automatically once imported. <c>defaultRecipe</c> is left null;
        /// buildings are placed recipe-less and the player picks the recipe in the inspector (the same
        /// behaviour the scene list had, where every entry's defaultRecipe was null). Cached after first
        /// access. Also serves as the buildingId -> BuildingSO registry for save/load and the dev console.
        /// </summary>
        public BuildingEntry[] availableBuildings
        {
            get
            {
                if (_availableBuildings != null) return _availableBuildings;

                var db = Resources.Load<BuildingDatabaseSO>("BuildingDatabase");
                if (db?.allBuildings == null)
                {
                    GameLogger.Warning("[BuildingPlacementController] BuildingDatabase missing — run MobileIdleBuilder > Import Game Data.");
                    return _availableBuildings = Array.Empty<BuildingEntry>();
                }

                var list = new List<BuildingEntry>(db.allBuildings.Length);
                foreach (var b in db.allBuildings)
                    if (b != null)
                        list.Add(new BuildingEntry { building = b, defaultRecipe = null });

                return _availableBuildings = list.ToArray();
            }
        }

        [Header("Scene references")]
        [SerializeField] private GridRenderer        gridRenderer;
        [SerializeField] private BuildingPlacer      buildingPlacer;
        [SerializeField] private BuildingVisualizer  buildingVisualizer;
        [SerializeField] private CameraController    cameraController;

        public bool IsPlacing
        {
            get => _isPlacing;
            private set { _isPlacing = value; SfxAmbience.PlacingBuildings = value; }   // build-mode hum
        }
        private bool _isPlacing;

        // ---- Port-layout state ----
        private int  _rotation; // 0-3, applied CW
        private bool _flipped;

        /// <summary>Current CW rotation step (0-3) of the pending building. Exposed for tests.</summary>
        public int CurrentRotation => _rotation;

        /// <summary>Advances a 0-3 CW rotation step by one, wrapping 3 → 0.</summary>
        public static int NextRotation(int rotation) => (rotation + 1) % 4;

        /// <summary>True if the pending building defines its own port layout.</summary>
        public bool HasPortLayout =>
            IsPlacing && _pending.building?.ports != null && _pending.building.ports.Length > 0;

        /// <summary>True when the rotate button / R key should be shown (port layout, legacy field collector, a field pair,
        /// or a port-less building with a non-square footprint such as the 1x2 Power Relay, #909).</summary>
        public bool CanRotate =>
            IsPlacing && (HasPortLayout || IsPlacingFieldGroup || TurnsItsOutput(_pending.building) || TurnsItsFootprint);

        /// <summary>A port-less, non-square building (not a field harvester): a turn only swaps its footprint, so it has
        /// two orientations, like a field pair. Flip stays off (nothing to mirror).</summary>
        private bool TurnsItsFootprint =>
            IsPlacing && _pendingField == null && !HasPortLayout && _pending.building != null
            && !TurnsItsOutput(_pending.building) && IsNonSquare(_pending.building.footprint);

        private static bool IsNonSquare(Vector2Int fp) => Mathf.Max(1, fp.x) != Mathf.Max(1, fp.y);

        /// <summary>A harvester without ports sends its items one way; in a living world (Biology) it has no direction.</summary>
        private static bool TurnsItsOutput(BuildingSO b) =>
            b != null && b.placementRule == PlacementRule.MustBeOnField && !WorldRules.LivingWorld(SaveManager.Instance?.Current);

        // ---- Field purchase state (Field Synthesis) ----
        private FieldSO        _pendingField;
        private FieldGenerator _fieldGenerator;
        private ConveyorVisualizer _conveyorVisualizer;
        private ConveyorPlacer     _conveyorPlacer;

        /// <summary>The field being bought and placed, or null while placing a building.</summary>
        public FieldSO PendingField => IsPlacing ? _pendingField : null;

        /// <summary>True while placing a multi-tile field (a quark pair, bought or moved), which can turn 90°.</summary>
        private bool IsPlacingFieldGroup => _pendingField != null && FieldGroupSize > 1;

        // ---- Field move (#542): the cells of the placed field (or quark pair) being moved, anchor first ----
        private List<Vector2Int> _moveFieldCells;

        /// <summary>True while a placed field (or quark pair) is being moved rather than bought.</summary>
        public bool IsMovingField => IsPlacing && _moveFieldCells != null;

        /// <summary>Tiles in the pending field footprint: the moved group's size, else the purchase group size.</summary>
        private int FieldGroupSize => _moveFieldCells?.Count ?? Mathf.Max(1, _pendingField?.purchaseGroupSize ?? 1);

        /// <summary>True when the flip button / F key should be shown.</summary>
        public bool CanFlip => HasPortLayout;

        // ---- Legacy field-collector state (no ports defined) ----
        /// <summary>True while placing a legacy field collector that has no port layout.</summary>
        public bool RequiresOutputDirection =>
            IsPlacing && !HasPortLayout && TurnsItsOutput(_pending.building);

        // ================================================================
        // Public rotation / flip API  (called by HUD buttons and R / F keys)
        // ================================================================

        public void Rotate()
        {
            Sfx.Play(SfxId.Rotate);
            if (IsPlacing && (IsPlacingFieldGroup || TurnsItsFootprint))
            {
                // A pair (or a port-less 1x2 building) only has two distinct orientations: side by side, or one above the other.
                _rotation = (_rotation + 1) % 2;
                RefreshCandidateGhost();
            }
            else if (HasPortLayout)
            {
                _rotation = NextRotation(_rotation);
                RefreshCandidateGhost();
            }
            else
            {
                RotateOutputDirection();
            }
        }

        /// <summary>Re-draw the ghost after a rotate/flip — at the locked candidate, or force a hover refresh.</summary>
        private void RefreshCandidateGhost()
        {
            if (_hasCandidate) { UpdateGhostAt(_candidateCell); RecomputeCandidateWorld(); }
            else               { _lastGhostCell = new(-1, -1); }
        }

        /// <summary>Kept for backward compatibility — the rotate button wired before port system existed.</summary>
        public void RotateOutputDirection()
        {
            if (!RequiresOutputDirection) return;
            _outputDirection = (OutputDirection)(((int)_outputDirection + 1) % 4);
            _ghostArrow?.SetEdge(_outputDirection);
        }

        public void Flip()
        {
            if (!HasPortLayout) return;
            Sfx.Play(SfxId.Rotate);
            _flipped = !_flipped;
            // A Storage on a stream keeps facing the flow: flipping only moves its loop output to the other side.
            if (_hasCandidate) SnapStorageToLine(_candidateCell);
            RefreshCandidateGhost();
        }

        /// <summary>
        /// Chem cycles: a Storage is placed on a stream (or belt) tile, taking that tile's place. True when the pending
        /// building is a Storage and (x, y) holds a plain segment (no split, no overpass); <paramref name="entryDir"/> is
        /// the direction items travel through it.
        /// </summary>
        private bool StorageOnLine(int x, int y, out int entryDir)
        {
            entryDir = -1;
            if (_pending.building == null || !_pending.building.isStorage || IsEditing) return false;
            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated) return false;
            var em = world.EntityManager;
            using var query = em.CreateEntityQuery(typeof(ConveyorSegmentData));
            var segs = query.ToEntityArray(Allocator.Temp);
            try
            {
                foreach (var e in segs)
                {
                    var s = em.GetComponentData<ConveyorSegmentData>(e);
                    if (s.Cell.x != x || s.Cell.y != y) continue;
                    if (em.HasComponent<BeltSplit>(e) || em.HasComponent<BeltBridge>(e)) return false;
                    entryDir = s.EntryDir;
                    return true;
                }
            }
            finally { segs.Dispose(); }
            return false;
        }

        /// <summary>Turns a Storage on a stream tile so its input takes the flow (Overflow straight on).</summary>
        private void SnapStorageToLine(Vector2Int cell)
        {
            if (!StorageOnLine(cell.x, cell.y, out int dir)) return;
            foreach (var input in _pending.building.ports)
            {
                if (input.portType != PortType.Input) continue;
                for (int r = 0; r < 4; r++)
                    if ((int)PortUtils.TransformPort(input, GetBaseFootprint(), _flipped, r).facing == dir) { _rotation = r; return; }
                return;
            }
        }

        // ================================================================
        // Private state
        // ================================================================

        private BuildingEntry   _pending;
        private Vector2Int      _lastGhostCell  = new(-1, -1);
        private Vector2Int      _selectionCell;
        private bool            _awaitingSelection;

        // ---- Candidate / confirm state ----
        private bool       _hasCandidate;
        private Vector2Int _candidateCell;
        private readonly TapGesture _tap = new();

        private bool IsPressOverPlacementUI(Vector2 p) =>
            (IsPointerOverPlacementUI?.Invoke(p) ?? false) || UIInputBlocker.IsPointerOverUI(p);

        /// <summary>True once the player has tapped a cell and is being asked to confirm placement.</summary>
        public bool HasCandidate => _hasCandidate;

        /// <summary>World-space centre of the candidate footprint (for anchoring the confirm popup).</summary>
        public Vector3 CandidateWorldPosition { get; private set; }

        /// <summary>
        /// Where the ✓/✕ popup floats from: over the top of the ghost model, so the popup never hides the building
        /// the player is about to place; the footprint centre when there is no model (fields).
        /// </summary>
        public Vector3 CandidatePopupAnchor
        {
            get
            {
                var p = CandidateWorldPosition;
                if (_ghostModel == null) return p;
                bool any = false;
                float top = 0f;
                foreach (var r in _ghostModel.GetComponentsInChildren<Renderer>())
                {
                    if (!r.enabled) continue;
                    top = any ? Mathf.Max(top, r.bounds.max.y) : r.bounds.max.y;
                    any = true;
                }
                return any ? new Vector3(p.x, Mathf.Max(p.y, top), p.z) : p;
            }
        }

        /// <summary>True when the current candidate cell is a legal placement.</summary>
        public bool CandidateValid => _hasCandidate && IsCellValidForPending(_candidateCell.x, _candidateCell.y);

        /// <summary>Raised when a candidate cell is set (true) or cleared (false). Drives the confirm popup.</summary>
        public event Action<bool> OnCandidateChanged;

        /// <summary>
        /// Assigned by the HUD: returns true if a screen-space point is over the confirm popup, so a tap
        /// on the popup is not also treated as a map tap. Null-safe (treated as "not over UI").
        /// </summary>
        public System.Func<Vector2, bool> IsPointerOverPlacementUI;

        // Legacy single-output arrow (field collectors)
        private OutputDirection _outputDirection;
        private GameObject      _ghostArrowGO;
        private PortGroundArrow _ghostArrow;

        // Port-layout ghost arrows
        private readonly List<GameObject> _ghostPortArrows = new();

        // The building's own model, see-through, standing on the ghost until ✓ (owner 2026-12-28)
        private GameObject _ghostModel;
        private string     _ghostModelKey;
        private Vector2Int _ghostModelCell;

        // Circular influence-radius preview for power buildings (built in code, no scene wiring).
        private PlacementRadiusIndicator _radiusIndicator;
        private static readonly Color RadiusRingColor = new Color(0.35f, 1f, 0.75f, 0.9f); // matches BuildingVisualizer's in-range tint

        // Dashed lines to the power buildings the pending power source would link to (built in code).
        private PowerConnectionRenderer _connectionRenderer;
        // Placed power nodes, gathered once per placement session for the powered-consumer preview (#302).
        private List<PowerConnectionGraph.PowerNode> _placementPowerNodes;
        private static readonly Color ConnectionLineColor = new Color(1f, 0.9f, 0.3f, 0.95f); // warm amber, reads as "wired"

        // ---- Edit mode: moving a building that is already placed ----
        // The building keeps its entity; while it is edited its visual is hidden and the placement ghost
        // stands in for it. Its own footprint does not block the ghost.
        private Entity     _editEntity = Entity.Null;
        private Vector2Int _editOrigin;
        private Vector2Int _editOriginFootprint;
        private int        _editOriginRotation;
        private bool       _editOriginFlipped;
        private int        _editOriginOutputDir = -1;
        private int        _editRecipeId        = -1;
        private DeconstructController _deconstructController;

        /// <summary>True while a placed building is being moved (edit mode is a kind of placement).</summary>
        public bool IsEditing => IsPlacing && _editEntity != Entity.Null;

        // The field cells under an edited harvester that move with it, sorted like FootprintCells; null when it moves alone.
        private List<Vector2Int> _carryFields;

        /// <summary>True while an edited harvester takes the field (or quark pair) under it along.</summary>
        public bool IsCarryingFields => IsEditing && _carryFields != null;

        /// <summary>Raised when placement mode begins (true) or ends (false).</summary>
        public event Action<bool> OnPlacingChanged;

        /// <summary>Raised after a building is successfully placed. Carries the placed entry.</summary>
        public event Action<BuildingEntry> OnBuildingPlaced;

        /// <summary>
        /// Raised when the player taps a field that has multiple possible outputs.
        /// Call SelectOutput() with the chosen recipe to resume placement.
        /// </summary>
        public event Action<List<RecipeSO>> OnOutputSelectionRequired;

        // ================================================================
        // Lifecycle
        // ================================================================

        void Awake()
        {
            if (cameraController == null)
                cameraController = FindAnyObjectByType<CameraController>();
        }

        // ================================================================
        // Public API
        // ================================================================

        public void BeginPlacement(BuildingEntry entry)
        {
            // C11d: one megastructure site per world (a site still being built counts).
            if (entry.building != null && CrewService.Instance != null
                && CrewMegasite.BlocksSecond(entry.building.onePerWorld, CrewService.Instance.PlacedCount(entry.building.id)))
            {
                InventoryPopupController.NotifyWarning(Loc.Ui("{0}: only one fits in this world.", entry.building.DisplayName));
                return;
            }
            if (IsEditing) CancelPlacement();
            BeginPlacementCore(entry, null);
        }

        /// <summary>
        /// Starts placing a field bought with Field Synthesis. Same ghost, confirm popup and rotate
        /// button as a building; confirming charges the price via <see cref="FieldPurchaseService"/>.
        /// </summary>
        public void BeginFieldPlacement(FieldSO field)
        {
            if (field == null) return;
            if (IsEditing) CancelPlacement();
            BeginPlacementCore(default, field);
        }

        /// <summary>
        /// Puts a placed building back into placement mode so it can be moved, turned or flipped without
        /// being destroyed (press and hold on it, see <see cref="LongPress"/>). The ghost starts on the
        /// building's own cell with its current orientation; ✓ moves it there, Cancel leaves it where it
        /// was, and the bar's Remove button deletes it after a confirmation. Moving is free.
        /// </summary>
        /// <param name="withFields">Take the field tiles under a harvester (or extractor) along; see
        /// <see cref="CanCarryFields"/>. The building and its fields then move as one.</param>
        public bool BeginEdit(Entity entity, bool withFields = false)
        {
            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated) return false;
            var em = world.EntityManager;
            if (!em.Exists(entity) || !em.HasComponent<BuildingData>(entity) || !em.HasComponent<GridPosition>(entity))
                return false;

            var building = FindBuilding(em.GetComponentData<BuildingData>(entity).BuildingType);
            if (building == null) return false;

            // A base building (the truck dock, C5a) stays at its fixed cell.
            var editCell = em.GetComponentData<GridPosition>(entity).Cell;
            if (!BaseBuildingRules.CanMoveAt(building, editCell.x, editCell.y, BaseBuildingRules.ActiveSiteBase()))
            {
                InventoryPopupController.NotifyWarning(BaseBuildingRules.RefusalText(building));
                return false;
            }

            if (IsPlacing) CancelPlacement();

            var cell = em.GetComponentData<GridPosition>(entity).Cell;
            int fw = 1, fh = 1;
            if (em.HasComponent<BuildingFootprint>(entity))
            {
                var fp = em.GetComponentData<BuildingFootprint>(entity);
                fw = fp.Width;
                fh = fp.Height;
            }

            int  rotation = 0;
            bool flipped  = false;
            if (em.HasComponent<BuildingTransformData>(entity))
            {
                var t = em.GetComponentData<BuildingTransformData>(entity);
                rotation = t.Rotation;
                flipped  = t.Flipped;
            }

            // Set before BeginPlacementCore so the HUD sees IsEditing when OnPlacingChanged fires.
            _editEntity          = entity;
            _editOrigin          = new Vector2Int(cell.x, cell.y);
            _editOriginFootprint = new Vector2Int(fw, fh);
            _editOriginRotation  = rotation;
            _editOriginFlipped   = flipped;
            _editOriginOutputDir = em.HasComponent<OutputDirectionData>(entity)
                ? em.GetComponentData<OutputDirectionData>(entity).Direction : -1;
            _editRecipeId        = em.HasComponent<RecipeProcessData>(entity)
                ? em.GetComponentData<RecipeProcessData>(entity).RecipeID : -1;
            _carryFields         = withFields ? FieldCellsUnder(building, _editOrigin, _editOriginFootprint) : null;

            BeginPlacementCore(new BuildingEntry { building = building }, null);

            _rotation = rotation;
            _flipped  = flipped;
            if (_editOriginOutputDir >= 0)
            {
                _outputDirection = (OutputDirection)_editOriginOutputDir;
                _ghostArrow?.SetEdge(_outputDirection);
            }

            buildingVisualizer?.SetBuildingHidden(_editOrigin.x, _editOrigin.y, true);
            SetCandidate(_editOrigin);
            return true;
        }

        /// <summary>
        /// Puts a placed field back into placement mode so it can be moved (press and hold on a bare field
        /// tile, #542). A quark pair moves as one unit and can turn. Moving is free, like a building's. A
        /// field with a Harvester on it stays put (the Harvester would be left on bare ground), and fields
        /// don't move during the tutorial, whose steps point at them. Returns false, with a banner saying
        /// why, when the field can't move.
        /// </summary>
        public bool BeginFieldMove(Vector2Int cell)
        {
            var field = FieldGenerator.GetFieldAt(cell.x, cell.y);
            if (field == null) return false;

            // A base ore vein (C2d) stays at its fixed cell.
            if (!BaseFieldRules.CanMove(FieldGenerator.IsBaseField(cell)))
            {
                InventoryPopupController.NotifyWarning(BaseFieldRules.RefusalText());
                return false;
            }

            if (SaveManager.Instance?.Current?.tutorial?.isActive ?? false)
            {
                InventoryPopupController.NotifyWarning(FieldMoveTutorialMessage);
                return false;
            }

            var group = FieldGenerator.FieldGroupAt(cell, IsGridOccupied);
            if (group.Count == 0) return false;
            if (group.Exists(IsGridOccupied))
            {
                InventoryPopupController.NotifyWarning(FieldMoveOccupiedMessage);
                return false;
            }

            if (IsPlacing) CancelPlacement();

            BeginPlacementCore(default, field, group);

            // A pair standing one above the other starts upright.
            _rotation = group.Count > 1 && group[1].x == group[0].x ? 1 : 0;
            SetCandidate(group[0]);
            return true;
        }

        /// <summary>
        /// True when holding <paramref name="entity"/> should ask whether its field goes too: a harvester (or
        /// extractor) standing on fields, outside the tutorial. <paramref name="name"/> is the building's name.
        /// </summary>
        public bool CanCarryFields(Entity entity, out string name)
        {
            name = null;
            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated || (SaveManager.Instance?.Current?.tutorial?.isActive ?? false)) return false;
            var em = world.EntityManager;
            if (!em.Exists(entity) || !em.HasComponent<BuildingData>(entity) || !em.HasComponent<GridPosition>(entity)) return false;
            var building = FindBuilding(em.GetComponentData<BuildingData>(entity).BuildingType);
            if (building == null) return false;
            var cell = em.GetComponentData<GridPosition>(entity).Cell;
            var fp   = em.HasComponent<BuildingFootprint>(entity) ? em.GetComponentData<BuildingFootprint>(entity) : default;
            var size = new Vector2Int(Mathf.Max(1, fp.Width), Mathf.Max(1, fp.Height));
            if (FieldCellsUnder(building, new Vector2Int(cell.x, cell.y), size) == null) return false;
            name = building.DisplayName;
            return true;
        }

        /// <summary>
        /// The field cells under a harvester's footprint (x, then y, as <see cref="FootprintCells"/> lists them), or
        /// null unless it is a harvester standing on a field in every tile.
        /// </summary>
        private static List<Vector2Int> FieldCellsUnder(BuildingSO b, Vector2Int origin, Vector2Int size)
        {
            if (b == null || b.placementRule != PlacementRule.MustBeOnField) return null;
            var cells = FootprintCellsOf(origin, size);
            // A base ore vein can't be carried along, so a harvester on one moves on its own.
            return cells.TrueForAll(c => FieldGenerator.GetFieldAt(c.x, c.y) != null && !FieldGenerator.IsBaseField(c)) ? cells : null;
        }

        /// <summary>Every cell of a <paramref name="size"/> footprint anchored at <paramref name="origin"/>, x then y.</summary>
        internal static List<Vector2Int> FootprintCellsOf(Vector2Int origin, Vector2Int size)
        {
            var cells = new List<Vector2Int>(size.x * size.y);
            for (int dx = 0; dx < size.x; dx++)
                for (int dy = 0; dy < size.y; dy++)
                    cells.Add(new Vector2Int(origin.x + dx, origin.y + dy));
            return cells;
        }

        internal static string MoveChoiceTitle(string name) => Loc.Ui("Move {0}", name);
        internal static string MoveChoiceMessage(string name) =>
            Loc.Ui("Move the {0} on its own, or take its field along?", name);
        internal static string MoveBuildingOnly(string name) => Loc.Ui("{0} only", name);
        internal static string MoveBuildingAndField(string name) => Loc.Ui("{0} and field", name);

        internal static string FieldMoveTutorialMessage => Loc.Ui("Fields can't move during the tutorial.");
        internal static string FieldMoveOccupiedMessage => Loc.Ui("Move the Harvester off this field first.");

        private static bool IsGridOccupied(Vector2Int c) =>
            GridOccupancy.Instance != null && GridOccupancy.Instance.IsOccupied(c.x, c.y);

        private bool IsMovedFieldCell(Vector2Int c) => _moveFieldCells != null && _moveFieldCells.Contains(c);

        /// <summary>✓ while moving a field: re-homes the field (or pair) on the candidate cells (free).</summary>
        private void ConfirmFieldMove(int x, int y)
        {
            var from = _moveFieldCells;
            var to   = FootprintCells(x, y);

            bool changed = false;
            for (int i = 0; i < to.Count; i++)
                if (to[i] != from[i]) { changed = true; break; }

            _fieldGenerator ??= FindAnyObjectByType<FieldGenerator>();
            bool moved = changed && _fieldGenerator != null && _fieldGenerator.MoveFields(from, to);

            CancelPlacement();
            if (!moved) return;

            GameLogger.Info($"[BuildingPlacementController] Moved {from.Count} field tile(s) from {from[0]} to {to[0]}.");
            SaveManager.Instance?.SaveLocal();
        }

        /// <summary>
        /// The edit bar's Remove button: asks to confirm (with the refund), then deletes the edited building
        /// and leaves edit mode. Cancelling the prompt keeps editing.
        /// </summary>
        public void RequestRemoveEditedBuilding()
        {
            if (!IsEditing) return;
            _deconstructController ??= FindAnyObjectByType<DeconstructController>();
            if (_deconstructController == null) return;

            var entity = _editEntity;
            _deconstructController.ConfirmRemove(entity, () =>
            {
                if (_editEntity != entity) return;
                _editEntity = Entity.Null; // its visual is already gone; nothing to restore
                CancelPlacement();
            });
        }

        /// <summary>Leaves edit mode's hold on the building, showing it again where it was if asked.</summary>
        private void EndEdit(bool restoreVisual)
        {
            _carryFields = null;
            if (_editEntity == Entity.Null) return;
            if (restoreVisual) buildingVisualizer?.SetBuildingHidden(_editOrigin.x, _editOrigin.y, false);
            _editEntity   = Entity.Null;
            _editRecipeId = -1;
        }

        /// <summary>✓ in edit mode: moves the building to the candidate cell and orientation (free).</summary>
        private void ConfirmMove(int x, int y)
        {
            var  entity   = _editEntity;
            var  building = _pending.building;
            var  carried  = IsCarryingFields ? _carryFields : null;
            bool hasPorts = building?.ports != null && building.ports.Length > 0;
            int? legacyDir = (!hasPorts && TurnsItsOutput(building))
                             ? (int?)_outputDirection : null;

            bool changed = x != _editOrigin.x || y != _editOrigin.y
                        || _rotation != _editOriginRotation || _flipped != _editOriginFlipped
                        || (legacyDir.HasValue && legacyDir.Value != _editOriginOutputDir);

            if (changed && buildingPlacer != null && carried == null) RemoveReplacedBelts(x, y);

            // Its fields go first, so a field that can't move leaves the building where it was too.
            List<Vector2Int> fieldsTo = null;
            if (changed && buildingPlacer != null && carried != null)
            {
                _fieldGenerator ??= FindAnyObjectByType<FieldGenerator>();
                fieldsTo = FootprintCells(x, y);
                if (_fieldGenerator == null || fieldsTo.Count != carried.Count || !_fieldGenerator.MoveFields(carried, fieldsTo))
                {
                    CancelPlacement();
                    return;
                }
            }

            if (!changed || buildingPlacer == null ||
                !buildingPlacer.MoveBuilding(entity, building, x, y, _rotation, _flipped, legacyDir))
            {
                if (fieldsTo != null) _fieldGenerator.MoveFields(fieldsTo, carried);   // put them back
                CancelPlacement(); // nothing to do (or blocked): the building stays as it was
                return;
            }

            // The old visual goes and Refresh builds the building at its new cell.
            buildingVisualizer?.RemoveBuilding(_editOrigin.x, _editOrigin.y);
            _editEntity = Entity.Null;
            CancelPlacement();
            buildingVisualizer?.Refresh();
            // Belt tails that fed it (or now can) point at their real input again (#223).
            (_conveyorVisualizer ??= FindAnyObjectByType<ConveyorVisualizer>())?.RefreshAll();
            SaveManager.Instance?.SaveLocal();
        }

        private BuildingSO FindBuilding(int buildingId)
        {
            foreach (var entry in availableBuildings)
                if (entry.building != null && entry.building.buildingId == buildingId) return entry.building;
            return null;
        }

        /// <param name="moveFieldCells">Set when moving a placed field (#542); set before OnPlacingChanged fires
        /// so the HUD sees <see cref="IsMovingField"/>.</param>
        private void BeginPlacementCore(BuildingEntry entry, FieldSO field, List<Vector2Int> moveFieldCells = null)
        {
            _pending           = entry;
            _pendingField      = field;
            _moveFieldCells    = moveFieldCells;
            _placementPowerNodes = null;
            _lastGhostCell     = new(-1, -1);
            _awaitingSelection = false;
            _outputDirection   = OutputDirection.North;
            _rotation          = 0;
            _flipped           = false;
            IsPlacing          = true;
            _hasCandidate      = false;
            _tap.Cancel(); // the press that started placement (or edit mode) is never a cell tap
            // Leave the camera unlocked so the player can press-and-drag to pan while positioning.
            cameraController?.SetPanLocked(false);

            DestroyGhostArrow();
            DestroyGhostPortArrows();

            // The tutorial glows a fixed spot for this building or field: start turned the way it goes there.
            if (moveFieldCells == null && !IsEditing) ApplySpotOrientation(null);

            // Create legacy ghost arrow for field collectors that have no port layout
            if (!HasPortLayout && TurnsItsOutput(entry.building) && PortArrowRules.DrawsPorts(WorldRules.CurrentWorldId))
            {
                _ghostArrowGO = new GameObject("GhostArrow");
                _ghostArrowGO.transform.SetParent(gridRenderer.transform, worldPositionStays: false);
                _ghostArrowGO.SetActive(false);
                _ghostArrow = _ghostArrowGO.AddComponent<PortGroundArrow>();
                _ghostArrow.Initialize(_outputDirection, true, gridRenderer.CellSize);
            }

            OnPlacingChanged?.Invoke(true);
        }

        public void CancelPlacement()
        {
            EndEdit(restoreVisual: true); // an edited building that wasn't moved shows again where it was
            HideGhost();
            HideRadiusPreview();
            _placementPowerNodes = null;
            DestroyGhostArrow();
            DestroyGhostPortArrows();
            _lastGhostCell     = new(-1, -1);
            _awaitingSelection = false;
            IsPlacing          = false;
            _pendingField      = null;
            _moveFieldCells    = null;
            if (_hasCandidate) { _hasCandidate = false; OnCandidateChanged?.Invoke(false); }
            cameraController?.SetPanLocked(false);
            OnPlacingChanged?.Invoke(false);
        }

        /// <summary>Called by the HUD output-selector when the player has chosen an output recipe.</summary>
        public void SelectOutput(RecipeSO recipe)
        {
            if (!_awaitingSelection) return;
            _awaitingSelection = false;
            ConfirmPlacement(_selectionCell.x, _selectionCell.y, recipe);
        }

        // ================================================================
        // Update loop
        // ================================================================

        void Update()
        {
            if (_awaitingSelection)
            {
                if (InputUtils.WasCancelPressed()) CancelPlacement();
                return;
            }

            if (!IsPlacing) return;

            // Edit mode's "Remove?" prompt is open: it owns input until it closes.
            if (ConfirmPrompt.IsOpen) { _tap.Cancel(); return; }

            // Cancel: back out of a pending candidate first, otherwise exit placement entirely.
            if (InputUtils.WasCancelPressed())
            {
                if (_hasCandidate) ClearCandidate();
                else               CancelPlacement();
                return;
            }

            // Keyboard shortcuts
            if (Keyboard.current != null)
            {
                if (Keyboard.current.rKey.wasPressedThisFrame) Rotate();
                if (Keyboard.current.fKey.wasPressedThisFrame) Flip();
            }

            // ---- Tap vs. pan/zoom (TapGesture) ----
            // A pan, a pinch or rotate, a touch that stops a gliding map, or a press on the confirm popup
            // must NOT pick a cell. A press that began before placement started (the hold that opened edit
            // mode) never began here, so its release is not a tap either.
            bool tapped = InputUtils.PumpTap(_tap, IsPressOverPlacementUI, out Vector2 tapPosition);

            // Desktop hover preview while no candidate is locked in (mobile has no hover).
            if (!_hasCandidate && Touchscreen.current == null && Mouse.current != null)
            {
                Vector2Int hoverCell = WorldToCell(InputUtils.GetPointerPosition());
                if (hoverCell != _lastGhostCell) UpdateGhostAt(hoverCell);
            }

            // A tap sets (or moves) the candidate cell; the confirm popup then asks for confirmation.
            if (tapped)
            {
                Vector2Int cell = WorldToCell(tapPosition);
                if (gridRenderer.IsInBounds(cell.x, cell.y)) SetCandidate(cell);
            }
        }

        // ================================================================
        // Candidate / confirm flow
        // ================================================================

        /// <summary>
        /// Turns the pending building or field to the tutorial spot's orientation: the spot anchored at
        /// <paramref name="cell"/>, or the first glowing spot when <paramref name="cell"/> is null. No-op when the
        /// tutorial is not glowing a spot for it (TutorialRouteGuide.ActiveSpots).
        /// </summary>
        private bool ApplySpotOrientation(Vector2Int? cell)
        {
            string key = _pendingField != null ? _pendingField.id : _pending.building?.id;
            if (!TutorialRouteGuide.TryActiveOrientation(key, cell, out int r)) return false;
            if (_pendingField != null)
            {
                if (!IsPlacingFieldGroup) return false;
                _rotation = r % 2;
            }
            else if (HasPortLayout) _rotation = r;
            else if (_pending.building != null && _pending.building.placementRule == PlacementRule.MustBeOnField)
            {
                _outputDirection = (OutputDirection)r;
                _ghostArrow?.SetEdge(_outputDirection);
            }
            else return false;
            return true;
        }

        private void SetCandidate(Vector2Int cell)
        {
            if (!IsEditing && !IsMovingField) ApplySpotOrientation(cell);
            _candidateCell = cell;
            SnapStorageToLine(cell);
            UpdateGhostAt(cell);
            RecomputeCandidateWorld();

            if (!_hasCandidate)
            {
                _hasCandidate = true;
                OnCandidateChanged?.Invoke(true);
            }

            // ✓ is disabled on an invalid cell; say why, once per tap.
            string reason = BlockMessage(BlockAt(cell.x, cell.y), _pending.building?.DisplayName,
                                         _pendingField != null || IsCarryingFields);
            if (reason != null)
            {
                Sfx.PlayInstead(SfxId.PlaceInvalid, SfxId.Deny);   // the quiet buzz, not the warning's thup too
                InventoryPopupController.NotifyWarning(reason);
            }
            else if (ReplaceMessage(ReplacedBeltCells(cell.x, cell.y).Count, InStreamWorld()) is string replace)
                InventoryPopupController.NotifyWarning(replace);
        }

        /// <summary>Drops the pending candidate and returns to positioning (called by the popup's ✕).</summary>
        public void ClearCandidate()
        {
            if (!_hasCandidate) return;
            _hasCandidate  = false;
            _lastGhostCell = new(-1, -1);
            HideGhost();
            HideRadiusPreview();
            DestroyGhostPortArrows();
            if (_ghostArrowGO != null) _ghostArrowGO.SetActive(false);
            OnCandidateChanged?.Invoke(false);
        }

        /// <summary>Commits the candidate cell (called by the popup's ✓). No-op if the cell is invalid.</summary>
        public void ConfirmCandidate()
        {
            if (!_hasCandidate) return;
            int x = _candidateCell.x, y = _candidateCell.y;
            if (!IsCellValidForPending(x, y)) return;

            _hasCandidate = false;
            OnCandidateChanged?.Invoke(false);
            HideGhost();

            if (IsEditing)
            {
                ConfirmMove(x, y);
                return;
            }

            if (IsMovingField)
            {
                ConfirmFieldMove(x, y);
                return;
            }

            if (_pendingField != null)
            {
                ConfirmFieldPurchase(x, y);
                return;
            }

            // Field-collector output selector (multiple harvestable items on the field).
            var field = FieldGenerator.GetFieldAt(x, y);
            if (field != null && _pending.building != null && _pending.building.supportedRecipes != null)
            {
                var options = GetMatchingRecipes(field);
                if (options.Count > 1)
                {
                    _awaitingSelection = true;
                    _selectionCell     = new Vector2Int(x, y);
                    IsPlacing          = false;
                    if (_ghostArrowGO != null) _ghostArrowGO.SetActive(false);
                    DestroyGhostPortArrows();
                    OnPlacingChanged?.Invoke(false);
                    OnOutputSelectionRequired?.Invoke(options);
                    return;
                }
                if (options.Count == 1)
                {
                    ConfirmPlacement(x, y, options[0]);
                    return;
                }
            }

            // Off-field buildings with exactly one usable recipe start producing right away (#186).
            var recipe = _pending.defaultRecipe;
            if (recipe == null && field == null)
                recipe = RecipeAvailability.SoleAvailable(_pending.building);
            ConfirmPlacement(x, y, recipe);
        }

        /// <summary>Draws the ghost (and port arrows / power coverage) at a cell without locking it in.</summary>
        private void UpdateGhostAt(Vector2Int cell)
        {
            if (cell != _lastGhostCell && gridRenderer.IsInBounds(cell.x, cell.y)) Sfx.Play(SfxId.Snap);
            var  fp    = GetEffectiveFootprint();
            bool valid = IsCellValidForPending(cell.x, cell.y);
            bool powerGhostDrawn = false;
            bool powered = true;
            gridRenderer.ClearBlockingBelts();

            // Preview the power radius for power buildings: a circular ring on the ground plus lighting up
            // the placed buildings that fall inside it (instead of the old square tile wash).
            if (_pending.building != null && _pending.building.isPowerSource)
            {
                float radius = BuildingSO.InfluenceRadiusForLevel(_pending.building, 1);
                float cs     = gridRenderer.CellSize;
                // Centre of the footprint in world space; ring radius reaches from the footprint edge.
                var center = new Vector3(
                    (cell.x + (fp.x - 1) * 0.5f) * cs, 0f, (cell.y + (fp.y - 1) * 0.5f) * cs);
                float worldRadius = radius * cs + Mathf.Max(fp.x, fp.y) * 0.5f * cs;
                EnsureRadiusIndicator().Show(center, worldRadius, RadiusRingColor);
                buildingVisualizer?.HighlightBuildingsInRange(cell.x, cell.y, fp.x, fp.y, radius);
                ShowConnectionPreview(cell, fp, center, cs);
            }
            else if (_pending.building != null && WorldRules.LivingWorld(SaveManager.Instance?.Current))
            {
                HideRadiusPreview();
                ShowFeedingPreview(cell, fp);
            }
            else if (_pending.building != null && _pending.building.requiresPower)
            {
                // Powered consumer: show every linked node's coverage; the ghost is amber outside it (#302).
                HideRadiusPreview();
                var nodes = GetPlacementPowerNodes();
                gridRenderer.ShowPowerCoverage(nodes);
                powered = PlacementPower.IsFootprintPowered(nodes, cell.x, cell.y, fp.x, fp.y);
                gridRenderer.ShowGhost(cell.x, cell.y, fp.x, fp.y, valid, powered);
                powerGhostDrawn = true;
            }
            else
            {
                HideRadiusPreview();
            }

            if (!powerGhostDrawn)
                gridRenderer.ShowGhost(cell.x, cell.y, fp.x, fp.y, valid);
            // The belts this placement would remove show red inside the ghost (an invalid ghost is all red already).
            if (valid) gridRenderer.SetBlockingBelts(ReplacedBeltCells(cell.x, cell.y));
            ShowGhostModel(cell, fp, valid, powered);
            _lastGhostCell = cell;

            if (HasPortLayout)
            {
                RefreshGhostPortArrows(cell.x, cell.y, valid);
            }
            else if (_ghostArrowGO != null)
            {
                if (gridRenderer.IsInBounds(cell.x, cell.y))
                {
                    _ghostArrowGO.SetActive(true);
                    _ghostArrowGO.transform.localPosition = new Vector3(
                        cell.x * gridRenderer.CellSize, 0f, cell.y * gridRenderer.CellSize);
                }
                else
                {
                    _ghostArrowGO.SetActive(false);
                }
            }
        }

        private void RecomputeCandidateWorld()
        {
            var   fp = GetEffectiveFootprint();
            float cs = gridRenderer.CellSize;
            CandidateWorldPosition = new Vector3(
                (_candidateCell.x + (fp.x - 1) * 0.5f) * cs,
                0f,
                (_candidateCell.y + (fp.y - 1) * 0.5f) * cs);
        }

        // ================================================================
        // Private helpers
        // ================================================================

        private void ConfirmPlacement(int x, int y, RecipeSO recipe)
        {
            // Check port layout directly on the SO — HasPortLayout depends on IsPlacing, which
            // the output-selector flow clears before calling ConfirmPlacement.
            bool hasPortLayout = _pending.building?.ports != null && _pending.building.ports.Length > 0;
            int? legacyDir = (!hasPortLayout && TurnsItsOutput(_pending.building))
                             ? (int?)_outputDirection : null;

            // Physics lattice L3: on one of its own, a stackable building becomes a new layer of it.
            bool stacking = StackTargetAt(x, y, out var stackOn, out bool stackFull) && !stackFull;

            // Decide before placing so the node snapshot predates the new building (#302).
            bool unpowered = false;
            if (!stacking && _pending.building != null && _pending.building.requiresPower && !_pending.building.isPowerSource)
            {
                var pfp = GetEffectiveFootprint();
                unpowered = !PlacementPower.IsFootprintPowered(GetPlacementPowerNodes(), x, y, pfp.x, pfp.y);
            }

            // Belts under the footprint make way (#648). A Storage on a stream tile takes the tile's place: the
            // stream above now ends at its input and the one below starts at its Overflow.
            if (!stacking) RemoveReplacedBelts(x, y);

            bool placed = stacking
                ? AddStackLayer(stackOn)
                : buildingPlacer.PlaceBuilding(x, y, _pending.building, recipe, legacyDir, _rotation, _flipped,
                                               buildWork: CrewService.BuildWorkFor(_pending.building, x, y));   // C6b: a crew building starts as a site

            if (placed && unpowered)
                InventoryPopupController.NotifyWarning(Loc.Ui("Unpowered: place it in generator range"));
            if (placed && _pending.building != null && _pending.building.flowDraw > 0f
                && !buildingPlacer.TouchesStream(x, y, _pending.building, _rotation, _flipped))
                InventoryPopupController.NotifyWarning(Loc.Ui("No water: place it beside a channel from a Spring"));

            bool again = false;
            if (placed)
            {
                Sfx.PlayPlace();
                buildingVisualizer.Refresh();
                // A new building can give a belt tail an input to feed: redraw so the tail points at it (#223).
                (_conveyorVisualizer ??= FindAnyObjectByType<ConveyorVisualizer>())?.RefreshAll();
                OnBuildingPlaced?.Invoke(_pending);
                AchievementService.Instance?.NotifyBuildingPlaced(_pending.building?.id ?? _pending.building?.name ?? "");
                SaveManager.Instance?.SaveLocal();

                // Charged by now (HUDController.OnBuildingPlaced), so the balance is what is left for the next one.
                bool tutorial = SaveManager.Instance?.Current?.tutorial?.isActive ?? false;
                long nextCost = NextCost(_pending.building, out long balance);
                again = KeepsBuilding(tutorial, balance, nextCost);
                if (!again && !tutorial && _pending.building != null)
                    InventoryPopupController.NotifyWarning(CrewLiveNow()
                        ? Loc.Ui("Not enough money for another {0}.", _pending.building.DisplayName)
                        : Loc.Ui("Not enough entropy for another {0}.", _pending.building.DisplayName));
            }

            HideRadiusPreview();
            _placementPowerNodes = null;
            DestroyGhostPortArrows();
            if (again)
            {
                // Same building, same turn: the next tap places another.
                if (_ghostArrowGO != null) _ghostArrowGO.SetActive(false);
                _lastGhostCell     = new(-1, -1);
                _awaitingSelection = false;
                bool wasPlacing    = IsPlacing;   // the output selector left placement while it was open
                IsPlacing          = true;
                if (!wasPlacing) OnPlacingChanged?.Invoke(true);
                return;
            }
            IsPlacing          = false;
            _awaitingSelection = false;
            cameraController?.SetPanLocked(false);
            OnPlacingChanged?.Invoke(false);
        }

        /// <summary>
        /// Build mode stays on after a placement while another of the same building can be paid for. The
        /// tutorial places one at a time: its next step usually wants something else.
        /// </summary>
        internal static bool KeepsBuilding(bool tutorialActive, long balance, long nextCost) =>
            !tutorialActive && balance >= nextCost;

        /// <summary>What the next one of <paramref name="b"/> costs now, as the Builder card prices it.</summary>
        private static long NextCost(BuildingSO b, out long balance)
        {
            balance = 0;
            var world = World.DefaultGameObjectInjectionWorld;
            if (b == null || world == null || !world.IsCreated) return long.MaxValue;
            var em = world.EntityManager;
            using var progress = em.CreateEntityQuery(typeof(PlayerProgressData));
            using var prestige = em.CreateEntityQuery(typeof(PrestigeData));
            if (progress.CalculateEntityCount() != 1) return long.MaxValue;
            float reduction = prestige.CalculateEntityCount() == 1 ? prestige.GetSingleton<PrestigeData>().CostReduction : 0f;
            if (CrewLiveNow())
            {
                // Crew world: the next one costs money (C2b).
                using var money = em.CreateEntityQuery(typeof(CrewMoney));
                balance = (long)System.Math.Floor(MoneyWallet.Balance(money));
                return FreeHarvesters.PriceNow(b, EntropyWallet.ReducedCost(MoneyWallet.PlacementMoney(b), reduction));
            }
            balance = progress.GetSingleton<PlayerProgressData>().BaseCurrency;
            return FreeHarvesters.PriceNow(b, EntropyWallet.ReducedCost(b.entropyCost, reduction));
        }

        private static bool CrewLiveNow()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            return world != null && world.IsCreated && MoneyWallet.IsLive(world.EntityManager);
        }

        private void ConfirmFieldPurchase(int x, int y)
        {
            _fieldGenerator ??= FindAnyObjectByType<FieldGenerator>();
            var cells = FootprintCells(x, y);
            if (!FieldPurchaseService.TryPurchase(_pendingField, _fieldGenerator, cells))
                InventoryPopupController.NotifyWarning(CrewLiveNow() ? Loc.Ui("Not enough money") : Loc.Ui("Not enough entropy"));

            _pendingField = null;
            IsPlacing     = false;
            cameraController?.SetPanLocked(false);
            OnPlacingChanged?.Invoke(false);
        }

        /// <summary>Every cell the pending footprint covers when anchored at (x, y).</summary>
        internal List<Vector2Int> FootprintCells(int x, int y) => FootprintCellsOf(new Vector2Int(x, y), GetEffectiveFootprint());

        // ---- Ghost port arrows ----

        private void RefreshGhostPortArrows(int anchorX, int anchorY, bool validPlacement)
        {
            DestroyGhostPortArrows();

            if (_pending.building?.ports == null) return;
            if (!PortArrowRules.DrawsPorts(WorldRules.CurrentWorldId)) return;   // crew world: no belts, no arrows

            var baseFp = GetBaseFootprint();
            float cs   = gridRenderer.CellSize;

            foreach (var port in _pending.building.ports)
            {
                var (relCell, dir) = PortUtils.TransformPort(port, baseFp, _flipped, _rotation);
                int wx = anchorX + relCell.x;
                int wy = anchorY + relCell.y;

                if (!gridRenderer.IsInBounds(wx, wy)) continue;

                // An input's facing is the way items travel, so it sits on the opposite edge.
                bool isOutput = port.portType == PortType.Output;
                var  edge     = isOutput ? dir : (OutputDirection)(((int)dir + 2) % 4);

                var go = new GameObject($"GhostPort_{port.portType}");
                go.transform.SetParent(gridRenderer.transform, worldPositionStays: false);
                go.transform.localPosition = new Vector3(wx * cs, 0f, wy * cs);

                go.AddComponent<PortGroundArrow>().Initialize(edge, isOutput, cs);

                _ghostPortArrows.Add(go);
            }
        }

        private void DestroyGhostPortArrows()
        {
            foreach (var go in _ghostPortArrows)
                if (go != null) Destroy(go);
            _ghostPortArrows.Clear();
        }

        private void DestroyGhostArrow()
        {
            if (_ghostArrowGO != null) { Destroy(_ghostArrowGO); _ghostArrowGO = null; }
            _ghostArrow = null;
        }

        // ---- Power-radius preview ----

        /// <summary>Lazily creates the radius ring indicator (runtime GameObject, no scene wiring).</summary>
        private PlacementRadiusIndicator EnsureRadiusIndicator()
        {
            if (_radiusIndicator == null)
            {
                var go = new GameObject("PowerRadiusIndicator");
                go.transform.SetParent(gridRenderer.transform, worldPositionStays: false);
                _radiusIndicator = go.AddComponent<PlacementRadiusIndicator>();
            }
            return _radiusIndicator;
        }

        /// <summary>Hides the ring and reverts any building lit by the radius preview.</summary>
        private void HideRadiusPreview()
        {
            _radiusIndicator?.Hide();
            _connectionRenderer?.Hide();
            buildingVisualizer?.ClearRangeHighlight();
            gridRenderer.ClearPowerCoverage();
        }

        /// <summary>Placed power nodes, gathered once per placement session (they don't change while placing).</summary>
        private List<PowerConnectionGraph.PowerNode> GetPlacementPowerNodes()
        {
            if (_placementPowerNodes != null) return _placementPowerNodes;
            var world = World.DefaultGameObjectInjectionWorld;
            _placementPowerNodes = (world == null || !world.IsCreated)
                ? new List<PowerConnectionGraph.PowerNode>()
                : PowerConnectionGraph.GatherFromEcs(world.EntityManager, gridRenderer.CellSize);
            if (IsEditing) _placementPowerNodes.RemoveAll(IsEditedNode);
            return _placementPowerNodes;
        }

        /// <summary>The edited building's own power node, still at its old cell: it must not preview itself.</summary>
        private bool IsEditedNode(PowerConnectionGraph.PowerNode n) =>
            n.AnchorX == _editOrigin.x && n.AnchorY == _editOrigin.y;

        /// <summary>Lazily creates the dashed power-connection renderer (runtime GameObject, no scene wiring).</summary>
        private PowerConnectionRenderer EnsureConnectionRenderer()
        {
            if (_connectionRenderer == null)
            {
                var go = new GameObject("PowerConnectionPreview");
                go.transform.SetParent(gridRenderer.transform, worldPositionStays: false);
                _connectionRenderer = go.AddComponent<PowerConnectionRenderer>();
            }
            return _connectionRenderer;
        }

        /// <summary>
        /// Draws dashed lines from the pending power source (ghost) to every already-placed power building it
        /// would link to (within max of the two link ranges). Cleared on placement/cancel via
        /// <see cref="HideRadiusPreview"/>.
        /// </summary>
        private void ShowConnectionPreview(Vector2Int cell, Vector2Int fp, Vector3 center, float cs)
        {
            float linkRange = BuildingSO.LinkRadiusForLevel(_pending.building, 1);
            var world = World.DefaultGameObjectInjectionWorld;
            if (linkRange <= 0f || world == null || !world.IsCreated) { _connectionRenderer?.Hide(); return; }

            var nodes = PowerConnectionGraph.GatherFromEcs(world.EntityManager, cs);
            var lines = new List<(Vector3, Vector3, Color)>();
            int gMinX = cell.x, gMinY = cell.y, gMaxX = cell.x + fp.x - 1, gMaxY = cell.y + fp.y - 1;

            foreach (var n in nodes)
            {
                if (IsEditing && IsEditedNode(n)) continue;
                if (PowerCoverageMath.NodesLinked(
                        gMinX, gMinY, gMaxX, gMaxY,
                        n.AnchorX, n.AnchorY, n.AnchorX + n.Width - 1, n.AnchorY + n.Height - 1,
                        linkRange, n.LinkRange))
                {
                    lines.Add((center, n.WorldCenter, ConnectionLineColor));
                }
            }

            EnsureConnectionRenderer().Show(lines);
        }

        /// <summary>
        /// Living worlds: the ring of a building that eats, and lines joining it to what it would eat from and feed.
        /// A harvester has no ring. Before a recipe is picked, a building counts as eating for any it could be set to.
        /// </summary>
        private void ShowFeedingPreview(Vector2Int cell, Vector2Int fp)
        {
            var b = _pending.building;
            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated) return;
            float cs = gridRenderer.CellSize;
            if (b.reachTiles > 0f)
                EnsureRadiusIndicator().Show(
                    new Vector3((cell.x + (fp.x - 1) * 0.5f) * cs, 0f, (cell.y + (fp.y - 1) * 0.5f) * cs),
                    (b.reachTiles + Mathf.Max(fp.x, fp.y) * 0.5f) * cs, FeedLines.ColorOf(b.buildingId));

            var recipe = BuildingSO.SupportedRecipe(b, IsEditing ? _editRecipeId : -1) ?? RecipeAvailability.SoleAvailable(b);
            var eats   = new HashSet<int>();
            if (b.placementRule == PlacementRule.MustBeOnField)
            {
                var field = FieldGenerator.GetFieldAt(cell.x, cell.y);
                var found = field != null ? FieldRecipes.For(b, field) : null;
                recipe = found != null && found.Count > 0 ? found[0] : null;
            }
            else if (b.supportedRecipes != null)
                foreach (var r in b.supportedRecipes)
                    if (r?.inputs != null && (recipe != null ? r == recipe : RecipeAvailability.IsAvailable(r)))
                        foreach (var i in r.inputs)
                            if (i.item != null) eats.Add(i.item.itemId);

            int makes = recipe != null && recipe.atpPerMinute <= 0f && recipe.outputItem != null ? recipe.outputItem.itemId : -1;
            EnsureConnectionRenderer().Show(FeedLines.For(world.EntityManager, cs, new RectInt(cell.x, cell.y, fp.x, fp.y),
                b.buildingId, b.reachTiles, eats, makes, _editEntity));
        }

        // ---- Footprint helpers ----

        private Vector2Int GetBaseFootprint()
        {
            if (_pendingField != null) return new Vector2Int(FieldGroupSize, 1);
            if (_pending.building == null) return Vector2Int.one;
            var fp = _pending.building.footprint;
            return new Vector2Int(Mathf.Max(1, fp.x), Mathf.Max(1, fp.y));
        }

        /// <summary>Footprint after rotation is applied (width/height may swap on odd rotations).</summary>
        private Vector2Int GetEffectiveFootprint()
        {
            return PortUtils.RotatedFootprint(GetBaseFootprint(), _rotation);
        }

        private bool IsCellValidForPending(int x, int y) => BlockAt(x, y) == PlacementBlock.None;

        /// <summary>Why the pending placement can't go at (x, y), or None when it can.</summary>
        private PlacementBlock BlockAt(int x, int y)
        {
            if (_pendingField != null)
            {
                // A bought or moved field needs bare ground: no building, belt or other field (a moved
                // field's own old cells are free, so it can shift by a tile or turn in place).
                foreach (var c in FootprintCells(x, y))
                {
                    if (!gridRenderer.IsInBounds(c.x, c.y)) return PlacementBlock.OffGrid;
                    if (!gridRenderer.IsBuildable(c.x, c.y)) return PlacementBlock.Locked;
                    if (GridOccupancy.Instance != null && GridOccupancy.Instance.IsOccupied(c.x, c.y)) return PlacementBlock.Occupied;
                    if (FieldGenerator.GetFieldAt(c.x, c.y) != null && !IsMovedFieldCell(c)) return PlacementBlock.OnField;
                }
                return PlacementBlock.None;
            }

            if (_pending.building == null)
            {
                if (!gridRenderer.IsInBounds(x, y)) return PlacementBlock.OffGrid;
                if (!gridRenderer.IsBuildable(x, y)) return PlacementBlock.Locked;
                return IsOccupiedByOther(x, y) ? PlacementBlock.Occupied : PlacementBlock.None;
            }

            // A harvester taking its field along needs bare ground, like a moved field: no other building, belt or field.
            if (IsCarryingFields)
            {
                var occ = GridOccupancy.Instance;
                foreach (var c in FootprintCells(x, y))
                {
                    if (!gridRenderer.IsInBounds(c.x, c.y)) return PlacementBlock.OffGrid;
                    if (!gridRenderer.IsBuildable(c.x, c.y)) return PlacementBlock.Locked;
                    if (IsOccupiedByOther(c.x, c.y) || (occ != null && occ.IsUnderOverpass(c.x, c.y))) return PlacementBlock.Occupied;
                    if (FieldGenerator.GetFieldAt(c.x, c.y) != null && !_carryFields.Contains(c)) return PlacementBlock.OnField;
                }
                return PlacementBlock.None;
            }

            // Physics lattice L3: a stackable building placed on one of its own adds a layer to it.
            if (StackTargetAt(x, y, out _, out bool stackFull))
                return stackFull ? PlacementBlock.StackFull : PlacementBlock.None;

            var fp = GetEffectiveFootprint();

            for (int dx = 0; dx < fp.x; dx++)
            {
                for (int dy = 0; dy < fp.y; dy++)
                {
                    int cx = x + dx, cy = y + dy;
                    if (!gridRenderer.IsInBounds(cx, cy)) return PlacementBlock.OffGrid;
                    if (!gridRenderer.IsBuildable(cx, cy)) return PlacementBlock.Locked;
                    var occ = GridOccupancy.Instance;
                    if (CellBlocksBuilding(IsOccupiedByOther(cx, cy), occ != null && occ.IsConveyorCell(cx, cy),
                                           occ != null && occ.IsUnderOverpass(cx, cy)))
                        return PlacementBlock.Occupied;

                    var fieldAtCell = FieldGenerator.GetFieldAt(cx, cy);

                    if (_pending.building.placementRule == PlacementRule.MustBeOnField)
                    {
                        if (fieldAtCell == null) return PlacementBlock.NeedsField;
                        if (_pending.building.compatibleFields != null && _pending.building.compatibleFields.Length > 0)
                        {
                            bool compatible = System.Array.Exists(_pending.building.compatibleFields,
                                                                  ft => ft == fieldAtCell.fieldType);
                            if (!compatible) return PlacementBlock.WrongField;
                        }
                        // A building with a field pattern (the Deuterium Extractor) needs the right field under each tile.
                        var need = FieldLayout.RequiredAt(_pending.building.fieldLayout, GetBaseFootprint(), _flipped,
                                                          _rotation, new Vector2Int(dx, dy));
                        if (need != null && need != fieldAtCell.fieldType) return PlacementBlock.WrongLayout;
                        // A moved harvester keeps its recipe, so the new field must still yield it.
                        if (IsEditing && _editRecipeId >= 0 &&
                            !FieldRecipes.For(_pending.building, fieldAtCell).Exists(r => r != null && r.recipeId == _editRecipeId))
                            return PlacementBlock.FieldLacksRecipe;
                    }
                    else if (fieldAtCell != null)
                    {
                        return PlacementBlock.OnField;
                    }
                }
            }

            return PlacementBlock.None;
        }

        /// <summary>
        /// A footprint tile stops a building when something other than a belt or channel holds it, or an overpass
        /// passes over it. A belt tile is replaced by the building (#648).
        /// </summary>
        internal static bool CellBlocksBuilding(bool occupiedByOther, bool conveyorCell, bool underOverpass) =>
            underOverpass || (occupiedByOther && !conveyorCell);

        /// <summary>Banner shown when the picked spot will remove belts, or null for none. Keep it short.</summary>
        internal static string ReplaceMessage(int tiles, bool streams)
        {
            if (tiles <= 0) return null;
            return streams ? Loc.Ui("Placing here removes {0|# channel tile|# channel tiles}.", tiles)
                           : Loc.Ui("Placing here removes {0|# belt tile|# belt tiles}.", tiles);
        }

        private static bool InStreamWorld()
        {
            var w = World.DefaultGameObjectInjectionWorld;
            return w != null && w.IsCreated && WorldRules.IsStreamWorld(w.EntityManager);
        }

        /// <summary>
        /// The belt (or channel) tiles under the pending building's footprint at (x, y), which placing it removes.
        /// Empty while placing a field, which needs bare ground.
        /// </summary>
        private List<Vector2Int> ReplacedBeltCells(int x, int y)
        {
            var cells = new List<Vector2Int>();
            var occ   = GridOccupancy.Instance;
            if (_pendingField != null || _pending.building == null || occ == null || IsCarryingFields) return cells;
            foreach (var c in FootprintCells(x, y))
                if (occ.IsConveyorCell(c.x, c.y)) cells.Add(c);
            return cells;
        }

        /// <summary>Removes the belts under the footprint at (x, y) so the building can take their tiles.</summary>
        private void RemoveReplacedBelts(int x, int y)
        {
            var cells = ReplacedBeltCells(x, y);
            if (cells.Count == 0) return;
            (_conveyorPlacer ??= FindAnyObjectByType<ConveyorPlacer>())?.RemoveSegmentsAt(cells);
        }

        /// <summary>Hides the ghost and the red tint on the belts it would have removed.</summary>
        private void HideGhost()
        {
            gridRenderer.ClearBlockingBelts();
            gridRenderer.HideGhost();
            HideGhostModel();
        }

        /// <summary>
        /// Stands the building's own model, see-through, on the ghost: cyan where it can go, red where it
        /// can't, amber outside power. Rebuilt when the building, its turned footprint or (for a harvester,
        /// which takes its field's colour) the cell changes; otherwise it just slides to the new cell.
        /// Fields have no model: they keep the tile tint.
        /// </summary>
        private void ShowGhostModel(Vector2Int cell, Vector2Int fp, bool valid, bool powered)
        {
            var b = _pending.building;
            if (b == null || _pendingField != null || IsMovingField || buildingVisualizer == null
                || !gridRenderer.IsInBounds(cell.x, cell.y))
            {
                HideGhostModel();
                return;
            }

            int    springOut = GhostSpringOutDir(b);
            bool   harvester = b.placementRule == PlacementRule.MustBeOnField;
            string key       = $"{b.id}|{fp.x}x{fp.y}|{springOut}";
            bool   rebuild   = _ghostModel == null || key != _ghostModelKey || (harvester && cell != _ghostModelCell);
            if (rebuild)
            {
                HideGhostModel();
                _ghostModel    = buildingVisualizer.BuildGhostModel(b, cell.x, cell.y, fp.x, fp.y, springOut);
                _ghostModelKey = key;
            }
            else if (cell != _ghostModelCell)
            {
                float cs = gridRenderer.CellSize;
                _ghostModel.transform.localPosition += new Vector3(
                    (cell.x - _ghostModelCell.x) * cs, 0f, (cell.y - _ghostModelCell.y) * cs);
            }
            _ghostModelCell = cell;

            if (_ghostModel != null && _ghostModel.TryGetComponent<PlacementGhostTint>(out var tint))
                tint.SetColor(PlacementGhostTint.ColorFor(valid, powered));
        }

        /// <summary>A Spring's water leaves by its output port, turned the way the ghost is turned.</summary>
        private int GhostSpringOutDir(BuildingSO b)
        {
            if (b.structureKind != BuildingStructureKind.Spring || b.ports == null) return (int)OutputDirection.South;
            foreach (var port in b.ports)
                if (port.portType == PortType.Output)
                {
                    var (_, dir) = PortUtils.TransformPort(port, GetBaseFootprint(), _flipped, _rotation);
                    return (int)dir;
                }
            return (int)OutputDirection.South;
        }

        private void HideGhostModel()
        {
            if (_ghostModel != null) Destroy(_ghostModel);
            _ghostModel    = null;
            _ghostModelKey = null;
        }

        /// <summary>
        /// Taken by something other than the building being edited: in edit mode the building's own old
        /// footprint is free, so it can shift by a tile or turn in place.
        /// </summary>
        private bool IsOccupiedByOther(int x, int y)
        {
            if (GridOccupancy.Instance == null || !GridOccupancy.Instance.IsOccupied(x, y)) return false;
            return !(IsEditing && InEditOrigin(x, y));
        }

        private bool InEditOrigin(int x, int y) =>
            x >= _editOrigin.x && x < _editOrigin.x + _editOriginFootprint.x &&
            y >= _editOrigin.y && y < _editOrigin.y + _editOriginFootprint.y;

        internal enum PlacementBlock { None, OffGrid, Occupied, NeedsField, WrongField, OnField, FieldLacksRecipe, Locked, WrongLayout, StackFull }

        /// <summary>
        /// Physics lattice L3: the building of the pending kind standing at (x, y), when the pending one is stackable,
        /// stacking research is bought and this is not a move. <paramref name="full"/> = it is already as high as the
        /// research allows. False when there is nothing to stack on.
        /// </summary>
        private bool StackTargetAt(int x, int y, out Entity target, out bool full)
        {
            target = Entity.Null;
            full   = false;
            var so = _pending.building;
            if (IsEditing || _pendingField != null || !StackRules.IsStackable(so)) return false;
            int max = StackRules.MaxHeightNow(so);
            if (max <= 1) return false;
            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated) return false;
            var em = world.EntityManager;
            using var query = em.CreateEntityQuery(ComponentType.ReadOnly<BuildingStack>(),
                                                   ComponentType.ReadOnly<BuildingData>(), ComponentType.ReadOnly<GridPosition>());
            using var entities = query.ToEntityArray(Unity.Collections.Allocator.Temp);
            foreach (var e in entities)
            {
                var cell = em.GetComponentData<GridPosition>(e).Cell;
                if (cell.x != x || cell.y != y || em.GetComponentData<BuildingData>(e).BuildingType != so.buildingId) continue;
                target = e;
                full   = em.GetComponentData<BuildingStack>(e).Height >= max;
                return true;
            }
            return false;
        }

        /// <summary>Adds a layer to <paramref name="target"/> (charged by OnBuildingPlaced like a new building).</summary>
        private bool AddStackLayer(Entity target)
        {
            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated || !world.EntityManager.Exists(target)) return false;
            var em = world.EntityManager;
            var st = em.GetComponentData<BuildingStack>(target);
            st.Height = Mathf.Max(1, st.Height) + 1;
            em.SetComponentData(target, st);
            InventoryPopupController.NotifyWarning(Loc.Ui("{0} stack: {1} layers", _pending.building.DisplayName, st.Height));
            return true;
        }

        /// <summary>
        /// One-line reason shown in the notification banner when a tap picks a cell the ✓ can't confirm,
        /// so a disabled ✓ never goes unexplained (#258). Null for None. The banner does not wrap: keep it short.
        /// </summary>
        internal static string BlockMessage(PlacementBlock block, string buildingName, bool isField)
        {
            string name = string.IsNullOrEmpty(buildingName) ? Loc.Ui("it")
                        : Loc.Language == Loc.English ? "the " + buildingName : buildingName;
            switch (block)
            {
                case PlacementBlock.OffGrid:    return Loc.Ui("Doesn't fit: part of it is off the grid.");
                case PlacementBlock.Locked:     return Loc.Ui("Outside the build area: research Grid Expansion.");
                case PlacementBlock.Occupied:   return Loc.Ui("That spot is taken.");
                case PlacementBlock.NeedsField: return Loc.Ui("Place {0} on a field tile.", name);
                case PlacementBlock.WrongField: return Loc.Ui("{0} can't harvest this field.", Capitalize(name));
                case PlacementBlock.OnField:    return isField ? Loc.Ui("A new field needs empty ground.")
                                                               : Loc.Ui("Fields are for Harvesters. Pick an empty tile.");
                case PlacementBlock.FieldLacksRecipe: return Loc.Ui("{0} can't make its item here.", Capitalize(name));
                case PlacementBlock.WrongLayout: return Loc.Ui("Turn {0} to fit its fields.", name);
                case PlacementBlock.StackFull:  return Loc.Ui("This stack is as high as research allows.");
                default:                        return null;
            }
        }

        private static string Capitalize(string s) => char.ToUpperInvariant(s[0]) + s.Substring(1);

        private List<RecipeSO> GetMatchingRecipes(FieldSO field) => FieldRecipes.For(_pending.building, field);

        // ---- Grid helpers ----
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
