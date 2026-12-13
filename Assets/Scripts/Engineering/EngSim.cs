using System;
using System.Collections.Generic;

namespace MobileIdleBuilder.Engineering
{
    public enum EngRole { Miner, Smelter, Forger, Operator, Transporter, Loader, Builder }
    public enum EngTile : byte { Ground, Vein, Rock, Building }
    public enum EngWorkerState { Idle, Walking, Working, Confused }
    public enum EngLabMode { Auto, Now, Hold }

    public sealed class EngBuilding
    {
        public int Id;
        public EngBuildingDef Def;
        public int X, Y, W, H;
        public float BuildLeft;                  // builder-seconds of construction left
        public EngRecipe Recipe;                 // production buildings and harvesters
        public string Vein;                      // harvesters: ore of the tile under it
        public readonly Dictionary<string, int> In = new Dictionary<string, int>();
        public readonly Dictionary<string, int> Out = new Dictionary<string, int>();
        public readonly Dictionary<string, int> Incoming = new Dictionary<string, int>();   // reserved by haulers
        public readonly Dictionary<string, int> Outgoing = new Dictionary<string, int>();   // reserved for pickup
        public readonly List<EngWorker> Staff = new List<EngWorker>();
        public float Progress;
        public bool Active;                      // crafted (or tried to) this tick with staff on site
        public string Status = "";
        public int Entrance;                     // walkable cell below the footprint's left column
        public bool Built => BuildLeft <= 0f;
        public string Kind => Def.id;
        public bool Contains(int x, int y) => x >= X && y >= Y && x < X + W && y < Y + H;
    }

    public sealed class EngWorker
    {
        public int Id;
        public EngRole Role;
        public int Level = 1;
        public EngBuilding Post;                 // production, generator (operator), dock (loader)
        public EngWorkerState State;
        public float X, Y;                       // position in cells (cell centre = index + 0.5)
        public int Cell, Target = -1;
        public float Heading, StateTime, WalkPhase;
        // hauling (transporters) and building (builders)
        public EngBuilding From, To;
        public string Item;
        public int Qty;
        public bool Carrying;
        public int Priority;
        public bool OnStage;                     // builders: working on the megastructure's current stage
    }

    public sealed class EngTruck
    {
        public int Bay;
        public float Away;                       // seconds until it is back (0 = waiting at the dock)
        public string Item;
        public int Qty, Loaded;
        public float LoadAcc;
    }

    /// <summary>
    /// The Engineering crew economy, playable (sandbox for Assets/Scenes/Dev/EngineeringSandbox.unity): a grid map with
    /// ore veins, buildings placed by the player and put up by builders, paid workers who walk to their posts, haulers
    /// on an automatic job board, a coal generator, a truck dock with orders, a lab whose research needs money and
    /// delivered goods, payday every 60 s and strikes. Plain C# with no Unity calls, so tests can run it headless.
    /// Numbers come from <see cref="EngData"/> (the crew sim's defaults).
    /// </summary>
    public sealed class EngSim
    {
        public const int StraightCost = 10, DiagonalCost = 14, Unreachable = int.MaxValue;
        public const int OutCap = 20;
        public const float ConfusedRetry = 4f;

        public readonly EngData Data;
        public readonly EngTune T;
        public readonly int W, H;
        public readonly EngTile[] Tiles;
        public readonly string[] VeinOre;
        public readonly List<EngBuilding> Buildings = new List<EngBuilding>();
        public readonly List<EngWorker> Workers = new List<EngWorker>();
        public readonly List<EngTruck> Trucks = new List<EngTruck>();
        public readonly HashSet<string> Researched = new HashSet<string>();
        public readonly List<string> Log = new List<string>();
        readonly Dictionary<int, int[]> _fields = new Dictionary<int, int[]>();
        readonly Random _rng;
        int _nextId = 1;

        public double Money, Lifetime, Owed;
        public float Time, PaydayIn;
        public bool Strike;
        public float PowerSupply, PowerDemand, PowerRatio = 1f;
        public float ResearchTimerScale = 1f;
        public EngResearch Researching;
        public float ResearchLeft;
        public float TapTokens = 6f;
        public double IncomeLastPayday, IncomeThisPayday;
        float _coalAcc, _boardIn;

        public EngBuilding Dock { get; private set; }
        public EngBuilding Lab { get; private set; }

        // megastructure (the Dyson Sphere): one site, built like any building, then put up stage by stage
        public EngBuilding Site { get; private set; }
        public int Stage;
        public float StageWork;                  // builder-seconds left on the current stage
        public float OutBonus, SpeedBonus, PrestigeBonus;   // stage rewards so far (prestige is only stored here)
        // supply truck: brings the supply item (ecosystem) from another world's stock to the dock
        public bool SupplyActive;                // on the road
        public float SupplyIn;                   // seconds until it arrives
        public int SupplyWaiting;                // at the dock, not yet unloaded
        public int SupplyTrips;
        float _unloadAcc;

        public EngSim(EngData data, int width = 30, int height = 22, int seed = 7)
        {
            Data = data;
            T = data.tune;
            W = width; H = height;
            Tiles = new EngTile[W * H];
            VeinOre = new string[W * H];
            _rng = new Random(seed);
            Money = T.seedGrant;
            PaydayIn = T.payday;
            GenerateMap();
        }

        // ── map ─────────────────────────────────────────────────────────────────────────────────────────────────
        public int Idx(int x, int y) => y * W + x;
        public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < W && y < H;
        public bool Walkable(int c) => Tiles[c] == EngTile.Ground || Tiles[c] == EngTile.Vein;

