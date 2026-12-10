using System.Collections.Generic;
using MobileIdleBuilder.Crew;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>A crew-world building as the agent sync needs it: its anchor key, footprint and whether it is crew quarters (a home).</summary>
    public struct CrewBuildingInfo
    {
        public int     PosKey;
        public CrewBox Box;
        public bool    IsQuarters;
    }

    /// <summary>
    /// Keeps one <see cref="CrewAgent"/> entity per roster worker while the crew world is live (C4a). Created and driven
    /// by <see cref="CrewService"/>; nothing else touches the agents' destinations.
    /// <list type="bullet">
    /// <item><b>Hire</b> spawns the agent at home; <b>fire</b> destroys it; <b>assign, unassign, retrain</b> and any building
    /// that was placed, moved or demolished change the work spot or home, so the agent's destination is set to the new
    /// one and it walks there.</item>
    /// <item><b>Entering the world</b> (<c>entering</c> true on the first sync after the navigation is created): each posted
    /// worker spawns already Arrived at its work spot, each idle one at home. Positions are not saved.</item>
    /// <item>The destination of every agent is a slot in the flow-field cache; slots nobody uses any more are freed.</item>
    /// </list>
    /// Writing agents from the main thread syncs with the move jobs (EntityManager does it), which is fine here: this runs
    /// on roster and map changes, not per frame.
    /// </summary>
    public sealed class CrewAgentSync
    {
        readonly EntityManager _em;
        readonly EntityQuery _query;
        readonly EntityArchetype _archetype;
        readonly Dictionary<int, Entity> _byId = new Dictionary<int, Entity>();
        readonly Dictionary<int, float2> _faceByPos = new Dictionary<int, float2>();   // building anchor key -> facing from its work spot
        readonly Dictionary<int, int> _spotByPos = new Dictionary<int, int>();   // building anchor key -> work spot cell (-1 = none)
        readonly List<CrewBox> _quarters = new List<CrewBox>();                  // the crew quarters as of the last sync (homes)
        Vector2Int _spawn;
        bool _hasSpawn;
        CrewFlowFieldCache _cache;

        public CrewAgentSync(EntityManager em)
        {
            _em = em;
            _query = em.CreateEntityQuery(ComponentType.ReadOnly<CrewAgent>(), ComponentType.ReadOnly<CrewWorkerRef>());
            _archetype = em.CreateArchetype(typeof(CrewAgent), typeof(CrewWorkerRef), typeof(CrewHaul));
        }

        public int Count => _byId.Count;

        public bool TryGetAgent(int workerId, out Entity agent) => _byId.TryGetValue(workerId, out agent) && _em.Exists(agent);

        /// <summary>The work spot cell (y * width + x) of the building anchored at <paramref name="posKey"/>, -1 when it has none.</summary>
        public int SpotCell(int posKey) => _spotByPos.TryGetValue(posKey, out int c) ? c : -1;

        /// <summary>
        /// Where an idle worker standing at <paramref name="from"/> goes home to, as of the last sync (<see cref="CrewSpots.Home"/>):
        /// the cell index (y * width + x), false when there is nowhere.
        /// </summary>
        public bool TryHome(Vector2Int from, out int cell)
        {
            cell = -1;
            if (_cache == null) return false;
            int w = _cache.Width, h = _cache.Height;
            bool Walk(int x, int y) => x >= 0 && y >= 0 && x < w && y < h && !_cache.IsBlocked(x, y);
            if (!CrewSpots.Home(_quarters, from, Walk, _spawn, _hasSpawn, out var home)) return false;
            cell = home.y * w + home.x;
            return true;
        }

        public void DestroyAll()
        {
            _em.DestroyEntity(_query);
            _byId.Clear();
            _spotByPos.Clear();
        }

        /// <summary>
        /// Brings the agents in line with the roster and the map. Returns how many changed (spawned, destroyed, retargeted).
        /// </summary>
        public int Sync(IReadOnlyList<CrewWorkerSaveData> roster, IReadOnlyList<CrewBuildingInfo> buildings,
                        Vector2Int spawn, bool hasSpawn, CrewConfig cfg, CrewFlowFieldCache cache, bool entering)
        {
            int w = cache.Width, h = cache.Height;
            bool Walk(int x, int y) => x >= 0 && y >= 0 && x < w && y < h && !cache.IsBlocked(x, y);

            _cache = cache;
            _spawn = spawn;
            _hasSpawn = hasSpawn;
            var quarters = _quarters;
            quarters.Clear();
            _spotByPos.Clear();
            _faceByPos.Clear();
            if (buildings != null)
                foreach (var b in buildings)
                {
                    if (b.IsQuarters) quarters.Add(b.Box);
                    bool hasSpot = CrewSpots.WorkSpot(b.Box, Walk, out var spot);
                    _spotByPos[b.PosKey] = hasSpot ? spot.y * w + spot.x : -1;
                    _faceByPos[b.PosKey] = hasSpot ? FaceFrom(spot, b.Box) : float2.zero;
                }

            int changes = 0;

            // Fire: agents whose worker is gone.
            var ids = new HashSet<int>();
            if (roster != null) foreach (var wk in roster) ids.Add(wk.id);
            var gone = new List<int>();
            foreach (var kv in _byId) if (!ids.Contains(kv.Key) || !_em.Exists(kv.Value)) gone.Add(kv.Key);
            foreach (int id in gone)
            {
                if (_em.Exists(_byId[id])) _em.DestroyEntity(_byId[id]);
                _byId.Remove(id);
                changes++;
            }

            var usedSlots = new HashSet<int>();
            if (roster != null)
                foreach (var wk in roster)
                {
                    bool exists = _byId.TryGetValue(wk.id, out var entity);
                    CrewAgent agent = exists ? _em.GetComponentData<CrewAgent>(entity) : default;
                    var from = exists
                        ? new Vector2Int(Mathf.FloorToInt(agent.Position.x), Mathf.FloorToInt(agent.Position.y))
                        : (hasSpawn ? spawn : new Vector2Int(w / 2, 1));

                    // Where it should be: the work spot of its post, else home.
                    bool transporter = wk.role == CrewRules.Transporter;
                    // C6b: a builder with a site walks to (or works at) that site's entrance instead of going home. A site that is gone is dropped.
                    if (wk.role == CrewRules.Builder && wk.buildSite != 0 && !_spotByPos.ContainsKey(wk.buildSite)) wk.buildSite = 0;
                    bool onSite = wk.role == CrewRules.Builder && wk.buildSite != 0 && _spotByPos[wk.buildSite] >= 0;
                    float speed = transporter ? CrewHeat.WalkSpeed(cfg, wk.level) : cfg.WalkSpeed;   // C7: a promoted transporter walks faster
                    bool posted = wk.postPosKey != CrewRules.NoPost && _spotByPos.ContainsKey(wk.postPosKey);
                    int  want = -1;
                    Vector2Int homeCell = default;
                    bool hasHome = CrewSpots.Home(quarters, from, Walk, spawn, hasSpawn, out homeCell);
                    if (posted) want = _spotByPos[wk.postPosKey];
                    else if (onSite) want = _spotByPos[wk.buildSite];
                    else if (hasHome) want = homeCell.y * w + homeCell.x;
                    // Standing at the post (or a site) it faces the building it works.
                    var face = posted ? _faceByPos[wk.postPosKey] : onSite ? _faceByPos[wk.buildSite] : float2.zero;

                    var wref = new CrewWorkerRef
                    {
                        Id = wk.id, Role = CrewSpots.RoleIndex(wk.role), Level = (byte)Mathf.Clamp(wk.level, 0, 255),
                        Striking = (byte)(wk.striking ? 1 : 0),
                    };

                    if (!exists)
                    {
                        entity = _em.CreateEntity(_archetype);
                        _byId[wk.id] = entity;
                        // Entering the world: stand at the post. A later hire starts at home and walks.
                        // C4b: a transporter that was carrying when saved resumes to its destination from home; one that had not
                        // picked up yet drops its job (the board re-plans).
                        var haul = default(CrewHaul);
                        if (transporter) haul = RestoreHaul(wk, ref want);
                        bool resumed = haul.Phase != CrewHaulPhase.None || onSite;   // a builder resumes its site from home, like a loaded cart
                        int startCell = entering && want >= 0 && !resumed ? want : (hasHome ? homeCell.y * w + homeCell.x : want);
                        float2 pos = startCell >= 0
                            ? new float2(startCell % w + 0.5f, startCell / w + 0.5f)
                            : new float2(math.max(0, spawn.x) + 0.5f, math.max(0, spawn.y) + 0.5f);
                        int slot = want >= 0 ? cache.GetOrAddDestination(want % w, want / w) : -1;
                        agent = new CrewAgent
                        {
                            Position = pos, Cell = -1, Target = slot, Speed = speed,
                            State = startCell == want && slot >= 0 ? CrewAgentState.Arrived : CrewAgentState.Walking,
                            Heading = new float2(0f, -1f), Seed = (uint)(wk.id * 2654435761u) | 1u, Hold = 1, Face = face,
                        };
                        _em.SetComponentData(entity, agent);
                        _em.SetComponentData(entity, wref);
                        _em.SetComponentData(entity, haul);
                        if (slot >= 0) usedSlots.Add(slot);
                        changes++;
                        continue;
                    }

                    int have = agent.Target >= 0 && agent.Target < cache.DestCount ? cache.DestCells[agent.Target] : -1;
                    // C4b: a transporter on a job takes its destination from the job, not from home (CrewHauler moves it).
                    if (transporter && _em.GetComponentData<CrewHaul>(entity).Phase != CrewHaulPhase.None) want = have;
                    if (onSite && have >= 0) want = have;   // C6b: CrewHauler moves a builder between sites
                    bool dirty = false;
                    if (have != want || agent.Target < 0 && want >= 0)
                    {
                        agent.Target = want >= 0 ? cache.GetOrAddDestination(want % w, want / w) : -1;
                        agent.State = CrewAgentState.Walking;
                        agent.Timer = 0f;
                        dirty = true;
                        changes++;
                    }
                    if (agent.Speed != speed) { agent.Speed = speed; dirty = true; }
                    if (agent.Hold != 1) { agent.Hold = 1; dirty = true; }
                    if (!agent.Face.Equals(face)) { agent.Face = face; dirty = true; }
                    if (dirty) _em.SetComponentData(entity, agent);
                    var oldRef = _em.GetComponentData<CrewWorkerRef>(entity);
                    if (oldRef.Role != wref.Role || oldRef.Level != wref.Level || oldRef.Striking != wref.Striking || oldRef.Id != wref.Id)
                        _em.SetComponentData(entity, wref);
                    if (agent.Target >= 0) usedSlots.Add(agent.Target);
                }

            cache.ReleaseUnused(usedSlots);
            return changes;
        }

        /// <summary>The way from a work spot's centre to the building's centre (cells; zero if they coincide).</summary>
        public static float2 FaceFrom(Vector2Int spot, CrewBox box)
        {
            var d = new float2(box.X + box.W * 0.5f - (spot.x + 0.5f), box.Y + box.H * 0.5f - (spot.y + 0.5f));
            return math.lengthsq(d) > 1e-6f ? math.normalize(d) : float2.zero;
        }

        // A saved haul for a new agent: only a loaded cart resumes (its destination becomes the walk target); an unfinished
        // pickup is dropped. Clears the save fields of a job that does not resume.
        CrewHaul RestoreHaul(CrewWorkerSaveData wk, ref int want)
        {
            var haul = default(CrewHaul);
            int item = wk.haulPhase == CrewHaulPhase.ToDest && wk.haulCarried > 0 ? CrewItems.EcsId(wk.haulItem) : -1;
            if (item >= 0)
            {
                haul = new CrewHaul { Phase = CrewHaulPhase.ToDest, Source = wk.haulSource, Dest = wk.haulDest, Item = item, Qty = wk.haulQty, Carried = wk.haulCarried, Heat = Mathf.Max(0f, wk.haulHeat) };
                if (_spotByPos.TryGetValue(wk.haulDest, out int spot) && spot >= 0) want = spot;
            }
            else
            {
                wk.haulPhase = 0; wk.haulSource = 0; wk.haulDest = 0; wk.haulItem = ""; wk.haulQty = 0; wk.haulCarried = 0; wk.haulHeat = 0f;
            }
            return haul;
        }

        /// <summary>
        /// The ids of the workers standing at their post now: posted, and the agent is Arrived at the work spot of its own
        /// building (<see cref="CrewSpots.IsAtPost"/>). Walking, Confused, idle and wrong-building workers are left out.
        /// </summary>
        public void CollectArrived(IReadOnlyList<CrewWorkerSaveData> roster, CrewFlowFieldCache cache, HashSet<int> into)
        {
            into.Clear();
            if (roster == null || _byId.Count == 0) return;
            using var agents = _query.ToComponentDataArray<CrewAgent>(Allocator.Temp);
            using var refs   = _query.ToComponentDataArray<CrewWorkerRef>(Allocator.Temp);
            var index = new Dictionary<int, int>(refs.Length);
            for (int i = 0; i < refs.Length; i++) index[refs[i].Id] = i;
            foreach (var wk in roster)
            {
                if (wk.postPosKey == CrewRules.NoPost || !index.TryGetValue(wk.id, out int i)) continue;
                var a = agents[i];
                int dest = a.Target >= 0 && a.Target < cache.DestCount ? cache.DestCells[a.Target] : -1;
                if (CrewSpots.IsAtPost(a.State, dest, SpotCell(wk.postPosKey))) into.Add(wk.id);
            }
        }
    }
}
