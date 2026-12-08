using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The crew world's workers, payroll and strikes (C2c; docs/agents/tasks/crew-c2c-workers-payroll.md). The roster
    /// lives in <c>save.currentRun.crew</c> (so a prestige, which rebuilds the run, empties it); the rules are in
    /// <see cref="CrewRules"/>. This service wraps them with the money wallet, the placed buildings and the factory clock:
    /// <list type="bullet">
    /// <item>Live only while the crew world is the live world (<see cref="MoneyWallet.IsLive(EntityManager)"/>), and only
    /// once the save has been applied to ECS (a payday against unloaded money would strike everyone). Offline and in
    /// other worlds there is no payday and no production (C9 adds the snapshot).</item>
    /// <item>Pays every <c>crew_payday_seconds</c> of factory time (<see cref="FactoryClock"/>, as production does).</item>
    /// <item>Writes <see cref="CrewStaff"/> on crew-world buildings (a few times a second and after every change):
    /// ProductionSystem and CollectorSystem read it.</item>
    /// </list>
    /// Self-bootstrapped like <see cref="WorldService"/>: no scene wiring, nothing to lose in a scene refactor.
    /// </summary>
    public class CrewService : SingletonMonoBehaviour<CrewService>
    {
        protected override bool PersistAcrossScenes => true;

        public const string QuartersId = "crew_quarters";
        const float RefreshInterval = 0.25f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (Instance != null) return;
            new GameObject(nameof(CrewService)).AddComponent<CrewService>();
        }

        /// <summary>Fired after the roster changes (hire, fire, promote, post, strike, payday).</summary>
        public event Action OnRosterChanged;

        World        _world;
        EntityQuery  _moneyQuery, _clockQuery, _buildingQuery, _staffQuery;
        float        _refreshIn;

        Dictionary<int, BuildingSO> _buildingsByType;
        Dictionary<int, RecipeSO>   _recipesById;

        // ── State ────────────────────────────────────────────────────────────

        static CurrentRunData Run => SaveManager.Instance?.Current?.currentRun;

        public CrewConfig Config => CrewConfig.Current;

        /// <summary>The hired workers (empty when there is no save).</summary>
        public IReadOnlyList<CrewWorkerSaveData> Roster => (IReadOnlyList<CrewWorkerSaveData>)Run?.crew ?? Array.Empty<CrewWorkerSaveData>();

        public double Payroll => CrewRules.Payroll(Config, Roster);

        /// <summary>Seconds of factory time to the next payday.</summary>
        public float SecondsToPayday => Mathf.Max(0f, Config.PaydaySeconds - (Run?.paydayTimer ?? 0f));

        public int Beds => CrewRules.Beds(Config, QuartersCount());

        /// <summary>The money held (0 when the crew world is not live).</summary>
        public double Money => EnsureWorld() && MoneyWallet.IsLive(_moneyQuery) ? MoneyWallet.Balance(_moneyQuery) : 0d;

        public bool IsLive => EnsureWorld() && MoneyWallet.IsLive(_moneyQuery) && Run != null;

        // ── Actions ──────────────────────────────────────────────────────────

        public CrewResult Hire(string role, out CrewWorkerSaveData worker)
        {
            worker = null;
            if (!IsLive) return CrewResult.NotLive;
            var r = CrewRules.Hire(Config, Run, QuartersCount(), MoneyWallet.Balance(_moneyQuery), role, out worker);
            if (r == CrewResult.Ok) Changed();
            return r;
        }

        public CrewResult Fire(int id)
        {
            if (!IsLive) return CrewResult.NotLive;
            var r = CrewRules.Fire(Run, id);
            if (r == CrewResult.Ok) Changed();
            return r;
        }

        /// <summary>Raises a worker one level for the fee (<see cref="CrewRules.PromotionFee"/>), charged through the wallet.</summary>
        public CrewResult Promote(int id)
        {
            if (!IsLive) return CrewResult.NotLive;
            var cfg = Config;
            var why = CrewRules.CanPromote(cfg, Run.crew, id, MoneyWallet.Balance(_moneyQuery));
            if (why != CrewResult.Ok) return why;
            var w = CrewRules.Find(Run.crew, id);
            if (!MoneyWallet.TrySpend(_moneyQuery, CrewRules.PromotionFee(cfg, w.role, w.level))) return CrewResult.NotEnoughMoney;
            CrewRules.ApplyPromotion(Run, id);
            Changed();
            return CrewResult.Ok;
        }

        /// <summary>Posts a worker on the building whose footprint covers cell (x, y).</summary>
        public CrewResult AssignAt(int id, int x, int y)
        {
            if (!IsLive) return CrewResult.NotLive;
            return TryFindBuilding(x, y, out var found) ? Assign(id, found.PosKey) : CrewResult.NoBuilding;
        }

        /// <summary>Posts a worker on the building anchored at <paramref name="posKey"/> (x * 10000 + y).</summary>
        public CrewResult Assign(int id, int posKey)
        {
            if (!IsLive) return CrewResult.NotLive;
            if (!TryFindBuilding(posKey / 10000, posKey % 10000, out var found) || found.PosKey != posKey) return CrewResult.NoBuilding;
            var r = CrewRules.Assign(Config, Run, id, posKey, found.Role);
            if (r == CrewResult.Ok) Changed();
            return r;
        }

        public CrewResult Unassign(int id)
        {
            if (!IsLive) return CrewResult.NotLive;
            var r = CrewRules.Unassign(Run, id);
            if (r == CrewResult.Ok) Changed();
            return r;
        }

        public CrewResult Retrain(int id, string role)
        {
            if (!IsLive) return CrewResult.NotLive;
            var r = CrewRules.Retrain(Config, Run, id, role);
            if (r == CrewResult.Ok) Changed();
            return r;
        }

        /// <summary>Settles a payday now (dev console), whatever the timer says. Returns the result; the timer is untouched.</summary>
        public bool ForcePayday(out PaydayResult result)
        {
            result = default;
            if (!IsLive) return false;
            double money = MoneyWallet.Balance(_moneyQuery);
            double before = money;
            result = CrewRules.ApplyPayday(Config, Run.crew, ref money);
            Charge(before - money);
            LogPayday(result);
            Changed();
            return true;
        }

        /// <summary>
        /// A building is being demolished: its workers lose their post. Called by DeconstructController before the entity
        /// goes (and so for building edit mode's Remove too).
        /// </summary>
        public void OnBuildingRemoved(int anchorX, int anchorY)
        {
            var run = Run;
            if (run == null) return;
            if (CrewRules.DropPosts(run, CrewRules.PosKey(anchorX, anchorY)) > 0) Changed(refresh: false);
        }

        /// <summary>True when demolishing one crew quarters still leaves a bed for every worker (the demolish is refused otherwise).</summary>
        public bool CanRemoveQuarters() =>
            CrewRules.CanRemoveQuarters(Config, QuartersCount(), Roster.Count);

        // ── Buildings ────────────────────────────────────────────────────────

        public struct FoundBuilding
        {
            public Entity Entity;
            public int    PosKey;
            public string Role;     // the role it needs now (null = no jobs)
        }

        /// <summary>Finds the crew building whose footprint covers cell (x, y).</summary>
        public bool TryFindBuilding(int x, int y, out FoundBuilding found)
        {
            found = default;
            if (!EnsureWorld()) return false;
            var em = _world.EntityManager;
            using var entities = _buildingQuery.ToEntityArray(Allocator.Temp);
            foreach (var e in entities)
            {
                var pos = em.GetComponentData<GridPosition>(e).Cell;
                int w = 1, h = 1;
                if (em.HasComponent<BuildingFootprint>(e))
                {
                    var fp = em.GetComponentData<BuildingFootprint>(e);
                    w = fp.Width; h = fp.Height;
                }
                if (x < pos.x || x >= pos.x + w || y < pos.y || y >= pos.y + h) continue;
                var so = BuildingOf(em.GetComponentData<BuildingData>(e).BuildingType);
                if (so == null || !IsCrewBuilding(so)) return false;
                found = new FoundBuilding { Entity = e, PosKey = CrewRules.PosKey(pos.x, pos.y), Role = RoleOf(em, e) };
                return true;
            }
            return false;
        }

        /// <summary>How many crew quarters are placed (each adds beds).</summary>
        public int QuartersCount()
        {
            if (!EnsureWorld()) return 0;
            var em = _world.EntityManager;
            int n = 0;
            using var entities = _buildingQuery.ToEntityArray(Allocator.Temp);
            foreach (var e in entities)
            {
                var so = BuildingOf(em.GetComponentData<BuildingData>(e).BuildingType);
                if (so != null && so.id == QuartersId) n++;
            }
            return n;
        }

        static bool IsCrewBuilding(BuildingSO so) => so != null && so.world == WorldGate.Engineering;

        /// <summary>The role the building needs now: its recipe's crew role (harvester recipes are miners', the forge's by recipe).</summary>
        string RoleOf(EntityManager em, Entity e)
        {
            if (!em.HasComponent<RecipeProcessData>(e)) return null;
            int id = em.GetComponentData<RecipeProcessData>(e).RecipeID;
            if (id < 0) return null;
            _recipesById ??= BuildRecipes();
            return _recipesById.TryGetValue(id, out var r) && !string.IsNullOrEmpty(r.crewRole) ? r.crewRole : null;
        }

        BuildingSO BuildingOf(int buildingType)
        {
            if (_buildingsByType == null)
            {
                _buildingsByType = new Dictionary<int, BuildingSO>();
                var db = Resources.Load<BuildingDatabaseSO>("BuildingDatabase");
                if (db?.allBuildings != null)
                    foreach (var b in db.allBuildings) if (b != null) _buildingsByType[b.buildingId] = b;
            }
            return _buildingsByType.TryGetValue(buildingType, out var so) ? so : null;
        }

        static Dictionary<int, RecipeSO> BuildRecipes()
        {
            var map = new Dictionary<int, RecipeSO>();
            var db = Resources.Load<RecipeDatabaseSO>("RecipeDatabase");
            if (db?.allRecipes != null)
                foreach (var r in db.allRecipes) if (r != null) map[r.recipeId] = r;
            return map;
        }

        // ── Tick ─────────────────────────────────────────────────────────────

        void Update()
        {
            if (Instance != this || !EnsureWorld()) return;
            var run = Run;
            bool live = run != null && MoneyWallet.IsLive(_moneyQuery);
            if (!live)
            {
                // Outside the crew world no building may carry a staffing multiplier.
                if (!_staffQuery.IsEmpty) _world.EntityManager.RemoveComponent<CrewStaff>(_staffQuery);
                return;
            }
            var bridge = ECSLoadBridge.Instance;
            if (bridge == null || !bridge.SaveApplied) return;   // money isn't loaded yet: a payday now would strike everyone

            float clock = _clockQuery.IsEmpty ? 1f : FactoryClock.Sanitize(_clockQuery.GetSingleton<FactoryClock>().Rate);
            double money = MoneyWallet.Balance(_moneyQuery);
            double before = money;
            int paydays = CrewRules.Tick(Config, run, Time.deltaTime * clock, ref money, out var last);
            if (paydays > 0)
            {
                Charge(before - money);
                LogPayday(last);
                Changed();
            }

            _refreshIn -= Time.unscaledDeltaTime;
            if (_refreshIn <= 0f) RefreshStaff();
        }

        void Charge(double paid)
        {
            if (paid > 0d) MoneyWallet.TrySpend(_moneyQuery, paid);
        }

        static void LogPayday(PaydayResult r) =>
            GameLogger.Info($"[Crew] payday: paid ${r.Paid:0.##} of ${r.Payroll:0.##}, {r.Strikers.Count} on strike.");

        void Changed(bool refresh = true)
        {
            if (refresh) RefreshStaff();
            OnRosterChanged?.Invoke();
        }

        /// <summary>
        /// Writes <see cref="CrewStaff"/> on every crew-world building that runs a recipe or harvests: the sum of the work
        /// units of its non-striking workers of the role it needs (0 = it does not run).
        /// </summary>
        public void RefreshStaff()
        {
            _refreshIn = RefreshInterval;
            var run = Run;
            if (run == null || !EnsureWorld() || !MoneyWallet.IsLive(_moneyQuery)) return;
            var cfg = Config;
            var em = _world.EntityManager;
            using var entities = _buildingQuery.ToEntityArray(Allocator.Temp);
            var onBuilding = new List<CrewWorkerSaveData>();
            foreach (var e in entities)
            {
                if (!em.HasComponent<RecipeProcessData>(e) && !em.HasComponent<CollectorData>(e)) continue;
                var so = BuildingOf(em.GetComponentData<BuildingData>(e).BuildingType);
                if (!IsCrewBuilding(so)) continue;
                var cell = em.GetComponentData<GridPosition>(e).Cell;
                int key = CrewRules.PosKey(cell.x, cell.y);
                onBuilding.Clear();
                foreach (var w in run.crew) if (w.postPosKey == key) onBuilding.Add(w);
                float mult = CrewRules.WorkUnits(cfg, onBuilding, RoleOf(em, e));
                if (em.HasComponent<CrewStaff>(e))
                {
                    if (!Mathf.Approximately(em.GetComponentData<CrewStaff>(e).WorkMult, mult))
                        em.SetComponentData(e, new CrewStaff { WorkMult = mult });
                }
                else em.AddComponentData(e, new CrewStaff { WorkMult = mult });
            }
        }

        bool EnsureWorld()
        {
            var w = World.DefaultGameObjectInjectionWorld;
            if (w == null || !w.IsCreated) return false;
            if (w == _world) return true;
            _world = w;
            var em = w.EntityManager;
            _moneyQuery    = MoneyWallet.CreateQuery(em);
            _clockQuery    = em.CreateEntityQuery(ComponentType.ReadOnly<FactoryClock>());
            _buildingQuery = em.CreateEntityQuery(ComponentType.ReadOnly<BuildingData>(), ComponentType.ReadOnly<GridPosition>());
            _staffQuery    = em.CreateEntityQuery(ComponentType.ReadOnly<CrewStaff>());
            return true;
        }
    }
}
