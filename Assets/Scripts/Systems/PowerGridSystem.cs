using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Proximity power grids: every group of nodes linked to each other is its own grid with its own eV (#831).
    ///
    /// Each frame:
    ///   1. Clamps every PowerNodeData.CurrentEV to [0, MaxEV] (legacy contract, kept for tests).
    ///   2. Gathers every power node (PowerNodeData + GridPosition) into footprint boxes.
    ///   3. Grids: nodes chain into groups (two link when within max(LinkRadiusA, LinkRadiusB) of each other).
    ///      A group with a generator (MaxEV &gt; 0) is a live grid with supply = its generators' eV. Writes each
    ///      node's PowerNodeData.IsGridLinked (in a live grid).
    ///   4. For each consumer (PowerConsumer + PowerStatus): connected if its footprint is within the
    ///      influence radius of a node in a live grid (two grids: the one with more supply). Working consumers
    ///      (<see cref="WorkDemand"/>, #828) add DrawEV to that grid.
    ///   5. Each grid's ratio = draw &lt;= supply ? 1 : supply/draw; a consumer gets its grid's ratio, 0 unconnected.
    ///   6. Writes the PowerGridState singleton for the HUD (totals, worst ratio, grids short of power).
    ///
    /// Runs before ProductionSystem so crafting reads fresh power state in the same frame.
    /// </summary>
    [BurstCompile]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateBefore(typeof(ProductionSystem))]
    public partial struct PowerGridSystem : ISystem
    {
        private struct GenBox
        {
            public int   MinX, MinY, MaxX, MaxY;
            public float Radius;
            public int   Grid;     // index of the node's grid (#831)
        }

        private struct NodeBox
        {
            public Entity E;
            public int    MinX, MinY, MaxX, MaxY;
            public float  Radius;      // InfluenceRadius (coverage)
            public float  LinkRange;   // LinkRadius (node-to-node connection)
            public float  MaxEV;
            public bool   IsGenerator; // MaxEV > 0
        }

        // Created once and refreshed each update: creating them in OnUpdate costs time every frame (Entities warns).
        private ComponentLookup<PowerNodeData> _nodeLookup;
        private WorkDemand                     _work;

        // Not Burst-compiled: creates the grid-state singleton entity (a structural change).
        public void OnCreate(ref SystemState state)
        {
            _nodeLookup = state.GetComponentLookup<PowerNodeData>(false);
            _work       = WorkDemand.Create(ref state);
            // The grid state singleton always exists so OnUpdate runs even with no power buildings
            // (e.g. to mark a consumer disconnected after its only generator is removed).
            state.EntityManager.CreateEntity(typeof(PowerGridState));
            state.RequireForUpdate<PowerGridState>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            // ---- 1. Legacy clamp ------------------------------------------------
            foreach (var node in SystemAPI.Query<RefRW<PowerNodeData>>())
            {
                if (node.ValueRO.CurrentEV > node.ValueRO.MaxEV)
                    node.ValueRW.CurrentEV = node.ValueRO.MaxEV;
                if (node.ValueRO.CurrentEV < 0f)
                    node.ValueRW.CurrentEV = 0f;
            }

            // ---- 2. Gather all power nodes -------------------------------------
            var allNodes = new NativeList<NodeBox>(8, Allocator.Temp);

            foreach (var (node, pos, entity) in
                     SystemAPI.Query<RefRO<PowerNodeData>, RefRO<GridPosition>>().WithEntityAccess())
            {
                int2 cell = pos.ValueRO.Cell;
                int w = 1, h = 1;
                if (SystemAPI.HasComponent<BuildingFootprint>(entity))
                {
                    var fp = SystemAPI.GetComponent<BuildingFootprint>(entity);
                    w = fp.Width;
                    h = fp.Height;
                }

                allNodes.Add(new NodeBox
                {
                    E           = entity,
                    MinX        = cell.x,
                    MinY        = cell.y,
                    MaxX        = cell.x + w - 1,
                    MaxY        = cell.y + h - 1,
                    Radius      = node.ValueRO.InfluenceRadius,
                    LinkRange   = node.ValueRO.LinkRadius,
                    MaxEV       = node.ValueRO.MaxEV,
                    IsGenerator = node.ValueRO.MaxEV > 0f
                });
            }

            // ---- 3. Grids: nodes chained link by link (#831) -------------------
            // Each group of linked nodes is its own grid with its own supply. A grid is live if it holds a
            // generator; only live grids cover consumers. Two generators that can't reach each other don't share.
            int nodeCount = allNodes.Length;
            var comp  = new NativeArray<int>(nodeCount, Allocator.Temp);
            var stack = new NativeList<int>(8, Allocator.Temp);
            for (int i = 0; i < nodeCount; i++) comp[i] = -1;
            int gridCount = 0;
            for (int i = 0; i < nodeCount; i++)
            {
                if (comp[i] >= 0) continue;
                comp[i] = gridCount;
                stack.Clear();
                stack.Add(i);
                while (stack.Length > 0)
                {
                    int a = stack[stack.Length - 1];
                    stack.RemoveAt(stack.Length - 1);
                    for (int j = 0; j < nodeCount; j++)
                    {
                        if (comp[j] >= 0 || !NodesLinked(allNodes[a], allNodes[j])) continue;
                        comp[j] = gridCount;
                        stack.Add(j);
                    }
                }
                gridCount++;
            }

            var gridSupply = new NativeArray<float>(math.max(gridCount, 1), Allocator.Temp);
            var gridLive   = new NativeArray<bool>(math.max(gridCount, 1), Allocator.Temp);
            var gridDraw   = new NativeArray<float>(math.max(gridCount, 1), Allocator.Temp);
            for (int i = 0; i < nodeCount; i++)
            {
                gridSupply[comp[i]] += allNodes[i].MaxEV;
                if (allNodes[i].IsGenerator) gridLive[comp[i]] = true;
            }

            var   gens        = new NativeList<GenBox>(8, Allocator.Temp);
            float supply      = 0f;
            int   linkedNodes = 0;
            _nodeLookup.Update(ref state);
            var   nodeLookup  = _nodeLookup;

            for (int i = 0; i < nodeCount; i++)
            {
                var  n    = allNodes[i];
                bool live = gridLive[comp[i]];

                // Persist the connectivity result so the HUD/inspector/overlay can read it per node.
                var data = nodeLookup[n.E];
                data.IsGridLinked = live;
                nodeLookup[n.E] = data;

                if (!live) continue;

                linkedNodes++;
                supply += n.MaxEV;
                gens.Add(new GenBox
                {
                    MinX   = n.MinX,
                    MinY   = n.MinY,
                    MaxX   = n.MaxX,
                    MaxY   = n.MaxY,
                    Radius = n.Radius,
                    Grid   = comp[i]
                });
            }

            // ---- 4. Connection + per-grid draw ---------------------------------
            float draw = 0f;
            int   connectedCount = 0;
            int   disconnectedCount = 0;
            // Only a working building draws (#828): off, idle and blocked ones leave their power to the rest.
            _work.Update(ref state);
            var gridOf   = new NativeHashMap<Entity, int>(64, Allocator.Temp);

            foreach (var (consumer, status, pos, entity) in
                     SystemAPI.Query<RefRO<PowerConsumer>, RefRW<PowerStatus>, RefRO<GridPosition>>()
                              .WithEntityAccess())
            {
                int2 cell = pos.ValueRO.Cell;
                int w = 1, h = 1;
                if (SystemAPI.HasComponent<BuildingFootprint>(entity))
                {
                    var fp = SystemAPI.GetComponent<BuildingFootprint>(entity);
                    w = fp.Width;
                    h = fp.Height;
                }

                int grid = CoveringGrid(gens, gridSupply, cell.x, cell.y, cell.x + w - 1, cell.y + h - 1);
                bool connected = grid >= 0;
                status.ValueRW.IsConnected = (byte)(connected ? 1 : 0);

                if (connected)
                {
                    connectedCount++;
                    gridOf[entity] = grid;
                    if (!_work.Wants(entity)) continue;
                    float d = consumer.ValueRO.DrawEV;
                    gridDraw[grid] += d;
                    draw += d;
                }
                else
                {
                    disconnectedCount++;
                }
            }

            // ---- 5. Apply each grid's throttle ratio ---------------------------
            int   shortGrids = 0;
            float worst      = 1f;
            for (int g = 0; g < gridCount; g++)
            {
                float r = GridRatio(gridSupply[g], gridDraw[g]);
                if (r < 0.999f) { shortGrids++; worst = math.min(worst, r); }
            }
            foreach (var (status, entity) in SystemAPI.Query<RefRW<PowerStatus>>().WithEntityAccess())
            {
                status.ValueRW.ThrottleRatio = status.ValueRO.IsConnected != 0 && gridOf.TryGetValue(entity, out int g)
                    ? GridRatio(gridSupply[g], gridDraw[g]) : 0f;
            }

            // ---- 6. Publish grid state -----------------------------------------
            SystemAPI.SetSingleton(new PowerGridState
            {
                Supply            = supply,
                Draw              = draw,
                Ratio             = worst,
                ConnectedCount    = connectedCount,
                DisconnectedCount = disconnectedCount,
                TotalNodeCount    = nodeCount,
                LinkedNodeCount   = linkedNodes,
                ShortGridCount    = shortGrids
            });

            gens.Dispose();
            allNodes.Dispose();
            comp.Dispose();
            stack.Dispose();
            gridSupply.Dispose();
            gridLive.Dispose();
            gridDraw.Dispose();
            gridOf.Dispose();
        }

        /// <summary>A grid's speed: 1 when its supply meets its draw, else supply/draw.</summary>
        public static float GridRatio(float supply, float draw) =>
            (draw <= supply || draw <= 0f) ? 1f : supply / draw;

        /// <summary>
        /// True if two power nodes are within grid-connection range of each other: distance within
        /// max(LinkRange) of the two, ORing both footprint orderings so the test is symmetric. Burst mirror
        /// of <see cref="PowerCoverageMath.NodesLinked"/> (keep the two in sync).
        /// </summary>
        private static bool NodesLinked(in NodeBox a, in NodeBox b)
        {
            float range = math.max(a.LinkRange, b.LinkRange);
            if (range <= 0f) return false;
            return FootprintWithinRadius(a.MinX, a.MinY, a.MaxX, a.MaxY, b.MinX, b.MinY, b.MaxX, b.MaxY, range)
                || FootprintWithinRadius(b.MinX, b.MinY, b.MaxX, b.MaxY, a.MinX, a.MinY, a.MaxX, a.MaxY, range);
        }

        /// <summary>Burst mirror of <see cref="PowerCoverageMath.FootprintWithinRadius"/>.</summary>
        private static bool FootprintWithinRadius(
            int srcMinX, int srcMinY, int srcMaxX, int srcMaxY,
            int tgtMinX, int tgtMinY, int tgtMaxX, int tgtMaxY, float radius)
        {
            if (radius <= 0f) return false;
            float srcW = srcMaxX - srcMinX + 1;
            float srcH = srcMaxY - srcMinY + 1;
            float ccx  = (srcMinX + srcMaxX) * 0.5f;
            float ccy  = (srcMinY + srcMaxY) * 0.5f;
            float rc   = radius + math.max(srcW, srcH) * 0.5f;
            float dx = math.max(0f, math.max((tgtMinX - 0.5f) - ccx, ccx - (tgtMaxX + 0.5f)));
            float dy = math.max(0f, math.max((tgtMinY - 0.5f) - ccy, ccy - (tgtMaxY + 0.5f)));
            return dx * dx + dy * dy <= rc * rc;
        }

        /// <summary>
        /// The grid whose power area reaches the consumer rectangle [cMinX..cMaxX] x [cMinY..cMaxY], or -1. The power
        /// area is a circle centred on a node's footprint with radius Rc = InfluenceRadius + half its larger
        /// dimension; a consumer is reached if any part of its footprint SQUARE (each cell spans +/-0.5) touches it.
        /// Reached by two grids, it joins the one with more supply. Managed mirror of the circle test:
        /// <see cref="PowerCoverageMath.FootprintWithinRadius"/> (keep the two in sync).
        /// </summary>
        private static int CoveringGrid(NativeList<GenBox> gens, NativeArray<float> gridSupply,
                                        int cMinX, int cMinY, int cMaxX, int cMaxY)
        {
            float tMinWX = cMinX - 0.5f, tMaxWX = cMaxX + 0.5f;
            float tMinWY = cMinY - 0.5f, tMaxWY = cMaxY + 0.5f;
            int best = -1;

            for (int i = 0; i < gens.Length; i++)
            {
                var g = gens[i];
                if (g.Radius <= 0f) continue;
                if (best >= 0 && (g.Grid == best || gridSupply[g.Grid] <= gridSupply[best])) continue;

                float srcW = g.MaxX - g.MinX + 1;
                float srcH = g.MaxY - g.MinY + 1;
                float ccx  = (g.MinX + g.MaxX) * 0.5f;
                float ccy  = (g.MinY + g.MaxY) * 0.5f;
                float rc   = g.Radius + math.max(srcW, srcH) * 0.5f;

                float dx = math.max(0f, math.max(tMinWX - ccx, ccx - tMaxWX));
                float dy = math.max(0f, math.max(tMinWY - ccy, ccy - tMaxWY));
                if (dx * dx + dy * dy <= rc * rc) best = g.Grid;
            }
            return best;
        }
    }
}
