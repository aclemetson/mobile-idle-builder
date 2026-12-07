using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Where a building's footprint centre is drawn, in the grid's local space at ground level (y = 0): the same
    /// spot <see cref="BuildingVisualizer"/> puts the building's root. Shared by the effects that fly items into
    /// buildings (<see cref="FeedingVisualizer"/>, <see cref="ItemIntakeAnimator"/>).
    /// </summary>
    public static class BuildingCentre
    {
        /// <summary>The centre of a footprint whose anchor (lowest) cell is <paramref name="cell"/>.</summary>
        public static Vector3 Of(int2 cell, int width, int height, float cellSize)
        {
            float2 c = (cell + (new float2(width, height) - 1f) * 0.5f) * cellSize;
            return new Vector3(c.x, 0f, c.y);
        }

        /// <summary>False when <paramref name="e"/> is gone or has no grid position.</summary>
        public static bool TryGet(EntityManager em, Entity e, float cellSize, out Vector3 centre)
        {
            centre = default;
            if (e == Entity.Null || !em.Exists(e) || !em.HasComponent<GridPosition>(e)) return false;
            int2 cell = em.GetComponentData<GridPosition>(e).Cell;
            int w = 1, h = 1;
            if (em.HasComponent<BuildingFootprint>(e))
            {
                var fp = em.GetComponentData<BuildingFootprint>(e);
                w = fp.Width;
                h = fp.Height;
            }
            centre = Of(cell, w, h, cellSize);
            return true;
        }
    }
}
