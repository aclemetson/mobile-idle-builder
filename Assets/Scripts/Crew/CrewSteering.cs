using Unity.Collections;
using Unity.Mathematics;

namespace MobileIdleBuilder.Crew
{
    /// <summary>
    /// Per-agent walking rules (Burst-safe, pure): follow the flow field of the agent's destination,
    /// keep apart from neighbours, never enter a blocked cell. Used by <see cref="CrewMoveSystem"/>
    /// and by the EditMode tests directly.
    /// </summary>
    public static class CrewSteering
    {
        public const float ArrivePause       = 0.6f;  // seconds standing at a destination
        public const float ConfusedRepick    = 4f;    // seconds confused before trying another destination
        public const float SeparationRadius  = 0.35f; // cells
        public const float SeparationWeight  = 1.2f;  // cells/s of push at full overlap

        public static int CellOf(float2 p, int w, int h)
        {
            int x = (int)math.floor(p.x), y = (int)math.floor(p.y);
            if (x < 0 || y < 0 || x >= w || y >= h) return -1;
            return y * w + x;
        }

        public static float2 CellCentre(int cell, int w) => new float2(cell % w + 0.5f, cell / w + 0.5f);

        /// <summary>A different destination slot than the current one (when there is more than one).</summary>
        public static int PickTarget(ref Random rng, int current, int destCount)
        {
            if (destCount <= 1) return 0;
            int t = rng.NextInt(0, destCount - 1);
            return t >= current ? t + 1 : t;
        }

        /// <summary>
        /// Advances one agent by dt. <paramref name="separation"/> is the push from neighbours
        /// (<see cref="Separation"/>; zero in tests).
        /// </summary>
        public static void Step(ref CrewAgent a, in CrewNav nav, float dt, float2 separation)
        {
            int w = nav.Width, h = nav.Height;
            var rng = Random.CreateFromIndex(a.Seed);
            a.Position = math.clamp(a.Position, new float2(0.01f), new float2(w - 0.01f, h - 0.01f));
            int cell = CellOf(a.Position, w, h);
            a.Cell = cell;
            a.Timer += dt;

            if (nav.DestCount == 0 || a.Target < 0 || a.Target >= nav.DestCount)
            {
                // No destination at all (a post with no work spot, or the cache is full): wait for one.
                if (a.State != CrewAgentState.Confused) Enter(ref a, CrewAgentState.Confused);
                a.Seed = rng.NextUInt() | 1u;
                return;
            }
            int dest = nav.DestCells[a.Target];
            int offset = a.Target * w * h;
            float2 vel = separation * SeparationWeight;

            if (a.State == CrewAgentState.Arrived)
            {
                if (a.Hold == 0 && a.Timer >= ArrivePause)   // a site worker (Hold) stays at its post
                {
                    a.Target = PickTarget(ref rng, a.Target, nav.DestCount);
                    Enter(ref a, CrewAgentState.Walking);
                }
            }
            else if (cell == dest)
            {
                Enter(ref a, CrewAgentState.Arrived);
            }
            else if (CrewFlowField.TryNextCell(w, h, nav.Blocked, nav.Fields, offset, cell, out int next))
            {
                if (a.State != CrewAgentState.Walking) Enter(ref a, CrewAgentState.Walking);
                float2 to = CellCentre(next, w) - a.Position;
                float len = math.length(to);
                if (len > 1e-4f) vel += to / len * a.Speed;
            }
            else
            {
                if (a.State != CrewAgentState.Confused) Enter(ref a, CrewAgentState.Confused);
                else if (a.Hold == 0 && a.Timer >= ConfusedRepick)
                {
                    // The job goes back to the board: try another destination (stays confused if none is reachable).
                    a.Target = PickTarget(ref rng, a.Target, nav.DestCount);
                    a.Timer = 0f;
                }
            }

            Move(ref a, nav, vel * dt, cell);
            if (math.lengthsq(vel) > 1e-6f) a.Heading = math.normalize(vel);
            a.Cell = CellOf(a.Position, w, h);
            a.Seed = rng.NextUInt() | 1u;
        }

        static void Enter(ref CrewAgent a, CrewAgentState s) { a.State = s; a.Timer = 0f; }

        /// <summary>Moves by delta without entering a blocked cell (slides along walls; a walker standing in one may leave it).</summary>
        static void Move(ref CrewAgent a, in CrewNav nav, float2 delta, int fromCell)
        {
            int w = nav.Width, h = nav.Height;
            float2 max = new float2(w - 0.01f, h - 0.01f);
            bool fromBlocked = fromCell >= 0 && nav.Blocked[fromCell] != 0;
            float2 p = math.clamp(a.Position + delta, new float2(0.01f), max);
            if (Open(p, nav, fromBlocked)) { a.Position = p; return; }
            float2 px = math.clamp(new float2(a.Position.x + delta.x, a.Position.y), new float2(0.01f), max);
            if (Open(px, nav, fromBlocked)) { a.Position = px; return; }
            float2 py = math.clamp(new float2(a.Position.x, a.Position.y + delta.y), new float2(0.01f), max);
            if (Open(py, nav, fromBlocked)) a.Position = py;
        }

        static bool Open(float2 p, in CrewNav nav, bool fromBlocked)
        {
            int c = CellOf(p, nav.Width, nav.Height);
            return c >= 0 && (fromBlocked || nav.Blocked[c] == 0);
        }

        /// <summary>
        /// Push away from agents closer than <see cref="SeparationRadius"/>, using the agents binned by
        /// cell (counting sort: agents of cell c are sorted[cellStart[c] .. cellStart[c+1])); positions is the
        /// snapshot of every agent's position in query order.
        /// </summary>
        public static float2 Separation(int self, float2 p, NativeArray<float2> positions,
                                        NativeArray<int> cellStart, NativeArray<int> sorted, int w, int h)
        {
            int cx = (int)math.floor(p.x), cy = (int)math.floor(p.y);
            float2 push = float2.zero;
            const float r = SeparationRadius;
            for (int y = math.max(0, cy - 1); y <= math.min(h - 1, cy + 1); y++)
            for (int x = math.max(0, cx - 1); x <= math.min(w - 1, cx + 1); x++)
            {
                int c = y * w + x;
                for (int k = cellStart[c]; k < cellStart[c + 1]; k++)
                {
                    int j = sorted[k];
                    if (j == self) continue;
                    float2 d = p - positions[j];
                    float dsq = math.lengthsq(d);
                    if (dsq >= r * r) continue;
                    float dist = math.sqrt(dsq);
                    // Exactly on top of each other: split by index so the pair moves apart.
                    float2 dir = dist > 1e-4f ? d / dist : new float2(self < j ? 1f : -1f, 0f);
                    push += dir * ((r - dist) / r);
                }
            }
            return push;
        }
    }
}
