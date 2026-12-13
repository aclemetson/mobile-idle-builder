using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Creates a flat grid of placeholder tile quads in world space on the XZ plane.
    /// The camera should be orthographic, looking straight down (-Y), centred above the grid.
    /// Replace with proper sprite/tilemap art in the Alpha phase.
    /// </summary>
    public class GridRenderer : MonoBehaviour
    {
        [Header("Grid size")]
        [SerializeField] private int   width    = 10;
        [SerializeField] private int   height   = 10;
        [SerializeField] private float cellSize = 1f;

        [Header("Colours")]
        [SerializeField] private Color tileColor             = new Color(0.067f, 0.094f, 0.102f, 1f); // #111827 default tile
        [SerializeField] private Color occupiedColor         = new Color(0f,     0.565f, 0.612f, 1f); // #009090 selected building's tiles
        [SerializeField] private Color ghostValidColor       = new Color(0f,     0.898f, 1f,    0.6f); // #00e5ff semi-transparent valid
        [SerializeField] private Color ghostInvalidColor     = new Color(1f,     0.09f,  0.267f, 0.6f); // #ff1744 semi-transparent invalid
        [SerializeField] private Color ghostUnpoweredColor   = new Color(1f,     0.7f,   0.1f,  0.55f); // amber — valid but outside power range
        [SerializeField] private Color deconstructHoverColor = new Color(0.9f,   0.15f,  0.15f, 0.9f); // solid danger red
        [SerializeField] private Color fieldHoverColor       = new Color(0.15f,  0.85f,  0.35f, 0.55f); // soft green — interactable field
        [SerializeField] private Color tutorialHighlightColor = new Color(1f,    0.78f,  0.15f, 0.75f); // amber/gold — tutorial focus
        [SerializeField] private Color tutorialHoverColor    = new Color(1f,    0.97f,  0.70f, 1.00f); // bright pale-yellow — hover over tutorial tile

        [Header("Tile Material")]
        [SerializeField] private Material tileMaterial;   // Must be URP Unlit Transparent — assign in Inspector

        [Header("Tile gap (0 = flush, 0.05 = small gap)")]
        [SerializeField] [Range(0f, 0.5f)] private float gap = 0.05f;

        public float CellSize => cellSize;
        public int   Width    => width;
        public int   Height   => height;

        private static readonly Color ConveyorGhostColor    = new Color(1f,    0.5f,  0f,    0.7f); // orange
        private static readonly Color ConveyorEndpointColor = new Color(0.25f, 0.88f, 0.35f, 0.9f); // green
        // Existing belts that block the straight run between start and end (#301a). Red-ish, solid enough to read.
        private static readonly Color BlockingBeltColor     = new Color(1f,    0.2f,  0.2f,  0.85f);
        private static readonly Color PowerCoverageColor    = new Color(0.25f, 0.6f,  1f,    0.45f); // blue — power radius

        private GameObject[,]        _tiles;
        private Vector2Int           _ghostCell              = new(-1, -1);
        // Stores the RAW field-identity colour per cell; the tile paint (RestoreCell) lerps it against
        // the current world tileColor and multiplies by the world field tint, so a world-theme change
        // re-derives every field tile correctly without needing the original colour re-supplied.
        private readonly Dictionary<Vector2Int, Color> _fieldTileColors = new();
        private Color _worldFieldTint = Color.white;   // per-world multiplier for field-tile colours
        private int   _themedWorldIndex = int.MinValue; // last world index whose theme was applied
        private readonly HashSet<Vector2Int> _tutorialHighlightCells = new();
        private readonly List<Vector2Int> _ghostCells             = new();
        private readonly List<Vector2Int> _conveyorGhostCells    = new();
        private readonly List<Vector2Int> _deconstructHoverCells = new();
        private readonly List<Vector2Int> _powerCoverageCells    = new();
        private readonly HashSet<Vector2Int> _blockingBeltCells  = new();
        private readonly HashSet<Vector2Int> _selectedCells      = new();
        private Vector2Int               _pulseCell              = new(-1, -1);
        private float                    _pulseUntil;
        private Vector2Int               _conveyorHoverCell      = new(-1, -1);
        private Vector2Int               _fieldHoverCell         = new(-1, -1);

        void Awake()  => BuildGrid();
        void OnEnable()  => GridOccupancy.ConveyorCellChanged += RestoreCell;
        void OnDisable() => GridOccupancy.ConveyorCellChanged -= RestoreCell;
        void Start()
        {
            // Skip if CameraController is driving the camera (it initialises its own position)
            if (Camera.main == null || Camera.main.GetComponent<CameraController>() == null)
                CentreCamera();
        }

        // Re-theme the map when the active world changes (any path: worlds panel, sites panel, dev
        // console, or a load into a non-Physics world). A single int compare per frame; the apply only
        // runs on an actual change. Waits until WorldService exists so the first apply carries a real theme.
        void Update()
        {
            TickConveyorPulse();
            RepaintIfAreaChanged();
            var svc = WorldService.Instance;
            if (svc == null) return;
            int w = svc.ActiveIndex;
            if (w == _themedWorldIndex) return;
            _themedWorldIndex = w;
            ApplyActiveWorldTheme();
        }

        // ---- Per-world map theming (Phase 5) ----

        /// <summary>Applies the active world's <see cref="WorldTheme"/> to the map (tile/background/field tint).</summary>
        public void ApplyActiveWorldTheme()
        {
            var svc = WorldService.Instance;
            if (svc == null) return;
            var world = svc.GetWorld(svc.ActiveIndex);
            if (world?.theme != null) ApplyWorldTheme(world.theme);
        }

        /// <summary>
        /// Repaints the map for a world theme: base tile colour, camera background (solid or space sky), and the field-tile
        /// tint. Field tiles keep their raw identity colour (stored per cell) and are re-lerped here, so
        /// switching worlds recolours everything consistently.
        /// </summary>
        public void ApplyWorldTheme(WorldTheme theme)
        {
            if (theme == null) return;
            tileColor       = theme.tileColor;
            _worldFieldTint = theme.fieldTint;

            // Sky: the animated space backdrop for worlds that ask for it, else the solid theme colour.
            var cam = Camera.main;
            if (cam != null) SpaceBackdrop.Apply(cam, theme);
            PublishPit();

            if (_tiles == null) return;
            for (int x = 0; x < width; x++)
                for (int y = 0; y < height; y++)
                    RestoreCell(x, y);
        }

        /// <summary>The grid's xz bounds for the quarry sky, which builds its pit around them.</summary>
        void PublishPit()
        {
            var origin = transform.position;
            var half   = new Vector2(width * cellSize * 0.5f, height * cellSize * 0.5f);
            var centre = new Vector2(origin.x + (width - 1) * cellSize * 0.5f, origin.z + (height - 1) * cellSize * 0.5f);
            SpaceBackdrop.SetPit(centre, half);
        }

        void BuildGrid()
        {
            _tiles = new GameObject[width, height];
            float tileScale = cellSize - gap;

            for (int x = 0; x < width; x++)
            {
                for (int y = 0; y < height; y++)
                {
                    var tile = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    tile.name = $"Tile_{x}_{y}";
                    tile.transform.SetParent(transform, worldPositionStays: false);
                    tile.transform.localPosition = new Vector3(x * cellSize, 0f, y * cellSize);
                    tile.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                    tile.transform.localScale    = new Vector3(tileScale, tileScale, 1f);

                    Destroy(tile.GetComponent<MeshCollider>());

                    var mr = tile.GetComponent<MeshRenderer>();
                    if (tileMaterial != null)
                        mr.sharedMaterial = tileMaterial;
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows    = false;

                    // PresenceReceiver owns colour state so the presence ripple
                    // can be blended on top of whatever the tile's current colour is.
                    var pr = tile.AddComponent<PresenceReceiver>();
                    pr.SetBaseColor(tileColor);

                    _tiles[x, y] = tile;
                }
            }
        }

        private void CentreCamera()
        {
            var cam = Camera.main;
            if (cam == null) return;

            float centreX = (width  - 1) * cellSize * 0.5f;
            float centreZ = (height - 1) * cellSize * 0.5f;

            cam.transform.position = new Vector3(centreX, cam.transform.position.y, centreZ);
            cam.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            cam.orthographicSize   = (Mathf.Max(width, height) * cellSize * 0.5f) + cellSize;
        }

        public bool IsInBounds(int x, int y) => x >= 0 && x < width && y >= 0 && y < height;

        /// <summary>
        /// On the map AND inside the buildable area (<see cref="BuildAreaRules"/>: the Physics map starts at 14x14
        /// and grows with its own Grid Expansion line). Placement of buildings, belts and fields asks this; looking, tapping and
        /// removing still use <see cref="IsInBounds"/>, so anything already outside keeps working.
        /// </summary>
        public bool IsBuildable(int x, int y) =>
            IsInBounds(x, y) && (!BuildAreaApplies() || BuildAreaRules.Contains(x, y, BuildAreaRings(), width, height))
            && !IsTruckRoad(x, y);

        // The crew world's truck road (2026-12-10): the dock's columns south of it stay clear. Looked up once a frame.
        int _roadFrame = -1;
        bool _hasRoad;
        RectInt _roadDock;

        bool IsTruckRoad(int x, int y)
        {
            if (_roadFrame != Time.frameCount)
            {
                _roadFrame = Time.frameCount;
                var crew = CrewService.Instance;
                _hasRoad = Crew.CrewNavHost.IsActive && crew != null && crew.TryGetDockRect(out _roadDock);
            }
            return _hasRoad && Crew.CrewTruckRoute.IsRoadCell(_roadDock, x, y);
        }

        // Each world grows with its own Grid Expansion line; a world without one builds on its whole map.
        static bool BuildAreaApplies()
        {
            var svc = ResearchService.Instance;
            string world = WorldGate.ActiveWorldId();
            return svc != null ? svc.HasBuildAreaLine(world) : BuildAreaRules.AppliesTo(world);
        }

        static int BuildAreaRings()
        {
            var svc = ResearchService.Instance;
            return svc != null ? svc.BuildAreaRingsIn(WorldGate.ActiveWorldId()) : 0;
        }

        // Locked tiles (outside the buildable area) are not drawn at all (P6, owner 2026-12-02: a dimmed ring read as
        // something to use), and neither are fields on them: the map shows only what this world's Grid Expansion
        // research has opened.
        int  _paintedRings = -1;
        bool _paintedApplies;

        // Polled each frame (two compares): the area changes on a Grid Expansion unlock, a load, a prestige or a
        // world switch, and repaints the whole map only then.
        void RepaintIfAreaChanged()
        {
            int  rings   = BuildAreaRings();
            bool applies = BuildAreaApplies();
            if (rings == _paintedRings && applies == _paintedApplies) return;
            _paintedRings = rings; _paintedApplies = applies;
            if (_tiles == null) return;
            for (int x = 0; x < width; x++)
                for (int y = 0; y < height; y++)
                    RestoreCell(x, y);
            FieldGenerator.ShowOnly(IsBuildable);
        }

        /// <summary>
        /// Maps a world-space ground point to the grid cell whose CENTER is nearest.
        /// Tiles are rendered centered at (x*cellSize, z*cellSize) (see BuildGrid), so cell
        /// boundaries fall at (x ± 0.5) * cellSize — this is round-to-nearest, NOT floor.
        /// Plain FloorToInt(world/cellSize) selects the cell a half-tile down-left of the point,
        /// which is the classic "touch is a bit off" placement bug. All screen->cell call sites
        /// must go through this helper so the convention can never diverge again.
        /// </summary>
        public static Vector2Int WorldToCell(Vector3 world, float cellSize) =>
            new(Mathf.FloorToInt(world.x / cellSize + 0.5f),
                Mathf.FloorToInt(world.z / cellSize + 0.5f));

        /// <summary>Lights or clears a tile under the selected building (the only time a building tints its tiles).</summary>
        public void SetTileHighlight(int x, int y, bool highlighted)
        {
            if (!IsInBounds(x, y)) return;
            var key = new Vector2Int(x, y);
            if (highlighted) _selectedCells.Add(key);
            else             _selectedCells.Remove(key);
            RestoreCell(x, y);
        }

        /// <summary>Shows a single-cell ghost. Convenience overload for 1x1 buildings.</summary>
        public void ShowGhost(int x, int y, bool isValid) => ShowGhost(x, y, 1, 1, isValid);

        /// <summary>Shows a ghost footprint of (w x h) cells starting at (x, y). Pass isValid=false for red.</summary>
        public void ShowGhost(int x, int y, int w, int h, bool isValid) => ShowGhost(x, y, w, h, isValid, true);

        /// <summary>
        /// Shows a ghost footprint tinted by power: red when invalid, amber when valid but outside every
        /// linked generator's range (<paramref name="isPowered"/> false), cyan when valid and powered.
        /// </summary>
        public void ShowGhost(int x, int y, int w, int h, bool isValid, bool isPowered)
        {
            foreach (var c in _ghostCells)
            {
                // Keep the power-coverage tint under the old ghost footprint.
                if (_powerCoverageCells.Contains(c)) SetColor(_tiles[c.x, c.y].GetComponent<MeshRenderer>(), PowerCoverageColor);
                else RestoreCell(c.x, c.y);
            }
            _ghostCells.Clear();
            _ghostCell = new(-1, -1);

            var color = !isValid ? ghostInvalidColor : (isPowered ? ghostValidColor : ghostUnpoweredColor);
            for (int dx = 0; dx < w; dx++)
            {
                for (int dy = 0; dy < h; dy++)
                {
                    int cx = x + dx, cy = y + dy;
                    if (!IsInBounds(cx, cy)) continue;
                    SetColor(_tiles[cx, cy].GetComponent<MeshRenderer>(), color);
                    _ghostCells.Add(new Vector2Int(cx, cy));
                }
            }
        }

        /// <summary>Clears all ghost tiles (and any power-coverage preview), restoring cells to normal.</summary>
        public void HideGhost()
        {
            foreach (var c in _ghostCells)
                RestoreCell(c.x, c.y);
            _ghostCells.Clear();
            _ghostCell = new(-1, -1);
            ClearPowerCoverage();
        }

        // ---- Conveyor ghost helpers ----

        /// <summary>
        /// Highlights a single cell with the conveyor-belt ghost colour without disturbing other ghosts.
        /// Call ClearConveyorGhost() to undo all conveyor highlights.
        /// </summary>
        public void AddConveyorGhostCell(int x, int y)
        {
            if (!IsInBounds(x, y)) return;
            SetColor(_tiles[x, y].GetComponent<MeshRenderer>(), ConveyorGhostColor);
            _conveyorGhostCells.Add(new Vector2Int(x, y));
        }

        /// <summary>Clears all conveyor ghost highlights, restoring each cell to its normal colour.</summary>
        public void ClearConveyorGhost()
        {
            ClearBlockingBelts();
            _pulseCell = new(-1, -1);
            foreach (var c in _conveyorGhostCells)
                RestoreCell(c.x, c.y);
            _conveyorGhostCells.Clear();
        }

        /// <summary>
        /// Highlights the cell under the pointer green before the player starts dragging.
        /// Automatically restores the previous hover cell.
        /// </summary>
        public void SetConveyorHoverCell(int x, int y)
        {
            if (_conveyorHoverCell.x >= 0)
                RestoreCell(_conveyorHoverCell.x, _conveyorHoverCell.y);

            _conveyorHoverCell = new(x, y);
            if (IsInBounds(x, y))
                SetColor(_tiles[x, y].GetComponent<MeshRenderer>(), ConveyorEndpointColor);
        }

        /// <summary>Clears the pre-drag hover highlight.</summary>
        public void ClearConveyorHoverCell()
        {
            if (_conveyorHoverCell.x >= 0)
                RestoreCell(_conveyorHoverCell.x, _conveyorHoverCell.y);
            _conveyorHoverCell = new(-1, -1);
        }

        /// <summary>
        /// Paints every node of a traced belt green on top of its orange path (the start, each tapped point
        /// and the end). The painted cells are tracked in _conveyorGhostCells so ClearConveyorGhost always
        /// restores them, including nodes on an existing belt (which the path itself does not ghost).
        /// </summary>
        public void PaintConveyorNodes(IReadOnlyList<Vector2Int> nodes)
        {
            if (nodes == null) return;
            foreach (var n in nodes) PaintEndpoint(n.x, n.y);
        }

        private void PaintEndpoint(int x, int y)
        {
            if (!IsInBounds(x, y)) return;
            SetColor(_tiles[x, y].GetComponent<MeshRenderer>(), ConveyorEndpointColor);
            var cell = new Vector2Int(x, y);
            if (!_conveyorGhostCells.Contains(cell)) _conveyorGhostCells.Add(cell);
        }

        // ---- Chain-continuation pulse and blocking belts (#301a) ----

        /// <summary>
        /// Pulses a conveyor endpoint tile between the endpoint green and white for a moment, so the
        /// player sees where a chain continues from. The cell must already be painted as an endpoint
        /// (PaintConveyorNodes); the pulse stops by itself and when the ghost is cleared.
        /// </summary>
        public void PulseConveyorEndpoint(int x, int y, float seconds = 1.5f)
        {
            if (!IsInBounds(x, y)) return;
            _pulseCell  = new Vector2Int(x, y);
            _pulseUntil = Time.unscaledTime + seconds;
        }

        private void TickConveyorPulse()
        {
            if (_pulseCell.x < 0) return;
            var cell = _pulseCell;
            var tile = IsInBounds(cell.x, cell.y) ? _tiles[cell.x, cell.y] : null;
            if (tile == null || !_conveyorGhostCells.Contains(cell)) { _pulseCell = new(-1, -1); return; }

            bool done = Time.unscaledTime >= _pulseUntil;
            float t   = done ? 0f : 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 10f);
            SetColor(tile.GetComponent<MeshRenderer>(), Color.Lerp(ConveyorEndpointColor, Color.white, t));
            if (done) _pulseCell = new(-1, -1);
        }

        /// <summary>Tints existing belt cells red to show they are in the way of the straight run. Replaces any previous set.</summary>
        public void SetBlockingBelts(IEnumerable<Vector2Int> cells)
        {
            ClearBlockingBelts();
            foreach (var c in cells)
            {
                if (!IsInBounds(c.x, c.y)) continue;
                _blockingBeltCells.Add(c);
                SetColor(_tiles[c.x, c.y].GetComponent<MeshRenderer>(), BlockingBeltColor);
            }
        }

        /// <summary>Removes the blocking-belt tint, restoring each cell.</summary>
        public void ClearBlockingBelts()
        {
            if (_blockingBeltCells.Count == 0) return;
            var cells = new List<Vector2Int>(_blockingBeltCells);
            _blockingBeltCells.Clear();
            foreach (var c in cells) RestoreCell(c.x, c.y);
        }

        // ---- Deconstruct hover ----

        /// <summary>
        /// Highlights a building footprint in danger-red to indicate it will be deconstructed.
        /// Call ClearDeconstructHover() first if a previous highlight is active.
        /// </summary>
        public void SetDeconstructHover(int x, int y, int w = 1, int h = 1)
        {
            for (int dx = 0; dx < w; dx++)
            {
                for (int dy = 0; dy < h; dy++)
                {
                    int cx = x + dx, cy = y + dy;
                    if (!IsInBounds(cx, cy)) continue;
                    SetColor(_tiles[cx, cy].GetComponent<MeshRenderer>(), deconstructHoverColor);
                    _deconstructHoverCells.Add(new Vector2Int(cx, cy));
                }
            }
        }

        /// <summary>Clears the deconstruct hover highlight, restoring each cell to its normal colour.</summary>
        public void ClearDeconstructHover()
        {
            foreach (var c in _deconstructHoverCells)
                RestoreCell(c.x, c.y);
            _deconstructHoverCells.Clear();
        }

        // ---- Field hover ----

        /// <summary>
        /// Highlights the cell under the pointer to indicate an interactable field.
        /// Automatically restores the previous hover cell.
        /// </summary>
        public void SetFieldHoverCell(int x, int y)
        {
            if (_fieldHoverCell.x == x && _fieldHoverCell.y == y) return;
            if (_fieldHoverCell.x >= 0)
                RestoreCell(_fieldHoverCell.x, _fieldHoverCell.y);

            _fieldHoverCell = new(x, y);
            if (IsInBounds(x, y))
            {
                bool isTutorialCell = _tutorialHighlightCells.Contains(new Vector2Int(x, y));
                SetColor(_tiles[x, y].GetComponent<MeshRenderer>(),
                         isTutorialCell ? tutorialHoverColor : fieldHoverColor);
            }
        }

        /// <summary>Clears the field hover highlight, restoring the cell to its normal colour.</summary>
        public void ClearFieldHoverCell()
        {
            if (_fieldHoverCell.x < 0) return;
            RestoreCell(_fieldHoverCell.x, _fieldHoverCell.y);
            _fieldHoverCell = new(-1, -1);
        }

        // ---- Power coverage ----

        /// <summary>
        /// Tints every cell within <paramref name="radius"/> tiles (Euclidean edge-to-edge gap) of the
        /// footprint rect (gridX, gridY, w, h) with the power-coverage colour. Mirrors the connection
        /// test in PowerGridSystem so the highlighted area equals the powered area. Replaces any
        /// previous coverage highlight.
        /// </summary>
        public void ShowPowerCoverage(int gridX, int gridY, int w, int h, float radius)
        {
            ClearPowerCoverage();
            AddCoverageFor(gridX, gridY, w, h, radius);
        }

        /// <summary>
        /// Tints the union of the coverage of every grid-linked node (generators and linked relays; unlinked
        /// nodes power nothing). Clears the previous highlight once first.
        /// </summary>
        public void ShowPowerCoverage(IReadOnlyList<PowerConnectionGraph.PowerNode> nodes)
        {
            ClearPowerCoverage();
            if (nodes == null) return;
            for (int i = 0; i < nodes.Count; i++)
            {
                var n = nodes[i];
                if (!n.IsGridLinked) continue;
                AddCoverageFor(n.AnchorX, n.AnchorY, n.Width, n.Height, n.InfluenceRadius);
            }
        }

        /// <summary>Adds one source's covered tiles to the highlight (skipping tiles already tinted).</summary>
        private void AddCoverageFor(int gridX, int gridY, int w, int h, float radius)
        {
            if (radius <= 0f) return;

            // Circle reach extends ~radius + half-footprint past the near edge, plus a cell of slack for
            // partial-overlap tiles — widen the scan so no covered tile is missed.
            int rad  = Mathf.CeilToInt(radius) + Mathf.Max(w, h) + 1;
            int maxX = gridX + w - 1;
            int maxY = gridY + h - 1;
            for (int cx = gridX - rad; cx <= maxX + rad; cx++)
            for (int cy = gridY - rad; cy <= maxY + rad; cy++)
            {
                if (!IsInBounds(cx, cy)) continue;
                // Single-cell tile (cx,cy) vs the source footprint — shared with PowerGridSystem/BuildingVisualizer.
                if (!PowerCoverageMath.FootprintWithinRadius(gridX, gridY, maxX, maxY, cx, cy, cx, cy, radius)) continue;
                var cell = new Vector2Int(cx, cy);
                if (_powerCoverageCells.Contains(cell)) continue;
                SetColor(_tiles[cx, cy].GetComponent<MeshRenderer>(), PowerCoverageColor);
                _powerCoverageCells.Add(cell);
            }
        }

        /// <summary>Clears the power-coverage highlight, restoring each cell to its normal colour.</summary>
        public void ClearPowerCoverage()
        {
            foreach (var c in _powerCoverageCells)
                RestoreCell(c.x, c.y);
            _powerCoverageCells.Clear();
        }

        // ---- Field tile colour ----

        /// <summary>How far the field tile is tinted from the base tile colour toward the field
        /// colour (0 = plain tile, 1 = full field colour). Kept low so the wire-mesh overlay is the
        /// dominant visual and the tile only hints at the field type.</summary>
        private const float FieldTileTintStrength = 0.22f;

        /// <summary>
        /// Paints a cell with a muted hint of the field's identity colour.
        /// This sits below tutorial and ghost layers in RestoreCell priority.
        /// </summary>
        public void SetFieldTileColor(int x, int y, Color color)
        {
            if (!IsInBounds(x, y)) return;
            _fieldTileColors[new Vector2Int(x, y)] = color;   // store RAW; tint+lerp applied in RestoreCell
            RestoreCell(x, y);
        }

        public void ClearFieldTileColor(int x, int y)
        {
            if (_fieldTileColors.Remove(new Vector2Int(x, y)))
                RestoreCell(x, y);
        }

        // ---- Tutorial highlight ----

        /// <summary>
        /// Highlights a rect of cells amber/gold to draw attention during a tutorial step.
        /// Replaces any previously active tutorial highlight. Defaults to 1×1 for fields.
        /// </summary>
        public void SetTutorialHighlightRect(int x, int y, int w = 1, int h = 1)
        {
            ClearTutorialHighlightCell();
            for (int dx = 0; dx < w; dx++)
            for (int dy = 0; dy < h; dy++)
            {
                int cx = x + dx, cy = y + dy;
                if (!IsInBounds(cx, cy)) continue;
                SetColor(_tiles[cx, cy].GetComponent<MeshRenderer>(), tutorialHighlightColor);
                _tutorialHighlightCells.Add(new Vector2Int(cx, cy));
            }
        }

        /// <summary>
        /// Adds a rect to the active tutorial highlight without clearing it (e.g. a belt's start and
        /// end tiles, #202).
        /// </summary>
        public void AddTutorialHighlightRect(int x, int y, int w = 1, int h = 1)
        {
            for (int dx = 0; dx < w; dx++)
            for (int dy = 0; dy < h; dy++)
            {
                int cx = x + dx, cy = y + dy;
                if (!IsInBounds(cx, cy)) continue;
                SetColor(_tiles[cx, cy].GetComponent<MeshRenderer>(), tutorialHighlightColor);
                _tutorialHighlightCells.Add(new Vector2Int(cx, cy));
            }
        }

        /// <summary>Clears all tutorial highlight cells, restoring each to its normal colour.</summary>
        public void ClearTutorialHighlightCell()
        {
            // Emptied first: RestoreCell paints a cell still in the set amber again.
            var cells = new List<Vector2Int>(_tutorialHighlightCells);
            _tutorialHighlightCells.Clear();
            foreach (var c in cells)
                RestoreCell(c.x, c.y);
        }

        // ---- Helpers ----

        private void RestoreCell(int x, int y)
        {
            if (!IsInBounds(x, y)) return;
            var tile = _tiles[x, y];
            if (tile == null) return;   // already destroyed (e.g. during scene shutdown)

            var key = new Vector2Int(x, y);
            var mr  = tile.GetComponent<MeshRenderer>();
            bool open = IsBuildable(x, y);
            mr.enabled = open;          // locked tiles are hidden, not dimmed
            if (!open) return;
            Color color;
            if (_tutorialHighlightCells.Contains(key))
                color = tutorialHighlightColor;
            else if (_blockingBeltCells.Contains(key))
                color = BlockingBeltColor;
            else if (_selectedCells.Contains(key))
                color = occupiedColor;
            else if (_fieldTileColors.TryGetValue(key, out var fieldColorRaw))
                color = Color.Lerp(tileColor, fieldColorRaw * _worldFieldTint, FieldTileTintStrength);
            else
                color = tileColor;
            SetColor(mr, color);
        }

        private static void SetColor(MeshRenderer mr, Color color)
        {
            // Route through PresenceReceiver so the presence ripple is preserved on top
            var pr = mr.GetComponent<PresenceReceiver>();
            if (pr != null) { pr.SetBaseColor(color); return; }

            // Fallback for any renderer without a PresenceReceiver (shouldn't happen in practice)
            var mpb = new MaterialPropertyBlock();
            mpb.SetColor("_BaseColor", color);
            mr.SetPropertyBlock(mpb);
        }
    }
}