        void GenerateMap()
        {
            // a few rocks to walk around
            for (int i = 0; i < 10; i++)
            {
                int x = _rng.Next(2, W - 12), y = _rng.Next(2, H - 2);
                int bw = _rng.Next(1, 3), bh = _rng.Next(1, 4);
                for (int dx = 0; dx < bw; dx++)
                for (int dy = 0; dy < bh; dy++)
                    if (InBounds(x + dx, y + dy)) Tiles[Idx(x + dx, y + dy)] = EngTile.Rock;
            }
            // starting buildings: dock on the east edge, lab and crew quarters near the middle
            // the camp sits by the dock so the first trips are short (haulers walk 0.2 tiles/s)
            Dock = Place("dock", W - 3, H / 2 - 1, free: true);
            Lab = Place("lab", W - 9, H / 2 + 4, free: true);
            Place("quarters", W - 9, H / 2 - 5, free: true);
            // keep a clear ring around the starting buildings so their entrances are reachable
            foreach (var b in Buildings)
                for (int x = b.X - 2; x <= b.X + b.W + 1; x++)
                for (int y = b.Y - 2; y <= b.Y + b.H + 1; y++)
                    if (InBounds(x, y) && Tiles[Idx(x, y)] == EngTile.Rock) Tiles[Idx(x, y)] = EngTile.Ground;
            // ore veins: the three starting ores near the camp, the others further out
            Vein("hematite", W - 13, H / 2 + 1, 5); Vein("coal", W - 14, H / 2 - 4, 5); Vein("silica", W - 15, H - 4, 4);
            Vein("bauxite", 4, 3, 4); Vein("chalcopyrite", 4, H - 4, 4); Vein("rutile", 8, H / 2, 4);
            Trucks.Add(new EngTruck { Bay = 0, Away = 5f });
        }

        void Vein(string ore, int cx, int cy, int n)
        {
            int placed = 0, guard = 0;
            int x = cx, y = cy;
            while (placed < n && guard++ < 200)
            {
                if (InBounds(x, y) && Tiles[Idx(x, y)] != EngTile.Building && !NearBuilding(x, y))
                {
                    if (Tiles[Idx(x, y)] != EngTile.Vein) placed++;
                    Tiles[Idx(x, y)] = EngTile.Vein;
                    VeinOre[Idx(x, y)] = ore;
                }
                x = Math.Max(1, Math.Min(W - 2, x + _rng.Next(-1, 2)));
                y = Math.Max(1, Math.Min(H - 2, y + _rng.Next(-1, 2)));
            }
            _fields.Clear();
        }

        bool NearBuilding(int x, int y)
        {
            foreach (var b in Buildings)
                if (x >= b.X - 1 && x <= b.X + b.W && y >= b.Y - 1 && y <= b.Y + b.H) return true;
            return false;
        }

        // ── buildings ───────────────────────────────────────────────────────────────────────────────────────────
        public bool IsUnlocked(string unlock) => unlock == "start" || Researched.Contains(unlock);

        public int StageCount => Data.megastructure?.stages?.Length ?? 0;
        public EngStage CurrentStage => Stage < StageCount ? Data.megastructure.stages[Stage] : null;
        /// <summary>The sphere is going up: the site is placed and the last stage is not done.</summary>
        public bool SphereOn => Site != null && Stage < StageCount;
        /// <summary>Crafting speed from the OutputMultiplier and SpeedMultiplier rewards so far.</summary>
        public float SphereMult => (1f + OutBonus) * (1f + SpeedBonus);

        public int CountOf(string kind)
        {
            int n = 0;
            foreach (var b in Buildings) if (b.Kind == kind) n++;
            return n;
        }

        public double CostOf(string kind)
        {
            var d = Data.Building(kind);
            int n = CountOf(kind);
            if (kind == "dock" || kind == "lab") n = Math.Max(0, n - 1);
            return d.cost * Math.Pow(T.buildingGrowth, n);
        }

        /// <summary>Why <paramref name="kind"/> can't go at (x, y), or null if it can.</summary>
        public string CanPlace(string kind, int x, int y)
        {
            var d = Data.Building(kind);
            if (d == null) return "unknown building";
            if (!IsUnlocked(d.unlock)) return "needs research";
            if (kind == "dock" || kind == "lab" || (kind == "megasite" && Site != null)) return "only one";
            if (x < 0 || y < 1 || x + d.w > W || y + d.h > H) return "off the map";
            for (int dx = 0; dx < d.w; dx++)
            for (int dy = 0; dy < d.h; dy++)
            {
                var t = Tiles[Idx(x + dx, y + dy)];
                if (kind == "harvester")
                {
                    if (t != EngTile.Vein) return "harvesters go on an ore vein";
                    if (!HasMineRecipe(VeinOre[Idx(x, y)])) return "this ore needs research";
                }
                else if (t != EngTile.Ground) return "blocked";
                if (IsEntrance(x + dx, y + dy)) return "blocks an entrance";
            }
            int e = Idx(x, y - 1);
            if (!Walkable(e)) return "entrance blocked";
            if (Money < CostOf(kind)) return "not enough money";
            return null;
        }

        bool HasMineRecipe(string ore)
        {
            foreach (var r in Data.recipes)
                if (r.IsMine && r.output == ore) return IsUnlocked(r.unlock);
            return false;
        }

        bool IsEntrance(int x, int y)
        {
            int c = Idx(x, y);
            foreach (var b in Buildings) if (b.Entrance == c) return true;
            return false;
        }

        public EngBuilding Build(string kind, int x, int y)
        {
            if (CanPlace(kind, x, y) != null) return null;
            Money -= CostOf(kind);
            return Place(kind, x, y, free: false);
        }

        EngBuilding Place(string kind, int x, int y, bool free)
        {
            var d = Data.Building(kind);
            var b = new EngBuilding
            {
                Id = _nextId++, Def = d, X = x, Y = y, W = d.w, H = d.h, Entrance = Idx(x, y - 1),
                BuildLeft = free ? 0f : T.buildWork,
            };
            if (kind == "harvester")
            {
                b.Vein = VeinOre[Idx(x, y)];
                foreach (var r in Data.recipes) if (r.IsMine && r.output == b.Vein) b.Recipe = r;
            }
            else
            {
                foreach (var r in Data.recipes)
                    if (r.building == kind && IsUnlocked(r.unlock)) { b.Recipe = r; break; }
            }
            for (int dx = 0; dx < d.w; dx++)
            for (int dy = 0; dy < d.h; dy++)
                Tiles[Idx(x + dx, y + dy)] = EngTile.Building;
            Buildings.Add(b);
            if (kind == "megasite") { Site = b; Stage = 0; StageWork = T.stageBuildWork; }
            _fields.Clear();
            return b;
        }

