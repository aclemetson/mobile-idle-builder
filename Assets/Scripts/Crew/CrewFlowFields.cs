using System;
using System.Diagnostics;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace MobileIdleBuilder.Crew
{
    /// <summary>
    /// Grid flow fields: for one destination cell, the cost of the shortest walk from every cell to it
    /// (Dijkstra, 8 neighbours, straight 10 / diagonal 14, no cutting a blocked corner). Blocked cells
    /// and cells with no path hold <see cref="Unreachable"/>. A walker steps to the neighbour that
    /// minimises neighbour cost + step cost (<see cref="TryNextCell"/>).
    /// Burst-safe statics: used by <see cref="BuildFlowFieldJob"/> and <see cref="CrewMoveSystem"/>.
    /// </summary>
    public static class CrewFlowField
    {
        public const int Unreachable  = int.MaxValue;
        public const int StraightCost = 10;
        public const int DiagonalCost = 14;

        public static int StepCost(int dx, int dy) => (dx != 0 && dy != 0) ? DiagonalCost : StraightCost;

        /// <summary>
        /// True when a walker may step from (x, y) by (dx, dy): the target is inside and open, and a
        /// diagonal step does not cut the corner of a blocked cell. Symmetric, so the reverse search
        /// used to build a field gives the forward walking cost.
        /// </summary>
        public static bool CanStep(int w, int h, NativeArray<byte> blocked, int x, int y, int dx, int dy)
        {
            int nx = x + dx, ny = y + dy;
            if (nx < 0 || ny < 0 || nx >= w || ny >= h) return false;
            if (blocked[ny * w + nx] != 0) return false;
            if (dx != 0 && dy != 0)
            {
                if (blocked[y * w + nx] != 0) return false;
                if (blocked[ny * w + x] != 0) return false;
            }
            return true;
        }

        /// <summary>Writes the field for <paramref name="target"/> into fields[offset .. offset + w*h).</summary>
        public static void Build(int w, int h, NativeArray<byte> blocked, int target, NativeArray<int> fields, int offset)
        {
            int cells = w * h;
            for (int c = 0; c < cells; c++) fields[offset + c] = Unreachable;
            if (target < 0 || target >= cells || blocked[target] != 0) return;

            var heap = new NativeList<int2>(math.max(16, cells / 4), Allocator.Temp); // (cost, cell)
            fields[offset + target] = 0;
            Push(ref heap, new int2(0, target));
            while (heap.Length > 0)
            {
                int2 top = Pop(ref heap);
                int cost = top.x, c = top.y;
                if (cost > fields[offset + c]) continue; // stale entry
                int x = c % w, y = c / w;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    if (!CanStep(w, h, blocked, x, y, dx, dy)) continue;
                    int n = (y + dy) * w + (x + dx);
                    int nc = cost + StepCost(dx, dy);
                    if (nc < fields[offset + n])
                    {
                        fields[offset + n] = nc;
                        Push(ref heap, new int2(nc, n));
                    }
                }
            }
            heap.Dispose();
        }

        /// <summary>
        /// The next cell on a shortest path from <paramref name="cell"/> (min of neighbour cost + step
        /// cost). From a blocked cell (an obstacle was placed on the walker) the corner rule is skipped
        /// so it can step out. False when no neighbour has a path.
        /// </summary>
        public static bool TryNextCell(int w, int h, NativeArray<byte> blocked, NativeArray<int> fields, int offset,
                                       int cell, out int next)
        {
            next = -1;
            int x = cell % w, y = cell / w;
            bool inBlocked = blocked[cell] != 0;
            long best = long.MaxValue;
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                int nx = x + dx, ny = y + dy;
                if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                int n = ny * w + nx;
                if (inBlocked) { if (blocked[n] != 0) continue; }
                else if (!CanStep(w, h, blocked, x, y, dx, dy)) continue;
                int f = fields[offset + n];
                if (f == Unreachable) continue;
                long total = (long)f + StepCost(dx, dy);
                if (total < best) { best = total; next = n; }
            }
            return next >= 0;
        }

        static void Push(ref NativeList<int2> heap, int2 v)
        {
            heap.Add(v);
            int i = heap.Length - 1;
            while (i > 0)
            {
                int p = (i - 1) >> 1;
                if (heap[p].x <= heap[i].x) break;
                int2 t = heap[p]; heap[p] = heap[i]; heap[i] = t;
                i = p;
            }
        }

        static int2 Pop(ref NativeList<int2> heap)
        {
            int2 top = heap[0];
            int last = heap.Length - 1;
            heap[0] = heap[last];
            heap.RemoveAt(last);
            int i = 0, len = heap.Length;
            while (true)
            {
                int l = 2 * i + 1, r = l + 1, m = i;
                if (l < len && heap[l].x < heap[m].x) m = l;
                if (r < len && heap[r].x < heap[m].x) m = r;
                if (m == i) break;
                int2 t = heap[m]; heap[m] = heap[i]; heap[i] = t;
                i = m;
            }
            return top;
        }
    }

    /// <summary>Rebuilds the listed destination slots, one Dijkstra per job index (parallel across destinations).</summary>
    [BurstCompile(CompileSynchronously = true)]
    public struct BuildFlowFieldJob : IJobParallelFor
    {
        public int Width, Height;
        [ReadOnly] public NativeArray<byte> Blocked;
        [ReadOnly] public NativeArray<int>  DestCells;
        [ReadOnly] public NativeArray<int>  Slots;
        [NativeDisableParallelForRestriction] public NativeArray<int> Fields;

        public void Execute(int index)
        {
            int slot = Slots[index];
            CrewFlowField.Build(Width, Height, Blocked, DestCells[slot], Fields, slot * Width * Height);
        }
    }

    /// <summary>
    /// Owns the walkable grid and one cached flow field per destination. A field is built the first
    /// time it is needed and reused by every walker heading there; any obstacle change bumps
    /// <see cref="ObstacleVersion"/>, which makes every field stale until <see cref="RebuildStale"/>.
    /// Main thread only (no job may be reading the arrays while it writes).
    /// </summary>
    public sealed class CrewFlowFieldCache : IDisposable
    {
        public readonly int Width, Height, Capacity;
        public NativeArray<byte> Blocked;
        public NativeArray<int>  DestCells;
        public NativeArray<int>  Fields;

        readonly int[] _builtVersion;
        public int DestCount { get; private set; }
        public int ObstacleVersion { get; private set; }

        public double LastRebuildMs { get; private set; }
        public int    LastRebuildCount { get; private set; }
        public int    TotalFieldBuilds { get; private set; }

        public CrewFlowFieldCache(int width, int height, int capacity)
        {
            Width = width; Height = height; Capacity = capacity;
            Blocked   = new NativeArray<byte>(width * height, Allocator.Persistent);
            DestCells = new NativeArray<int>(capacity, Allocator.Persistent);
            Fields    = new NativeArray<int>(capacity * width * height, Allocator.Persistent);
            _builtVersion = new int[capacity];
        }

        public int Cells => Width * Height;
        public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;
        public int CellIndex(int x, int y) => y * Width + x;
        public bool IsBlocked(int x, int y) => Blocked[CellIndex(x, y)] != 0;

        public void SetBlocked(int x, int y, bool blocked)
        {
            int i = CellIndex(x, y);
            byte v = (byte)(blocked ? 1 : 0);
            if (Blocked[i] == v) return;
            Blocked[i] = v;
            ObstacleVersion++;
        }

        /// <summary>Slot of the field for this cell, creating (stale) one if needed; -1 when the cache is full.</summary>
        public int GetOrAddDestination(int x, int y)
        {
            int cell = CellIndex(x, y);
            int found = FindDestination(cell);
            if (found >= 0) return found;
            if (DestCount >= Capacity) return -1;
            DestCells[DestCount] = cell;
            _builtVersion[DestCount] = -1;
            return DestCount++;
        }

        public int FindDestination(int cell)
        {
            for (int i = 0; i < DestCount; i++) if (DestCells[i] == cell) return i;
            return -1;
        }

        public bool IsStale(int slot) => _builtVersion[slot] != ObstacleVersion;

        public int StaleCount()
        {
            int n = 0;
            for (int i = 0; i < DestCount; i++) if (IsStale(i)) n++;
            return n;
        }

        /// <summary>Walking cost from a cell to the slot's destination (Unreachable when there is no path).</summary>
        public int Cost(int slot, int x, int y) => Fields[slot * Cells + CellIndex(x, y)];

        /// <summary>Rebuilds every stale field (Burst, parallel across destinations; or serially on the main thread).</summary>
        public int RebuildStale(bool singleThread = false)
        {
            int stale = StaleCount();
            LastRebuildCount = stale;
            if (stale == 0) { LastRebuildMs = 0; return 0; }

            long t0 = Stopwatch.GetTimestamp();
            var slots = new NativeArray<int>(stale, Allocator.TempJob);
            int k = 0;
            for (int i = 0; i < DestCount; i++) if (IsStale(i)) slots[k++] = i;

            var job = new BuildFlowFieldJob
            {
                Width = Width, Height = Height, Blocked = Blocked, DestCells = DestCells, Slots = slots, Fields = Fields,
            };
            if (singleThread) job.Run(stale);
            else job.Schedule(stale, 1).Complete();
            slots.Dispose();

            for (int i = 0; i < DestCount; i++) _builtVersion[i] = ObstacleVersion;
            TotalFieldBuilds += stale;
            LastRebuildMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            return stale;
        }

        /// <summary>Marks every field stale (forces a full rebuild; used by the benchmark).</summary>
        public void InvalidateAll()
        {
            for (int i = 0; i < DestCount; i++) _builtVersion[i] = -1;
        }

        public CrewNav ToNav() => new CrewNav
        {
            Width = Width, Height = Height, DestCount = DestCount, Blocked = Blocked, DestCells = DestCells, Fields = Fields,
        };

        public void Dispose()
        {
            if (Blocked.IsCreated)   Blocked.Dispose();
            if (DestCells.IsCreated) DestCells.Dispose();
            if (Fields.IsCreated)    Fields.Dispose();
        }
    }
}
