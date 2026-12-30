using System;
using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>
    /// One crew-world building as the offline analyzer sees it (C9). <see cref="CrewIdleBuilder"/> fills it from a saved grid;
    /// tests build it by hand. Collectors (harvesters) have no inputs and <see cref="OutputQty"/> 1.
    /// </summary>
    public sealed class CrewIdleBuilding
    {
        public int    Key;                                   // anchor key (x * 10000 + y)
        public int    MinX, MinY, MaxX, MaxY;                // footprint cells
        public string BuildingId = "";
        public bool   IsCollector, IsDock, IsPlant, IsPole;
        public bool   UnderConstruction;                     // a site: no staff, no power, no output
        public bool   Off;                                   // switched off in the inspector
        public bool   Wears;                                 // CrewWear.Wears: it loses condition once built
        public string Role;                                  // the crew role that staffs it (null = no job)
        public string OutputItem;                            // item string id it makes (null = none)
        public int    OutputQty = 1;
        public string[] InputItems = Array.Empty<string>();
        public int[]    InputQty   = Array.Empty<int>();
        public bool[]   InputHot   = Array.Empty<bool>();    // C7: input k is taken hot (a hot-input recipe and a crew_hot item); empty = none
        public bool     OutputHot;                           // C7: it makes a hot item (a furnace)
        public float  CraftsPerSecond;                       // crafts a second at full speed with one unit of staff (collectors: items a second)
        public int    PowerClass;                            // recipe crew_power 0 none, 1-3; or CrewPower.Harvester / Dock / Lab / Quarters
        public float  DrawSpeed = 1f;                        // its upgrade's output rate: an upgraded building draws more (CrewPower.Draw)
        public float  Condition = CrewWear.Full;             // 0-100
        public float  Influence, Link;                       // power node radii (plants and poles)

        public float CenterX => (MinX + MaxX) * 0.5f;
        public float CenterY => (MinY + MaxY) * 0.5f;
    }

    /// <summary>What <see cref="CrewIdleAnalyzer.Analyze"/> reads: the roster, the buildings and the numbers the rules need.</summary>
    public sealed class CrewIdleInput
    {
        public CrewConfig Config = CrewConfig.Default;
        public IReadOnlyList<CrewWorkerSaveData> Roster = Array.Empty<CrewWorkerSaveData>();
        public List<CrewIdleBuilding> Buildings = new List<CrewIdleBuilding>();
        public float GlobalSpeed = 1f;                       // prestige x megastructure x world speed (the boost is applied on return)
        public float OutputMult  = 1f;                       // prestige x megastructure x world output
        public float WearReduction;                          // research: 0..1
        public IReadOnlyList<string> OrderItems = Array.Empty<string>();   // the items trucks may order (<see cref="CrewTrucks.OrderItems"/>)
        public Func<string, double> MoneyValue = _ => 0d;
        public Func<string, int>    Depth      = _ => 0;
        public Func<string, int>    Hold       = _ => 0;     // Dyson Sphere parts still needed: never ordered or sold
        public double SupplyStock;                           // C11c: Ecosystems in the player's Biology stock when the save was written (the supply truck buys from it)
    }

    /// <summary>One item's flow to the dock: how many a second and what it pays a second.</summary>
    public sealed class CrewShipment
    {
        public string Item;
        public double PerSecond;
        public double PayPerSecond;
        public bool   Spot;      // surplus sold at the spot rate, not on a truck order
    }

    /// <summary>The crew world's offline numbers (C9): money a second net of payroll, the shipments behind it and the limit that bound it.</summary>
    public sealed class CrewIdleSnapshot
    {
        public double MoneyPerSecond;       // net of payroll; 0 when striking
        public double GrossPerSecond;       // orders + spot, before payroll
        public double PayrollPerSecond;
        public double OrderPerSecond;       // $/s from truck orders
        public double SpotPerSecond;        // $/s from surplus sold at the spot rate
        public bool   Striking;             // net <= 0: earns nothing and owes nothing
        public string Limit = "none";       // none, transport, loading, orders, strike, heat
        public int    HotBlocked;           // C7: buildings that get nothing because no furnace is within the hot range
        public float  TransportScale = 1f;  // 1 = transporters keep up, below 1 every flow is scaled down by it
        public float  LoadRate;             // items a second the dock's loaders load
        public int    Bays;
        public double OrderDemand;          // items a second the trucks ask for in all
        public double SupplyPerSecond;      // C11c: Ecosystems a second the supply truck brings and the Dyson Node line uses
        public double SupplySpendPerSecond; // C11c: what they cost a second (taken off the net)
        public readonly List<CrewShipment> Shipments = new List<CrewShipment>();
        public float  WearLossPerHour;      // points a wearing building loses an hour offline
        public readonly List<int> WearKeys = new List<int>();

        /// <summary>The save's form: money, wear and no chains (the crew world has none).</summary>
        public IdleCollectionSnapshot ToSnapshot(string timestampUtc) => new IdleCollectionSnapshot
        {
            moneyPerSecond      = MoneyPerSecond,
            crewGrossPerSecond  = MoneyPerSecond > 0d ? GrossPerSecond : 0d,   // a striking crew earns and owes nothing
            crewWearLossPerHour = WearLossPerHour,
            crewWearKeys        = new List<int>(WearKeys),
            snapshotTimestampUtc = timestampUtc,
        };
    }

    /// <summary>
    /// The crew world's idle snapshot (C9; docs/agents/tasks/archive/crew-c9-offline.md), pure and unit-tested: what the factory earns a second
    /// while the app is closed or the player is in another world. It reuses the live rules (<see cref="CrewRules"/>, <see cref="CrewPower"/>,
    /// <see cref="CrewWear"/>, <see cref="CrewTrucks"/>) but as steady-state rates.
    /// <list type="number">
    /// <item><b>Staffing and speed.</b> Each built, staffed building runs at its full rate x the work units of its posted workers
    /// (all counted at their posts) x the speed factor of its condition x its power network's ratio.</item>
    /// <item><b>Chain.</b> Production feeds consumers in proportion (a consumer runs at its scarcest input's share), so an input-starved
    /// building slows. What no consumer takes is the surplus.</item>
    /// <item><b>Transport.</b> Carried items a second are at most transporters' cart capacity x haul speed / (2 x the mean trip); every flow is scaled down evenly when short.</item>
    /// <item><b>Trucks.</b> Surplus ships at the order price up to the loaders' rate and the order demand; the rest sells at the spot rate.</item>
    /// <item><b>Payroll.</b> net = gross - payroll / payday; net &lt;= 0 = striking: 0 earned, nothing owed.</item>
    /// </list>
    /// </summary>
    public static class CrewIdleAnalyzer
    {
        const double Eps = 1e-9;

        public static CrewIdleSnapshot Analyze(CrewIdleInput inp)
        {
            var cfg    = inp?.Config ?? CrewConfig.Default;
            var res    = new CrewIdleSnapshot();
            var bs     = inp?.Buildings ?? new List<CrewIdleBuilding>();
            var roster = inp?.Roster ?? Array.Empty<CrewWorkerSaveData>();
            if (inp == null) return res;

            Wear(cfg, inp, res);

            res.PayrollPerSecond = CrewRules.Payroll(cfg, roster) / Math.Max(1f, cfg.PaydaySeconds);
            int n = bs.Count;

            // Staffing: the work units of each building's posted, non-striking workers of its role.
            var onBuilding = new Dictionary<int, List<CrewWorkerSaveData>>();
            foreach (var w in roster)
            {
                if (w == null || w.postPosKey < 0) continue;
                if (!onBuilding.TryGetValue(w.postPosKey, out var list)) onBuilding[w.postPosKey] = list = new List<CrewWorkerSaveData>();
                list.Add(w);
            }
            var units = new float[n];
            for (int i = 0; i < n; i++)
            {
                var b = bs[i];
                if (b.UnderConstruction || b.Off || string.IsNullOrEmpty(b.Role)) continue;
                units[i] = onBuilding.TryGetValue(b.Key, out var list) ? CrewRules.WorkUnits(cfg, list, b.Role) : 0f;
            }

            // C11c: the supply truck. It brings Ecosystems at batch / trip a second at most, no more than Biology's stock lasts over the longest
            // time away (CrewSupply.OfflineHorizonSeconds, the idle cap), and no more than the dock's loaders can unload. Conservative on purpose.
            CrewIdleBuilding dock = null;
            foreach (var b in bs) if (b.IsDock && !b.UnderConstruction) { dock = b; break; }
            double loadAll = dock != null ? CrewTrucks.LoadPerSecond(cfg, roster, dock.Key, null, dock.Condition) : 0d;
            double supplyRate = 0d;
            if (dock != null && inp.SupplyStock > 0d)
                supplyRate = Math.Min(Math.Min(CrewSupply.PerSecond(cfg), inp.SupplyStock / CrewSupply.OfflineHorizonSeconds), loadAll);
            var supplied = supplyRate > Eps ? new Dictionary<string, double> { [CrewSupply.Item] = supplyRate } : null;

            // Full-rate capacity (no power limit yet): crafts a second of each producer.
            var cap = new double[n];
            for (int i = 0; i < n; i++) cap[i] = Capacity(bs[i], units[i] * cfg.WorkRate, inp.GlobalSpeed, 1f);   // C10b: crew_work_rate, as live

            // Heat (C7): a hot-input building gets nothing from a furnace farther than a load can be walked hot at the transporters' average level.
            var hotBlocked = HotBlocked(cfg, roster, bs, cap);
            for (int i = 0; i < n; i++)
                if (hotBlocked[i]) { cap[i] = 0d; res.HotBlocked++; }
            if (res.HotBlocked > 0) res.Limit = "heat";
            var crafts = Flow(bs, cap, inp.OutputMult, supplied);

            // Power: a network's ratio from what its plants make and what the working buildings draw. Working = it crafts in the first pass.
            bool anyPower = false;
            foreach (var b in bs) if (b.PowerClass > 0 && !b.UnderConstruction) { anyPower = true; break; }
            if (anyPower)
            {
                var ratio = PowerRatios(cfg, bs, units, crafts, roster, onBuilding);
                for (int i = 0; i < n; i++) cap[i] = hotBlocked[i] ? 0d : Capacity(bs[i], units[i] * cfg.WorkRate, inp.GlobalSpeed, ratio[i]);
                crafts = Flow(bs, cap, inp.OutputMult, supplied);
            }

            // Production, consumption and surplus per item.
            var produced = new Dictionary<string, double>();
            var consumed = new Dictionary<string, double>();
            for (int i = 0; i < n; i++)
            {
                var b = bs[i];
                if (crafts[i] <= 0d) continue;
                if (!string.IsNullOrEmpty(b.OutputItem)) Add(produced, b.OutputItem, crafts[i] * b.OutputQty * inp.OutputMult);
                for (int k = 0; k < b.InputItems.Length; k++) Add(consumed, b.InputItems[k], crafts[i] * b.InputQty[k]);
            }
            var surplus = new Dictionary<string, double>();
            foreach (var kv in produced)
            {
                consumed.TryGetValue(kv.Key, out double c);
                double s = Math.Max(0d, kv.Value - c);
                if (s > Eps && (inp.Hold == null || inp.Hold(kv.Key) <= 0)) surplus[kv.Key] = s;
            }

            // C11c: what the Dyson Node line really takes of the supply (never more than the truck brings): paid for, unloaded by the loaders,
            // and carried from the dock to the building that uses it.
            double supplyUsed = 0d;
            if (supplied != null && consumed.TryGetValue(CrewSupply.Item, out double eco)) supplyUsed = Math.Min(supplyRate, eco);
            res.SupplyPerSecond = supplyUsed;
            res.SupplySpendPerSecond = supplyUsed * cfg.SupplyPrice * (inp.MoneyValue != null ? inp.MoneyValue(CrewSupply.Item) : 0d);

            // Transport: every carried item (to a consumer or to the dock) takes a round trip.
            double carry = 0d, tripSum = 0d;
            foreach (var kv in produced)
            {
                consumed.TryGetValue(kv.Key, out double c);
                if (c > Eps)
                {
                    carry += c;
                    tripSum += c * MeanTrip(bs, crafts, kv.Key, true, null);
                }
                if (surplus.TryGetValue(kv.Key, out double s))
                {
                    carry += s;
                    tripSum += s * MeanTrip(bs, crafts, kv.Key, false, dock);
                }
            }
            if (supplyUsed > Eps && dock != null)
            {
                carry += supplyUsed;
                tripSum += supplyUsed * MeanTripFromDock(bs, crafts, CrewSupply.Item, dock);
            }
            double sumCart = 0d;
            foreach (var w in roster)
                if (w != null && w.role == CrewRules.Transporter && !w.striking)
                    sumCart += Math.Round(cfg.CartCapacity * CrewRules.Units(cfg, w.level));
            double scale = 1d;
            if (carry > Eps)
            {
                double trip = Math.Max(1d, tripSum / carry);
                double maxCarry = sumCart * cfg.HaulSpeed / (2d * trip);
                scale = Math.Min(1d, maxCarry / carry);
            }
            res.TransportScale = (float)scale;
            if (scale < 1d - 1e-6) res.Limit = "transport";
            if (scale < 1d)
            {
                var keys = new List<string>(surplus.Keys);
                foreach (var k in keys) surplus[k] *= scale;
            }

            // Trucks.
            double load = 0d, orderDemand = 0d; int bays = 0;
            if (dock != null)
            {
                load = Math.Max(0d, loadAll - supplyUsed);   // C11c: the loaders spend part of their time unloading the supply
                bays = CrewTrucks.Bays(cfg, CrewTrucks.LoadersAt(roster, dock.Key));
                if (load > Eps) orderDemand = bays * cfg.OrderSize / (cfg.TruckTurnaround + cfg.OrderSize / load);
            }
            res.LoadRate = (float)load; res.Bays = bays; res.OrderDemand = orderDemand;

            // Items a truck may order: the order items the company makes (a built producer for it), not held for the sphere.
            var pool = new List<string>();
            if (inp.OrderItems != null)
                foreach (var item in inp.OrderItems)
                    if (!string.IsNullOrEmpty(item) && Makes(bs, item) && (inp.Hold == null || inp.Hold(item) <= 0) && !pool.Contains(item)) pool.Add(item);
            pool.Sort(StringComparer.Ordinal);
            double perItem = pool.Count > 0 ? orderDemand / pool.Count : 0d;

            var shipped = new Dictionary<string, double>();
            double shippedTotal = 0d;
            bool orderBound = false;
            foreach (var item in pool)
            {
                if (!surplus.TryGetValue(item, out double s) || s <= Eps) continue;
                double q = Math.Min(s, perItem);
                if (q < s - Eps) orderBound = true;
                shipped[item] = q;
                shippedTotal += q;
            }
            bool loadBound = false;
            if (shippedTotal > load + Eps)
            {
                double f = load > Eps ? load / shippedTotal : 0d;
                foreach (var k in new List<string>(shipped.Keys)) shipped[k] *= f;
                loadBound = true;
            }
            // The order demand already counts the load time of each truck (bays x size / (turnaround + size / load)); name the limit
            // after what dominates a truck's cycle: its loading (slow loaders) or its turnaround (the trucks coming back).
            if (res.Limit == "none" && (loadBound || orderBound))
                res.Limit = load > Eps && cfg.OrderSize / load > cfg.TruckTurnaround ? "loading" : "orders";

            double orderPay = 0d, spotPay = 0d;
            foreach (var kv in surplus)
            {
                shipped.TryGetValue(kv.Key, out double q);
                double value = inp.MoneyValue != null ? inp.MoneyValue(kv.Key) : 0d;
                if (q > Eps)
                {
                    double pay = q * value * (1d + cfg.OrderPremium * (inp.Depth != null ? inp.Depth(kv.Key) : 0));
                    orderPay += pay;
                    res.Shipments.Add(new CrewShipment { Item = kv.Key, PerSecond = q, PayPerSecond = pay });
                }
                double rest = kv.Value - q;
                if (rest > Eps)
                {
                    double pay = rest * value * cfg.VeinPrice;
                    spotPay += pay;
                    res.Shipments.Add(new CrewShipment { Item = kv.Key, PerSecond = rest, PayPerSecond = pay, Spot = true });
                }
            }
            res.OrderPerSecond = orderPay;
            res.SpotPerSecond  = spotPay;
            res.GrossPerSecond = orderPay + spotPay;

            // C11c: the Dyson Node line is held back by the supply when the truck's whole rate is used and its building still has capacity left.
            if (res.Limit == "none" && supplyUsed > Eps && supplyUsed >= supplyRate - Eps)
                for (int i = 0; i < n; i++)
                    if (Array.IndexOf(bs[i].InputItems, CrewSupply.Item) >= 0 && crafts[i] < cap[i] - 1e-9) { res.Limit = "supply"; break; }

            double net = res.GrossPerSecond - res.PayrollPerSecond - res.SupplySpendPerSecond;
            if (net <= 0d)
            {
                res.Striking = res.PayrollPerSecond > 0d;
                if (res.GrossPerSecond > 0d) res.Limit = "strike";
                res.MoneyPerSecond = 0d;
            }
            else res.MoneyPerSecond = net;
            return res;
        }

        // ── Heat (C7) ────────────────────────────────────────────────────────

        /// <summary>
        /// The tiles a hot load can be carried at the transporters' average level (<c>crew_haul_speed</c> x the walk factor of that level x <c>crew_heat_seconds</c>;
        /// level 1 when nobody is hired). Manhattan centre to centre, as the transport rule measures a trip.
        /// </summary>
        public static float HotRange(CrewConfig cfg, IReadOnlyList<CrewWorkerSaveData> roster)
        {
            double sum = 0d; int count = 0;
            if (roster != null)
                foreach (var w in roster)
                    if (w != null && w.role == CrewRules.Transporter && !w.striking) { sum += w.level; count++; }
            int level = count > 0 ? (int)Math.Round(sum / count, MidpointRounding.AwayFromZero) : 1;
            return CrewHeat.HotRange(cfg, Math.Max(1, level));
        }

        // A building with a hot input is blocked when, for one of them, no working furnace of that item is within the hot range.
        static bool[] HotBlocked(CrewConfig cfg, IReadOnlyList<CrewWorkerSaveData> roster, List<CrewIdleBuilding> bs, double[] cap)
        {
            var blocked = new bool[bs.Count];
            float range = HotRange(cfg, roster);
            for (int i = 0; i < bs.Count; i++)
            {
                var b = bs[i];
                if (cap[i] <= 0d || b.InputHot == null) continue;
                for (int k = 0; k < b.InputItems.Length && k < b.InputHot.Length && !blocked[i]; k++)
                {
                    if (!b.InputHot[k]) continue;
                    bool near = false;
                    for (int p = 0; p < bs.Count && !near; p++)
                    {
                        var pb = bs[p];
                        if (p == i || !pb.OutputHot || pb.OutputItem != b.InputItems[k] || cap[p] <= 0d) continue;
                        near = Dist(pb, b) < range;
                    }
                    blocked[i] = !near;
                }
            }
            return blocked;
        }

        // ── Capacity and chain ───────────────────────────────────────────────

        static double Capacity(CrewIdleBuilding b, float units, float globalSpeed, float powerRatio)
        {
            if (b.UnderConstruction || b.Off || string.IsNullOrEmpty(b.OutputItem) || units <= 0f || b.CraftsPerSecond <= 0f) return 0d;
            float wear = CrewWear.Factor(b.Condition);
            if (wear <= 0f || powerRatio <= 0f) return 0d;
            return b.CraftsPerSecond * globalSpeed * units * wear * powerRatio;
        }

        /// <summary>
        /// Crafts a second of every building when each runs at its capacity limited by the share of its scarcest input the producers make
        /// (consumers of one item split what is made in proportion to their wants). Collectors run at their capacity. Solved by iteration
        /// from collectors up; chains are acyclic so it settles within the chain depth.
        /// </summary>
        static double[] Flow(List<CrewIdleBuilding> bs, double[] cap, float outputMult, Dictionary<string, double> supplied = null)
        {
            int n = bs.Count;
            var crafts = new double[n];
            for (int i = 0; i < n; i++) if (bs[i].InputItems.Length == 0) crafts[i] = cap[i];

            var want = new Dictionary<string, double>();
            for (int i = 0; i < n; i++)
                for (int k = 0; k < bs[i].InputItems.Length; k++) Add(want, bs[i].InputItems[k], cap[i] * bs[i].InputQty[k]);

            for (int iter = 0; iter < 64; iter++)
            {
                var made = new Dictionary<string, double>();
                for (int i = 0; i < n; i++)
                    if (crafts[i] > 0d && !string.IsNullOrEmpty(bs[i].OutputItem)) Add(made, bs[i].OutputItem, crafts[i] * bs[i].OutputQty * outputMult);
                if (supplied != null) foreach (var kv in supplied) Add(made, kv.Key, kv.Value);   // C11c: the supply truck's items
                bool changed = false;
                for (int i = 0; i < n; i++)
                {
                    var b = bs[i];
                    if (b.InputItems.Length == 0) continue;
                    double share = 1d;
                    for (int k = 0; k < b.InputItems.Length; k++)
                    {
                        want.TryGetValue(b.InputItems[k], out double w);
                        made.TryGetValue(b.InputItems[k], out double m);
                        share = Math.Min(share, w <= Eps ? 1d : Math.Min(1d, m / w));
                    }
                    double next = cap[i] * share;
                    if (Math.Abs(next - crafts[i]) > 1e-12) { crafts[i] = next; changed = true; }
                }
                if (!changed) break;
            }
            return crafts;
        }

        static float[] PowerRatios(CrewConfig cfg, List<CrewIdleBuilding> bs, float[] units, double[] crafts,
                                   IReadOnlyList<CrewWorkerSaveData> roster, Dictionary<int, List<CrewWorkerSaveData>> onBuilding)
        {
            int n = bs.Count;
            var ratio = new float[n];
            for (int i = 0; i < n; i++) ratio[i] = 1f;

            // Coal is not saved (building contents never are), so a staffed plant is assumed stocked while a staffed coal harvester exists.
            bool coal = false;
            for (int i = 0; i < n && !coal; i++)
                coal = bs[i].IsCollector && bs[i].OutputItem == "coal" && units[i] > 0f && crafts[i] > 0d;

            var nodes = new List<CrewPowerNode>();
            for (int i = 0; i < n; i++)
            {
                var b = bs[i];
                if ((!b.IsPlant && !b.IsPole) || b.UnderConstruction) continue;
                float supply = 0f;
                if (b.IsPlant)
                {
                    float ops = onBuilding.TryGetValue(b.Key, out var list) ? CrewRules.WorkUnits(cfg, list, CrewRules.Operator) : 0f;
                    supply = CrewPower.PlantSupply(cfg, ops, coal ? 1 : 0, b.Condition);
                }
                nodes.Add(new CrewPowerNode
                {
                    Key = b.Key, MinX = b.MinX, MinY = b.MinY, MaxX = b.MaxX, MaxY = b.MaxY,
                    Influence = b.Influence, Link = b.Link, IsPlant = b.IsPlant, Supply = supply,
                });
            }
            var users = new List<CrewPowerUser>();
            var userIndex = new List<int>();
            for (int i = 0; i < n; i++)
            {
                var b = bs[i];
                if (b.PowerClass <= 0 || b.UnderConstruction) continue;
                users.Add(new CrewPowerUser
                {
                    Key = b.Key, MinX = b.MinX, MinY = b.MinY, MaxX = b.MaxX, MaxY = b.MaxY,
                    Draw = CrewPower.Draw(cfg, b.PowerClass, b.DrawSpeed), Working = Works(b, crafts[i]),
                });
                userIndex.Add(i);
            }
            var sol = CrewPower.Solve(nodes, users);
            for (int u = 0; u < users.Count; u++)
                ratio[userIndex[u]] = CrewPower.BuildingRatio(bs[userIndex[u]].PowerClass, sol.NetworkFor(users[u].Key), cfg.HandRatio);
            return ratio;
        }

        // Offline the lab is idle (research does not run while away) and the dock's loading is left at full speed (conservative on its draw:
        // it draws while it ships anything); the quarters' lights are always on.
        static bool Works(CrewIdleBuilding b, double crafts)
        {
            if (CrewWear.IsBroken(b.Condition)) return false;
            switch (b.PowerClass)
            {
                case CrewPower.Quarters: return true;
                case CrewPower.Lab:      return false;
                case CrewPower.Dock:     return true;
                default:                 return crafts > 0d;
            }
        }

        static bool Makes(List<CrewIdleBuilding> bs, string item)
        {
            foreach (var b in bs) if (!b.UnderConstruction && b.OutputItem == item) return true;
            return false;
        }

        /// <summary>Mean trip in tiles (Manhattan, centre to centre) of an item: producer to consumer, or producer to the dock.</summary>
        static double MeanTrip(List<CrewIdleBuilding> bs, double[] crafts, string item, bool toConsumers, CrewIdleBuilding dock)
        {
            if (!toConsumers && dock == null) return 0d;
            double sum = 0d, weight = 0d;
            for (int p = 0; p < bs.Count; p++)
            {
                var pb = bs[p];
                if (crafts[p] <= 0d || pb.OutputItem != item) continue;
                double pw = crafts[p] * pb.OutputQty;
                if (!toConsumers)
                {
                    sum += pw * Dist(pb, dock); weight += pw;
                    continue;
                }
                for (int c = 0; c < bs.Count; c++)
                {
                    if (crafts[c] <= 0d) continue;
                    var cb = bs[c];
                    for (int k = 0; k < cb.InputItems.Length; k++)
                    {
                        if (cb.InputItems[k] != item) continue;
                        double cw = crafts[c] * cb.InputQty[k];
                        sum += pw * cw * Dist(pb, cb); weight += pw * cw;
                    }
                }
            }
            return weight > Eps ? sum / weight : 0d;
        }

        /// <summary>C11c: the mean trip in tiles of a supplied item from the dock to the buildings that run on it, weighted by what they take.</summary>
        static double MeanTripFromDock(List<CrewIdleBuilding> bs, double[] crafts, string item, CrewIdleBuilding dock)
        {
            double sum = 0d, weight = 0d;
            for (int c = 0; c < bs.Count; c++)
            {
                if (crafts[c] <= 0d) continue;
                var cb = bs[c];
                for (int k = 0; k < cb.InputItems.Length; k++)
                {
                    if (cb.InputItems[k] != item) continue;
                    double cw = crafts[c] * cb.InputQty[k];
                    sum += cw * Dist(dock, cb); weight += cw;
                }
            }
            return weight > Eps ? sum / weight : 0d;
        }

        static double Dist(CrewIdleBuilding a, CrewIdleBuilding b) => Math.Abs(a.CenterX - b.CenterX) + Math.Abs(a.CenterY - b.CenterY);

        static void Add(Dictionary<string, double> d, string key, double v)
        {
            d.TryGetValue(key, out double have);
            d[key] = have + v;
        }

        // ── Wear ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Offline wear: each wearing building loses <c>max(0, wear - its share of the builders' maintain capacity)</c> points an hour. The
        /// builders that maintain are the ones on Maintain, and every builder while no construction site is open (as live). The share is the
        /// capacity split evenly over the wearing buildings. Walking time is ignored, which is why <see cref="CrewIdleWear.Floor"/> keeps it from ever slowing a building.
        /// </summary>
        static void Wear(CrewConfig cfg, CrewIdleInput inp, CrewIdleSnapshot res)
        {
            var wearing = new List<int>();
            bool siteOpen = false;
            foreach (var b in inp.Buildings)
            {
                if (b.UnderConstruction) { siteOpen = true; continue; }
                if (b.Wears) wearing.Add(b.Key);
            }
            if (wearing.Count == 0) return;
            double capacity = 0d;   // points an hour all maintaining builders repair
            foreach (var w in inp.Roster ?? Array.Empty<CrewWorkerSaveData>())
                if (w != null && w.role == CrewRules.Builder && !w.striking && CrewWear.Maintains(w.buildMode, siteOpen))
                    capacity += CrewWear.RepairPerSecond(cfg, w.level) * 3600d;
            double share = capacity / wearing.Count;
            double loss = Math.Max(0d, CrewWear.WearPerHour(cfg, inp.WearReduction) - share);
            res.WearLossPerHour = (float)loss;
            if (loss > 0d) res.WearKeys.AddRange(wearing);
        }
    }

    /// <summary>Applies the offline wear to saved condition (C9): points lost only ever go up to 50, never past.</summary>
    public static class CrewIdleWear
    {
        /// <summary>Condition below which offline wear never takes a building (50% is still full speed, so being away never slows it).</summary>
        public const float FloorCondition = CrewWear.FullSpeedAt;

        /// <summary>The condition (0-100) after <paramref name="hours"/> of offline wear at <paramref name="lossPerHour"/>; one already at or below the floor stays.</summary>
        public static float Floor(float condition, float lossPerHour, float hours)
        {
            if (condition <= FloorCondition || lossPerHour <= 0f || hours <= 0f) return condition;
            return Math.Max(FloorCondition, condition - lossPerHour * hours);
        }

        /// <summary>The same on the save's form, points lost (<see cref="BuildingSaveData.crewWear"/> = 100 - condition).</summary>
        public static float PointsLost(float pointsLost, float lossPerHour, float hours) =>
            CrewWear.Full - Floor(CrewWear.Full - pointsLost, lossPerHour, hours);

        /// <summary>Wears the saved buildings with an anchor key in <paramref name="keys"/>. Returns how many changed.</summary>
        public static int Apply(IList<BuildingSaveData> buildings, IList<int> keys, float lossPerHour, float hours)
        {
            if (buildings == null || keys == null || keys.Count == 0) return 0;
            var set = new HashSet<int>(keys);
            int changed = 0;
            foreach (var b in buildings)
            {
                if (b?.position == null || b.position.Length < 2 || b.buildWork > 0f) continue;
                if (!set.Contains(CrewRules.PosKey(b.position[0], b.position[1]))) continue;
                float next = PointsLost(b.crewWear, lossPerHour, hours);
                if (next > b.crewWear + 1e-4f) { b.crewWear = next; changed++; }
            }
            return changed;
        }
    }
}