        public void Demolish(EngBuilding b)
        {
            if (b == Dock || b == Lab || b == Site) return;
            foreach (var w in Workers.ToArray())
            {
                if (w.Post == b) Unassign(w);
                if (w.From == b || w.To == b) DropJob(w);
            }
            for (int dx = 0; dx < b.W; dx++)
            for (int dy = 0; dy < b.H; dy++)
            {
                int c = Idx(b.X + dx, b.Y + dy);
                Tiles[c] = VeinOre[c] != null ? EngTile.Vein : EngTile.Ground;
            }
            Buildings.Remove(b);
            Money += 0.5 * b.Def.cost;
            _fields.Clear();
        }

        /// <summary>Recipes this building can run (unlocked, matching building type).</summary>
        public List<EngRecipe> RecipesFor(EngBuilding b)
        {
            var list = new List<EngRecipe>();
            if (b.Kind == "harvester") { if (b.Recipe != null) list.Add(b.Recipe); return list; }
            foreach (var r in Data.recipes) if (r.building == b.Kind && IsUnlocked(r.unlock)) list.Add(r);
            return list;
        }

        public void CycleRecipe(EngBuilding b)
        {
            var list = RecipesFor(b);
            if (list.Count < 2) return;
            int i = list.IndexOf(b.Recipe);
            b.Recipe = list[(i + 1) % list.Count];
            b.Progress = 0f;
            if (b.Recipe.role != RoleName(EngRole.Miner))
                foreach (var w in b.Staff.ToArray()) if (RoleName(w.Role) != b.Recipe.role) Retrain(w, ParseRole(b.Recipe.role));
        }

        public int Slots(EngBuilding b) =>
            b.Kind == "generator" ? (int)T.plantSlots :
            b.Kind == "dock" ? 8 :
            b.Recipe != null ? (int)T.slotsPerBuilding : 0;

        public EngRole? RoleFor(EngBuilding b) =>
            b.Kind == "generator" ? EngRole.Operator :
            b.Kind == "dock" ? EngRole.Loader :
            b.Recipe != null ? ParseRole(b.Recipe.role) : (EngRole?)null;

        public int Beds
        {
            get
            {
                int n = 0;
                foreach (var b in Buildings) if (b.Kind == "quarters" && b.Built) n += (int)T.bedsPerQuarters;
                return Math.Min(n, (int)T.crewCap);
            }
        }

        // ── workers ─────────────────────────────────────────────────────────────────────────────────────────────
        public static string RoleName(EngRole r) => r.ToString().ToLowerInvariant();
        public static EngRole ParseRole(string s) => (EngRole)Enum.Parse(typeof(EngRole), s, true);

        public double Salary(EngRole role, int level) =>
            Data.roles[(int)role].salary * Math.Pow(T.salaryGrowth, level - 1);

        public double Payroll
        {
            get
            {
                double s = 0;
                foreach (var w in Workers) s += Salary(w.Role, w.Level);
                return s;
            }
        }

        public float WorkMult(EngWorker w) => 1f + T.promoEffect * (w.Level - 1);

        /// <summary>Why a <paramref name="role"/> can't be hired now, or null.</summary>
        public string CanHire(EngRole role)
        {
            if (Workers.Count >= Beds) return Beds >= T.crewCap ? "crew limit reached" : "no free bed (build crew quarters)";
            if (Money < Payroll + Salary(role, 1)) return "can't cover the next payday";
            return null;
        }

        public EngWorker Hire(EngRole role, EngBuilding post = null)
        {
            if (CanHire(role) != null) return null;
            var home = HomeCell();
            var w = new EngWorker { Id = _nextId++, Role = role, Cell = home, X = home % W + 0.5f, Y = home / W + 0.5f };
            Workers.Add(w);
            if (post != null && RoleFor(post) == role && post.Staff.Count < Slots(post)) Assign(w, post);
            else AutoAssign(w);
            return w;
        }

        int HomeCell()
        {
            foreach (var b in Buildings) if (b.Kind == "quarters") return b.Entrance;
            return Idx(W / 2, H / 2);
        }

        public void Assign(EngWorker w, EngBuilding b)
        {
            if (w.Post == b) return;
            Unassign(w);
            DropJob(w);
            w.Post = b;
            b.Staff.Add(w);
            GoTo(w, b.Entrance);
        }

        public void Unassign(EngWorker w)
        {
            if (w.Post == null) return;
            w.Post.Staff.Remove(w);
            w.Post = null;
            w.State = EngWorkerState.Idle;
            GoTo(w, HomeCell());
        }

        public void Retrain(EngWorker w, EngRole role)
        {
            if (w.Role == role) return;
            Unassign(w);
            DropJob(w);
            w.Role = role;
        }

        public void AutoAssign(EngWorker w)
        {
            foreach (var b in Buildings)
                if (b.Built && RoleFor(b) == w.Role && b.Staff.Count < Slots(b)) { Assign(w, b); return; }
            if (w.Post == null && w.Target < 0) GoTo(w, HomeCell());
        }

        /// <summary>Adds a worker to <paramref name="b"/>: an idle one of the right role, else retrains an idle one,
        /// else hires. Returns why not, or null.</summary>
        public string AddWorker(EngBuilding b)
        {
            var role = RoleFor(b);
            if (role == null) return "no jobs here";
            if (!b.Built) return "not built yet";
            if (b.Staff.Count >= Slots(b)) return "all slots taken";
            EngWorker spare = null;
            foreach (var w in Workers)
                if (w.Post == null && w.Role == role && w.Item == null && w.From == null) { spare = w; break; }
            if (spare == null)
                foreach (var w in Workers)
                    if (w.Post == null && IsPostRole(w.Role) && w.From == null) { spare = w; break; }
            if (spare != null) { Retrain(spare, role.Value); Assign(spare, b); return null; }
            string why = CanHire(role.Value);
            if (why != null) return why;
            Hire(role.Value, b);
            return null;
        }

        public void RemoveWorker(EngBuilding b)
        {
            if (b.Staff.Count == 0) return;
            Unassign(b.Staff[b.Staff.Count - 1]);
        }

        static bool IsPostRole(EngRole r) => r != EngRole.Transporter && r != EngRole.Builder;

        public int Count(EngRole r)
        {
            int n = 0;
            foreach (var w in Workers) if (w.Role == r) n++;
            return n;
        }

