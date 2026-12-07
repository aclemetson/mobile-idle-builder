using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// A world comes back running (2026-12-07, owner): after a world switch or a return from idle, every crafting
    /// building the idle snapshot says is fed starts with the inputs a running factory would have in its pipes
    /// (<see cref="CraftsToPrime"/>) and a craft already part-way done, staggered by its cell so they don't all finish together. Without it a long chain (Biology, with crafts
    /// of a minute or more) restarted from its first building and took half an hour to earn again.
    ///
    /// Buildings the snapshot says are starved stay empty, so a broken chain still looks broken. The primed inputs
    /// are work in progress, not income: the time away is paid by <see cref="OfflineCollectionService"/> and
    /// <see cref="OtherWorldsIncome"/>; the primed items are what steady state holds in flight, which the payout never paid for, and are capped by
    /// each building's input capacity, as
    /// <see cref="BeltPrimer"/> is bounded by belt length. Belts are primed by <see cref="BeltPrimer"/>.
    /// </summary>
    public static class WorldPrimer
    {
        /// <summary>The analyzers' per-building rates, keyed by anchor cell (what <see cref="GridPosition"/> holds).</summary>
        public static Dictionary<Vector2Int, float> ByCell(IReadOnlyDictionary<BuildingSaveData, float> rates)
        {
            var byCell = new Dictionary<Vector2Int, float>();
            if (rates == null) return byCell;
            foreach (var kv in rates)
                if (kv.Key?.position != null && kv.Key.position.Length >= 2 && kv.Value > 0f)
                    byCell[new Vector2Int(kv.Key.position[0], kv.Key.position[1])] = kv.Value;
            return byCell;
        }

        /// <summary>
        /// How far through its craft a primed building at (<paramref name="x"/>, <paramref name="y"/>) is, 0..0.9:
        /// a golden-ratio spread over the cells, so neighbours differ and the same layout always looks the same.
        /// Never 0.9 or more, so no craft completes on the first frame.
        /// </summary>
        public static float Phase(int x, int y)
        {
            float v = x * 0.618034f + y * 0.414214f;
            return (v - Mathf.Floor(v)) * 0.9f;
        }

        /// <summary>One fed crafting building, for <see cref="CraftsToPrime"/>.</summary>
        public struct Node
        {
            public float Rate;          // steady-state crafts a second (the idle snapshot)
            public float Seconds;       // one craft at its own speed
            public int[] InItems, InQty;
            public int   OutItem;
            public int   InputCapacity; // per item type; 0 = no limit
        }

        /// <summary>
        /// How many crafts' worth of inputs each fed building starts with: enough to keep it crafting until the steady
        /// flow from upstream reaches it again. That lead time is the longest chain of upstream crafts feeding it
        /// (a building fed by one making a 10-minute item waits 10 minutes, plus whatever that one waits for), and the
        /// building crafts at its steady rate meanwhile: what a running factory has in its pipes. At least one craft,
        /// at most what its input capacity holds. Field harvesters and closed loops add no lead time.
        /// </summary>
        public static int[] CraftsToPrime(IReadOnlyList<Node> nodes)
        {
            int n = nodes?.Count ?? 0;
            var crafts = new int[n];
            if (n == 0) return crafts;

            var makers = new Dictionary<int, List<int>>();
            for (int i = 0; i < n; i++)
            {
                if (!makers.TryGetValue(nodes[i].OutItem, out var list)) makers[nodes[i].OutItem] = list = new List<int>();
                list.Add(i);
            }

            var lead  = new float[n];
            var state = new byte[n];   // 0 new, 1 visiting (a loop), 2 done
            float Lead(int i)
            {
                if (state[i] == 2) return lead[i];
                if (state[i] == 1) return 0f;
                state[i] = 1;
                float worst = 0f;
                var ins = nodes[i].InItems ?? System.Array.Empty<int>();
                foreach (int item in ins)
                    if (makers.TryGetValue(item, out var from))
                        foreach (int p in from)
                            if (p != i) worst = Mathf.Max(worst, Lead(p) + Mathf.Max(0f, nodes[p].Seconds));
                state[i] = 2;
                return lead[i] = worst;
            }

            for (int i = 0; i < n; i++)
            {
                var node = nodes[i];
                int k = Mathf.Max(1, Mathf.CeilToInt(node.Rate * Lead(i) - 1e-4f));
                if (node.InputCapacity > 0 && node.InQty != null)
                    foreach (int q in node.InQty)
                        if (q > 0) k = Mathf.Min(k, Mathf.Max(1, node.InputCapacity / q));
                crafts[i] = k;
            }
            return crafts;
        }

        /// <summary>
        /// Fills each fed crafting building's inputs for <see cref="CraftsToPrime"/> crafts and starts it mid-craft.
        /// Returns how many were primed. Never throws; a building already holding enough keeps what it has.
        /// </summary>
        public static int PrimeBuildings(EntityManager em, IReadOnlyDictionary<Vector2Int, float> fedByCell)
        {
            if (fedByCell == null || fedByCell.Count == 0) return 0;
            em.CompleteAllTrackedJobs();

            using var query = em.CreateEntityQuery(
                ComponentType.ReadOnly<BuildingData>(), ComponentType.ReadOnly<GridPosition>(),
                ComponentType.ReadWrite<RecipeProcessData>(), ComponentType.ReadOnly<RecipeInputSlot>(),
                ComponentType.ReadOnly<RecipeOutputSlot>(), ComponentType.ReadWrite<BuildingInputSlot>());
            using var entities = query.ToEntityArray(Allocator.Temp);

            var fed   = new List<Entity>();
            var nodes = new List<Node>();
            foreach (var e in entities)
            {
                var cell = em.GetComponentData<GridPosition>(e).Cell;
                if (!fedByCell.TryGetValue(new Vector2Int(cell.x, cell.y), out float rate) || rate <= 0f) continue;
                var bd = em.GetComponentData<BuildingData>(e);
                if (!bd.IsActive) continue;
                var recipe  = em.GetBuffer<RecipeInputSlot>(e);
                var process = em.GetComponentData<RecipeProcessData>(e);
                if (recipe.Length == 0 || process.RecipeID < 0 || process.CraftTime <= 0f) continue;   // collectors run on their own

                var outs = em.GetBuffer<RecipeOutputSlot>(e);
                var node = new Node
                {
                    Rate    = rate,
                    Seconds = process.CraftTime / (bd.ProductionSpeed > 0f ? bd.ProductionSpeed : 1f),
                    InItems = new int[recipe.Length], InQty = new int[recipe.Length],
                    OutItem = outs.Length > 0 ? outs[0].ItemID : -1,
                    InputCapacity = em.HasComponent<BuildingInventoryConfig>(e)
                        ? em.GetComponentData<BuildingInventoryConfig>(e).InputCapacity : 0,
                };
                for (int i = 0; i < recipe.Length; i++) { node.InItems[i] = recipe[i].ItemID; node.InQty[i] = recipe[i].Quantity; }
                fed.Add(e);
                nodes.Add(node);
            }

            var crafts = CraftsToPrime(nodes);
            for (int j = 0; j < fed.Count; j++)
            {
                var e = fed[j];
                var node = nodes[j];
                var cell = em.GetComponentData<GridPosition>(e).Cell;
                var inputs = em.GetBuffer<BuildingInputSlot>(e);
                for (int i = 0; i < node.InItems.Length; i++)
                {
                    if (node.InQty[i] <= 0) continue;
                    int missing = crafts[j] * node.InQty[i] - SlotBufferUtils.CountInInputBuffer(inputs, node.InItems[i]);
                    if (missing > 0) SlotBufferUtils.AddToInputBuffer(inputs, node.InItems[i], missing);
                }

                var process = em.GetComponentData<RecipeProcessData>(e);
                process.Progress        = Mathf.Max(process.Progress, Phase(cell.x, cell.y) * process.CraftTime);
                process.InputsSatisfied = true;
                process.IsCrafting      = true;
                em.SetComponentData(e, process);

                // Biology: the craft has its ATP, as it would mid-craft.
                if (em.HasComponent<LivingBuilding>(e))
                {
                    var living = em.GetComponentData<LivingBuilding>(e);
                    if (living.Atp < living.AtpPerCraft) { living.Atp = living.AtpPerCraft; em.SetComponentData(e, living); }
                }
            }
            return fed.Count;
        }
    }
}
