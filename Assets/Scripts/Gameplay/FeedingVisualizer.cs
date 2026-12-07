using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Living worlds (Biology): draws each delivery (<see cref="FeedEvent"/>) as the item itself, flying in an arc from the
    /// building or pool that made the item to the one that takes it, so the player sees who feeds whom without belts.
    /// Also runs <see cref="AtpSwarm"/>. Creates itself; no scene wiring.
    /// </summary>
    public class FeedingVisualizer : MonoBehaviour
    {
        const float FlightSeconds = 1.2f;
        const float ArcHeight     = 1.1f;
        const float Scale         = 1.6f;   // belt items are small; in the air they need to be seen from further off
        const int   MaxFlying     = 64;

        struct Flight
        {
            public GameObject Item; public int ItemId; public Vector3 From, To, BaseScale; public float Start;
            public BeltItemVisuals.Facing Facing;   // animals swim head first towards the building; the rest face the camera
        }

        readonly List<Flight> _flying = new();
        readonly Dictionary<GameObject, Vector3> _baseScale = new();
        ConveyorVisualizer _items;   // owns the pooled item visuals
        GridRenderer _grid;
        Camera       _cam;
        EntityQuery  _logQuery, _atpQuery, _livingQuery;
        readonly AtpSwarm _atp = new();
        World        _world;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create() => DontDestroyOnLoad(new GameObject(nameof(FeedingVisualizer), typeof(FeedingVisualizer)));

        void Update()
        {
            ReadLog();
            if (_world != null && _world.IsCreated && _grid != null && !_atpQuery.IsEmpty)
                _atp.Update(_atpQuery.GetSingleton<AtpPool>().Floating, _livingQuery, _grid.CellSize);
            if (_flying.Count == 0) return;
            if (_cam == null) _cam = Camera.main;
            for (int i = _flying.Count - 1; i >= 0; i--)
            {
                var f = _flying[i];
                float t = (Time.time - f.Start) / FlightSeconds;
                if (f.Item == null) { _flying.RemoveAt(i); continue; }
                if (t >= 1f)
                {
                    f.Item.transform.localScale = f.BaseScale;   // back to belt size for the next user
                    if (_items != null) _items.ReleaseItemVisual(f.ItemId, f.Item);
                    _flying.RemoveAt(i);
                    continue;
                }
                var tr = f.Item.transform;
                tr.localPosition = Vector3.Lerp(f.From, f.To, t) + Vector3.up * (4f * ArcHeight * t * (1f - t));
                tr.localScale    = f.BaseScale * (Scale * Mathf.Clamp01(6f * Mathf.Min(t, 1f - t)));
                if (f.Facing == BeltItemVisuals.Facing.AlongBelt)
                {
                    var dir = f.To - f.From;
                    dir.y = 0f;
                    if (dir.sqrMagnitude > 1e-6f) tr.localRotation = Quaternion.LookRotation(dir, Vector3.up);
                }
                else if (f.Facing == BeltItemVisuals.Facing.Camera && _cam != null)
                    tr.rotation = Quaternion.LookRotation(tr.position - _cam.transform.position, Vector3.up);
            }
        }

        void ReadLog()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated) return;
            var em = world.EntityManager;
            if (world != _world)
            {
                _world    = world;
                _logQuery = em.CreateEntityQuery(ComponentType.ReadOnly<FeedLog>(), ComponentType.ReadWrite<FeedEvent>());
                _atpQuery    = em.CreateEntityQuery(ComponentType.ReadOnly<AtpPool>());
                _livingQuery = em.CreateEntityQuery(ComponentType.ReadOnly<LivingBuilding>(), ComponentType.ReadOnly<GridPosition>());
                if (_logQuery.IsEmpty) em.AddBuffer<FeedEvent>(em.CreateEntity(typeof(FeedLog)));
            }
            if (_grid == null) _grid = FindAnyObjectByType<GridRenderer>();
            if (_logQuery.IsEmpty) return;
            var log = em.GetBuffer<FeedEvent>(_logQuery.GetSingletonEntity());
            if (log.Length == 0) return;
            if (_items == null) _items = FindAnyObjectByType<ConveyorVisualizer>();
            for (int i = 0; _grid != null && _items != null && i < log.Length && _flying.Count < MaxFlying; i++)
            {
                bool hasFrom = Centre(em, log[i].From, out var from), hasTo = Centre(em, log[i].To, out var to);
                if (hasFrom && hasTo)                                    Launch(log[i].ItemID, from, to);
                else if (hasFrom && log[i].To == Entity.Null)            _atp.Release(from);
                else if (hasTo && log[i].From == Entity.Null)            _atp.PullIn(to);
            }
            log.Clear();
        }

        bool Centre(EntityManager em, Entity e, out Vector3 pos)
        {
            pos = default;
            if (!em.Exists(e) || !em.HasComponent<GridPosition>(e)) return false;
            int2 cell = em.GetComponentData<GridPosition>(e).Cell;
            float2 size = 1f;
            if (em.HasComponent<BuildingFootprint>(e))
            {
                var fp = em.GetComponentData<BuildingFootprint>(e);
                size = new float2(fp.Width, fp.Height);
            }
            float2 c = (cell + (size - 1f) * 0.5f) * _grid.CellSize;
            pos = new Vector3(c.x, 0.7f, c.y);
            return true;
        }

        void Launch(int itemId, Vector3 from, Vector3 to)
        {
            var go = _items.AcquireItemVisual(itemId);
            if (go == null) return;
            // A pooled item may come back mid-scale; remember its belt size the first time it is seen.
            if (!_baseScale.TryGetValue(go, out var scale)) _baseScale[go] = scale = go.transform.localScale;
            go.transform.localScale    = Vector3.zero;
            go.transform.localPosition = from;
            var so = ItemDatabase.Instance != null ? ItemDatabase.Instance.Get(itemId) : null;
            _flying.Add(new Flight { Item = go, ItemId = itemId, From = from, To = to, BaseScale = scale, Start = Time.time,
                                     Facing = BeltItemVisuals.FacingOf(so) });
        }
    }
}
