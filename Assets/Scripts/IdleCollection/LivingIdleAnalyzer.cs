using System;
using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Offline production in a living world (Biology), the counterpart of <see cref="FeedingSystem"/>: buildings feed
    /// the ones that can reach them, sharing evenly, and what nobody needs is sold to Maxwell's Demon (or kept).
    /// <para>
    /// Rates depend on each other (a building short of one ingredient leaves more of the others for its neighbours), so
    /// the shares are worked out over and over until they settle. Pure: no ECS, no ScriptableObjects.
    /// </para>
    /// </summary>
    public static class LivingIdleAnalyzer
    {
        const int Rounds    = 40;
        const int AtpPasses = 12;

        sealed class Node
        {
            public BuildingSaveData Data;
            public RectInt Cells;
            public float   Reach;
            public int     OutItem = -1;
            public float   PerCraft;                 // items out per craft (output bonuses included)
            public float   MaxCrafts;                // crafts per second when fully fed
            public float   Limit;                    // MaxCrafts, or less when ATP is short
            public float   Atp;                      // ATP per craft
            public float   Crafts;
            public float   Byproduct;
            public int[]   InItems = Array.Empty<int>();
            public int[]   InQty   = Array.Empty<int>();
            public float[] Got     = Array.Empty<float>();   // items per second received, per input
            public readonly List<(Node eater, int input)> Feeds = new();
            public float   Spare;
        }

        public static IdleCollectionSnapshot BuildSnapshot(
            GridSaveData grid,
            Func<int, bool>       isCollector,
            Func<int, bool>       isEntropySink,
            Func<int, Vector2Int> getFootprint,
            Func<BuildingSaveData, float> getReach,
            Func<int, int, int>   getOutputItemId,
            Func<BuildingSaveData, float> getCollectorRate,
            Func<int, float>      getItemSellValue,
            Func<int, int, IdleRecipeInfo> getRecipeInfo,
            float speedMultiplier,
            string snapshotTimestamp,
            Func<BuildingSaveData, float> getOutputMultiplier = null,
            Func<BuildingSaveData, float> getAtp = null,
            Func<int, bool> isLifeForm = null,
            Func<BuildingSaveData, float> getCraftSpeed = null,
            IDictionary<BuildingSaveData, float> craftRates = null)
        {
            var snapshot = new IdleCollectionSnapshot { snapshotTimestampUtc = snapshotTimestamp };
            if (grid?.buildings == null) return snapshot;

            // getAtp: ATP let out a second (above zero), or ATP one craft takes (below).
            float atpPerSecond = 0f;
            var nodes = new List<Node>();
            foreach (var b in grid.buildings)
            {
                if (b?.position == null || b.position.Length < 2 || isEntropySink(b.buildingId)) continue;
                if (b.inputOff) continue;   // switched off: makes and eats nothing (#827)
                float atp = getAtp?.Invoke(b) ?? 0f;
                if (atp > 0f) { atpPerSecond += atp * speedMultiplier; continue; }   // makes no items
                var fp = Vector2Int.Max(Vector2Int.one, getFootprint(b.buildingId));
                if (b.rotation % 2 == 1) fp = new Vector2Int(fp.y, fp.x);
                var n = new Node
                {
                    Data = b, Cells = new RectInt(b.position[0], b.position[1], fp.x, fp.y),
                    Reach = getReach(b),
                };
                float bonus = getOutputMultiplier?.Invoke(b) ?? 1f;
                if (isCollector(b.buildingId))
                {
                    n.OutItem   = getOutputItemId(b.buildingId, b.recipeId);
                    n.PerCraft  = bonus;
                    n.MaxCrafts = getCollectorRate(b) * speedMultiplier;
                }
                else
                {
                    var r = IdleRecipeInfo.For(b, getRecipeInfo, getCraftSpeed);
                    if (!r.Valid || r.CraftTimeSeconds <= 0f) continue;
                    n.OutItem   = r.OutputItemId;
                    n.PerCraft  = Mathf.Max(1, r.OutputQuantity) * bonus;
                    n.MaxCrafts = speedMultiplier / r.CraftTimeSeconds;
                    n.Atp       = -atp;
                    n.Byproduct = r.ByproductEntropy;
                    n.InItems   = r.InputItemIds ?? n.InItems;
                    n.InQty     = r.InputQuantities ?? n.InQty;
                    n.Got       = new float[n.InItems.Length];
                }
                if (n.OutItem < 0 || n.MaxCrafts <= 0f) continue;
                nodes.Add(n);
            }

            foreach (var food in nodes)
                foreach (var eater in nodes)
                    if (eater != food && !eater.Data.inputOff && PowerCoverageMath.FootprintWithinRadius(
                            eater.Cells.xMin, eater.Cells.yMin, eater.Cells.xMax - 1, eater.Cells.yMax - 1,
                            food.Cells.xMin, food.Cells.yMin, food.Cells.xMax - 1, food.Cells.yMax - 1, eater.Reach))
                        for (int i = 0; i < eater.InItems.Length; i++)
                            if (eater.InItems[i] == food.OutItem && Qty(eater, i) > 0) food.Feeds.Add((eater, i));

            // The queue serves one whole craft at a time, so when ATP is short every busy building crafts equally often:
            // lower that shared limit until the ATP used matches the ATP made.
            float limit = 0f;
            foreach (var n in nodes) if (n.Atp > 0) limit = Mathf.Max(limit, n.MaxCrafts);
            for (int pass = 0; pass < AtpPasses; pass++)
            {
                foreach (var n in nodes) n.Crafts = n.Limit = n.Atp > 0 ? Mathf.Min(n.MaxCrafts, limit) : n.MaxCrafts;
                Settle(nodes);
                float used = 0f;
                foreach (var n in nodes) used += n.Crafts * n.Atp;
                if (used <= atpPerSecond * 1.001f) break;
                limit *= atpPerSecond / used;
            }

            foreach (var n in nodes)
            {
                if (n.Crafts > 0f && isLifeForm != null && isLifeForm(n.OutItem))
                {
                    // One entry per form, so a slow one spread over several buildings doesn't round down to nothing.
                    var form = snapshot.lifeForms.Find(f => f.itemId == n.OutItem);
                    if (form == null) snapshot.lifeForms.Add(form = new IdleChainEntry { itemId = n.OutItem });
                    form.itemsPerSecond += n.Crafts * n.PerCraft;
                }
                if (n.Spare > 1e-6f)
                    snapshot.chains.Add(new IdleChainEntry
                    {
                        itemId = n.OutItem, itemsPerSecond = n.Spare, endsAtEntropySink = !n.Data.keepOutput,
                        baseSellValue = getItemSellValue(n.OutItem),
                    });
                if (n.Byproduct > 0f && n.Crafts > 0f)
                    snapshot.chains.Add(new IdleChainEntry
                    {
                        itemId = n.OutItem, itemsPerSecond = n.Crafts, endsAtEntropySink = true,
                        baseSellValue = n.Byproduct, notDelivered = true,
                    });
            }
            // Each fed crafting building's steady-state crafts a second, for WorldPrimer (a world comes back running).
            if (craftRates != null)
                foreach (var n in nodes)
                    if (n.Crafts > 0f && n.InItems.Length > 0) craftRates[n.Data] = n.Crafts;
            GameLogger.Debug($"[LivingIdle] buildings={nodes.Count} chains={snapshot.chains.Count}");
            return snapshot;
        }

        /// <summary>Shares the food out over and over until every building's rate settles.</summary>
        static void Settle(List<Node> nodes)
        {
            for (int round = 0; round < Rounds; round++)
            {
                // What each building would eat of an ingredient, given what it gets of the others.
                var wants = new Dictionary<(Node, int), float>();
                foreach (var n in nodes)
                    for (int i = 0; i < n.InItems.Length; i++)
                        wants[(n, i)] = (round == 0 ? n.Limit : CraftsAllowed(n, except: i)) * Qty(n, i);
                foreach (var n in nodes) Array.Clear(n.Got, 0, n.Got.Length);

                foreach (var food in nodes)
                {
                    float left = food.Crafts * food.PerCraft;
                    var hungry = food.Feeds.FindAll(f => wants[f] > 1e-7f);
                    while (hungry.Count > 0 && left > 1e-7f)
                    {
                        float share = left / hungry.Count;
                        foreach (var f in hungry)
                        {
                            float give = Mathf.Min(share, wants[f]);
                            f.eater.Got[f.input] += give;
                            wants[f] -= give;
                            left     -= give;
                        }
                        if (hungry.RemoveAll(f => wants[f] <= 1e-7f) == 0) break;   // everyone took a full share
                    }
                    food.Spare = Mathf.Max(0f, left);
                }
                foreach (var n in nodes) n.Crafts = CraftsAllowed(n, except: -1);
            }

            // The rounds above share food out by the crafts of the round before and may not settle, which left the
            // books unbalanced (2026-12-07 parity check: a Biology layout ate and sold more than it made, so the
            // snapshot overpaid by ~25%). Now every building wants exactly what it crafts and crafts can only drop,
            // which ends at a rate the food really supports; the last share-out sets the spare from those crafts.
            for (int round = 0; round < Rounds * 5; round++)
            {
                ShareOut(nodes, n => n.Crafts);
                bool changed = false;
                foreach (var n in nodes)
                {
                    float c = Mathf.Min(n.Crafts, CraftsAllowed(n, except: -1));
                    if (c < n.Crafts - 1e-7f) changed = true;
                    n.Crafts = c;
                }
                if (!changed) break;
            }
            ShareOut(nodes, n => n.Crafts);
        }

        /// <summary>One share-out: each food's output goes to its hungry eaters in even turns; the rest is spare.</summary>
        static void ShareOut(List<Node> nodes, Func<Node, float> crafting)
        {
            var wants = new Dictionary<(Node, int), float>();
            foreach (var n in nodes)
            {
                for (int i = 0; i < n.InItems.Length; i++) wants[(n, i)] = crafting(n) * Qty(n, i);
                Array.Clear(n.Got, 0, n.Got.Length);
            }
            foreach (var food in nodes)
            {
                float left = food.Crafts * food.PerCraft;
                var hungry = food.Feeds.FindAll(f => wants[f] > 1e-7f);
                while (hungry.Count > 0 && left > 1e-7f)
                {
                    float share = left / hungry.Count;
                    foreach (var f in hungry)
                    {
                        float give = Mathf.Min(share, wants[f]);
                        f.eater.Got[f.input] += give;
                        wants[f] -= give;
                        left     -= give;
                    }
                    if (hungry.RemoveAll(f => wants[f] <= 1e-7f) == 0) break;
                }
                food.Spare = Mathf.Max(0f, left);
            }
        }

        static int Qty(Node n, int i) => i < n.InQty.Length ? n.InQty[i] : 1;

        /// <summary>Crafts per second the food received allows, ignoring ingredient <paramref name="except"/>.</summary>
        static float CraftsAllowed(Node n, int except)
        {
            float crafts = n.Limit;
            for (int i = 0; i < n.InItems.Length; i++)
                if (i != except && Qty(n, i) > 0) crafts = Mathf.Min(crafts, n.Got[i] / Qty(n, i));
            return crafts;
        }
    }
}
