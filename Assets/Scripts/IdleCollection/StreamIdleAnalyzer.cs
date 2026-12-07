using System;
using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Offline production for a site in a stream world (Chemistry), the counterpart of
    /// <see cref="IdleGraphAnalyzer"/>, which models belts as producer-to-consumer edges. A stream is one
    /// ordered channel instead: items flow from the Spring down to the mouth and every building on the banks
    /// takes what its recipe uses and adds its product further down. Same rules as live play:
    /// <list type="bullet">
    /// <item>Flow is shared upstream first (<see cref="StreamRules.Take"/>); a building runs at its share.</item>
    /// <item>A collector (Extractor) adds its item; a recipe building crafts at
    /// min(craft rate x share, what the items upstream of it sustain), takes those inputs out and adds its product.</item>
    /// <item>At the mouth a sink (Calorimeter) pays full value; an open mouth sells at the surplus fraction.</item>
    /// <item>A dry channel (no Spring) produces nothing.</item>
    /// </list>
    /// Buildings are matched to the first channel cell beside their footprint (ports are not saved offline,
    /// the same approximation IdleGraphAnalyzer uses). Pure: no ECS, no ScriptableObjects.
    /// </summary>
    public static class StreamIdleAnalyzer
    {
        static readonly Vector2Int[] Dirs = { Vector2Int.up, Vector2Int.right, Vector2Int.down, Vector2Int.left };

        public static IdleCollectionSnapshot BuildSnapshot(
            GridSaveData grid,
            Func<int, bool>       isCollector,
            Func<int, bool>       isEntropySink,
            Func<int, Vector2Int> getFootprint,
            Func<int, int, int>   getOutputItemId,
            Func<BuildingSaveData, float> getCollectorRate,
            Func<int, float>      getItemSellValue,
            Func<int, int, IdleRecipeInfo> getRecipeInfo,
            Func<int, float>      getSpringFlow,
            Func<int, float>      getFlowDraw,
            float effectiveItemsPerSecondMultiplier,
            string snapshotTimestamp,
            float surplusSaleFraction,
            Func<BuildingSaveData, float> getManagerOutputMultiplier = null,
            Func<int, bool> isStorage = null,
            Func<BuildingSaveData, float> getCraftSpeed = null,
            IDictionary<BuildingSaveData, float> craftRates = null)
        {
            var snapshot = new IdleCollectionSnapshot { snapshotTimestampUtc = snapshotTimestamp };
            if (grid == null) return snapshot;
            var buildings = grid.buildings ?? new List<BuildingSaveData>();
            var conveyors = grid.conveyors ?? new List<ConveyorSaveData>();
            float eff = effectiveItemsPerSecondMultiplier;

            // ---- Channel cells and their downstream links ----------------------------------------
            var next  = new Dictionary<Vector2Int, Vector2Int?>();
            var order = new List<Vector2Int>();
            foreach (var chain in conveyors)
            {
                if (chain?.cells == null || chain.cells.Length < 2) continue;
                int len = chain.cells.Length / 2;
                for (int i = 0; i < len; i++)
                {
                    var c = new Vector2Int(chain.cells[i * 2], chain.cells[i * 2 + 1]);
                    if (!next.ContainsKey(c)) { next[c] = null; order.Add(c); }
                    if (i + 1 < len) next[c] = new Vector2Int(chain.cells[i * 2 + 2], chain.cells[i * 2 + 3]);
                }
            }
            // A chain that joins another ends beside the merge cell: link it on in its travel direction.
            foreach (var chain in conveyors)
            {
                if (chain?.cells == null || chain.cells.Length < 4) continue;
                int len  = chain.cells.Length / 2;
                var last = new Vector2Int(chain.cells[len * 2 - 2], chain.cells[len * 2 - 1]);
                var prev = new Vector2Int(chain.cells[len * 2 - 4], chain.cells[len * 2 - 3]);
                var ahead = last + (last - prev);
                if (next[last] == null && next.ContainsKey(ahead) && ahead != prev) next[last] = ahead;
            }
            if (order.Count == 0) return snapshot;

            // ---- Buildings by cell -----------------------------------------------------------------
            var cellMap = new Dictionary<Vector2Int, BuildingSaveData>();
            foreach (var b in buildings)
            {
                if (b?.position == null || b.position.Length < 2) continue;
                var fp = getFootprint(b.buildingId);
                if (b.rotation % 2 == 1) fp = new Vector2Int(fp.y, fp.x);
                for (int dx = 0; dx < Mathf.Max(1, fp.x); dx++)
                    for (int dy = 0; dy < Mathf.Max(1, fp.y); dy++)
                        cellMap[new Vector2Int(b.position[0] + dx, b.position[1] + dy)] = b;
            }

            // Chem cycles: a Storage on a stream passes it straight on (its Overflow). The stream ending at it links
            // to the channel on its far side; the channel on another side is its loop (CycleLoops).
            var storageFeed = new Dictionary<Vector2Int, Vector2Int>();   // feed tail -> Storage cell
            if (isStorage != null)
                foreach (var c in order)
                {
                    if (next[c] != null) continue;
                    foreach (var d in Dirs)
                    {
                        if (!cellMap.TryGetValue(c + d, out var s) || !isStorage(s.buildingId)) continue;
                        storageFeed[c] = c + d;
                        if (next.ContainsKey(c + d + d)) next[c] = c + d + d;
                        break;
                    }
                }

            // Heads first: depth = hops to the mouth, larger first.
            var depth = new Dictionary<Vector2Int, int>();
            int Depth(Vector2Int c, int guard)
            {
                if (depth.TryGetValue(c, out int d)) return d;
                if (guard > order.Count) return 0;
                d = next[c] is Vector2Int n && next.ContainsKey(n) ? Depth(n, guard + 1) + 1 : 0;
                depth[c] = d;
                return d;
            }
            foreach (var c in order) Depth(c, 0);
            order.Sort((a, b) => depth[b].CompareTo(depth[a]));

            // ---- Walk the streams -----------------------------------------------------------------
            var carried = new Dictionary<Vector2Int, (float flow, bool source, Dictionary<int, float> items)>();
            var seen    = new HashSet<BuildingSaveData>();
            var storageWater = new Dictionary<Vector2Int, float>();   // feed tail -> water reaching its Storage
            float Mgr(BuildingSaveData b) => getManagerOutputMultiplier?.Invoke(b) ?? 1f;

            // Chem cycles: the buildings on a Storage's loop sit out the walk (its channel gets no water here: the
            // Storage passes it on), and a complete cycle loop is paid on its own after the walk (CycleLoops).
            var loops = isStorage != null ? FindLoops(storageFeed, next, cellMap, isStorage, isEntropySink, getSpringFlow)
                                          : new List<Loop>();
            foreach (var loop in loops) foreach (var b in loop.Banks) seen.Add(b);

            foreach (var cell in order)
            {
                carried.TryGetValue(cell, out var here);
                float flow   = here.flow;
                bool  source = here.source;
                var   items  = here.items ?? new Dictionary<int, float>();

                var bank = new List<BuildingSaveData>(4);
                foreach (var d in Dirs)
                {
                    if (!cellMap.TryGetValue(cell + d, out var b)) continue;
                    if (next.ContainsKey(cell + d)) continue;
                    if (bank.Contains(b)) continue;
                    float spring = getSpringFlow(b.buildingId);
                    if (spring > 0f) { if (seen.Add(b)) { flow += spring; source = true; } continue; }
                    bank.Add(b);
                }

                foreach (var b in bank)
                {
                    if (isEntropySink(b.buildingId) || !seen.Add(b)) continue;
                    if (b.inputOff) continue;   // switched off: makes nothing (#827) and takes no water (#828)
                    float share = source ? StreamRules.Take(ref flow, getFlowDraw(b.buildingId)) : 0f;
                    if (share <= 0f) continue;

                    if (isCollector(b.buildingId))
                    {
                        int item = getOutputItemId(b.buildingId, b.recipeId);
                        float rate = getCollectorRate(b) * eff * share * Mgr(b);
                        if (item >= 0 && rate > 0f) Add(items, item, rate);
                        continue;
                    }

                    var r = IdleRecipeInfo.For(b, getRecipeInfo, getCraftSpeed);
                    if (!r.Valid || r.OutputItemId < 0) continue;
                    float crafts = r.CraftTimeSeconds > 0f ? eff * share / r.CraftTimeSeconds : 0f;
                    int nIn = r.InputItemIds?.Length ?? 0;
                    for (int k = 0; k < nIn; k++)
                    {
                        int q = r.InputQuantities != null && k < r.InputQuantities.Length ? r.InputQuantities[k] : 1;
                        if (q <= 0) continue;
                        items.TryGetValue(r.InputItemIds[k], out float avail);
                        crafts = Mathf.Min(crafts, avail / q);
                    }
                    if (crafts <= 0f) continue;
                    if (craftRates != null && nIn > 0)   // for WorldPrimer (a world comes back running)
                    {
                        craftRates.TryGetValue(b, out float had);
                        craftRates[b] = had + crafts;
                    }
                    for (int k = 0; k < nIn; k++)
                    {
                        int q = r.InputQuantities != null && k < r.InputQuantities.Length ? r.InputQuantities[k] : 1;
                        if (q > 0) Add(items, r.InputItemIds[k], -crafts * q);
                    }
                    int outQty = r.OutputQuantity > 0 ? r.OutputQuantity : 1;
                    Add(items, r.OutputItemId, crafts * outQty * Mgr(b));
                    if (r.ByproductEntropy > 0f)
                        snapshot.chains.Add(new IdleChainEntry
                        {
                            itemId = r.OutputItemId, itemsPerSecond = crafts, endsAtEntropySink = true,
                            baseSellValue = r.ByproductEntropy, notDelivered = true,
                        });
                }

                if (storageFeed.ContainsKey(cell)) storageWater[cell] = source ? flow : 0f;

                if (next[cell] is Vector2Int nx && next.ContainsKey(nx))
                {
                    carried.TryGetValue(nx, out var down);
                    var merged = down.items ?? new Dictionary<int, float>();
                    foreach (var kv in items) Add(merged, kv.Key, kv.Value);
                    carried[nx] = (down.flow + flow, down.source || source, merged);
                    continue;
                }

                // ---- Mouth --------------------------------------------------------------------------
                bool sink = false;
                foreach (var d in Dirs)
                    if (cellMap.TryGetValue(cell + d, out var b) && isEntropySink(b.buildingId)) { sink = true; break; }
                if (!source) continue;
                foreach (var kv in items)
                {
                    if (kv.Value <= 1e-6f) continue;
                    float price = getItemSellValue(kv.Key);
                    snapshot.chains.Add(new IdleChainEntry
                    {
                        itemId            = kv.Key,
                        itemsPerSecond    = kv.Value,
                        endsAtEntropySink = true,
                        baseSellValue     = sink ? price : price * surplusSaleFraction,
                        notDelivered      = !sink,  // the Calorimeter counts for the world tasks; an open mouth is a surplus sale
                    });
                }
            }

            foreach (var loop in loops)
                CycleLoop(loop, storageWater.TryGetValue(loop.FeedTail, out var water) ? water : 0f,
                          isCollector, getRecipeInfo, getFlowDraw, eff, snapshot, getCraftSpeed, craftRates);

            GameLogger.Debug($"[StreamIdle] cells={order.Count} buildings={buildings.Count} chains={snapshot.chains.Count}");
            return snapshot;
        }

        /// <summary>A Storage's loop for the offline walk: the stream tail that feeds the Storage and the buildings on
        /// the loop's own channel (from beside the Storage until another stream joins it).</summary>
        sealed class Loop
        {
            public Vector2Int FeedTail;
            public readonly List<BuildingSaveData> Banks = new();
        }

        /// <summary>
        /// Offline cycle loops (chem cycles, docs/agents/tasks/feature-chem-cycles.md). A Storage's loop is the channel
        /// that starts beside it (not the one feeding it, not the one straight on) and comes back to the stream that
        /// feeds it. Its banks are the buildings beside its own cells, up to where it joins that stream.
        /// </summary>
        static List<Loop> FindLoops(Dictionary<Vector2Int, Vector2Int> storageFeed, Dictionary<Vector2Int, Vector2Int?> next,
            Dictionary<Vector2Int, BuildingSaveData> cellMap, Func<int, bool> isStorage, Func<int, bool> isEntropySink,
            Func<int, float> getSpringFlow)
        {
            var loops = new List<Loop>();
            var inbound = new Dictionary<Vector2Int, int>();
            foreach (var kv in next)
                if (kv.Value is Vector2Int n) inbound[n] = (inbound.TryGetValue(n, out var c) ? c : 0) + 1;

            foreach (var kv in storageFeed)
            {
                var tail = kv.Key;
                var storage = kv.Value;
                var straight = storage + (storage - tail);
                foreach (var d in Dirs)
                {
                    var head = storage + d;
                    if (head == tail || head == straight || !next.ContainsKey(head)) continue;
                    if (inbound.ContainsKey(head)) continue;   // a channel head starts the loop

                    // Its own cells, then on to check it reaches the stream that feeds this Storage.
                    var own = new List<Vector2Int>();
                    bool exclusive = true, closed = false;
                    var visited = new HashSet<Vector2Int>();
                    for (Vector2Int? cur = head; cur is Vector2Int c && next.ContainsKey(c) && visited.Add(c);)
                    {
                        if (c == tail) { closed = true; break; }
                        if (exclusive && c != head && inbound.TryGetValue(c, out int ins) && ins > 1) exclusive = false;
                        if (exclusive) own.Add(c);
                        cur = next[c];
                    }
                    if (!closed) continue;

                    var loop = new Loop { FeedTail = tail };
                    foreach (var c in own)
                        foreach (var dd in Dirs)
                        {
                            if (next.ContainsKey(c + dd) || !cellMap.TryGetValue(c + dd, out var b) || loop.Banks.Contains(b)) continue;
                            if (isStorage(b.buildingId) || isEntropySink(b.buildingId) || getSpringFlow(b.buildingId) > 0f) continue;
                            loop.Banks.Add(b);
                        }
                    loops.Add(loop);
                    break;
                }
            }
            return loops;
        }

        /// <summary>
        /// Pays a loop whose buildings complete a cycle (<see cref="Cycles.Complete"/>): it turns at its bottleneck rate,
        /// min over steps(crafts/s of the buildings on that step / crafts per loop), every building at the loop's flow
        /// share (the water reaching the Storage / what the loop draws, capped at 1), and pays rate x the loop entropy
        /// of one trip round.
        /// </summary>
        static void CycleLoop(Loop loop, float water, Func<int, bool> isCollector, Func<int, int, IdleRecipeInfo> getRecipeInfo,
            Func<int, float> getFlowDraw, float eff, IdleCollectionSnapshot snapshot,
            Func<BuildingSaveData, float> getCraftSpeed = null, IDictionary<BuildingSaveData, float> craftRates = null)
        {
            float draw = 0f;
            foreach (var b in loop.Banks) draw += getFlowDraw(b.buildingId);
            float share = draw > 0f ? Mathf.Min(1f, water / draw) : 0f;
            if (share <= 0f) return;

            var recipes = new HashSet<int>();
            foreach (var b in loop.Banks) if (!isCollector(b.buildingId)) recipes.Add(b.recipeId);
            int cycle = Cycles.Complete(recipes, out _);
            if (cycle < 0) return;
            var def = Cycles.At(cycle);

            float loopsPerSecond = float.MaxValue, payPerLoop = 0f;
            foreach (var step in def.steps)
            {
                float crafts = 0f, loopEntropy = 0f;
                foreach (var b in loop.Banks)
                {
                    if (b.recipeId != step.recipeId || isCollector(b.buildingId) || b.inputOff) continue;
                    var r = IdleRecipeInfo.For(b, getRecipeInfo, getCraftSpeed);
                    if (!r.Valid || r.CraftTimeSeconds <= 0f) continue;
                    crafts += eff * share / r.CraftTimeSeconds;
                    loopEntropy = r.LoopEntropy;
                }
                loopsPerSecond = Mathf.Min(loopsPerSecond, crafts / Mathf.Max(1, step.craftsPerLoop));
                payPerLoop    += loopEntropy * Mathf.Max(1, step.craftsPerLoop);
            }
            if (loopsPerSecond <= 0f || loopsPerSecond == float.MaxValue || payPerLoop <= 0f) return;

            // Each bank's share of the loop's crafts, for WorldPrimer (a world comes back running): the slowest step sets
            // the pace, and a step's crafts are shared over its banks by their own speed.
            if (craftRates != null)
                foreach (var step in def.steps)
                {
                    float total = 0f;
                    var own = new List<(BuildingSaveData b, float c)>();
                    foreach (var b in loop.Banks)
                    {
                        if (b.recipeId != step.recipeId || isCollector(b.buildingId) || b.inputOff) continue;
                        var r = IdleRecipeInfo.For(b, getRecipeInfo, getCraftSpeed);
                        if (!r.Valid || r.CraftTimeSeconds <= 0f || (r.InputItemIds?.Length ?? 0) == 0) continue;
                        float c = eff * share / r.CraftTimeSeconds;
                        own.Add((b, c));
                        total += c;
                    }
                    float stepCrafts = loopsPerSecond * Mathf.Max(1, step.craftsPerLoop);
                    foreach (var (b, c) in own)
                    {
                        craftRates.TryGetValue(b, out float had);
                        craftRates[b] = had + (total > 0f ? stepCrafts * c / total : 0f);
                    }
                }

            snapshot.chains.Add(new IdleChainEntry
            {
                itemId = def.loopTarget != null && def.loopTarget.Length > 0 ? def.loopTarget[0].itemId : -1,
                itemsPerSecond = loopsPerSecond, endsAtEntropySink = true,
                baseSellValue = payPerLoop, notDelivered = true,
            });
        }

        static void Add(Dictionary<int, float> items, int id, float rate)
        {
            items.TryGetValue(id, out float have);
            have += rate;
            if (have <= 1e-6f) items.Remove(id); else items[id] = have;
        }
    }
}
