using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Living worlds (Biology): the lines drawn while a building is placed or selected, from everything it eats from to
    /// it, and from it to everything it feeds. They make clear whose reach the ring shows (<see cref="FeedingSystem"/>).
    /// </summary>
    public static class FeedLines
    {
        /// <summary>A building type's own colour, for its ring and the lines into it: blue to orange, as the floor is green.</summary>
        public static Color ColorOf(int buildingType) =>
            Color.HSVToRGB(Mathf.Repeat(0.52f + 0.58f * Mathf.Repeat(buildingType * 0.618f, 1f), 1f), 0.6f, 1f);

        /// <summary>The lines of a building that is already placed: what it eats from and, with <paramref name="feeds"/>, what it feeds.</summary>
        public static List<(Vector3, Vector3, Color)> ForPlaced(EntityManager em, float cellSize, Entity e, bool feeds)
        {
            var eats = new HashSet<int>();
            foreach (var i in em.GetBuffer<RecipeInputSlot>(e, true)) eats.Add(i.ItemID);
            var makes = em.GetBuffer<RecipeOutputSlot>(e, true);
            return For(em, cellSize, AreaOf(em, e), em.GetComponentData<BuildingData>(e).BuildingType,
                em.GetComponentData<LivingBuilding>(e).Reach, eats, feeds && makes.Length > 0 ? makes[0].ItemID : -1, e);
        }

        static RectInt AreaOf(EntityManager em, Entity e)
        {
            var cell = em.GetComponentData<GridPosition>(e).Cell;
            return em.HasComponent<BuildingFootprint>(e)
                ? new RectInt(cell.x, cell.y, em.GetComponentData<BuildingFootprint>(e).Width, em.GetComponentData<BuildingFootprint>(e).Height)
                : new RectInt(cell.x, cell.y, 1, 1);
        }

        /// <summary>Every feeding line on the map, and a ring for each building that eats (the HUD's lightning button).</summary>
        public static void All(EntityManager em, float cellSize, List<(Vector3, Vector3, Color)> lines,
            List<(Vector3 centre, float radius, Color color)> rings)
        {
            using var query = em.CreateEntityQuery(ComponentType.ReadOnly<LivingBuilding>(), ComponentType.ReadOnly<GridPosition>(),
                ComponentType.ReadOnly<BuildingData>(), ComponentType.ReadOnly<RecipeInputSlot>(), ComponentType.ReadOnly<RecipeOutputSlot>());
            using var all = query.ToEntityArray(Allocator.Temp);
            foreach (var e in all)
            {
                float reach = em.GetComponentData<LivingBuilding>(e).Reach;
                if (reach <= 0f) continue;
                var area = AreaOf(em, e);
                rings.Add((Centre(area, cellSize), (reach + Mathf.Max(area.width, area.height) * 0.5f) * cellSize,
                           ColorOf(em.GetComponentData<BuildingData>(e).BuildingType)));
                lines.AddRange(ForPlaced(em, cellSize, e, feeds: false));
            }
        }

        /// <param name="area">The building's tiles.</param>
        /// <param name="eats">Items it takes; null for a harvester.</param>
        /// <param name="makes">Item it makes, or -1.</param>
        /// <param name="self">Its entity when already placed, to leave out.</param>
        public static List<(Vector3, Vector3, Color)> For(EntityManager em, float cellSize, RectInt area, int type, float reach,
            ICollection<int> eats, int makes, Entity self = default)
        {
            var lines = new List<(Vector3, Vector3, Color)>();
            using var query = em.CreateEntityQuery(ComponentType.ReadOnly<LivingBuilding>(), ComponentType.ReadOnly<GridPosition>(),
                ComponentType.ReadOnly<BuildingData>(), ComponentType.ReadOnly<RecipeInputSlot>(), ComponentType.ReadOnly<RecipeOutputSlot>());
            using var others = query.ToEntityArray(Allocator.Temp);
            foreach (var e in others)
            {
                if (e == self) continue;
                var other     = AreaOf(em, e);
                int otherType = em.GetComponentData<BuildingData>(e).BuildingType;

                var theirs = em.GetBuffer<RecipeOutputSlot>(e, true);
                if (eats != null && theirs.Length > 0 && eats.Contains(theirs[0].ItemID) && Reaches(area, reach, other))
                    lines.Add((Centre(other, cellSize), Centre(area, cellSize), ColorOf(type)));
                if (makes >= 0 && InputAcceptance.RecipeUses(em.GetBuffer<RecipeInputSlot>(e, true), makes)
                    && Reaches(other, em.GetComponentData<LivingBuilding>(e).Reach, area))
                    lines.Add((Centre(area, cellSize), Centre(other, cellSize), ColorOf(otherType)));
            }
            return lines;
        }

        /// <summary>
        /// The items <paramref name="e"/>'s recipe needs that no building within its reach makes, so the inspector can say
        /// why a building sits idle (a Bioreactor placed too far from the Tissue Culture making Organs).
        /// </summary>
        public static List<int> Unfed(EntityManager em, Entity e)
        {
            var missing = new List<int>();
            foreach (var i in em.GetBuffer<RecipeInputSlot>(e, true))
                if (!missing.Contains(i.ItemID)) missing.Add(i.ItemID);
            if (missing.Count == 0) return missing;
            var area  = AreaOf(em, e);
            float reach = em.GetComponentData<LivingBuilding>(e).Reach;
            using var query = em.CreateEntityQuery(ComponentType.ReadOnly<LivingBuilding>(), ComponentType.ReadOnly<GridPosition>(),
                ComponentType.ReadOnly<RecipeOutputSlot>());
            using var others = query.ToEntityArray(Allocator.Temp);
            foreach (var o in others)
            {
                if (o == e) continue;
                var theirs = em.GetBuffer<RecipeOutputSlot>(o, true);
                if (theirs.Length > 0 && missing.Contains(theirs[0].ItemID) && Reaches(area, reach, AreaOf(em, o)))
                    missing.Remove(theirs[0].ItemID);
            }
            return missing;
        }

        static bool Reaches(RectInt eater, float reach, RectInt food) => reach > 0f && PowerCoverageMath.FootprintWithinRadius(
            eater.xMin, eater.yMin, eater.xMax - 1, eater.yMax - 1, food.xMin, food.yMin, food.xMax - 1, food.yMax - 1, reach);

        static Vector3 Centre(RectInt r, float cellSize) =>
            new((r.x + (r.width - 1) * 0.5f) * cellSize, 0f, (r.y + (r.height - 1) * 0.5f) * cellSize);
    }
}
