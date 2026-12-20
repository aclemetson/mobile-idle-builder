using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Serializes and restores the placed-building grid and conveyor chains.
    /// FlushToSave() is called by SaveManager.SaveLocal() to snapshot ECS → SaveData.
    /// LoadGrid() is called by ECSLoadBridge after ECS singletons are confirmed ready.
    /// </summary>
    [DefaultExecutionOrder(-40)]
    public class GridSaveService : SingletonMonoBehaviour<GridSaveService>
    {
        protected override bool PersistAcrossScenes => false;

        [SerializeField] BuildingPlacementController placementController;

        EntityManager _em;
        EntityQuery   _buildingQuery;
        EntityQuery   _conveyorQuery;
        bool          _ecsReady;

        protected override void Awake()
        {
            base.Awake();
        }

        void Start()
        {
            if (Instance != this) return;

            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null) return;

            _em = world.EntityManager;
            _buildingQuery = _em.CreateEntityQuery(
                ComponentType.ReadOnly<BuildingData>(),
                ComponentType.ReadOnly<GridPosition>());
            _conveyorQuery = _em.CreateEntityQuery(
                ComponentType.ReadOnly<ConveyorSegmentData>());
            _ecsReady = true;
        }

        // ── Clear path ───────────────────────────────────────────────────

        /// <summary>
        /// Destroys all building and conveyor ECS entities, releases grid occupancy,
        /// and removes their visuals. Called by tutorial skip before applying a preset in-place.
        /// </summary>
        public void ClearGrid()
        {
            if (!_ecsReady) return;

            var buildingVisualizer = FindAnyObjectByType<BuildingVisualizer>();
            var conveyorVisualizer  = FindAnyObjectByType<ConveyorVisualizer>();

            var buildingEntities = _buildingQuery.ToEntityArray(Allocator.Temp);
            foreach (var e in buildingEntities)
            {
                var gp = _em.GetComponentData<GridPosition>(e);
                int fw = 1, fh = 1;
                if (_em.HasComponent<BuildingFootprint>(e))
                {
                    var fp = _em.GetComponentData<BuildingFootprint>(e);
                    fw = fp.Width;
                    fh = fp.Height;
                }

                // Preserve entropy sinks (Maxwell's Demon) — they're baked from the SubScene, and
                // LoadGrid deliberately refuses to re-place them, so destroying one here would
                // leave the grid with no Demon at all.
                if (_em.HasComponent<DemonTag>(e))
                {
                    GridOccupancy.Instance?.RegisterRect(gp.Cell.x, gp.Cell.y, fw, fh);
                    continue;
                }

                GridOccupancy.Instance?.ReleaseRect(gp.Cell.x, gp.Cell.y, fw, fh);
                buildingVisualizer?.RemoveBuilding(gp.Cell.x, gp.Cell.y);
                _em.DestroyEntity(e);
            }
            buildingEntities.Dispose();

            var convEntities = _conveyorQuery.ToEntityArray(Allocator.Temp);
            foreach (var e in convEntities)
            {
                var seg = _em.GetComponentData<ConveyorSegmentData>(e);
                GridOccupancy.Instance?.UnregisterConveyor(seg.Cell.x, seg.Cell.y);
                if (_em.HasComponent<BeltBridge>(e) && GridOccupancy.Instance != null)
                {
                    // The tiles under its overpass are open to buildings again.
                    var b    = _em.GetComponentData<BeltBridge>(e);
                    var up   = new Vector2Int(seg.Cell.x, seg.Cell.y);
                    var down = new Vector2Int(b.Exit.x, b.Exit.y);
                    if (OverpassRules.IsStraight(up, down))
                        foreach (var c in OverpassRules.CrossedCells(up, down)) GridOccupancy.Instance.UnregisterOverpass(c.x, c.y);
                }
                conveyorVisualizer?.RemoveBelt(seg.Cell.x, seg.Cell.y);
                _em.DestroyEntity(e);
            }
            convEntities.Dispose();

            FindAnyObjectByType<FieldGenerator>()?.ClearAllFields();
            Crew.CrewNavHost.Resync(_em);   // the map has no buildings (but a kept Demon) now (C4a)
        }

        /// <summary>
        /// Returns the total entropyCost of all buildings currently in the grid save data,
        /// using the building catalogue from placementController. Used by tutorial skip to
        /// mirror the BaseCurrency→TotalEntropySpent transfer that OnBuildingPlaced would do.
        /// </summary>
        public long ComputeGridBuildingCost()
        {
            var save = SaveManager.Instance?.Current;
            var grid = EnsureActiveGrid(save);
            if (grid?.buildings == null) return 0;
            if (placementController?.availableBuildings == null) return 0;

            var lookup = new Dictionary<int, int>();
            foreach (var entry in placementController.availableBuildings)
                if (entry.building != null)
                    lookup[entry.building.buildingId] = entry.building.entropyCost;

            long total = 0;
            foreach (var bsd in grid.buildings)
                if (lookup.TryGetValue(bsd.buildingId, out int cost))
                    total += cost;

            return total;
        }

        // ── Restore eligibility ───────────────────────────────────────────

        /// <summary>
        /// True if a saved building entry may be re-placed on load.
        ///
        /// The entropy sink (Maxwell's Demon) is baked from the SubScene on every launch, so it must
        /// never be restored from save data: the save's entry records whatever cell the bake used when
        /// it was written, and re-placing it stands a SECOND Demon up alongside the baked one — at a
        /// different cell the moment the bake moves. It is still WRITTEN to the save (FlushToSave), both
        /// because its entry mirrors the live baked entity and because IdleGraphAnalyzer needs it to
        /// mark the chains that end at the Demon for offline earnings.
        /// </summary>
        internal static bool IsRestorable(BuildingSO building) =>
            building != null && !building.IsFixedSink;

        /// <summary>
        /// The catalogue entry for a saved building id. An id the database no longer has (the Materials Forge, split into
        /// six buildings in C3) is skipped with one warning: no entity, no occupancy, no exception.
        /// </summary>
        internal static bool TryFindEntry(Dictionary<int, BuildingPlacementController.BuildingEntry> lookup, int buildingId,
                                          out BuildingPlacementController.BuildingEntry entry)
        {
            if (lookup.TryGetValue(buildingId, out entry)) return true;
            GameLogger.Warning($"[GridSaveService] buildingId {buildingId} not in availableBuildings — skipped.");
            return false;
        }

        /// <summary>
        /// A saved building that no longer fits anywhere near its old anchor (its footprint grew) is
        /// dropped and its placement cost returned, so the player loses nothing. Every LoadGrid caller
        /// runs after ECSLoadBridge.ApplyLoadedSave has copied the currency into ECS (SaveApplied is only
        /// raised after LoadGrid), and the next flush writes ECS back over the save, so the refund must
        /// land in ECS. The save gets it too, in case the app closes before that flush.
        /// </summary>
        private void RefundUnplaceable(SaveData save, BuildingSO building, Vector2Int anchor)
        {
            // Crew world: the building was bought with money, so the refund is money (C2b).
            if (_ecsReady && MoneyWallet.IsLive(_em))
            {
                long dollars = MoneyWallet.PlacementMoney(building);
                GameLogger.Warning($"[GridSaveService] {building.id} at ({anchor.x},{anchor.y}) no longer fits; removed and refunded ${dollars}.");
                if (save?.currentRun != null) save.currentRun.money += dollars;
                using var mq = MoneyWallet.CreateQuery(_em);
                MoneyWallet.Refund(mq, dollars);
                return;
            }

            long refund = building.entropyCost;
            GameLogger.Warning($"[GridSaveService] {building.id} at ({anchor.x},{anchor.y}) no longer fits " +
                               $"its {building.footprint.x}x{building.footprint.y} footprint; removed and refunded {refund}e.");

            if (save?.currentRun != null)
                save.currentRun.baseCurrency += refund;

            using var q = _em.CreateEntityQuery(typeof(PlayerProgressData));
            if (q.CalculateEntityCount() != 1) return;
            var p = q.GetSingleton<PlayerProgressData>();
            p.BaseCurrency += refund;
            q.SetSingleton(p);
        }

        /// <summary>
        /// Removes saved fields that belong to another world than <paramref name="worldId"/>. Fields are only ever
        /// generated or sold in their own world, so one found elsewhere got there by mistake. Keeps ids that
        /// <paramref name="known"/> lacks, and everything when the world is unknown. Returns how many were removed.
        /// </summary>
        internal static int RemoveForeignFields(List<FieldSaveData> saved, string worldId, IEnumerable<FieldSO> known)
        {
            if (saved == null || saved.Count == 0 || string.IsNullOrEmpty(worldId) || known == null) return 0;
            var foreignIds = new HashSet<string>();
            foreach (var f in known)
                if (f != null && !WorldGate.FieldInWorld(f, worldId)) foreignIds.Add(f.id);
            return saved.RemoveAll(s => s != null && foreignIds.Contains(s.fieldId));
        }

        // ── Multi-grid migration ──────────────────────────────────────────

        /// <summary>
        /// Returns the active site's grid, migrating legacy single-grid saves in place.
        /// On a pre-multi-grid save, seeds grids[0] with the SAME object as the legacy
        /// 'grid' so the two alias and stay in sync. Keeps 'grid' mirroring grids[0] while
        /// the origin site (index 0) is active, so an older build can still read the save.
        /// All grid access in this service goes through here. Returns null if no run.
        /// </summary>
        internal static GridSaveData EnsureActiveGrid(SaveData save)
        {
            var run = save?.currentRun;
            if (run == null) return null;

            run.grids ??= new List<GridSaveData>();
            if (run.grids.Count == 0)
                run.grids.Add(run.grid ?? new GridSaveData());

            if (run.activeSiteIndex < 0 || run.activeSiteIndex >= run.grids.Count)
                run.activeSiteIndex = 0;

            var active = run.grids[run.activeSiteIndex];
            if (run.activeSiteIndex == 0)
                run.grid = active;   // legacy mirror

            return active;
        }

        /// <summary>
        /// Ensures <c>run.grids</c> has an entry for <paramref name="siteIndex"/>, padding with
        /// empty grids as needed, and returns that grid. Used when unlocking/switching to a site
        /// whose grid has never been created. grids[0] still aliases the legacy 'grid'.
        /// </summary>
        internal static GridSaveData EnsureSiteGrid(SaveData save, int siteIndex)
        {
            EnsureActiveGrid(save);                 // guarantees grids[0] exists + clamps index
            var run = save?.currentRun;
            if (run == null || siteIndex < 0) return null;

            while (run.grids.Count <= siteIndex)
                run.grids.Add(new GridSaveData());

            return run.grids[siteIndex];
        }

        // ── Save path ─────────────────────────────────────────────────────

        /// <summary>Called by SaveManager.SaveLocal() before writing to disk.</summary>
        public void FlushToSave()
        {
            if (!_ecsReady) return;

            var save = SaveManager.Instance?.Current;
            var grid = EnsureActiveGrid(save);
            if (grid == null) return;

            grid.buildings.Clear();
            grid.conveyors.Clear();
            grid.blockedOutputs = null;
            grid.atp = AtpFloating;
            grid.splits         = null;
            grid.splitFilters   = null;

            // --- Buildings ---
            // The entropy sink IS persisted (its entry mirrors the live baked entity, and the idle
            // graph needs it to mark chains that end at the Demon) but it is never restored — see
            // the isEntropySink skip in LoadGrid.
            var entities = _buildingQuery.ToEntityArray(Allocator.Temp);
            foreach (var e in entities)
            {
                var bd  = _em.GetComponentData<BuildingData>(e);
                var gp  = _em.GetComponentData<GridPosition>(e);
                var rpd = _em.GetComponentData<RecipeProcessData>(e);

                var bsd = new BuildingSaveData
                {
                    buildingId      = bd.BuildingType,
                    recipeId        = rpd.RecipeID,
                    position        = new[] { gp.Cell.x, gp.Cell.y },
                    level           = bd.UpgradeLevel,
                    storageLevel    = bd.StorageUpgradeLevel,
                    inputLevel      = bd.InputUpgradeLevel,
                    rotation        = 0,
                    flipped         = false,
                    outputDirection = -1
                };

                if (_em.HasComponent<BuildingTransformData>(e))
                {
                    var bt = _em.GetComponentData<BuildingTransformData>(e);
                    bsd.rotation = bt.Rotation;
                    bsd.flipped  = bt.Flipped;
                }

                if (_em.HasComponent<OutputDirectionData>(e))
                    bsd.outputDirection = _em.GetComponentData<OutputDirectionData>(e).Direction;

                if (_em.HasBuffer<OutputPortFilter>(e))
                    bsd.portFilters = PortFilterRules.Flatten(
                        FilterSystem.ReadRules(_em.GetBuffer<OutputPortFilter>(e, isReadOnly: true)));

                if (_em.HasComponent<StreamStack>(e))
                    bsd.stackSize = _em.GetComponentData<StreamStack>(e).Size;

                if (_em.HasComponent<BuildingStack>(e))
                {
                    var st = _em.GetComponentData<BuildingStack>(e);
                    bsd.stackHeight = st.Height;
                    bsd.stackLevel  = st.Level;
                }

                if (_em.HasComponent<LivingBuilding>(e))
                    bsd.keepOutput = _em.GetComponentData<LivingBuilding>(e).Keep != 0;

                if (_em.HasBuffer<StorageTarget>(e))
                    bsd.storageTargets = StorageRules.Flatten(StorageSystem.ReadTargets(_em, e));

                bsd.inputOff = _em.HasComponent<InputOff>(e);
                bsd.buildWork = _em.HasComponent<UnderConstruction>(e) ? _em.GetComponentData<UnderConstruction>(e).WorkLeft : 0f;
                bsd.crewWear  = _em.HasComponent<CrewCondition>(e) ? Mathf.Clamp(CrewWear.Full - _em.GetComponentData<CrewCondition>(e).Value, 0f, CrewWear.Full) : 0f;

                grid.buildings.Add(bsd);
            }
            entities.Dispose();

            // --- Conveyors — walk chains from IsChainHead = true ---
            var convEntities = _conveyorQuery.ToEntityArray(Allocator.Temp);
            var segMap = new Dictionary<Entity, ConveyorSegmentData>(convEntities.Length);
            foreach (var e in convEntities)
                segMap[e] = _em.GetComponentData<ConveyorSegmentData>(e);
            convEntities.Dispose();

            // Belt splits: their branches start on a tile the split feeds (not a chain head), so each branch is
            // also saved as a chain from its first tile; the splits themselves are re-applied after loading.
            var cellToSeg   = new Dictionary<int2, Entity>(segMap.Count);
            foreach (var kv in segMap) cellToSeg[kv.Value.Cell] = kv.Key;
            var chainStarts = new List<Entity>();
            var splitList   = new List<BeltSplitData>();
            foreach (var kv in segMap)
            {
                if (kv.Value.IsChainHead) chainStarts.Add(kv.Key);
                if (!_em.HasComponent<BeltSplit>(kv.Key)) continue;
                var split = _em.GetComponentData<BeltSplit>(kv.Key);
                splitList.Add(new BeltSplitData
                {
                    X = kv.Value.Cell.x, Y = kv.Value.Cell.y, Mask = split.Mask,
                    W0 = split.W0, W1 = split.W1, W2 = split.W2, W3 = split.W3,
                    F0 = split.F0, F1 = split.F1, F2 = split.F2, F3 = split.F3,
                });
                for (int d = 0; d < 4; d++)
                {
                    if (!BeltSplitRules.Has(split.Mask, d)) continue;
                    var c = kv.Value.Cell + (d == 0 ? new int2(0, 1) : d == 1 ? new int2(1, 0) : d == 2 ? new int2(0, -1) : new int2(-1, 0));
                    if (cellToSeg.TryGetValue(c, out var branch) && branch != kv.Value.NextSegment
                        && !segMap[branch].IsChainHead && !chainStarts.Contains(branch))
                        chainStarts.Add(branch);
                }
            }
            grid.splits       = BeltSplitRules.Flatten(splitList);
            grid.splitFilters = BeltSplitRules.FlattenFilters(splitList);

            foreach (var start in chainStarts)
            {
                var cells = new List<int>();
                var cur   = start;
                int guard = 0;
                while (cur != Entity.Null && segMap.TryGetValue(cur, out var seg) && guard++ < 10000)
                {
                    cells.Add(seg.Cell.x);
                    cells.Add(seg.Cell.y);
                    cur = seg.NextSegment;
                }

                var csd = new ConveyorSaveData { cells = cells.ToArray() };
                // A lone segment has no neighbours to derive facing from on reload, so persist its
                // chosen direction (the chain's first segment = the only segment here).
                if (cells.Count == 2) csd.singleDir = segMap[start].ExitDir;
                grid.conveyors.Add(csd);
            }

            // Persist blocked (dead-end) outputs: chain geometry alone would re-merge these on reload,
            // so record which cells must stay disconnected from the belt their ExitDir points at.
            var blocked = new List<int>();
            foreach (var kv in segMap)
                if (kv.Value.OutputBlocked) { blocked.Add(kv.Value.Cell.x); blocked.Add(kv.Value.Cell.y); }
            grid.blockedOutputs = blocked.Count > 0 ? blocked.ToArray() : null;

            // --- Fields ---
            grid.fields.Clear();
            foreach (var kv in FieldGenerator.GetAllFields())
            {
                var fsd = new FieldSaveData
                {
                    fieldId  = kv.Value.id,
                    position = new[] { kv.Key.x, kv.Key.y }
                };

                // Persist a still-running tap cooldown so it cannot be reset by relaunching.
                var cd = FieldGenerator.GetFieldInstanceAt(kv.Key.x, kv.Key.y)?.Cooldown;
                if (cd != null && cd.IsOnCooldown)
                {
                    fsd.cooldownEndUtc      = cd.EndUtc.ToString("O");
                    fsd.cooldownDurationSec = cd.DurationSec;
                }

                grid.fields.Add(fsd);
            }

            RebuildIdleSnapshot(save);
        }

        // ── Load path ─────────────────────────────────────────────────────

        /// <summary>Called by ECSLoadBridge after ECS entities are confirmed present.</summary>
        /// <param name="forceApply">If true, bypasses the IsNewGame guard (used by tutorial skip on a fresh session).</param>
        /// <summary>
        /// Places the active site's starting buildings (SiteSO.startingBuildings, e.g. Chemistry's Calorimeter
        /// in the centre) once per run: <see cref="GridSaveData.startersPlaced"/> records it, so a starter the
        /// player moved or demolished is not put back. Prestige resets the grids, so each run gets them again.
        /// </summary>
        private void PlaceStartingBuildings(SaveData save, GridSaveData grid)
        {
            if (save == null || grid == null || grid.startersPlaced || !_ecsReady) return;
            var sites = Resources.Load<SiteDatabaseSO>("SiteDatabase")?.allSites;
            int idx   = save.currentRun?.activeSiteIndex ?? 0;
            var site  = sites != null && idx >= 0 && idx < sites.Length ? sites[idx] : null;
            grid.startersPlaced = true;
            if (site?.startingBuildings == null || site.startingBuildings.Count == 0) return;

            var placer = FindAnyObjectByType<BuildingPlacer>();
            if (placer == null || placementController?.availableBuildings == null) return;
            foreach (var sb in site.startingBuildings)
            {
                var entry = System.Array.Find(placementController.availableBuildings,
                                              e => e.building != null && e.building.id == sb.buildingId);
                if (entry.building == null)
                {
                    GameLogger.Warning($"[GridSave] Starting building '{sb.buildingId}' on '{site.id}' not found.");
                    continue;
                }
                if (!placer.PlaceBuilding(sb.x, sb.y, entry.building, null, null, sb.rotation))
                    GameLogger.Warning($"[GridSave] Could not place starting building '{sb.buildingId}' at ({sb.x},{sb.y}).");
            }
            FindAnyObjectByType<BuildingVisualizer>()?.Refresh();
            GameLogger.Info($"[GridSave] Placed {site.startingBuildings.Count} starting building(s) on '{site.id}'.");
        }

        /// <summary>Adds the active site's base ore veins (SiteSO.baseFields, C2d) that the grid lacks (a save from before they existed, a first visit) and marks the ones present.</summary>
        private void EnsureBaseFields(SaveData save)
        {
            if (save == null || !_ecsReady) return;
            var sites = Resources.Load<SiteDatabaseSO>("SiteDatabase")?.allSites;
            int idx   = save.currentRun?.activeSiteIndex ?? 0;
            var site  = sites != null && idx >= 0 && idx < sites.Length ? sites[idx] : null;
            FindAnyObjectByType<FieldGenerator>()?.EnsureBaseFields(site);
            EnsureBaseBuildings(site);
        }

        /// <summary>
        /// Adds the active site's base buildings (SiteSO.baseBuildings, C5a: the truck dock) that are missing: free, at their fixed
        /// cell, on every grid load, so an old save gets its dock. One that stands anywhere already is left alone (it can't be moved).
        /// </summary>
        private void EnsureBaseBuildings(SiteSO site)
        {
            if (site?.baseBuildings == null || site.baseBuildings.Count == 0 || !_ecsReady) return;
            var placer = FindAnyObjectByType<BuildingPlacer>();
            var entries = placementController?.availableBuildings;
            if (placer == null || entries == null) return;

            var placedTypes = new HashSet<int>();
            using (var q = _em.CreateEntityQuery(ComponentType.ReadOnly<BuildingData>()))
            using (var all = q.ToComponentDataArray<BuildingData>(Unity.Collections.Allocator.Temp))
                foreach (var b in all) placedTypes.Add(b.BuildingType);

            BuildingSO Find(string id)
            {
                foreach (var e in entries) if (e.building != null && e.building.id == id) return e.building;
                return null;
            }

            var missing = BaseBuildingRules.Missing(site.baseBuildings,
                id => { var so = Find(id); return so != null && placedTypes.Contains(so.buildingId); },
                bb =>
                {
                    var so = Find(bb.buildingId);
                    if (so == null) return false;
                    var fp = so.footprint;
                    for (int dx = 0; dx < Mathf.Max(1, fp.x); dx++)
                        for (int dy = 0; dy < Mathf.Max(1, fp.y); dy++)
                            if (GridOccupancy.Instance != null && GridOccupancy.Instance.IsOccupied(bb.x + dx, bb.y + dy)) return false;
                    return true;
                });
            int added = 0;
            foreach (var m in missing)
            {
                var so = Find(m.BuildingId);
                if (so != null && placer.PlaceBuilding(m.Cell.x, m.Cell.y, so, null)) added++;
                else GameLogger.Warning($"[GridSave] Could not place base building '{m.BuildingId}' at ({m.Cell.x},{m.Cell.y}).");
            }
            if (added > 0)
            {
                FindAnyObjectByType<BuildingVisualizer>()?.Refresh();
                GameLogger.Info($"[GridSave] Added {added} base building(s) on '{site.id}'.");
            }
        }

        /// <param name="prime">Make the site look like it kept running (belts, building inputs, part-done crafts) even
        /// with <paramref name="forceApply"/>: a world switch. The tutorial-skip path leaves it off and starts empty.</param>
        public void LoadGrid(bool forceApply = false, bool prime = false)
        {
            var save = SaveManager.Instance?.Current;

            // World rules first (stream belts, Demon on/off), so the belts restored below are built
            // for the world they belong to. Runs on scene load and every site/world switch.
            if (save != null && _ecsReady)
            {
                WorldRules.Apply(_em, WorldRules.StreamTransport(save), FindAnyObjectByType<BuildingVisualizer>(),
                    WorldRules.ActiveWorld(save)?.id, WorldRules.LivingWorld(save));
                // Each world runs its own tutorial; the Physics one never runs in Chemistry.
                TutorialFlows.Activate(_em, save, WorldRules.ActiveWorld(save));
            }

            var grid = EnsureActiveGrid(save);
            if (grid == null) return;
            if (_ecsReady) AtpFloating = grid.atp;
            if (!forceApply && SaveManager.Instance.IsNewGame) return;

            // Belt Splitter buildings became belt splits (2026-11-24): turn any still saved into split tiles.
            int convertedSplitters = SplitterMigration.Convert(grid);
            if (convertedSplitters > 0)
                GameLogger.Info($"[GridSaveService] Converted {convertedSplitters} Belt Splitter building(s) into belt splits.");

            // The Filter building was removed (2026-12-08): each saved Filter becomes a belt split with item boxes.
            int convertedFilters = FilterMigration.Convert(grid);
            if (convertedFilters > 0)
                GameLogger.Info($"[GridSaveService] Converted {convertedFilters} Filter building(s) into filtered belt splits.");

            // Living worlds have no belts: a Biology site saved before that keeps its buildings and loses its belts.
            bool living = WorldRules.LivingWorld(save);
            if (living)
            {
                grid.conveyors?.Clear();
                grid.splits = grid.blockedOutputs = grid.splitFilters = null;
            }

            // Repair saves that another world's fields were written into (before 0.8.26, signing in on the first
            // screen left a new game's Physics fields on the map the cloud save loaded onto).
            var liveWorld = WorldRules.ActiveWorld(save);
            var known     = liveWorld != null ? FindAnyObjectByType<FieldGenerator>()?.KnownFields : null;
            int foreign   = RemoveForeignFields(grid.fields, liveWorld?.id, known);
            if (foreign > 0)
                GameLogger.Info($"[GridSaveService] Removed {foreign} field(s) of another world from '{liveWorld.id}'.");

            bool hasBuildings = grid.buildings?.Count > 0;
            bool hasConveyors = grid.conveyors?.Count > 0;
            bool hasFields    = grid.fields?.Count > 0;
            // Fields must restore even with no buildings/conveyors — a build site can hold a
            // generated field layout that the player has not built on yet.
            if (!hasBuildings && !hasConveyors && !hasFields)
            {
                PlaceStartingBuildings(save, grid);
                EnsureBaseFields(save);
                Crew.CrewNavHost.Resync(_em);   // C4a: the loaded map's obstacles
                return;
            }

            var buildingLookup = new Dictionary<int, BuildingPlacementController.BuildingEntry>();
            if (placementController?.availableBuildings != null)
            {
                foreach (var entry in placementController.availableBuildings)
                {
                    if (entry.building != null)
                        buildingLookup[entry.building.buildingId] = entry;
                }
            }

            var buildingPlacer     = FindAnyObjectByType<BuildingPlacer>();
            var conveyorPlacer     = FindAnyObjectByType<ConveyorPlacer>();
            var buildingVisualizer = FindAnyObjectByType<BuildingVisualizer>();

            // --- Restore buildings ---
            if (hasBuildings && buildingPlacer != null)
            {
                // Cells already claimed, so a building whose footprint grew since the save (#275: the
                // Atom Generator went 1x1 -> 2x1) can't land on a neighbour. Belts, fields and the baked
                // Demon are known up front; restored buildings add theirs as they go.
                var claimed = new HashSet<Vector2Int>();
                if (grid.conveyors != null)
                    foreach (var csd in grid.conveyors)
                        for (int i = 0; csd.cells != null && i + 1 < csd.cells.Length; i += 2)
                            claimed.Add(new Vector2Int(csd.cells[i], csd.cells[i + 1]));
                var fieldCells = new HashSet<Vector2Int>();
                if (grid.fields != null)
                    foreach (var f in grid.fields)
                        if (f.position != null && f.position.Length >= 2)
                            fieldCells.Add(new Vector2Int(f.position[0], f.position[1]));
                foreach (var bsd in grid.buildings)
                    if (buildingLookup.TryGetValue(bsd.buildingId, out var sinkEntry) && !IsRestorable(sinkEntry.building))
                        foreach (var c in FootprintFit.Cells(new Vector2Int(bsd.position[0], bsd.position[1]),
                                                             sinkEntry.building.footprint, bsd.rotation))
                            claimed.Add(c);
                bool InBounds(Vector2Int c) => c.x >= 0 && c.y >= 0
                    && (grid.size == null || grid.size.x <= 0 || c.x < grid.size.x)
                    && (grid.size == null || grid.size.y <= 0 || c.y < grid.size.y);

                foreach (var bsd in grid.buildings)
                {
                    if (!TryFindEntry(buildingLookup, bsd.buildingId, out var entry))
                        continue;

                    if (!IsRestorable(entry.building))
                    {
                        GameLogger.Debug($"[GridSaveService] Skipped entropy-sink entry at " +
                                         $"({bsd.position[0]},{bsd.position[1]}) — the Demon is baked, not restored.");
                        continue;
                    }

                    RecipeSO recipe = null;
                    if (bsd.recipeId >= 0 && entry.building.supportedRecipes != null)
                        recipe = Array.Find(entry.building.supportedRecipes,
                                            r => r != null && r.recipeId == bsd.recipeId);
                    recipe ??= entry.defaultRecipe;

                    int? outputDir = !living && bsd.outputDirection >= 0 ? (int?)bsd.outputDirection : null;

                    var anchor = new Vector2Int(bsd.position[0], bsd.position[1]);
                    bool collector = entry.building.placementRule == PlacementRule.MustBeOnField;
                    if (!collector)
                    {
                        if (!FootprintFit.TryFit(anchor, entry.building.footprint, bsd.rotation,
                                c => InBounds(c) && !claimed.Contains(c) && !fieldCells.Contains(c), out var fitted))
                        {
                            RefundUnplaceable(save, entry.building, anchor);
                            continue;
                        }
                        if (fitted != anchor)
                            GameLogger.Info($"[GridSaveService] {entry.building.id} at ({anchor.x},{anchor.y}) " +
                                            $"no longer fits its footprint; restored at ({fitted.x},{fitted.y}).");
                        anchor = fitted;
                    }
                    foreach (var c in FootprintFit.Cells(anchor, entry.building.footprint, bsd.rotation))
                        claimed.Add(c);

                    buildingPlacer.PlaceBuilding(
                        anchor.x, anchor.y,
                        entry.building, recipe,
                        outputDir, bsd.rotation, bsd.flipped,
                        speedLevel:   Mathf.Max(1, bsd.level),
                        storageLevel: Mathf.Max(1, bsd.storageLevel),
                        inputLevel:   Mathf.Max(1, bsd.inputLevel),
                        portFilters:  bsd.portFilters,
                        stackSize:    bsd.stackSize,
                        storageTargets: bsd.storageTargets,
                        keepOutput:   bsd.keepOutput,
                        inputOff:     bsd.inputOff,
                        stackHeight:  Mathf.Max(1, bsd.stackHeight),
                        stackLevel:   Mathf.Max(1, bsd.stackLevel),
                        buildWork:    Mathf.Max(0f, bsd.buildWork),
                        crewWear:     Mathf.Clamp(bsd.crewWear, 0f, CrewWear.Full));
                }
            }

            buildingVisualizer?.Refresh();

            // --- Restore conveyors ---
            if (hasConveyors && conveyorPlacer != null)
            {
                foreach (var csd in grid.conveyors)
                {
                    if (csd.cells == null || csd.cells.Length < 2) continue;
                    var path = new List<Vector2Int>();
                    for (int i = 0; i + 1 < csd.cells.Length; i += 2)
                        path.Add(new Vector2Int(csd.cells[i], csd.cells[i + 1]));
                    if (path.Count == 1 && csd.singleDir >= 0)
                        conveyorPlacer.PlaceConveyorChain(path, (OutputDirection)csd.singleDir);
                    else
                        conveyorPlacer.PlaceConveyorChain(path);
                }

                // Re-apply dead-end blocks: chain geometry alone would re-merge belts that were drawn
                // up to (but not onto) each other, so restore them explicitly after every chain exists.
                if (grid.blockedOutputs != null && grid.blockedOutputs.Length >= 2)
                {
                    var blockedCells = new List<Vector2Int>();
                    for (int i = 0; i + 1 < grid.blockedOutputs.Length; i += 2)
                        blockedCells.Add(new Vector2Int(grid.blockedOutputs[i], grid.blockedOutputs[i + 1]));
                    conveyorPlacer.ApplyBlockedOutputs(blockedCells);
                }

                // Belt splits last: every branch belt exists now, so the split links into all of them.
                if (grid.splits != null && grid.splits.Length >= BeltSplitRules.Stride)
                    conveyorPlacer.ApplySplits(BeltSplitRules.Parse(grid.splits, grid.splitFilters));
            }

            // --- Restore fields ---
            var fieldGenerator = FindAnyObjectByType<FieldGenerator>();
            if (fieldGenerator != null && grid.fields?.Count > 0)
                fieldGenerator.SpawnFromSave(grid.fields);
            EnsureBaseFields(save);

            // --- Prime belts (continuous-motion illusion) ---
            // Re-seed restored chains with in-transit items so belts look like they never stopped
            // instead of visibly re-filling from the harvesters. Presentation only; offline EARNINGS
            // are granted separately by OfflineCollectionService. Skip on the tutorial-skip preset
            // path (forceApply) — a first session starts from an empty, un-primed factory.
            bool primeWorld = !forceApply || prime;
            if (_ecsReady && hasConveyors && primeWorld)
                PrimeBelts(save, buildingLookup);
            else
                GameLogger.Debug($"[Prime] skipped — ecsReady={_ecsReady} hasConveyors={hasConveyors} forceApply={forceApply}");

            PlaceStartingBuildings(save, grid);
            RebuildIdleSnapshot(save);

            // A world comes back running (2026-12-07): every building the snapshot says is fed starts with a craft's
            // inputs and a part-done craft, so a long chain (Biology) does not restart from its first building.
            if (_ecsReady && primeWorld)
            {
                // Living worlds feed by reach and fill every eater before selling, so oversupplied inputs sit full.
                var full = WorldRules.LivingWorld(save) ? WorldPrimer.OversuppliedItems(save.idleSnapshot) : null;
                int primed = WorldPrimer.PrimeBuildings(_em, WorldPrimer.ByCell(_activeCraftRates), full);
                GameLogger.Debug($"[Prime] {primed} building(s) started mid-craft.");
            }
            Crew.CrewNavHost.Resync(_em);   // C4a: the loaded map's obstacles
        }

        // Steady-state crafts a second of each fed building on the active site, from the last snapshot (WorldPrimer).
        readonly Dictionary<BuildingSaveData, float> _activeCraftRates = new();
        /// <summary>The active site's per-building crafts a second from the last snapshot (IdleParityProbe).</summary>
        public IReadOnlyDictionary<BuildingSaveData, float> ActiveCraftRates => _activeCraftRates;

        // ── Belt priming (continuous-motion illusion) ─────────────────────────

        /// <summary>
        /// Re-seeds every restored conveyor chain with in-transit items at the feeding collector's
        /// steady-state spacing, so belts read as "kept running" on return instead of visibly
        /// re-filling from the harvesters. Delegates the ECS walk to <see cref="BeltPrimer"/>;
        /// resolves each collector's output item + rate from the same building catalogue and global
        /// multipliers that <see cref="RebuildIdleSnapshot"/> uses. Presentation only — the offline
        /// earnings payout is handled separately by OfflineCollectionService.
        /// </summary>
        private void PrimeBelts(SaveData save,
                                Dictionary<int, BuildingPlacementController.BuildingEntry> buildingLookup)
        {
            if (buildingLookup == null || buildingLookup.Count == 0)
            {
                GameLogger.Debug("[Prime] skipped — building catalogue empty (placementController not wired?).");
                return;
            }

            BeltPrimer.CollectorOutputResolver resolve = (buildingId, recipeId) =>
            {
                if (!buildingLookup.TryGetValue(buildingId, out var entry) || entry.building == null)
                    return null;

                // EVERY producer-fed belt is primed, not just field collectors. Priming is presentation
                // only; the economic RebuildIdleSnapshot path also walks synthesisers now (input-limited,
                // emitting only terminal sink/inventory flows so nothing double-counts), but priming needs
                // no such care — it just needs a rate per belt. Skipping processors was what left the long
                // downstream belts (the bulk of the visible network) empty and "starting over" on load.
                RecipeSO recipe = null;
                if (recipeId >= 0 && entry.building.supportedRecipes != null)
                    recipe = Array.Find(entry.building.supportedRecipes,
                                        r => r != null && r.recipeId == recipeId);
                recipe ??= entry.defaultRecipe;

                int itemId = recipe?.outputItem?.itemId ?? -1;
                if (itemId < 0) return null;   // building outputs nothing routable onto a belt

                // Effective output rate (items/sec) for steady-state belt spacing. Field collectors run
                // at baseOutputRate (clamped to 1 like CollectorSystem/PlaceBuilding); recipe producers
                // run at outputQuantity / craftTime like ProductionSystem. A 0 either way falls back to
                // 1/sec so a belt is never left unprimed by a rate that resolves to zero.
                float rate;
                if (entry.building.baseOutputRate > 0f)
                    rate = BuildingSO.CollectorRateForLevel(entry.building, 1, recipe);
                else if (recipe != null && recipe.baseCraftTime > 0f)
                    rate = Mathf.Max(1, recipe.outputQuantity) / recipe.baseCraftTime;
                else
                    rate = 1f;
                return (itemId, rate * RecipeSpeedTable.For(recipe));   // Ignition Drive on the opening chain
            };

            // Same global speed factors RebuildIdleSnapshot folds into idle rates (prestige × mega × boost).
            float megaSpeedMult = 1f + (MegastructureService.Instance?.GetSpeedBonus() ?? 0f);
            float boostMult     = PremiumShopService.Instance?.GetSpeedBoostMultiplier() ?? 1f;
            float globalRate    = (save.prestigeSpeedMultiplier > 0f ? save.prestigeSpeedMultiplier : 1f)
                                  * boostMult * megaSpeedMult * WorldRules.WorldMultipliers(WorldRules.ActiveWorld(save)?.id).speed;

            int primed = BeltPrimer.PrimeAllChains(_em, _conveyorQuery, _buildingQuery, resolve, globalRate);
            if (primed > 0)
                GameLogger.Debug($"[Idle] Belt priming placed {primed} in-transit item(s) on load.");
        }

        // ── Idle snapshot ─────────────────────────────────────────────────────

        /// <summary>
        /// Rebuilds the idle chain snapshot from the current grid save data.
        /// Called at the end of FlushToSave() and LoadGrid() to keep it current.
        /// </summary>
        private void RebuildIdleSnapshot(SaveData save)
        {
            var grid = EnsureActiveGrid(save);
            if (grid == null) return;
            if (placementController?.availableBuildings == null) return;

            int active = save.currentRun?.activeSiteIndex ?? 0;
            _activeCraftRates.Clear();
            save.idleSnapshot = BuildSiteSnapshot(save, grid, active, WorldRules.ActiveWorld(save), _activeCraftRates);
            // Mirror into the per-site snapshot list so inactive sites keep producing.
            MirrorActiveSiteSnapshot(save);
            int others = RefreshOtherSiteSnapshots(save, active);

            GameLogger.Debug($"[Idle] RebuildIdleSnapshot — buildings={grid.buildings?.Count ?? 0} conveyors={grid.conveyors?.Count ?? 0} " +
                             $"chains={save.idleSnapshot?.chains?.Count ?? 0} otherSites={others}");
        }

        /// <summary>
        /// Rebuilds every other site's snapshot from its saved grid with today's multipliers (prestige, shop,
        /// research, stars), so a world the player is not in earns at what its layout makes now, not at
        /// what it made when they left it. Retired and never-built sites have empty grids and stay empty. Returns
        /// how many were rebuilt.
        /// </summary>
        private int RefreshOtherSiteSnapshots(SaveData save, int active)
        {
            var grids = save.currentRun?.grids;
            if (grids == null) return 0;
            var worlds = Resources.Load<WorldDatabaseSO>("WorldDatabase");
            var sites  = Resources.Load<SiteDatabaseSO>("SiteDatabase");
            save.siteSnapshots ??= new List<IdleCollectionSnapshot>();
            int rebuilt = 0;
            for (int i = 0; i < grids.Count; i++)
            {
                if (i == active || grids[i]?.buildings == null || grids[i].buildings.Count == 0) continue;
                int w = WorldLayout.WorldIndexForSiteIndex(worlds, sites, i);
                var world = worlds?.allWorlds != null && w >= 0 && w < worlds.allWorlds.Length ? worlds.allWorlds[w] : null;
                while (save.siteSnapshots.Count <= i) save.siteSnapshots.Add(new IdleCollectionSnapshot());
                save.siteSnapshots[i] = BuildSiteSnapshot(save, grids[i], i, world);
                rebuilt++;
            }
            return rebuilt;
        }

        /// <summary>
        /// The idle snapshot of site <paramref name="siteIndex"/> (grid <paramref name="grid"/>, in
        /// <paramref name="world"/>): rates per chain at the full rate, before the idle collection cut.
        /// </summary>
        private IdleCollectionSnapshot BuildSiteSnapshot(SaveData save, GridSaveData grid, int siteIndex, WorldSO world,
                                                         IDictionary<BuildingSaveData, float> craftRates = null)
        {
            string worldId = world?.id;

            // Build lookup: buildingId → BuildingSO and defaultRecipe
            var buildingLookup = new Dictionary<int, BuildingPlacementController.BuildingEntry>();
            foreach (var entry in placementController.availableBuildings)
                if (entry.building != null)
                    buildingLookup[entry.building.buildingId] = entry;

            bool isCollector(int id) =>
                buildingLookup.TryGetValue(id, out var e) &&
                e.building.placementRule == PlacementRule.MustBeOnField;

            bool isEntropySink(int id) =>
                buildingLookup.TryGetValue(id, out var e) && e.building.isEntropySink;

            UnityEngine.Vector2Int getFootprint(int id) =>
                buildingLookup.TryGetValue(id, out var e)
                    ? e.building.footprint
                    : UnityEngine.Vector2Int.one;

            int getOutputItemId(int buildingId, int recipeId)
            {
                if (!buildingLookup.TryGetValue(buildingId, out var entry)) return -1;
                RecipeSO recipe = null;
                if (recipeId >= 0 && entry.building.supportedRecipes != null)
                    recipe = Array.Find(entry.building.supportedRecipes,
                                        r => r != null && r.recipeId == recipeId);
                recipe ??= entry.defaultRecipe;
                return recipe?.outputItem?.itemId ?? -1;
            }

            float getOutputRate(int id) =>
                buildingLookup.TryGetValue(id, out var e) ? e.building.baseOutputRate : 0f;

            float getItemSellValue(int itemId) =>
                ItemStars.StarredBase(ItemDatabase.GetStatic(itemId));   // stars raise offline chains too

            // Recipe data for offline synthesizer simulation. Only recipe-crafting buildings qualify —
            // collectors (field taps) and entropy sinks are handled by the collector/sink paths instead.
            IdleRecipeInfo getRecipeInfo(int buildingId, int recipeId)
            {
                if (!buildingLookup.TryGetValue(buildingId, out var entry)) return default;
                var b = entry.building;
                if (b.placementRule == PlacementRule.MustBeOnField || b.isEntropySink) return default;

                RecipeSO recipe = null;
                if (recipeId >= 0 && b.supportedRecipes != null)
                    recipe = Array.Find(b.supportedRecipes, r => r != null && r.recipeId == recipeId);
                recipe ??= entry.defaultRecipe;
                if (recipe == null || recipe.outputItem == null) return default;

                var ingredients = recipe.inputs ?? Array.Empty<RecipeIngredient>();
                var inputIds  = new int[ingredients.Length];
                var inputQtys = new int[ingredients.Length];
                for (int i = 0; i < ingredients.Length; i++)
                {
                    inputIds[i]  = ingredients[i].item != null ? ingredients[i].item.itemId : -1;
                    inputQtys[i] = ingredients[i].quantity;
                }

                return new IdleRecipeInfo
                {
                    Valid            = true,
                    OutputItemId     = recipe.outputItem.itemId,
                    OutputQuantity   = recipe.outputQuantity > 0 ? recipe.outputQuantity : 1,
                    CraftTimeSeconds = (recipe.baseCraftTime > 0f ? recipe.baseCraftTime : 1f) / RecipeSpeedTable.For(recipe),   // Ignition Drive
                    InputItemIds     = inputIds,
                    InputQuantities  = inputQtys,
                    ByproductEntropy = recipe.EscapeEntropyPerCraft,
                    LoopEntropy      = recipe.loopEntropy
                };
            }

            // No speed-burst factor here: the snapshot is the unboosted rate and OfflineCollectionService
            // weights the time away by how much of it the burst actually covered.
            // Megastructure global bonuses fold into the idle calc: speed onto the rate multiplier,
            // output onto each source's output multiplier.
            float megaSpeedMult  = 1f + (MegastructureService.Instance?.GetSpeedBonus()  ?? 0f);
            float megaOutputMult = 1f + (MegastructureService.Instance?.GetOutputBonus() ?? 0f);
            // Quantum Yield (prestige output) composes the same way it does live in ProductionSystem.
            if (save.prestigeOutputMultiplier > 0f) megaOutputMult *= save.prestigeOutputMultiplier;
            // The live world's shop track (Fission Yield, Neutron Economy...), as ProductionSystem reads it.
            var (worldSpeed, worldOutput) = WorldRules.WorldMultipliers(worldId);
            megaOutputMult *= worldOutput;
            float speedMult = (save.prestigeSpeedMultiplier > 0f ? save.prestigeSpeedMultiplier : 1f) * megaSpeedMult * worldSpeed;

            float getOutputMultiplier(BuildingSaveData bsd) => megaOutputMult;

            // A crafting building's own speed, as live BuildingData.ProductionSpeed: its speed level.
            // Collectors read their level through CollectorIdleRate instead.
            float getCraftSpeed(BuildingSaveData bsd) => CraftIdleSpeed(
                buildingLookup.TryGetValue(bsd.buildingId, out var ce) ? ce.building : null, bsd);

            // The crew world earns money, not entropy (C9): transporters and trucks, no belts. Its snapshot carries money a second
            // net of payroll and the offline wear, and no chains (CrewIdleAnalyzer).
            if (WorldGate.IsCrewWorld(worldId))
                return CrewIdleBuilder.Build(save, grid,
                    id => buildingLookup.TryGetValue(id, out var ce) ? (ce.building, ce.defaultRecipe) : (null, null),
                    speedMult, megaOutputMult, DateTime.UtcNow.ToString("O"));

            // Stream worlds (Chemistry) produce along ordered streams, not producer-to-consumer belts.
            if (world?.streamTransport == true)
            {
                return StreamIdleAnalyzer.BuildSnapshot(
                    grid,
                    isCollector,
                    isEntropySink,
                    getFootprint,
                    getOutputItemId,
                    bsd => buildingLookup.TryGetValue(bsd.buildingId, out var fc)
                        ? CollectorIdleRate(fc.building, bsd) : 0f,
                    getItemSellValue,
                    getRecipeInfo,
                    id => buildingLookup.TryGetValue(id, out var sp) && sp.building.isSpring
                        ? sp.building.streamFlow * WorldRules.SpringFlowMultiplier(worldId) : 0f,
                    id => buildingLookup.TryGetValue(id, out var fd) ? fd.building.flowDraw : 0f,
                    speedMult,
                    DateTime.UtcNow.ToString("O"),
                    SurplusSale.CurrentFraction(),
                    getOutputMultiplier,
                    id => buildingLookup.TryGetValue(id, out var st) && st.building.isStorage,
                    getCraftSpeed, craftRates: craftRates);
            }

            // Living worlds (Biology) feed by reach.
            if (world?.livingWorld == true)
            {
                return LivingIdleAnalyzer.BuildSnapshot(
                    grid, isCollector, isEntropySink, getFootprint,
                    bsd => buildingLookup.TryGetValue(bsd.buildingId, out var re) && re.building.reachTiles > 0f
                        ? re.building.reachTiles + Evolution.EffectsFor(bsd.recipeId).Reach : 0f,
                    getOutputItemId,
                    bsd => buildingLookup.TryGetValue(bsd.buildingId, out var fc)
                        ? CollectorIdleRate(fc.building, bsd) : 0f,
                    getItemSellValue, getRecipeInfo, speedMult, DateTime.UtcNow.ToString("O"),
                    bsd => getOutputMultiplier(bsd) * Evolution.EffectsFor(bsd.recipeId).Output,
                    bsd => buildingLookup.TryGetValue(bsd.buildingId, out var en)
                        ? AtpOf(en.building, bsd) : 0f,
                    Evolution.IsLifeForm,
                    getCraftSpeed, craftRates: craftRates);
            }

            return IdleGraphAnalyzer.BuildSnapshot(
                grid,
                isCollector,
                isEntropySink,
                getFootprint,
                getOutputItemId,
                getOutputRate,
                getItemSellValue,
                speedMult,
                DateTime.UtcNow.ToString("O"),
                getOutputMultiplier,
                getRecipeInfo,
                SurplusSale.CurrentFraction(),
                id => buildingLookup.TryGetValue(id, out var fe) && fe.building.isItemFilter,
                bsd => buildingLookup.TryGetValue(bsd.buildingId, out var fc)
                    ? CollectorIdleRate(fc.building, bsd) : 0f,
                bsd => OutputPorts(bsd, buildingLookup.TryGetValue(bsd.buildingId, out var fo) ? fo.building : null),
                getCraftSpeed, craftRates: craftRates);
        }

        /// <summary>For the offline rates: ATP a harvester lets out a second, or (below zero) what one craft takes.</summary>
        static float AtpOf(BuildingSO building, BuildingSaveData bsd)
        {
            var recipe = BuildingSO.SupportedRecipe(building, bsd.recipeId);
            if (recipe == null || recipe.atpPerMinute <= 0f) 
                return -building.atpPerCraft * (1f - Evolution.EffectsFor(bsd.recipeId).AtpSaving);
            float bonus = ResearchService.Instance != null ? ResearchService.Instance.GetEffectTotal(ResearchEffectType.AtpSpeed) : 0f;
            return recipe.atpPerMinute / 60f * (1f + bonus) * CollectorIdleRate(building, bsd) / BuildingSO.CollectorRateForLevel(building, 1, recipe);
        }

        int AtpFloating
        {
            get
            {
                using var q = _em.CreateEntityQuery(ComponentType.ReadOnly<AtpPool>());
                return q.IsEmpty ? 0 : q.GetSingleton<AtpPool>().Floating;
            }
            set
            {
                using var q = _em.CreateEntityQuery(ComponentType.ReadWrite<AtpPool>());
                if (q.IsEmpty) return;
                var pool = q.GetSingleton<AtpPool>();
                pool.Floating = value;
                q.SetSingleton(pool);
            }
        }

        /// <summary>
        /// Offline items per second of a saved field collector: its level's rate on its recipe, times that recipe's
        /// own speed (Ignition Drive on the opening chain), as CollectorSystem runs it live.
        /// </summary>
        /// <summary>
        /// A crafting building's speed for the snapshot: <see cref="BuildingSO.ProductionSpeedForLevel"/> at its level
        /// (what BuildingPlacer sets live), scaled by its stack efficiency.
        /// </summary>
        internal static float CraftIdleSpeed(BuildingSO building, BuildingSaveData bsd)
        {
            float level = BuildingSO.ProductionSpeedForLevel(building, bsd?.level ?? 1);
            // A stacked recipe (Physics lattice) crafts in StackRules.CraftTime live, not the listed time.
            var recipe = BuildingSO.SupportedRecipe(building, bsd?.recipeId ?? -1);
            float stack = 1f;
            if (recipe != null && recipe.baseCraftTime > 0f)
            {
                float live = StackRules.CraftTime(recipe, building, Mathf.Max(1, bsd.stackLevel));
                if (live > 0f) stack = recipe.baseCraftTime / live;
            }
            return level * stack;
        }

        internal static float CollectorIdleRate(BuildingSO building, BuildingSaveData bsd)
        {
            var recipe = BuildingSO.SupportedRecipe(building, bsd.recipeId);
            return BuildingSO.CollectorRateForLevel(building, bsd.level, recipe) * RecipeSpeedTable.For(recipe);
        }

        /// <summary>A saved building's output ports on the grid: (cell, facing), as BuildingPlacer places them.</summary>
        internal static IEnumerable<(UnityEngine.Vector2Int cell, int facing)> OutputPorts(BuildingSaveData bsd, BuildingSO building)
        {
            if (bsd?.position == null || bsd.position.Length < 2) yield break;
            // A field harvester has no port layout: BuildingPlacer gives it one output port on its own cell,
            // facing its chosen output direction (#535: offline must know which belt a harvester feeds). Only for
            // buildings without ports: a save older than the field reads 0 for every building.
            if (building != null && (building.ports == null || building.ports.Length == 0))
            {
                if (building.placementRule == PlacementRule.MustBeOnField && bsd.outputDirection >= 0 && bsd.outputDirection < 4)
                    yield return (new UnityEngine.Vector2Int(bsd.position[0], bsd.position[1]), bsd.outputDirection);
                yield break;
            }
            if (building?.ports == null) yield break;
            var baseFootprint = new UnityEngine.Vector2Int(UnityEngine.Mathf.Max(1, building.footprint.x),
                                                           UnityEngine.Mathf.Max(1, building.footprint.y));
            foreach (var port in building.ports)
            {
                if (port.portType != PortType.Output) continue;
                var (rel, dir) = PortUtils.TransformPort(port, baseFootprint, bsd.flipped, bsd.rotation);
                yield return (new UnityEngine.Vector2Int(bsd.position[0] + rel.x, bsd.position[1] + rel.y), (int)dir);
            }
        }

        /// <summary>
        /// Copies the freshly built <c>save.idleSnapshot</c> into <c>save.siteSnapshots</c> at the
        /// active site index, padding the list as needed. Keeps the active site's per-site snapshot
        /// in sync so OfflineCollectionService can pay out every unlocked site on the next launch.
        /// </summary>
        internal static void MirrorActiveSiteSnapshot(SaveData save)
        {
            var run = save?.currentRun;
            if (run == null) return;

            int idx = (run.activeSiteIndex >= 0) ? run.activeSiteIndex : 0;
            save.siteSnapshots ??= new List<IdleCollectionSnapshot>();
            while (save.siteSnapshots.Count <= idx)
                save.siteSnapshots.Add(new IdleCollectionSnapshot());

            save.siteSnapshots[idx] = save.idleSnapshot;
        }
    }
}
