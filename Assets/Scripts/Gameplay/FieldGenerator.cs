using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Spawns resource fields randomly on the grid at game start.
    /// Configure the field list in the Inspector to add/remove field types
    /// and counts as the player progresses.
    ///
    /// Default setup: 2 adjacent quark fields + 1 electron field.
    /// Fields are placed at least <see cref="edgeMargin"/> cells from the grid edge.
    /// </summary>
    [DefaultExecutionOrder(-10)]
    public class FieldGenerator : MonoBehaviour
    {
        // Keyed by grid cell — lets BuildingPlacementController check field compatibility at any cell.
        private static readonly Dictionary<Vector2Int, FieldSO>      _fieldMap    = new();
        private static readonly Dictionary<Vector2Int, FieldInstance> _instanceMap = new();

        /// <summary>Returns the FieldSO at a grid cell, or null if none.</summary>
        public static FieldSO GetFieldAt(int x, int y) =>
            _fieldMap.TryGetValue(new Vector2Int(x, y), out var f) ? f : null;

        /// <summary>Returns the FieldInstance at a grid cell, or null if none.</summary>
        public static FieldInstance GetFieldInstanceAt(int x, int y) =>
            _instanceMap.TryGetValue(new Vector2Int(x, y), out var fi) ? fi : null;

        internal static IEnumerable<KeyValuePair<Vector2Int, FieldSO>> GetAllFields() => _fieldMap;

        /// <summary>
        /// Every live field instance on the active site. FieldGenerator is the only creator of
        /// FieldInstance, so this is complete. Use it instead of FindObjectsByType&lt;FieldInstance&gt;;
        /// it always reflects the current site (ClearAllFields / site switch empties it), so callers
        /// should iterate it fresh rather than caching a copy. Returned as the concrete
        /// ValueCollection so a foreach does not box the enumerator (no per-frame allocation).
        /// Entries can be Unity-null for a frame while a destroyed field is pending removal, so skip nulls.
        /// </summary>
        public static Dictionary<Vector2Int, FieldInstance>.ValueCollection AllInstances => _instanceMap.Values;

        /// <summary>Test seam: register / clear field instances without a GridRenderer or scene.</summary>
        internal static void RegisterInstanceForTests(Vector2Int cell, FieldInstance instance)
        {
            _instanceMap[cell] = instance;
            _fieldMap[cell]    = instance != null ? instance.Field : null;
        }

        internal static void ClearRegistryForTests()
        {
            _instanceMap.Clear();
            _fieldMap.Clear();
            _baseCells.Clear();
        }

        // Base ore veins (C2d): the cells of the active site's base_fields that hold their field. They can't be removed or moved.
        private static readonly HashSet<Vector2Int> _baseCells = new();

        /// <summary>True when the field at this cell is a base ore vein of the live site (never removable).</summary>
        public static bool IsBaseField(Vector2Int cell) => _baseCells.Contains(cell);

        internal static void SetBaseCellsForTests(IEnumerable<Vector2Int> cells)
        {
            _baseCells.Clear();
            foreach (var c in cells) _baseCells.Add(c);
        }

        /// <summary>
        /// The Android-safe additive particle material assigned in the Inspector. Exposed so the
        /// collector's emission aperture can reuse the same shipped material/variant as the fields.
        /// </summary>
        public static Material ParticleMaterialTemplate { get; private set; }

        [Serializable]
        public struct FieldEntry
        {
            public FieldSO fieldDefinition;
            [Min(1)] public int count;
            [Tooltip("Place the first two fields as adjacent neighbors (e.g. quark pair).")]
            public bool groupAdjacent;
        }

        [SerializeField] private GridRenderer gridRenderer;
        [SerializeField] private Material _fieldParticleMaterial;
        [SerializeField] [Min(0)] private int edgeMargin = 2;
        [Tooltip("No field may spawn within this many cells (Chebyshev) of a Maxwell's Demon building.")]
        [SerializeField] [Min(0)] private int demonClearance = 2;
        [SerializeField] private List<FieldEntry> fields = new();

        /// <summary>Cells excluded from field placement because they are too close to an EntropySink building.</summary>
        private readonly HashSet<Vector2Int> _demonExclusionZone = new();

        private static readonly Vector2Int[] Cardinals =
        {
            new( 1,  0),
            new(-1,  0),
            new( 0,  1),
            new( 0, -1),
        };

        void OnDestroy() { _fieldMap.Clear(); _instanceMap.Clear(); _baseCells.Clear(); } // clean up between Play sessions in the editor

        void OnEnable()
        {
            SettingsService.AccessibilityChanged += OnAccessibilityChanged;
            SaveManager.CurrentReplaced          += OnCurrentReplaced;
        }

        void OnDisable()
        {
            SettingsService.AccessibilityChanged -= OnAccessibilityChanged;
            SaveManager.CurrentReplaced          -= OnCurrentReplaced;
        }

        private Coroutine _layout;
        private bool      _layoutStarted;

        /// <summary>
        /// Another save took over while the game was still loading (signing in on the first screen pulls the
        /// account's cloud save). The fields laid out so far belong to the old save: without this, a new game's
        /// quark and electron fields stayed on the map and were saved into whatever world the cloud save was in.
        /// A running game is left alone; it reloads the scene from the new save instead.
        /// </summary>
        internal void OnCurrentReplaced(SaveData save)
        {
            if (!_layoutStarted) return;   // Start has not run yet and will read the new save
            if (ECSLoadBridge.Instance != null && ECSLoadBridge.Instance.SaveApplied) return;

            if (_layout != null) StopCoroutine(_layout);
            _layout = null;
            ClearAllFields();
            if (gridRenderer != null) _layout = StartCoroutine(LayOutFields());
        }

        // Colour-blind mode (p3): every field tile shows its symbols, or none. Hidden fields get theirs too.
        private void OnAccessibilityChanged(SettingsData s)
        {
            if (s == null || gridRenderer == null) return;
            foreach (var kv in _instanceMap)
            {
                if (kv.Value == null) continue;
                if (s.colorBlindMode) ItemLabels.AttachField(kv.Value.gameObject, kv.Value.Field, gridRenderer.CellSize);
                else                  ItemLabels.Remove(kv.Value.gameObject);
            }
        }

        /// <summary>
        /// Shows the fields on cells <paramref name="visible"/> accepts and hides the rest (P6: fields outside the
        /// build area are not shown until Grid Expansion opens their cells). A hidden field keeps its place in the
        /// registry and its save entry; its collider goes with it, so it can't be tapped either.
        /// </summary>
        public static void ShowOnly(Func<int, int, bool> visible)
        {
            foreach (var kv in _instanceMap)
            {
                if (kv.Value == null) continue;
                bool show = visible(kv.Key.x, kv.Key.y);
                if (kv.Value.gameObject.activeSelf != show) kv.Value.gameObject.SetActive(show);
            }
        }

        /// <summary>Destroys all active fields and resets their grid tile colours. Called by tutorial skip.</summary>
        public void ClearAllFields()
        {
            foreach (var kv in _instanceMap)
            {
                if (kv.Value != null)
                    Destroy(kv.Value.gameObject);
                gridRenderer?.ClearFieldTileColor(kv.Key.x, kv.Key.y);
            }
            _fieldMap.Clear();
            _instanceMap.Clear();
            _baseCells.Clear();
        }

        /// <summary>
        /// Adds the site's base ore veins (<see cref="SiteSO.baseFields"/>, C2d) that are missing and marks the ones
        /// present, so a run always has them: first visit, every grid load, and a save made before they existed. Never
        /// duplicates one, and skips a cell a building stands on. Returns how many were added. Call after the grid's own
        /// fields are in place (LoadGrid after SpawnFromSave; GenerateForSite after the random fields).
        /// </summary>
        public int EnsureBaseFields(SiteSO site)
        {
            _baseCells.Clear();
            if (site?.baseFields == null || site.baseFields.Count == 0 || gridRenderer == null) return 0;

            var missing = BaseFieldRules.Missing(site.baseFields,
                c => _fieldMap.ContainsKey(c),
                c => GridOccupancy.Instance != null && GridOccupancy.Instance.IsOccupied(c.x, c.y));
            foreach (var m in missing) OccupyAndSpawn(m.Cell.x, m.Cell.y, m.Field);

            foreach (var w in site.baseFields)
            {
                if (w?.field == null) continue;
                var cell = new Vector2Int(w.x, w.y);
                if (_fieldMap.TryGetValue(cell, out var f) && f == w.field) _baseCells.Add(cell);
            }
            if (missing.Count > 0)
                GameLogger.Info($"[FieldGenerator] Added {missing.Count} base ore vein(s) on '{site.id}'.");
            return missing.Count;
        }

        /// <summary>
        /// Removes the field at a cell (destroys it and clears its tile). Refused for a base ore vein. No game path
        /// removes fields today; this is the one to use, so the rule holds.
        /// </summary>
        public bool TryRemoveField(Vector2Int cell)
        {
            if (!_fieldMap.ContainsKey(cell) || !BaseFieldRules.CanRemove(IsBaseField(cell))) return false;
            if (_instanceMap.TryGetValue(cell, out var fi) && fi != null) Destroy(fi.gameObject);
            gridRenderer?.ClearFieldTileColor(cell.x, cell.y);
            _instanceMap.Remove(cell);
            _fieldMap.Remove(cell);
            return true;
        }

        void Start()
        {
            _layoutStarted = true;
            _layout = StartCoroutine(LayOutFields());
        }

        IEnumerator LayOutFields()
        {
            _fieldMap.Clear();
            _instanceMap.Clear();
            ParticleMaterialTemplate = _fieldParticleMaterial;
            if (gridRenderer == null)
            {
                GameLogger.Error("[FieldGenerator] GridRenderer reference is missing.");
                yield break;
            }

            // Returning player with saved field positions: GridSaveService.LoadGrid() will call
            // SpawnFromSave() after cloud reconciliation — same timing guarantee as buildings.
            // Use the ACTIVE site's grid so a non-origin active site is handled correctly.
            bool hasFieldSave = SaveManager.Instance?.Current?.currentRun?.ActiveGrid?.fields?.Count > 0;
            if (SaveManager.Instance != null && !SaveManager.Instance.IsNewGame && hasFieldSave)
                yield break;

            // New game or migration from a pre-field-save build: randomize positions.
            yield return RegisterBakedBuildings();

            // A save that loads straight into another site with no fields yet (dev 'visit world', or a
            // site whose fields were cleared) gets that site's own layout, not the origin's quark fields.
            int activeSite = SaveManager.Instance?.Current?.currentRun?.activeSiteIndex ?? 0;
            var sites = Resources.Load<SiteDatabaseSO>("SiteDatabase")?.allSites;
            if (activeSite > 0 && sites != null && activeSite < sites.Length && sites[activeSite] != null)
            {
                GenerateForSite(sites[activeSite], activeSite);
                yield break;
            }

            BuildDemonExclusionZone();

            var candidates = BuildCandidateList();
            // Deterministic origin layout: every fresh start produces the same field placement,
            // matching the always-deterministic per-site path in GenerateForSite (origin = base).
            UnityEngine.Random.InitState(SiteFieldSeedBase);
            Shuffle(candidates);

            PlaceEntries(fields, candidates);
        }

        /// <summary>
        /// Base offset for the per-site deterministic field seed. Each site regenerates with
        /// <c>SiteFieldSeedBase + siteIndex</c> so a site's first-visit layout is reproducible.
        /// </summary>
        private const int SiteFieldSeedBase = 0x51E0;

        /// <summary>
        /// Regenerates this grid's fields for a build site, applying the site's per-field
        /// density overrides (multiplier 0 = field absent, 2 = double count). Called by
        /// SiteService.SwitchTo() on the first visit to a site (when its grid has no saved
        /// fields). Buildings/conveyors must already be placed so their cells are excluded.
        /// Deterministic: same site index always produces the same layout.
        /// </summary>
        public void GenerateForSite(SiteSO site, int siteIndex)
        {
            if (gridRenderer == null)
            {
                GameLogger.Error("[FieldGenerator] GridRenderer reference is missing.");
                return;
            }

            ClearAllFields();
            BuildDemonExclusionZone();

            var candidates = BuildCandidateList();
            UnityEngine.Random.InitState(SiteFieldSeedBase + siteIndex);
            Shuffle(candidates);

            PlaceEntries(EffectiveEntries(site), candidates);
            EnsureBaseFields(site);
        }

        /// <summary>
        /// Applies a site's field_overrides to the default Inspector field list, scaling each
        /// entry's count by its density multiplier and dropping fields scaled to zero. Fields
        /// with no override keep their default count. An override referencing a field NOT in the
        /// default set INTRODUCES it (see <see cref="IntroducedFields"/>) — used for fields that
        /// should appear only on a specific site, e.g. the fissile (uranium) field.
        /// </summary>
        private IEnumerable<FieldEntry> EffectiveEntries(SiteSO site)
        {
            var multipliers = new Dictionary<string, float>();
            if (site?.fieldOverrides != null)
                foreach (var ov in site.fieldOverrides)
                    if (ov.field != null)
                        multipliers[ov.field.id] = ov.densityMultiplier;

            var defaultIds = new HashSet<string>();
            foreach (var entry in fields)
            {
                if (entry.fieldDefinition == null) continue;
                defaultIds.Add(entry.fieldDefinition.id);
                float m = multipliers.TryGetValue(entry.fieldDefinition.id, out var v) ? v : 1f;
                int scaledCount = EffectiveFieldCount(entry.count, m);
                if (scaledCount <= 0) continue;

                var scaled = entry;
                scaled.count = scaledCount;
                yield return scaled;
            }

            foreach (var (field, count) in IntroducedFields(site, defaultIds))
                yield return new FieldEntry { fieldDefinition = field, count = count, groupAdjacent = false };
        }

        /// <summary>
        /// Site overrides may INTRODUCE a field absent from the default Inspector list (e.g. the
        /// fissile fields, which should spawn only on their dedicated site). For such a field the
        /// override's density multiplier is read as the absolute field count. Returns (field, count)
        /// for every override whose field id is NOT in <paramref name="defaultFieldIds"/>. Pure so
        /// the introduce-on-override behaviour is testable without a live scene.
        /// </summary>
        internal static IEnumerable<(FieldSO field, int count)> IntroducedFields(
            SiteSO site, ISet<string> defaultFieldIds)
        {
            if (site?.fieldOverrides == null) yield break;
            foreach (var ov in site.fieldOverrides)
            {
                if (ov.field == null || defaultFieldIds.Contains(ov.field.id)) continue;
                int count = EffectiveFieldCount(1, ov.densityMultiplier);
                if (count > 0) yield return (ov.field, count);
            }
        }

        /// <summary>
        /// A site's effective field count = base count × density multiplier, rounded.
        /// multiplier 0 removes the field (returns 0); 2 doubles it. Pure so the per-site
        /// field-distribution balance is testable without a live scene.
        /// </summary>
        internal static int EffectiveFieldCount(int baseCount, float densityMultiplier) =>
            Mathf.RoundToInt(baseCount * densityMultiplier);

        /// <summary>Places every field entry into the shuffled candidate cells.</summary>
        private void PlaceEntries(IEnumerable<FieldEntry> entries, List<Vector2Int> candidates)
        {
            int candidateIndex = 0;
            foreach (var entry in entries)
            {
                if (entry.fieldDefinition == null) continue;

                if (entry.groupAdjacent && entry.count >= 2)
                {
                    PlaceAdjacentGroup(entry, ref candidateIndex, candidates);
                }
                else
                {
                    for (int i = 0; i < entry.count; i++)
                        PlaceSingle(entry.fieldDefinition, ref candidateIndex, candidates);
                }
            }
        }

        /// <summary>
        /// Builds a field-id -> FieldSO lookup spanning the default Inspector list AND every field
        /// referenced by any site's overrides (via <see cref="SiteService"/>). Site-introduced
        /// fields (e.g. the fissile fields) are absent from the default list, so this is what lets
        /// them restore on reload. Falls back to the default list alone if SiteService isn't ready.
        /// </summary>
        private Dictionary<string, FieldSO> BuildFieldLookup()
        {
            var lookup = new Dictionary<string, FieldSO>();
            foreach (var entry in fields)
                if (entry.fieldDefinition != null)
                    lookup.TryAdd(entry.fieldDefinition.id, entry.fieldDefinition);

            var sites = SiteService.Instance?.AllSites;
            if (sites != null)
                foreach (var site in sites)
                    if (site?.fieldOverrides != null)
                        foreach (var ov in site.fieldOverrides)
                            if (ov.field != null)
                                lookup.TryAdd(ov.field.id, ov.field);
            return lookup;
        }

        /// <summary>Fields this generator knows (the default list plus site-introduced ones). The Build menu sells the ones with a price.</summary>
        public IEnumerable<FieldSO> KnownFields => BuildFieldLookup().Values;

        /// <summary>
        /// Places one player-bought field (Field Synthesis). The caller has already checked the cell
        /// is free; the field saves with the grid like any generated one.
        /// </summary>
        public void PlaceField(int x, int y, FieldSO fieldSO)
        {
            if (fieldSO == null || gridRenderer == null || _fieldMap.ContainsKey(new Vector2Int(x, y))) return;
            OccupyAndSpawn(x, y, fieldSO);
        }

        /// <summary>
        /// The cells that move together when the player moves the field at <paramref name="cell"/> (#542),
        /// anchor (lowest x, then lowest y) first. A field bought in groups (a quark pair) takes one
        /// neighbour of the same field with it, preferring a neighbour <paramref name="isOccupied"/> says is
        /// bare; any other field moves alone. Empty when there is no field at the cell.
        /// </summary>
        public static List<Vector2Int> FieldGroupAt(Vector2Int cell, Func<Vector2Int, bool> isOccupied = null)
        {
            var group = new List<Vector2Int>(2);
            if (!_fieldMap.TryGetValue(cell, out var field) || field == null) return group;
            group.Add(cell);
            if (field.purchaseGroupSize <= 1) return group;

            Vector2Int? partner = null;
            foreach (var dir in Cardinals)
            {
                var n = cell + dir;
                if (!_fieldMap.TryGetValue(n, out var other) || other != field) continue;
                if (partner == null) partner = n;
                if (isOccupied == null || !isOccupied(n)) { partner = n; break; }
            }
            if (partner.HasValue) group.Add(partner.Value);
            group.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
            return group;
        }

        /// <summary>
        /// Re-keys the fields at <paramref name="from"/> to <paramref name="to"/> (same order) in the cell
        /// registry. Each target must be empty or one of the moving cells. Returns false and changes nothing
        /// otherwise. The instances themselves (cooldown and all) are kept.
        /// </summary>
        internal static bool MoveInRegistry(IReadOnlyList<Vector2Int> from, IReadOnlyList<Vector2Int> to)
        {
            if (from == null || to == null || from.Count == 0 || from.Count != to.Count) return false;
            var moving = new HashSet<Vector2Int>(from);
            if (moving.Count != from.Count || new HashSet<Vector2Int>(to).Count != to.Count) return false;
            foreach (var c in from)
                if (!_fieldMap.ContainsKey(c)) return false;
            foreach (var c in to)
                if (_fieldMap.ContainsKey(c) && !moving.Contains(c)) return false;

            var fields    = new FieldSO[from.Count];
            var instances = new FieldInstance[from.Count];
            for (int i = 0; i < from.Count; i++)
            {
                fields[i] = _fieldMap[from[i]];
                _instanceMap.TryGetValue(from[i], out instances[i]);
                _fieldMap.Remove(from[i]);
                _instanceMap.Remove(from[i]);
            }
            for (int i = 0; i < to.Count; i++)
            {
                _fieldMap[to[i]] = fields[i];
                if (instances[i] != null) _instanceMap[to[i]] = instances[i];
            }
            return true;
        }

        /// <summary>
        /// Moves placed fields (one, or a quark pair) to new cells: the player's Move from a press-and-hold
        /// (#542). The caller has checked the target cells are bare ground. Tap cooldowns travel with the
        /// field; the new cells save with the grid on the next save.
        /// </summary>
        public bool MoveFields(IReadOnlyList<Vector2Int> from, IReadOnlyList<Vector2Int> to)
        {
            if (gridRenderer == null || !MoveInRegistry(from, to)) return false;

            foreach (var c in from)
                gridRenderer.ClearFieldTileColor(c.x, c.y);

            float cs = gridRenderer.CellSize;
            foreach (var c in to)
            {
                var fieldSO = _fieldMap[c];
                gridRenderer.SetFieldTileColor(c.x, c.y, fieldSO.fieldColor);
                if (_instanceMap.TryGetValue(c, out var fi) && fi != null)
                {
                    fi.Cell = c;
                    fi.transform.position = new Vector3(c.x * cs, 0.5f, c.y * cs);
                    fi.gameObject.SetActive(gridRenderer.IsBuildable(c.x, c.y));
                }
            }
            return true;
        }

        /// <summary>Called by GridSaveService.LoadGrid() to restore saved field positions.</summary>
        public void SpawnFromSave(List<FieldSaveData> savedFields)
        {
            var fieldLookup = BuildFieldLookup();

            foreach (var saved in savedFields)
            {
                if (!fieldLookup.TryGetValue(saved.fieldId, out var fieldSO))
                {
                    GameLogger.Warning($"[FieldGenerator] Unknown fieldId '{saved.fieldId}' — skipped.");
                    continue;
                }
                OccupyAndSpawn(saved.position[0], saved.position[1], fieldSO);
                RestoreCooldown(saved);
            }
        }

        /// <summary>
        /// Re-applies a still-running tap cooldown to a freshly spawned field. A cooldown that
        /// elapsed while the app was closed is simply left ready (the field is immediately tappable).
        /// </summary>
        private static void RestoreCooldown(FieldSaveData saved)
        {
            if (string.IsNullOrEmpty(saved.cooldownEndUtc)) return;
            if (!TimeStamps.TryParseUtc(saved.cooldownEndUtc, out var endUtc))
                return;
            if (endUtc <= GameClock.UtcNow) return;
            var latest = GameClock.UtcNow.AddSeconds(saved.cooldownDurationSec);
            if (saved.cooldownDurationSec > 0 && endUtc > latest) endUtc = latest;   // set by a clock that ran ahead

            var cd = GetFieldInstanceAt(saved.position[0], saved.position[1])?.Cooldown;
            cd?.RestoreCooldown(endUtc, saved.cooldownDurationSec);
        }

        /// <summary>
        /// Waits up to 5 seconds for baked building entities to appear in the ECS world,
        /// then registers every occupied cell into GridOccupancy so field placement can
        /// avoid them. Safe to call when no buildings exist — exits immediately.
        /// </summary>
        private IEnumerator RegisterBakedBuildings()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null) yield break;

            var buildingQuery = world.EntityManager.CreateEntityQuery(
                ComponentType.ReadOnly<BuildingData>(),
                ComponentType.ReadOnly<GridPosition>());

            float timeout = 5f;
            while (buildingQuery.IsEmpty && timeout > 0f)
            {
                timeout -= Time.deltaTime;
                yield return null;
            }

            if (buildingQuery.IsEmpty || GridOccupancy.Instance == null)
            {
                buildingQuery.Dispose();
                yield break;
            }

            // Collect multi-cell footprints
            var footprintMap = new Dictionary<(int, int), (int, int)>();
            var footprintQuery = world.EntityManager.CreateEntityQuery(
                ComponentType.ReadOnly<GridPosition>(),
                ComponentType.ReadOnly<BuildingFootprint>());

            if (!footprintQuery.IsEmpty)
            {
                var fpPos  = footprintQuery.ToComponentDataArray<GridPosition>(Allocator.Temp);
                var fpData = footprintQuery.ToComponentDataArray<BuildingFootprint>(Allocator.Temp);
                for (int i = 0; i < fpPos.Length; i++)
                    footprintMap[(fpPos[i].Cell.x, fpPos[i].Cell.y)] = (fpData[i].Width, fpData[i].Height);
                fpPos.Dispose();
                fpData.Dispose();
            }
            footprintQuery.Dispose();

            // Register every building cell — RegisterRect is idempotent (HashSet internally)
            var positions = buildingQuery.ToComponentDataArray<GridPosition>(Allocator.Temp);
            for (int i = 0; i < positions.Length; i++)
            {
                int x = positions[i].Cell.x;
                int y = positions[i].Cell.y;
                int fw = 1, fh = 1;
                if (footprintMap.TryGetValue((x, y), out var fp)) { fw = fp.Item1; fh = fp.Item2; }
                GridOccupancy.Instance.RegisterRect(x, y, fw, fh);
            }
            positions.Dispose();
            buildingQuery.Dispose();
        }

        // ----------------------------------------------------------------
        // Placement helpers
        // ----------------------------------------------------------------

        private void PlaceAdjacentGroup(FieldEntry entry, ref int index, List<Vector2Int> candidates)
        {
            // Find first valid anchor cell
            Vector2Int anchor = FindNextFreeCandidate(ref index, candidates);
            if (anchor.x < 0) return;

            OccupyAndSpawn(anchor.x, anchor.y, entry.fieldDefinition);

            // Place second field adjacent to anchor
            bool placedSecond = false;
            foreach (var dir in Cardinals)
            {
                var neighbor = anchor + dir;
                if (!IsValidCandidate(neighbor.x, neighbor.y)) continue;
                if (GridOccupancy.Instance != null && GridOccupancy.Instance.IsOccupied(neighbor.x, neighbor.y)) continue;

                OccupyAndSpawn(neighbor.x, neighbor.y, entry.fieldDefinition);
                placedSecond = true;
                break;
            }

            if (!placedSecond)
                GameLogger.Warning($"[FieldGenerator] Could not place adjacent neighbor for {entry.fieldDefinition.displayName}. Placing fallback at next candidate.");

            // Place any remaining count beyond the first pair
            for (int i = 2; i < entry.count; i++)
                PlaceSingle(entry.fieldDefinition, ref index, candidates);
        }

        private void PlaceSingle(FieldSO fieldSO, ref int index, List<Vector2Int> candidates)
        {
            Vector2Int cell = FindNextFreeCandidate(ref index, candidates);
            if (cell.x < 0) return;
            OccupyAndSpawn(cell.x, cell.y, fieldSO);
        }

        private Vector2Int FindNextFreeCandidate(ref int index, List<Vector2Int> candidates)
        {
            while (index < candidates.Count)
            {
                var c = candidates[index++];
                // Skip cells already claimed by another field or a pre-placed building
                if (_fieldMap.ContainsKey(c)) continue;
                if (GridOccupancy.Instance != null && GridOccupancy.Instance.IsOccupied(c.x, c.y)) continue;
                return c;
            }
            GameLogger.Warning("[FieldGenerator] Ran out of candidate cells for field placement.");
            return new Vector2Int(-1, -1);
        }

        private void OccupyAndSpawn(int x, int y, FieldSO fieldSO)
        {
            // Do NOT register in GridOccupancy — _fieldMap tracks field cells.
            // GridOccupancy is reserved for placed buildings so RestoreCell colours correctly.
            var key = new Vector2Int(x, y);
            _fieldMap[key] = fieldSO;

            float cs  = gridRenderer.CellSize;
            var   pos = new Vector3(x * cs, 0.5f, y * cs);

            var go = new GameObject();
            go.transform.SetParent(transform, worldPositionStays: false);
            go.transform.position = pos;

            var instance = go.AddComponent<FieldInstance>();
            instance.Initialize(fieldSO);
            instance.Cell = key;
            _instanceMap[key] = instance;

            // Collider lets ManualFieldCollector confirm the player tapped this specific field.
            var col = go.AddComponent<SphereCollider>();
            col.center = new Vector3(0f, 0.5f, 0f);
            col.radius = 0.5f;

            gridRenderer.SetFieldTileColor(x, y, fieldSO.fieldColor);

            var effect = go.AddComponent<FieldEffect>();
            effect.Initialize(fieldSO.fieldColor, _fieldParticleMaterial);

            // Field overlay (wire mesh, or a FieldVisualStyle concept); pops on tap. The cell picks
            // the concept when the dev setting is Mixed, so neighbours show different ones.
            // Metallurgy's ore fields are seams instead (OreSeam, 2026-12-07): rock with cracks glowing in the ore's colour.
            if (OreSeam.Handles(fieldSO)) go.AddComponent<OreSeam>().Initialize(fieldSO, cs, x, y);
            else go.AddComponent<FieldWireMesh>().Initialize(fieldSO.fieldColor, cs, x * 2 + y * 3);

            // Per-field tap cooldown + radial countdown wheel (built lazily on first cooldown).
            go.AddComponent<FieldCooldownIndicator>();

            if (ColorBlindPalette.Enabled) ItemLabels.AttachField(go, fieldSO, cs);

            // Outside the build area: hidden until Grid Expansion opens the cell (GridRenderer re-shows it then).
            if (!gridRenderer.IsBuildable(x, y)) go.SetActive(false);
        }

        // ----------------------------------------------------------------
        // Exclusion zone
        // ----------------------------------------------------------------

        /// <summary>
        /// Populates <see cref="_demonExclusionZone"/> with every grid cell whose Chebyshev
        /// distance to any <see cref="EntropySinkTag"/> building is ≤ <see cref="demonClearance"/>.
        /// </summary>
        private void BuildDemonExclusionZone()
        {
            _demonExclusionZone.Clear();
            if (demonClearance <= 0) return;

            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null) return;

            using var query = world.EntityManager.CreateEntityQuery(
                ComponentType.ReadOnly<DemonTag>(),
                ComponentType.ReadOnly<GridPosition>()
            );

            if (query.IsEmpty) return;

            var positions = query.ToComponentDataArray<GridPosition>(Allocator.Temp);
            for (int i = 0; i < positions.Length; i++)
            {
                int cx = positions[i].Cell.x;
                int cy = positions[i].Cell.y;
                for (int dx = -demonClearance; dx <= demonClearance; dx++)
                for (int dy = -demonClearance; dy <= demonClearance; dy++)
                    _demonExclusionZone.Add(new Vector2Int(cx + dx, cy + dy));
            }
            positions.Dispose();
        }

        // ----------------------------------------------------------------
        // Candidate list
        // ----------------------------------------------------------------

        /// <summary>
        /// Fields spawn inside the original 20x20 map. The map grew to 22x22 (2026-12-02) by a row and column on the
        /// far sides; the seeded shuffle draws from this same list, so keeping it the same keeps every site's
        /// starting fields where they were (the Physics tutorial's spots sit on them).
        /// </summary>
        internal const int FieldSpan = 20;

        private List<Vector2Int> BuildCandidateList()
        {
            var list = new List<Vector2Int>();
            int w = Mathf.Min(gridRenderer.Width, FieldSpan);
            int h = Mathf.Min(gridRenderer.Height, FieldSpan);

            for (int x = edgeMargin; x < w - edgeMargin; x++)
            for (int y = edgeMargin; y < h - edgeMargin; y++)
            {
                if (!_demonExclusionZone.Contains(new Vector2Int(x, y)))
                    list.Add(new Vector2Int(x, y));
            }

            return list;
        }

        private bool IsValidCandidate(int x, int y)
        {
            int w = Mathf.Min(gridRenderer.Width, FieldSpan);
            int h = Mathf.Min(gridRenderer.Height, FieldSpan);
            return x >= edgeMargin && x < w - edgeMargin &&
                   y >= edgeMargin && y < h - edgeMargin &&
                   !_demonExclusionZone.Contains(new Vector2Int(x, y));
        }

        private static void Shuffle<T>(List<T> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = UnityEngine.Random.Range(0, i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }
    }
}
