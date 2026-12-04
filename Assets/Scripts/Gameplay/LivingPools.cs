using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Living worlds (Biology): every pool produces by itself. A free harvester is placed on each pool the player can
    /// see, whatever revealed it (first visit, a load, Grid Expansion, a pool the player bought), so pools save, upgrade
    /// and earn offline like any harvester. Creates itself; no scene wiring.
    /// </summary>
    public class LivingPools : MonoBehaviour
    {
        const float CheckSeconds = 0.25f;

        BuildingPlacementController _placement;
        BuildingPlacer     _placer;
        GridRenderer       _grid;
        BuildingVisualizer _visualizer;
        float _next;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            var go = new GameObject(nameof(LivingPools));
            DontDestroyOnLoad(go);
            go.AddComponent<LivingPools>();
            go.AddComponent<FeedingVisualizer>();
        }

        /// <summary>A pool's own harvester: free, so it can't be removed (that would refund it) or moved off its pool.</summary>
        public static bool IsPool(EntityManager em, Entity e) =>
            em.HasComponent<LivingBuilding>(e) && em.HasComponent<CollectorData>(e);

        /// <summary>Build-menu buildings that do nothing in a living world: harvesters (pools have one) and belt tools.</summary>
        public static bool HiddenInBuildMenu(BuildingSO b) =>
            b != null && (b.placementRule == PlacementRule.MustBeOnField || b.isItemFilter || b.isStorage);

        void Update()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + CheckSeconds;

            var save = SaveManager.Instance?.Current;
            if (ECSLoadBridge.Instance == null || !ECSLoadBridge.Instance.SaveApplied || !WorldRules.LivingWorld(save)) return;
            if (_placement  == null) _placement  = FindAnyObjectByType<BuildingPlacementController>();
            if (_placer     == null) _placer     = FindAnyObjectByType<BuildingPlacer>();
            if (_grid       == null) _grid       = FindAnyObjectByType<GridRenderer>();
            if (_visualizer == null) _visualizer = FindAnyObjectByType<BuildingVisualizer>();
            if (_placement?.availableBuildings == null || _placer == null || _grid == null || GridOccupancy.Instance == null) return;

            string world = WorldRules.ActiveWorld(save)?.id;
            bool placed = false;
            foreach (var kv in FieldGenerator.GetAllFields())
            {
                var cell = kv.Key;
                if (kv.Value == null || !_grid.IsBuildable(cell.x, cell.y) || GridOccupancy.Instance.IsOccupied(cell.x, cell.y)) continue;
                var (harvester, recipe) = HarvesterFor(kv.Value, world);
                if (recipe != null) placed |= _placer.PlaceBuilding(cell.x, cell.y, harvester, recipe);
            }
            if (placed && _visualizer != null) _visualizer.Refresh();
        }

        (BuildingSO, RecipeSO) HarvesterFor(FieldSO field, string world)
        {
            foreach (var entry in _placement.availableBuildings)
            {
                var b = entry.building;
                if (b == null || b.placementRule != PlacementRule.MustBeOnField || b.world != world) continue;
                if (b.compatibleFields == null || System.Array.IndexOf(b.compatibleFields, field.fieldType) < 0) continue;
                var recipes = FieldRecipes.For(b, field);
                if (recipes.Count > 0) return (b, recipes[0]);
            }
            return (null, null);
        }
    }
}