        /// <summary>Retrains an idle (or the least busy) worker of another role into <paramref name="role"/>: free,
        /// keeps the level. Returns false when nobody can be spared.</summary>
        public bool RetrainInto(EngRole role)
        {
            EngWorker pick = null;
            foreach (var w in Workers)
                if (w.Role != role && w.Post == null && w.From == null && w.To == null) { pick = w; break; }
            if (pick == null) return false;
            Retrain(pick, role);
            AutoAssign(pick);
            return true;
        }

        public double PromoteCost(EngWorker w) => w.Level >= T.maxLevel ? double.PositiveInfinity
            : T.promoCost * Salary(w.Role, w.Level + 1);

        public bool Promote(EngWorker w)
        {
            double c = PromoteCost(w);
            if (Money < c) return false;
            Money -= c;
            w.Level++;
            return true;
        }

        /// <summary>Promotes the lowest-level worker of a building, or of a role when <paramref name="b"/> is null.</summary>
        public EngWorker PromoteLowest(EngBuilding b, EngRole role)
        {
            EngWorker best = null;
            var pool = b != null ? (IEnumerable<EngWorker>)b.Staff : Workers;
            foreach (var w in pool)
                if ((b != null || w.Role == role) && w.Level < T.maxLevel && (best == null || w.Level < best.Level)) best = w;
            return best != null && Promote(best) ? best : null;
        }

        // ── veins ───────────────────────────────────────────────────────────────────────────────────────────────
        /// <summary>Tap a vein by hand for a spot sale (6 a minute at most).</summary>
        public bool Tap(int x, int y)
        {
            if (!InBounds(x, y) || Tiles[Idx(x, y)] != EngTile.Vein || TapTokens < 1f) return false;
            string ore = VeinOre[Idx(x, y)];
            TapTokens -= 1f;
            Earn(Data.Price(ore) * T.veinPrice);
            return true;
        }

        void Earn(double v)
        {
            Money += v;
            Lifetime += v;
            IncomeThisPayday += v;
        }

        // ── research ────────────────────────────────────────────────────────────────────────────────────────────
        public EngResearch NextResearch
        {
            get
            {
                if (Researching != null) return Researching;
                foreach (var r in Data.research) if (!Researched.Contains(r.id)) return r;
                return null;
            }
        }

        /// <summary>Lab deliveries: Auto waits until cash reaches goodsStartAt of the research cost plus two
        /// paydays (as the crew sim's planner does), so hauling for the lab doesn't starve the first sales.</summary>
        public EngLabMode LabMode = EngLabMode.Auto;

        public bool DeliverGoods
        {
            get
            {
                if (LabMode != EngLabMode.Auto) return LabMode == EngLabMode.Now;
                var r = NextResearch;
                return r != null && Money >= T.goodsStartAt * r.cost + 2 * Payroll;
            }
        }

        public int GoodsAtLab(EngResearch r) => r == null || string.IsNullOrEmpty(r.goods) ? 0 : Get(Lab.In, r.goods);

        public string CanStartResearch()
        {
            var r = NextResearch;
            if (r == null) return "all done";
            if (Researching != null) return "running";
            if (GoodsAtLab(r) < r.goodsQty) return $"needs {r.goodsQty - GoodsAtLab(r)} more {r.goods} at the lab";
            if (Money < r.cost) return "not enough money";
            return null;
        }

        public bool StartResearch()
        {
            if (CanStartResearch() != null) return false;
            var r = NextResearch;
            Money -= r.cost;
            if (r.goodsQty > 0) Take(Lab.In, r.goods, r.goodsQty);
            Researching = r;
            ResearchLeft = r.timer * ResearchTimerScale;
            Note($"Research started: {r.name}");
            return true;
        }

        // ── stock helpers ───────────────────────────────────────────────────────────────────────────────────────
        public static int Get(Dictionary<string, int> d, string k) => k != null && d.TryGetValue(k, out var v) ? v : 0;
        static void Add(Dictionary<string, int> d, string k, int n) => d[k] = Get(d, k) + n;
        static void Take(Dictionary<string, int> d, string k, int n)
        {
            int v = Get(d, k) - n;
            if (v <= 0) d.Remove(k); else d[k] = v;
        }
        static int Total(Dictionary<string, int> d)
        {
            int n = 0;
            foreach (var v in d.Values) n += v;
            return n;
        }

        void Note(string s)
        {
            Log.Add($"{FormatTime(Time)}  {s}");
            if (Log.Count > 40) Log.RemoveAt(0);
        }

        public static string FormatTime(float t)
        {
            int s = (int)t;
            return s >= 3600 ? $"{s / 3600}h{s / 60 % 60:00}m" : $"{s / 60}:{s % 60:00}";
        }

        // ── simulation ──────────────────────────────────────────────────────────────────────────────────────────
        /// <summary>Advances the world by <paramref name="dt"/> seconds in steps of at most 0.1 s.</summary>
        public void Advance(float dt)
        {
            while (dt > 1e-5f)
            {
                float s = Math.Min(0.1f, dt);
                Step(s);
                dt -= s;
            }
        }

        void Step(float dt)
        {
            Time += dt;
            TapTokens = Math.Min(6f, TapTokens + dt / 10f);
            Payday(dt);
            Power(dt);
            Produce(dt);
            Research(dt);
            Trucking(dt);
            MegaSite();
            _boardIn -= dt;
            if (_boardIn <= 0f) { JobBoard(); _boardIn = 0.5f; }
            foreach (var w in Workers) Act(w, dt);
        }

        void Payday(float dt)
        {
            if (Strike && Money >= Owed)
            {
                Money -= Owed; Owed = 0; Strike = false;
                Note("Strike over: the crew is paid");
            }
            PaydayIn -= dt;
            if (PaydayIn > 0f) return;
            PaydayIn += T.payday;
            IncomeLastPayday = IncomeThisPayday;
            IncomeThisPayday = 0;
            // goods at the dock that no truck orders sell on the spot market
            var keep = OrderItems();
            foreach (var k in new List<string>(Dock.In.Keys))
            {
                if (keep.Contains(k)) continue;
                int n = Get(Dock.In, k) - SphereHold(k);        // sphere parts at the dock are not sold
                if (n <= 0) continue;
                Earn(n * Data.Price(k) * T.veinPrice);
                Take(Dock.In, k, n);
            }
            double due = Payroll + Owed;
            if (Money >= due) { Money -= due; Owed = 0; Strike = false; }
            else
            {
                Owed = due - Money; Money = 0;
                if (!Strike) Note($"Payday missed: the crew strikes until ${Owed:0} is paid");
                Strike = true;
            }
        }

