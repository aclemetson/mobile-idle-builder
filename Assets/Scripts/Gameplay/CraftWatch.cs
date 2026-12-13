using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>A building's craft (or harvest) as its structure needs it: how far along, running or not, just finished.</summary>
    public sealed class CraftWatch
    {
        readonly World  _world;
        readonly Entity _entity;
        float _last = -1f;
        bool  _previewFinished;

        public float Progress { get; private set; }
        public bool  Working  { get; private set; }

        public CraftWatch(Entity entity)
        {
            _entity = entity;
            _world  = entity == Entity.Null ? null : World.DefaultGameObjectInjectionWorld;
        }

        /// <summary>Preview without ECS (dev scenes). Progress wrapping back to the start counts as a finished craft.</summary>
        public void Set(float progress, bool working)
        {
            progress = Mathf.Clamp01(progress);
            if (progress < Progress - 0.5f) _previewFinished = true;
            Progress = progress;
            Working  = working;
        }

        /// <summary>Reads the entity. True when a craft finished since the last call.</summary>
        public bool Poll()
        {
            if (_world == null || !_world.IsCreated)
            {
                bool previewed = _previewFinished;   // previews (no entity) report the wraps Set saw
                _previewFinished = false;
                return previewed;
            }
            var em = _world.EntityManager;
            if (!em.Exists(_entity)) return false;

            float now, progress;
            if (em.HasComponent<CollectorData>(_entity))
            {
                var c = em.GetComponentData<CollectorData>(_entity);
                now = c.Timer;
                progress = c.Timer * c.OutputRate;
                Working = c.OutputRate > 0f;
            }
            else if (em.HasComponent<RecipeProcessData>(_entity))
            {
                var r = em.GetComponentData<RecipeProcessData>(_entity);
                if (r.RecipeID < 0) { Working = false; return false; }
                now = r.Progress;
                progress = r.CraftTime > 0f ? r.Progress / r.CraftTime : r.Progress;
                Working = r.Progress != _last;
            }
            else return false;

            bool finished = _last >= 0f && now < _last - 0.0001f;
            _last = now;
            Progress = Mathf.Clamp01(progress);
            return finished;
        }
    }
}
