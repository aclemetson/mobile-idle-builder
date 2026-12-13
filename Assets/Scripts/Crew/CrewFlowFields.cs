using System;
using System.Collections.Generic;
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
    /// Main thread only. Jobs that read or write the arrays (the move system's, the scheduled rebuild) are tracked in
    /// <see cref="Pending"/>: <see cref="SetBlocked"/> and <see cref="Dispose"/> complete it first, so an obstacle change
    /// never races a reader (they are rare events; the per-frame path never completes anything).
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

        /// <summary>The last job chain that reads or writes these arrays (set by <see cref="CrewMoveSystem"/> in the game).</summary>
        public JobHandle Pending;

        /// <summary>The most fields a frame rebuilds in the game (C4a; phones are slow, see the C0 spike results).</summary>
        public const int MaxRebuildsPerFrame = 2;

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
            // A field nobody has built yet must read "no path" (not cost 0 everywhere), and a free slot has no cell.
            for (int i = 0; i < Fields.Length; i++) Fields[i] = CrewFlowField.Unreachable;
            for (int i = 0; i < capacity; i++) DestCells[i] = -1;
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
            Pending.Complete();   // a move job may still be reading Blocked
            Blocked[i] = v;
            ObstacleVersion++;
        }

        /// <summary>Slot of the field for this cell, creating (stale) one if needed; -1 when the cache is full.</summary>
        public int GetOrAddDestination(int x, int y)
        {
            int cell = CellIndex(x, y);
            int found = FindDestination(cell);
            if (found >= 0) return found;
            for (int i = 0; i < DestCount; i++)
                if (DestCells[i] < 0) { Occupy(i, cell); return i; }   // reuse a released slot
            if (DestCount >= Capacity) return -1;
            Occupy(DestCount, cell);
            return DestCount++;
        }

        void Occupy(int slot, int cell)
        {
            Pending.Complete();   // a job may be reading the slot's cell
            DestCells[slot] = cell;
            _builtVersion[slot] = -1;
        }

        /// <summary>
        /// Frees every slot that <paramref name="inUse"/> does not list (a building went, a worker went home), so the
        /// cache never fills up with dead destinations. A freed slot has no cell and is never stale.
        /// </summary>
        public int ReleaseUnused(ICollection<int> inUse)
        {
            int freed = 0;
            for (int i = 0; i < DestCount; i++)
                if (DestCells[i] >= 0 && !inUse.Contains(i))
                {
                    Pending.Complete();
                    DestCells[i] = -1;
                    freed++;
                }
            return freed;
        }

        public int FindDestination(int cell)
        {
            for (int i = 0; i < DestCount; i++) if (DestCells[i] == cell) return i;
            return -1;
        }

        public bool IsStale(int slot) => DestCells[slot] >= 0 && _builtVersion[slot] != ObstacleVersion;

        public int StaleCount()
        {
            int n = 0;
            for (int i = 0; i < DestCount; i++) if (IsStale(i)) n++;
            return n;
        }

        /// <summary>Walking cost from a cell to the slot's destination (Unreachable when there is no path).</summary>
        public int Cost(int slot, int x, int y) => Fields[slot * Cells + CellIndex(x, y)];

        /// <summary>
        /// Rebuilds stale fields now (Burst, parallel across destinations; or serially on the main thread), at most
        /// <paramref name="max"/> of them, lowest slot first. Completes the job: for tests, the spike scene and the
        /// benchmark. The game uses <see cref="ScheduleRebuildStale"/>.
        /// </summary>
        public int RebuildStale(bool singleThread = false, int max = int.MaxValue)
        {
            int stale = Math.Min(StaleCount(), max);
            LastRebuildCount = stale;
            if (stale == 0) { LastRebuildMs = 0; return 0; }

            long t0 = Stopwatch.GetTimestamp();
            Pending.Complete();
            var slots = new NativeArray<int>(stale, Allocator.TempJob);
            int k = 0;
            for (int i = 0; i < DestCount && k < stale; i++) if (IsStale(i)) slots[k++] = i;

            var job = new BuildFlowFieldJob
            {
                Width = Width, Height = Height, Blocked = Blocked, DestCells = DestCells, Slots = slots, Fields = Fields,
            };
            if (singleThread) job.Run(stale);
            else job.Schedule(stale, 1).Complete();
            for (int j = 0; j < stale; j++) _builtVersion[slots[j]] = ObstacleVersion;
            slots.Dispose();

            TotalFieldBuilds += stale;
            LastRebuildMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            return stale;
        }

        /// <summary>
        /// Schedules the rebuild of up to <paramref name="max"/> stale fields (lowest slot first) after
        /// <paramref name="dependency"/> and returns the new handle; nothing is completed. Anything that reads the fields
        /// must be scheduled after the returned handle. The slots are marked built at once (the job writes them before
        /// any job chained after it reads them), so the next call picks the next ones. Returns the dependency unchanged
        /// when nothing is stale. <paramref name="scheduled"/> is how many were scheduled.
        /// </summary>
        public JobHandle ScheduleRebuildStale(int max, JobHandle dependency, out int scheduled)
        {
            int stale = Math.Min(StaleCount(), max);
            scheduled = stale;
            if (stale <= 0) return dependency;

            var slots = new NativeArray<int>(stale, Allocator.TempJob);
            int k = 0;
            for (int i = 0; i < DestCount && k < stale; i++) if (IsStale(i)) slots[k++] = i;
            for (int j = 0; j < stale; j++) _builtVersion[slots[j]] = ObstacleVersion;

            var job = new BuildFlowFieldJob
            {
                Width = Width, Height = Height, Blocked = Blocked, DestCells = DestCells, Slots = slots, Fields = Fields,
            };
            var h = job.Schedule(stale, 1, dependency);
            TotalFieldBuilds += stale;
            return slots.Dispose(h);
        }

        /// <summary>Marks every field stale (forces a full rebuild; used by the benchmark).</summary>
        public void InvalidateAll()
        {
            for (int i = 0; i < DestCount; i++) _builtVersion[i] = -1;
        }

        /// <summary>
        /// The singleton's view. <paramref name="wholeCapacity"/> (the game) reports every slot as addressable, so the
        /// component never changes after it is created (writing it would sync the move jobs); the spike reports the span in use.
        /// </summary>
        public CrewNav ToNav(bool wholeCapacity = false) => new CrewNav
        {
            Width = Width, Height = Height, DestCount = wholeCapacity ? Capacity : DestCount,
            Blocked = Blocked, DestCells = DestCells, Fields = Fields,
        };

        public void Dispose()
        {
            Pending.Complete();
            if (Blocked.IsCreated)   Blocked.Dispose();
            if (DestCells.IsCreated) DestCells.Dispose();
            if (Fields.IsCreated)    Fields.Dispose();
        }
    }
}