        void Power(float dt)
        {
            float supply = 0f, demand = 0f;
            foreach (var b in Buildings)
            {
                if (!b.Built) continue;
                if (b.Kind == "generator")
                {
                    if (Get(b.In, "coal") <= 0) { b.Status = "no coal"; continue; }
                    float s = 0f;
                    foreach (var w in b.Staff) if (w.State == EngWorkerState.Working && !Strike) s += T.evPerOperator * WorkMult(w);
                    supply += s;
                    b.Status = s > 0 ? $"{s:0} eV" : "no operators";
                }
                else if (b.Recipe != null && b.Recipe.power > 0 && b.Active)
                    demand += b.Recipe.power == 3 ? T.drawEVAntimatter : b.Recipe.power == 2 ? T.drawEVElectro : T.drawEV;
            }
            PowerSupply = supply; PowerDemand = demand;
            PowerRatio = demand <= 0f ? 1f : Math.Min(1f, supply / demand);
            // coal burned for the power used, spread over the generators that have coal
            _coalAcc += Math.Min(supply, demand) / 100f * T.coalUse / 60f * dt;
            while (_coalAcc >= 1f)
            {
                EngBuilding g = null;
                foreach (var b in Buildings) if (b.Kind == "generator" && Get(b.In, "coal") > 0) { g = b; break; }
                if (g == null) { _coalAcc = 0f; break; }
                Take(g.In, "coal", 1);
                _coalAcc -= 1f;
            }
        }

        void Produce(float dt)
        {
            foreach (var b in Buildings)
            {
                b.Active = false;
                if (!b.Built) { b.Status = "under construction"; continue; }
                var r = b.Recipe;
                if (r == null || b.Kind == "generator") continue;
                float work = 0f;
                foreach (var w in b.Staff) if (w.State == EngWorkerState.Working) work += WorkMult(w);
                if (Strike) { b.Status = "on strike"; continue; }
                if (work <= 0f) { b.Status = b.Staff.Count == 0 ? "no workers" : "workers walking"; continue; }
                if (Get(b.Out, r.output) >= OutLimit(r.output)) { b.Status = "output full"; continue; }
                bool have = true;
                foreach (var q in r.inputs) if (Get(b.In, q.item) < q.qty) have = false;
                if (!have) { b.Status = "waiting for inputs"; continue; }
                b.Active = true;
                float power = r.power > 0 ? PowerRatio : 1f;
                if (r.power > 0 && power <= 0f) { b.Status = "no power"; continue; }
                b.Progress += dt * work * T.workRate * power * SphereMult / r.craft;
                b.Status = r.power > 0 && power < 1f ? $"low power {power:P0}" : "working";
                if (b.Progress >= 1f)
                {
                    b.Progress -= 1f;
                    foreach (var q in r.inputs) Take(b.In, q.item, q.qty);
                    Add(b.Out, r.output, 1);
                }
            }
        }

        void Research(float dt)
        {
            if (Researching == null) return;
            ResearchLeft -= dt;
            if (ResearchLeft > 0f) return;
            Researched.Add(Researching.id);
            Note($"Research done: {Researching.name}");
            Researching = null;
            AssignRecipes();
        }

        void AssignRecipes()
        {
            foreach (var b in Buildings)
                if (b.Recipe == null && b.Kind != "harvester")
                    foreach (var r in Data.recipes)
                        if (r.building == b.Kind && IsUnlocked(r.unlock)) { b.Recipe = r; break; }
        }

        /// <summary>Items trucks order: the unlocked products within orderSpan chain steps of the newest.</summary>
        public HashSet<string> OrderItems()
        {
            int maxD = 0;
            foreach (var r in Data.recipes)
                if (IsUnlocked(r.unlock)) maxD = Math.Max(maxD, Data.Item(r.output).depth);
            var s = new HashSet<string>();
            foreach (var r in Data.recipes)
                if (IsUnlocked(r.unlock) && Data.Item(r.output).depth >= maxD - T.orderSpan) s.Add(r.output);
            return s;
        }

        public double OrderPay(EngTruck t) =>
            t.Qty * Data.Price(t.Item) * (1 + T.orderPremium * Data.Item(t.Item).depth);

        public int Bays => Math.Min(4, 1 + Count(EngRole.Loader) / Math.Max(1, (int)T.loadersPerBay));

        void Trucking(float dt)
        {
            while (Trucks.Count < Bays) Trucks.Add(new EngTruck { Bay = Trucks.Count, Away = 10f });
            float load = 0f;
            foreach (var w in Dock.Staff) if (w.State == EngWorkerState.Working && !Strike) load += T.loadRate * WorkMult(w);
            Dock.Status = Dock.Staff.Count == 0 ? "no loaders" : $"{load:0.0} items/s";
            load = Supply(dt, load);
            foreach (var t in Trucks)
            {
                if (t.Away > 0f)
                {
                    t.Away -= dt;
                    if (t.Away <= 0f) NewOrder(t);
                    continue;
                }
                if (load <= 0f || Get(Dock.In, t.Item) - SphereHold(t.Item) <= 0) continue;
                t.LoadAcc += load * dt;
                load = 0f;                                 // one truck loads at a time
                while (t.LoadAcc >= 1f && Get(Dock.In, t.Item) - SphereHold(t.Item) > 0 && t.Loaded < t.Qty)
                {
                    Take(Dock.In, t.Item, 1);
                    t.Loaded++;
                    t.LoadAcc -= 1f;
                }
                if (t.Loaded >= t.Qty)
                {
                    double pay = OrderPay(t);
                    Earn(pay);
                    Note($"Truck paid ${pay:0} for {t.Qty} {Data.Item(t.Item).name}");
                    t.Away = T.truckTurnaround;
                    t.Loaded = 0; t.LoadAcc = 0f; t.Item = null;
                }
            }
        }

