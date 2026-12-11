using System;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder.Crew
{
    /// <summary>
    /// The crew world's navigation (C4a): the <see cref="CrewFlowFieldCache"/> sized to the map, the <see cref="CrewNav"/>
    /// singleton the move system reads, and the one place that turns the map into obstacles.
    /// <para>
    /// <b>Lifetime.</b> <see cref="CrewService"/> creates it when the crew world becomes live and the save is applied, and
    /// destroys it (agents, singleton, cache) when another world goes live and when the service is destroyed. Nothing else
    /// creates it (the CrewSpike dev scene has its own cache).
    /// </para>
    /// <para>
    /// <b>Obstacles.</b> A cell is blocked when a building stands on it or it lies outside the unlocked build area; belts,
    /// fields, base veins and empty ground are walkable. Every change goes through <see cref="SetFootprint"/> (place, move,
    /// demolish), <see cref="Resync"/> (grid load and clear, Demon on or off, entering the world) or <see cref="SetBuildArea"/>
    /// (Grid Expansion), each of which ends in <see cref="CrewFlowFieldCache.SetBlocked"/>, which bumps
    /// <see cref="CrewFlowFieldCache.ObstacleVersion"/>. All calls are no-ops while the host is not active or another world
    /// is live (a grid load for the next world must not mark this one's map).
    /// </para>
    /// </summary>
    public static class CrewNavHost
    {
        /// <summary>Destination slots: every building's work spot plus the homes in use. 128 x 22 x 22 cells x 4 bytes = 248 KB.</summary>
        public const int Capacity = 128;

        /// <summary>Which world the host serves: true while the crew world is the live one. Tests replace it.</summary>
        public static Func<bool> IsCrewWorld = () => WorldGate.ActiveWorldId() == WorldGate.Engineering;

        public static CrewFlowFieldCache Cache { get; private set; }
        public static bool IsActive => Cache != null;
        public static int Width  => Cache?.Width ?? 0;
        public static int Height => Cache?.Height ?? 0;
        public static int ObstacleVersion => Cache?.ObstacleVersion ?? 0;

        static EntityManager _em;
        static World _world;
        static Entity _navEntity;
        static bool[] _building;         // a building stands on the cell
        static bool _areaApplies;        // the world has a Grid Expansion line (else the whole map is open)
        static RectInt _area;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            CrewNavLink.Cache = null;
            Cache?.Dispose();
            Cache = null;
            _navEntity = Entity.Null;
        }

        // ── Lifetime ─────────────────────────────────────────────────────────

        /// <summary>Creates the cache and the singleton for a map of <paramref name="width"/> x <paramref name="height"/> cells.</summary>
        public static bool Create(EntityManager em, int width, int height, bool areaApplies, int rings)
        {
            if (Cache != null || width <= 0 || height <= 0) return false;
            _em = em;
            _world = em.World;
            Cache = new CrewFlowFieldCache(width, height, Capacity);
            _building = new bool[width * height];
            _areaApplies = areaApplies;
            _area = Area(rings, width, height, areaApplies);
            // Cells outside the open area start blocked (the version bumps; nothing is stale yet).
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                if (!_area.Contains(new Vector2Int(x, y))) Cache.SetBlocked(x, y, true);
            _navEntity = em.CreateEntity(typeof(CrewNav));
            em.SetComponentData(_navEntity, Cache.ToNav(wholeCapacity: true));
            CrewNavLink.Cache = Cache;
            return true;
        }

        /// <summary>Destroys the singleton and frees the cache. Destroy the agents first (<see cref="CrewAgentSync.DestroyAll"/>).</summary>
        public static void Destroy()
        {
            if (Cache == null) return;
            CrewNavLink.Cache = null;
            Cache.Pending.Complete();
            if (_world != null && _world.IsCreated)
            {
                _em.CompleteAllTrackedJobs();
                if (_em.Exists(_navEntity)) _em.DestroyEntity(_navEntity);
            }
            Cache.Dispose();
            Cache = null;
            _building = null;
            _navEntity = Entity.Null;
            _world = null;
        }

        static RectInt Area(int rings, int w, int h, bool applies) =>
            applies ? BuildAreaRules.Area(rings, w, h) : new RectInt(0, 0, w, h);

        // ── Reading ──────────────────────────────────────────────────────────

        public static bool InBounds(int x, int y) => Cache != null && x >= 0 && y >= 0 && x < Cache.Width && y < Cache.Height;

        /// <summary>True when a worker may stand on the cell: on the map, in the open area, under no building.</summary>
        public static bool Walkable(int x, int y) => InBounds(x, y) && !Cache.IsBlocked(x, y);

        // ── Obstacle changes ─────────────────────────────────────────────────

        static bool Live => Cache != null && IsCrewWorld();

        static void Apply(int x, int y)
        {
            int i = y * Cache.Width + x;
            Cache.SetBlocked(x, y, _building[i] || !_area.Contains(new Vector2Int(x, y)));
        }

        /// <summary>
        /// A building was placed (<paramref name="blocked"/> true) or went (false): marks its footprint. Call it from every
        /// place that changes a footprint: <c>BuildingPlacer.PlaceBuilding</c> and <c>MoveBuilding</c> (old cells freed, new
        /// ones blocked), <c>DeconstructController.RemoveBuilding</c>, and the nucleon merge.
        /// </summary>
        public static void SetFootprint(int x, int y, int w, int h, bool blocked)
        {
            if (!Live) return;
            for (int cy = y; cy < y + Math.Max(1, h); cy++)
            for (int cx = x; cx < x + Math.Max(1, w); cx++)
            {
                if (!InBounds(cx, cy)) continue;
                _building[cy * Cache.Width + cx] = blocked;
                Apply(cx, cy);
            }
        }

        /// <summary>
        /// Re-reads every building from ECS and re-marks the map (a grid load or clear, the Demon switched on or off,
        /// entering the world). Only the cells that differ change, so a load that restores the same buildings bumps nothing.
        /// </summary>
        public static void Resync(EntityManager em)
        {
            if (!Live) return;
            var now = new bool[_building.Length];
            using (var q = em.CreateEntityQuery(ComponentType.ReadOnly<BuildingData>(), ComponentType.ReadOnly<GridPosition>()))
            using (var entities = q.ToEntityArray(Allocator.Temp))
                foreach (var e in entities)
                {
                    var cell = em.GetComponentData<GridPosition>(e).Cell;
                    int w = 1, h = 1;
                    if (em.HasComponent<BuildingFootprint>(e))
                    {
                        var fp = em.GetComponentData<BuildingFootprint>(e);
                        w = fp.Width; h = fp.Height;
                    }
                    for (int cy = cell.y; cy < cell.y + Math.Max(1, h); cy++)
                    for (int cx = cell.x; cx < cell.x + Math.Max(1, w); cx++)
                        if (InBounds(cx, cy)) now[cy * Cache.Width + cx] = true;
                }
            for (int i = 0; i < now.Length; i++)
            {
                if (_building[i] == now[i]) continue;
                _building[i] = now[i];
                Apply(i % Cache.Width, i / Cache.Width);
            }
        }

        /// <summary>The Grid Expansion area changed (research unlocked, a load, a prestige): re-marks the cells outside it.</summary>
        public static void SetBuildArea(bool applies, int rings)
        {
            if (Cache == null) return;
            var area = Area(rings, Cache.Width, Cache.Height, applies);
            if (applies == _areaApplies && area.Equals(_area)) return;
            _areaApplies = applies;
            _area = area;
            for (int y = 0; y < Cache.Height; y++)
            for (int x = 0; x < Cache.Width; x++)
                Apply(x, y);
        }
    }
}
