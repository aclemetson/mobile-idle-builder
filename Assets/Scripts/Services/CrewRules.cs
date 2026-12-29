using System;
using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>Why a crew action was refused (or Ok).</summary>
    public enum CrewResult
    {
        Ok,
        NotLive,          // the crew world is not the live world
        NotFound,         // no such worker
        UnknownRole,
        NoBed,            // the crew fills every bed: build crew quarters
        CantCoverPayday,  // money would not cover the next payday
        NotEnoughMoney,   // can't pay the promotion fee
        MaxLevel,
        SlotsFull,
        WrongRole,        // the building needs another role (or has no jobs)
        NoBuilding,       // nothing to staff at that spot
    }

    /// <summary>The crew rules as numbers (game_config crew_* and crew_roles). <see cref="Default"/> is the spec's values.</summary>
    public sealed class CrewConfig
    {
        public float PaydaySeconds    = 60f;
        public float SalaryGrowth     = 1.25f;
        public float PromoPaydays     = 10f;
        public float PromoEffect      = 1f;
        public int   MaxLevel         = 5;
        public int   SlotsPerBuilding = 2;
        public int   BaseBeds         = 10;
        public int   BedsPerQuarters  = 20;
        public int   Cap              = 100;
        public float WalkSpeed        = 0.4f;   // tiles/s a site worker walks (C4a)
        public float HaulSpeed        = 0.2f;   // tiles/s a transporter walks (C4b)
        public float WalkBonusPerLevel = 0.25f; // walk speed a promoted transporter gains per level above 1 (C10a)
        public float WorkRate         = 2f;     // C10b: site work per work unit on a recipe or a harvest (the crew sim's workRate); builders, hauling, loading and power are not scaled
        public int   CartCapacity     = 8;      // items a level-1 transporter carries (C4b)
        public int   BufferUnits      = 5;      // stock kept at a consumer before selling the rest (C4b)
        public float TruckTurnaround  = 60f;    // s a truck is away before it comes back with a new order (C5a)
        public int   OrderSize        = 20;     // items in one truck order
        public int   OrderSpan        = 2;      // orders ask for products within this many chain steps of the newest
        public float LoadRate         = 0.5f;   // items/s a level-1 loader loads
        public float OrderPremium     = 0.1f;   // order pay = qty x money_value x (1 + this x chain depth)
        public int   LoadersPerBay    = 2;      // bays = min(4, 1 + loaders / this)
        public int   PileCapacity     = 100;    // items a storage pile holds, in any mix
        public float GoodsStartAt     = 0.2f;   // Auto lab mode: haul a research's goods once money >= this x its money cost + 2 paydays (C5b)
        public float EvPerOperator    = 200f;   // eV a level-1 operator makes at a plant that holds coal (C6a)
        public float DrawEv           = 100f;   // power class 1 draw
        public float DrawEvElectro    = 300f;   // class 2 (electrolysis)
        public float DrawEvAntimatter = 500f;   // class 3 (antimatter cell)
        public float DrawEvHarvester  = 25f;    // a harvester while it mines (owner 2026-12-10)
        public float DrawEvDock       = 50f;    // the truck dock while a truck is parked and loaders are posted
        public float DrawEvLab        = 50f;    // the research lab while a crew research runs
        public float DrawEvQuarters   = 10f;    // crew quarters, always (lights)
        public float DrawLevelShare   = 0.5f;   // an upgraded building draws 1 + this x (its upgrade speed - 1)
        public float HandRatio        = 0.5f;   // a harvester or the dock with no power works by hand at this speed
        public float CoalUse          = 0.3f;   // coal burned per 100 eV used, per minute
        public int   PlantSlots       = 3;      // operator slots of a coal power plant
        public int   PlantCost        = 5000;   // $ for a plant past the free first one
        public float BuildWork        = 30f;    // builder-seconds a new crew building takes to put up (C6b)
        public float WearRate         = 15f;    // condition points a built crew building loses an hour (C6c)
        public float MaintainRate     = 2f;     // condition points a level-1 builder on Maintain repairs a minute (C6c)
        public float HeatSeconds      = 120f;   // seconds of heat a hot load picked up at a furnace starts with (C7)
        public float SupplyTrip       = 300f;   // s between Ecosystem supply trucks (C11c)
        public int   SupplyBatch      = 10;     // Ecosystems one supply truck brings at most (C11c)
        public float SupplyPrice      = 1f;     // x the Ecosystem's money_value per Ecosystem (C11c)
        public float StageBuildWork   = 1800f;  // builder-seconds a Dyson Sphere stage takes to put up once its parts are on site (C11d)
        public int   OutCap           = 20;     // output stock a sphere-part maker stops at, plus the parts still needed (C11d)
        public float VeinPrice        = 0.8f;  // share of money_value the dock's spot sale pays (crew_vein_price)
        public CrewRoleDef[] Roles    = DefaultRoles();

        public static CrewConfig Default => new CrewConfig();

        public static CrewRoleDef[] DefaultRoles() => new[]
        {
            new CrewRoleDef { id = CrewRules.Miner,       salary = 15f, hireable = true },
            new CrewRoleDef { id = CrewRules.Smelter,     salary = 25f, hireable = true },
            new CrewRoleDef { id = CrewRules.Forger,      salary = 30f, hireable = true },
            new CrewRoleDef { id = CrewRules.Operator,    salary = 15f, hireable = true },
            new CrewRoleDef { id = CrewRules.Transporter, salary = 10f, hireable = true },
            new CrewRoleDef { id = CrewRules.Loader,      salary = 10f, hireable = true },
            new CrewRoleDef { id = CrewRules.Builder,     salary = 12f, hireable = true },
        };

        /// <summary>The imported config asset, or <see cref="Default"/> where a field is unset (tests, old assets).</summary>
        public static CrewConfig From(GameConfigSO so)
        {
            var c = new CrewConfig();
            if (so == null) return c;
            if (so.crewPaydaySeconds > 0f)    c.PaydaySeconds    = so.crewPaydaySeconds;
            if (so.crewSalaryGrowth > 0f)     c.SalaryGrowth     = so.crewSalaryGrowth;
            if (so.crewPromoPaydays > 0f)     c.PromoPaydays     = so.crewPromoPaydays;
            if (so.crewPromoEffect > 0f)      c.PromoEffect      = so.crewPromoEffect;
            if (so.crewMaxLevel > 0)          c.MaxLevel         = so.crewMaxLevel;
            if (so.crewSlotsPerBuilding > 0)  c.SlotsPerBuilding = so.crewSlotsPerBuilding;
            if (so.crewBaseBeds > 0)          c.BaseBeds         = so.crewBaseBeds;
            if (so.crewBedsPerQuarters > 0)   c.BedsPerQuarters  = so.crewBedsPerQuarters;
            if (so.crewCap > 0)               c.Cap              = so.crewCap;
            if (so.crewWalkSpeed > 0f)        c.WalkSpeed        = so.crewWalkSpeed;
            if (so.crewHaulSpeed > 0f)        c.HaulSpeed        = so.crewHaulSpeed;
            if (so.crewWalkBonusPerLevel >= 0f) c.WalkBonusPerLevel = so.crewWalkBonusPerLevel;
            if (so.crewWorkRate > 0f)         c.WorkRate         = so.crewWorkRate;
            if (so.crewCartCapacity > 0)      c.CartCapacity     = so.crewCartCapacity;
            if (so.crewBufferUnits > 0)       c.BufferUnits      = so.crewBufferUnits;
            if (so.crewTruckTurnaround > 0f)  c.TruckTurnaround  = so.crewTruckTurnaround;
            if (so.crewOrderSize > 0)         c.OrderSize        = so.crewOrderSize;
            if (so.crewOrderSpan > 0)         c.OrderSpan        = so.crewOrderSpan;
            if (so.crewLoadRate > 0f)         c.LoadRate         = so.crewLoadRate;
            if (so.crewOrderPremium > 0f)     c.OrderPremium     = so.crewOrderPremium;
            if (so.crewLoadersPerBay > 0)     c.LoadersPerBay    = so.crewLoadersPerBay;
            if (so.crewPileCapacity > 0)      c.PileCapacity     = so.crewPileCapacity;
            if (so.crewGoodsStartAt > 0f)     c.GoodsStartAt     = so.crewGoodsStartAt;
            if (so.crewVeinPrice > 0f)        c.VeinPrice        = so.crewVeinPrice;
            if (so.crewEvPerOperator > 0f)    c.EvPerOperator    = so.crewEvPerOperator;
            if (so.crewDrawEv > 0f)           c.DrawEv           = so.crewDrawEv;
            if (so.crewDrawEvElectro > 0f)    c.DrawEvElectro    = so.crewDrawEvElectro;
            if (so.crewDrawEvAntimatter > 0f) c.DrawEvAntimatter = so.crewDrawEvAntimatter;
            if (so.crewDrawEvHarvester > 0f)  c.DrawEvHarvester  = so.crewDrawEvHarvester;
            if (so.crewDrawEvDock > 0f)       c.DrawEvDock       = so.crewDrawEvDock;
            if (so.crewDrawEvLab > 0f)        c.DrawEvLab        = so.crewDrawEvLab;
            if (so.crewDrawEvQuarters > 0f)   c.DrawEvQuarters   = so.crewDrawEvQuarters;
            if (so.crewDrawLevelShare > 0f)   c.DrawLevelShare   = so.crewDrawLevelShare;
            if (so.crewHandRatio > 0f)        c.HandRatio        = so.crewHandRatio;
            if (so.crewCoalUse > 0f)          c.CoalUse          = so.crewCoalUse;
            if (so.crewPlantSlots > 0)        c.PlantSlots       = so.crewPlantSlots;
            if (so.crewPlantCost > 0)         c.PlantCost        = so.crewPlantCost;
            if (so.crewBuildWork > 0f)        c.BuildWork        = so.crewBuildWork;
            if (so.crewWearRate > 0f)         c.WearRate         = so.crewWearRate;
            if (so.crewMaintainRate > 0f)     c.MaintainRate     = so.crewMaintainRate;
            if (so.crewHeatSeconds > 0f)      c.HeatSeconds      = so.crewHeatSeconds;
            if (so.crewSupplyTrip > 0f)       c.SupplyTrip       = so.crewSupplyTrip;
            if (so.crewSupplyBatch > 0)       c.SupplyBatch      = so.crewSupplyBatch;
            if (so.crewSupplyPrice > 0f)      c.SupplyPrice      = so.crewSupplyPrice;
            if (so.crewStageBuildWork > 0f)   c.StageBuildWork   = so.crewStageBuildWork;
            if (so.crewOutCap > 0)            c.OutCap           = so.crewOutCap;
            if (so.crewRoles != null && so.crewRoles.Length > 0) c.Roles = so.crewRoles;
            return c;
        }

        /// <summary>The live config: the game config asset when the bootstrap is up, else the defaults.</summary>
        public static CrewConfig Current => From(GameBootstrap.Instance != null ? GameBootstrap.Instance.gameConfig : null);

        public bool TryRole(string id, out CrewRoleDef role)
        {
            if (Roles != null && !string.IsNullOrEmpty(id))
                foreach (var r in Roles)
                    if (r.id == id) { role = r; return true; }
            role = default;
            return false;
        }
    }

    /// <summary>What one payday did (see <see cref="CrewRules.Payday"/>).</summary>
    public struct PaydayResult
    {
        public double Payroll;          // what the whole crew was owed
        public double Paid;             // what was paid out (the workers who were not on strike)
        public double MoneyAfter;
        public List<int> Strikers;      // ids of the workers on strike, newest first (empty = everyone paid)
    }

    /// <summary>
    /// The crew's rules as plain static functions, no Unity, fully unit-tested (C2c; docs/agents/tasks/archive/crew-c2c-workers-payroll.md).
    /// <see cref="CrewService"/> wraps them with the wallet, the buildings and the save. The roster is
    /// <c>CurrentRunData.crew</c>. Behaviour mirrors <c>EngSim</c> where it fits, with the C2 choices: a cash hire gate and
    /// a free-bed base.
    /// </summary>
    public static class CrewRules
    {
        public const string Miner = "miner", Smelter = "smelter", Forger = "forger", Operator = "operator",
                            Transporter = "transporter", Loader = "loader", Builder = "builder";

        public const int NoPost = -1;

        /// <summary>A building's anchor cell as the save keys it: <c>x * 10000 + y</c> (BuildingSaveData.buildingPosKey).</summary>
        public static int PosKey(int x, int y) => x * 10000 + y;

        // ── Money ────────────────────────────────────────────────────────────

        /// <summary>Salary per minute of a worker of <paramref name="role"/> at <paramref name="level"/>: base x growth^(level-1).</summary>
        public static double Salary(CrewConfig c, string role, int level)
        {
            if (!c.TryRole(role, out var def)) return 0d;
            return def.salary * Math.Pow(c.SalaryGrowth, Math.Max(1, level) - 1);
        }

        /// <summary>
        /// A building moved from <paramref name="oldKey"/> to <paramref name="newKey"/>: its workers' posts follow it, so a
        /// moved building keeps its crew (posts are keyed by the anchor cell). Returns how many posts moved.
        /// </summary>
        public static int MovePosts(IList<CrewWorkerSaveData> roster, int oldKey, int newKey)
        {
            if (roster == null || oldKey == newKey || oldKey < 0) return 0;
            int moved = 0;
            for (int i = 0; i < roster.Count; i++)
                if (roster[i] != null && roster[i].postPosKey == oldKey) { roster[i].postPosKey = newKey; moved++; }
            return moved;
        }

        /// <summary>True when anyone on the roster has <paramref name="role"/> (the crew tutorial's "crew_transporter_hired").</summary>
        public static bool HasRole(IReadOnlyList<CrewWorkerSaveData> roster, string role)
        {
            if (roster == null) return false;
            for (int i = 0; i < roster.Count; i++)
                if (roster[i] != null && roster[i].role == role) return true;
            return false;
        }

        /// <summary>The whole crew's pay for one payday, strikers included.</summary>
        public static double Payroll(CrewConfig c, IReadOnlyList<CrewWorkerSaveData> roster)
        {
            double sum = 0d;
            if (roster != null)
                foreach (var w in roster) sum += Salary(c, w.role, w.level);
            return sum;
        }

        /// <summary>Beds: the free base plus each crew quarters, never above the cap.</summary>
        public static int Beds(CrewConfig c, int quarters) =>
            Math.Min(c.Cap, c.BaseBeds + c.BedsPerQuarters * Math.Max(0, quarters));

        /// <summary>True when removing one crew quarters still leaves a bed for everyone hired.</summary>
        public static bool CanRemoveQuarters(CrewConfig c, int quarters, int crewSize) =>
            Beds(c, quarters - 1) >= crewSize;

        // ── Hiring and promotion ─────────────────────────────────────────────

        /// <summary>
        /// Can a worker of <paramref name="role"/> be hired? Every crew role is (C6b); needs a free bed; and the money held must
        /// cover the payroll plus the new salary (the next payday has to be paid).
        /// </summary>
        public static CrewResult CanHire(CrewConfig c, IReadOnlyList<CrewWorkerSaveData> roster, int quarters, double money, string role)
        {
            if (!c.TryRole(role, out _)) return CrewResult.UnknownRole;
            if ((roster?.Count ?? 0) >= Beds(c, quarters)) return CrewResult.NoBed;
            if (money < Payroll(c, roster) + Salary(c, role, 1)) return CrewResult.CantCoverPayday;
            return CrewResult.Ok;
        }

        /// <summary>The fee to take a worker from <paramref name="level"/> to the next: <c>crew_promo_paydays</c> of the new salary.</summary>
        public static double PromotionFee(CrewConfig c, string role, int level) =>
            c.PromoPaydays * Salary(c, role, level + 1);

        /// <summary>The fee must be affordable and leave the next payday (at the raised salary) covered.</summary>
        public static CrewResult CanPromote(CrewConfig c, IReadOnlyList<CrewWorkerSaveData> roster, int id, double money)
        {
            var w = Find(roster, id);
            if (w == null) return CrewResult.NotFound;
            return CanPromote(c, w, Payroll(c, roster), money);
        }

        /// <summary>C10c: <see cref="CanPromote(CrewConfig, IReadOnlyList{CrewWorkerSaveData}, int, double)"/> with the worker and the payroll already known (the panel asks for every worker every poll: O(n), not O(n^2)).</summary>
        public static CrewResult CanPromote(CrewConfig c, CrewWorkerSaveData w, double payroll, double money)
        {
            if (w == null) return CrewResult.NotFound;
            if (w.level >= c.MaxLevel) return CrewResult.MaxLevel;
            double fee = PromotionFee(c, w.role, w.level);
            if (money < fee) return CrewResult.NotEnoughMoney;
            double raise = Salary(c, w.role, w.level + 1) - Salary(c, w.role, w.level);
            if (money - fee < payroll + raise) return CrewResult.CantCoverPayday;
            return CrewResult.Ok;
        }

        // ── Payday ───────────────────────────────────────────────────────────

        /// <summary>
        /// Settles a payday against <paramref name="money"/>. Enough money pays everyone. Short of it, the <b>newest</b>
        /// workers (highest id) strike one by one until the rest can be paid, and the rest are paid exactly; strikers get
        /// nothing. It is worked out from the whole crew each time, so a striker returns at the first payday the money
        /// covers them too (the oldest strikers first). Does not change the roster; see <see cref="ApplyPayday"/>.
        /// </summary>
        public static PaydayResult Payday(CrewConfig c, IReadOnlyList<CrewWorkerSaveData> roster, double money)
        {
            var result = new PaydayResult { Strikers = new List<int>(), Payroll = Payroll(c, roster) };
            double owed = result.Payroll;
            if (roster != null && owed > money)
            {
                var newestFirst = new List<CrewWorkerSaveData>(roster);
                newestFirst.Sort((a, b) => b.id.CompareTo(a.id));
                foreach (var w in newestFirst)
                {
                    if (owed <= money + 1e-9) break;
                    owed -= Salary(c, w.role, w.level);
                    result.Strikers.Add(w.id);
                }
            }
            result.Paid = Math.Min(owed, Math.Max(0d, money));
            result.MoneyAfter = money - result.Paid;
            return result;
        }

        /// <summary>Settles a payday: pays out of <paramref name="money"/> and sets every worker's striking flag.</summary>
        public static PaydayResult ApplyPayday(CrewConfig c, List<CrewWorkerSaveData> roster, ref double money)
        {
            var r = Payday(c, roster, money);
            money = r.MoneyAfter;
            foreach (var w in roster) w.striking = r.Strikers.Contains(w.id);
            return r;
        }

        /// <summary>
        /// Advances the payday timer by <paramref name="dt"/> seconds of factory time and settles each payday that falls
        /// due (usually none or one). Nothing is paid, and the timer holds at 0, while the crew is empty. Returns how many
        /// paydays ran; <paramref name="last"/> is the final one.
        /// </summary>
        public static int Tick(CrewConfig c, CurrentRunData run, float dt, ref double money, out PaydayResult last)
        {
            last = default;
            int n = 0;
            if (run.crew == null || run.crew.Count == 0) { run.paydayTimer = 0f; return 0; }
            run.paydayTimer += Math.Max(0f, dt);
            while (run.paydayTimer >= c.PaydaySeconds && n < 100)
            {
                run.paydayTimer -= c.PaydaySeconds;
                last = ApplyPayday(c, run.crew, ref money);
                n++;
            }
            return n;
        }

        // ── Work ─────────────────────────────────────────────────────────────

        /// <summary>Work units one worker gives: <c>1 + promo_effect x (level - 1)</c>, so a level-L worker gives L.</summary>
        public static float Units(CrewConfig c, int level) => 1f + c.PromoEffect * (Math.Max(1, level) - 1);

        /// <summary>
        /// A building's work multiplier: the sum of the units of the workers on it that are not striking and have the
        /// building's role. 0 = the building does not run; a worker whose role no longer matches (the recipe changed)
        /// counts 0 until reassigned or retrained. A null role (no recipe) is 0.
        /// </summary>
        public static float WorkUnits(CrewConfig c, IEnumerable<CrewWorkerSaveData> workersOnBuilding, string role)
        {
            if (string.IsNullOrEmpty(role) || workersOnBuilding == null) return 0f;
            float sum = 0f;
            foreach (var w in workersOnBuilding)
                if (!w.striking && w.role == role) sum += Units(c, w.level);
            return sum;
        }

        /// <summary>
        /// C4a: as <see cref="WorkUnits(CrewConfig, IEnumerable{CrewWorkerSaveData}, string)"/>, but a worker counts only
        /// when it is standing at its post: its id is in <paramref name="arrivedIds"/> (<see cref="CrewSpots.IsAtPost"/>).
        /// Walking and Confused workers are not in it, so they count 0; striking and wrong-role workers still count 0.
        /// </summary>
        public static float WorkUnits(CrewConfig c, IEnumerable<CrewWorkerSaveData> workersOnBuilding, string role, ICollection<int> arrivedIds)
        {
            if (string.IsNullOrEmpty(role) || workersOnBuilding == null || arrivedIds == null) return 0f;
            float sum = 0f;
            foreach (var w in workersOnBuilding)
                if (!w.striking && w.role == role && arrivedIds.Contains(w.id)) sum += Units(c, w.level);
            return sum;
        }

        // ── Roster operations (the service calls these) ──────────────────────

        public static CrewWorkerSaveData Find(IReadOnlyList<CrewWorkerSaveData> roster, int id)
        {
            if (roster != null)
                foreach (var w in roster) if (w.id == id) return w;
            return null;
        }

        /// <summary>Hires a worker with no post if <see cref="CanHire"/> allows it.</summary>
        public static CrewResult Hire(CrewConfig c, CurrentRunData run, int quarters, double money, string role, out CrewWorkerSaveData worker)
        {
            worker = null;
            var why = CanHire(c, run.crew, quarters, money, role);
            if (why != CrewResult.Ok) return why;
            if (run.crewNextId < 1) run.crewNextId = 1;
            worker = new CrewWorkerSaveData { id = run.crewNextId++, role = role, level = 1, postPosKey = NoPost };
            run.crew.Add(worker);
            return CrewResult.Ok;
        }

        /// <summary>How many workers hold a post on the building anchored at <paramref name="posKey"/>.</summary>
        public static int SlotsUsed(IReadOnlyList<CrewWorkerSaveData> roster, int posKey)
        {
            int n = 0;
            if (roster != null)
                foreach (var w in roster) if (w.postPosKey == posKey) n++;
            return n;
        }

        /// <summary>The workers with no post and the given role, oldest first (the ones "Assign idle worker" can pick).</summary>
        public static List<CrewWorkerSaveData> IdleOfRole(IReadOnlyList<CrewWorkerSaveData> roster, string role)
        {
            var list = new List<CrewWorkerSaveData>();
            if (roster != null)
                foreach (var w in roster) if (w.postPosKey == NoPost && w.role == role) list.Add(w);
            list.Sort((a, b) => a.id.CompareTo(b.id));
            return list;
        }

        /// <summary>
        /// Hire into a slot: hires a worker of <paramref name="role"/> and posts it on the building anchored at
        /// <paramref name="posKey"/> in one step. Refused, and nothing changes, when the building needs another role
        /// (<paramref name="buildingRole"/> null = no jobs), its slots are full, or the hire itself is refused.
        /// </summary>
        public static CrewResult HireInto(CrewConfig c, CurrentRunData run, int quarters, double money, string role,
                                          int posKey, string buildingRole, out CrewWorkerSaveData worker, int slots = -1)
        {
            worker = null;
            if (string.IsNullOrEmpty(buildingRole) || role != buildingRole) return CrewResult.WrongRole;
            if (SlotsUsed(run.crew, posKey) >= (slots >= 0 ? slots : c.SlotsPerBuilding)) return CrewResult.SlotsFull;
            var r = Hire(c, run, quarters, money, role, out worker);
            if (r != CrewResult.Ok) return r;
            worker.postPosKey = posKey;
            return CrewResult.Ok;
        }

        /// <summary>Dismisses a worker, freeing the bed. No refund.</summary>
        public static CrewResult Fire(CurrentRunData run, int id)
        {
            var w = Find(run.crew, id);
            if (w == null) return CrewResult.NotFound;
            run.crew.Remove(w);
            return CrewResult.Ok;
        }

        /// <summary>
        /// Posts a worker on a building. <paramref name="buildingRole"/> is the role the building needs now (null = it has no
        /// jobs); the worker must have it, and the building's slots must not be full of others.
        /// </summary>
        public static CrewResult Assign(CrewConfig c, CurrentRunData run, int id, int posKey, string buildingRole, int slots = -1)
        {
            var w = Find(run.crew, id);
            if (w == null) return CrewResult.NotFound;
            if (string.IsNullOrEmpty(buildingRole) || w.role != buildingRole) return CrewResult.WrongRole;
            int others = 0;
            foreach (var o in run.crew) if (o.postPosKey == posKey && o.id != id) others++;
            if (others >= (slots >= 0 ? slots : c.SlotsPerBuilding)) return CrewResult.SlotsFull;
            w.postPosKey = posKey;
            return CrewResult.Ok;
        }

        public static CrewResult Unassign(CurrentRunData run, int id)
        {
            var w = Find(run.crew, id);
            if (w == null) return CrewResult.NotFound;
            w.postPosKey = NoPost;
            return CrewResult.Ok;
        }

        /// <summary>Retrains a worker to another role, free, keeping its level and dropping its post.</summary>
        public static CrewResult Retrain(CrewConfig c, CurrentRunData run, int id, string role)
        {
            var w = Find(run.crew, id);
            if (w == null) return CrewResult.NotFound;
            if (!c.TryRole(role, out _)) return CrewResult.UnknownRole;
            w.role = role;
            w.postPosKey = NoPost;
            w.buildSite = 0;   // a builder retrained into another role gives its site back
            w.routeFrom = w.routeTo = 0;   // a route is a transporter's (owner 2026-12-09)
            return CrewResult.Ok;
        }

        /// <summary>Raises a worker one level (the caller has charged the fee). Does not check; see <see cref="CanPromote"/>.</summary>
        public static void ApplyPromotion(CurrentRunData run, int id)
        {
            var w = Find(run.crew, id);
            if (w != null) w.level++;
        }

        /// <summary>A building was removed: its workers lose their post. Returns how many.</summary>
        public static int DropPosts(CurrentRunData run, int posKey)
        {
            int n = 0;
            foreach (var w in run.crew)
                if (w.postPosKey == posKey) { w.postPosKey = NoPost; n++; }
            return n;
        }
    }
}
