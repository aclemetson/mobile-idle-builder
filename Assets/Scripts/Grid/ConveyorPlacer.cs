using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Creates and links ECS conveyor segment entities at runtime from a list of grid cells.
    /// Called by ConveyorPlacementController after the player confirms a run, and by
    /// GridSaveService when replaying saved chains on load.
    ///
    /// Connectivity model (see ConveyorData.cs): a cell's single output is its <c>ExitDir</c>.
    /// Everything else — NextSegment, PrevSegment, EntryDir, IsChainHead — is DERIVED from the
    /// ExitDir geometry of every segment by <see cref="RelinkAll"/>. This makes arbitrary graphs,
    /// including 2-3 input merges into one output, correct by construction:
    ///   - A cell may take flow from multiple inbound segments (any segment whose ExitDir points at
    ///     it), but it always has exactly one output. Placement REJECTS a second output on a cell.
    ///   - Merge inbound count is capped at 3.
    ///   - A belt split (<see cref="BeltSplit"/>, set by press-and-hold) is the one exception: its tile outputs to
    ///     2-3 sides. ExitDir stays one of them (the primary); a run started on (or passed through) a split adds
    ///     that side as an output instead of rerouting the tile.
    ///
    /// After (re)linking, <see cref="TryAutoTurnEnds"/> orients dead-end cells toward adjacent
    /// building ports so the river always visually flows INTO a building input / OUT of an output.
    /// </summary>
    public class ConveyorPlacer : MonoBehaviour
    {
        private const int MaxInbounds = 3;

        [SerializeField] private ConveyorVisualizer conveyorVisualizer;

        private EntityManager _em;
        private EntityQuery   _segmentQuery;
        private EntityQuery   _buildingQuery;
        private bool          _queryReady;

        void Start() => Init(World.DefaultGameObjectInjectionWorld);

        /// <summary>Binds the placer to a world. Start uses the default world; tests pass their own.</summary>
        internal void Init(World world)
        {
            if (world == null || _queryReady) return;
            _em            = world.EntityManager;
            _segmentQuery  = _em.CreateEntityQuery(typeof(ConveyorSegmentData));
            _buildingQuery = _em.CreateEntityQuery(typeof(BuildingData), typeof(GridPosition));
            _queryReady    = true;
        }

        void OnDestroy()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            if (_queryReady && world != null && world.IsCreated)
            {
                _segmentQuery.Dispose();
                _buildingQuery.Dispose();
            }
        }

        // ----------------------------------------------------------------
        // Public API
        // ----------------------------------------------------------------

        /// <summary>
        /// Lays down conveyor segments along <paramref name="path"/> (upstream → downstream): the
        /// segment at path[i] outputs toward path[i+1]. Existing cells anywhere in the path are
        /// reused (so a run can merge into an existing belt, and saved merge routes replay cleanly).
        /// Rejects a run that would fork a cell's output or push a merge past 3 inbounds.
        /// </summary>
        public bool PlaceConveyorChain(List<Vector2Int> path, OutputDirection? singleDir = null) =>
            PlaceConveyorChain(path, out _, singleDir);

        /// <summary>
        /// Why a run along <paramref name="path"/> can't be placed (it would fork a belt's output or overfill
        /// a merge), as a short player-facing line, or null when it can. Lets the trace refuse the tap that
        /// would cause it instead of failing silently at ✓.
        /// </summary>
        public string RejectReason(List<Vector2Int> path)
        {
            if (!_queryReady || path == null || path.Count == 0) return null;
            SnapshotBelts(out _, out var cellExit, out var splitMasks);
            return ConveyorTopology.CanPlace(cellExit, ToInt2(path), MaxInbounds, out string reason, splitMasks, Bridges())
                ? null : PlayerReason(reason);
        }

        /// <summary>
        /// The seams the run along <paramref name="path"/> would leave if placed now (#208): where it would only
        /// run up to an existing belt without joining it. Fills <paramref name="into"/> with (cell, exit direction).
        /// </summary>
        public void PreviewSeams(List<Vector2Int> path, List<(int2 cell, int exit)> into, OutputDirection? singleDir = null)
        {
            into.Clear();
            if (!_queryReady || path == null || path.Count == 0) return;
            SnapshotBelts(out _, out var cellExit, out var splitMasks);
            ConveyorTopology.PreviewSeams(cellExit, ToInt2(path), splitMasks, Bridges(), into,
                                          (int)(singleDir ?? OutputDirection.North));
        }

        /// <summary>
        /// Stream worlds (#543): makes a run the player drew flow away from its source before it is placed. Kept when
        /// its first cell is fed (a Spring's output faces it, or it extends an existing stream's mouth), reversed in
        /// place when only its last cell is, refused when neither is (a stream with no source is dry). A lone tile is
        /// fed only by a Spring and never faces back into it. Outside stream worlds it does nothing. Player placement
        /// only: saved streams replay through <see cref="PlaceConveyorChain(List{Vector2Int}, OutputDirection?)"/>.
        /// </summary>
        public bool OrientStreamRun(List<Vector2Int> path, ref OutputDirection singleDir, out string refusal)
        {
            refusal = null;
            if (!_queryReady || path == null || path.Count == 0 || !WorldRules.IsStreamWorld(_em)) return true;

            // Every Spring output: the cell it pours into.
            var fedBySpring = new HashSet<int2>();
            using (var q = _em.CreateEntityQuery(ComponentType.ReadOnly<StreamSource>(), ComponentType.ReadOnly<PlacedPortData>()))
            using (var springs = q.ToEntityArray(Allocator.Temp))
                foreach (var sp in springs)
                {
                    var ports = _em.GetBuffer<PlacedPortData>(sp, isReadOnly: true);
                    for (int i = 0; i < ports.Length; i++)
                        if (ports[i].PortType == (int)PortType.Output)
                            fedBySpring.Add(AdjacentCell(new int2(ports[i].CellX, ports[i].CellY), ports[i].Facing));
                }
            // A Storage on a stream passes its water on (StreamFlowSystem), so a channel starting at its Loop out or
            // Overflow is fed too (chem cycles: the loop's channel).
            using (var q = _em.CreateEntityQuery(ComponentType.ReadOnly<StorageTag>(), ComponentType.ReadOnly<PlacedPortData>()))
            using (var storages = q.ToEntityArray(Allocator.Temp))
                foreach (var st in storages)
                {
                    var ports = _em.GetBuffer<PlacedPortData>(st, isReadOnly: true);
                    for (int i = 0; i < ports.Length; i++)
                        if (ports[i].PortType == (int)PortType.Output)
                            fedBySpring.Add(AdjacentCell(new int2(ports[i].CellX, ports[i].CellY), ports[i].Facing));
                }

            SnapshotBelts(out var cellMap, out _, out _);
            bool StreamMouth(Vector2Int c) =>
                cellMap.TryGetValue(c, out var e) && _em.HasComponent<StreamSegment>(e)
                && _em.GetComponentData<ConveyorSegmentData>(e).NextSegment == Entity.Null;
            bool Fed(Vector2Int c) => fedBySpring.Contains(new int2(c.x, c.y)) || StreamMouth(c);

            if (path.Count == 1)
            {
                var cell = new int2(path[0].x, path[0].y);
                if (!fedBySpring.Contains(cell)) { refusal = StreamRules.NoSourceMessage; return false; }
                // A Spring on the side the tile faces would have the water flow back into it.
                bool SpringOnSide(int d)
                {
                    var n = AdjacentCell(cell, d);
                    return SpringAt(n, cell);
                }
                singleDir = (OutputDirection)StreamRules.SingleTileFacing((int)singleDir, SpringOnSide);
                return true;
            }

            switch (StreamRules.Orient(path, Fed))
            {
                case StreamRules.Orientation.Keep:    return true;
                case StreamRules.Orientation.Reverse: path.Reverse(); return true;
                default: refusal = StreamRules.NoSourceMessage; return false;
            }
        }

        // A Spring on cell n whose output pours into cell `into`.
        private bool SpringAt(int2 n, int2 into)
        {
            using var q = _em.CreateEntityQuery(ComponentType.ReadOnly<StreamSource>(), ComponentType.ReadOnly<PlacedPortData>());
            using var springs = q.ToEntityArray(Allocator.Temp);
            foreach (var sp in springs)
            {
                var ports = _em.GetBuffer<PlacedPortData>(sp, isReadOnly: true);
                for (int i = 0; i < ports.Length; i++)
                    if (ports[i].PortType == (int)PortType.Output && ports[i].CellX == n.x && ports[i].CellY == n.y
                        && AdjacentCell(n, ports[i].Facing).Equals(into))
                        return true;
            }
            return false;
        }

        /// <summary>Lays the run; false (with a player-facing <paramref name="refusal"/>) when it is rejected.</summary>
        public bool PlaceConveyorChain(List<Vector2Int> path, out string refusal, OutputDirection? singleDir = null)
        {
            refusal = null;
            if (!_queryReady || path == null || path.Count == 0) return false;
            // C4b: no belts in the crew world; transporters carry everything.
            if (CrewBeltRules.Refused) { refusal = CrewBeltRules.Message; return false; }

            int count = path.Count;

            // Snapshot existing geometry: cell→entity (to reuse cells) and cell→ExitDir (to validate).
            SnapshotBelts(out var cellMap, out var cellExit, out var splitMasks);
            var pathCells = ToInt2(path);

            if (!ConveyorTopology.CanPlace(cellExit, pathCells, MaxInbounds, out string reason, splitMasks, Bridges()))
            {
                GameLogger.Warning($"[ConveyorPlacer] Placement rejected: {reason}.");
                refusal = PlayerReason(reason);
                return false;
            }

            // A full split can't take another output: refuse before anything is placed.
            for (int i = 0; i < count - 1; i++)
            {
                var c = new int2(path[i].x, path[i].y);
                if (!splitMasks.TryGetValue(c, out int sm)) continue;
                int dir = (int)TravelDir(path[i], path[i + 1]);
                if (!BeltSplitRules.Has(sm, dir) && BeltSplitRules.Count(sm) >= BeltSplitRules.MaxOutputs)
                {
                    refusal = Loc.Ui("That split already has 3 outputs.");
                    return false;
                }
            }

            var newCells = new HashSet<int2>();
            bool stream  = WorldRules.IsStreamWorld(_em);   // Chemistry: every belt is a stream

            for (int i = 0; i < count; i++)
            {
                var cell = path[i];

                if (!cellMap.TryGetValue(cell, out var e))
                {
                    // Default output: continue in the travel direction (straight). Non-terminal
                    // cells get overwritten just below; a lone belt honours the chosen singleDir.
                    OutputDirection exit;
                    if (count == 1)             exit = singleDir ?? OutputDirection.North;
                    else if (i < count - 1)     exit = TravelDir(path[i], path[i + 1]);
                    else                        exit = TravelDir(path[i - 1], path[i]);

                    e = _em.CreateEntity(typeof(ConveyorSegmentData), typeof(GridPosition), typeof(ConveyorItem));
                    _em.SetComponentData(e, new GridPosition { Cell = new int2(cell.x, cell.y) });
                    _em.SetComponentData(e, new ConveyorSegmentData
                    {
                        Cell          = new int2(cell.x, cell.y),
                        EntryDir      = (int)exit,
                        ExitDir       = (int)exit,
                        NextSegment   = Entity.Null,
                        PrevSegment   = Entity.Null,
                        TransportTime = 1f,
                        IsChainHead   = true,
                        MergeCursor   = 0
                    });
                    if (stream) _em.AddComponentData(e, new StreamSegment());
                    GridOccupancy.Instance?.RegisterConveyor(cell.x, cell.y);
                    cellMap[cell] = e;
                    newCells.Add(new int2(cell.x, cell.y));
                }
                else if (i < count - 1 && _em.HasComponent<BeltSplit>(e))
                {
                    // A split: drawing on from it adds that side as one of its outputs (the organic way to
                    // draw a branch) instead of rerouting the tile. Up to three outputs; never a way in.
                    int dir   = (int)TravelDir(path[i], path[i + 1]);
                    var split = _em.GetComponentData<BeltSplit>(e);
                    if (!BeltSplitRules.Has(split.Mask, dir))
                    {
                        split.Mask = (byte)(split.Mask | (1 << dir));
                        split.SetWeight(dir, BeltSplitRules.MinWeight);
                        _em.SetComponentData(e, split);
                    }
                }
                else if (i < count - 1)
                {
                    // Existing, non-terminal: redirect its output along the path (extending from an
                    // existing tail, or a load-replay re-asserting identical geometry — a no-op). The
                    // forward link is now an INTENTIONAL part of this run, so clear any dead-end block.
                    var s = _em.GetComponentData<ConveyorSegmentData>(e);
                    s.ExitDir       = (int)TravelDir(path[i], path[i + 1]);
                    s.OutputBlocked = false;
                    _em.SetComponentData(e, s);
                }
                // Existing terminal cell keeps its own ExitDir (and downstream / output).
            }

            // Overpasses: two cells of the path that aren't neighbours are a span. The upstream one is the ramp up and
            // carries the bridge; the tiles between stay free for belts and closed to buildings.
            for (int i = 0; i + 1 < count; i++)
            {
                if (!OverpassRules.IsSpan(path[i], path[i + 1])) continue;
                var up = cellMap[path[i]];
                var bridge = new BeltBridge
                {
                    Exit   = new int2(path[i + 1].x, path[i + 1].y),
                    Length = OverpassRules.Crossed(path[i], path[i + 1]) + 1,
                };
                if (_em.HasComponent<BeltBridge>(up))
                {
                    var old = _em.GetComponentData<BeltBridge>(up);
                    if (old.Exit.Equals(bridge.Exit)) continue;   // a load replay of the same span
                    UnregisterSpan(path[i], new Vector2Int(old.Exit.x, old.Exit.y));
                    _em.SetComponentData(up, bridge);
                }
                else _em.AddComponentData(up, bridge);
                foreach (var c in OverpassRules.CrossedCells(path[i], path[i + 1]))
                    GridOccupancy.Instance?.RegisterOverpass(c.x, c.y);
            }

            // A run that merely runs UP TO an existing belt (without an endpoint landing on it) must
            // not auto-merge: block the offending output so the belts stay separate dead-ends.
            BlockAdjacencyMerges(path, cellMap, newCells);

            RebuildTopology();
            conveyorVisualizer?.RefreshAll();

            GameLogger.Develop($"[ConveyorPlacer] Placed run {path[0]} -> {path[count - 1]} ({count} cell(s)).");
            return true;
        }

        /// <summary>Existing belts: cell → entity (to reuse cells) and cell → ExitDir (to validate).</summary>
        private void SnapshotBelts(out Dictionary<Vector2Int, Entity> cellMap, out Dictionary<int2, int> cellExit,
                                   out Dictionary<int2, int> splitMasks)
        {
            cellMap    = new Dictionary<Vector2Int, Entity>();
            cellExit   = new Dictionary<int2, int>();
            splitMasks = new Dictionary<int2, int>();
            var existing = _segmentQuery.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < existing.Length; i++)
            {
                var seg = _em.GetComponentData<ConveyorSegmentData>(existing[i]);
                cellMap[new Vector2Int(seg.Cell.x, seg.Cell.y)] = existing[i];
                cellExit[seg.Cell] = seg.ExitDir;
                if (_em.HasComponent<BeltSplit>(existing[i]))
                    splitMasks[seg.Cell] = _em.GetComponentData<BeltSplit>(existing[i]).Mask;
            }
            existing.Dispose();
        }

        private static int2[] ToInt2(List<Vector2Int> path)
        {
            var cells = new int2[path.Count];
            for (int i = 0; i < path.Count; i++) cells[i] = new int2(path[i].x, path[i].y);
            return cells;
        }

        /// <summary>
        /// ConveyorTopology's rejection (written for logs, with cells and enum names) as a short banner line.
        /// The banner doesn't wrap, so keep these short.
        /// </summary>
        internal static string PlayerReason(string topologyReason)
        {
            if (string.IsNullOrEmpty(topologyReason)) return null;
            if (topologyReason.Contains("inbounds")) return Loc.Ui("That belt already takes 3 belts in.");
            if (topologyReason.Contains("overpass")) return Loc.Ui("Overpass ramps join from the side.");
            if (topologyReason.Contains("fork"))     return Loc.Ui("Can't fork a belt. Hold it to split.");
            return Loc.Ui("That belt can't go there.");
        }

        /// <summary>
        /// Marks each cell in <paramref name="cells"/> as a blocked dead-end (its forward output stays
        /// disconnected), then rebuilds connectivity. Called on load to restore the "ran up to but did
        /// not merge with" relationships that the saved chain geometry alone cannot express.
        /// </summary>
        public void ApplyBlockedOutputs(IReadOnlyList<Vector2Int> cells)
        {
            if (!_queryReady || cells == null || cells.Count == 0) return;

            var blockedSet = new HashSet<int2>();
            foreach (var c in cells) blockedSet.Add(new int2(c.x, c.y));

            var entities = _segmentQuery.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < entities.Length; i++)
            {
                var s = _em.GetComponentData<ConveyorSegmentData>(entities[i]);
                if (!blockedSet.Contains(s.Cell)) continue;
                s.OutputBlocked = true;
                _em.SetComponentData(entities[i], s);
            }
            entities.Dispose();

            RebuildTopology();
            conveyorVisualizer?.RefreshAll();
        }

        /// <summary>
        /// After a run is placed, blocks the output crossing the boundary between a NEWLY CREATED cell
        /// of this run and a PRE-EXISTING belt outside the run — in either direction (the new cell
        /// pointing into an existing belt, or an existing belt pointing into the new cell). This enforces
        /// "merge only where an endpoint coincides": adjacency alone never connects belts.
        ///
        /// Only boundaries touching a brand-new cell are blocked. Reused/pre-existing cells keep their
        /// links, so a run that ends ON an existing belt still merges, and an existing belt that already
        /// merges into a reused cell is never severed when a second branch joins it.
        /// </summary>
        private void BlockAdjacencyMerges(List<Vector2Int> path, Dictionary<Vector2Int, Entity> cellMap,
                                          HashSet<int2> newCells)
        {
            if (newCells.Count == 0) return;

            var pathSet = new HashSet<int2>();
            foreach (var c in path) pathSet.Add(new int2(c.x, c.y));

            // A ramp's span side faces the belts underneath: never a link to block (and no seam marker there).
            var spanSides = new HashSet<(int2, int)>();
            foreach (var kv in Bridges())
            {
                int dir = ConveyorTopology.DirBetween(kv.Key, kv.Value);
                spanSides.Add((kv.Key, dir));
                spanSides.Add((kv.Value, OppositeDir(dir)));
            }

            foreach (var p in newCells)
            {
                if (!cellMap.TryGetValue(new Vector2Int(p.x, p.y), out var pe)) continue;
                var pSeg = _em.GetComponentData<ConveyorSegmentData>(pe);

                for (int d = 0; d < 4; d++)
                {
                    int2 q = AdjacentCell(p, d);
                    if (pathSet.Contains(q)) continue;          // same run — an intentional link
                    if (spanSides.Contains((p, d)) || spanSides.Contains((q, OppositeDir(d)))) continue; // under an overpass
                    if (!cellMap.TryGetValue(new Vector2Int(q.x, q.y), out var qe)) continue; // not a conveyor

                    var qSeg = _em.GetComponentData<ConveyorSegmentData>(qe);

                    // The new cell points forward into the existing belt — block the new cell's output.
                    int2 pExitCell = AdjacentCell(p, pSeg.ExitDir);
                    if (pExitCell.x == q.x && pExitCell.y == q.y && !pSeg.OutputBlocked)
                    {
                        pSeg.OutputBlocked = true;
                        _em.SetComponentData(pe, pSeg);
                    }

                    // A split whose output faces the new cell: that's the branch being drawn, keep it.
                    if (_em.HasComponent<BeltSplit>(qe)
                        && BeltSplitRules.Has(_em.GetComponentData<BeltSplit>(qe).Mask, OppositeDir(d)))
                        continue;

                    // The existing belt points into the new cell — block the existing belt's output.
                    int2 qExitCell = AdjacentCell(q, qSeg.ExitDir);
                    if (qExitCell.x == p.x && qExitCell.y == p.y && !qSeg.OutputBlocked)
                    {
                        qSeg.OutputBlocked = true;
                        _em.SetComponentData(qe, qSeg);
                    }
                }
            }
        }

        /// <summary>
        /// Removes the conveyor segment at (x, y), if one exists, then rebuilds connectivity so the
        /// remaining segments re-derive their tails/heads (inbounds of the removed cell become
        /// tails; its successor becomes a head only if it has no other inbound). Returns true if a
        /// segment was removed. Single source of truth for conveyor removal — shared by
        /// DeconstructController and the placement controller's Destroy mode.
        /// </summary>
        public bool RemoveSegmentAt(int x, int y)
        {
            if (!RemoveSegmentCore(x, y)) return false;
            RebuildTopology();
            conveyorVisualizer?.RefreshAll();
            GameLogger.Develop($"[ConveyorPlacer] Removed conveyor segment at ({x},{y}).");
            return true;
        }

        /// <summary>
        /// Removes every segment on <paramref name="cells"/> (a building placed over belts, #648), then rebuilds
        /// connectivity once: what is left of each chain re-derives its heads and tails, and an overpass loses its
        /// span when either ramp goes. Items on the removed tiles are dropped, as when a belt is deconstructed.
        /// Returns how many segments were removed.
        /// </summary>
        public int RemoveSegmentsAt(IReadOnlyList<Vector2Int> cells)
        {
            if (cells == null) return 0;
            int removed = 0;
            foreach (var c in cells)
                if (RemoveSegmentCore(c.x, c.y)) removed++;
            if (removed == 0) return 0;
            RebuildTopology();
            conveyorVisualizer?.RefreshAll();
            GameLogger.Develop($"[ConveyorPlacer] Removed {removed} conveyor segment(s) under a building.");
            return removed;
        }

        /// <summary>Destroys the segment at (x, y) and its overpass, without relinking. False when there is none.</summary>
        private bool RemoveSegmentCore(int x, int y)
        {
            if (!_queryReady) return false;

            var entities = _segmentQuery.ToEntityArray(Allocator.Temp);
            Entity target = Entity.Null;
            for (int i = 0; i < entities.Length; i++)
            {
                var s = _em.GetComponentData<ConveyorSegmentData>(entities[i]);
                if (s.Cell.x == x && s.Cell.y == y) { target = entities[i]; break; }
            }
            entities.Dispose();

            if (target == Entity.Null) return false;

            // Removing either ramp takes the overpass down. The other ramp stays as a plain belt; a ramp-up left behind
            // is a dead end, so it doesn't drop onto whatever belt ran underneath.
            var cell = new int2(x, y);
            if (_em.HasComponent<BeltBridge>(target))
            {
                var b = _em.GetComponentData<BeltBridge>(target);
                UnregisterSpan(new Vector2Int(x, y), new Vector2Int(b.Exit.x, b.Exit.y));
            }
            foreach (var kv in Bridges())
            {
                if (!kv.Value.Equals(cell)) continue;
                var up = SegmentAt(new Vector2Int(kv.Key.x, kv.Key.y));
                UnregisterSpan(new Vector2Int(kv.Key.x, kv.Key.y), new Vector2Int(x, y));
                _em.RemoveComponent<BeltBridge>(up);
                var us = _em.GetComponentData<ConveyorSegmentData>(up);
                us.OutputBlocked = true;
                _em.SetComponentData(up, us);
                if (_em.HasBuffer<ConveyorItem>(up)) _em.GetBuffer<ConveyorItem>(up).Clear();   // they were in the air
            }

            _em.DestroyEntity(target);
            GridOccupancy.Instance?.UnregisterConveyor(x, y);
            conveyorVisualizer?.RemoveBelt(x, y);
            return true;
        }

        // ----------------------------------------------------------------
        // Belt splits (press-and-hold on a belt, BeltSplitCard)
        // ----------------------------------------------------------------

        /// <summary>The belt segment at <paramref name="cell"/>, or Entity.Null.</summary>
        private Entity SegmentAt(Vector2Int cell)
        {
            if (!_queryReady) return Entity.Null;
            var entities = _segmentQuery.ToEntityArray(Allocator.Temp);
            Entity found = Entity.Null;
            for (int i = 0; i < entities.Length && found == Entity.Null; i++)
            {
                var s = _em.GetComponentData<ConveyorSegmentData>(entities[i]);
                if (s.Cell.x == cell.x && s.Cell.y == cell.y) found = entities[i];
            }
            entities.Dispose();
            return found;
        }

        /// <summary>Every overpass: ramp-up cell → ramp-down cell.</summary>
        public Dictionary<int2, int2> Bridges()
        {
            var map = new Dictionary<int2, int2>();
            if (!_queryReady) return map;
            var entities = _segmentQuery.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < entities.Length; i++)
            {
                if (!_em.HasComponent<BeltBridge>(entities[i])) continue;
                map[_em.GetComponentData<ConveyorSegmentData>(entities[i]).Cell] = _em.GetComponentData<BeltBridge>(entities[i]).Exit;
            }
            entities.Dispose();
            return map;
        }

        /// <summary>True when <paramref name="cell"/> is either ramp of an overpass.</summary>
        public bool IsOverpassRamp(Vector2Int cell)
        {
            var c = new int2(cell.x, cell.y);
            foreach (var kv in Bridges())
                if (kv.Key.Equals(c) || kv.Value.Equals(c)) return true;
            return false;
        }

        // The tiles under a span are no longer under it.
        private static void UnregisterSpan(Vector2Int up, Vector2Int down)
        {
            if (GridOccupancy.Instance == null || !OverpassRules.IsStraight(up, down)) return;
            foreach (var c in OverpassRules.CrossedCells(up, down)) GridOccupancy.Instance.UnregisterOverpass(c.x, c.y);
        }

        /// <summary>True when a belt (not a stream) sits at <paramref name="cell"/>.</summary>
        public bool HasBeltAt(Vector2Int cell)
        {
            var e = SegmentAt(cell);
            return e != Entity.Null && !_em.HasComponent<StreamSegment>(e);
        }

        /// <summary>
        /// What the split card needs about the belt at <paramref name="cell"/>: which sides feed it (can't be outputs),
        /// its current output mask (just its ExitDir when it isn't a split yet) and the weights (1 where unset).
        /// </summary>
        public bool TryGetSplitInfo(Vector2Int cell, out int inboundMask, out int outputMask, out int[] weights, out bool isSplit)
        {
            inboundMask = 0; outputMask = 0; weights = new[] { 1, 1, 1, 1 }; isSplit = false;
            var e = SegmentAt(cell);
            if (e == Entity.Null || IsOverpassRamp(cell)) return false;   // ramps don't split
            var seg = _em.GetComponentData<ConveyorSegmentData>(e);
            inboundMask = InboundMaskOf(seg);
            if (_em.HasComponent<BeltSplit>(e))
            {
                var split = _em.GetComponentData<BeltSplit>(e);
                isSplit    = true;
                outputMask = split.Mask;
                for (int d = 0; d < 4; d++) weights[d] = BeltSplitRules.ClampWeight(split.Weight(d));
            }
            else outputMask = 1 << seg.ExitDir;
            return true;
        }

        /// <summary>
        /// Makes the belt at <paramref name="cell"/> a split to the sides in <paramref name="mask"/> with these weights
        /// (N, E, S, W). Sides that feed the tile are dropped; fewer than two outputs removes the split. The tile's
        /// ExitDir moves onto an output if it isn't one.
        /// </summary>
        public bool SetSplit(Vector2Int cell, int mask, IReadOnlyList<int> weights)
        {
            var e = SegmentAt(cell);
            if (e == Entity.Null || _em.HasComponent<StreamSegment>(e) || IsOverpassRamp(cell)) return false;
            var seg = _em.GetComponentData<ConveyorSegmentData>(e);
            int allowedMask = mask & BeltSplitRules.AllowedOutputs(InboundMaskOf(seg));
            if (BeltSplitRules.Count(allowedMask) == 1)
            {
                // Down to one side: a plain belt again, leaving by that side.
                int only = 0;
                for (int d = 0; d < 4; d++) if (BeltSplitRules.Has(allowedMask, d)) only = d;
                if (_em.HasComponent<BeltSplit>(e)) _em.RemoveComponent<BeltSplit>(e);
                seg.ExitDir = only;
                seg.OutputBlocked = false;
                _em.SetComponentData(e, seg);
                ClearPlannedExits(e);
                RebuildTopology();
                conveyorVisualizer?.RefreshAll();
                return true;
            }
            if (!BeltSplitRules.Normalize(mask, InboundMaskOf(seg), out int valid)) return ClearSplit(cell);

            var split = _em.HasComponent<BeltSplit>(e) ? _em.GetComponentData<BeltSplit>(e) : default;
            split.Mask = (byte)valid;
            for (int d = 0; d < 4; d++)
            {
                bool on = BeltSplitRules.Has(valid, d);
                split.SetWeight(d, on ? BeltSplitRules.ClampWeight(weights != null && d < weights.Count ? weights[d] : 1) : 0);
                if (!on) { split.SetCredit(d, 0); split.SetFilter(d, 0); }
            }
            if (_em.HasComponent<BeltSplit>(e)) _em.SetComponentData(e, split);
            else                                _em.AddComponentData(e, split);

            if (!BeltSplitRules.Has(valid, seg.ExitDir))
            {
                for (int d = 0; d < 4; d++) if (BeltSplitRules.Has(valid, d)) { seg.ExitDir = d; break; }
                seg.OutputBlocked = false;
                _em.SetComponentData(e, seg);
            }
            ClearPlannedExits(e);
            RebuildTopology();
            conveyorVisualizer?.RefreshAll();
            return true;
        }

        /// <summary>The item filter on each side of the split at <paramref name="cell"/> (N, E, S, W; 0 = anything).</summary>
        public int[] SplitFilters(Vector2Int cell)
        {
            var f = new int[4];
            var e = SegmentAt(cell);
            if (e == Entity.Null || !_em.HasComponent<BeltSplit>(e)) return f;
            var split = _em.GetComponentData<BeltSplit>(e);
            for (int d = 0; d < 4; d++) f[d] = BeltSplitRules.Has(split.Mask, d) ? split.Filter(d) : 0;
            return f;
        }

        /// <summary>
        /// Belt Filters: sends only <paramref name="itemId"/> out of side <paramref name="dir"/> of the split at
        /// <paramref name="cell"/> (0 = anything). False when there is no split there or the side isn't one of its
        /// outputs. Items already heading somewhere re-pick their exit under the new filters.
        /// </summary>
        public bool SetSplitFilter(Vector2Int cell, int dir, int itemId)
        {
            var e = SegmentAt(cell);
            if (e == Entity.Null || !_em.HasComponent<BeltSplit>(e)) return false;
            var split = _em.GetComponentData<BeltSplit>(e);
            if (!BeltSplitRules.Has(split.Mask, dir)) return false;
            split.SetFilter(dir, itemId);
            _em.SetComponentData(e, split);
            ClearPlannedExits(e);
            conveyorVisualizer?.RefreshAll();
            return true;
        }

        /// <summary>Turns the split at <paramref name="cell"/> back into a plain belt (its ExitDir output stays).</summary>
        public bool ClearSplit(Vector2Int cell)
        {
            var e = SegmentAt(cell);
            if (e == Entity.Null || !_em.HasComponent<BeltSplit>(e)) return false;
            _em.RemoveComponent<BeltSplit>(e);
            ClearPlannedExits(e);
            RebuildTopology();
            conveyorVisualizer?.RefreshAll();
            return true;
        }

        /// <summary>Restores saved splits (load), after every chain is placed.</summary>
        public void ApplySplits(IReadOnlyList<BeltSplitData> splits)
        {
            if (!_queryReady || splits == null || splits.Count == 0) return;
            var byCell = new Dictionary<int2, BeltSplitData>();
            foreach (var sd in splits) byCell[new int2(sd.X, sd.Y)] = sd;

            var entities = _segmentQuery.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < entities.Length; i++)
            {
                var s = _em.GetComponentData<ConveyorSegmentData>(entities[i]);
                if (!byCell.TryGetValue(s.Cell, out var sd) || BeltSplitRules.Count(sd.Mask) < BeltSplitRules.MinOutputs) continue;
                var split = new BeltSplit { Mask = (byte)sd.Mask };
                for (int d = 0; d < 4; d++)
                {
                    bool on = BeltSplitRules.Has(sd.Mask, d);
                    split.SetWeight(d, on ? BeltSplitRules.ClampWeight(sd.Weight(d)) : 0);
                    split.SetFilter(d, on ? sd.Filter(d) : 0);
                }
                if (_em.HasComponent<BeltSplit>(entities[i])) _em.SetComponentData(entities[i], split);
                else                                          _em.AddComponentData(entities[i], split);
                if (!BeltSplitRules.Has(sd.Mask, s.ExitDir))
                {
                    for (int d = 0; d < 4; d++) if (BeltSplitRules.Has(sd.Mask, d)) { s.ExitDir = d; break; }
                    _em.SetComponentData(entities[i], s);
                }
            }
            entities.Dispose();
            RebuildTopology();
            conveyorVisualizer?.RefreshAll();
        }

        /// <summary>Every live split, for the save.</summary>
        public List<BeltSplitData> CollectSplits()
        {
            var list = new List<BeltSplitData>();
            if (!_queryReady) return list;
            var entities = _segmentQuery.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < entities.Length; i++)
            {
                if (!_em.HasComponent<BeltSplit>(entities[i])) continue;
                var s     = _em.GetComponentData<ConveyorSegmentData>(entities[i]);
                var split = _em.GetComponentData<BeltSplit>(entities[i]);
                list.Add(new BeltSplitData
                {
                    X = s.Cell.x, Y = s.Cell.y, Mask = split.Mask,
                    W0 = split.W0, W1 = split.W1, W2 = split.W2, W3 = split.W3,
                    F0 = split.F0, F1 = split.F1, F2 = split.F2, F3 = split.F3,
                });
            }
            entities.Dispose();
            return list;
        }

        // Which sides feed this tile: belts (and split outputs) pointing at it, and an adjacent building output.
        private int InboundMaskOf(ConveyorSegmentData seg)
        {
            SnapshotBelts(out _, out var cellExit, out var splitMasks);
            var links = ConveyorTopology.Compute(cellExit, null, splitMasks, Bridges());
            int mask = links.TryGetValue(seg.Cell, out var l) ? l.InboundMask : 0;
            if (seg.IsChainHead) mask |= 1 << OppositeDir(seg.EntryDir);   // the building it pulls from
            return mask;
        }

        // Items already on the tile forget their planned exit (the outputs changed).
        private void ClearPlannedExits(Entity e)
        {
            if (!_em.HasBuffer<ConveyorItem>(e)) return;
            var buf = _em.GetBuffer<ConveyorItem>(e);
            for (int k = 0; k < buf.Length; k++) { var it = buf[k]; it.OutEdge = 0; buf[k] = it; }
        }

        // ----------------------------------------------------------------
        // Topology — derive all links from per-cell ExitDir geometry
        // ----------------------------------------------------------------

        private void RebuildTopology()
        {
            RelinkAll();
            TryAutoTurnEnds();
        }

        /// <summary>
        /// Rebuilds NextSegment / PrevSegment / EntryDir / IsChainHead for every segment from each
        /// cell's ExitDir, via the pure <see cref="ConveyorTopology"/> solver. A cell outputs to the
        /// segment in its ExitDir neighbour (if any); its inbounds are the segments whose ExitDir
        /// points back at it. A cell with no inbound is a chain head. The primary (first) inbound
        /// drives EntryDir and PrevSegment; heads default to EntryDir == ExitDir (straight) until
        /// auto-turn adjusts them.
        /// </summary>
        private void RelinkAll()
        {
            if (!_queryReady) return;

            var entities = _segmentQuery.ToEntityArray(Allocator.Temp);
            var cellMap  = new Dictionary<int2, Entity>(entities.Length);
            var data     = new Dictionary<Entity, ConveyorSegmentData>(entities.Length);
            var cellExit = new Dictionary<int2, int>(entities.Length);
            var blocked  = new HashSet<int2>();
            var splits   = new Dictionary<int2, int>();

            for (int i = 0; i < entities.Length; i++)
            {
                var s = _em.GetComponentData<ConveyorSegmentData>(entities[i]);
                cellMap[s.Cell]   = entities[i];
                data[entities[i]] = s;
                cellExit[s.Cell]  = s.ExitDir;
                if (s.OutputBlocked) blocked.Add(s.Cell);
                if (_em.HasComponent<BeltSplit>(entities[i]))
                    splits[s.Cell] = _em.GetComponentData<BeltSplit>(entities[i]).Mask;
            }

            var links = ConveyorTopology.Compute(cellExit, blocked, splits, Bridges());

            foreach (var kv in data)
            {
                Entity e = kv.Key;
                var    s = kv.Value;
                var    l = links[s.Cell];

                s.NextSegment = (l.HasOutput && cellMap.TryGetValue(l.OutputCell, out var ne)) ? ne : Entity.Null;

                if (l.InboundCount > MaxInbounds)
                    GameLogger.Warning($"[ConveyorPlacer] Cell {s.Cell} has {l.InboundCount} inbound " +
                        $"conveyors (>{MaxInbounds}); merge cap exceeded.");

                if (l.IsHead)
                {
                    s.IsChainHead = true;
                    s.PrevSegment = Entity.Null;
                    s.EntryDir    = s.ExitDir;             // straight by default
                }
                else
                {
                    s.IsChainHead = false;
                    s.PrevSegment = (l.HasPrimaryInbound && cellMap.TryGetValue(l.PrimaryInboundCell, out var pe))
                        ? pe : Entity.Null;
                    s.EntryDir    = l.PrimaryInboundExitDir; // travel dir of the primary inbound
                }

                _em.SetComponentData(e, s);
            }

            entities.Dispose();
        }

        /// <summary>
        /// Orients dead-end cells toward adjacent building ports so the flow always looks natural:
        ///   - a TAIL (no conveyor successor) whose neighbour is a building Input facing it turns its
        ///     ExitDir toward that input (90° if the flow was perpendicular);
        ///   - a HEAD whose neighbour is a building Output facing it sets its EntryDir from that side
        ///     so the current visually emerges from the building.
        /// The matching convention mirrors ConveyorSystem (input Facing == approach dir; output
        /// Facing == OppositeDir of the head's approach). Deterministic, so it re-runs identically on
        /// load. Must run AFTER RelinkAll (it only adjusts ExitDir/EntryDir, never the links).
        /// </summary>
        private void TryAutoTurnEnds()
        {
            if (!_queryReady) return;

            var bldgEntities = _buildingQuery.ToEntityArray(Allocator.Temp);
            if (bldgEntities.Length == 0) { bldgEntities.Dispose(); return; }

            var buildingMap = new Dictionary<int2, Entity>(bldgEntities.Length * 2);
            for (int i = 0; i < bldgEntities.Length; i++)
            {
                var pos = _em.GetComponentData<GridPosition>(bldgEntities[i]).Cell;
                buildingMap[pos] = bldgEntities[i];
                if (_em.HasComponent<BuildingFootprint>(bldgEntities[i]))
                {
                    var fp = _em.GetComponentData<BuildingFootprint>(bldgEntities[i]);
                    for (int dx = 0; dx < fp.Width;  dx++)
                    for (int dy = 0; dy < fp.Height; dy++)
                        buildingMap[new int2(pos.x + dx, pos.y + dy)] = bldgEntities[i];
                }
            }
            bldgEntities.Dispose();

            var segEntities = _segmentQuery.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < segEntities.Length; i++)
            {
                var e = segEntities[i];
                var s = _em.GetComponentData<ConveyorSegmentData>(e);
                int2 cell = s.Cell;
                bool changed = false;

                // Tail: turn output toward an adjacent building input facing this cell (never a split: its
                // ExitDir is one of the outputs the player chose).
                if (s.NextSegment == Entity.Null && !_em.HasComponent<BeltSplit>(e))
                {
                    int newExit = ConveyorAutoTurn.TailExit(s.ExitDir, dir =>
                    {
                        int2 cand = AdjacentCell(cell, dir);
                        return buildingMap.TryGetValue(cand, out var b) && HasMatchingPort(b, cand, dir, PortType.Input);
                    });
                    if (newExit != s.ExitDir) { s.ExitDir = newExit; changed = true; }
                }

                // Head: receive flow from an adjacent building output facing this cell.
                if (s.IsChainHead)
                {
                    int newEntry = ConveyorAutoTurn.HeadEntry(s.EntryDir, dir =>
                    {
                        int2 cand = AdjacentCell(cell, dir);
                        return buildingMap.TryGetValue(cand, out var b) && HasMatchingPort(b, cand, OppositeDir(dir), PortType.Output);
                    });
                    if (newEntry != s.EntryDir) { s.EntryDir = newEntry; changed = true; }
                }

                if (changed) _em.SetComponentData(e, s);
            }
            segEntities.Dispose();
        }

        private bool HasMatchingPort(Entity building, int2 portCell, int dir, PortType required)
        {
            if (!_em.HasBuffer<PlacedPortData>(building)) return false;
            var ports = _em.GetBuffer<PlacedPortData>(building, isReadOnly: true);
            for (int i = 0; i < ports.Length; i++)
            {
                var p = ports[i];
                if (p.PortType != (int)required) continue;
                if (p.CellX != portCell.x || p.CellY != portCell.y) continue;
                if (p.Facing == dir) return true;
            }
            return false;
        }

        // ----------------------------------------------------------------
        // Helpers
        // ----------------------------------------------------------------

        /// <summary>Returns the OutputDirection of the step from 'from' to 'to'.</summary>
        public static OutputDirection TravelDir(Vector2Int from, Vector2Int to)
        {
            int dx = to.x - from.x;
            int dy = to.y - from.y;

            if (Mathf.Abs(dx) >= Mathf.Abs(dy))
                return dx >= 0 ? OutputDirection.East : OutputDirection.West;
            else
                return dy >= 0 ? OutputDirection.North : OutputDirection.South;
        }

        private static int2 AdjacentCell(int2 cell, int dir)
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
