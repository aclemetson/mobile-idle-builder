using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Syncs ECS conveyor data to visual GameObjects.
    ///
    /// Each cell is a flat ribbon (<see cref="ConveyorFlowMeshBuilder"/>) shaded by the
    /// <c>MobileIdleBuilder/ConveyorField</c> shader: a quantum field lattice drawn over the floor tile,
    /// whose wave packets roll toward the exit edge at item speed (the global <c>_BeltPhase</c>, advanced
    /// here) — so the flow direction reads from the packets carrying the particles, with no arrows.
    /// Straight, bend and 2-3 input merge-junction shapes are all built from the same ribbon primitive.
    ///
    /// Item visuals float on the belt, interpolating between a segment's entry and exit edge by each
    /// ConveyorItem.Progress (several items per tile). Particles, elements and isotopes are animated 3D objects
    /// (<see cref="BeltItemVisuals"/>), turned per their <see cref="BeltItemVisuals.Facing"/>; every other item is
    /// its icon tile, billboarded to the camera.
    /// Visuals are pooled per item id.
    ///
    /// Call RefreshAll() after placing/removing segments (links may have changed across the whole
    /// graph). Item visuals update every frame in Update().
    /// </summary>
    public class ConveyorVisualizer : MonoBehaviour
    {
        [SerializeField] private GridRenderer gridRenderer;

        private EntityQuery _segmentQuery;
        private EntityQuery _itemQuery;
        private EntityQuery _portQuery;
        private bool        _queriesReady;

        // Tail tiles drawn exiting toward the input they actually feed, when that differs from their
        // stored ExitDir (#223). Keyed by cell; read by the item animation so items glide into the
        // building instead of straight past it. Rebuilt with the belts.
        private readonly Dictionary<(int, int), int> _tailVisualExit = new();
        private int _deliveryLogVersion = -1;

        private readonly Dictionary<(int, int), GameObject> _spawnedBelts = new();
        private readonly Dictionary<(int, int), GameObject> _storageWater = new();   // water drawn under Storage tiles
        private readonly HashSet<(int, int)>                _segmentCells = new();   // scratch for Refresh
        private readonly Dictionary<(Entity, int), GameObject> _itemSpheres = new();
        private readonly Dictionary<(Entity, int), int>       _itemSpriteIds = new();   // which item each visual shows
        private readonly Dictionary<GameObject, Vector3>      _baseScale     = new();   // each visual's own size, before stream-stack scaling
        private readonly Dictionary<GameObject, int>          _stackShown    = new();   // the stack size each visual's glow shows (pooled ones keep it)

        // Item visuals are pooled per item id instead of destroyed: a slot changes item every time the
        // item at the front of a belt leaves, and the 3D particles cost more to build than a quad.
        private const int MaxPooledPerItem = 64;
        private readonly Dictionary<int, Stack<GameObject>> _itemPool = new();
        // Colour-blind mode (p3): the symbol label on each item visual, placed every frame (ItemLabels).
        private readonly Dictionary<GameObject, Transform> _labels = new();
        // Item ids drawn as 3D visuals (BeltItemVisuals) and how each is turned; anything else is a billboarded tile.
        private readonly Dictionary<int, BeltItemVisuals.Facing> _particleFacing = new();
        // Per-frame scratch, reused so Update allocates nothing.
        private readonly HashSet<(Entity, int)> _seenSlots  = new();
        private readonly List<(Entity, int)>    _staleSlots = new();
        // Redraw scratch (belt placed/removed/relinked), reused so a redraw allocates no collections (#278).
        private readonly Dictionary<(int, int), int>       _exitMap    = new();
        private readonly Dictionary<(int, int, int), bool> _inputPorts = new();
        private readonly HashSet<(int, int)>               _beltCells  = new();
        private readonly List<int>                         _inbound    = new(4);
        // Per tile, a mask of the sides a building's output feeds it from (drawn as junction arms). In stream worlds
        // only a Spring or a Storage counts: other buildings drop from the bank.
        private readonly Dictionary<(int, int), int> _sourceSides = new();
        private readonly Dictionary<(int, int), int>       _splitMasks = new();   // belt splits: cell -> output mask
        private readonly List<int>                         _forkExits  = new(3);
        // Overpasses (BeltBridge): ramp-up cell -> (span direction, length in tiles); ramp-down cell -> span direction.
        private readonly Dictionary<(int, int), (int dir, int len)> _rampUps   = new();
        private readonly Dictionary<(int, int), int>                _rampDowns = new();
        private Material _girderMaterial;
        private static readonly Color GirderColor = new(0.30f, 0.38f, 0.52f, 1f);
        private readonly bool[] _feeds = new bool[4];
        private readonly bool[] _sinks = new bool[4];
        // One property block for every visual made here; SetPropertyBlock copies it, so reuse is safe.
        private static MaterialPropertyBlock s_mpb;

        // Red "not connected" seam markers: a belt whose forward output is blocked (drawn up to
        // but not merged with) points at a neighbour that also has a belt — they look aligned but
        // items do not flow across. Rebuilt in RefreshAll alongside the belts.
        private readonly List<GameObject> _gapMarkers = new();
        // Seams the belt being drawn would leave (#208), shown before it is confirmed.
        private readonly List<GameObject> _previewGapMarkers = new();
        private Material _gapMaterial;
        private bool     _ownsGapMaterial;
        private static readonly Color GapColor = new Color(0.95f, 0.25f, 0.20f);

        // Transient single-cell placement preview (not tracked in _spawnedBelts so it never
        // collides with the real Refresh map). Lives only while a single candidate is pending.
        private GameObject _previewBelt;

        // Shared belt material (created from the custom shader once; falls back to the opaque primitive
        // material if the shader is missing so belts never render magenta).
        private Material _flowMaterial;
        private bool     _ownsFlowMaterial;
        private Camera   _cam;

        // Warm white (chosen 2026-11-14): contrasts with every world's dark, cool tiles and with the particles.
        private static readonly Color BeltLineColor = new Color(1.00f, 0.95f, 0.84f);
        private static readonly Color BeltGlowColor = new Color(1.00f, 0.70f, 0.42f);

        // The field lattice's wave packets travel with the items: _BeltPhase advances in cells at the same
        // rate ConveyorSystem advances ConveyorItem.Progress (dt * ConveyorSpeedMult / TransportTime, and
        // every segment's TransportTime is 1). Wrapped at a whole number so the shader pattern is unchanged.
        internal static readonly int BeltPhaseId = Shader.PropertyToID("_BeltPhase");
        private const float BeltPhaseWrap = 64f;
        private EntityQuery _effectsQuery;
        private EntityQuery _clockQuery;
        private float       _beltPhase;

        /// <summary>The next belt phase: <paramref name="phase"/> advanced by <paramref name="speedCellsPerSecond"/> * dt, wrapped.</summary>
        internal static float AdvanceBeltPhase(float phase, float dt, float speedCellsPerSecond)
        {
            if (speedCellsPerSecond <= 0f) speedCellsPerSecond = 1f;   // same fallback as ConveyorSystem
            return Mathf.Repeat(phase + dt * speedCellsPerSecond, BeltPhaseWrap);
        }

        // ----------------------------------------------------------------
        // Unity lifecycle
        // ----------------------------------------------------------------

        void OnEnable()
        {
            TournamentCosmetics.Changed += ApplyBeltTheme;
            SettingsService.AccessibilityChanged += OnAccessibilityChanged;
            _labelsShown = ColorBlindPalette.Enabled;
        }

        void OnDisable()
        {
            TournamentCosmetics.Changed -= ApplyBeltTheme;
            SettingsService.AccessibilityChanged -= OnAccessibilityChanged;
        }

        // Colour-blind mode changes item colours and labels: drop every item visual (shown and pooled) so the next
        // frame builds them again in the new look. Other accessibility changes leave the belts alone.
        private bool _labelsShown;

        private void OnAccessibilityChanged(SettingsData s)
        {
            if (s == null || s.colorBlindMode == _labelsShown) return;
            _labelsShown = s.colorBlindMode;
            DropItemVisuals();
        }

        internal void DropItemVisuals()
        {
            foreach (var go in _itemSpheres.Values) if (go) Destroy(go);
            foreach (var stack in _itemPool.Values)
                foreach (var go in stack) if (go) Destroy(go);
            _itemSpheres.Clear();
            _itemSpriteIds.Clear();
            _itemPool.Clear();
            _baseScale.Clear();
            _stackShown.Clear();
            _labels.Clear();
        }

        /// <summary>
        /// The belt lattice's colours: the equipped belt theme (#500, bought with Strings) or the default warm
        /// white. Rewritten on the shared material whenever the theme changes; streams keep their water colours.
        /// </summary>
        void ApplyBeltTheme()
        {
            if (_flowMaterial == null || !_ownsFlowMaterial) return;
            var theme = TournamentCosmetics.BeltColors(SaveManager.Instance?.Current);
            _flowMaterial.SetColor("_LineColor", theme?.line ?? BeltLineColor);
            _flowMaterial.SetColor("_GlowColor", theme?.glow ?? BeltGlowColor);
        }

        void Start()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null) return;

            _segmentQuery = world.EntityManager.CreateEntityQuery(
                ComponentType.ReadOnly<ConveyorSegmentData>(),
                ComponentType.ReadOnly<GridPosition>()
            );
            _itemQuery = world.EntityManager.CreateEntityQuery(
                ComponentType.ReadOnly<ConveyorSegmentData>(),
                ComponentType.ReadOnly<ConveyorItem>()
            );
            _portQuery = world.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<PlacedPortData>());
            _effectsQuery = world.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<ResearchEffects>());
            _clockQuery   = world.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<FactoryClock>());
            BeltIntakeLog.Clear();   // anything logged before the first visual pass has no visual to hand over
            _queriesReady = true;
        }

        void OnDestroy()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            if (world != null && world.IsCreated && _queriesReady)
            {
                _segmentQuery.Dispose();
                _itemQuery.Dispose();
                _portQuery.Dispose();
                _effectsQuery.Dispose();
                _clockQuery.Dispose();
            }

            foreach (var go in _spawnedBelts.Values) DestroyBelt(go);
            foreach (var go in _storageWater.Values) DestroyBelt(go);
            _storageWater.Clear();
            foreach (var go in _itemSpheres.Values)  if (go) Destroy(go);
            foreach (var stack in _itemPool.Values)
                foreach (var go in stack) if (go) Destroy(go);
            _itemPool.Clear();
            _baseScale.Clear();
            _stackShown.Clear();
            _labels.Clear();
            TailDeliveryLog.Clear();   // scene reload (e.g. prestige): the next layout starts fresh
            BeltIntakeLog.Clear();
            BeltOutflowLog.Clear();
            _spawnedBelts.Clear();
            _itemSpheres.Clear();
            _itemSpriteIds.Clear();
            ClearGapMarkers();
            ClearSinglePreview();
            ClearPreviewSeams();

            if (_ownsFlowMaterial && _flowMaterial != null) Destroy(_flowMaterial);
            if (_streamMaterial != null) Destroy(_streamMaterial);
            if (_ownsGapMaterial && _gapMaterial != null) Destroy(_gapMaterial);
            if (_girderMaterial != null) Destroy(_girderMaterial);
        }

        // ----------------------------------------------------------------
        // Single-cell placement preview
        // ----------------------------------------------------------------

        /// <summary>
        /// Shows a transient flow-ribbon preview at (x, y) facing <paramref name="dir"/>, so the
        /// player can see (and rotate) a single conveyor's orientation before confirming it.
        /// Call ClearSinglePreview() to remove.
        /// </summary>
        public void ShowSinglePreview(int x, int y, int dir)
        {
            ClearSinglePreview();
            _previewBelt = SpawnBeltTrack(x, y, dir, dir, null, gridRenderer.CellSize);
        }

        private readonly List<GameObject> _pathPreview = new();

        /// <summary>
        /// Draws a traced route as real belt pieces, turning at its corners, over the route tint until ✓ or
        /// cancel (owner 2026-12-28). Cells <paramref name="skip"/> returns true for (belts already there) keep
        /// their own look. Call <see cref="ClearPathPreview"/> to remove.
        /// </summary>
        public void ShowPathPreview(IReadOnlyList<Vector2Int> path, System.Func<Vector2Int, bool> skip)
        {
            ClearPathPreview();
            if (path == null || gridRenderer == null) return;
            float cs = gridRenderer.CellSize;
            foreach (var (cell, entry, exit) in PreviewPieces(path))
            {
                if (skip != null && skip(cell)) continue;
                _pathPreview.Add(SpawnBeltTrack(cell.x, cell.y, entry, exit, null, cs));
            }
        }

        /// <summary>Removes the route preview, if any.</summary>
        public void ClearPathPreview()
        {
            foreach (var go in _pathPreview) DestroyBelt(go);
            _pathPreview.Clear();
        }

        /// <summary>Number of belt pieces in the route preview (tests).</summary>
        internal int PathPreviewCount => _pathPreview.Count;

        /// <summary>
        /// Each route cell with the way items enter and leave it: the step from the cell before and the step to
        /// the cell after (the ends go straight). A route shorter than two cells has no pieces; a repeated cell
        /// is drawn once.
        /// </summary>
        internal static List<(Vector2Int cell, int entry, int exit)> PreviewPieces(IReadOnlyList<Vector2Int> path)
        {
            var pieces = new List<(Vector2Int, int, int)>();
            if (path == null) return pieces;
            var cells = new List<Vector2Int>(path.Count);
            foreach (var c in path)
                if (cells.Count == 0 || cells[^1] != c) cells.Add(c);
            if (cells.Count < 2) return pieces;
            for (int i = 0; i < cells.Count; i++)
            {
                int exit  = i + 1 < cells.Count ? Step(cells[i], cells[i + 1]) : Step(cells[i - 1], cells[i]);
                int entry = i > 0               ? Step(cells[i - 1], cells[i]) : exit;
                pieces.Add((cells[i], entry, exit));
            }
            return pieces;

            static int Step(Vector2Int a, Vector2Int b) =>
                ConveyorTopology.DirBetween(new int2(a.x, a.y), new int2(b.x, b.y));
        }

        /// <summary>Removes the single-cell placement preview, if any.</summary>
        public void ClearSinglePreview()
        {
            if (_previewBelt != null) DestroyBelt(_previewBelt);
            _previewBelt = null;
        }

        // ----------------------------------------------------------------
        // Update — item sphere animation
        // ----------------------------------------------------------------

        /// <summary>True when a segment's visual was made for a different item than the one now on it (#334).</summary>
        internal static bool VisualIsStale<TSlot>(IReadOnlyDictionary<TSlot, int> shownIds, TSlot slot, int itemId) =>
            !shownIds.TryGetValue(slot, out int shown) || shown != itemId;

        void Update()
        {
            if (!_queriesReady) return;
            UpdateBeltPhase();
            RedrawTailsIfDeliveryChanged();
            ProcessIntakes();
            ProcessTransfers();   // the tick hands items on after it delivers and before it pulls: replay in that order
            ProcessOutflows();
            if (_itemQuery.IsEmpty)
            {
                // No belts left: drop any item visuals still showing.
                if (_itemSpheres.Count > 0)
                {
                    foreach (var kvp in _itemSpheres)
                        ReleaseItemVisual(_itemSpriteIds.TryGetValue(kvp.Key, out int id) ? id : -1, kvp.Value);
                    _itemSpheres.Clear();
                    _itemSpriteIds.Clear();
                }
                return;
            }

            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated) return;

            var em       = world.EntityManager;
            var entities = _itemQuery.ToEntityArray(Allocator.Temp);
            float cs     = gridRenderer.CellSize;

            // Track which item slots (segment, index in its buffer) we saw this frame to detect removals.
            // A slot's visual follows whichever item sits in it; position is recomputed every frame.
            var seen = _seenSlots;
            seen.Clear();
            if (_cam == null) _cam = Camera.main;
            var animator = ItemIntakeAnimator.Instance;

            for (int i = 0; i < entities.Length; i++)
            {
                var e     = entities[i];
                var seg   = em.GetComponentData<ConveyorSegmentData>(e);
                var items = em.GetBuffer<ConveyorItem>(e, isReadOnly: true);

                Vector3 cellCenter = new Vector3(seg.Cell.x * cs, 0f, seg.Cell.y * cs);
                int     inEdge     = OppositeDir(seg.EntryDir);
                int     beltExit   = _tailVisualExit.TryGetValue((seg.Cell.x, seg.Cell.y), out int ve) ? ve : seg.ExitDir;
                bool    isSplit    = em.HasComponent<BeltSplit>(e);
                bool    isRampUp   = _rampUps.TryGetValue((seg.Cell.x, seg.Cell.y), out var rampUp);
                bool    isRampDown = _rampDowns.TryGetValue((seg.Cell.x, seg.Cell.y), out int downDir);

                for (int k = 0; k < items.Length; k++)
                {
                    var item = items[k];
                    var slot = (e, k);
                    seen.Add(slot);

                    // The visual must follow the item, not the slot: items move between slots (#334).
                    if (_itemSpheres.TryGetValue(slot, out var sphere) && VisualIsStale(_itemSpriteIds, slot, item.ItemID))
                    {
                        ReleaseItemVisual(_itemSpriteIds[slot], sphere);
                        _itemSpheres.Remove(slot);
                        sphere = null;
                    }
                    if (sphere == null)
                    {
                        sphere = AcquireItemVisual(item.ItemID);
                        _itemSpheres[slot]   = sphere;
                        _itemSpriteIds[slot] = item.ItemID;
                    }

                    // Follow the belt's own centreline (round the arc on a corner) edge to edge. On a merge, each item
                    // rides the arm it came in on, so side items curve onto the belt. No inset: the tick carries an
                    // item's overshoot into the next tile, so drawing progress 1 at this edge and 0 at the next one's
                    // keeps it moving smoothly; an inset (it was 5% each side) skipped a tenth of a tile at every edge.
                    int   entry   = item.EntryEdgeOr(inEdge);
                    int   exitDir = isSplit ? item.ExitEdgeOr(beltExit) : beltExit;   // a split's item heads for its branch
                    float t       = BeltDrawT(item.Progress);
                    bool  onDeck  = false;
                    Vector3 local;
                    float   lift;
                    if (isRampUp)
                    {
                        // An overpass: up the ramp tile, then along the deck to the ramp down.
                        float s = Mathf.Clamp01(item.Progress) * rampUp.len;
                        onDeck  = s >= 1f;
                        local   = onDeck ? ConveyorFlowMeshBuilder.Dir(rampUp.dir) * cs * (s - 0.5f)
                                         : ConveyorFlowMeshBuilder.CenterlinePoint(cs, entry, rampUp.dir, s);
                        // Lifted by distance along the ramp's own path, so items ride a turning ramp smoothly (#813).
                        lift    = onDeck ? OverpassRules.DeckHeight : ConveyorFlowMeshBuilder.RampLiftAlong(s, true);
                        t       = Mathf.Min(s, 0.98f);
                        exitDir = rampUp.dir;
                    }
                    else
                    {
                        local = ConveyorFlowMeshBuilder.CenterlinePoint(cs, entry, exitDir, t);
                        // Down the ramp along the item's own path; an item joining from the side stays on the ground.
                        lift  = isRampDown && entry == OppositeDir(downDir) ? ConveyorFlowMeshBuilder.RampLiftAlong(t, false) : 0f;
                    }
                    Vector3 pos = cellCenter + local;
                    pos.y       = 0.3f + lift;
                    sphere.transform.localPosition = pos;

                    // A stream stack (Chemistry) glows in its stack colour and draws a little bigger (x1.32 at five).
                    // Recorded when the visual was made (RememberBaseScale), never read back from a scale an animation set.
                    var baseScale = BaseScaleOf(sphere);
                    sphere.transform.localScale = baseScale * StreamStackRules.VisualScale(item.Quantity);
                    ShowStack(sphere, item.Quantity, baseScale.x);

                    // Just left a building: it grows out of the building's centre to its place on the belt.
                    if (animator != null && animator.Emerging(sphere, out var emergeFrom, out float grow, out float along))
                    {
                        sphere.transform.localPosition = Vector3.Lerp(emergeFrom, pos, along);
                        sphere.transform.localScale   *= grow;
                    }

                    // Tiles and atoms face the camera so they stay readable as it orbits; a comet tail or wave
                    // packet points along the belt (round on corners too); round particles are left alone.
                    var facing = _particleFacing.TryGetValue(item.ItemID, out var f) ? f : BeltItemVisuals.Facing.Camera;
                    if (facing == BeltItemVisuals.Facing.Camera && _cam != null)
                        sphere.transform.rotation =
                            Quaternion.LookRotation(sphere.transform.position - _cam.transform.position, Vector3.up);
                    else if (facing == BeltItemVisuals.Facing.AlongBelt)
                    {
                        Vector3 dir = onDeck ? ConveyorFlowMeshBuilder.Dir(exitDir)
                                    : ConveyorFlowMeshBuilder.CenterlinePoint(cs, entry, exitDir, Mathf.Min(1f, t + 0.02f))
                                    - ConveyorFlowMeshBuilder.CenterlinePoint(cs, entry, exitDir, Mathf.Max(0f, t - 0.02f));
                        dir.y = 0f;
                        if (dir.sqrMagnitude > 1e-8f) sphere.transform.localRotation = Quaternion.LookRotation(dir, Vector3.up);
                    }

                    if (_labels.Count > 0 && _labels.TryGetValue(sphere, out var label))
                        ItemLabels.PlaceBeltLabel(label, sphere.transform.position, cs, _cam != null ? _cam.transform : null);
                }
            }

            entities.Dispose();

            // Remove visuals for slots that no longer hold an item
            var toRemove = _staleSlots;
            toRemove.Clear();
            foreach (var kvp in _itemSpheres)
            {
                if (!seen.Contains(kvp.Key))
                {
                    ReleaseItemVisual(_itemSpriteIds.TryGetValue(kvp.Key, out int id) ? id : -1, kvp.Value);
                    toRemove.Add(kvp.Key);
                }
            }
            foreach (var slot in toRemove) { _itemSpheres.Remove(slot); _itemSpriteIds.Remove(slot); }
        }

        // ----------------------------------------------------------------
        // Intakes: an item that went into a building keeps its own visual, handed to ItemIntakeAnimator
        // ----------------------------------------------------------------

        private readonly List<BeltTick.Intake> _intakes = new();

        // Runs before the slot pass, so each removed item's visual is still where it was last drawn. Each intake
        // mirrors the tick's RemoveAt: its slot's visual leaves, and the visuals behind it move up one slot, so they
        // keep following their own items instead of popping.
        private void ProcessIntakes()
        {
            if (BeltIntakeLog.Count == 0) return;
            BeltIntakeLog.Drain(_intakes);
            var animator = ItemIntakeAnimator.Instance;
            for (int i = 0; i < _intakes.Count; i++)
            {
                var it   = _intakes[i];
                // Part of a stack taken (#829): the rest stays on the tile, so its visual stays too; the intake plays
                // without carrying it.
                if (it.Stays != 0)
                {
                    if (animator != null) animator.Launch(this, null, it);
                    continue;
                }
                var slot = (it.Segment, it.Index);
                GameObject go = null;
                if (_itemSpheres.TryGetValue(slot, out var shown))
                {
                    int shownId = _itemSpriteIds.TryGetValue(slot, out int id) ? id : -1;
                    _itemSpheres.Remove(slot);
                    _itemSpriteIds.Remove(slot);
                    if (shownId == it.ItemID) go = shown;
                    else ReleaseItemVisual(shownId, shown);
                }
                ShiftSlotsDown(_itemSpheres, it.Segment, it.Index);
                ShiftSlotsDown(_itemSpriteIds, it.Segment, it.Index);

                if (animator != null && animator.Launch(this, go, it)) continue;
                if (go != null) ReleaseIntakeVisual(it.ItemID, go);
            }
            _intakes.Clear();
        }

        /// <summary>Where along a tile's centreline (0 entry edge .. 1 exit edge) an item at <paramref name="progress"/> is drawn.</summary>
        internal static float BeltDrawT(float progress) => Mathf.Clamp01(progress);

        private readonly List<BeltTick.Transfer> _transfers = new();

        // Runs after the intakes and before the outflows, as the tick does. Each transfer mirrors the tick's Add at the
        // next tile's rear and RemoveAt(0) here: the item's own visual goes with it, and the visuals behind it move up a
        // slot, so every visual stays on its item for the whole trip instead of being swapped at each tile edge.
        private void ProcessTransfers()
        {
            if (BeltTransferLog.Count == 0) return;
            BeltTransferLog.Drain(_transfers);
            for (int i = 0; i < _transfers.Count; i++)
            {
                var tr = _transfers[i];
                var (go, shownId) = TakeFront(_itemSpheres, _itemSpriteIds, tr.From);
                if (go == null) continue;
                // Not the item that moved (a missed log line): let the slot pass give it a fresh visual instead.
                if (shownId != tr.ItemID || _itemSpheres.ContainsKey((tr.To, tr.ToIndex)))
                {
                    ReleaseItemVisual(shownId, go);
                    continue;
                }
                _itemSpheres[(tr.To, tr.ToIndex)]   = go;
                _itemSpriteIds[(tr.To, tr.ToIndex)] = shownId;
            }
            _transfers.Clear();
        }

        /// <summary>
        /// Takes the front slot (index 0) of <paramref name="from"/> out of both maps and moves the slots behind it up one,
        /// as the tick's RemoveAt(0) moved the items. Returns what was in that slot (null, -1 when nothing was shown),
        /// for the caller to put on the item's new tile.
        /// </summary>
        internal static (T value, int id) TakeFront<T>(Dictionary<(Entity, int), T> visuals, Dictionary<(Entity, int), int> ids,
                                                      Entity from) where T : class
        {
            visuals.Remove((from, 0), out var value);
            int id = ids.Remove((from, 0), out int shown) ? shown : -1;
            ShiftSlotsDown(visuals, from, 0);
            ShiftSlotsDown(ids, from, 0);
            return (value, id);
        }

        private readonly List<BeltTick.Emission> _outflows = new();

        // Runs after the intakes (the tick takes items before it adds any) and before the slot pass. Each emission
        // mirrors the tick's Add/Insert: the visuals from its slot on move up one, so a bank drop mid-stream doesn't
        // make the items behind it swap looks; the new item gets its own visual, which grows out of the building.
        private void ProcessOutflows()
        {
            if (BeltOutflowLog.Count == 0) return;
            BeltOutflowLog.Drain(_outflows);
            var animator = ItemIntakeAnimator.Instance;
            for (int i = 0; i < _outflows.Count; i++)
            {
                var em   = _outflows[i];
                var slot = (em.Segment, em.Index);
                ShiftSlotsUp(_itemSpheres, em.Segment, em.Index);
                ShiftSlotsUp(_itemSpriteIds, em.Segment, em.Index);
                if (animator == null) continue;   // the slot pass gives it a plain visual

                var go = AcquireItemVisual(em.ItemID);
                if (go == null) continue;
                _itemSpheres[slot]   = go;
                _itemSpriteIds[slot] = em.ItemID;
                animator.LaunchOut(this, go, em);
            }
            _outflows.Clear();
        }

        /// <summary>
        /// Before an item is inserted at <paramref name="index"/> in <paramref name="segment"/>'s buffer, moves the keys
        /// of that slot and the slots behind it up by one, as Insert moves the items, leaving <paramref name="index"/> free.
        /// </summary>
        internal static void ShiftSlotsUp<T>(Dictionary<(Entity, int), T> map, Entity segment, int index)
        {
            int end = index;
            while (map.ContainsKey((segment, end))) end++;
            for (int k = end - 1; k >= index; k--)
            {
                map[(segment, k + 1)] = map[(segment, k)];
                map.Remove((segment, k));
            }
        }

        /// <summary>
        /// After the item at <paramref name="removedIndex"/> left <paramref name="segment"/>'s buffer, moves the keys of
        /// the slots behind it down by one, as RemoveAt moved the items. Slots are contiguous (the visual pass fills
        /// every index), so it stops at the first gap.
        /// </summary>
        internal static void ShiftSlotsDown<T>(Dictionary<(Entity, int), T> map, Entity segment, int removedIndex)
        {
            for (int k = removedIndex + 1; map.Remove((segment, k), out var value); k++)
                map[(segment, k - 1)] = value;
        }

        /// <summary>The size <paramref name="go"/> is drawn at on a belt (before stream-stack scaling).</summary>
        internal Vector3 BaseScaleOf(GameObject go) =>
            go != null && _baseScale.TryGetValue(go, out var s) ? s : (go != null ? go.transform.localScale : Vector3.one);

        // The glow is looked up by name under the visual, so it is only touched when the stack size changes.
        private void ShowStack(GameObject go, int quantity, float rootScale)
        {
            if (_stackShown.TryGetValue(go, out int shown) && shown == quantity) return;
            _stackShown[go] = quantity;
            BeltItemVisuals.SetStackAura(go, quantity, rootScale);
        }

        /// <summary>Returns an item visual that played an intake: its belt size back, then into the pool.</summary>
        internal void ReleaseIntakeVisual(int itemId, GameObject go)
        {
            if (go == null) return;
            go.transform.localScale = BaseScaleOf(go);
            ShowStack(go, 1, go.transform.localScale.x);
            ReleaseItemVisual(itemId, go);
        }

        /// <summary>The parent every item visual is drawn under (the grid).</summary>
        internal Transform ItemParent => gridRenderer != null ? gridRenderer.transform : transform;

        internal float CellSize => gridRenderer != null ? gridRenderer.CellSize : 1f;

        /// <summary>Advances the global <c>_BeltPhase</c> at the current conveyor speed (see <see cref="BeltPhaseId"/>).</summary>
        private void UpdateBeltPhase()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            float speed = 1f;
            if (world != null && world.IsCreated && !_effectsQuery.IsEmpty)
                speed = _effectsQuery.GetSingleton<ResearchEffects>().ConveyorSpeedMult;
            // Speed burst: belts run on the factory clock, so the lattice scrolls with the items.
            if (world != null && world.IsCreated && !_clockQuery.IsEmpty)
                speed *= FactoryClock.Sanitize(_clockQuery.GetSingleton<FactoryClock>().Rate);
            _beltPhase = AdvanceBeltPhase(_beltPhase, Time.deltaTime, speed);
            Shader.SetGlobalFloat(BeltPhaseId, _beltPhase);
        }

        // ----------------------------------------------------------------
        // Item visual pool
        // ----------------------------------------------------------------

        /// <summary>
        /// A visual for <paramref name="itemId"/>, from the pool when one is free. Prefers an animated 3D
        /// particle (<see cref="BeltItemVisuals"/>), then the item's tile sprite as a billboard, then a
        /// colour-coded sphere (e.g. in tests without an ItemDatabase).
        /// </summary>
        internal GameObject AcquireItemVisual(int itemId)
        {
            if (_itemPool.TryGetValue(itemId, out var stack))
            {
                while (stack.Count > 0)
                {
                    var pooled = stack.Pop();
                    if (pooled == null) continue;
                    pooled.SetActive(true);
                    return pooled;
                }
            }

            var so = ItemDatabase.Instance != null ? ItemDatabase.Instance.Get(itemId) : null;
            GameObject visual;
            var particle = so != null ? BeltItemVisuals.TryCreate(so, gridRenderer.transform) : null;
            if (particle != null)
            {
                _particleFacing[itemId] = BeltItemVisuals.FacingOf(so);
                visual = particle;
            }
            else
            {
                var icon = so != null ? so.icon : null;
                visual = (icon != null && icon.texture != null)
                    ? CreateItemTile(gridRenderer.transform, icon.texture)
                    : CreateItemSphere(gridRenderer.transform, itemId);
            }
            if (ColorBlindPalette.Enabled && so != null)
            {
                var label = ItemLabels.AttachBelt(visual, so.symbol);
                if (label != null) _labels[visual] = label;
            }
            return RememberBaseScale(visual);
        }

        /// <summary>
        /// Records <paramref name="visual"/>'s belt size the moment it is made. It must come before anything changes the
        /// scale: an item dropped by a building is zeroed at once to grow out of it (<see cref="ItemIntakeAnimator.LaunchOut"/>),
        /// and a size read after that was 0, so the visual stayed invisible on the belt and every time the pool reused it.
        /// </summary>
        internal GameObject RememberBaseScale(GameObject visual)
        {
            if (visual != null && !_baseScale.ContainsKey(visual)) _baseScale[visual] = visual.transform.localScale;
            return visual;
        }

        /// <summary>Hides <paramref name="go"/> in the pool for <paramref name="itemId"/> (destroyed when the pool is full).</summary>
        internal void ReleaseItemVisual(int itemId, GameObject go)
        {
            if (go == null) return;
            ItemIntakeAnimator.Instance?.ForgetOut(go);   // gone before it finished growing out
            if (itemId < 0) { _baseScale.Remove(go); _stackShown.Remove(go); _labels.Remove(go); Destroy(go); return; }
            if (!_itemPool.TryGetValue(itemId, out var stack))
                _itemPool[itemId] = stack = new Stack<GameObject>();
            if (stack.Count >= MaxPooledPerItem) { _baseScale.Remove(go); _stackShown.Remove(go); _labels.Remove(go); Destroy(go); return; }
            go.SetActive(false);
            stack.Push(go);
        }

        // ----------------------------------------------------------------
        // Refresh — spawn / rebuild belt ribbon visuals
        // ----------------------------------------------------------------

        /// <summary>Removes the belt ribbon at (x, y). Call after destroying the segment entity.</summary>
        public void RemoveBelt(int x, int y)
        {
            var cell = (x, y);
            if (_spawnedBelts.TryGetValue(cell, out var go))
            {
                DestroyBelt(go);
                _spawnedBelts.Remove(cell);
            }
            TailDeliveryLog.Forget(new int2(x, y));
        }

        /// <summary>Spawns ribbon visuals for any segments that don't yet have one.</summary>
        public void Refresh()
        {
            if (!_queriesReady || _segmentQuery.IsEmpty) return;

            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated) return;

            var em       = world.EntityManager;
            var entities = _segmentQuery.ToEntityArray(Allocator.Temp);
            float cs     = gridRenderer.CellSize;

            // Map every cell to its output direction so we can detect inbound edges (merges). A cell
            // whose output is blocked (a dead-end that runs up to but does not merge with a neighbour)
            // is omitted, so the neighbour it points at is not drawn as a merge junction.
            var exitMap = _exitMap;
            exitMap.Clear();
            _splitMasks.Clear();
            _rampUps.Clear();
            _rampDowns.Clear();
            _segmentCells.Clear();
            for (int i = 0; i < entities.Length; i++)
            {
                var seg = em.GetComponentData<ConveyorSegmentData>(entities[i]);
                _segmentCells.Add((seg.Cell.x, seg.Cell.y));
                if (em.HasComponent<BeltSplit>(entities[i]))
                    _splitMasks[(seg.Cell.x, seg.Cell.y)] = em.GetComponentData<BeltSplit>(entities[i]).Mask;
                if (em.HasComponent<BeltBridge>(entities[i]))
                {
                    // A ramp up feeds only its ramp down, so it is no neighbour's inbound.
                    var b   = em.GetComponentData<BeltBridge>(entities[i]);
                    int dir = ConveyorTopology.DirBetween(seg.Cell, b.Exit);
                    _rampUps[(seg.Cell.x, seg.Cell.y)] = (dir, Mathf.Max(1, b.Length));
                    _rampDowns[(b.Exit.x, b.Exit.y)]   = dir;
                    continue;
                }
                if (seg.OutputBlocked) continue;
                exitMap[(seg.Cell.x, seg.Cell.y)] = seg.ExitDir;
            }

            var inputPorts = CollectInputPorts(em);
            CollectSourceSides(em);
            var feeds      = _feeds;
            var sinks      = _sinks;

            for (int i = 0; i < entities.Length; i++)
            {
                var seg  = em.GetComponentData<ConveyorSegmentData>(entities[i]);
                var cell = (seg.Cell.x, seg.Cell.y);
                if (_spawnedBelts.ContainsKey(cell)) continue;

                // A tail is drawn exiting toward the input it really feeds (TailDelivery), not straight
                // past it (#223). Data is untouched, so extending the belt from this tile still links
                // along its stored ExitDir.
                int exitDir = DrawnExit(seg, inputPorts, feeds, sinks);
                if (exitDir != seg.ExitDir) _tailVisualExit[cell] = exitDir;
                else                        _tailVisualExit.Remove(cell);

                var inbound = ComputeInboundEdges(seg.Cell, exitMap, _splitMasks, _inbound);   // read by Build, not kept
                // A second Spring (or a Storage) pouring into a stream tile joins it: draw the junction, so the water
                // visibly flows in from that side too. One source alone is just where the stream starts.
                // A belt running past a building's output takes its items too (#206): its arm reaches the building.
                if (_sourceSides.TryGetValue(cell, out int sources))
                {
                    if (em.HasComponent<StreamSegment>(entities[i]))
                    {
                        bool addedEntry = false;
                        if (inbound.Count == 0) { inbound.Add(OppositeDir(seg.EntryDir)); addedEntry = true; }
                        AddArms(inbound, sources);
                        if (addedEntry && inbound.Count < 2) inbound.Clear();
                    }
                    else if (TakesFromBuildingsAlongside(seg)) AddArms(inbound, sources);
                }
                // Overpass ramps: a belt under the span never joins one, and a ramp down is fed from the span side.
                if (_rampUps.TryGetValue(cell, out var ru)) inbound.Remove(ru.dir);
                if (_rampDowns.TryGetValue(cell, out int rdDir))
                {
                    inbound.Remove(OppositeDir(rdDir));
                    inbound.Insert(0, OppositeDir(rdDir));
                }
                if (_splitMasks.TryGetValue(cell, out int splitMask))
                {
                    // A belt split: the reverse of a merge, one branch per output side (drawn even before a
                    // branch belt exists, so the player sees where it will go).
                    _forkExits.Clear();
                    for (int d = 0; d < 4; d++) if (BeltSplitRules.Has(splitMask, d)) _forkExits.Add(d);
                    _spawnedBelts[cell] = SpawnFork(seg.Cell.x, seg.Cell.y, OppositeDir(seg.EntryDir), _forkExits, cs);
                }
                else
                {
                    var go = SpawnBeltTrack(seg.Cell.x, seg.Cell.y, seg.EntryDir, exitDir, inbound, cs);
                    if (_rampUps.TryGetValue(cell, out var up)) BuildOverpass(go, up.dir, up.len, cs);
                    else if (_rampDowns.TryGetValue(cell, out int downDir)) LiftFlow(go, false, OppositeDir(downDir));
                    _spawnedBelts[cell] = go;
                }
            }

            entities.Dispose();
            SpawnStorageWater(em, cs);
        }

        /// <summary>
        /// The direction a segment is drawn exiting: its ExitDir, or for a tail the input it delivers to
        /// (<see cref="TailDeliveryLog"/>), falling back to the TryPickInput ranking before its first
        /// delivery. <paramref name="feeds"/> / <paramref name="sinks"/> are scratch arrays.
        /// </summary>
        internal static int DrawnExit(ConveyorSegmentData seg, Dictionary<(int, int, int), bool> inputPorts,
                                      bool[] feeds, bool[] sinks)
        {
            if (seg.NextSegment != Entity.Null) return seg.ExitDir;
            for (int d = 0; d < 4; d++)
            {
                int2 nb = Adjacent(seg.Cell, d);
                feeds[d] = inputPorts.TryGetValue((nb.x, nb.y, d), out bool sink);
                sinks[d] = feeds[d] && sink;
            }
            return TailDelivery.VisualExit(seg.EntryDir, seg.ExitDir, feeds, sinks,
                                           TailDeliveryLog.Settled(seg.Cell));
        }

        /// <summary>
        /// Re-draws any tail whose delivery direction (<see cref="TailDeliveryLog"/>) no longer matches
        /// the way it is drawn. Runs only when the log's version changes, i.e. rarely.
        /// </summary>
        private void RedrawTailsIfDeliveryChanged()
        {
            if (TailDeliveryLog.Version == _deliveryLogVersion) return;
            _deliveryLogVersion = TailDeliveryLog.Version;
            if (_segmentQuery.IsEmpty) return;

            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated) return;
            var em       = world.EntityManager;
            var entities = _segmentQuery.ToEntityArray(Allocator.Temp);
            var inputPorts = CollectInputPorts(em);
            var feeds = _feeds;
            var sinks = _sinks;
            bool any = false;

            for (int i = 0; i < entities.Length; i++)
            {
                var seg = em.GetComponentData<ConveyorSegmentData>(entities[i]);
                if (seg.NextSegment != Entity.Null) continue;
                var cell  = (seg.Cell.x, seg.Cell.y);
                int drawn = _tailVisualExit.TryGetValue(cell, out int v) ? v : seg.ExitDir;
                if (DrawnExit(seg, inputPorts, feeds, sinks) == drawn) continue;
                if (_spawnedBelts.TryGetValue(cell, out var go)) DestroyBelt(go);
                _spawnedBelts.Remove(cell);   // Refresh() below re-spawns it with the new exit
                any = true;
            }
            entities.Dispose();
            if (any) Refresh();
        }

        /// <summary>
        /// True for a belt that also takes items from a building whose output faces it: the same rule as
        /// ConveyorSystem's merge cells. A head starts at its building, and a belt that ends here takes nothing.
        /// </summary>
        internal static bool TakesFromBuildingsAlongside(in ConveyorSegmentData seg) =>
            !seg.IsChainHead && seg.NextSegment != Entity.Null;

        /// <summary>Adds each side in <paramref name="sideMask"/> that <paramref name="inbound"/> doesn't have yet.</summary>
        internal static void AddArms(List<int> inbound, int sideMask)
        {
            for (int d = 0; d < 4; d++)
                if ((sideMask & (1 << d)) != 0 && !inbound.Contains(d)) inbound.Add(d);
        }

        /// <summary>Fills <see cref="_sourceSides"/>: for each tile a building's output faces, the sides it comes from.</summary>
        private void CollectSourceSides(EntityManager em)
        {
            _sourceSides.Clear();
            bool streams = IsStreamWorld();
            using var q = em.CreateEntityQuery(ComponentType.ReadOnly<PlacedPortData>(), ComponentType.ReadOnly<BuildingData>());
            using var buildings = q.ToEntityArray(Allocator.Temp);
            foreach (var b in buildings)
            {
                if (streams && !em.HasComponent<StreamSource>(b) && !em.HasComponent<StorageTag>(b)) continue;
                var ports = em.GetBuffer<PlacedPortData>(b, isReadOnly: true);
                for (int k = 0; k < ports.Length; k++)
                {
                    if (ports[k].PortType != (int)PortType.Output) continue;
                    var into = Adjacent(new int2(ports[k].CellX, ports[k].CellY), ports[k].Facing);
                    _sourceSides.TryGetValue((into.x, into.y), out int sides);
                    _sourceSides[(into.x, into.y)] = sides | (1 << OppositeDir(ports[k].Facing));
                }
            }
        }

        /// <summary>
        /// Every building input port as (cell x, cell y, facing) -> whether its building is an entropy
        /// sink. A tail at cell C feeds direction d when (C + d, d) is a key, the same test as
        /// ConveyorSystem.HasMatchingPort; the sink flag feeds TailInputPriority (Demon last).
        /// Returns the reused <c>_inputPorts</c> map, refilled on each call.
        /// </summary>
        private Dictionary<(int, int, int), bool> CollectInputPorts(EntityManager em)
        {
            FillInputPorts(em, _portQuery, _inputPorts);
            return _inputPorts;
        }

        /// <summary>
        /// Fills <paramref name="map"/> with every building input port, as <see cref="CollectInputPorts"/> describes.
        /// Shared with <see cref="SinkFeeds"/>, which draws a feed only where a tail is drawn into it.
        /// </summary>
        internal static void FillInputPorts(EntityManager em, EntityQuery portQuery, Dictionary<(int, int, int), bool> map)
        {
            map.Clear();
            if (portQuery.IsEmpty) return;
            var buildings = portQuery.ToEntityArray(Allocator.Temp);
            for (int b = 0; b < buildings.Length; b++)
            {
                bool isSink = em.HasComponent<EntropySinkTag>(buildings[b]);
                var ports = em.GetBuffer<PlacedPortData>(buildings[b], isReadOnly: true);
                for (int p = 0; p < ports.Length; p++)
                    if (ports[p].PortType == (int)PortType.Input)
                        map[(ports[p].CellX, ports[p].CellY, ports[p].Facing)] = isSink;
            }
            buildings.Dispose();
        }

        /// <summary>Destroys all belt ribbons and rebuilds them from current ECS data. Call after any
        /// placement/removal, since RelinkAll may have changed many cells' geometry (incl. merges).</summary>
        public void RefreshAll()
        {
            foreach (var go in _spawnedBelts.Values) DestroyBelt(go);
            _spawnedBelts.Clear();
            foreach (var go in _storageWater.Values) DestroyBelt(go);
            _storageWater.Clear();
            _tailVisualExit.Clear();
            Refresh();
            RefreshGapMarkers();
            BeltsVersion++;
            BeltsChanged?.Invoke();
        }

        /// <summary>Raised after any belt is placed, deleted or relinked; every such change ends in <see cref="RefreshAll"/>.</summary>
        public static event System.Action BeltsChanged;

        /// <summary>Goes up with every <see cref="BeltsChanged"/>, for code that polls instead of subscribing.</summary>
        public static int BeltsVersion { get; private set; }

        // ----------------------------------------------------------------
        // "Not connected" seam markers
        // ----------------------------------------------------------------

        /// <summary>Shows the seams a belt being drawn would leave (#208); replaces any shown before.</summary>
        public void ShowPreviewSeams(List<(int2 cell, int exit)> seams)
        {
            ClearPreviewSeams();
            if (seams == null || gridRenderer == null) return;
            float cs = gridRenderer.CellSize;
            foreach (var (cell, exit) in seams)
                _previewGapMarkers.Add(SpawnGapMarker(cell.x, cell.y, exit, cs));
        }

        public void ClearPreviewSeams()
        {
            foreach (var go in _previewGapMarkers) if (go) Destroy(go);
            _previewGapMarkers.Clear();
        }

        private void ClearGapMarkers()
        {
            foreach (var go in _gapMarkers) if (go) Destroy(go);
            _gapMarkers.Clear();
        }

        /// <summary>
        /// Rebuilds the red seam markers. A belt whose forward output is intentionally blocked
        /// (drawn up to, but not merged onto, an existing belt) is flagged when the cell it points
        /// at also contains a belt — so the player sees the two are aligned but NOT connected.
        /// </summary>
        private void RefreshGapMarkers()
        {
            ClearGapMarkers();
            if (!_queriesReady || _segmentQuery.IsEmpty) return;

            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated) return;

            var em       = world.EntityManager;
            var entities = _segmentQuery.ToEntityArray(Allocator.Temp);
            float cs     = gridRenderer.CellSize;

            var allCells = _beltCells;
            allCells.Clear();
            for (int i = 0; i < entities.Length; i++)
            {
                var seg = em.GetComponentData<ConveyorSegmentData>(entities[i]);
                allCells.Add((seg.Cell.x, seg.Cell.y));
            }

            for (int i = 0; i < entities.Length; i++)
            {
                var seg = em.GetComponentData<ConveyorSegmentData>(entities[i]);
                if (!seg.OutputBlocked) continue;                 // only intentional dead-ends
                int2 nc = Adjacent(seg.Cell, seg.ExitDir);
                if (allCells.Contains((nc.x, nc.y)))              // …that point at another belt
                    _gapMarkers.Add(SpawnGapMarker(seg.Cell.x, seg.Cell.y, seg.ExitDir, cs));
            }

            entities.Dispose();
        }

        private GameObject SpawnGapMarker(int x, int y, int exitDir, float cs)
        {
            var marker = GameObject.CreatePrimitive(PrimitiveType.Cube);
            marker.name = $"ConveyorGap_{x}_{y}";
            if (marker.TryGetComponent<Collider>(out var col)) Destroy(col);

            marker.transform.SetParent(gridRenderer.transform, worldPositionStays: false);
            // Sit on the shared edge between this cell and the neighbour it fails to connect to.
            marker.transform.localPosition =
                new Vector3(x * cs, 0.06f, y * cs) + DirOffset(exitDir, cs * 0.5f);

            // Thin across the flow direction, long along the shared edge.
            bool alongX = exitDir == (int)OutputDirection.East || exitDir == (int)OutputDirection.West;
            float thin = cs * 0.08f, longSide = cs * 0.55f, h = 0.08f;
            marker.transform.localScale = alongX
                ? new Vector3(thin, h, longSide)
                : new Vector3(longSide, h, thin);

            var mr = marker.GetComponent<MeshRenderer>();
            mr.sharedMaterial    = GetGapMaterial();
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows    = false;
            return marker;
        }

        private Material GetGapMaterial()
        {
            if (_gapMaterial != null) return _gapMaterial;

            // URP Unlit so the marker never renders magenta on Android (CLAUDE.md rule).
            var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
            _gapMaterial     = new Material(shader != null ? shader : Shader.Find("Sprites/Default"));
            _ownsGapMaterial = true;
            if (_gapMaterial.HasProperty("_BaseColor")) _gapMaterial.SetColor("_BaseColor", GapColor);
            if (_gapMaterial.HasProperty("_Color"))     _gapMaterial.SetColor("_Color", GapColor);
            _gapMaterial.color = GapColor;
            return _gapMaterial;
        }

        /// <summary>Fills <paramref name="edges"/> with the directions (0..3) from which conveyor flow enters this cell.</summary>
        private static List<int> ComputeInboundEdges(int2 cell, Dictionary<(int, int), int> exitMap,
                                                     Dictionary<(int, int), int> splitMasks, List<int> edges)
        {
            edges.Clear();
            for (int d = 0; d < 4; d++)
            {
                int2 nc = Adjacent(cell, d);
                // A split feeds every neighbour on its mask.
                if (splitMasks.TryGetValue((nc.x, nc.y), out int sm) && BeltSplitRules.Has(sm, OppositeDir(d)))
                {
                    edges.Add(d);
                    continue;
                }
                if (!exitMap.TryGetValue((nc.x, nc.y), out int nExit)) continue;
                int2 nExitCell = Adjacent(nc, nExit);
                if (nExitCell.x == cell.x && nExitCell.y == cell.y) edges.Add(d);
            }
            return edges;
        }

        // ----------------------------------------------------------------
        // Overpasses (BeltBridge)
        // ----------------------------------------------------------------

        // Lifts a ramp tile's ribbon (spawned by SpawnBeltTrack) toward the deck.
        private static void LiftFlow(GameObject beltRoot, bool rampUp, int spanEdge = -1)
        {
            var mf = beltRoot.transform.Find("Flow")?.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null) ConveyorFlowMeshBuilder.LiftRamp(mf.sharedMesh, rampUp, spanEdge);
        }

        // The whole overpass hangs off its ramp-up tile: the ramp, a raised belt over each tile crossed, and a girder
        // along each side of the deck. Removing the ramp-up's visual removes all of it.
        private void BuildOverpass(GameObject rampUpRoot, int spanDir, int len, float cs)
        {
            LiftFlow(rampUpRoot, true);
            Vector3 along = ConveyorFlowMeshBuilder.Dir(spanDir);
            float   deckY = ConveyorFlowMeshBuilder.FlowY + OverpassRules.DeckHeight;
            for (int k = 1; k < len; k++)
            {
                var deck = new GameObject($"Deck_{k}", typeof(MeshFilter), typeof(MeshRenderer));
                deck.transform.SetParent(rampUpRoot.transform, worldPositionStays: false);
                deck.transform.localPosition = along * (k * cs);
                deck.GetComponent<MeshFilter>().sharedMesh = ConveyorFlowMeshBuilder.Build(cs, spanDir, spanDir, null, deckY);
                var mr = deck.GetComponent<MeshRenderer>();
                mr.sharedMaterial    = GetFlowMaterial();
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows    = false;
            }

            // Girders: from the middle of the ramp up to the middle of the ramp down, just under the deck's edges.
            Vector3 side   = Vector3.Cross(Vector3.up, along);
            float   offset = cs * ConveyorFlowMeshBuilder.WaterWidthFrac * 0.5f + 0.03f;
            float   length = (len - 1) * cs + cs * 0.5f;
            Vector3 mid    = along * (cs * len * 0.5f) + Vector3.up * (deckY - 0.05f);
            Vector3 size   = along * length + side * 0.05f + Vector3.up * 0.07f;
            size = new Vector3(Mathf.Abs(size.x), size.y, Mathf.Abs(size.z));
            for (int s = -1; s <= 1; s += 2)
            {
                var girder = new GameObject("Girder", typeof(MeshFilter), typeof(MeshRenderer));
                girder.transform.SetParent(rampUpRoot.transform, worldPositionStays: false);
                girder.GetComponent<MeshFilter>().sharedMesh = ConveyorFlowMeshBuilder.BuildBox(mid + side * (offset * s), size);
                var mr = girder.GetComponent<MeshRenderer>();
                mr.sharedMaterial    = GetGirderMaterial();
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows    = false;
            }
        }

        private Material GetGirderMaterial()
        {
            if (_girderMaterial != null) return _girderMaterial;
            // URP Unlit so it never renders magenta on Android (CLAUDE.md rule).
            var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
            _girderMaterial = new Material(shader != null ? shader : Shader.Find("Sprites/Default"));
            if (_girderMaterial.HasProperty("_BaseColor")) _girderMaterial.SetColor("_BaseColor", GirderColor);
            if (_girderMaterial.HasProperty("_Color"))     _girderMaterial.SetColor("_Color", GirderColor);
            _girderMaterial.color = GirderColor;
            return _girderMaterial;
        }

        // A belt split's tile: the fork mesh in the belts' own material.
        private GameObject SpawnFork(int x, int y, int inEdgeDir, List<int> exits, float cs, Material material = null,
                                     string name = "BeltSplit")
        {
            var root = new GameObject($"{name}_{x}_{y}");
            root.transform.SetParent(gridRenderer.transform, worldPositionStays: false);
            root.transform.localPosition = new Vector3(x * cs, 0f, y * cs);
            var flow = new GameObject("Flow", typeof(MeshFilter), typeof(MeshRenderer));
            flow.transform.SetParent(root.transform, worldPositionStays: false);
            flow.GetComponent<MeshFilter>().sharedMesh = ConveyorFlowMeshBuilder.BuildFork(cs, inEdgeDir, exits);
            var mr = flow.GetComponent<MeshRenderer>();
            mr.sharedMaterial    = material != null ? material : GetFlowMaterial();
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows    = false;
            return root;
        }

        /// <summary>
        /// Stream worlds: the water under each Storage tile, so the river runs on through the building instead
        /// of stopping at one edge and starting again at the other. Purely visual. The channel comes in at the
        /// input and leaves straight on; a side outlet is drawn only once a stream leaves it (the loop).
        /// </summary>
        private void SpawnStorageWater(EntityManager em, float cs)
        {
            if (!IsStreamWorld()) return;
            using var q = em.CreateEntityQuery(ComponentType.ReadOnly<StorageTag>(), ComponentType.ReadOnly<PlacedPortData>());
            using var storages = q.ToEntityArray(Allocator.Temp);
            foreach (var s in storages)
            {
                var ports = em.GetBuffer<PlacedPortData>(s, isReadOnly: true);
                int inIdx = -1;
                for (int k = 0; k < ports.Length; k++)
                    if (ports[k].PortType == (int)PortType.Input) { inIdx = k; break; }
                if (inIdx < 0) continue;

                var cell = (ports[inIdx].CellX, ports[inIdx].CellY);
                if (_storageWater.ContainsKey(cell)) continue;
                int travel = ports[inIdx].Facing;

                _forkExits.Clear();
                for (int k = 0; k < ports.Length; k++)
                {
                    if (ports[k].PortType != (int)PortType.Output) continue;
                    if (ports[k].CellX != cell.Item1 || ports[k].CellY != cell.Item2) continue;
                    int d  = ports[k].Facing;
                    var nb = Adjacent(new int2(cell.Item1, cell.Item2), d);
                    if ((d == travel || _segmentCells.Contains((nb.x, nb.y))) && !_forkExits.Contains(d))
                        _forkExits.Add(d);
                }
                if (_forkExits.Count == 0) _forkExits.Add(travel);
                _storageWater[cell] = SpawnFork(cell.Item1, cell.Item2, OppositeDir(travel), _forkExits, cs,
                                                GetStreamMaterial(), "StorageWater");
            }
        }

        // ----------------------------------------------------------------
        // Ribbon construction
        // ----------------------------------------------------------------

        private GameObject SpawnBeltTrack(int x, int y, int entryDir, int exitDir, List<int> inboundEdges, float cs)
        {
            var root = new GameObject($"Belt_{x}_{y}");
            root.transform.SetParent(gridRenderer.transform, worldPositionStays: false);
            root.transform.localPosition = new Vector3(x * cs, 0f, y * cs);

            // The field lattice ribbon, drawn straight over the grid tiles (no bed: the tile shows through).
            var flow = new GameObject("Flow", typeof(MeshFilter), typeof(MeshRenderer));
            flow.transform.SetParent(root.transform, worldPositionStays: false);
            flow.GetComponent<MeshFilter>().sharedMesh =
                ConveyorFlowMeshBuilder.Build(cs, entryDir, exitDir, inboundEdges);

            var wmr = flow.GetComponent<MeshRenderer>();
            wmr.sharedMaterial    = IsStreamWorld() ? GetStreamMaterial() : GetFlowMaterial();
            wmr.shadowCastingMode = ShadowCastingMode.Off;
            wmr.receiveShadows    = false;

            return root;
        }

        /// <summary>
        /// The shared belt material (the <c>ConveyorField</c> lattice); a Belt Splitter's river draws with it
        /// to match its belts. Line colours contrast with every world's dark tiles.
        /// </summary>
        // Chemistry streams: the same lattice in water colours (cool cyan lines, deep blue glow).
        private static readonly Color StreamLineColor = new Color(0.62f, 0.92f, 1.00f);
        private static readonly Color StreamGlowColor = new Color(0.18f, 0.48f, 0.95f);
        private Material _streamMaterial;

        /// <summary>True when the live world's belts are streams (every belt there is one).</summary>
        private static bool IsStreamWorld()
        {
            var w = World.DefaultGameObjectInjectionWorld;
            return w != null && w.IsCreated && WorldRules.IsStreamWorld(w.EntityManager);
        }

        /// <summary>
        /// Stream worlds' channel material: clear water over a pebble bed with drifting caustics
        /// (MobileIdleBuilder/StreamWater, concept F2). Falls back to the belt lattice recoloured blue when the
        /// shader is missing.
        /// </summary>
        public Material GetStreamMaterial()
        {
            if (_streamMaterial != null) return _streamMaterial;
            var water = Shader.Find("MobileIdleBuilder/StreamWater");
            if (water != null)
            {
                _streamMaterial = new Material(water);
                _streamMaterial.SetFloat("_CellSize", gridRenderer != null ? gridRenderer.CellSize : 1.5f);
                return _streamMaterial;
            }
            var baseMat = GetFlowMaterial();
            if (!_ownsFlowMaterial || baseMat == null) return baseMat;
            _streamMaterial = new Material(baseMat);
            _streamMaterial.SetColor("_LineColor", StreamLineColor);
            _streamMaterial.SetColor("_GlowColor", StreamGlowColor);
            return _streamMaterial;
        }

        public Material GetFlowMaterial()
        {
            if (_flowMaterial != null) return _flowMaterial;

            var shader = Shader.Find("MobileIdleBuilder/ConveyorField");
            if (shader != null)
            {
                _flowMaterial = new Material(shader);
                _flowMaterial.SetColor("_LineColor", BeltLineColor);
                _flowMaterial.SetColor("_GlowColor", BeltGlowColor);
                // One square lattice in world space, aligned to the tiles (chosen 2026-11-15): corners, merges
                // and splitter forks all show the same lines, so they blend with no seams or spokes.
                _flowMaterial.SetFloat("_Mapping", 1f);
                _flowMaterial.SetFloat("_CellSize", gridRenderer != null ? gridRenderer.CellSize : 1.5f);
                _ownsFlowMaterial = true;
                ApplyBeltTheme();
            }
            else
            {
                GameLogger.Warning("[ConveyorVisualizer] Shader 'MobileIdleBuilder/ConveyorField' not found — belts fall back to flat opaque.");
                _flowMaterial     = RenderingMaterials.Instance?.Opaque;
                _ownsFlowMaterial = false;
            }
            return _flowMaterial;
        }

        /// <summary>Destroys a belt root and its procedural meshes (avoids leaking meshes on RefreshAll).</summary>
        private void DestroyBelt(GameObject go)
        {
            if (go == null) return;
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>())
                if (mf != null && mf.sharedMesh != null) Destroy(mf.sharedMesh);
            Destroy(go);
        }

        // ----------------------------------------------------------------
        // Helpers
        // ----------------------------------------------------------------

        private static MaterialPropertyBlock SharedBlock()
        {
            s_mpb ??= new MaterialPropertyBlock();
            s_mpb.Clear();
            return s_mpb;
        }

        private static void SetMeshColor(MeshRenderer mr, Color color)
        {
            var mpb = SharedBlock();
            mpb.SetColor("_BaseColor", color);
            mr.SetPropertyBlock(mpb);
        }

        // A flat quad textured with the item's tile sprite (transparent-unlit material +
        // per-item texture via MaterialPropertyBlock, so a single shared material serves all
        // items). Billboarded toward the camera each frame in the update loop above.
        private GameObject CreateItemTile(Transform parent, Texture tex)
        {
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "ConveyorItemTile";
            quad.transform.SetParent(parent);
            quad.transform.localScale = Vector3.one * 0.4f;
            Destroy(quad.GetComponent<Collider>());

            var mr = quad.GetComponent<MeshRenderer>();
            // Tiles are fully opaque (dark corners), so use the opaque material — it renders solid
            // and never washes out against the bright belt the way an alpha-blended quad did.
            var mat = RenderingMaterials.Instance != null
                ? (RenderingMaterials.Instance.Opaque != null
                    ? RenderingMaterials.Instance.Opaque
                    : RenderingMaterials.Instance.Transparent)
                : null;
            if (mat != null) mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows    = false;

            var mpb = SharedBlock();
            mpb.SetTexture("_BaseMap", tex);
            mpb.SetColor("_BaseColor", Color.white);
            mr.SetPropertyBlock(mpb);
            return quad;
        }

        // Fallback visual: a colour-coded sphere (the original belt-item look) used when an
        // item has no tile sprite.
        private GameObject CreateItemSphere(Transform parent, int itemId)
        {
            var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.name = "ConveyorItem";
            sphere.transform.SetParent(parent);
            sphere.transform.localScale = Vector3.one * 0.3f;
            Destroy(sphere.GetComponent<Collider>());

            var mr = sphere.GetComponent<MeshRenderer>();
            if (RenderingMaterials.Instance?.Opaque != null)
                mr.sharedMaterial = RenderingMaterials.Instance.Opaque;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows    = false;
            SetMeshColor(mr, ItemColors.For(itemId));
            return sphere;
        }

        private static Vector3 DirOffset(int dir, float magnitude)
        {
            return (OutputDirection)dir switch
            {
                OutputDirection.North => new Vector3(0,    0,  magnitude),
                OutputDirection.East  => new Vector3( magnitude, 0, 0),
                OutputDirection.South => new Vector3(0,    0, -magnitude),
                OutputDirection.West  => new Vector3(-magnitude, 0, 0),
                _                    => Vector3.zero
            };
        }

        private static int2 Adjacent(int2 cell, int dir)
        {
            return (OutputDirection)dir switch
            {
                OutputDirection.North => new int2(cell.x,     cell.y + 1),
                OutputDirection.East  => new int2(cell.x + 1, cell.y    ),
                OutputDirection.South => new int2(cell.x,     cell.y - 1),
                OutputDirection.West  => new int2(cell.x - 1, cell.y    ),
                _                    => cell
            };
        }

        private static int OppositeDir(int dir) => (dir + 2) % 4;
    }
}
