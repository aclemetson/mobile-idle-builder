using System;
using System.Collections.Generic;
using MobileIdleBuilder.Crew;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>The ECS item id and the string id (what the save keeps) of every item, loaded once from Resources/Items.</summary>
    public static class CrewItems
    {
        static Dictionary<string, int> _byName;
        static Dictionary<int, string> _byEcs;
        static Dictionary<string, ItemSO> _so;
        static HashSet<int> _hot;

        static void Load()
        {
            if (_byName != null) return;
            _byName = new Dictionary<string, int>();
            _byEcs = new Dictionary<int, string>();
            _so = new Dictionary<string, ItemSO>();
            _hot = new HashSet<int>();
            foreach (var it in Resources.LoadAll<ItemSO>("Items"))
            {
                if (it == null || string.IsNullOrEmpty(it.id)) continue;
                _byName[it.id] = it.itemId;
                _byEcs[it.itemId] = it.id;
                _so[it.id] = it;
                if (it.crewHot) _hot.Add(it.itemId);
            }
        }

        /// <summary>C7: true when the item leaves a furnace hot (<c>crew_hot</c>), by ECS item id.</summary>
        public static bool IsHotEcs(int ecsId)
        {
            Load();
            return _hot.Contains(ecsId);
        }

        /// <summary>C7: true when the item leaves a furnace hot (<c>crew_hot</c>), by string id.</summary>
        public static bool IsHot(string id)
        {
            Load();
            return !string.IsNullOrEmpty(id) && _so.TryGetValue(id, out var it) && it.crewHot;
        }

        /// <summary>An item's crew-world worth in $ (<c>money_value</c>), 0 when unknown.</summary>
        public static double MoneyValue(string id)
        {
            Load();
            return !string.IsNullOrEmpty(id) && _so.TryGetValue(id, out var it) ? it.moneyValue : 0d;
        }

        /// <summary>An item's chain depth in the crew world (<c>crew_depth</c>), 0 when unknown.</summary>
        public static int Depth(string id)
        {
            Load();
            return !string.IsNullOrEmpty(id) && _so.TryGetValue(id, out var it) ? it.crewDepth : 0;
        }

        /// <summary>The ECS item id of a string id, -1 when unknown.</summary>
        public static int EcsId(string id)
        {
            Load();
            return !string.IsNullOrEmpty(id) && _byName.TryGetValue(id, out int v) ? v : -1;
        }

        /// <summary>The string id of an ECS item id, "" when unknown.</summary>
        public static string Name(int ecsId)
        {
            Load();
            return _byEcs.TryGetValue(ecsId, out var s) ? s : "";
        }

        /// <summary>Forgets the cache (tests that change the items).</summary>
        public static void Reset() { _byName = null; _byEcs = null; _so = null; _hot = null; }
    }

    /// <summary>
    /// C11d: the Dyson Sphere stage as the builders see it. <see cref="CrewService"/> fills it before each tick (<see cref="Open"/> = the site is
    /// built and holds every part of the current stage; <see cref="WorkLeft"/> = the saved stage work) and reads it back after: the builders
    /// remove work from it, and at 0 the service completes the stage. <see cref="Key"/> is the site's anchor key.
    /// </summary>
    public sealed class CrewStageJob
    {
        public bool  Open;
        public int   Key;
        public float WorkLeft;
        public int   Heading, Working;   // builders walking there or working (standing at the entrance, not on strike), as of the last tick
        public float Rate;               // work a second they remove together
        public bool  Done => Open && WorkLeft <= 0f;
    }

    /// <summary>A crew-world building for the hauler: the ECS entity (pickup and drop go through its buffers) and the board's snapshot of it.</summary>
    public sealed class CrewHaulBuilding
    {
        public Entity Entity;
        public CrewBoardBuilding Board;

        /// <summary>
        /// Reads a building's buffers into a snapshot: the output buffer (<see cref="BuildingOutputSlot"/>), the recipe's
        /// inputs with what is held (input buffer plus the creation buffer), and the output capacity. The caller sets
        /// the work spot, <c>Running</c> and <c>IsDemon</c>.
        /// </summary>
        public static CrewHaulBuilding Read(EntityManager em, Entity e, int key, bool hasRecipe)
        {
            var b = new CrewBoardBuilding { Key = key, HasSpot = false };
            if (em.HasComponent<BuildingInventoryConfig>(e)) b.OutputCapacity = em.GetComponentData<BuildingInventoryConfig>(e).OutputCapacity;
            if (em.HasBuffer<BuildingOutputSlot>(e))
            {
                var outs = em.GetBuffer<BuildingOutputSlot>(e, true);
                for (int i = 0; i < outs.Length; i++)
                    if (outs[i].Quantity > 0) b.Out[outs[i].ItemID] = (b.Out.TryGetValue(outs[i].ItemID, out int q) ? q : 0) + outs[i].Quantity;
            }
            if (hasRecipe && em.HasBuffer<RecipeInputSlot>(e))
            {
                var recipe = em.GetBuffer<RecipeInputSlot>(e, true);
                bool hasIn = em.HasBuffer<BuildingInputSlot>(e), hasStage = em.HasBuffer<CraftStagingSlot>(e);
                for (int i = 0; i < recipe.Length; i++)
                {
                    if (recipe[i].Quantity <= 0) continue;
                    int have = 0;
                    if (hasIn)    have += SlotBufferUtils.CountInInputBuffer(em.GetBuffer<BuildingInputSlot>(e, true), recipe[i].ItemID);
                    if (hasStage) have += CraftStagingCount(em.GetBuffer<CraftStagingSlot>(e, true), recipe[i].ItemID);
                    b.Inputs.Add(new CrewBoardInput { Item = recipe[i].ItemID, RecipeQty = recipe[i].Quantity, Have = have });
                }
            }
            return new CrewHaulBuilding { Entity = e, Board = b };
        }

        /// <summary>
        /// C5a: the truck dock's stock (its input buffer, the same intake the Demon had) into <see cref="CrewBoardBuilding.DockStock"/>.
        /// A storage pile's stock is its output buffer, which <see cref="Read"/> already reads.
        /// </summary>
        public static void ReadDockStock(EntityManager em, Entity e, CrewBoardBuilding board)
        {
            board.DockStock.Clear();
            if (!em.HasBuffer<BuildingInputSlot>(e)) return;
            var ins = em.GetBuffer<BuildingInputSlot>(e, true);
            for (int i = 0; i < ins.Length; i++)
                if (ins[i].Quantity > 0) board.DockStock[ins[i].ItemID] = (board.DockStock.TryGetValue(ins[i].ItemID, out int q) ? q : 0) + ins[i].Quantity;
        }

        static int CraftStagingCount(DynamicBuffer<CraftStagingSlot> buf, int item)
        {
            for (int i = 0; i < buf.Length; i++) if (buf[i].ItemID == item) return buf[i].Quantity;
            return 0;
        }
    }

    /// <summary>
    /// The crew world's transporters at work (C4b; docs/agents/tasks/archive/crew-c4b-transporters.md). Runs a few times a second on the
    /// <b>main thread</b>, driven by <see cref="CrewService"/>: it never writes a buffer from a job (the move jobs only
    /// touch <see cref="CrewAgent"/>), and the ECS reads and writes here go through the <c>EntityManager</c>, which completes
    /// the scheduled move jobs first (and <see cref="CrewFlowFieldCache.Pending"/> is completed explicitly before the agents
    /// are touched). Each tick:
    /// <list type="number">
    /// <item><b>Active hauls.</b> A transporter standing Arrived at its stop does the work: at the source it takes the reserved
    /// items out of the output buffer (<see cref="BuildingOutputSlot"/>) and heads for the destination; at the destination it
    /// drops them into the input buffer (<see cref="BuildingInputSlot"/>): a consumer's, or the truck dock's (C5a: the loaders
    /// load the trucks from it; the Demon is off in the crew world), or into a storage pile's output buffer. A transporter Confused for <see cref="ConfusedRetry"/> seconds gives the job
    /// back (see <see cref="AbandonJob"/>). A stop that vanished (demolished, no work spot) does the same at once.</item>
    /// <item><b>Reservations</b> are not stored: they are summed from the hauls every tick, so they can never leak and are
    /// rebuilt on load for free.</item>
    /// <item><b>The board</b> (<see cref="CrewJobBoard"/>) hands the idle transporters (not Confused) their next jobs.</item>
    /// <item>The haul is mirrored into the roster's save data.</item>
    /// </list>
    /// </summary>
    public sealed class CrewHauler
    {
        /// <summary>Seconds Confused before a transporter gives its job back (EngSim's ConfusedRetry).</summary>
        public const float ConfusedRetry = 4f;

        readonly EntityManager _em;
        readonly CrewAgentSync _sync;
        CrewConfig _cfg = CrewConfig.Default;
        float _heatDt;                                                                       // C7: real seconds the carried loads cool by this tick
        readonly Dictionary<int, int> _refusedCold = new Dictionary<int, int>();             // C7: loads each hot-input building refused cold (this session)

        /// <summary>C10a: true once any hot-input building has refused a load that went cold (this session).</summary>
        public bool AnyRefusedCold => _refusedCold.Count > 0;

        /// <summary>C7: how many loads the hot-input building anchored at <paramref name="key"/> refused because they had gone cold (this session).</summary>
        public int RefusedCold(int key) => _refusedCold.TryGetValue(key, out int n) ? n : 0;

        /// <summary>
        /// C5b: what a drop at the lab does: (ECS item id, quantity) to the research deliveries, returning how many counted.
        /// <see cref="CrewService"/> sets it; a drop with none set is not kept.
        /// </summary>
        public Func<int, int, long> LabDrop;

        /// <summary>
        /// C11d: what a drop at the megastructure site does: (ECS item id, quantity) added to the parts held there (the save keeps them: a
        /// building buffer is not saved). <see cref="CrewService"/> sets it; a drop with none set is not kept.
        /// </summary>
        public Func<int, int, int> SiteDrop;

        /// <summary>Hauls started by the last tick (readout and tests).</summary>
        public int LastStarted { get; private set; }

        /// <summary>Construction sites finished by the last tick (C6b; <see cref="CrewService"/> refreshes staffing and the panels when it is above 0).</summary>
        public int LastBuilt { get; private set; }

        /// <summary>What the builders did at one site in the last tick (the inspector's "builders working").</summary>
        public struct SiteWork
        {
            public int   Heading;   // builders walking there or working
            public int   Working;   // standing at the entrance and not on strike
            public float Rate;      // work a second they remove together (sum of their level multipliers)
        }

        readonly Dictionary<int, SiteWork> _siteWork = new Dictionary<int, SiteWork>();

        /// <summary>The builders' state at the construction site anchored at <paramref name="key"/> as of the last tick.</summary>
        public SiteWork WorkAt(int key) => _siteWork.TryGetValue(key, out var w) ? w : default;

        public CrewHauler(EntityManager em, CrewAgentSync sync)
        {
            _em = em;
            _sync = sync;
        }

        // C10c: scratch collections, cleared and refilled each tick instead of allocated (the tick runs 4 times a second).
        readonly Dictionary<int, CrewHaulBuilding> _byKey = new Dictionary<int, CrewHaulBuilding>();
        readonly List<CrewBoardWorker> _idle = new List<CrewBoardWorker>();
        readonly Dictionary<int, Entity> _agentOf = new Dictionary<int, Entity>();
        readonly List<KeyValuePair<CrewWorkerSaveData, Entity>> _builders = new List<KeyValuePair<CrewWorkerSaveData, Entity>>();
        readonly List<CrewBoardBuilding> _boards = new List<CrewBoardBuilding>();
        readonly List<CrewSite> _sites = new List<CrewSite>(), _open = new List<CrewSite>();
        readonly Dictionary<int, Entity> _entityOf = new Dictionary<int, Entity>(), _wearEntity = new Dictionary<int, Entity>();
        readonly Dictionary<int, float> _left = new Dictionary<int, float>(), _cond = new Dictionary<int, float>();
        readonly List<CrewWearTarget> _wearing = new List<CrewWearTarget>(), _worn = new List<CrewWearTarget>();
        readonly List<KeyValuePair<CrewWorkerSaveData, Entity>> _needTarget = new List<KeyValuePair<CrewWorkerSaveData, Entity>>();
        readonly HashSet<int> _takenWear = new HashSet<int>();
        int[] _labels; CrewFlowFieldCache _labelsFor; int _labelsVersion = -1;

        // The connected-region labels only change with the obstacles: cached per ObstacleVersion (a flood fill of the whole grid every tick before C10c).
        int[] Labels(CrewFlowFieldCache cache)
        {
            if (_labels == null || !ReferenceEquals(_labelsFor, cache) || _labelsVersion != cache.ObstacleVersion)
            {
                _labels = Components(cache);
                _labelsFor = cache;
                _labelsVersion = cache.ObstacleVersion;
            }
            return _labels;
        }

        struct Active { public int Id; public Entity Agent; public CrewAgent A; public CrewHaul H; public CrewWorkerSaveData W; }

        /// <summary>Runs one tick. Returns how many jobs the board started. <paramref name="hold"/> gives the sphere parts held back from surplus (C5a).</summary>
        public int Tick(IReadOnlyList<CrewWorkerSaveData> roster, CrewConfig cfg, CrewFlowFieldCache cache, IReadOnlyList<CrewHaulBuilding> buildings,
                        Func<int, int> hold = null, float buildDt = 0f, float heatDt = 0f, CrewStageJob stage = null)
        {
            LastStarted = 0;
            _heatDt = Math.Max(0f, heatDt);
            LastBuilt = 0;
            if (roster == null || cache == null) return 0;
            _cfg = cfg ?? CrewConfig.Default;
            cache.Pending.Complete();   // the move jobs write the agents: finish them before the main thread reads or writes one

            var byKey = _byKey;
            byKey.Clear();
            foreach (var b in buildings) byKey[b.Board.Key] = b;
            var label = Labels(cache);
            int width = cache.Width;

            // 1. Work the active hauls, collect the idle transporters.
            var idle = _idle; idle.Clear();
            var agentOf = _agentOf; agentOf.Clear();
            var builders = _builders; builders.Clear();
            foreach (var w in roster)
            {
                if (!_sync.TryGetAgent(w.id, out var entity)) continue;
                var a = _em.GetComponentData<CrewAgent>(entity);
                var h = _em.GetComponentData<CrewHaul>(entity);
                if (w.role == CrewRules.Builder)
                {
                    // C6b: a builder is a non-post role like the transporter, but it works construction sites, not hauls.
                    if (h.Phase != CrewHaulPhase.None) AbandonJob(entity, ref a, ref h, byKey, label, cache);
                    Mirror(w, h);
                    builders.Add(new KeyValuePair<CrewWorkerSaveData, Entity>(w, entity));
                    continue;
                }
                if (w.buildSite != 0) w.buildSite = 0;   // retrained out of the builders: the site goes back to the others
                if (w.role != CrewRules.Transporter)
                {
                    if (h.Phase != CrewHaulPhase.None) AbandonJob(entity, ref a, ref h, byKey, label, cache);   // retrained mid-job
                    Mirror(w, h);
                    continue;
                }
                agentOf[w.id] = entity;
                if (h.Phase != CrewHaulPhase.None) Work(entity, ref a, ref h, byKey, label, cache, w.level);
                Mirror(w, h);
                if (h.Phase == CrewHaulPhase.None && a.State != CrewAgentState.Confused)
                {
                    int cx = Mathf.FloorToInt(a.Position.x), cy = Mathf.FloorToInt(a.Position.y);
                    idle.Add(new CrewBoardWorker { Id = w.id, X = cx, Y = cy, Level = w.level, From = w.routeFrom, To = w.routeTo });
                }
            }

            // 1b. Builders (C6b): pick the nearest site, walk there, work it.
            TickBuilders(builders, buildings, label, cache, cfg, buildDt, stage);

            // 2. Reservations, from the hauls as they stand now.
            foreach (var b in buildings) { b.Board.Outgoing.Clear(); b.Board.Incoming.Clear(); }
            foreach (var w in roster)
            {
                if (!agentOf.TryGetValue(w.id, out var entity)) continue;
                var h = _em.GetComponentData<CrewHaul>(entity);
                if (h.Phase == CrewHaulPhase.None) continue;
                if (h.Phase == CrewHaulPhase.ToSource && byKey.TryGetValue(h.Source, out var src)) Bump(src.Board.Outgoing, h.Item, h.Qty);
                if (byKey.TryGetValue(h.Dest, out var dst)) Bump(dst.Board.Incoming, h.Item, h.Phase == CrewHaulPhase.ToDest ? h.Carried : h.Qty);
            }

            // 3. The board gives the idle ones their jobs.
            var boards = _boards; boards.Clear();
            foreach (var b in buildings) boards.Add(b.Board);
            var plans = CrewJobBoard.Plan(boards, idle, cfg, (ax, ay, bx, by) => Distance(label, cache, ax, ay, bx, by), hold);
            foreach (var p in plans)
            {
                if (!agentOf.TryGetValue(p.WorkerId, out var entity) || !byKey.TryGetValue(p.Source, out var src)) continue;
                var h = new CrewHaul { Phase = CrewHaulPhase.ToSource, Source = p.Source, Dest = p.Dest, Item = p.Item, Qty = p.Qty };
                var a = _em.GetComponentData<CrewAgent>(entity);
                int spot = _sync.SpotCell(p.Source);
                if (spot < 0) continue;
                int level = 1;
                foreach (var w in roster) if (w.id == p.WorkerId) { level = w.level; break; }
                GoTo(ref a, spot, cache, cfg, CrewHeat.WalkSpeed(cfg, level));
                _em.SetComponentData(entity, a);
                _em.SetComponentData(entity, h);
                foreach (var w in roster) if (w.id == p.WorkerId) Mirror(w, h);
                LastStarted++;
            }
            return LastStarted;
        }

        // ── Builders (C6b, C6c) ──────────────────────────────────────────────

        /// <summary>
        /// One tick of the builders. A builder's work is a construction site (<see cref="CrewBuild"/>) or keeping a building up
        /// (<see cref="CrewWear"/>), and its target is the building's anchor key, mirrored to <see cref="CrewWorkerSaveData.buildSite"/> (saved):
        /// <list type="bullet">
        /// <item><b>Build</b> (default): walks to the nearest site it can reach and, while it stands at the entrance and is not on strike, removes
        /// dt x its level multiplier from the site's work (several add up). With no site open it maintains, so a small crew is never stuck.</item>
        /// <item><b>Maintain</b>: walks to the lowest-condition wearing building below 90% (ties go to the nearest; two builders don't share one
        /// while another is below 90%) and repairs it at <c>crew_maintain_rate</c> x its level multiplier, up to 100, then picks again.</item>
        /// </list>
        /// A site that reaches 0 is built (its <see cref="UnderConstruction"/> goes). With nothing to do a builder goes home. The new condition is
        /// written to the building's <see cref="CrewCondition"/>.
        /// </summary>
        void TickBuilders(List<KeyValuePair<CrewWorkerSaveData, Entity>> builders, IReadOnlyList<CrewHaulBuilding> buildings, int[] label,
                          CrewFlowFieldCache cache, CrewConfig cfg, float dt, CrewStageJob stage)
        {
            _siteWork.Clear();
            var sites = _sites; sites.Clear();
            var entityOf = _entityOf; entityOf.Clear();
            var left = _left; left.Clear();
            var wearing = _wearing; wearing.Clear();
            var wearEntity = _wearEntity; wearEntity.Clear();
            var cond = _cond; cond.Clear();
            foreach (var b in buildings)
            {
                if (!_em.Exists(b.Entity)) continue;
                if (b.Board.UnderConstruction)
                {
                    if (!_em.HasComponent<UnderConstruction>(b.Entity)) continue;
                    int spot = _sync.SpotCell(b.Board.Key);
                    if (spot < 0) continue;   // boxed in: nobody can reach it
                    float wl = _em.GetComponentData<UnderConstruction>(b.Entity).WorkLeft;
                    sites.Add(new CrewSite { Key = b.Board.Key, SpotX = spot % cache.Width, SpotY = spot / cache.Width, WorkLeft = wl });
                    entityOf[b.Board.Key] = b.Entity;
                    left[b.Board.Key] = wl;
                }
                else if (b.Board.Wears)
                {
                    int spot = _sync.SpotCell(b.Board.Key);
                    if (spot < 0) continue;
                    float c = _em.HasComponent<CrewCondition>(b.Entity) ? _em.GetComponentData<CrewCondition>(b.Entity).Value : b.Board.Condition;
                    wearing.Add(new CrewWearTarget { Key = b.Board.Key, SpotX = spot % cache.Width, SpotY = spot / cache.Width, Condition = c });
                    wearEntity[b.Board.Key] = b.Entity;
                    cond[b.Board.Key] = c;
                }
            }
            bool anySite = false;
            foreach (var kv in left) if (kv.Value > 0f) { anySite = true; break; }
            // C11d: the Dyson Sphere stage is work for the Build builders too, after the construction sites and before keeping buildings up
            // (EngSim BuilderJob: AnyUnbuilt, then StageReady; the sim has no Maintain mode, so its builders all build the stage).
            int stageSpot = stage != null && stage.Open && stage.WorkLeft > 0f ? _sync.SpotCell(stage.Key) : -1;
            bool stageOpen = stageSpot >= 0;
            if (stage != null) { stage.Heading = 0; stage.Working = 0; stage.Rate = 0f; }

            var needTarget = _needTarget; needTarget.Clear();
            var takenWear = _takenWear; takenWear.Clear();   // the buildings a builder is repairing now
            foreach (var kv in builders)
            {
                var w = kv.Key; var entity = kv.Value;
                var a = _em.GetComponentData<CrewAgent>(entity);
                int site = w.buildSite;
                if (site == 0) { needTarget.Add(kv); continue; }
                // Is the target still good for this builder? A site with work left (Build only); or a worn building the builder's mode keeps up.
                bool isSite = left.TryGetValue(site, out float sl) && sl > 0f;
                bool isStage = !isSite && stageOpen && site == stage.Key;
                bool isWear = !isSite && !isStage && cond.TryGetValue(site, out float cv) && cv < CrewWear.Full;
                bool valid = isSite ? w.buildMode != CrewWear.ModeMaintain
                           : isStage ? w.buildMode != CrewWear.ModeMaintain && !anySite   // the sites come first
                           : isWear && CrewWear.Maintains(w.buildMode, anySite || stageOpen);
                if (!valid) { needTarget.Add(kv); continue; }   // built, demolished, boxed in, repaired or no longer this builder's job

                int spotCell = _sync.SpotCell(site);
                int dest = a.Target >= 0 && a.Target < cache.DestCount ? cache.DestCells[a.Target] : -1;
                if (dest != spotCell)
                {
                    GoTo(ref a, spotCell, cache, _cfg);   // the entrance moved (a building went up beside it): walk to the new one
                    _em.SetComponentData(entity, a);
                }
                else if (a.State == CrewAgentState.Confused && a.Timer >= ConfusedRetry)
                {
                    w.buildSite = 0;
                    GoHome(ref a, cache);
                    _em.SetComponentData(entity, a);
                    continue;
                }
                bool atSite = dest == spotCell && a.State == CrewAgentState.Arrived;
                if (isSite)
                {
                    var sw = _siteWork.TryGetValue(site, out var cur) ? cur : default;
                    sw.Heading++;
                    if (atSite && !w.striking) { sw.Working++; sw.Rate += CrewRules.Units(cfg, w.level); }
                    _siteWork[site] = sw;
                    float done = CrewBuild.WorkDone(cfg, w.level, dt, atSite, w.striking);
                    if (done > 0f) left[site] = CrewBuild.Apply(left[site], done);
                }
                else if (isStage)
                {
                    stage.Heading++;
                    if (atSite && !w.striking) { stage.Working++; stage.Rate += CrewRules.Units(cfg, w.level); }
                    stage.WorkLeft = CrewBuild.Apply(stage.WorkLeft, CrewBuild.WorkDone(cfg, w.level, dt, atSite, w.striking));
                }
                else
                {
                    takenWear.Add(site);
                    cond[site] = CrewWear.Repaired(cfg, cond[site], w.level, dt, atSite, w.striking);
                }
            }

            // Sites that reached 0 are built now: the component goes and the building runs as any other.
            foreach (var kv in left)   // the loop only touches entities, never `left`
            {
                int key = kv.Key;
                var e = entityOf[key];
                if (CrewBuild.IsDone(kv.Value))
                {
                    _em.RemoveComponent<UnderConstruction>(e);
                    LastBuilt++;
                    GameLogger.Info($"[Crew] the building at ({key / 10000}, {key % 10000}) is built.");
                }
                else
                {
                    var uc = _em.GetComponentData<UnderConstruction>(e);
                    if (!Mathf.Approximately(uc.WorkLeft, kv.Value)) { uc.WorkLeft = kv.Value; _em.SetComponentData(e, uc); }
                }
            }
            // Repairs go to the buildings (a building without the component yet is as new, so there is nothing to repair).
            foreach (var t in wearing)
            {
                float now = cond[t.Key];
                if (Mathf.Approximately(now, t.Condition) || !_em.HasComponent<CrewCondition>(wearEntity[t.Key])) continue;
                _em.SetComponentData(wearEntity[t.Key], new CrewCondition { Value = now });
            }

            // Builders with no (valid) target take one now: a site, or a building to keep up; or go home when there is none.
            var open = _open; open.Clear();
            foreach (var s in sites) if (!CrewBuild.IsDone(left[s.Key])) open.Add(new CrewSite { Key = s.Key, SpotX = s.SpotX, SpotY = s.SpotY, WorkLeft = left[s.Key] });
            var worn = _worn; worn.Clear();
            foreach (var t in wearing) worn.Add(new CrewWearTarget { Key = t.Key, SpotX = t.SpotX, SpotY = t.SpotY, Condition = cond[t.Key] });
            Func<int, int, int, int, int> dist = (ax, ay, bx, by) => Distance(label, cache, ax, ay, bx, by);
            foreach (var kv in needTarget)
            {
                var w = kv.Key; var entity = kv.Value;
                var a = _em.GetComponentData<CrewAgent>(entity);
                bool had = w.buildSite != 0;
                int cx = Mathf.FloorToInt(a.Position.x), cy = Mathf.FloorToInt(a.Position.y);
                int pickKey = 0, pickX = 0, pickY = 0;
                bool isSite = false, isStage = false;
                if (!CrewWear.Maintains(w.buildMode, open.Count > 0 || stageOpen))
                {
                    int idx = CrewBuild.Nearest(open, cx, cy, dist);
                    if (idx >= 0) { pickKey = open[idx].Key; pickX = open[idx].SpotX; pickY = open[idx].SpotY; isSite = true; }
                    else if (stageOpen && dist(cx, cy, stageSpot % cache.Width, stageSpot / cache.Width) != CrewJobBoard.Unreachable)
                    {
                        pickKey = stage.Key; pickX = stageSpot % cache.Width; pickY = stageSpot / cache.Width; isStage = true;
                    }
                }
                else
                {
                    int idx = CrewWear.PickTarget(worn, cx, cy, takenWear, dist, CrewWear.PickBelow(w.buildMode));   // Maintain: any wear, the lowest first
                    if (idx >= 0) { pickKey = worn[idx].Key; pickX = worn[idx].SpotX; pickY = worn[idx].SpotY; takenWear.Add(pickKey); }
                }
                if (pickKey != 0)
                {
                    w.buildSite = pickKey;
                    GoTo(ref a, pickY * cache.Width + pickX, cache, _cfg);
                    _em.SetComponentData(entity, a);
                    if (isSite)
                    {
                        var sw = _siteWork.TryGetValue(pickKey, out var cur) ? cur : default;
                        sw.Heading++;
                        _siteWork[pickKey] = sw;
                    }
                    if (isStage) stage.Heading++;
                }
                else
                {
                    w.buildSite = 0;
                    if (had) { GoHome(ref a, cache); _em.SetComponentData(entity, a); }   // nothing left to do: back to the quarters
                }
            }
        }

        /// <summary>
        /// Gives a worker's job back now (fired or retrained mid-job, or any other reason the agent must be clear): the load is
        /// handled as in <see cref="AbandonJob"/>. Does nothing for a worker without an agent or a job.
        /// </summary>
        public void Abandon(CrewWorkerSaveData w, CrewFlowFieldCache cache, IReadOnlyList<CrewHaulBuilding> buildings)
        {
            if (w == null || cache == null || !_sync.TryGetAgent(w.id, out var entity)) return;
            cache.Pending.Complete();
            var a = _em.GetComponentData<CrewAgent>(entity);
            var h = _em.GetComponentData<CrewHaul>(entity);
            if (h.Phase == CrewHaulPhase.None) return;
            var byKey = new Dictionary<int, CrewHaulBuilding>();
            foreach (var b in buildings) byKey[b.Board.Key] = b;
            AbandonJob(entity, ref a, ref h, byKey, Labels(cache), cache);
            Mirror(w, h);
        }

        // ── One active haul ──────────────────────────────────────────────────

        void Work(Entity entity, ref CrewAgent a, ref CrewHaul h, Dictionary<int, CrewHaulBuilding> byKey, int[] label, CrewFlowFieldCache cache, int level)
        {
            if (h.Phase == CrewHaulPhase.ToDest && h.Heat > 0f && _heatDt > 0f)
            {
                h.Heat = CrewHeat.Cool(h.Heat, _heatDt);   // C7: the load cools while it is carried
                _em.SetComponentData(entity, h);
            }
            int stopKey = h.Phase == CrewHaulPhase.ToSource ? h.Source : h.Dest;
            int spot = _sync.SpotCell(stopKey);
            if (!byKey.TryGetValue(stopKey, out var stop) || spot < 0)
            {
                AbandonJob(entity, ref a, ref h, byKey, label, cache);   // the stop is gone or boxed in
                return;
            }
            int dest = a.Target >= 0 && a.Target < cache.DestCount ? cache.DestCells[a.Target] : -1;
            if (dest != spot)
            {
                // The stop's work spot moved (a building went up beside it): walk to the new one.
                GoTo(ref a, spot, cache, _cfg, CrewHeat.WalkSpeed(_cfg, level));
                _em.SetComponentData(entity, a);
                return;
            }

            if (a.State == CrewAgentState.Confused && a.Timer >= ConfusedRetry)
            {
                AbandonJob(entity, ref a, ref h, byKey, label, cache);
                return;
            }
            if (a.State != CrewAgentState.Arrived) return;

            if (h.Phase == CrewHaulPhase.ToSource)
            {
                int have = stop.Board.Out.TryGetValue(h.Item, out int q0) ? q0 : 0;
                int q = Math.Min(h.Qty, have);
                if (q > 0)
                {
                    var outs = _em.GetBuffer<BuildingOutputSlot>(stop.Entity);
                    q = Math.Min(q, SlotBufferUtils.CountInOutputBuffer(outs, h.Item));   // the buffer is the truth
                    if (q > 0) SlotBufferUtils.RemoveFromOutputBuffer(outs, h.Item, q);
                }
                if (q <= 0) { Finish(entity, ref a, ref h, cache); return; }   // somebody took it: the job is void
                stop.Board.Out[h.Item] = Math.Max(0, have - q);
                h.Carried = q;
                h.Heat = CrewHeat.StartHeat(_cfg, CrewItems.IsHotEcs(h.Item), stop.Board.IsFurnace);   // C7: hot metal leaves a furnace with its heat
                h.Phase = CrewHaulPhase.ToDest;
                int toSpot = _sync.SpotCell(h.Dest);
                if (!byKey.ContainsKey(h.Dest) || toSpot < 0)
                {
                    AbandonJob(entity, ref a, ref h, byKey, label, cache);
                    return;
                }
                GoTo(ref a, toSpot, cache, _cfg, CrewHeat.WalkSpeed(_cfg, level));
                _em.SetComponentData(entity, a);
                _em.SetComponentData(entity, h);
            }
            else
            {
                if (!CrewHeat.Accepts(stop.Board.NeedsHot(h.Item), CrewItems.IsHotEcs(h.Item), h.Heat))
                {
                    RefuseCold(entity, ref a, ref h, stop, byKey, label, cache, level);   // C7: it went cold on the way
                    return;
                }
                Deliver(stop, h.Item, h.Carried);
                Finish(entity, ref a, ref h, cache);
            }
        }

        // C7: a hot-input building refuses a load that went cold. The transporter takes it on as surplus (the nearest pile with room, else the
        // dock, the C5a rule) and the need stays open (the reservation follows the haul's destination). With nowhere to put it the load goes back
        // into the source's output.
        void RefuseCold(Entity entity, ref CrewAgent a, ref CrewHaul h, CrewHaulBuilding mill, Dictionary<int, CrewHaulBuilding> byKey, int[] label, CrewFlowFieldCache cache, int level)
        {
            _refusedCold[mill.Board.Key] = RefusedCold(mill.Board.Key) + 1;
            int cx = Mathf.FloorToInt(a.Position.x), cy = Mathf.FloorToInt(a.Position.y);
            var boards = new List<CrewBoardBuilding>(byKey.Count);
            foreach (var b in byKey.Values) boards.Add(b.Board);
            var from = new CrewBoardBuilding { SpotX = cx, SpotY = cy };
            var sink = CrewJobBoard.RefusedSink(boards, from, h.Carried, (ax, ay, bx, by) => Distance(label, cache, ax, ay, bx, by));
            int sinkSpot = sink != null ? _sync.SpotCell(sink.Key) : -1;
            if (sink != null && sinkSpot >= 0 && byKey.TryGetValue(sink.Key, out var sinkBuilding) && sinkBuilding != mill)
            {
                GameLogger.Info($"[Crew] {h.Carried} x {CrewItems.Name(h.Item)} went cold on the way to ({mill.Board.Key / 10000}, {mill.Board.Key % 10000}): refused, taken to surplus.");
                h.Dest = sink.Key;
                h.Heat = 0f;
                GoTo(ref a, sinkSpot, cache, _cfg, CrewHeat.WalkSpeed(_cfg, level));
                _em.SetComponentData(entity, a);
                _em.SetComponentData(entity, h);
                return;
            }
            if (byKey.TryGetValue(h.Source, out var src) && _em.HasBuffer<BuildingOutputSlot>(src.Entity))
            {
                SlotBufferUtils.AddToOutputBuffer(_em.GetBuffer<BuildingOutputSlot>(src.Entity), h.Item, h.Carried);
                src.Board.Out[h.Item] = (src.Board.Out.TryGetValue(h.Item, out int q) ? q : 0) + h.Carried;
            }
            else GameLogger.Warning($"[Crew] a cold load of {h.Carried} x item {h.Item} was lost: nothing could take it.");
            Finish(entity, ref a, ref h, cache);
        }

        // Puts items into a building: a storage pile's output buffer (its stock, which is a source again), the dock's intake, or a
        // consumer's input buffer (and the Demon's, where one still stands).
        void Deliver(CrewHaulBuilding b, int item, int qty)
        {
            if (qty <= 0) return;
            if (b.Board.IsLab)
            {
                // The lab keeps nothing: the goods go into the research's delivery progress, as a Demon batch does for a pack. What the
                // research no longer needs (it started meanwhile) is not kept, as for a pack.
                long counted = LabDrop != null ? LabDrop(item, qty) : 0;
                if (counted < qty) GameLogger.Info($"[Crew] the lab took {counted} of {qty} x item {item}: the rest is not needed.");
                return;
            }
            if (b.Board.IsSite)
            {
                // The megastructure site holds the stage's parts in the save, not in a buffer (see CrewMegasiteSaveData).
                if (SiteDrop != null) SiteDrop(item, qty);
                else GameLogger.Warning($"[Crew] {qty} x item {item} was delivered to the megastructure site with nothing to keep it.");
                return;
            }
            if (b.Board.IsPile)
            {
                SlotBufferUtils.AddToOutputBuffer(_em.GetBuffer<BuildingOutputSlot>(b.Entity), item, qty);
                b.Board.Out[item] = (b.Board.Out.TryGetValue(item, out int have) ? have : 0) + qty;
                return;
            }
            SlotBufferUtils.AddToInputBuffer(_em.GetBuffer<BuildingInputSlot>(b.Entity), item, qty);
            if (b.Board.IsDock) b.Board.DockStock[item] = (b.Board.DockStock.TryGetValue(item, out int d) ? d : 0) + qty;
            foreach (var inp in b.Board.Inputs) if (inp.Item == item) inp.Have += qty;
        }

        // Job done: clear it and send the transporter home.
        void Finish(Entity entity, ref CrewAgent a, ref CrewHaul h, CrewFlowFieldCache cache)
        {
            h = default;
            _em.SetComponentData(entity, h);
            GoHome(ref a, cache);
            _em.SetComponentData(entity, a);
        }

        /// <summary>
        /// The job goes back to the board. A cart that was already loaded is emptied at the destination if the transporter can
        /// still walk there, else back into the source's output buffer; if neither building is left the load is lost.
        /// </summary>
        void AbandonJob(Entity entity, ref CrewAgent a, ref CrewHaul h, Dictionary<int, CrewHaulBuilding> byKey, int[] label, CrewFlowFieldCache cache)
        {
            if (h.Phase == CrewHaulPhase.ToDest && h.Carried > 0)
            {
                int cx = Mathf.FloorToInt(a.Position.x), cy = Mathf.FloorToInt(a.Position.y);
                int destSpot = _sync.SpotCell(h.Dest);
                bool destReachable = byKey.TryGetValue(h.Dest, out var dst) && destSpot >= 0
                                     && Distance(label, cache, cx, cy, destSpot % cache.Width, destSpot / cache.Width) != CrewJobBoard.Unreachable
                                     && CrewHeat.Accepts(dst.Board.NeedsHot(h.Item), CrewItems.IsHotEcs(h.Item), h.Heat);   // C7: a cold load is not left at a hot-input building
                if (destReachable) Deliver(dst, h.Item, h.Carried);
                else if (byKey.TryGetValue(h.Source, out var src) && _em.HasBuffer<BuildingOutputSlot>(src.Entity))
                {
                    SlotBufferUtils.AddToOutputBuffer(_em.GetBuffer<BuildingOutputSlot>(src.Entity), h.Item, h.Carried);
                    src.Board.Out[h.Item] = (src.Board.Out.TryGetValue(h.Item, out int q) ? q : 0) + h.Carried;
                }
                else GameLogger.Warning($"[Crew] a transporter's load of {h.Carried} x item {h.Item} was lost: its source and destination are gone.");
            }
            Finish(entity, ref a, ref h, cache);
        }

        // ── Helpers ──────────────────────────────────────────────────────────

        static void Bump(Dictionary<int, int> d, int item, int qty) => d[item] = (d.TryGetValue(item, out int v) ? v : 0) + qty;

        // Points the agent at a cell and starts it walking (the destination slot is shared by everyone heading there).
        static void GoTo(ref CrewAgent a, int cell, CrewFlowFieldCache cache, CrewConfig cfg, float speed = -1f)
        {
            a.Target = cache.GetOrAddDestination(cell % cache.Width, cell / cache.Width);
            a.State = CrewAgentState.Walking;
            a.Timer = 0f;
            a.Speed = speed >= 0f ? speed : cfg.HaulSpeed;
        }

        void GoHome(ref CrewAgent a, CrewFlowFieldCache cache)
        {
            var from = new Vector2Int(Mathf.FloorToInt(a.Position.x), Mathf.FloorToInt(a.Position.y));
            if (!_sync.TryHome(from, out int home)) return;
            a.Target = cache.GetOrAddDestination(home % cache.Width, home / cache.Width);
            a.State = CrewAgentState.Walking;
            a.Timer = 0f;
        }

        // The save mirror of a transporter's job.
        static void Mirror(CrewWorkerSaveData w, CrewHaul h)
        {
            w.haulPhase   = h.Phase;
            w.haulSource  = h.Phase == CrewHaulPhase.None ? 0 : h.Source;
            w.haulDest    = h.Phase == CrewHaulPhase.None ? 0 : h.Dest;
            w.haulItem    = h.Phase == CrewHaulPhase.None ? "" : CrewItems.Name(h.Item);
            w.haulQty     = h.Phase == CrewHaulPhase.None ? 0 : h.Qty;
            w.haulCarried = h.Phase == CrewHaulPhase.None ? 0 : h.Carried;
            w.haulHeat    = h.Phase == CrewHaulPhase.ToDest ? h.Heat : 0f;
        }

        // ── Reachability ─────────────────────────────────────────────────────

        /// <summary>
        /// Labels the walkable cells by connected region (4-neighbour; with the no-corner-cutting rule that is exactly the set of
        /// cells a worker can walk between). -1 = blocked. Two cells are reachable from each other when their labels match.
        /// </summary>
        public static int[] Components(CrewFlowFieldCache cache)
        {
            int w = cache.Width, h = cache.Height;
            var label = new int[w * h];
            for (int i = 0; i < label.Length; i++) label[i] = cache.Blocked[i] != 0 ? -1 : 0;
            int next = 0;
            var stack = new Stack<int>();
            for (int i = 0; i < label.Length; i++)
            {
                if (label[i] != 0) continue;
                next++;
                label[i] = next;
                stack.Push(i);
                while (stack.Count > 0)
                {
                    int c = stack.Pop(), x = c % w, y = c / w;
                    if (x > 0     && label[c - 1] == 0) { label[c - 1] = next; stack.Push(c - 1); }
                    if (x < w - 1 && label[c + 1] == 0) { label[c + 1] = next; stack.Push(c + 1); }
                    if (y > 0     && label[c - w] == 0) { label[c - w] = next; stack.Push(c - w); }
                    if (y < h - 1 && label[c + w] == 0) { label[c + w] = next; stack.Push(c + w); }
                }
            }
            return label;
        }

        /// <summary>Manhattan distance when the cells are connected, else <see cref="CrewJobBoard.Unreachable"/>.</summary>
        public static int Distance(int[] label, CrewFlowFieldCache cache, int ax, int ay, int bx, int by)
        {
            if (!cache.InBounds(ax, ay) || !cache.InBounds(bx, by)) return CrewJobBoard.Unreachable;
            int la = label[ay * cache.Width + ax], lb = label[by * cache.Width + bx];
            return la > 0 && la == lb ? CrewJobBoard.Manhattan(ax, ay, bx, by) : CrewJobBoard.Unreachable;
        }
    }
}