        void NewOrder(EngTruck t)
        {
            // trucks order what the company makes (trucks wait, no deadlines), else any order item
            var all = OrderItems();
            var items = new List<string>();
            foreach (var bl in Buildings)
                if (bl.Built && bl.Recipe != null && all.Contains(bl.Recipe.output) && !items.Contains(bl.Recipe.output))
                    items.Add(bl.Recipe.output);
            if (items.Count == 0) items.AddRange(all);
            items.RemoveAll(k => SphereHold(k) > 0);            // sphere parts are not for sale
            if (items.Count == 0) { t.Away = 10f; return; }
            items.Sort(string.CompareOrdinal);
            t.Item = items[_rng.Next(items.Count)];
            t.Qty = (int)T.orderSize;
            t.Loaded = 0;
        }

        // ── megastructure ───────────────────────────────────────────────────────────────────────────────────────
        /// <summary>Parts of <paramref name="item"/> still to be made for the sphere: every remaining stage's cost
        /// less what the current stage already has on site. 0 when the sphere is not going up.</summary>
        public int SphereNeed(string item)
        {
            if (!SphereOn) return 0;
            int n = 0;
            for (int i = Stage; i < StageCount; i++)
                foreach (var q in Data.megastructure.stages[i].costs) if (q.item == item) n += q.qty;
            return Math.Max(0, n - Get(Site.In, item));
        }

        int SphereHold(string item) => SphereNeed(item);

        /// <summary>Output stock a building stops at: outCap plus the sphere parts still needed while it goes up.</summary>
        public int OutLimit(string item) => SphereOn ? (int)T.outCap + SphereNeed(item) : OutCap;

        public bool StageReady()
        {
            if (!SphereOn || !Site.Built) return false;
            foreach (var q in CurrentStage.costs) if (Get(Site.In, q.item) < q.qty) return false;
            return true;
        }

        /// <summary>Once every part is on site and builders have spent the stage's work, the stage completes.</summary>
        void MegaSite()
        {
            if (!StageReady() || StageWork > 0f) return;
            var st = CurrentStage;
            foreach (var q in st.costs) Take(Site.In, q.item, q.qty);
            if (st.reward == "OutputMultiplier") OutBonus += st.value;
            else if (st.reward == "SpeedMultiplier") SpeedBonus += st.value;
            else PrestigeBonus += st.value;
            Stage++;
            StageWork = T.stageBuildWork;
            Note($"{Data.megastructure.name}: {st.name} complete ({Stage}/{StageCount})");
            foreach (var w in Workers)
                if (w.OnStage) { w.OnStage = false; w.To = null; w.State = EngWorkerState.Idle; }
        }

        // ── supply truck ────────────────────────────────────────────────────────────────────────────────────────
        public double SupplyCost => Data.supply == null ? 0 : Data.supply.supplyBatch * Data.supply.supplyPrice * Data.Price(Data.supply.item);

        /// <summary>The supply truck is on once the dyson_node recipe is unlocked. Every supplyTrip seconds it brings
        /// supplyBatch items to the dock, charged on arrival (it waits when the cash isn't there); loaders unload it
        /// into the dock's stock. Returns the loading capacity left for the trucks.</summary>
        float Supply(float dt, float load)
        {
            var sp = Data.supply;
            if (sp == null || string.IsNullOrEmpty(sp.item)) return load;
            if (SupplyWaiting > 0 && load > 0f)
            {
                _unloadAcc += load * dt;
                while (_unloadAcc >= 1f && SupplyWaiting > 0) { Add(Dock.Out, sp.item, 1); SupplyWaiting--; _unloadAcc -= 1f; }
                load = 0f;                                      // the loaders are busy with it
            }
            else _unloadAcc = 0f;
            if (!SupplyActive)
            {
                if (!SupplyNeeded(sp.item)) return load;
                if (Get(Dock.Out, sp.item) + SupplyWaiting > (int)(sp.supplyBatch / 2)) return load;
                SupplyActive = true;
                SupplyIn = sp.supplyTrip;
            }
            if (SupplyIn > 0f) SupplyIn -= dt;
            if (SupplyIn <= 0f && Money >= SupplyCost + Payroll)
            {
                Money -= SupplyCost;
                SupplyWaiting += (int)sp.supplyBatch;
                SupplyActive = false;
                SupplyTrips++;
                Note($"Supply truck: {(int)sp.supplyBatch} {Data.Item(sp.item).name} for ${SupplyCost:0}");
            }
            return load;
        }

        /// <summary>True once a recipe that takes the supply item is unlocked (dyson_node).</summary>
        bool SupplyNeeded(string item)
        {
            foreach (var r in Data.recipes)
                if (IsUnlocked(r.unlock))
                    foreach (var q in r.inputs) if (q.item == item) return true;
            return false;
        }

        /// <summary>Dev helper (the sandbox's "Skip to Engineering" button): research up to superconductors, cash for
        /// the 3 assembly buildings and 10 paydays of payroll, and 20 of each input the Engineering recipes take from
        /// earlier steps in the dock's stock. Changes nothing else.</summary>
        public void SkipToEngineering()
        {
            foreach (var r in Data.research)
            {
                Researched.Add(r.id);
                if (r.id == "superconductors") break;
            }
            if (Researching != null && Researched.Contains(Researching.id)) Researching = null;
            AssignRecipes();
            Money += CostOf("assembly_line") + CostOf("clean_room") + CostOf("antimatter_lab") + 10 * Payroll;
            var made = new HashSet<string>();
            foreach (var r in Data.recipes) if (!IsEngineeringRecipe(r)) made.Add(r.output);
            foreach (var r in Data.recipes)
                if (IsEngineeringRecipe(r))
                    foreach (var q in r.inputs)
                        if (made.Contains(q.item)) Dock.Out[q.item] = Get(Dock.Out, q.item) < 20 ? 20 : Get(Dock.Out, q.item);
        }

        bool IsEngineeringRecipe(EngRecipe r) =>
            r.building == "assembly_line" || r.building == "clean_room" || r.building == "antimatter_lab";

        // ── job board (transporters) ────────────────────────────────────────────────────────────────────────────
        struct Need { public EngBuilding To; public string Item; public int Qty, Priority; }

