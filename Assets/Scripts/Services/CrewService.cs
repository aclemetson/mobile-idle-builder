using System;
using System.Collections.Generic;
using Unity.Collections;
using MobileIdleBuilder.Crew;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The crew world's workers, payroll and strikes (C2c; docs/agents/tasks/archive/crew-c2c-workers-payroll.md). The roster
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
        public const string PlantId = "coal_power_plant";   // C6a: burns coal while operators staff it
        public const string PoleId = "power_pole";          // C6a: the crew world's power relay
        public const string SiteId = CrewMegasite.SiteId;   // C11d: the megastructure site the Dyson Sphere's parts are hauled to
        const float RefreshInterval = 0.25f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (Instance != null) return;
            new GameObject(nameof(CrewService)).AddComponent<CrewService>();
        }

        /// <summary>Fired after the roster changes (hire, fire, promote, post, strike, payday).</summary>
        public event Action OnRosterChanged;

        /// <summary>
        /// C10c: fired when the dock's trucks or the supply truck change (an order, a payment, an unload step). Not a roster change: the Crew panel's
        /// worker list does not show them, so it no longer rebuilds on them (it did, up to 4 times a second while the supply truck unloaded).
        /// </summary>
        public event Action OnDockChanged;

        /// <summary>Fired at each payday the timer settles (not a forced one), with what it did. The payday wheel flashes on a short one.</summary>
        public event Action<PaydayResult> OnPayday;

        /// <summary>Money earned per payday window against the payroll paid (C2d); in memory, run-scoped.</summary>
        public CrewLedger Ledger { get; } = new CrewLedger();
        CurrentRunData _ledgerRun;

        World        _world;
        EntityQuery  _moneyQuery, _clockQuery, _buildingQuery, _staffQuery, _poweredQuery, _siteQuery, _inventoryQuery;
        float        _refreshIn;

        // C4a: workers on the map.
        CrewAgentSync _sync;
        CrewHauler    _hauler;     // C4b: transporters carry every item; ticks a few times a second on the main thread
        float         _haulIn;
        const float   HaulInterval = 0.25f;
        float         _heatAcc;                  // C7: real seconds not yet given to the carried loads' heat (they cool with the walk, a few times a second)
        float         _buildAcc;                 // C6b: factory seconds not yet given to the builders (they work a few times a second, with the hauler)
        float         _wearAcc;                  // C6c: factory seconds of wear not yet applied (the buildings wear a couple of times a second)
        const float   WearInterval = 0.5f;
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

        /// <summary>The money earned this run (0 when the crew world is not live): above 0 once anything has sold (the tutorial's first sale).</summary>
        public double LifetimeMoney => EnsureWorld() && MoneyWallet.IsLive(_moneyQuery) ? _moneyQuery.GetSingleton<CrewMoney>().Lifetime : 0d;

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
            string id = BuildingIdAt(posKey);
            return id == DockId ? CrewTrucks.LoaderSlots(cfg, CrewTrucks.LoadersAt(Roster, posKey))
                 : id == PlantId ? cfg.PlantSlots      // C6a: a power plant has crew_plant_slots operator slots
                 : cfg.SlotsPerBuilding;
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
            return so != null ? NameOf(so, found.PosKey) : null;
        }

        /// <summary>"Roaster 2": the building's display name with its number (<see cref="CrewNames"/>), numbering it if it has none yet.</summary>
        string NameOf(BuildingSO so, int posKey)
        {
            if (so == null) return "";
            var e = CrewNames.Ensure(Run, posKey, so.id);
            return CrewNames.Display(so.DisplayName, so.id, e?.number ?? 0);
        }

        /// <summary>The numbered name of the building anchored at <paramref name="posKey"/> ("Roaster 2"), or null when there is none.</summary>
        public string NumberedNameAt(int posKey) => BuildingNameAt(posKey);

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
            dropped |= CrewRoutes.Drop(run.crew, key) > 0;   // routes through it go back to any
            CrewNames.Remove(run, key);                       // its number is not given out again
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
            CrewNames.Move(run, oldKey, newKey);                      // its name follows it
            prio |= CrewRoutes.Move(run.crew, oldKey, newKey) > 0;   // and so do the transporters' routes through it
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
            if (IsQuarters(found) || IdOf(found) == DockId || IdOf(found) == LabId || IdOf(found) == SiteId) return false;   // the dock and the lab, like the Demon before it, are always Normal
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

        // ── Construction (C6b) ───────────────────────────────────────────────

        /// <summary>
        /// The work a building the player places now starts with (<see cref="CrewBuild.WorkForPlacement"/>): <c>crew_build_work</c> in the live
        /// crew world, 0 anywhere else, for a base building, and while the world's tutorial runs (see the task file: no site could stall it).
        /// </summary>
        public static float BuildWorkFor(BuildingSO so, int x, int y)
        {
            var svc = Instance;
            if (svc == null || so == null) return 0f;
            bool isBase = so.baseOnly || BaseBuildingRules.IsBaseInstance(so, x, y, BaseBuildingRules.ActiveSiteBase());
            return CrewBuild.WorkForPlacement(svc.Config, svc.IsLive, IsCrewBuilding(so), isBase, svc.TutorialActive());
        }

        /// <summary>True while the crew world's own tutorial is running (placements stay instant then).</summary>
        public bool TutorialActive()
        {
            if (!EnsureWorld()) return false;
            using var q = _world.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<TutorialStateData>());
            if (q.CalculateEntityCount() != 1) return false;
            var ts = q.GetSingleton<TutorialStateData>();
            if (!ts.IsActive) return false;
            // C10a: the gate is in the tutorial's data. A step flagged crew_sites (the Roaster step on) puts placements through the
            // normal construction rule, so the tutorial can ask for a finished building; every step before it keeps them instant.
            var steps = TutorialFlowSO.Current?.steps;
            return !CrewBuild.SitesAllowed(steps != null && ts.CurrentStepIndex >= 0 && ts.CurrentStepIndex < steps.Length ? steps[ts.CurrentStepIndex] : null);
        }

        /// <summary>The live crew world's state for the first-time hints (<see cref="CrewHints"/>).</summary>
        public CrewHints.Signals HintSignals()
        {
            var s = default(CrewHints.Signals);
            if (!IsLive) return s;
            foreach (var p in _buildingPower.Values)
                if (p.Class > 0 && p.Ratio < 1f) { s.PowerShort = true; break; }
            var em = _world.EntityManager;
            using (var entities = _buildingQuery.ToEntityArray(Allocator.Temp))
                foreach (var e in entities)
                    if (!em.HasComponent<UnderConstruction>(e) && em.HasComponent<CrewCondition>(e)
                        && em.GetComponentData<CrewCondition>(e).Value < CrewWear.MaintainBelow) { s.WornBuilding = true; break; }
            s.LabAsksGoods = LabWants().Count > 0;
            s.HeatTrouble = (_hauler != null && _hauler.AnyRefusedCold) || PlacedCount("rolling_mill") > 0;
            s.DysonResearched = ResearchUnlocked("dyson_engineering");
            return s;
        }

        /// <summary>True when <paramref name="e"/> is a construction site.</summary>
        public bool IsUnderConstruction(Entity e) => EnsureWorld() && _world.EntityManager.Exists(e) && _world.EntityManager.HasComponent<UnderConstruction>(e);

        /// <summary>What the inspector shows for a construction site (from the live entity and the builders' last tick).</summary>
        public struct SiteInfo
        {
            public float WorkLeft, Total;
            public int   Percent;
            public int   Heading, Working;   // builders walking there or working / standing at it and not on strike
            public float Rate;               // work a second they remove together
            public float SecondsLeft;        // at that rate (infinity with nobody working)
            public int   Builders;           // builders hired in all
        }

        /// <summary>The site anchored at <paramref name="posKey"/>; false when it is not a site.</summary>
        public bool TryGetSite(int posKey, out SiteInfo info)
        {
            info = default;
            if (!TryFindBuilding(posKey / 10000, posKey % 10000, out var found) || found.PosKey != posKey) return false;
            var em = _world.EntityManager;
            if (!em.HasComponent<UnderConstruction>(found.Entity)) return false;
            var uc = em.GetComponentData<UnderConstruction>(found.Entity);
            var work = _hauler != null ? _hauler.WorkAt(posKey) : default;
            int builders = 0;
            foreach (var w in Roster) if (w.role == CrewRules.Builder) builders++;
            info = new SiteInfo
            {
                WorkLeft = uc.WorkLeft, Total = uc.Total, Percent = CrewBuild.Percent(uc.WorkLeft, uc.Total),
                Heading = work.Heading, Working = work.Working, Rate = work.Rate,
                SecondsLeft = CrewBuild.SecondsLeft(uc.WorkLeft, work.Rate), Builders = builders,
            };
            return true;
        }

        /// <summary>A construction site for the renderer: its footprint and how far along it is.</summary>
        public struct SiteView
        {
            public int   X, Y, W, H;
            public float Fraction;
        }

        /// <summary>Fills <paramref name="into"/> with the construction sites (the scaffold the renderer draws).</summary>
        public void GetSites(List<SiteView> into)
        {
            into.Clear();
            if (!EnsureWorld() || !CrewNavHost.IsActive) return;
            var em = _world.EntityManager;
            if (_siteQuery.IsEmpty) return;
            using var entities = _siteQuery.ToEntityArray(Allocator.Temp);
            foreach (var e in entities)
            {
                var cell = em.GetComponentData<GridPosition>(e).Cell;
                int w = 1, h = 1;
                if (em.HasComponent<BuildingFootprint>(e)) { var fp = em.GetComponentData<BuildingFootprint>(e); w = fp.Width; h = fp.Height; }
                var uc = em.GetComponentData<UnderConstruction>(e);
                into.Add(new SiteView { X = cell.x, Y = cell.y, W = w, H = h, Fraction = CrewBuild.Fraction(uc.WorkLeft, uc.Total) });
            }
        }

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
                if (so != null && so.id == QuartersId && !em.HasComponent<UnderConstruction>(e)) n++;   // C6b: a site gives no beds
            }
            return n;
        }

        static bool IsCrewBuilding(BuildingSO so) => so != null && so.world == WorldGate.Engineering;

        /// <summary>The role the building needs now: its recipe's crew role (harvester recipes are miners', the forge's by recipe).</summary>
        string RoleOf(EntityManager em, Entity e)
        {
            if (em.HasComponent<UnderConstruction>(e)) return CrewBuild.Role(null, true);   // C6b: a site has no jobs until it is built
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
            long t0 = CrewPerfStats.Now();
            CrewPerfStats.HaulMs = 0;
            UpdateCrew();
            CrewPerfStats.ServiceMs = CrewPerfStats.Since(t0);
        }

        void UpdateCrew()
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
                if (!_poweredQuery.IsEmpty) _world.EntityManager.RemoveComponent<CrewPowered>(_poweredQuery);
                _solution = null;
                return;
            }
            var bridge = ECSLoadBridge.Instance;
            if (bridge == null || !bridge.SaveApplied) return;   // money isn't loaded yet: a payday now would strike everyone

            EnsureNav();
            float clock = _clockQuery.IsEmpty ? 1f : FactoryClock.Sanitize(_clockQuery.GetSingleton<FactoryClock>().Rate);
            if (CrewNavHost.IsActive) { PollBuildArea(); SyncAgents(false); _buildAcc += Time.deltaTime * clock; _heatAcc += Time.deltaTime; TickHauling(); }

            TickTrucks(Time.deltaTime * clock, run);
            TickPowerPlants(Time.deltaTime * clock);
            TickWear(Time.deltaTime * clock);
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
            _hauler = new CrewHauler(em, _sync) { LabDrop = DropAtLab, SiteDrop = DropAtSite };
            _haulIn = 0f;
            _entering = true;
            _syncedVersion = -1;
            if (GetComponent<CrewAgentRenderer>() == null) gameObject.AddComponent<CrewAgentRenderer>();
            if (GetComponent<CrewBuildingLabels>() == null) gameObject.AddComponent<CrewBuildingLabels>();   // name plates (owner 2026-12-09)
            if (GetComponent<CrewPowerLines>() == null) gameObject.AddComponent<CrewPowerLines>();           // poles and wires (owner 2026-12-10)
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
                        PosKey = CrewRules.PosKey(cell.x, cell.y), Box = new CrewBox(cell.x, cell.y, w, h),
                        IsQuarters = so.id == QuartersId && !em.HasComponent<UnderConstruction>(e),   // C6b: workers don't go home to a site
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
            float buildDt = _buildAcc;   // C6b: the factory seconds since the last tick are the builders' work time
            _buildAcc = 0f;
            float heatDt = _heatAcc;     // C7: the real seconds since the last tick are what the carried loads cooled by (agents walk in real time)
            _heatAcc = 0f;
            var run = Run;
            if (run == null || run.crew == null || run.crew.Count == 0) return;
            long haulT0 = CrewPerfStats.Now();
            var stage = PrepareStage(run);
            _hauler.Tick(run.crew, Config, CrewNavHost.Cache, BuildHaulBuildings(), id => SphereHold(CrewItems.Name(id)), buildDt, heatDt, stage);
            if (stage != null) SettleStage(run, stage);
            CrewPerfStats.HaulMs = CrewPerfStats.Since(haulT0);
            if (_hauler.LastBuilt > 0)
            {
                RefreshStaff();            // the new building is staffable and powered from now on
                OnRosterChanged?.Invoke(); // panels and the inspector refresh
                SaveManager.Instance?.SaveLocal();
            }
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
                if (so == null || so.id != DockId || em.HasComponent<UnderConstruction>(e)) continue;   // C6b: an unbuilt dock has no bays
                var cell = em.GetComponentData<GridPosition>(e).Cell;
                dock = e; dockKey = CrewRules.PosKey(cell.x, cell.y);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Parts of the Dyson Sphere still to be made: every remaining stage's cost of the item, less what the megastructure site holds. They are
        /// never ordered, loaded or spot-sold (C5a); since C11d transporters haul the current stage's to the site (<see cref="CrewMegasite.Hold"/>).
        /// </summary>
        public int SphereHold(string item)
        {
            var mega = MegastructureService.Instance;
            if (mega == null || !mega.IsUnlocked() || mega.IsComplete) return 0;
            return CrewMegasite.Hold(StageBills(mega), mega.CompletedStages, CrewMegasite.Held(Run?.crewMegasite, item), item);
        }

        // ── The Dyson Sphere site (C11d) ─────────────────────────────────────

        MegastructureSO _billFor;
        List<IReadOnlyList<CrewPart>> _bills;

        /// <summary>Every stage's bill of parts (item string id, quantity), cached per megastructure asset.</summary>
        IReadOnlyList<IReadOnlyList<CrewPart>> StageBills(MegastructureService mega)
        {
            if (_bills != null && ReferenceEquals(_billFor, mega.Data)) return _bills;
            _billFor = mega.Data;
            _bills = new List<IReadOnlyList<CrewPart>>();
            if (mega.Data?.stages != null)
                foreach (var st in mega.Data.stages)
                {
                    var list = new List<CrewPart>();
                    if (st?.costItems != null)
                        for (int i = 0; i < st.costItems.Length; i++)
                            if (st.costItems[i] != null) list.Add(new CrewPart { Item = st.costItems[i].id, Qty = i < st.costQuantities.Length ? st.costQuantities[i] : 0 });
                    _bills.Add(list);
                }
            return _bills;
        }

        /// <summary>The current stage's bill, or null when the sphere is not going up (locked or complete).</summary>
        IReadOnlyList<CrewPart> CurrentBill(MegastructureService mega)
        {
            if (mega == null || !mega.IsUnlocked() || mega.IsComplete) return null;
            var bills = StageBills(mega);
            int s = mega.CompletedStages;
            return s >= 0 && s < bills.Count ? bills[s] : null;
        }

        /// <summary>Parts of <paramref name="item"/> on site (the save).</summary>
        public int SiteHeld(string item) => CrewMegasite.Held(Run?.crewMegasite, item);

        /// <summary>What a drop at the megastructure site does: the parts are added to the site's stock (the save keeps them).</summary>
        int DropAtSite(int ecsItem, int qty)
        {
            var run = Run;
            string item = CrewItems.Name(ecsItem);
            if (run == null || item.Length == 0 || qty <= 0) return 0;
            run.crewMegasite ??= new CrewMegasiteSaveData();
            CrewMegasite.Add(run.crewMegasite, item, qty);
            return qty;
        }

        /// <summary>The built megastructure site (false before one is placed, or while it is still a construction site).</summary>
        bool FindMegasite(out Entity site, out int key)
        {
            site = Entity.Null; key = CrewRules.NoPost;
            if (!EnsureWorld()) return false;
            var em = _world.EntityManager;
            using var entities = _buildingQuery.ToEntityArray(Allocator.Temp);
            foreach (var e in entities)
            {
                var so = BuildingOf(em.GetComponentData<BuildingData>(e).BuildingType);
                if (so == null || so.id != SiteId || em.HasComponent<UnderConstruction>(e)) continue;
                var cell = em.GetComponentData<GridPosition>(e).Cell;
                site = e; key = CrewRules.PosKey(cell.x, cell.y);
                return true;
            }
            return false;
        }

        /// <summary>How many buildings of this id stand in the crew world (a site still being built counts): the one-per-world rule reads it.</summary>
        public int PlacedCount(string buildingId)
        {
            if (!EnsureWorld() || string.IsNullOrEmpty(buildingId)) return 0;
            var em = _world.EntityManager;
            int n = 0;
            using var entities = _buildingQuery.ToEntityArray(Allocator.Temp);
            foreach (var e in entities)
            {
                var so = BuildingOf(em.GetComponentData<BuildingData>(e).BuildingType);
                if (so != null && so.id == buildingId) n++;
            }
            return n;
        }

        readonly CrewStageJob _stage = new CrewStageJob();

        /// <summary>Fills the stage job for the builders: open when the site is built and holds every part of the current stage. Null when there is nothing to build.</summary>
        CrewStageJob PrepareStage(CurrentRunData run)
        {
            var mega = MegastructureService.Instance;
            var bill = CurrentBill(mega);
            if (bill == null || !FindMegasite(out _, out int key)) return null;
            run.crewMegasite ??= new CrewMegasiteSaveData();
            var cfg = Config;
            _stage.Key = key;
            _stage.Open = CrewMegasite.Ready(bill, SiteHeld, true);
            _stage.WorkLeft = CrewMegasite.WorkLeft(cfg, run.crewMegasite, mega.CompletedStages);
            return _stage;
        }

        /// <summary>Keeps the stage's work in the save and, when the builders finished it, completes the stage.</summary>
        void SettleStage(CurrentRunData run, CrewStageJob stage)
        {
            if (!stage.Open) return;
            var mega = MegastructureService.Instance;
            if (stage.Done) { CompleteStage(run, mega); return; }
            CrewMegasite.SetWork(run.crewMegasite, mega.CompletedStages, stage.WorkLeft);
        }

        /// <summary>
        /// The builders finished the stage: its parts are spent at the site and <see cref="MegastructureService.CompleteStageFromCrew"/> grants it
        /// through the same path an inventory contribution takes (reward, save, achievements, telemetry, panel). The next stage starts at a full
        /// <c>crew_stage_build_work</c>; the builders go back to the sites and the upkeep.
        /// </summary>
        void CompleteStage(CurrentRunData run, MegastructureService mega)
        {
            var bill = CurrentBill(mega);
            if (bill == null) return;
            int done = mega.CompletedStages;
            CrewMegasite.Complete(run.crewMegasite, bill, done + 1);
            if (!mega.CompleteStageFromCrew()) return;
            GameLogger.Info($"[Crew] the Dyson Sphere's stage {done + 1} is up.");
            OnRosterChanged?.Invoke();
        }

        /// <summary>What the megastructure site and the panel show: the current stage's parts on site, the work left and the builders on it.</summary>
        public struct MegasiteInfo
        {
            public bool   Active;        // the sphere is going up (researched, not complete)
            public bool   SiteBuilt;     // a built site stands
            public bool   Ready;         // every part is on site
            public string StageName;
            public int    StageIndex, StageCount;
            public List<MegaPart> Parts;
            public float  WorkLeft, Total;
            public int    Percent;
            public int    Heading, Working, Builders;
            public float  Rate, SecondsLeft;
        }

        public struct MegaPart { public string Name; public int Held, Need; }

        /// <summary>The current stage as the site and the panel show it. False when the sphere is not going up.</summary>
        public bool TryGetMegasite(out MegasiteInfo info)
        {
            info = default;
            var mega = MegastructureService.Instance;
            var bill = CurrentBill(mega);
            if (bill == null || mega.CurrentStage == null) return false;
            var cfg = Config;
            var run = Run;
            info.Active = true;
            info.SiteBuilt = EnsureWorld() && FindMegasite(out _, out int key0);
            info.StageName = mega.CurrentStage.DisplayName;
            info.StageIndex = mega.CompletedStages;
            info.StageCount = mega.Data.stages.Length;
            info.Parts = new List<MegaPart>();
            bool all = bill.Count > 0;
            for (int i = 0; i < bill.Count; i++)
            {
                int held = Mathf.Min(SiteHeld(bill[i].Item), bill[i].Qty);
                var item = mega.CurrentStage.costItems[i];
                info.Parts.Add(new MegaPart { Name = item != null ? item.DisplayName : bill[i].Item, Held = held, Need = bill[i].Qty });
                if (held < bill[i].Qty) all = false;
            }
            info.Ready = all && info.SiteBuilt;
            info.WorkLeft = CrewMegasite.WorkLeft(cfg, run?.crewMegasite, mega.CompletedStages);
            info.Total = Mathf.Max(cfg.StageBuildWork, info.WorkLeft);
            info.Percent = CrewMegasite.Percent(cfg, info.WorkLeft);
            if (run != null) foreach (var w in run.crew) if (w.role == CrewRules.Builder) info.Builders++;
            if (info.Ready && _hauler != null && FindMegasite(out _, out int key))
            {
                var sw = _hauler.WorkAt(key);
                info.Heading = _stage.Key == key ? _stage.Heading : sw.Heading;
                info.Working = _stage.Key == key ? _stage.Working : sw.Working;
                info.Rate = _stage.Key == key ? _stage.Rate : sw.Rate;
            }
            info.SecondsLeft = info.Ready ? CrewBuild.SecondsLeft(info.WorkLeft, info.Rate) : float.PositiveInfinity;
            return true;
        }

        /// <summary>Dev (<c>crew stage now</c>): puts the current stage's missing parts on site and finishes its work. False when there is no built site or no stage.</summary>
        public bool DevFinishStage()
        {
            var run = Run;
            var mega = MegastructureService.Instance;
            var bill = CurrentBill(mega);
            if (!IsLive || run == null || bill == null || !FindMegasite(out _, out _)) return false;
            run.crewMegasite ??= new CrewMegasiteSaveData();
            foreach (var p in bill)
            {
                int missing = p.Qty - SiteHeld(p.Item);
                if (missing > 0) CrewMegasite.Add(run.crewMegasite, p.Item, missing);
            }
            CompleteStage(run, mega);
            return true;
        }

        /// <summary>The crew products the player has unlocked (a crew recipe whose research is done), with their chain depth.</summary>
        List<CrewProduct> UnlockedProducts()
        {
            _recipesById ??= BuildRecipes();
            return CrewIdleBuilder.UnlockedProducts(_recipesById.Values);   // C9: the offline snapshot orders the same products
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
                if (!FindDock(out var dockEntity, out int key)) return 0f;
                return CrewTrucks.LoadPerSecond(Config, Roster, key, WorkersOnMap ? _arrived : null, ConditionOf(_world.EntityManager, dockEntity))
                       * DockPowerRatio(key);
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

            float load = CrewTrucks.LoadPerSecond(cfg, run.crew, dockKey, WorkersOnMap ? _arrived : null, ConditionOf(_world.EntityManager, dock))   // C6c: a worn dock loads slower
                         * DockPowerRatio(dockKey);   // owner 2026-12-10: and one short of power loads slower, by hand at worst

            // C11c: the Ecosystem supply truck. The loaders unload what it brought first, so the order trucks get what is left of the loading.
            run.crewSupply ??= new CrewSupplySaveData();
            var supply = CrewSupply.Step(cfg, run.crewSupply, step, load, SupplyNeeded(), CrewItems.MoneyValue(CrewSupply.Item), new SupplyHost(this, dock, cfg));
            load = supply.LoadLeft;
            if (supply.Arrived > 0)
            {
                GameLogger.Info($"[Crew] supply truck: {supply.Arrived} x {CrewSupply.Item} for ${supply.Cost:0.##} from Biology's stock.");
                OnDockChanged?.Invoke();
            }
            else if (supply.Unloaded > 0) OnDockChanged?.Invoke();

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
            SeasonService.CreditDelivered(r.Shipped);   // shipped orders are the crew world's deliveries (#642)
            if (r.Earned > 0d)
            {
                MoneyWallet.Earn(_moneyQuery, r.Earned);
                GameLogger.Info($"[Crew] {r.Paid} truck(s) paid ${r.Earned:0.##}.");
            }
            if (r.Paid > 0 || r.NewOrders > 0) OnDockChanged?.Invoke();   // the dock inspector refreshes on its own timer
        }

        // ── The Ecosystem supply truck (C11c) ────────────────────────────────

        /// <summary>
        /// The supply truck's view of the game: money and payroll, the player's inventory (Biology's Ecosystems are held in the shared player
        /// inventory, the <c>InventorySlot</c> buffer on the <c>PlayerInventoryTag</c> entity) and the dock's <b>output</b> buffer, where the
        /// loaders put what they unload. (The dock's input buffer is the trucks' stock, which the spot sale reads; the output buffer is not, so
        /// the Ecosystems are never ordered or sold, and transporters take them from it like from a storage pile.)
        /// </summary>
        sealed class SupplyHost : ICrewSupplyHost
        {
            readonly CrewService _s;
            readonly Entity _dock;
            readonly CrewConfig _cfg;
            public SupplyHost(CrewService s, Entity dock, CrewConfig cfg) { _s = s; _dock = dock; _cfg = cfg; }

            public double Money => MoneyWallet.Balance(_s._moneyQuery);
            public double Payroll => CrewRules.Payroll(_cfg, _s.Roster);
            public bool TrySpend(double amount) => MoneyWallet.TrySpend(_s._moneyQuery, amount);

            public int InStock(string item) => _s.InventoryCount(CrewItems.EcsId(item));

            public void TakeFromStock(string item, int qty) => _s.InventoryTake(CrewItems.EcsId(item), qty);

            public int AtDock(string item) => _s.DockSupplyCount(_dock, CrewItems.EcsId(item));

            public void AddToDock(string item, int qty)
            {
                int id = CrewItems.EcsId(item);
                var em = _s._world.EntityManager;
                if (id >= 0 && qty > 0 && em.HasBuffer<BuildingOutputSlot>(_dock)) SlotBufferUtils.AddToOutputBuffer(em.GetBuffer<BuildingOutputSlot>(_dock), id, qty);
            }
        }

        /// <summary>The player's stock of an item (ECS id): the shared inventory Biology's output lands in. 0 when the item is unknown or the world is not up.</summary>
        int InventoryCount(int ecsId)
        {
            if (ecsId < 0 || !EnsureWorld() || _inventoryQuery.IsEmptyIgnoreFilter) return 0;
            return SlotBufferUtils.CountInInventory(_world.EntityManager.GetBuffer<InventorySlot>(_inventoryQuery.GetSingletonEntity(), true), ecsId);
        }

        void InventoryTake(int ecsId, int qty)
        {
            if (ecsId < 0 || qty <= 0 || !EnsureWorld() || _inventoryQuery.IsEmptyIgnoreFilter) return;
            var buf = _world.EntityManager.GetBuffer<InventorySlot>(_inventoryQuery.GetSingletonEntity(), false);
            SlotBufferUtils.RemoveFromInventory(ref buf, ecsId, qty);
        }

        int DockSupplyCount(Entity dock, int ecsId)
        {
            if (ecsId < 0 || !EnsureWorld() || !_world.EntityManager.HasBuffer<BuildingOutputSlot>(dock)) return 0;
            return SlotBufferUtils.CountInOutputBuffer(_world.EntityManager.GetBuffer<BuildingOutputSlot>(dock, true), ecsId);
        }

        float _supplyCheckedAt = -100f;
        bool  _supplyNeeded;

        /// <summary>True once a recipe of the crew world that takes the supply item is unlocked (the Dyson Node's). Checked every couple of seconds.</summary>
        bool SupplyNeeded()
        {
            if (Time.unscaledTime - _supplyCheckedAt < 2f) return _supplyNeeded;
            _supplyCheckedAt = Time.unscaledTime;
            _recipesById ??= BuildRecipes();
            bool needed = false;
            foreach (var r in _recipesById.Values)
            {
                if (r == null || r.inputs == null || r.validBuildings == null) continue;
                bool takes = false;
                foreach (var i in r.inputs) if (i.item != null && CrewSupply.IsSupplyItem(i.item.id)) { takes = true; break; }
                if (!takes) continue;
                bool crew = false;
                foreach (var b in r.validBuildings) if (b != null && b.world == WorldGate.Engineering && !b.baseOnly) { crew = true; break; }
                if (crew && RecipeAvailability.IsAvailable(r)) { needed = true; break; }
            }
            _supplyNeeded = needed;
            return needed;
        }

        /// <summary>What the dock inspector shows about the supply truck (null outside the crew world).</summary>
        public struct SupplyInfo
        {
            public CrewSupplyPhase Phase;
            public float Timer;          // OnTheRoad: seconds until it arrives
            public int   Count;          // OnTheRoad: what it would bring now; Unloading: what is left to unload
            public double Cost;          // what Count costs
            public int   AtDock;         // Ecosystems at the dock for the transporters
            public int   InStock;        // Ecosystems in Biology's stock
        }

        public bool TryGetSupply(out SupplyInfo info)
        {
            info = default;
            var run = Run;
            if (run == null || !IsLive || !FindDock(out var dock, out _)) return false;
            var cfg = Config;
            var s = run.crewSupply ?? new CrewSupplySaveData();
            var host = new SupplyHost(this, dock, cfg);
            double value = CrewItems.MoneyValue(CrewSupply.Item);
            info.Phase   = CrewSupply.Phase(cfg, s, SupplyNeeded(), value, host);
            info.Timer   = s.timer;
            info.AtDock  = host.AtDock(CrewSupply.Item);
            info.InStock = host.InStock(CrewSupply.Item);
            info.Count   = info.Phase == CrewSupplyPhase.Unloading ? s.waiting : Mathf.Min(cfg.SupplyBatch, info.InStock);
            info.Cost    = CrewSupply.Cost(cfg, info.Phase == CrewSupplyPhase.OnTheRoad && info.Count <= 0 ? cfg.SupplyBatch : info.Count, value);
            return true;
        }

        /// <summary>Dev: brings the supply truck in now (it takes its Ecosystems at the next truck step). False outside the crew world or with no truck on the road.</summary>
        public bool DevBringSupplyIn()
        {
            var s = Run?.crewSupply;
            if (!IsLive || s == null || !s.active) return false;
            s.timer = 0.001f;
            _truckAcc = TruckInterval;
            return true;
        }

        /// <summary>Dev: adds Ecosystems to the player's inventory (Biology's stock), so the supply truck has something to buy. Returns the new count, -1 when not live.</summary>
        public int DevAddEcosystems(int qty)
        {
            if (!IsLive || _inventoryQuery.IsEmptyIgnoreFilter) return -1;
            int id = CrewItems.EcsId(CrewSupply.Item);
            if (id < 0) return -1;
            var buf = _world.EntityManager.GetBuffer<InventorySlot>(_inventoryQuery.GetSingletonEntity(), false);
            SlotBufferUtils.AddToInventory(ref buf, id, qty);
            return InventoryCount(id);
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

        /// <summary>Where a truck is on its trip, for drawing it (<see cref="GetTruckViews"/>).</summary>
        public enum TruckPhase { Parked, Leaving, Arriving }

        /// <summary>A truck to draw: parked at its bay, or <see cref="Seconds"/> into its drive out or in.</summary>
        public struct TruckView
        {
            public int Bay;
            public TruckPhase Phase;
            public float Seconds;
            public int DockX, DockY, DockW, DockH;
        }

        /// <summary>
        /// Fills <paramref name="into"/> with every truck to draw: waiting or loading at its bay, full and queued to pull out,
        /// driving out to the tunnel (<see cref="CrewTrucks.LeaveDrive"/> s), or driving in with its order
        /// (<see cref="CrewTrucks.ArriveDrive"/> s). Times run on between the trucks' 4 Hz steps, so the drive is smooth.
        /// </summary>
        public void GetTruckViews(List<TruckView> into)
        {
            into.Clear();
            var run = Run;
            if (run?.crewTrucks == null || run.crewTrucks.Count == 0 || !FindDock(out var dock, out int key)) return;
            var em = _world.EntityManager;
            var cell = em.GetComponentData<GridPosition>(dock).Cell;
            int w = 3, h = 2;
            if (em.HasComponent<BuildingFootprint>(dock)) { var fp = em.GetComponentData<BuildingFootprint>(dock); w = fp.Width; h = fp.Height; }
            int bays = CrewTrucks.Bays(Config, CrewTrucks.LoadersAt(run.crew, key));
            float lag = Mathf.Clamp(_truckAcc, 0f, TruckInterval);
            foreach (var t in run.crewTrucks)
            {
                if (t == null || t.bay >= bays) continue;
                var v = new TruckView { Bay = t.bay, DockX = cell.x, DockY = cell.y, DockW = w, DockH = h };
                if (t.away <= 0f)
                {
                    if (string.IsNullOrEmpty(t.item)) continue;
                    v.Phase = TruckPhase.Parked;
                    into.Add(v);
                    continue;
                }
                float away = Mathf.Max(0f, t.away - lag);
                float drive = t.trip > 0f ? Mathf.Min(CrewTrucks.ArriveDrive, t.trip) : CrewTrucks.ArriveDrive;
                if (away <= drive && !string.IsNullOrEmpty(t.next))
                {
                    v.Phase = TruckPhase.Arriving;
                    v.Seconds = CrewTrucks.ArriveDrive * (1f - away / Mathf.Max(0.01f, drive));
                    into.Add(v);
                    continue;
                }
                if (t.trip <= 0f || t.leave < 0f) continue;
                float gone = t.trip - away;                       // seconds since it filled
                if (gone < t.leave) { v.Phase = TruckPhase.Parked; into.Add(v); continue; }
                if (gone - t.leave >= CrewTrucks.LeaveDrive || away <= drive) continue;
                v.Phase = TruckPhase.Leaving;
                v.Seconds = gone - t.leave;
                into.Add(v);
            }
        }

        /// <summary>The dock's anchor cell and footprint, for the road and its trucks. False outside the crew world.</summary>
        public bool TryGetDockRect(out RectInt rect)
        {
            rect = default;
            if (!FindDock(out var dock, out _)) return false;
            var em = _world.EntityManager;
            var cell = em.GetComponentData<GridPosition>(dock).Cell;
            int w = 3, h = 2;
            if (em.HasComponent<BuildingFootprint>(dock)) { var fp = em.GetComponentData<BuildingFootprint>(dock); w = fp.Width; h = fp.Height; }
            rect = new RectInt(cell.x, cell.y, w, h);
            return true;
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
                bool site = em.HasComponent<UnderConstruction>(e);
                if (!demon && (!IsCrewBuilding(so) || (so.id == QuartersId && !site))) continue;   // a quarters site is still a site the builders walk to
                var cell = em.GetComponentData<GridPosition>(e).Cell;
                int key = CrewRules.PosKey(cell.x, cell.y);
                bool hasRecipe = em.HasComponent<RecipeProcessData>(e) && em.GetComponentData<RecipeProcessData>(e).RecipeID >= 0;
                var hb = CrewHaulBuilding.Read(em, e, key, hasRecipe && !demon);
                if (hasRecipe && !demon && IsCrewBuilding(so))
                {
                    // C7: a furnace makes hot items; a hot-input building takes the hot ones only while they are hot.
                    _recipesById ??= BuildRecipes();
                    if (_recipesById.TryGetValue(em.GetComponentData<RecipeProcessData>(e).RecipeID, out var rec))
                    {
                        if (rec.crewHotInput) foreach (var inp in hb.Board.Inputs) if (CrewItems.IsHotEcs(inp.Item)) inp.Hot = true;
                        if (rec.outputItem != null && rec.outputItem.crewHot) hb.Board.IsFurnace = true;
                    }
                }
                int spot = _sync.SpotCell(key);
                hb.Board.HasSpot = spot >= 0;
                if (spot >= 0 && CrewNavHost.IsActive) { hb.Board.SpotX = spot % CrewNavHost.Width; hb.Board.SpotY = spot / CrewNavHost.Width; }
                hb.Board.IsDemon = demon;
                if (site)
                {
                    // C6b: the board never sees a site (no needs, no stock); the builders do (see CrewHauler.TickBuilders).
                    hb.Board.UnderConstruction = true;
                    hb.Board.BuildLeft = em.GetComponentData<UnderConstruction>(e).WorkLeft;
                    hb.Board.Priority = CrewPriority.Normal;
                    if (names != null) names[key] = NameOf(so, key);
                    else CrewNames.Ensure(run, key, so?.id);   // numbered when placed, so a site keeps its name once built
                    list.Add(hb);
                    continue;
                }
                hb.Board.Wears = IsCrewBuilding(so) && CrewWear.Wears(so.id);   // C6c: a builder on Maintain may repair it
                hb.Board.Condition = em.HasComponent<CrewCondition>(e) ? em.GetComponentData<CrewCondition>(e).Value : CrewWear.Full;
                hb.Board.IsDock = so != null && so.id == DockId;
                hb.Board.IsPile = so != null && so.id == PileId;
                hb.Board.IsLab = so != null && so.id == LabId;
                if (so != null && so.id == SiteId)
                {
                    // C11d: the megastructure site wants the current stage's parts, less what it holds (the board takes off what is on the way).
                    hb.Board.IsSite = true;
                    var bill = CurrentBill(MegastructureService.Instance);
                    if (bill != null)
                        foreach (var p in CrewMegasite.Remaining(bill, SiteHeld))
                        {
                            int ecs = CrewItems.EcsId(p.Item);
                            if (ecs >= 0) hb.Board.SiteWants.Add(new CrewLabWant { Item = ecs, Remaining = p.Qty });
                        }
                }
                if (hb.Board.IsLab)
                {
                    hb.Board.LabMode = LabMode;
                    hb.Board.LabMoney = MoneyWallet.Balance(_moneyQuery);
                    hb.Board.LabPayroll = CrewRules.Payroll(Config, run?.crew);
                    hb.Board.LabWants.AddRange(LabWants());
                }
                if (so != null && so.id == PlantId)
                {
                    // C6a: a staffed plant wants coal up to CrewPower.CoalStock; what it holds is its input buffer.
                    hb.Board.IsPlant = true;
                    hb.Board.PlantCoalItem = CrewItems.EcsId("coal");
                    hb.Board.PlantCoal = CoalHeld(em, e, hb.Board.PlantCoalItem);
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
                if (names != null) names[key] = demon ? (so != null ? so.DisplayName : "") : NameOf(so, key);
                string role = demon ? null : RoleOf(em, e);
                if (role != null && run?.crew != null)
                    foreach (var w in run.crew)
                        if (w.postPosKey == key && w.role == role) { hb.Board.Running = true; break; }
                if (!demon) CrewNames.Ensure(run, key, so?.id);
                list.Add(hb);
            }
            // Owner 2026-12-09: the board's order is creation order, so equal jobs serve older buildings first (a stable sort).
            var ordered = new List<KeyValuePair<int, CrewHaulBuilding>>(list.Count);
            for (int i = 0; i < list.Count; i++) ordered.Add(new KeyValuePair<int, CrewHaulBuilding>(i, list[i]));
            ordered.Sort((a, b) =>
            {
                int c = CrewNames.Seq(run, a.Value.Board.Key).CompareTo(CrewNames.Seq(run, b.Value.Board.Key));
                return c != 0 ? c : a.Key.CompareTo(b.Key);
            });
            for (int i = 0; i < list.Count; i++) list[i] = ordered[i].Value;
            return list;
        }

        /// <summary>
        /// What the goods held in crew buildings are worth in $ (the Statistics panel's stored row, owner 2026-12-10): outputs, inputs
        /// (input and creation buffers) and the dock's stock, each at its <c>money_value</c>. 0 when not live.
        /// </summary>
        public double StoredMoneyValue()
        {
            if (!IsLive) return 0d;
            double total = 0d;
            foreach (var hb in BuildHaulBuildings())
            {
                var b = hb.Board;
                foreach (var kv in b.Out) total += kv.Value * ItemMoney(kv.Key);
                foreach (var inp in b.Inputs) total += inp.Have * ItemMoney(inp.Item);
                foreach (var kv in b.DockStock) total += kv.Value * ItemMoney(kv.Key);
            }
            return total;
        }

        static double ItemMoney(int ecsId) => ItemDatabase.GetStatic(ecsId)?.moneyValue ?? 0d;

        // ── Transporter routes (owner 2026-12-09) ───────────────────────────

        /// <summary>A building a transporter's route can name: its anchor key, numbered name, building type and footprint anchor.</summary>
        public struct RouteChoice
        {
            public int Key;
            public string Name;
            public BuildingSO Building;
            public Entity Entity;   // for what it harvests or makes (the route tile's subtitle)
        }

        /// <summary>
        /// The buildings a transporter can pick up from (<paramref name="pickUp"/>) or deliver to, in creation order. Construction sites,
        /// poles and quarters are not listed.
        /// </summary>
        public List<RouteChoice> RouteChoices(bool pickUp)
        {
            var list = new List<RouteChoice>();
            if (!IsLive) return list;
            var em = _world.EntityManager;
            foreach (var hb in BuildHaulBuildings())
            {
                var b = hb.Board;
                if (pickUp ? !CrewRoutes.CanPickUpFrom(b) : !CrewRoutes.CanDeliverTo(b)) continue;
                var so = BuildingOf(em.GetComponentData<BuildingData>(hb.Entity).BuildingType);
                if (so == null || !CrewNames.Named(so.id)) continue;
                list.Add(new RouteChoice { Key = b.Key, Name = NameOf(so, b.Key), Building = so, Entity = hb.Entity });
            }
            return list;
        }

        /// <summary>Sets a transporter's route (0 = any). Refused for anyone who is not a transporter.</summary>
        public bool SetRoute(int workerId, int from, int to)
        {
            var w = CrewRules.Find(Run?.crew, workerId);
            if (w == null || w.role != CrewRules.Transporter || !IsLive) return false;
            if (!CrewRoutes.Set(w, from, to)) return true;
            // Now, not after the current trip: a job off the new route goes back to the board (a carried load as AbandonJob does).
            if (w.haulPhase != 0 && !CrewRoutes.Fits(from, to, w.haulSource, w.haulDest)) AbandonHaul(w.id);
            Changed(refresh: false);
            return true;
        }

        /// <summary>Each numbered crew building's anchor key and its number (the map's name plates). Single buildings are not listed.</summary>
        public void LabelledBuildings(List<KeyValuePair<int, string>> into)
        {
            into.Clear();
            var run = Run;
            if (run?.crewNames == null || !IsLive) return;
            foreach (var e in run.crewNames)
            {
                if (e == null || !CrewNames.ShowsNumber(e.building)) continue;
                into.Add(new KeyValuePair<int, string>(e.posKey, e.number.ToString()));
            }
        }

        /// <summary>
        /// Why each routed transporter without a job is waiting (the Routes tab), by worker id. Built once from the buildings' buffers.
        /// </summary>
        public Dictionary<int, (CrewJobBoard.RouteWait why, int about, int item)> RouteWaits()
        {
            var result = new Dictionary<int, (CrewJobBoard.RouteWait, int, int)>();
            var run = Run;
            if (run == null || !IsLive || _sync == null) return result;
            List<CrewBoardBuilding> boards = null;
            foreach (var w in run.crew)
            {
                if (w.role != CrewRules.Transporter || w.haulPhase != CrewHaulPhase.None || !CrewRoutes.HasRoute(w)) continue;
                if (boards == null)
                {
                    boards = new List<CrewBoardBuilding>();
                    foreach (var b in BuildHaulBuildings()) boards.Add(b.Board);
                }
                var bw = new CrewBoardWorker { Id = w.id, Level = w.level, From = w.routeFrom, To = w.routeTo };
                var why = CrewJobBoard.WhyWaiting(bw, boards, Config, out int about, out int item);
                result[w.id] = (why, about, item);
            }
            return result;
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
        readonly Dictionary<int, List<CrewWorkerSaveData>> _postIndex = new Dictionary<int, List<CrewWorkerSaveData>>();
        readonly List<CrewWorkerSaveData> _noWorkers = new List<CrewWorkerSaveData>();
        readonly List<PowerUser> _powerUsersScratch = new List<PowerUser>();

        // Fills _postIndex: post key -> the workers posted there (the lists are reused between refreshes).
        void IndexPosts(List<CrewWorkerSaveData> crew)
        {
            foreach (var l in _postIndex.Values) l.Clear();
            foreach (var w in crew)
            {
                if (w.postPosKey == CrewRules.NoPost) continue;
                if (!_postIndex.TryGetValue(w.postPosKey, out var list)) _postIndex[w.postPosKey] = list = new List<CrewWorkerSaveData>();
                list.Add(w);
            }
        }

        public void RefreshStaff()
        {
            _refreshIn = RefreshInterval;
            var run = Run;
            if (run == null || !EnsureWorld() || !MoneyWallet.IsLive(_moneyQuery)) return;
            var cfg = Config;
            var em = _world.EntityManager;
            using var entities = _buildingQuery.ToEntityArray(Allocator.Temp);
            var powerUsers = _powerUsersScratch; powerUsers.Clear();
            IndexPosts(run.crew);   // C10c: workers by post once, not a roster scan per building
            HashSet<int> arrived = null;
            if (_sync != null && CrewNavHost.IsActive)
            {
                _sync.CollectArrived(run.crew, CrewNavHost.Cache, _arrived);
                arrived = _arrived;
            }
            foreach (var e in entities)
            {
                if (!em.HasComponent<RecipeProcessData>(e) && !em.HasComponent<CollectorData>(e))
                {
                    CollectBaseUser(em, e, run, cfg, powerUsers);   // owner 2026-12-10: the dock, the lab and the quarters draw too
                    continue;
                }
                var so = BuildingOf(em.GetComponentData<BuildingData>(e).BuildingType);
                if (!IsCrewBuilding(so)) continue;
                var cell = em.GetComponentData<GridPosition>(e).Cell;
                int key = CrewRules.PosKey(cell.x, cell.y);
                var onBuilding = _postIndex.TryGetValue(key, out var posted) ? posted : _noWorkers;
                string role = RoleOf(em, e);
                // C4a: with the map up, only workers standing at their post count; without it the C2c rule (all posted) holds.
                float mult = arrived != null ? CrewRules.WorkUnits(cfg, onBuilding, role, arrived) : CrewRules.WorkUnits(cfg, onBuilding, role);
                ApplySphereLimit(em, e, so, cfg);
                // C10b: crew_work_rate scales what the production systems read; power draw and the rest keep the plain units.
                float speed = mult * cfg.WorkRate;
                if (em.HasComponent<CrewStaff>(e))
                {
                    if (!Mathf.Approximately(em.GetComponentData<CrewStaff>(e).WorkMult, speed))
                        em.SetComponentData(e, new CrewStaff { WorkMult = speed });
                }
                else em.AddComponentData(e, new CrewStaff { WorkMult = speed });
                if (em.HasComponent<UnderConstruction>(e)) continue;   // C6b: a site draws no power and is on no network
                CollectPowerUser(em, e, so, key, mult, powerUsers);
            }
            RefreshPower(em, entities, run, cfg, arrived, powerUsers);
        }

        /// <summary>
        /// C11d: a building making a sphere part stops at <c>crew_out_cap</c> plus the parts still needed (<see cref="CrewMegasite.OutputLimit"/>),
        /// so the crew can build up stock for the later stages while the sphere goes up. The limit is written into its output capacity; once nothing
        /// is needed any more a raised capacity goes back to the building's own.
        /// </summary>
        void ApplySphereLimit(EntityManager em, Entity e, BuildingSO so, CrewConfig cfg)
        {
            if (!em.HasComponent<BuildingInventoryConfig>(e) || !em.HasComponent<RecipeProcessData>(e)) return;
            int rid = em.GetComponentData<RecipeProcessData>(e).RecipeID;
            if (rid < 0) return;
            _recipesById ??= BuildRecipes();
            if (!_recipesById.TryGetValue(rid, out var r) || r.outputItem == null) return;
            int hold = SphereHold(r.outputItem.id);
            int normal = BuildingSO.OutputCapacityForLevel(so, Mathf.Max(1, em.GetComponentData<BuildingData>(e).StorageUpgradeLevel));
            var c = em.GetComponentData<BuildingInventoryConfig>(e);
            int want = hold > 0 ? CrewMegasite.OutputLimit(cfg, hold, normal) : (c.OutputCapacity > normal ? normal : c.OutputCapacity);
            if (want == c.OutputCapacity) return;
            c.OutputCapacity = want;
            em.SetComponentData(e, c);
        }

        // ── Wear and maintenance (C6c) ───────────────────────────────────────

        /// <summary>The wear reduction research gives now, 0..1 (Preventive Maintenance I-III: 0.2 each).</summary>
        public float WearReduction =>
            CrewWear.Reduction(ResearchService.Instance != null ? ResearchService.Instance.GetEffectTotal(ResearchEffectType.CrewWearReduction) : 0f);

        /// <summary>A building's condition, 0-100: 100 for one that has none (every other world, a site, a pole, a building not yet given one).</summary>
        public static float ConditionOf(EntityManager em, Entity e) =>
            e != Entity.Null && em.Exists(e) && em.HasComponent<CrewCondition>(e) ? em.GetComponentData<CrewCondition>(e).Value : CrewWear.Full;

        /// <summary>
        /// Wears every built crew building that wears (<see cref="CrewWear.Wears"/>) by the factory time since the last step, a couple of times a
        /// second on the main thread, and gives a building that has just been built (or loaded from a save without wear) its
        /// <see cref="CrewCondition"/> at 100. Only runs while the crew world is live (offline is C9).
        /// </summary>
        void TickWear(float dt)
        {
            _wearAcc += Mathf.Max(0f, dt);
            if (_wearAcc < WearInterval || !EnsureWorld()) return;
            float step = _wearAcc;
            _wearAcc = 0f;
            var em = _world.EntityManager;
            var cfg = Config;
            float reduction = WearReduction;
            using var entities = _buildingQuery.ToEntityArray(Allocator.Temp);
            foreach (var e in entities)
            {
                if (em.HasComponent<UnderConstruction>(e)) continue;
                var so = BuildingOf(em.GetComponentData<BuildingData>(e).BuildingType);
                if (!IsCrewBuilding(so) || !CrewWear.Wears(so.id)) continue;
                if (!em.HasComponent<CrewCondition>(e)) { em.AddComponentData(e, new CrewCondition { Value = CrewWear.Full }); continue; }
                float now = em.GetComponentData<CrewCondition>(e).Value;
                float worn = CrewWear.Worn(cfg, now, reduction, step);
                if (!Mathf.Approximately(worn, now)) em.SetComponentData(e, new CrewCondition { Value = worn });
            }
        }

        /// <summary>
        /// C9: wears the LIVE crew buildings by the offline wear a return from the background worked out for the active site (the saved grid
        /// was worn too, but a live world flushes over it). Never below 50%. Returns how many buildings changed.
        /// </summary>
        public int ApplyOfflineWear(IReadOnlyList<CrewWearApplied> applied, int activeSite)
        {
            if (applied == null || applied.Count == 0 || !EnsureWorld()) return 0;
            var em = _world.EntityManager;
            int changed = 0;
            foreach (var a in applied)
            {
                if (a == null || a.Site != activeSite || a.Keys == null) continue;
                var keys = new HashSet<int>(a.Keys);
                using var entities = _buildingQuery.ToEntityArray(Allocator.Temp);
                foreach (var e in entities)
                {
                    if (!em.HasComponent<CrewCondition>(e) || em.HasComponent<UnderConstruction>(e)) continue;
                    var cell = em.GetComponentData<GridPosition>(e).Cell;
                    if (!keys.Contains(CrewRules.PosKey(cell.x, cell.y))) continue;
                    float now = em.GetComponentData<CrewCondition>(e).Value;
                    float worn = CrewIdleWear.Floor(now, a.LossPerHour, a.Hours);
                    if (Mathf.Approximately(worn, now)) continue;
                    em.SetComponentData(e, new CrewCondition { Value = worn });
                    changed++;
                }
            }
            return changed;
        }

        /// <summary>The condition (0-100) of the crew building anchored at <paramref name="posKey"/>; false when it does not wear (or is a site).</summary>
        public bool TryGetCondition(int posKey, out float condition)
        {
            condition = CrewWear.Full;
            if (!TryFindBuilding(posKey / 10000, posKey % 10000, out var found) || found.PosKey != posKey) return false;
            var em = _world.EntityManager;
            if (em.HasComponent<UnderConstruction>(found.Entity)) return false;
            var so = BuildingOf(em.GetComponentData<BuildingData>(found.Entity).BuildingType);
            if (!CrewWear.Wears(so?.id)) return false;
            if (em.HasComponent<CrewCondition>(found.Entity)) condition = em.GetComponentData<CrewCondition>(found.Entity).Value;
            return true;
        }

        /// <summary>
        /// C7: the hot items the crew building anchored at <paramref name="posKey"/> needs hot ("Pig Iron") and how many loads it refused because
        /// they went cold (this session). False when its recipe takes nothing hot.
        /// </summary>
        public bool TryGetHotNeed(int posKey, out string items, out int refused)
        {
            items = ""; refused = 0;
            if (!EnsureWorld() || !TryFindBuilding(posKey / 10000, posKey % 10000, out var found) || found.PosKey != posKey) return false;
            var em = _world.EntityManager;
            if (em.HasComponent<UnderConstruction>(found.Entity) || !em.HasComponent<RecipeProcessData>(found.Entity)) return false;
            int rid = em.GetComponentData<RecipeProcessData>(found.Entity).RecipeID;
            _recipesById ??= BuildRecipes();
            if (rid < 0 || !_recipesById.TryGetValue(rid, out var rec) || !rec.crewHotInput || rec.inputs == null) return false;
            var names = new List<string>();
            foreach (var ing in rec.inputs) if (ing.item != null && ing.item.crewHot) names.Add(ing.item.DisplayName);
            if (names.Count == 0) return false;
            items = string.Join(", ", names);
            refused = _hauler != null ? _hauler.RefusedCold(posKey) : 0;
            return true;
        }

        // ── Dev commands (the playtest checklist) ────────────────────────────

        /// <summary>
        /// Dev (<c>crew perf &lt;n&gt;</c>): grows the roster to <paramref name="n"/> workers (at most the crew cap) of the hireable roles in turn, with
        /// no post, no bed check and no cost, so the owner can put a full crew on a phone. Returns the roster size; -1 outside the crew world.
        /// Payday still charges payroll: add money with <c>crew money</c> to keep them from striking.
        /// </summary>
        public int DevPerfHire(int n)
        {
            var run = Run;
            if (!IsLive || run == null) return -1;
            var cfg = Config;
            var roles = new List<string>();
            foreach (var def in cfg.Roles) if (def.hireable) roles.Add(def.id);
            if (roles.Count == 0) return run.crew.Count;
            if (run.crewNextId < 1) run.crewNextId = 1;
            int target = Mathf.Min(Mathf.Max(0, n), cfg.Cap);
            while (run.crew.Count < target)
                run.crew.Add(new CrewWorkerSaveData { id = run.crewNextId++, role = roles[run.crew.Count % roles.Count], level = 1, postPosKey = CrewRules.NoPost });
            Changed();
            return run.crew.Count;
        }

        /// <summary>Dev: adds <paramref name="amount"/> $ (held and lifetime, as any earning). Refused outside the crew world or for a non-positive amount.</summary>
        public CrewResult DevAddMoney(double amount)
        {
            if (!IsLive || !(amount > 0d)) return CrewResult.NotLive;
            return MoneyWallet.Earn(_moneyQuery, amount) ? CrewResult.Ok : CrewResult.NotLive;
        }

        /// <summary>Dev: sets the condition (0-100) of every built crew building that wears. Returns how many changed; -1 outside the crew world.</summary>
        public int DevSetWear(float condition)
        {
            if (!IsLive) return -1;
            condition = Mathf.Clamp(condition, 0f, CrewWear.Full);
            var em = _world.EntityManager;
            var wearing = new List<Entity>();
            using var entities = _buildingQuery.ToEntityArray(Allocator.Temp);
            foreach (var e in entities)
            {
                if (em.HasComponent<UnderConstruction>(e)) continue;
                var so = BuildingOf(em.GetComponentData<BuildingData>(e).BuildingType);
                if (IsCrewBuilding(so) && CrewWear.Wears(so.id)) wearing.Add(e);
            }
            return ApplyCondition(em, wearing, condition);
        }

        /// <summary>Gives each entity <see cref="CrewCondition"/> = <paramref name="condition"/> (adds the component where it has none). Returns how many.</summary>
        internal static int ApplyCondition(EntityManager em, IEnumerable<Entity> entities, float condition)
        {
            int n = 0;
            foreach (var e in entities)
            {
                if (!em.Exists(e)) continue;
                if (em.HasComponent<CrewCondition>(e)) em.SetComponentData(e, new CrewCondition { Value = condition });
                else em.AddComponentData(e, new CrewCondition { Value = condition });
                n++;
            }
            return n;
        }

        /// <summary>Takes <see cref="UnderConstruction"/> off each site entity, as the builders do on the last unit of work. Returns how many.</summary>
        internal static int CompleteSites(EntityManager em, IEnumerable<Entity> sites)
        {
            int n = 0;
            foreach (var e in sites)
            {
                if (!em.Exists(e) || !em.HasComponent<UnderConstruction>(e)) continue;
                em.RemoveComponent<UnderConstruction>(e);
                n++;
            }
            return n;
        }

        /// <summary>Dev: finishes every construction site now. Returns how many; -1 outside the crew world.</summary>
        public int DevFinishSites()
        {
            if (!IsLive) return -1;
            using var entities = _siteQuery.ToEntityArray(Allocator.Temp);
            int n = CompleteSites(_world.EntityManager, entities.ToArray());
            if (n > 0)
            {
                RefreshStaff();
                OnRosterChanged?.Invoke();
                SaveManager.Instance?.SaveLocal();
            }
            return n;
        }

        /// <summary>Dev: brings every away truck in now (it arrives with an order at the next truck step). Returns how many; -1 outside the crew world.</summary>
        public int DevBringTrucksIn()
        {
            if (!IsLive) return -1;
            int n = CrewTrucks.BringIn(Run?.crewTrucks, Bays);
            if (n > 0) _truckAcc = TruckInterval;   // the next frame steps the trucks, so they arrive at once
            return n;
        }

        /// <summary>Sets a builder's mode (<see cref="CrewWear.ModeBuild"/> or <see cref="CrewWear.ModeMaintain"/>); it picks a fresh target. False when there is no such builder.</summary>
        public bool SetBuilderMode(int id, int mode)
        {
            if (!IsLive) return false;
            var w = CrewRules.Find(Run?.crew, id);
            if (w == null || w.role != CrewRules.Builder) return false;
            mode = mode == CrewWear.ModeMaintain ? CrewWear.ModeMaintain : CrewWear.ModeBuild;
            if (w.buildMode == mode) return true;
            w.buildMode = mode;
            w.buildSite = 0;
            OnRosterChanged?.Invoke();
            return true;
        }

        // ── Power (C6a) ──────────────────────────────────────────────────────

        /// <summary>A crew building of power class 1-3 or 0 as the power step sees it (the entity to write, its footprint, its draw).</summary>
        struct PowerUser
        {
            public Entity Entity;
            public int    Key, Class;
            public CrewPowerUser Rules;
        }

        /// <summary>What the inspector shows for a crew building that needs power (from the last refresh).</summary>
        public struct BuildingPower
        {
            public int   Class;         // 0 = needs none
            public float Draw;          // eV it draws while working
            public bool  Working;
            public bool  OnNetwork;
            public float Ratio;         // the speed power gives it (CrewPower.BuildingRatio: 0 with no network, at least crew_hand_ratio by hand)
            public float Supply, Demand;
        }

        /// <summary>What the inspector shows for a coal power plant (from the last refresh).</summary>
        public struct PlantPower
        {
            public int   Posted;          // operators posted on it
            public int   Slots;
            public float OperatorUnits;   // work units of the ones standing at their post and not on strike
            public int   Coal;            // coal held
            public float Supply;          // eV it makes now
            public float NetworkSupply, NetworkDemand;
        }

        CrewPowerSolution _solution;
        readonly Dictionary<int, BuildingPower> _buildingPower = new Dictionary<int, BuildingPower>();
        readonly Dictionary<int, PlantPower> _plantPower = new Dictionary<int, PlantPower>();
        readonly Dictionary<int, Entity> _plantEntities = new Dictionary<int, Entity>();
        readonly Dictionary<int, float> _coalCarry = new Dictionary<int, float>();   // per network (its first plant's key): coal owed, under 1

        List<CrewPowerNode> _powerNodes;
        List<CrewPowerUser> _powerRules;

        /// <summary>A pole the map draws (owner 2026-12-10, concept B): the plant's main H-frame, a Power Pole (its own building), or the service
        /// pole at the back corner of a building that draws power, lit while its network makes power.</summary>
        public struct PowerPoleView
        {
            public const byte Main = 0, Relay = 1, Service = 2;
            public int  Key, MinX, MinY, MaxX, MaxY;
            public byte Kind;
            public bool Lit;
        }

        /// <summary>A wire between two poles; <see cref="Live"/> while its network makes power and (to a building) the building is drawing.</summary>
        public struct PowerWireView
        {
            public int  From, To;
            public bool Live;
        }

        /// <summary>The poles and wires of the last power solve (<see cref="CrewPower.Wires"/>), for the map.</summary>
        public void GetPowerLines(List<PowerPoleView> poles, List<PowerWireView> wires)
        {
            poles.Clear();
            wires.Clear();
            if (_solution == null || _powerNodes == null || _powerRules == null) return;
            foreach (var nd in _powerNodes)
            {
                if (nd.UnderConstruction) continue;
                int ni = -1;
                for (int i = 0; i < _solution.Networks.Count && ni < 0; i++) if (_solution.Networks[i].NodeKeys.Contains(nd.Key)) ni = i;
                poles.Add(new PowerPoleView
                {
                    Key = nd.Key, MinX = nd.MinX, MinY = nd.MinY, MaxX = nd.MaxX, MaxY = nd.MaxY,
                    Kind = nd.IsPlant ? PowerPoleView.Main : PowerPoleView.Relay, Lit = ni >= 0 && _solution.Networks[ni].Supply > 0f,
                });
            }
            var working = new HashSet<int>();
            foreach (var u in _powerRules)
            {
                if (u.UnderConstruction) continue;
                if (u.Working) working.Add(u.Key);
                var net = _solution.NetworkFor(u.Key);
                poles.Add(new PowerPoleView
                {
                    Key = u.Key, MinX = u.MinX, MinY = u.MinY, MaxX = u.MaxX, MaxY = u.MaxY,
                    Kind = PowerPoleView.Service, Lit = net != null && net.Supply > 0f,
                });
            }
            foreach (var w in CrewPower.Wires(_powerNodes, _powerRules, _solution))
            {
                bool on = _solution.Networks[w.Network].Supply > 0f && (!w.ToUser || working.Contains(w.To));
                wires.Add(new PowerWireView { From = w.From, To = w.To, Live = on });
            }
        }

        /// <summary>The crew world's power at a glance (the HUD strip): eV made and drawn over every network, buildings that need power with no
        /// network, and networks drawing more than they make.</summary>
        public struct PowerTotals
        {
            public float Supply, Demand;
            public int   Unpowered, ShortNetworks;
        }

        /// <summary>
        /// Sums the last power solve (owner 2026-12-10: the strip showed the plants' supply but 0 used, because crew buildings draw through
        /// this network, not the eV grid's PowerConsumer). False before the first solve.
        /// </summary>
        public bool TryGetPowerTotals(out PowerTotals totals)
        {
            totals = default;
            if (_solution == null) return false;
            foreach (var net in _solution.Networks)
            {
                totals.Supply += net.Supply;
                totals.Demand += net.Demand;
                if (net.Demand > net.Supply + 0.001f) totals.ShortNetworks++;
            }
            foreach (var bp in _buildingPower.Values) if (bp.Class > 0 && !bp.OnNetwork) totals.Unpowered++;
            return true;
        }

        /// <summary>The power of the crew building anchored at <paramref name="posKey"/>, from the last refresh (false: it needs none or is not known).</summary>
        public bool TryGetBuildingPower(int posKey, out BuildingPower power) => _buildingPower.TryGetValue(posKey, out power) && power.Class > 0;

        /// <summary>The state of the plant anchored at <paramref name="posKey"/>, from the last refresh.</summary>
        public bool TryGetPlantPower(int posKey, out PlantPower power) => _plantPower.TryGetValue(posKey, out power);

        static int CoalHeld(EntityManager em, Entity e, int coalId) =>
            coalId < 0 || !em.HasBuffer<BuildingInputSlot>(e) ? 0 : SlotBufferUtils.CountInInputBuffer(em.GetBuffer<BuildingInputSlot>(e, true), coalId);

        // A crew building that runs a recipe or harvests: its power class, draw, footprint, and whether it is working now.
        void CollectPowerUser(EntityManager em, Entity e, BuildingSO so, int key, float staffMult, List<PowerUser> into)
        {
            int cls = 0;
            bool collector = em.HasComponent<CollectorData>(e);
            RecipeProcessData rp = default;
            bool hasRecipe = em.HasComponent<RecipeProcessData>(e);
            if (hasRecipe)
            {
                rp = em.GetComponentData<RecipeProcessData>(e);
                if (rp.RecipeID >= 0)
                {
                    _recipesById ??= BuildRecipes();
                    if (_recipesById.TryGetValue(rp.RecipeID, out var r)) cls = r.crewPower;
                }
            }
            if (collector && cls <= 0) cls = CrewPower.Harvester;   // owner 2026-12-10: a harvester pulls a little too
            // An upgraded building draws more: half as fast as its output grows at the default crew_draw_level_share.
            float speed = BuildingSO.ProductionSpeedForLevel(so, Mathf.Max(1, em.GetComponentData<BuildingData>(e).UpgradeLevel));
            var cell = em.GetComponentData<GridPosition>(e).Cell;
            int w = 1, h = 1;
            if (em.HasComponent<BuildingFootprint>(e)) { var fp = em.GetComponentData<BuildingFootprint>(e); w = fp.Width; h = fp.Height; }
            int total = 0;
            if (em.HasBuffer<BuildingOutputSlot>(e))
            {
                var outs = em.GetBuffer<BuildingOutputSlot>(e, true);
                for (int i = 0; i < outs.Length; i++) total += outs[i].Quantity;
            }
            int cap = em.HasComponent<BuildingInventoryConfig>(e) ? em.GetComponentData<BuildingInventoryConfig>(e).OutputCapacity : int.MaxValue;
            bool active = !em.HasComponent<BuildingData>(e) || em.GetComponentData<BuildingData>(e).IsActive;
            bool crafter = !collector && hasRecipe && rp.RecipeID >= 0;
            // Only a working building draws (the same rule as Physics, WorkDemand), and one nobody staffs is not working.
            bool working = staffMult > 0f && !CrewWear.IsBroken(ConditionOf(em, e)) && WorkDemand.Wants(em.HasComponent<InputOff>(e), active, collector, crafter, rp.IsCrafting, rp.InputsSatisfied, total, cap);
            into.Add(new PowerUser
            {
                Entity = e, Key = key, Class = cls,
                Rules = new CrewPowerUser { Key = key, MinX = cell.x, MinY = cell.y, MaxX = cell.x + w - 1, MaxY = cell.y + h - 1, Draw = CrewPower.Draw(Config, cls, speed), Working = working },
            });
        }

        /// <summary>
        /// The base buildings that draw (owner 2026-12-10): the dock while a truck is parked and loaders are posted, the lab while a crew
        /// research runs, the quarters always. A site or a broken building draws nothing.
        /// </summary>
        void CollectBaseUser(EntityManager em, Entity e, CurrentRunData run, CrewConfig cfg, List<PowerUser> into)
        {
            if (!em.HasComponent<BuildingData>(e) || !em.HasComponent<GridPosition>(e) || em.HasComponent<UnderConstruction>(e)) return;
            var so = BuildingOf(em.GetComponentData<BuildingData>(e).BuildingType);
            if (so == null) return;
            int cls = so.id == DockId ? CrewPower.Dock : so.id == LabId ? CrewPower.Lab : so.id == QuartersId ? CrewPower.Quarters : 0;
            if (cls == 0) return;
            var cell = em.GetComponentData<GridPosition>(e).Cell;
            int key = CrewRules.PosKey(cell.x, cell.y);
            int w = 1, h = 1;
            if (em.HasComponent<BuildingFootprint>(e)) { var fp = em.GetComponentData<BuildingFootprint>(e); w = fp.Width; h = fp.Height; }
            bool working = cls == CrewPower.Quarters || (cls == CrewPower.Dock ? DockLoading(cfg, run, key) : LabResearching());
            if (CrewWear.IsBroken(ConditionOf(em, e))) working = false;
            into.Add(new PowerUser
            {
                Entity = e, Key = key, Class = cls,
                Rules = new CrewPowerUser { Key = key, MinX = cell.x, MinY = cell.y, MaxX = cell.x + w - 1, MaxY = cell.y + h - 1, Draw = CrewPower.Draw(cfg, cls), Working = working },
            });
        }

        /// <summary>True while a truck is parked at one of the dock's bays and a loader is posted there.</summary>
        internal static bool DockLoading(CrewConfig cfg, CurrentRunData run, int dockKey)
        {
            if (run?.crewTrucks == null || run.crew == null) return false;
            int loaders = CrewTrucks.LoadersAt(run.crew, dockKey);
            if (loaders <= 0) return false;
            int bays = CrewTrucks.Bays(cfg, loaders);
            foreach (var t in run.crewTrucks)
                if (t != null && t.bay < bays && t.away <= 0f && !string.IsNullOrEmpty(t.item)) return true;
            return false;
        }

        static bool LabResearching()
        {
            var all = ResearchDeliveries.All;
            if (all == null) return false;
            foreach (var r in all) if (r != null && ResearchRunning(r.id)) return true;
            return false;
        }

        /// <summary>The dock's speed from power: its network's ratio, never below crew_hand_ratio (loaders load by hand); 1 before the first solve.</summary>
        float DockPowerRatio(int dockKey) => _buildingPower.TryGetValue(dockKey, out var bp) && bp.Class > 0 ? bp.Ratio : 1f;

        /// <summary>
        /// Finds the plants and poles, sums each plant's supply, solves the networks (<see cref="CrewPower.Solve"/>) and writes every
        /// crew building's <see cref="CrewPowered"/> ratio. Also keeps the plants' <see cref="PowerNodeData"/> in step so the proximity
        /// grid's overlay shows them live. Runs with the staffing refresh, a few times a second.
        /// </summary>
        void RefreshPower(EntityManager em, NativeArray<Entity> entities, CurrentRunData run, CrewConfig cfg, HashSet<int> arrived, List<PowerUser> users)
        {
            var nodes = new List<CrewPowerNode>();
            _plantPower.Clear();
            _plantEntities.Clear();
            int coalId = CrewItems.EcsId("coal");
            var onBuilding = new List<CrewWorkerSaveData>();
            foreach (var e in entities)
            {
                var so = BuildingOf(em.GetComponentData<BuildingData>(e).BuildingType);
                if (so == null || (so.id != PlantId && so.id != PoleId)) continue;
                if (em.HasComponent<UnderConstruction>(e)) continue;   // C6b: a site supplies nothing and relays nothing
                var cell = em.GetComponentData<GridPosition>(e).Cell;
                int key = CrewRules.PosKey(cell.x, cell.y);
                int w = 1, h = 1;
                if (em.HasComponent<BuildingFootprint>(e)) { var fp = em.GetComponentData<BuildingFootprint>(e); w = fp.Width; h = fp.Height; }
                var node = new CrewPowerNode
                {
                    Key = key, MinX = cell.x, MinY = cell.y, MaxX = cell.x + w - 1, MaxY = cell.y + h - 1,
                    Influence = BuildingSO.InfluenceRadiusForLevel(so, 1), Link = BuildingSO.LinkRadiusForLevel(so, 1),
                    IsPlant = so.id == PlantId,
                };
                if (node.IsPlant)
                {
                    onBuilding.Clear();
                    int posted = 0;
                    foreach (var wk in run.crew) if (wk.postPosKey == key) { onBuilding.Add(wk); if (wk.role == CrewRules.Operator) posted++; }
                    float units = arrived != null ? CrewRules.WorkUnits(cfg, onBuilding, CrewRules.Operator, arrived) : CrewRules.WorkUnits(cfg, onBuilding, CrewRules.Operator);
                    int coal = CoalHeld(em, e, coalId);
                    node.Supply = CrewPower.PlantSupply(cfg, units, coal, ConditionOf(em, e));   // C6c: a worn plant makes less, a broken one nothing
                    _plantPower[key] = new PlantPower { Posted = posted, Slots = cfg.PlantSlots, OperatorUnits = units, Coal = coal, Supply = node.Supply };
                    _plantEntities[key] = e;
                    // The proximity grid's own node mirrors the plant: live (a generator) while it makes power, so the overlay and
                    // PowerGridSystem's links agree with this solution. Crew buildings carry no PowerConsumer, so nothing else reads it.
                    if (em.HasComponent<PowerNodeData>(e))
                    {
                        var pn = em.GetComponentData<PowerNodeData>(e);
                        if (!Mathf.Approximately(pn.MaxEV, node.Supply)) { pn.MaxEV = node.Supply; pn.CurrentEV = node.Supply; em.SetComponentData(e, pn); }
                    }
                }
                nodes.Add(node);
            }

            var rules = new List<CrewPowerUser>(users.Count);
            foreach (var u in users) if (u.Class > 0) rules.Add(u.Rules);
            _solution = CrewPower.Solve(nodes, rules);
            _powerNodes = nodes;
            _powerRules = rules;

            _buildingPower.Clear();
            foreach (var u in users)
            {
                var net = u.Class > 0 ? _solution.NetworkFor(u.Key) : null;
                float ratio = CrewPower.BuildingRatio(u.Class, net, cfg.HandRatio);
                _buildingPower[u.Key] = new BuildingPower
                {
                    Class = u.Class, Draw = u.Rules.Draw, Working = u.Rules.Working, OnNetwork = net != null, Ratio = net != null ? ratio : 0f,
                    Supply = net?.Supply ?? 0f, Demand = net?.Demand ?? 0f,
                };
                if (em.HasComponent<CrewPowered>(u.Entity))
                {
                    if (!Mathf.Approximately(em.GetComponentData<CrewPowered>(u.Entity).Ratio, ratio)) em.SetComponentData(u.Entity, new CrewPowered { Ratio = ratio });
                }
                else em.AddComponentData(u.Entity, new CrewPowered { Ratio = ratio });
            }
            foreach (var net in _solution.Networks)
                foreach (int pk in net.PlantKeys)
                    if (_plantPower.TryGetValue(pk, out var pp)) { pp.NetworkSupply = net.Supply; pp.NetworkDemand = net.Demand; _plantPower[pk] = pp; }
        }

        /// <summary>
        /// Burns the coal for the power used (<see cref="CrewPower.CoalPerSecond"/>) from the plants of each network that hold coal, one unit at a
        /// time from the plant holding the most, on the main thread (as the hauler's drops). Fractions carry over between ticks.
        /// </summary>
        readonly List<int> _heldScratch = new List<int>();   // C10c: was a new List every frame

        void TickPowerPlants(float dt)
        {
            if (_solution == null || dt <= 0f || !EnsureWorld()) return;
            var em = _world.EntityManager;
            int coalId = CrewItems.EcsId("coal");
            if (coalId < 0) return;
            var cfg = Config;
            var held = _heldScratch;
            foreach (var net in _solution.Networks)
            {
                if (net.PlantKeys.Count == 0) continue;
                int netKey = net.PlantKeys[0];
                float carry = (_coalCarry.TryGetValue(netKey, out var c) ? c : 0f) + CrewPower.CoalPerSecond(cfg, net.Supply, net.Demand) * dt;
                while (carry >= 1f)
                {
                    held.Clear();
                    foreach (int pk in net.PlantKeys)
                        held.Add(_plantEntities.TryGetValue(pk, out var pe) && em.Exists(pe) ? CoalHeld(em, pe, coalId) : 0);
                    int pick = CrewPower.PickPlant(held);
                    if (pick < 0) { carry = 0f; break; }
                    var plant = _plantEntities[net.PlantKeys[pick]];
                    SlotBufferUtils.RemoveFromInputBuffer(em.GetBuffer<BuildingInputSlot>(plant), coalId, 1);
                    carry -= 1f;
                }
                _coalCarry[netKey] = carry;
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
            _poweredQuery  = em.CreateEntityQuery(ComponentType.ReadOnly<CrewPowered>());
            _siteQuery     = em.CreateEntityQuery(ComponentType.ReadOnly<UnderConstruction>(), ComponentType.ReadOnly<GridPosition>());
            _inventoryQuery = em.CreateEntityQuery(ComponentType.ReadOnly<PlayerInventoryTag>(), ComponentType.ReadWrite<InventorySlot>());
            return true;
        }
    }
}
