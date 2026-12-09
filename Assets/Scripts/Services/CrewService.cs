using System;
using System.Collections.Generic;
using Unity.Collections;
using MobileIdleBuilder.Crew;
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
    /// ProductionSystem and CollectorSystem read it. Since C4a a worker counts only while its agent stands at its post.</item>
    /// <item>C4a: owns the map side of the crew. While the crew world is live and the save is applied it creates
    /// <see cref="CrewNavHost"/> (flow-field cache + <c>CrewNav</c> singleton), the <see cref="CrewAgentSync"/> (one agent per
    /// worker) and the <see cref="CrewAgentRenderer"/>; it destroys them when another world goes live.</item>
    /// </list>
    /// Self-bootstrapped like <see cref="WorldService"/>: no scene wiring, nothing to lose in a scene refactor.
    /// </summary>
    public class CrewService : SingletonMonoBehaviour<CrewService>
    {
        protected override bool PersistAcrossScenes => true;

        public const string QuartersId = "crew_quarters";
        public const string DockId = "truck_dock";      // C5a: the base building trucks load at
        public const string PileId = "storage_pile";    // C5a: holds 100 items in any mix
        public const string LabId = "crew_lab";         // C5b: the base building research goods are hauled to
        const float RefreshInterval = 0.25f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (Instance != null) return;
            new GameObject(nameof(CrewService)).AddComponent<CrewService>();
        }

        /// <summary>Fired after the roster changes (hire, fire, promote, post, strike, payday).</summary>
        public event Action OnRosterChanged;

        /// <summary>Fired at each payday the timer settles (not a forced one), with what it did. The payday wheel flashes on a short one.</summary>
        public event Action<PaydayResult> OnPayday;

        /// <summary>Money earned per payday window against the payroll paid (C2d); in memory, run-scoped.</summary>
        public CrewLedger Ledger { get; } = new CrewLedger();
        CurrentRunData _ledgerRun;

        World        _world;
        EntityQuery  _moneyQuery, _clockQuery, _buildingQuery, _staffQuery;
        float        _refreshIn;

        // C4a: workers on the map.
        CrewAgentSync _sync;
        CrewHauler    _hauler;     // C4b: transporters carry every item; ticks a few times a second on the main thread
        float         _haulIn;
        const float   HaulInterval = 0.25f;
        float         _truckAcc;                 // C5a: factory seconds not yet given to the trucks (they tick a few times a second)
        const float   TruckInterval = 0.25f;
        CrewRng       _rng;                      // C5a: the order RNG, loaded from and saved to currentRun.crewTruckRng around each step
        readonly HashSet<int> _arrived = new HashSet<int>();
        int  _rosterStamp, _syncedVersion = -1;
        bool _entering;           // the next agent sync is the first in this world: posted workers spawn at their post
        float _navRetryIn;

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

        /// <summary>Net income per minute: (earned - payroll) averaged over the last 5 paydays. See <see cref="HasNetIncome"/>.</summary>
        public double NetIncomePerMinute => Ledger.NetPerMinute(Config.PaydaySeconds);

        /// <summary>False until the first payday has been recorded.</summary>
        public bool HasNetIncome => Ledger.Paydays > 0;

        /// <summary>How many workers are on strike now.</summary>
        public int StrikerCount
        {
            get
            {
                int n = 0;
                foreach (var w in Roster) if (w.striking) n++;
                return n;
            }
        }

        /// <summary>The money held (0 when the crew world is not live).</summary>
        public double Money => EnsureWorld() && MoneyWallet.IsLive(_moneyQuery) ? MoneyWallet.Balance(_moneyQuery) : 0d;

        public bool IsLive => EnsureWorld() && MoneyWallet.IsLive(_moneyQuery) && Run != null;

        // ── Actions ──────────────────────────────────────────────────────────

        /// <summary>True while the crew world's map navigation is up (workers are agents; a worker counts only at its post).</summary>
        public bool WorkersOnMap => _sync != null && CrewNavHost.IsActive;

        public CrewResult Hire(string role, out CrewWorkerSaveData worker)
        {
            worker = null;
            if (!IsLive) return CrewResult.NotLive;
            var r = CrewRules.Hire(Config, Run, QuartersCount(), MoneyWallet.Balance(_moneyQuery), role, out worker);
            if (r == CrewResult.Ok) Changed();
            return r;
        }

        /// <summary>
        /// Hire into a slot (C2d): hires a worker of <paramref name="role"/> and posts it on the building anchored at
        /// <paramref name="posKey"/> in one step (<see cref="CrewRules.HireInto"/>). Refused with nothing changed when the
        /// building needs another role, its slots are full or the hire is refused.
        /// </summary>
        public CrewResult HireInto(string role, int posKey, out CrewWorkerSaveData worker)
        {
            worker = null;
            if (!IsLive) return CrewResult.NotLive;
            if (!TryFindBuilding(posKey / 10000, posKey % 10000, out var found) || found.PosKey != posKey) return CrewResult.NoBuilding;
            var r = CrewRules.HireInto(Config, Run, QuartersCount(), MoneyWallet.Balance(_moneyQuery), role, posKey, found.Role, out worker, SlotsFor(posKey));
            if (r == CrewResult.Ok) Changed();
            return r;
        }

        /// <summary>The reason a plain hire of <paramref name="role"/> would be refused now (Ok = it would work).</summary>
        public CrewResult CanHire(string role) =>
            !IsLive ? CrewResult.NotLive : CrewRules.CanHire(Config, Roster, QuartersCount(), MoneyWallet.Balance(_moneyQuery), role);

        /// <summary>The reason a promotion would be refused now (Ok = it would work).</summary>
        public CrewResult CanPromote(int id) =>
            !IsLive ? CrewResult.NotLive : CrewRules.CanPromote(Config, Roster, id, MoneyWallet.Balance(_moneyQuery));

        /// <summary>The reason a hire into this building's slot would be refused now (Ok = it would work), for the greyed button.</summary>
        public CrewResult CanHireInto(string role, int posKey)
        {
            if (!IsLive) return CrewResult.NotLive;
            if (!TryFindBuilding(posKey / 10000, posKey % 10000, out var found) || found.PosKey != posKey) return CrewResult.NoBuilding;
            if (string.IsNullOrEmpty(found.Role) || role != found.Role) return CrewResult.WrongRole;
            if (CrewRules.SlotsUsed(Roster, posKey) >= SlotsFor(posKey)) return CrewResult.SlotsFull;
            return CrewRules.CanHire(Config, Roster, QuartersCount(), MoneyWallet.Balance(_moneyQuery), role);
        }

        /// <summary>
        /// Job slots of the crew building anchored at <paramref name="posKey"/>: <c>crew_slots_per_building</c>, except the truck dock
        /// (C5a), which has 2 per bay (<see cref="CrewTrucks.LoaderSlots"/>), so it opens more slots as loaders open more bays.
        /// </summary>
        public int SlotsFor(int posKey)
        {
            var cfg = Config;
            return BuildingIdAt(posKey) == DockId ? CrewTrucks.LoaderSlots(cfg, CrewTrucks.LoadersAt(Roster, posKey)) : cfg.SlotsPerBuilding;
        }

        /// <summary>The id (<c>BuildingSO.id</c>) of the building anchored at <paramref name="posKey"/>, or null when there is none.</summary>
        public string BuildingIdAt(int posKey)
        {
            if (!TryFindBuilding(posKey / 10000, posKey % 10000, out var found) || found.PosKey != posKey) return null;
            return BuildingOf(_world.EntityManager.GetComponentData<BuildingData>(found.Entity).BuildingType)?.id;
        }

        /// <summary>The display name of the crew building anchored at <paramref name="posKey"/>, or null when there is none.</summary>
        public string BuildingNameAt(int posKey)
        {
            if (!TryFindBuilding(posKey / 10000, posKey % 10000, out var found)) return null;
            var so = BuildingOf(_world.EntityManager.GetComponentData<BuildingData>(found.Entity).BuildingType);
            return so != null ? so.DisplayName : null;
        }

        public CrewResult Fire(int id)
        {
            if (!IsLive) return CrewResult.NotLive;
            AbandonHaul(id);   // a transporter fired mid-job puts its load back first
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
            var r = CrewRules.Assign(Config, Run, id, posKey, found.Role, SlotsFor(posKey));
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
            if (role != CrewRules.Transporter) AbandonHaul(id);   // out of the transporters: gives its job back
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
            int key = CrewRules.PosKey(anchorX, anchorY);
            bool dropped = CrewRules.DropPosts(run, key) > 0;
            dropped |= CrewPriorities.Remove(run, key);   // C4c: its hauling priority goes with it
            if (dropped) Changed(refresh: false);
        }

        /// <summary>
        /// A building was moved (C4c): its hauling priority follows it to the new anchor. (Workers' posts are not moved here: a move
        /// has never carried them.) Called by BuildingPlacer.MoveBuilding.
        /// </summary>
        public void OnBuildingMoved(int oldX, int oldY, int newX, int newY)
        {
            var run = Run;
            if (run == null) return;
            int oldKey = CrewRules.PosKey(oldX, oldY), newKey = CrewRules.PosKey(newX, newY);
            bool prio = CrewPriorities.Move(run, oldKey, newKey);
            int posts = CrewRules.MovePosts(run.crew, oldKey, newKey);   // the crew follows the building (Opus review)
            if (posts > 0) Changed();
            else if (prio) Changed(refresh: false);
        }

        // ── Hauling priority (C4c) ───────────────────────────────────────────

        /// <summary>The hauling priority of the building anchored at <paramref name="posKey"/> (Normal when none was set).</summary>
        public CrewPriority GetPriority(int posKey) => CrewPriorities.Get(Run, posKey);

        /// <summary>
        /// Sets a crew building's hauling priority. Refused (false) for anything that is not a crew building anchored at
        /// <paramref name="posKey"/>: the Demon and the crew quarters are always Normal. Normal clears the entry.
        /// </summary>
        public bool SetPriority(int posKey, CrewPriority p)
        {
            var run = Run;
            if (run == null || !IsLive) return false;
            if (!TryFindBuilding(posKey / 10000, posKey % 10000, out var found) || found.PosKey != posKey) return false;
            if (IsQuarters(found) || IdOf(found) == DockId || IdOf(found) == LabId) return false;   // the dock and the lab, like the Demon before it, are always Normal
            if (CrewPriorities.Set(run, posKey, p)) Changed(refresh: false);
            return true;
        }

        string IdOf(FoundBuilding found) => BuildingOf(_world.EntityManager.GetComponentData<BuildingData>(found.Entity).BuildingType)?.id;

        bool IsQuarters(FoundBuilding found)
        {
            var so = BuildingOf(_world.EntityManager.GetComponentData<BuildingData>(found.Entity).BuildingType);
            return so != null && so.id == QuartersId;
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
            var own = BuildingOf(em.GetComponentData<BuildingData>(e).BuildingType);
            if (own != null && !string.IsNullOrEmpty(own.crewRole)) return own.crewRole;   // C5a: the dock has no recipe; its site role is loader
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
                Ledger.Reset();
                _ledgerRun = null;
                DestroyNav();
                // Outside the crew world no building may carry a staffing multiplier.
                if (!_staffQuery.IsEmpty) _world.EntityManager.RemoveComponent<CrewStaff>(_staffQuery);
                return;
            }
            var bridge = ECSLoadBridge.Instance;
            if (bridge == null || !bridge.SaveApplied) return;   // money isn't loaded yet: a payday now would strike everyone

            EnsureNav();
            if (CrewNavHost.IsActive) { PollBuildArea(); SyncAgents(false); TickHauling(); }

            float clock = _clockQuery.IsEmpty ? 1f : FactoryClock.Sanitize(_clockQuery.GetSingleton<FactoryClock>().Rate);
            TickTrucks(Time.deltaTime * clock, run);
            double money = MoneyWallet.Balance(_moneyQuery);
            double before = money;
            if (!ReferenceEquals(_ledgerRun, run)) { Ledger.Reset(); _ledgerRun = run; }
            Ledger.Observe(_moneyQuery.GetSingleton<CrewMoney>().Lifetime);
            int paydays = CrewRules.Tick(Config, run, Time.deltaTime * clock, ref money, out var last);
            if (paydays > 0)
            {
                Charge(before - money);
                LogPayday(last);
                // One window per payday; a catch-up of several (a long frame) puts what was earned in the first.
                for (int i = 0; i < paydays; i++) Ledger.ClosePayday(last.Paid);
                Changed();
                OnPayday?.Invoke(last);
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
            if (refresh) { SyncAgents(true); RefreshStaff(); }
            OnRosterChanged?.Invoke();
        }

        // ── Workers on the map (C4a) ─────────────────────────────────────────

        /// <summary>Where the crew world's map navigation is created: here, once the world is live and the save applied.</summary>
        void EnsureNav()
        {
            if (CrewNavHost.IsActive) return;
            _navRetryIn -= Time.unscaledDeltaTime;
            if (_navRetryIn > 0f) return;
            _navRetryIn = 1f;
            var grid = FindAnyObjectByType<GridRenderer>();
            if (grid == null) return;   // no map yet: the C2c rule (every posted worker counts) holds until there is one
            string world = WorldGate.ActiveWorldId();
            var rs = ResearchService.Instance;
            bool applies = rs != null ? rs.HasBuildAreaLine(world) : BuildAreaRules.AppliesTo(world);
            int rings = rs != null ? rs.BuildAreaRingsIn(world) : 0;
            var em = _world.EntityManager;
            if (!CrewNavHost.Create(em, grid.Width, grid.Height, applies, rings)) return;
            CrewNavHost.Resync(em);
            _sync = new CrewAgentSync(em);
            _hauler = new CrewHauler(em, _sync) { LabDrop = DropAtLab };
            _haulIn = 0f;
            _entering = true;
            _syncedVersion = -1;
            if (GetComponent<CrewAgentRenderer>() == null) gameObject.AddComponent<CrewAgentRenderer>();
            GameLogger.Info($"[Crew] map navigation up: {grid.Width}x{grid.Height}.");
        }

        /// <summary>Where the crew world's navigation is destroyed: when another world goes live, the world is replaced, or this service goes.</summary>
        void DestroyNav(bool worldGone = false)
        {
            if (_sync != null)
            {
                if (!worldGone) _sync.DestroyAll();
                _sync = null;
            }
            _hauler = null;
            if (CrewNavHost.IsActive) CrewNavHost.Destroy();
            _syncedVersion = -1;
            _rosterStamp = 0;
        }

        // The Grid Expansion area (research, a load, a prestige) is polled like GridRenderer does: two compares a frame.
        void PollBuildArea()
        {
            string world = WorldGate.ActiveWorldId();
            var rs = ResearchService.Instance;
            bool applies = rs != null ? rs.HasBuildAreaLine(world) : BuildAreaRules.AppliesTo(world);
            int rings = rs != null ? rs.BuildAreaRingsIn(world) : 0;
            CrewNavHost.SetBuildArea(applies, rings);
        }

        static int RosterStamp(IReadOnlyList<CrewWorkerSaveData> roster)
        {
            unchecked
            {
                int h = roster.Count;
                foreach (var w in roster)
                {
                    h = h * 31 + w.id;
                    h = h * 31 + w.postPosKey;
                    h = h * 31 + (w.role?.GetHashCode() ?? 0);
                    h = h * 31 + w.level;
                    h = h * 31 + (w.striking ? 1 : 0);
                }
                return h;
            }
        }

        /// <summary>
        /// Brings the agents in line with the roster and the map. Runs when the roster changed (hire, fire, assign, retrain,
        /// strike, a payday), the obstacles changed (a building placed, moved or demolished, the area grew) or on entering the world.
        /// </summary>
        void SyncAgents(bool force)
        {
            if (_sync == null || !CrewNavHost.IsActive) return;
            var roster = Roster;
            int stamp = RosterStamp(roster);
            int version = CrewNavHost.ObstacleVersion;
            if (!force && !_entering && stamp == _rosterStamp && version == _syncedVersion) return;

            var em = _world.EntityManager;
            var infos = new List<CrewBuildingInfo>();
            using (var entities = _buildingQuery.ToEntityArray(Allocator.Temp))
                foreach (var e in entities)
                {
                    var so = BuildingOf(em.GetComponentData<BuildingData>(e).BuildingType);
                    // The Demon is not a crew building (nobody is posted on it) but it has a work spot: transporters sell surplus there.
                    if (!IsCrewBuilding(so) && !(so != null && em.HasComponent<EntropySinkTag>(e))) continue;
                    var cell = em.GetComponentData<GridPosition>(e).Cell;
                    int w = 1, h = 1;
                    if (em.HasComponent<BuildingFootprint>(e))
                    {
                        var fp = em.GetComponentData<BuildingFootprint>(e);
                        w = fp.Width; h = fp.Height;
                    }
                    infos.Add(new CrewBuildingInfo
                    {
                        PosKey = CrewRules.PosKey(cell.x, cell.y), Box = new CrewBox(cell.x, cell.y, w, h), IsQuarters = so.id == QuartersId,
                    });
                }

            var site = SiteService.Instance != null ? SiteService.Instance.GetSite(SiteService.Instance.ActiveIndex) : null;
            bool hasSpawn = site != null && site.hasCrewSpawn;
            _sync.Sync(roster, infos, hasSpawn ? site.crewSpawn : default, hasSpawn, Config, CrewNavHost.Cache, _entering);
            _entering = false;
            _rosterStamp = stamp;
            _syncedVersion = CrewNavHost.ObstacleVersion;   // the sync itself never changes obstacles
        }

        // ── Transporters (C4b) ───────────────────────────────────────────────

        void TickHauling()
        {
            if (_hauler == null || !CrewNavHost.IsActive) return;
            _haulIn -= Time.deltaTime;
            if (_haulIn > 0f) return;
            _haulIn = HaulInterval;
            var run = Run;
            if (run == null || run.crew == null || run.crew.Count == 0) return;
            _hauler.Tick(run.crew, Config, CrewNavHost.Cache, BuildHaulBuildings(), id => SphereHold(CrewItems.Name(id)));
        }

        // ── Trucks, orders and the spot sale (C5a) ───────────────────────────

        /// <summary>The dock's stock: its input buffer (what transporters drop and the loaders load from), by item string id.</summary>
        sealed class DockStock : ICrewStock
        {
            readonly EntityManager _em;
            readonly Entity _dock;
            public DockStock(EntityManager em, Entity dock) { _em = em; _dock = dock; }

            public int Count(string item)
            {
                int id = CrewItems.EcsId(item);
                return id < 0 || !_em.HasBuffer<BuildingInputSlot>(_dock) ? 0 : SlotBufferUtils.CountInInputBuffer(_em.GetBuffer<BuildingInputSlot>(_dock, true), id);
            }

            public void Take(string item, int qty)
            {
                int id = CrewItems.EcsId(item);
                if (id >= 0 && qty > 0 && _em.HasBuffer<BuildingInputSlot>(_dock)) SlotBufferUtils.RemoveFromInputBuffer(_em.GetBuffer<BuildingInputSlot>(_dock), id, qty);
            }

            public List<string> Items()
            {
                var list = new List<string>();
                if (!_em.HasBuffer<BuildingInputSlot>(_dock)) return list;
                var buf = _em.GetBuffer<BuildingInputSlot>(_dock, true);
                for (int i = 0; i < buf.Length; i++)
                {
                    string n = buf[i].Quantity > 0 ? CrewItems.Name(buf[i].ItemID) : "";
                    if (n.Length > 0 && !list.Contains(n)) list.Add(n);
                }
                return list;
            }
        }

        /// <summary>Finds the truck dock entity and its anchor key (false before the grid has one).</summary>
        bool FindDock(out Entity dock, out int dockKey)
        {
            dock = Entity.Null; dockKey = CrewRules.NoPost;
            if (!EnsureWorld()) return false;
            var em = _world.EntityManager;
            using var entities = _buildingQuery.ToEntityArray(Allocator.Temp);
            foreach (var e in entities)
            {
                var so = BuildingOf(em.GetComponentData<BuildingData>(e).BuildingType);
                if (so == null || so.id != DockId) continue;
                var cell = em.GetComponentData<GridPosition>(e).Cell;
                dock = e; dockKey = CrewRules.PosKey(cell.x, cell.y);
                return true;
            }
            return false;
        }

        /// <summary>Items of the Dyson Sphere's current stage that are still to be made: held back from orders, loading and the spot sale.</summary>
        public int SphereHold(string item)
        {
            var mega = MegastructureService.Instance;
            if (mega == null || !mega.IsUnlocked() || mega.IsComplete) return 0;
            int id = CrewItems.EcsId(item);
            return id < 0 ? 0 : mega.GetRemaining(mega.CurrentStage, id);
        }

        /// <summary>The crew products the player has unlocked (a crew recipe whose research is done), with their chain depth.</summary>
        List<CrewProduct> UnlockedProducts()
        {
            var list = new List<CrewProduct>();
            _recipesById ??= BuildRecipes();
            foreach (var r in _recipesById.Values)
            {
                if (r == null || r.outputItem == null || r.validBuildings == null || !RecipeAvailability.IsAvailable(r)) continue;
                bool crew = false;
                foreach (var b in r.validBuildings) if (b != null && b.world == WorldGate.Engineering && !b.baseOnly) { crew = true; break; }
                if (crew) list.Add(new CrewProduct { Item = r.outputItem.id, Depth = r.outputItem.crewDepth });
            }
            return list;
        }

        /// <summary>The order items the company makes now: the recipe outputs of the placed crew buildings.</summary>
        HashSet<string> ItemsBeingMade()
        {
            var set = new HashSet<string>();
            if (!EnsureWorld()) return set;
            var em = _world.EntityManager;
            _recipesById ??= BuildRecipes();
            using var entities = _buildingQuery.ToEntityArray(Allocator.Temp);
            foreach (var e in entities)
            {
                if (!em.HasComponent<RecipeProcessData>(e)) continue;
                var so = BuildingOf(em.GetComponentData<BuildingData>(e).BuildingType);
                if (!IsCrewBuilding(so)) continue;
                int id = em.GetComponentData<RecipeProcessData>(e).RecipeID;
                if (id >= 0 && _recipesById.TryGetValue(id, out var r) && r.outputItem != null) set.Add(r.outputItem.id);
            }
            return set;
        }

        /// <summary>The bays the dock has now (1 + loaders / crew_loaders_per_bay, at most 4).</summary>
        public int Bays => FindDock(out _, out int key) ? CrewTrucks.Bays(Config, CrewTrucks.LoadersAt(Roster, key)) : 0;

        /// <summary>The saved truck of a bay (null when that bay has none yet).</summary>
        public CrewTruckSaveData TruckAt(int bay)
        {
            var list = Run?.crewTrucks;
            if (list != null) foreach (var t in list) if (t != null && t.bay == bay) return t;
            return null;
        }

        /// <summary>Items per second the dock's loaders load now (arrived, not on strike), for the inspector.</summary>
        public float LoadRate
        {
            get
            {
                if (!FindDock(out _, out int key)) return 0f;
                return CrewTrucks.LoadPerSecond(Config, Roster, key, WorkersOnMap ? _arrived : null);
            }
        }

        /// <summary>
        /// Moves the trucks on by <paramref name="dt"/> factory seconds, a few times a second: sells the dock's unwanted stock first when
        /// a payday is due (so the money can meet the payroll, as in EngSim), then lets the arrived loaders load, pays the trucks that
        /// fill, and brings back the ones whose turnaround is up. Saves its state in the run.
        /// </summary>
        void TickTrucks(float dt, CurrentRunData run)
        {
            _truckAcc += Mathf.Max(0f, dt);
            if (_truckAcc < TruckInterval) return;
            float step = _truckAcc;
            _truckAcc = 0f;
            if (run == null || !FindDock(out var dock, out int dockKey)) return;

            var cfg = Config;
            run.crewTrucks ??= new List<CrewTruckSaveData>();
            int bays = CrewTrucks.Bays(cfg, CrewTrucks.LoadersAt(run.crew, dockKey));
            var stock = new DockStock(_world.EntityManager, dock);

            // A payday falls due within this step: goods no waiting truck wants are sold before the crew is paid.
            if (run.crew != null && run.crew.Count > 0 && run.paydayTimer + step >= cfg.PaydaySeconds)
            {
                double sale = SpotSaleNow(cfg, run, stock, bays);
                if (sale > 0d) GameLogger.Info($"[Crew] spot sale at the dock: ${sale:0.##}.");
            }

            float load = CrewTrucks.LoadPerSecond(cfg, run.crew, dockKey, WorkersOnMap ? _arrived : null);
            _rng = new CrewRng(run.crewTruckRng);
            List<string> orderItems = null;
            HashSet<string> making = null;
            var r = CrewTrucks.Step(cfg, run.crewTrucks, bays, step, load, stock, SphereHold,
                () =>
                {
                    orderItems ??= CrewTrucks.OrderItems(cfg, UnlockedProducts());
                    making ??= ItemsBeingMade();
                    return CrewTrucks.PickItem(orderItems, making, SphereHold, ref _rng);
                },
                (item, qty) => CrewTrucks.OrderPay(cfg, qty, CrewItems.MoneyValue(item), CrewItems.Depth(item)));
            run.crewTruckRng = _rng.State;
            if (r.Earned > 0d)
            {
                MoneyWallet.Earn(_moneyQuery, r.Earned);
                GameLogger.Info($"[Crew] {r.Paid} truck(s) paid ${r.Earned:0.##}.");
            }
            if (r.Paid > 0 || r.NewOrders > 0) OnRosterChanged?.Invoke();   // panels showing the dock refresh
        }

        // Sells the dock stock that no waiting truck wants (and the sphere does not hold) at crew_vein_price x money_value.
        double SpotSaleNow(CrewConfig cfg, CurrentRunData run, DockStock stock, int bays)
        {
            var wanted = CrewTrucks.Wanted(run.crewTrucks, bays).Keys;
            double total = CrewTrucks.SpotSale(cfg, stock, stock.Items(), new HashSet<string>(wanted), SphereHold, CrewItems.MoneyValue, out _);
            if (total > 0d) MoneyWallet.Earn(_moneyQuery, total);
            return total;
        }

        /// <summary>A truck parked at the dock for the renderer: its bay, the item it is loading and the dock's footprint.</summary>
        public struct ParkedTruck
        {
            public int Bay, Item;           // Item = ECS item id
            public int DockX, DockY, DockW, DockH;
        }

        /// <summary>Fills <paramref name="into"/> with the trucks waiting at the dock (away trucks are not drawn).</summary>
        public void GetParkedTrucks(List<ParkedTruck> into)
        {
            into.Clear();
            var run = Run;
            if (run?.crewTrucks == null || run.crewTrucks.Count == 0 || !FindDock(out var dock, out int key)) return;
            var em = _world.EntityManager;
            var cell = em.GetComponentData<GridPosition>(dock).Cell;
            int w = 3, h = 2;
            if (em.HasComponent<BuildingFootprint>(dock)) { var fp = em.GetComponentData<BuildingFootprint>(dock); w = fp.Width; h = fp.Height; }
            int bays = CrewTrucks.Bays(Config, CrewTrucks.LoadersAt(run.crew, key));
            foreach (var t in run.crewTrucks)
            {
                if (t == null || t.bay >= bays || t.away > 0f || string.IsNullOrEmpty(t.item)) continue;
                into.Add(new ParkedTruck { Bay = t.bay, Item = CrewItems.EcsId(t.item), DockX = cell.x, DockY = cell.y, DockW = w, DockH = h });
            }
        }

        // ── The lab: research goods (C5b) ────────────────────────────────────

        /// <summary>The lab's mode: when transporters bring research goods (saved in the run; Auto by default).</summary>
        public CrewLabMode LabMode
        {
            get => CrewLab.ModeFrom(Run?.crewLabMode ?? 0);
            set
            {
                var run = Run;
                if (run == null || run.crewLabMode == (int)value) return;
                run.crewLabMode = (int)value;
                OnRosterChanged?.Invoke();
            }
        }

        /// <summary>Sets the lab mode and saves (the inspector's toggle).</summary>
        public void SetLabModeAndSave(CrewLabMode mode)
        {
            LabMode = mode;
            SaveManager.Instance?.SaveLocal();
        }

        static bool ResearchUnlocked(string id) => ResearchService.Instance != null ? ResearchService.Instance.IsUnlocked(id)
                                                   : ResearchDeliveries.ResearchedIn(SaveManager.Instance?.Current)(id);

        static bool ResearchRunning(string id) => ResearchService.Instance != null && ResearchService.Instance.IsActive(id);

        /// <summary>The available crew research whose goods are not all at the lab, in data order (the inspector lists their progress).</summary>
        public List<ResearchSO> LabResearch() =>
            CrewLab.Wanted(ResearchDeliveries.All, SaveManager.Instance?.Current, ResearchUnlocked, ResearchRunning);

        /// <summary>What the lab still lacks of those research' goods (the board's lab needs, before the mode gate).</summary>
        List<CrewLabWant> LabWants() =>
            CrewLab.Wants(LabResearch(), SaveManager.Instance?.Current,
                          r => ResearchService.Instance != null ? ResearchService.Instance.EffectiveMoneyCost(r) : r.moneyCost);

        /// <summary>A transporter's drop at the lab: counts toward the available research that needs the item. Returns how many counted.</summary>
        long DropAtLab(int itemId, int qty)
        {
            var save = SaveManager.Instance?.Current;
            long counted = CrewLab.Drop(save, ResearchDeliveries.All, ResearchUnlocked, ResearchRunning, itemId, qty);
            if (counted > 0) GameLogger.Info($"[Crew] {counted} x {CrewItems.Name(itemId)} delivered to the lab.");
            return counted;
        }

        void AbandonHaul(int id)
        {
            if (_hauler == null || !CrewNavHost.IsActive) return;
            var w = CrewRules.Find(Run?.crew, id);
            if (w != null) _hauler.Abandon(w, CrewNavHost.Cache, BuildHaulBuildings());
        }

        /// <summary>
        /// The buildings transporters carry between: every crew-world building with an output or a recipe input, and the Demon.
        /// Each is a snapshot of its buffers plus its work spot; "running" means a worker of the building's role is posted on it.
        /// </summary>
        List<CrewHaulBuilding> BuildHaulBuildings(Dictionary<int, string> names = null)
        {
            var list = new List<CrewHaulBuilding>();
            if (!EnsureWorld() || _sync == null) return list;
            var em = _world.EntityManager;
            var run = Run;
            using var entities = _buildingQuery.ToEntityArray(Allocator.Temp);
            foreach (var e in entities)
            {
                var so = BuildingOf(em.GetComponentData<BuildingData>(e).BuildingType);
                bool demon = so != null && em.HasComponent<EntropySinkTag>(e);
                if (!demon && (!IsCrewBuilding(so) || so.id == QuartersId)) continue;
                var cell = em.GetComponentData<GridPosition>(e).Cell;
                int key = CrewRules.PosKey(cell.x, cell.y);
                bool hasRecipe = em.HasComponent<RecipeProcessData>(e) && em.GetComponentData<RecipeProcessData>(e).RecipeID >= 0;
                var hb = CrewHaulBuilding.Read(em, e, key, hasRecipe && !demon);
                int spot = _sync.SpotCell(key);
                hb.Board.HasSpot = spot >= 0;
                if (spot >= 0 && CrewNavHost.IsActive) { hb.Board.SpotX = spot % CrewNavHost.Width; hb.Board.SpotY = spot / CrewNavHost.Width; }
                hb.Board.IsDemon = demon;
                hb.Board.IsDock = so != null && so.id == DockId;
                hb.Board.IsPile = so != null && so.id == PileId;
                hb.Board.IsLab = so != null && so.id == LabId;
                if (hb.Board.IsLab)
                {
                    hb.Board.LabMode = LabMode;
                    hb.Board.LabMoney = MoneyWallet.Balance(_moneyQuery);
                    hb.Board.LabPayroll = CrewRules.Payroll(Config, run?.crew);
                    hb.Board.LabWants.AddRange(LabWants());
                }
                if (hb.Board.IsPile) hb.Board.PileCapacity = Config.PileCapacity;
                if (hb.Board.IsDock)
                {
                    // The dock wants what the waiting trucks order (hauled at the board's order priority) and holds the goods for the loaders.
                    CrewHaulBuilding.ReadDockStock(em, e, hb.Board);
                    int bays = CrewTrucks.Bays(Config, CrewTrucks.LoadersAt(run?.crew, key));
                    foreach (var kv in CrewTrucks.Wanted(run?.crewTrucks, bays))
                    {
                        int ecs = CrewItems.EcsId(kv.Key);
                        if (ecs >= 0) hb.Board.Orders[ecs] = kv.Value;
                    }
                }
                hb.Board.Priority = demon ? CrewPriority.Normal : CrewPriorities.Get(run, key);
                if (names != null) names[key] = so != null ? so.DisplayName : "";
                string role = demon ? null : RoleOf(em, e);
                if (role != null && run?.crew != null)
                    foreach (var w in run.crew)
                        if (w.postPosKey == key && w.role == role) { hb.Board.Running = true; break; }
                list.Add(hb);
            }
            return list;
        }

        /// <summary>
        /// The Jobs section's view (C4c): the open needs and the transporters' hauls, read from the buildings' buffers and the
        /// roster's haul mirror (the reservations are rebuilt from the hauls, as the hauler does each tick). Null when not live.
        /// </summary>
        public CrewJobView.Model BuildJobView()
        {
            var run = Run;
            if (run == null || !IsLive || _sync == null) return null;
            var names = new Dictionary<int, string>();
            var buildings = BuildHaulBuildings(names);
            var byKey = new Dictionary<int, CrewHaulBuilding>();
            foreach (var b in buildings) byKey[b.Board.Key] = b;

            var workers = new List<CrewViewWorker>();
            int number = 0;
            var em = _world.EntityManager;
            var transporters = new List<CrewWorkerSaveData>();
            foreach (var w in run.crew) if (w.role == CrewRules.Transporter) transporters.Add(w);
            transporters.Sort((a, b) => a.id.CompareTo(b.id));
            foreach (var w in transporters)
            {
                number++;
                bool hasHaul = w.haulPhase != CrewHaulPhase.None;
                bool confused = _sync.TryGetAgent(w.id, out var entity) && em.GetComponentData<CrewAgent>(entity).State == CrewAgentState.Confused;
                int item = hasHaul ? CrewItems.EcsId(w.haulItem) : -1;
                bool carrying = w.haulPhase == CrewHaulPhase.ToDest;
                int qty = carrying ? w.haulCarried : w.haulQty;
                workers.Add(new CrewViewWorker
                {
                    Number = number, HasHaul = hasHaul, Carrying = carrying, Confused = confused,
                    Source = w.haulSource, Dest = w.haulDest, Item = item, Qty = qty,
                });
                if (hasHaul && byKey.TryGetValue(w.haulDest, out var dst) && item >= 0)
                {
                    var inc = dst.Board.Incoming;
                    inc[item] = (inc.TryGetValue(item, out int v) ? v : 0) + qty;
                }
            }
            var boards = new List<CrewBoardBuilding>(buildings.Count);
            foreach (var b in buildings) boards.Add(b.Board);
            return CrewJobView.Build(boards, Config, workers,
                key => names.TryGetValue(key, out var n) ? n : Loc.Ui("a building"),
                id => id >= 0 ? (ItemDatabase.Instance?.Get(id)?.DisplayName ?? "") : "?");
        }

        protected override void OnDestroy()
        {
            if (Instance == this) DestroyNav(worldGone: _world == null || !_world.IsCreated);
            base.OnDestroy();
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
            HashSet<int> arrived = null;
            if (_sync != null && CrewNavHost.IsActive)
            {
                _sync.CollectArrived(run.crew, CrewNavHost.Cache, _arrived);
                arrived = _arrived;
            }
            foreach (var e in entities)
            {
                if (!em.HasComponent<RecipeProcessData>(e) && !em.HasComponent<CollectorData>(e)) continue;
                var so = BuildingOf(em.GetComponentData<BuildingData>(e).BuildingType);
                if (!IsCrewBuilding(so)) continue;
                var cell = em.GetComponentData<GridPosition>(e).Cell;
                int key = CrewRules.PosKey(cell.x, cell.y);
                onBuilding.Clear();
                foreach (var w in run.crew) if (w.postPosKey == key) onBuilding.Add(w);
                string role = RoleOf(em, e);
                // C4a: with the map up, only workers standing at their post count; without it the C2c rule (all posted) holds.
                float mult = arrived != null ? CrewRules.WorkUnits(cfg, onBuilding, role, arrived) : CrewRules.WorkUnits(cfg, onBuilding, role);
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
            if (_sync != null || CrewNavHost.IsActive) DestroyNav(worldGone: true);   // the old world went: nothing of it to destroy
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