        public const int PrioLab = 0, PrioSite = 1, PrioCoal = 2, PrioInput = 3, PrioOrder = 4, PrioSurplus = 5;

        void JobBoard()
        {
            var needs = new List<Need>();
            var r = NextResearch;
            if (r != null && Researching == null && r.goodsQty > 0 && DeliverGoods)
                AddNeed(needs, Lab, r.goods, r.goodsQty - GoodsAtLab(r), PrioLab);
            if (Site != null && Site.Built && SphereOn)
                foreach (var q in CurrentStage.costs)
                    AddNeed(needs, Site, q.item, q.qty - Get(Site.In, q.item), PrioSite);
            foreach (var b in Buildings)
            {
                if (!b.Built) continue;
                if (b.Kind == "generator" && b.Staff.Count > 0) AddNeed(needs, b, "coal", 10 - Get(b.In, "coal"), PrioCoal);
                else if (b.Recipe != null && !b.Recipe.IsMine && b.Staff.Count > 0)
                    foreach (var q in b.Recipe.inputs)
                        AddNeed(needs, b, q.item, Math.Max((int)T.bufferUnits, q.qty * 2) - Get(b.In, q.item), PrioInput);
            }
            foreach (var t in Trucks)
                if (t.Away <= 0f && t.Item != null)
                    AddNeed(needs, Dock, t.Item, t.Qty - t.Loaded - Get(Dock.In, t.Item), PrioOrder);
            needs.Sort((a, b) => a.Priority.CompareTo(b.Priority));

            var idle = new List<EngWorker>();
            foreach (var w in Workers)
                if (w.Role == EngRole.Transporter && w.From == null && w.To == null && w.State != EngWorkerState.Confused) idle.Add(w);

            foreach (var n in needs)
            {
                int left = n.Qty;
                while (left > 0 && idle.Count > 0)
                {
                    var src = NearestSource(n.Item, n.To);
                    if (src == null) break;
                    var w = NearestWorker(idle, src.Entrance);
                    int q = Math.Min(Math.Min(Capacity(w), left), Get(src.Out, n.Item) - Get(src.Outgoing, n.Item));
                    StartHaul(w, src, n.To, n.Item, q, n.Priority);
                    idle.Remove(w);
                    left -= q;
                }
            }
            // surplus: full-ish output nobody asked for goes to the dock to be sold
            foreach (var b in Buildings)
            {
                if (idle.Count == 0) break;
                if (b == Dock || b.Recipe == null) continue;
                foreach (var k in new List<string>(b.Out.Keys))
                {
                    if (idle.Count == 0) break;
                    if (SphereHold(k) > 0) continue;                // sphere parts stay for the site
                    int free = Get(b.Out, k) - Get(b.Outgoing, k);
                    if (free < Math.Min(Capacity(idle[0]), OutCap / 2)) continue;
                    var w = NearestWorker(idle, b.Entrance);
                    StartHaul(w, b, Dock, k, Math.Min(Capacity(w), free), PrioSurplus);
                    idle.Remove(w);
                }
            }
        }

        void AddNeed(List<Need> needs, EngBuilding to, string item, int qty, int prio)
        {
            qty -= Get(to.Incoming, item);
            if (qty > 0) needs.Add(new Need { To = to, Item = item, Qty = qty, Priority = prio });
        }

        public int Capacity(EngWorker w) => (int)Math.Round(T.tCapacity * WorkMult(w));

        EngBuilding NearestSource(string item, EngBuilding to)
        {
            EngBuilding best = null;
            int bd = int.MaxValue;
            foreach (var b in Buildings)
            {
                if (b == to || b == Lab || !b.Built) continue;     // the dock's Out holds supply and dev-granted stock
                if (Get(b.Out, item) - Get(b.Outgoing, item) <= 0) continue;
                int d = Math.Abs(b.X - to.X) + Math.Abs(b.Y - to.Y);
                if (d < bd) { bd = d; best = b; }
            }
            return best;
        }

        EngWorker NearestWorker(List<EngWorker> pool, int cell)
        {
            EngWorker best = null;
            float bd = float.MaxValue;
            float cx = cell % W + 0.5f, cy = cell / W + 0.5f;
            foreach (var w in pool)
            {
                float d = Math.Abs(w.X - cx) + Math.Abs(w.Y - cy);
                if (d < bd) { bd = d; best = w; }
            }
            return best;
        }

        void StartHaul(EngWorker w, EngBuilding from, EngBuilding to, string item, int qty, int prio)
        {
            w.From = from; w.To = to; w.Item = item; w.Qty = qty; w.Carrying = false; w.Priority = prio;
            Add(from.Outgoing, item, qty);
            Add(to.Incoming, item, qty);
            GoTo(w, from.Entrance);
        }

        void DropJob(EngWorker w)
        {
            if (w.Item != null && w.From != null)
            {
                if (!w.Carrying) Take(w.From.Outgoing, w.Item, w.Qty);
                if (w.To != null) Take(w.To.Incoming, w.Item, w.Qty);
            }
            w.From = null; w.To = null; w.Item = null; w.Qty = 0; w.Carrying = false; w.OnStage = false;
        }

        // ── workers acting and walking ──────────────────────────────────────────────────────────────────────────
        void GoTo(EngWorker w, int cell)
        {
            w.Target = cell;
            w.State = w.Cell == cell && AtCentre(w) ? EngWorkerState.Working : EngWorkerState.Walking;
            w.StateTime = 0f;
        }

        bool AtCentre(EngWorker w) =>
            Math.Abs(w.X - (w.Cell % W + 0.5f)) < 0.02f && Math.Abs(w.Y - (w.Cell / W + 0.5f)) < 0.02f;

        void Act(EngWorker w, float dt)
        {
            w.StateTime += dt;
            if (Strike) return;                        // on strike: everyone downs tools until paid
            if (w.State == EngWorkerState.Confused)
            {
                if (w.StateTime < ConfusedRetry) return;
                // give the job back to the board and try again
                DropJob(w);
                w.State = EngWorkerState.Idle;
                if (w.Post != null) GoTo(w, w.Post.Entrance);
                else if (w.Role == EngRole.Builder || w.Role == EngRole.Transporter) w.Target = -1;
                else GoTo(w, HomeCell());
                return;
            }
            if (w.Role == EngRole.Builder) BuilderJob(w);
            if (w.Role == EngRole.Transporter && w.From == null && w.To == null && w.Target < 0) GoTo(w, HomeCell());
            if (w.Target >= 0 && (w.Cell != w.Target || !AtCentre(w)))
            {
                Walk(w, dt);
                return;
            }
            if (w.Target >= 0 && w.State == EngWorkerState.Walking) { w.State = EngWorkerState.Working; w.StateTime = 0f; }
            Arrive(w, dt);
        }

