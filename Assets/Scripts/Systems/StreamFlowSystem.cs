using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Chemistry's replacement for the power grid. Each frame it walks every stream from its Spring
    /// downstream and shares the Spring's flow among the buildings on its banks, upstream first
    /// (<see cref="StreamRules.Take"/>): the first buildings get their full draw, the one where the water
    /// runs out gets a part, the rest stall. Merging streams add their remaining flow.
    /// <para>
    /// A building is on a stream when one of its ports faces a <see cref="StreamSegment"/> (an input facing
    /// it, or an output facing it, the same tests ConveyorSystem uses). It takes its draw at the first
    /// segment it touches. Writes <see cref="StreamStatus"/> on every <see cref="StreamConsumer"/>,
    /// <see cref="StreamSegment.Flow"/>/<see cref="StreamSegment.HasSource"/> on every segment and the
    /// <see cref="StreamGridState"/> totals. Does nothing outside stream worlds (no StreamSegment exists).
    /// </para>
    /// <para>
    /// A Storage on a stream passes the water reaching its input on (chem cycles): to the loop channel in front of
    /// Loop out first, as much as the buildings on the loop's own channel draw, and the rest to the channel in front
    /// of Overflow. The loop joins the stream again above the Storage; that join is a cycle, so segments are taken
    /// in dependency order (<see cref="FlowOrder"/>) and the loop's leftover water is not carried into the join
    /// (the join is worked out before the loop reaches it).
    /// </para>
    /// </summary>
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateBefore(typeof(ProductionSystem))]
    [UpdateBefore(typeof(CollectorSystem))]
    [UpdateBefore(typeof(ConveyorSystem))]
    public partial class StreamFlowSystem : SystemBase
    {
        EntityQuery _segmentQuery;
        EntityQuery _consumerQuery;
        EntityQuery _buildingQuery;

        protected override void OnCreate()
        {
            _segmentQuery  = GetEntityQuery(typeof(ConveyorSegmentData), typeof(StreamSegment));
            _consumerQuery = GetEntityQuery(typeof(StreamConsumer), typeof(StreamStatus));
            _buildingQuery = GetEntityQuery(typeof(BuildingData), typeof(GridPosition));
            _work          = WorkDemand.Create(ref CheckedStateRef);
            var e = EntityManager.CreateEntity(typeof(StreamGridState));
            EntityManager.SetName(e, "StreamGridState");
        }

        protected override void OnUpdate()
        {
            var consumers = _consumerQuery.ToEntityArray(Allocator.Temp);
            var segs      = _segmentQuery.ToEntityArray(Allocator.Temp);
            if (segs.Length == 0 && consumers.Length == 0)
            {
                consumers.Dispose(); segs.Dispose();
                // Nothing on the streams any more (all demolished, or a world without streams): zero the
                // HUD totals so the flow strip doesn't keep showing the last stream's numbers.
                if (SystemAPI.TryGetSingletonEntity<StreamGridState>(out var empty))
                    EntityManager.SetComponentData(empty, default(StreamGridState));
                return;
            }

            var buildingMap = BuildCellMap();
            // Only a working building draws (#828): off, idle and blocked banks leave their water to the rest.
            _work.Update(ref CheckedStateRef);
            // Spring Pressure (prestige shop, Chemistry track): every Spring pours this much more.
            float springMult = SystemAPI.TryGetSingleton<ActiveWorldRules>(out var wr) && wr.FlowMult > 0f ? wr.FlowMult : 1f;

            // Every consumer starts "not beside a stream"; segments below overwrite that.
            var status = new Dictionary<Entity, StreamStatus>(consumers.Length);
            foreach (var c in consumers) status[c] = new StreamStatus { OnStream = 0, Ratio = 0f };
            // Buildings that took their draw from a stream a Spring feeds (vs. one only beside dry channels).
            var fed = new HashSet<Entity>();

            // Storages pass the water reaching them on to the channels in front of their outputs.
            var relays = FindRelays(segs, buildingMap);
            var inflow  = new Dictionary<Entity, (float flow, bool source)>(segs.Length);
            float supply = 0f;

            // Separate streams: tiles linked downstream are one stream (merging branches included, and the channels
            // a Storage passes its water to). Each keeps its own totals, so a Spring only counts toward its stream.
            var networks = new StreamNetworks<Entity>();
            foreach (var e in segs) networks.Add(e);
            foreach (var e in segs)
            {
                var s = EntityManager.GetComponentData<ConveyorSegmentData>(e);
                if (s.NextSegment != Entity.Null && !s.OutputBlocked && EntityManager.HasComponent<StreamSegment>(s.NextSegment))
                    networks.Link(e, s.NextSegment);
            }
            foreach (var kv in relays)
            {
                if (kv.Value.loop != Entity.Null) networks.Link(kv.Key, kv.Value.loop);
                if (kv.Value.overflow != Entity.Null) networks.Link(kv.Key, kv.Value.overflow);
            }
            var totals   = new Dictionary<Entity, StreamTotals>();
            var streamOf = new Dictionary<Entity, Entity>(consumers.Length);   // consumer -> its stream
            var done     = new HashSet<Entity>();

            foreach (var e in FlowOrder(segs, relays))
            {
                done.Add(e);
                var seg = EntityManager.GetComponentData<ConveyorSegmentData>(e);
                var net = networks.Find(e);
                inflow.TryGetValue(e, out var inc);
                float left   = inc.flow;
                bool  source = inc.source;

                // Springs whose output faces this segment pour in.
                for (int dir = 0; dir < 4; dir++)
                {
                    var cell = Adjacent(seg.Cell, dir);
                    if (!buildingMap.TryGetValue(cell, out var b)) continue;
                    if (!EntityManager.HasComponent<StreamSource>(b)) continue;
                    if (!HasPort(b, cell, Opposite(dir), PortType.Output)) continue;
                    float f = EntityManager.GetComponentData<StreamSource>(b).Flow * springMult;
                    left   += f;
                    supply += f;
                    source  = true;
                    totals.TryGetValue(net, out var t);
                    t.Supply += f;
                    t.Springs++;
                    totals[net] = t;
                }

                // Buildings on this segment's banks take their draw, upstream first, in a fixed side order.
                for (int dir = 0; dir < 4; dir++)
                {
                    var cell = Adjacent(seg.Cell, dir);
                    if (!buildingMap.TryGetValue(cell, out var b)) continue;
                    if (!status.TryGetValue(b, out var st)) continue;
                    // Already on a stream: keep it, unless that one was dry and this one has a Spring.
                    bool wasDry = st.OnStream != 0 && !fed.Contains(b);
                    if (st.OnStream != 0 && !(wasDry && source)) continue;
                    if (!HasPort(b, cell, dir, PortType.Input) && !HasPort(b, cell, Opposite(dir), PortType.Output)) continue;

                    float d = DrawOf(b);
                    // A building not working takes no water; its ratio says whether water is there for it to start.
                    float ratio = !source ? 0f : d > 0f ? StreamRules.Take(ref left, d) : left > 0f ? 1f : 0f;
                    if (source) fed.Add(b);
                    status[b]   = new StreamStatus { OnStream = 1, Ratio = ratio };
                    streamOf[b] = net;   // a building beside a dry channel and a fed one counts on the fed one
                }

                EntityManager.SetComponentData(e, new StreamSegment { Flow = left, HasSource = (byte)(source ? 1 : 0) });

                if (seg.NextSegment != Entity.Null && !seg.OutputBlocked)
                {
                    // A join already worked out (a loop coming back round) gets nothing more.
                    if (!done.Contains(seg.NextSegment))
                    {
                        inflow.TryGetValue(seg.NextSegment, out var next);
                        inflow[seg.NextSegment] = (next.flow + left, next.source || source);
                    }
                }
                else if (relays.TryGetValue(e, out var relay))
                {
                    // A Storage's input: the loop takes what its buildings draw, Overflow the rest.
                    float toLoop = relay.loop != Entity.Null ? math.min(left, relay.loopDraw) : 0f;
                    if (relay.loop != Entity.Null && !done.Contains(relay.loop))
                    {
                        inflow.TryGetValue(relay.loop, out var l);
                        inflow[relay.loop] = (l.flow + toLoop, l.source || source);
                    }
                    if (relay.overflow != Entity.Null && !done.Contains(relay.overflow))
                    {
                        inflow.TryGetValue(relay.overflow, out var o);
                        inflow[relay.overflow] = (o.flow + left - toLoop, o.source || source);
                    }
                }
            }

            // Each building's draw counts once, on the stream it takes its water from.
            float draw = 0f;
            foreach (var kv in streamOf)
            {
                float d = DrawOf(kv.Key);
                draw += d;
                totals.TryGetValue(kv.Value, out var t);
                t.Draw += d;
                totals[kv.Value] = t;
            }

            int stalled = 0;
            foreach (var kv in status)
            {
                var st = kv.Value;
                if (streamOf.TryGetValue(kv.Key, out var net) && totals.TryGetValue(net, out var t))
                {
                    st.StreamSupply  = t.Supply;
                    st.StreamDraw    = t.Draw;
                    st.StreamSprings = t.Springs;
                }
                EntityManager.SetComponentData(kv.Key, st);
                if (st.Ratio < 1f) stalled++;
            }
            int overdrawn = 0;
            foreach (var t in totals.Values) if (t.Overdrawn) overdrawn++;
            if (SystemAPI.TryGetSingletonEntity<StreamGridState>(out var gridEnt))
                EntityManager.SetComponentData(gridEnt, new StreamGridState
                {
                    Supply = supply, Draw = draw, StalledCount = stalled,
                    StreamCount = segs.Length > 0 ? networks.Count : 0, OverdrawnCount = overdrawn,
                });

            buildingMap.Dispose();
            consumers.Dispose();
            segs.Dispose();
        }

        WorkDemand _work;

        /// <summary>What a bank building draws now: its draw while it is working, 0 when off, idle or blocked (#828).</summary>
        float DrawOf(Entity b) => _work.Wants(b) ? EntityManager.GetComponentData<StreamConsumer>(b).Draw : 0f;

        NativeHashMap<int2, Entity> BuildCellMap()
        {
            var bldgs = _buildingQuery.ToEntityArray(Allocator.Temp);
            var map   = new NativeHashMap<int2, Entity>(bldgs.Length * 4 + 1, Allocator.Temp);
            foreach (var b in bldgs)
            {
                var pos = EntityManager.GetComponentData<GridPosition>(b).Cell;
                int w = 1, h = 1;
                if (EntityManager.HasComponent<BuildingFootprint>(b))
                {
                    var fp = EntityManager.GetComponentData<BuildingFootprint>(b);
                    w = fp.Width; h = fp.Height;
                }
                for (int dx = 0; dx < w; dx++)
                    for (int dy = 0; dy < h; dy++)
                        map.TryAdd(new int2(pos.x + dx, pos.y + dy), b);
            }
            bldgs.Dispose();
            return map;
        }

        /// <summary>A Storage's channel heads (Entity.Null when none) and what its loop's own buildings draw.</summary>
        internal struct Relay
        {
            public Entity loop, overflow;
            public float  loopDraw;
        }

        /// <summary>Every Storage fed by a stream tail: that tail -> its relay.</summary>
        Dictionary<Entity, Relay> FindRelays(NativeArray<Entity> segs, NativeHashMap<int2, Entity> buildingMap)
        {
            var relays  = new Dictionary<Entity, Relay>();
            var segMap  = new Dictionary<int2, Entity>(segs.Length);
            var inbound = new Dictionary<Entity, int>();
            foreach (var e in segs)
            {
                var d = EntityManager.GetComponentData<ConveyorSegmentData>(e);
                segMap[d.Cell] = e;
                if (d.NextSegment != Entity.Null && !d.OutputBlocked)
                    inbound[d.NextSegment] = (inbound.TryGetValue(d.NextSegment, out var n) ? n : 0) + 1;
            }
            var storages = new HashSet<Entity>();
            foreach (var kv in buildingMap)
                if (EntityManager.HasComponent<StorageTag>(kv.Value)) storages.Add(kv.Value);
            foreach (var b in storages)
            {
                if (!StorageSystem.TryInputPort(EntityManager, b, out var inPort)) continue;
                var feedCell = Adjacent(new int2(inPort.CellX, inPort.CellY), Opposite(inPort.Facing));
                if (!segMap.TryGetValue(feedCell, out var tail)) continue;
                var td = EntityManager.GetComponentData<ConveyorSegmentData>(tail);
                if (td.NextSegment != Entity.Null && !td.OutputBlocked) continue;

                var relay = new Relay();
                if (StorageSystem.TryLoopPort(EntityManager, b, out var lp))
                    segMap.TryGetValue(Adjacent(new int2(lp.CellX, lp.CellY), lp.Facing), out relay.loop);
                if (StorageSystem.TryOverflowPort(EntityManager, b, out var op))
                    segMap.TryGetValue(Adjacent(new int2(op.CellX, op.CellY), op.Facing), out relay.overflow);
                relay.loopDraw = LoopDraw(relay.loop, inbound, buildingMap);
                relays[tail] = relay;
            }
            return relays;
        }

        /// <summary>The draw of the buildings on a loop's own channel: from its head until another stream joins it.</summary>
        float LoopDraw(Entity head, Dictionary<Entity, int> inbound, NativeHashMap<int2, Entity> buildingMap)
        {
            float draw = 0f;
            var counted = new HashSet<Entity>();
            var visited = new HashSet<Entity>();
            for (Entity cur = head; cur != Entity.Null && visited.Add(cur);)
            {
                if (cur != head && inbound.TryGetValue(cur, out int n) && n > 1) break;
                var seg = EntityManager.GetComponentData<ConveyorSegmentData>(cur);
                for (int dir = 0; dir < 4; dir++)
                {
                    var cell = Adjacent(seg.Cell, dir);
                    if (!buildingMap.TryGetValue(cell, out var b) || counted.Contains(b)) continue;
                    if (!EntityManager.HasComponent<StreamConsumer>(b)) continue;
                    if (!HasPort(b, cell, dir, PortType.Input) && !HasPort(b, cell, Opposite(dir), PortType.Output)) continue;
                    counted.Add(b);
                    draw += DrawOf(b);
                }
                cur = seg.OutputBlocked ? Entity.Null : seg.NextSegment;
            }
            return draw;
        }

        /// <summary>
        /// Segments in dependency order: each after every segment that flows into it (heads first), a Storage's
        /// output heads after its input tail. A Storage's loop makes a cycle (it joins the stream above the Storage):
        /// when every segment left still waits on another, the next taken is one that already has water from a
        /// segment done (the join), and what the cycle would still bring it is dropped.
        /// </summary>
        List<Entity> FlowOrder(NativeArray<Entity> segs, Dictionary<Entity, Relay> relays)
        {
            var succ  = new Dictionary<Entity, List<Entity>>(segs.Length);
            var preds = new Dictionary<Entity, List<Entity>>(segs.Length);
            foreach (var e in segs) { succ[e] = new List<Entity>(2); preds[e] = new List<Entity>(2); }
            void Edge(Entity a, Entity b)
            {
                if (b == Entity.Null || !succ.ContainsKey(b)) return;
                succ[a].Add(b);
                preds[b].Add(a);
            }
            foreach (var e in segs)
            {
                var s = EntityManager.GetComponentData<ConveyorSegmentData>(e);
                if (s.NextSegment != Entity.Null && !s.OutputBlocked) Edge(e, s.NextSegment);
                if (relays.TryGetValue(e, out var r)) { Edge(e, r.loop); Edge(e, r.overflow); }
            }

            var order   = new List<Entity>(segs.Length);
            var done    = new HashSet<Entity>();
            var pending = new Dictionary<Entity, int>(segs.Length);
            var ready   = new Queue<Entity>();
            foreach (var e in segs)
            {
                pending[e] = preds[e].Count;
                if (pending[e] == 0) ready.Enqueue(e);
            }
            while (order.Count < segs.Length)
            {
                if (ready.Count == 0)
                {
                    Entity pick = Entity.Null;
                    foreach (var e in segs)
                    {
                        if (done.Contains(e)) continue;
                        if (pick == Entity.Null) pick = e;
                        bool fed = false;
                        foreach (var p in preds[e]) if (done.Contains(p)) { fed = true; break; }
                        if (fed) { pick = e; break; }
                    }
                    ready.Enqueue(pick);
                }
                var cur = ready.Dequeue();
                if (!done.Add(cur)) continue;
                order.Add(cur);
                foreach (var n in succ[cur])
                    if (!done.Contains(n) && --pending[n] == 0) ready.Enqueue(n);
            }
            return order;
        }

        bool HasPort(Entity building, int2 portCell, int facing, PortType type)
        {
            if (!EntityManager.HasBuffer<PlacedPortData>(building)) return false;
            var ports = EntityManager.GetBuffer<PlacedPortData>(building, isReadOnly: true);
            for (int i = 0; i < ports.Length; i++)
            {
                var p = ports[i];
                if (p.PortType == (int)type && p.CellX == portCell.x && p.CellY == portCell.y && p.Facing == facing)
                    return true;
            }
            return false;
        }

        internal static int2 Adjacent(int2 cell, int dir) => dir switch
        {
            0 => new int2(cell.x, cell.y + 1),
            1 => new int2(cell.x + 1, cell.y),
            2 => new int2(cell.x, cell.y - 1),
            3 => new int2(cell.x - 1, cell.y),
            _ => cell,
        };

        internal static int Opposite(int dir) => (dir + 2) % 4;
    }
}
