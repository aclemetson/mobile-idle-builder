using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Field diagnostics for stalled streams (#784: a stack sat in front of a Molecular Synthesizer / Electrolyzer that
    /// needed it). Once a second it looks at the front item of every stream segment; when one has not moved for
    /// <see cref="StallSeconds"/> of game time it writes a report: the item and stack, the segment (water, flow, where it
    /// leads) and every building beside it (what it holds of the item, its capacity, whether its recipe uses it). Only
    /// the head of a jam is reported, not every segment queued behind it, and each stall once until it clears.
    /// <para>
    /// Reports go to the device log as warnings (all builds) and to <see cref="LogFileName"/> in
    /// <c>Application.persistentDataPath</c>, which survives the logcat ring buffer. On Android:
    /// <c>adb pull /sdcard/Android/data/&lt;package&gt;/files/stream_stalls.log</c>.
    /// </para>
    /// </summary>
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(ConveyorSystem))]
    public partial class StreamStallMonitor : SystemBase
    {
        public const float  StallSeconds   = 10f;
        public const float  SampleSeconds  = 1f;
        public const string LogFileName    = "stream_stalls.log";
        public const long   MaxLogBytes    = 256 * 1024;

        /// <summary>Every report, for tests and the dev console. Not raised for "cleared" lines.</summary>
        public static event Action<string> Reported;

        /// <summary>False in tests, so they leave no file behind.</summary>
        internal static bool WriteToFile = true;

        readonly StallTracker _tracker = new StallTracker(StallSeconds);
        readonly HashSet<Entity> _stalledNow = new HashSet<Entity>();
        float _sinceSample;
        Dictionary<int, string> _buildingNames;

        EntityQuery _segmentQuery;
        EntityQuery _buildingQuery;

        protected override void OnCreate()
        {
            _segmentQuery  = GetEntityQuery(ComponentType.ReadOnly<ConveyorSegmentData>(), ComponentType.ReadOnly<StreamSegment>(),
                                            ComponentType.ReadOnly<ConveyorItem>());
            _buildingQuery = GetEntityQuery(ComponentType.ReadOnly<BuildingData>(), ComponentType.ReadOnly<PlacedPortData>());
            RequireForUpdate(_segmentQuery);
        }

        protected override void OnUpdate()
        {
            float dt = SystemAPI.Time.DeltaTime;
            if (dt <= 0f) return;   // paused (dialogue, menus): nothing is moving on purpose
            _sinceSample += dt;
            if (_sinceSample < SampleSeconds) return;
            float elapsed = _sinceSample;
            _sinceSample = 0f;

            var segs = _segmentQuery.ToEntityArray(Allocator.Temp);
            var alive = new HashSet<Entity>();
            _stalledNow.Clear();
            foreach (var e in segs)
            {
                alive.Add(e);
                var items = EntityManager.GetBuffer<ConveyorItem>(e, true);
                if (items.Length == 0) { _tracker.Clear(e); continue; }
                var front = items[0];
                if (_tracker.Observe(e, front.ItemID, front.Quantity, front.Progress, elapsed))
                    _stalledNow.Add(e);
            }

            foreach (var e in segs)
            {
                if (!_stalledNow.Contains(e)) continue;
                // Only the head of a jam: the segment it feeds is not itself stalled.
                var seg = EntityManager.GetComponentData<ConveyorSegmentData>(e);
                if (seg.NextSegment != Entity.Null && _stalledNow.Contains(seg.NextSegment)) continue;
                if (!_tracker.MarkReported(e)) continue;
                Report(Describe(e, seg));
            }

            // A reported stall that moved on, emptied or was demolished: note it so the log shows how long it lasted.
            var cleared = _tracker.Forget(alive);
            cleared.AddRange(_tracker.TakeCleared());
            foreach (var key in cleared)
            {
                string line = $"[StreamStall] cleared (segment {key.Index}:{key.Version})";
                GameLogger.Info(line);
                Write(line);
            }
            segs.Dispose();
        }

        string Describe(Entity e, in ConveyorSegmentData seg)
        {
            var items  = EntityManager.GetBuffer<ConveyorItem>(e, true);
            var front  = items[0];
            var stream = EntityManager.GetComponentData<StreamSegment>(e);
            string where = seg.NextSegment != Entity.Null ? "feeds the next segment"
                         : seg.OutputBlocked ? "dead end (output blocked)" : "stream mouth";
            if (EntityManager.HasComponent<BeltSplit>(e)) where += ", split";

            var sb = new StringBuilder();
            sb.Append($"[StreamStall] {ItemName(front.ItemID)} (id {front.ItemID}) x{front.Quantity} stopped {_tracker.StalledFor(e):0}s ")
              .Append($"at ({seg.Cell.x},{seg.Cell.y}) progress {front.Progress:0.00}, {items.Length} item(s) on the tile; ")
              .Append($"water {(stream.HasSource != 0 ? "yes" : "NO (dry)")} flow {stream.Flow:0.##} L/s; {where}; ")
              .Append($"active world {WorldGate.ActiveWorldId() ?? "?"}.");

            foreach (var (b, dir) in BuildingsBeside(seg.Cell))
                sb.Append(' ').Append(DescribeBuilding(b, dir, front.ItemID, front.Quantity));
            return sb.ToString();
        }

        string DescribeBuilding(Entity b, int dir, int itemId, int qty)
        {
            var bd = EntityManager.GetComponentData<BuildingData>(b);
            var sb = new StringBuilder($"| {DirName(dir)}: {BuildingName(bd.BuildingType)}");
            if (EntityManager.HasComponent<StorageTag>(b))   sb.Append(" [Storage]");
            if (EntityManager.HasComponent<EntropySinkTag>(b)) sb.Append(" [sink]");
            if (EntityManager.HasComponent<InputOff>(b))     sb.Append(" [input off]");
            if (!bd.IsActive) sb.Append(" [inactive]");

            int cap = EntityManager.HasComponent<BuildingInventoryConfig>(b)
                ? EntityManager.GetComponentData<BuildingInventoryConfig>(b).InputCapacity : -1;
            if (EntityManager.HasBuffer<BuildingInputSlot>(b))
            {
                var input = EntityManager.GetBuffer<BuildingInputSlot>(b, true);
                int held  = SlotBufferUtils.CountInInputBuffer(input, itemId);
                sb.Append($" holds {held}/{cap} of it (stack fits: {(StreamStackRules.HasRoomFor(held, qty, cap) ? "yes" : "NO")})");
            }
            if (EntityManager.HasComponent<RecipeProcessData>(b))
            {
                var recipe = EntityManager.GetComponentData<RecipeProcessData>(b);
                bool uses = EntityManager.HasBuffer<RecipeInputSlot>(b)
                            && InputAcceptance.RecipeUses(EntityManager.GetBuffer<RecipeInputSlot>(b, true), itemId);
                sb.Append($", recipe {recipe.RecipeID} {(uses ? "uses" : "does not use")} it, inputs ready {recipe.InputsSatisfied}");
            }
            if (EntityManager.HasBuffer<BuildingOutputSlot>(b))
                sb.Append($", output {SlotBufferUtils.TotalInOutputBuffer(EntityManager.GetBuffer<BuildingOutputSlot>(b, true))}");
            if (EntityManager.HasBuffer<StorageOverflowSlot>(b))
            {
                int over = 0;
                foreach (var s in EntityManager.GetBuffer<StorageOverflowSlot>(b, true)) over += s.Quantity;
                sb.Append($", overflow queue {over}");
            }
            if (EntityManager.HasBuffer<PlacedPortData>(b))
            {
                var ports = EntityManager.GetBuffer<PlacedPortData>(b, true);
                sb.Append(", ports");
                foreach (var p in ports)   // every port: which side faces this tile matters
                    sb.Append($" {(p.PortType == (int)PortType.Input ? "in" : "out")}@({p.CellX},{p.CellY}){DirName(p.Facing)}");
            }
            return sb.ToString();
        }

        // Buildings with a port on one of the four cells around the tile, and the side they are on.
        List<(Entity, int)> BuildingsBeside(int2 cell)
        {
            var found = new List<(Entity, int)>();
            var buildings = _buildingQuery.ToEntityArray(Allocator.Temp);
            foreach (var b in buildings)
            {
                var ports = EntityManager.GetBuffer<PlacedPortData>(b, true);
                for (int dir = 0; dir < 4; dir++)
                {
                    var n = cell + Step(dir);
                    bool beside = false;
                    foreach (var p in ports) if (p.CellX == n.x && p.CellY == n.y) { beside = true; break; }
                    if (beside) { found.Add((b, dir)); break; }
                }
            }
            buildings.Dispose();
            return found;
        }

        static int2 Step(int dir) => ConveyorTopology.Adjacent(int2.zero, dir);

        static string DirName(int dir) => dir switch { 0 => "N", 1 => "E", 2 => "S", 3 => "W", _ => "?" };

        static string ItemName(int id) => ItemDatabase.GetStatic(id)?.DisplayName ?? "item";

        string BuildingName(int buildingType)
        {
            if (_buildingNames == null)
            {
                _buildingNames = new Dictionary<int, string>();
                var db = Resources.Load<BuildingDatabaseSO>("BuildingDatabase");
                if (db?.allBuildings != null)
                    foreach (var b in db.allBuildings)
                        if (b != null) _buildingNames[b.buildingId] = b.id;
            }
            return _buildingNames.TryGetValue(buildingType, out var n) ? n : $"building {buildingType}";
        }

        static void Report(string line)
        {
            GameLogger.Warning(line);
            Write(line);
            Reported?.Invoke(line);
        }

        static void Write(string line)
        {
            if (!WriteToFile) return;
            try
            {
                string path = Path.Combine(Application.persistentDataPath, LogFileName);
                var info = new FileInfo(path);
                if (info.Exists && info.Length > MaxLogBytes)
                    File.Copy(path, path + ".old", overwrite: true);
                bool restart = info.Exists && info.Length > MaxLogBytes;
                string stamped = $"{DateTime.UtcNow:O} v{Application.version} {line}{Environment.NewLine}";
                if (restart) File.WriteAllText(path, stamped);
                else         File.AppendAllText(path, stamped);
            }
            catch (Exception ex)
            {
                GameLogger.Warning($"[StreamStall] could not write {LogFileName}: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// How long each stream segment's front item has stood still (<see cref="StreamStallMonitor"/>). Pure, so it is
    /// tested without ECS. An item counts as still while the same item and stack sit at the same progress.
    /// </summary>
    public sealed class StallTracker
    {
        const float Epsilon = 0.0005f;

        struct State { public int Item, Qty; public float Progress, Still; public bool Reported; }

        readonly float _threshold;
        readonly Dictionary<Entity, State> _states = new Dictionary<Entity, State>();
        readonly List<Entity> _cleared = new List<Entity>();

        public StallTracker(float thresholdSeconds) => _threshold = thresholdSeconds;

        /// <summary>Records the front item; true once it has been still for the threshold.</summary>
        public bool Observe(Entity key, int item, int qty, float progress, float elapsed)
        {
            if (_states.TryGetValue(key, out var s) && s.Item == item && s.Qty == qty && math.abs(s.Progress - progress) < Epsilon)
                s.Still += elapsed;
            else
            {
                if (s.Reported) _cleared.Add(key);
                s = new State { Item = item, Qty = qty, Progress = progress };
            }
            _states[key] = s;
            return s.Still >= _threshold;
        }

        public float StalledFor(Entity key) => _states.TryGetValue(key, out var s) ? s.Still : 0f;

        /// <summary>True the first time a stall is reported; false while the same stall goes on.</summary>
        public bool MarkReported(Entity key)
        {
            if (!_states.TryGetValue(key, out var s) || s.Reported) return false;
            s.Reported = true;
            _states[key] = s;
            return true;
        }

        /// <summary>The segment emptied: a reported stall there is over.</summary>
        public void Clear(Entity key)
        {
            if (_states.TryGetValue(key, out var s) && s.Reported) _cleared.Add(key);
            _states.Remove(key);
        }

        /// <summary>Drops segments that no longer exist (demolished, world switched); returns those that were reported.</summary>
        public List<Entity> Forget(HashSet<Entity> alive)
        {
            var gone = new List<Entity>();
            var reported = new List<Entity>();
            foreach (var kv in _states) if (!alive.Contains(kv.Key)) { gone.Add(kv.Key); if (kv.Value.Reported) reported.Add(kv.Key); }
            foreach (var k in gone) _states.Remove(k);
            return reported;
        }

        /// <summary>Reported stalls that have since moved on, once each.</summary>
        public List<Entity> TakeCleared()
        {
            var list = new List<Entity>(_cleared);
            _cleared.Clear();
            return list;
        }
    }
}