        void Arrive(EngWorker w, float dt)
        {
            if (w.Role == EngRole.Transporter && w.Item != null)
            {
                if (!w.Carrying && w.Cell == w.From.Entrance)
                {
                    int q = Math.Min(w.Qty, Get(w.From.Out, w.Item));
                    Take(w.From.Outgoing, w.Item, w.Qty);
                    Take(w.From.Out, w.Item, q);
                    Take(w.To.Incoming, w.Item, w.Qty - q);
                    w.Qty = q;
                    if (q == 0) { DropJob(w); return; }
                    w.Carrying = true;
                    GoTo(w, w.To.Entrance);
                }
                else if (w.Carrying && w.Cell == w.To.Entrance)
                {
                    Add(w.To.In, w.Item, w.Qty);
                    Take(w.To.Incoming, w.Item, w.Qty);
                    w.From = null; w.To = null; w.Item = null; w.Qty = 0; w.Carrying = false;
                    w.State = EngWorkerState.Idle;
                }
            }
            else if (w.Role == EngRole.Builder && w.OnStage && w.To != null && w.Cell == w.To.Entrance && !Strike)
            {
                if (StageReady()) StageWork -= dt * WorkMult(w);
            }
            else if (w.Role == EngRole.Builder && !w.OnStage && w.To != null && w.Cell == w.To.Entrance && !Strike)
            {
                w.To.BuildLeft -= dt * WorkMult(w);
                if (w.To.Built)
                {
                    Note($"{w.To.Def.name} built");
                    w.To = null;
                    w.State = EngWorkerState.Idle;
                    foreach (var x in Workers) if (x.Post == null && IsPostRole(x.Role)) AutoAssign(x);
                }
            }
        }

        bool AnyUnbuilt()
        {
            foreach (var b in Buildings) if (!b.Built) return true;
            return false;
        }

        void BuilderJob(EngWorker w)
        {
            if (w.OnStage)
            {
                if (StageReady() && !AnyUnbuilt()) return;      // construction comes before the stage
                w.OnStage = false; w.To = null;
            }
            if (w.To != null && (w.To.Built || !Buildings.Contains(w.To))) w.To = null;
            if (w.To != null) return;
            EngBuilding best = null;
            int bd = int.MaxValue;
            foreach (var b in Buildings)
            {
                if (b.Built) continue;
                int d = Math.Abs(b.Entrance % W - w.Cell % W) + Math.Abs(b.Entrance / W - w.Cell / W);
                if (d < bd) { bd = d; best = b; }
            }
            if (best != null) { w.To = best; GoTo(w, best.Entrance); }
            else if (StageReady()) { w.To = Site; w.OnStage = true; GoTo(w, Site.Entrance); }
            else if (w.Target != HomeCell()) GoTo(w, HomeCell());
        }

        public float WalkSpeed(EngWorker w) => T.tSpeed * (w.Role == EngRole.Transporter ? 1f : 2f);

        void Walk(EngWorker w, float dt)
        {
            var field = Field(w.Target);
            int cx = w.Cell % W, cy = w.Cell / W;
            int next = -1;
            if (w.Cell == w.Target) next = w.Cell;
            else
            {
                int best = Unreachable;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nx = cx + dx, ny = cy + dy;
                    if (!CanStep(cx, cy, dx, dy)) continue;
                    int f = field[Idx(nx, ny)];
                    if (f == Unreachable) continue;
                    int v = f + (dx != 0 && dy != 0 ? DiagonalCost : StraightCost);
                    if (v < best) { best = v; next = Idx(nx, ny); }
                }
            }
            if (next < 0)
            {
                w.State = EngWorkerState.Confused;
                w.StateTime = 0f;
                return;
            }
            w.State = EngWorkerState.Walking;
            float tx = next % W + 0.5f, ty = next / W + 0.5f;
            float ddx = tx - w.X, ddy = ty - w.Y;
            float dist = (float)Math.Sqrt(ddx * ddx + ddy * ddy);
            float step = WalkSpeed(w) * dt;
            w.WalkPhase += step;
            if (dist > 1e-4f) w.Heading = (float)Math.Atan2(ddx, ddy);
            if (step >= dist) { w.X = tx; w.Y = ty; w.Cell = next; }
            else { w.X += ddx / dist * step; w.Y += ddy / dist * step; }
        }

        bool CanStep(int x, int y, int dx, int dy)
        {
            int nx = x + dx, ny = y + dy;
            if (!InBounds(nx, ny) || !Walkable(Idx(nx, ny))) return false;
            if (dx != 0 && dy != 0 && (!Walkable(Idx(x + dx, y)) || !Walkable(Idx(x, y + dy)))) return false;
            return true;
        }

        /// <summary>Path cost to <paramref name="target"/> from every cell (Dijkstra, 8 neighbours, no corner
        /// cutting), cached until the map changes.</summary>
        public int[] Field(int target)
        {
            if (_fields.TryGetValue(target, out var f)) return f;
            f = new int[W * H];
            for (int i = 0; i < f.Length; i++) f[i] = Unreachable;
            var open = new SortedSet<(int cost, int cell)>();
            f[target] = 0;
            open.Add((0, target));
            while (open.Count > 0)
            {
                var (c, cell) = open.Min;
                open.Remove(open.Min);
                if (c > f[cell]) continue;
                int x = cell % W, y = cell / W;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0 || !CanStep(x, y, dx, dy)) continue;
                    int n = Idx(x + dx, y + dy);
                    int nc = c + (dx != 0 && dy != 0 ? DiagonalCost : StraightCost);
                    if (nc < f[n]) { f[n] = nc; open.Add((nc, n)); }
                }
            }
            _fields[target] = f;
            return f;
        }
    }
}
