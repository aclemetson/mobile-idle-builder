using System;
using System.Collections.Generic;
using System.Text;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Live-vs-snapshot parity log (2026-12-07): what the world the player is in really makes, next to what its idle
    /// snapshot says it makes. The snapshot is what that world pays while the player is in another one or away, so a
    /// gap here is a gap in those payouts. Open question it was added for: Biology's snapshot shares ATP more tightly
    /// than live play (save-system.md).
    ///
    /// Counts, since the player arrived in the world: each crafting building's crafts and the seconds it waited for ATP
    /// (<see cref="LivingBuilding.Wants"/>), what reached the Demon per item (<see cref="WorldTaskService"/> reports
    /// each delivery), and live automation income. Logs <c>[Parity]</c> lines every <see cref="ReportEverySeconds"/>
    /// of game time, when the app pauses, and on the dev console's <c>parity</c> command.
    /// </summary>
    public sealed class IdleParityProbe : MonoBehaviour
    {
        public static IdleParityProbe Instance { get; private set; }

        const float ReportEverySeconds = 300f;
        const float MinWindowSeconds   = 60f;

        sealed class Row
        {
            public int RecipeId;
            public int Crafts;
            public float AtpWait;
            public float LastProgress = -1f;
        }

        readonly Dictionary<Vector2Int, Row> _rows = new();
        readonly Dictionary<int, long> _delivered = new();
        int    _site = -1;
        float  _start, _lastReport;
        double _incomeStart;
        EntityQuery _query;
        World  _queryWorld;

#if DEVELOPMENT_BUILD || UNITY_EDITOR   // a diagnostic: it reads every crafting building every frame, so players don't run it
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
#endif
        static void Create() => DontDestroyOnLoad(new GameObject(nameof(IdleParityProbe), typeof(IdleParityProbe)));

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
        }

        void OnEnable() { if (Instance == null) Instance = this; }
        void OnDestroy() { if (Instance == this) Instance = null; }

        void OnApplicationPause(bool paused) { if (paused) Log(); }

        /// <summary>Called by <see cref="WorldTaskService"/> for each item that reached the Demon this frame.</summary>
        public static void Delivered(int itemId, int quantity)
        {
            var p = Instance;
            if (p == null || p._site < 0 || quantity <= 0) return;
            p._delivered.TryGetValue(itemId, out long had);
            p._delivered[itemId] = had + quantity;
        }

        void Update()
        {
            var bridge = ECSLoadBridge.Instance;
            var save   = SaveManager.Instance?.Current;
            var world  = World.DefaultGameObjectInjectionWorld;
            if (bridge == null || !bridge.IsLoaded || save?.currentRun == null || world == null) { _site = -1; return; }
            var em = world.EntityManager;

            if (_site != save.currentRun.activeSiteIndex) Restart(save.currentRun.activeSiteIndex, em);

            if (_queryWorld != world)
            {
                _queryWorld = world;
                _query = em.CreateEntityQuery(ComponentType.ReadOnly<RecipeProcessData>(),
                    ComponentType.ReadOnly<GridPosition>(), ComponentType.ReadOnly<RecipeInputSlot>());
            }

            float dt = Time.deltaTime;
            using (var entities = _query.ToEntityArray(Allocator.Temp))
                foreach (var e in entities)
                {
                    if (em.GetBuffer<RecipeInputSlot>(e, isReadOnly: true).Length == 0) continue;   // collectors and pools
                    var cell = em.GetComponentData<GridPosition>(e).Cell;
                    var key  = new Vector2Int(cell.x, cell.y);
                    var p    = em.GetComponentData<RecipeProcessData>(e);
                    if (!_rows.TryGetValue(key, out var row) || row.RecipeId != p.RecipeID)
                        _rows[key] = row = new Row { RecipeId = p.RecipeID };
                    if (row.LastProgress >= 0f && p.Progress + 1e-3f < row.LastProgress) row.Crafts++;
                    row.LastProgress = p.Progress;
                    if (em.HasComponent<LivingBuilding>(e) && em.GetComponentData<LivingBuilding>(e).Wants != 0)
                        row.AtpWait += dt;
                }

            if (Time.time - _lastReport >= ReportEverySeconds) Log();
        }

        void Restart(int site, EntityManager em)
        {
            _site = site;
            _rows.Clear();
            _delivered.Clear();
            _start = _lastReport = Time.time;
            _incomeStart = Income(em);
        }

        static double Income(EntityManager em)
        {
            using var q = em.CreateEntityQuery(ComponentType.ReadOnly<AutomationIncome>());
            return q.HasSingleton<AutomationIncome>() ? q.GetSingleton<AutomationIncome>().Total : 0d;
        }

        /// <summary>Writes the report to the log (when the window is long enough) and returns it.</summary>
        public string Log(bool force = false)
        {
            _lastReport = Time.time;
            float seconds = Time.time - _start;
            var save  = SaveManager.Instance?.Current;
            var world = World.DefaultGameObjectInjectionWorld;
            if (_site < 0 || save == null || world == null) return "[Parity] not running (game not loaded).";
            if (!force && seconds < MinWindowSeconds) return null;
            var em = world.EntityManager;

            var snapCrafts = new Dictionary<Vector2Int, float>();
            var rates = GridSaveService.Instance?.ActiveCraftRates;
            if (rates != null) foreach (var kv in WorldPrimer.ByCell(rates)) snapCrafts[kv.Key] = kv.Value;

            var snapItems = new Dictionary<int, float>();
            if (save.idleSnapshot?.chains != null)
                foreach (var c in save.idleSnapshot.chains)
                    if (c.endsAtEntropySink && !c.notDelivered)
                    {
                        snapItems.TryGetValue(c.itemId, out float had);
                        snapItems[c.itemId] = had + c.itemsPerSecond;
                    }

            var buildings = new List<ParityReport.Building>();
            foreach (var kv in _rows)
            {
                snapCrafts.TryGetValue(kv.Key, out float snap);
                buildings.Add(new ParityReport.Building
                {
                    Cell = kv.Key, RecipeId = kv.Value.RecipeId, Crafts = kv.Value.Crafts,
                    AtpWait = kv.Value.AtpWait, SnapshotCraftsPerSecond = snap,
                });
            }

            string atp = null;
            using (var q = em.CreateEntityQuery(ComponentType.ReadOnly<AtpPool>()))
                if (q.HasSingleton<AtpPool>())
                {
                    var pool = q.GetSingleton<AtpPool>();
                    atp = $"floating {pool.Floating}/{pool.Cap}, waiting {pool.Waiting}, {pool.PerMinute:0.#}/min";
                }

            string report = ParityReport.Build(
                WorldRules.ActiveWorld(save)?.id ?? "?", _site, seconds,
                Income(em) - _incomeStart, WorldStats.LayoutRate(save.idleSnapshot),
                buildings, snapItems, _delivered, ItemName, atp);
            GameLogger.Info(report);
            return report;
        }

        static string ItemName(int id) => ItemDatabase.GetStatic(id)?.name ?? id.ToString();
    }

    /// <summary>The <c>[Parity]</c> report text. Pure, for tests.</summary>
    public static class ParityReport
    {
        public struct Building
        {
            public Vector2Int Cell;
            public int   RecipeId;
            public int   Crafts;
            public float AtpWait;
            public float SnapshotCraftsPerSecond;
        }

        public static string Build(string worldId, int site, float seconds, double liveIncome, double snapshotRate,
            IEnumerable<Building> buildings, IReadOnlyDictionary<int, float> snapshotItemsPerSecond,
            IReadOnlyDictionary<int, long> delivered, Func<int, string> itemName, string atp)
        {
            seconds = Mathf.Max(seconds, 1e-3f);
            double live = liveIncome / seconds;
            var sb = new StringBuilder();
            sb.Append($"[Parity] world={worldId} site={site} window={seconds:0}s live={live:0}/s snapshot={snapshotRate:0}/s");
            sb.Append(snapshotRate > 0d ? $" ratio={live / snapshotRate:0.00}" : " ratio=n/a");
            if (atp != null) sb.Append($" atp[{atp}]");

            var rows = new List<Building>(buildings ?? Array.Empty<Building>());
            rows.Sort((a, b) => a.Cell.y != b.Cell.y ? a.Cell.y.CompareTo(b.Cell.y) : a.Cell.x.CompareTo(b.Cell.x));
            foreach (var b in rows)
            {
                float liveRate = b.Crafts / seconds;
                sb.Append($"\n[Parity] b({b.Cell.x},{b.Cell.y}) r{b.RecipeId} crafts/min live={liveRate * 60f:0.00} snap={b.SnapshotCraftsPerSecond * 60f:0.00}");
                sb.Append(b.SnapshotCraftsPerSecond > 0f ? $" ratio={liveRate / b.SnapshotCraftsPerSecond:0.00}" : " ratio=n/a");
                sb.Append($" n={b.Crafts} atpWait={b.AtpWait / seconds * 100f:0}%");
            }

            var items = new SortedSet<int>();
            if (snapshotItemsPerSecond != null) foreach (var k in snapshotItemsPerSecond.Keys) items.Add(k);
            if (delivered != null) foreach (var k in delivered.Keys) items.Add(k);
            foreach (int id in items)
            {
                float expect = 0f; long got = 0;
                snapshotItemsPerSecond?.TryGetValue(id, out expect);
                delivered?.TryGetValue(id, out got);
                sb.Append($"\n[Parity] demon {itemName?.Invoke(id) ?? id.ToString()} live={got} snap={expect * seconds:0.0}");
            }
            return sb.ToString();
        }
    }
}
