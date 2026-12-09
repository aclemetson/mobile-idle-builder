using System;
using System.Collections.Generic;
using System.Linq;
using MobileIdleBuilder.Crew;
using NUnit.Framework;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MobileIdleBuilder.Tests
{
    /// <summary>C5b: research goods hauled to the crew world's lab. Data, the job board, the drop, prestige, text and saves.</summary>
    [TestFixture]
    public class CrewLabTests
    {
        static readonly CrewConfig Cfg = CrewConfig.Default;

        // The sim's RESEARCH_GOODS (scripts/crew_money.py), spelled out here so a data edit has to agree with it.
        static readonly Dictionary<string, string> SimGoods = new Dictionary<string, string>
        {
            { "base_metals", "hematite" }, { "roasting", "chalcopyrite" }, { "steelmaking", "iron_oxide" }, { "electrolysis", "steel" },
            { "light_alloys", "aluminium_ingot" }, { "semiconductors", "titanium_alloy" }, { "superconductors", "semiconductor_wafer" },
            { "metamaterials", "superconductor" }, { "circuitry", "metamaterial" }, { "containment", "quantum_processor" },
            { "structures", "plasma_containment_ring" }, { "antimatter", "orbital_frame" }, { "gravitics", "antimatter_cell" },
            { "dyson_engineering", "graviton_lens" },
        };

        static ResearchSO[] AllResearch => Resources.Load<ResearchDatabaseSO>("ResearchDatabase").allResearch.Where(r => r != null).ToArray();
        static SiteSO Foundry() => Resources.Load<SiteDatabaseSO>("SiteDatabase").allSites.Single(s => s.id == "site_foundry");
        static BuildingSO Building(string id) => Resources.Load<BuildingDatabaseSO>("BuildingDatabase").allBuildings.Single(b => b != null && b.id == id);

        static GameConfigSO Config() =>
            UnityEditor.AssetDatabase.LoadAssetAtPath<GameConfigSO>("Assets/Data/settings/game_config.asset");

        // ── Data ─────────────────────────────────────────────────────────────

        [Test]
        public void EachCrewResearch_Deliveries_MatchTheSimsGoodsAndTheQuantityFormula()
        {
            var cfg = Config();
            Assert.AreEqual(0.1f, cfg.crewGoodsShare, 1e-6, "crew_goods_share");
            Assert.AreEqual(0.2f, cfg.crewGoodsStartAt, 1e-6, "crew_goods_start_at");
            var byId = AllResearch.ToDictionary(r => r.id);
            foreach (var kv in SimGoods)
            {
                var r = byId[kv.Key];
                Assert.AreEqual(1, r.deliveries.Length, $"{kv.Key}: one goods line");
                Assert.AreEqual(kv.Value, r.deliveries[0].item.id, $"{kv.Key}: the sim's goods");
                Assert.Greater(r.deliveries[0].quantity, 0);
                if (kv.Key == "base_metals" || kv.Key == "roasting") continue;   // the opening's own goods (C10b, CrewOpeningTests)
                double exact = cfg.crewGoodsShare * r.moneyCost / (r.deliveries[0].item.baseSellValue / cfg.crewMoneyScale);
                Assert.AreEqual(Math.Ceiling(exact - 1e-6), r.deliveries[0].quantity, $"{kv.Key}: ceil(share x cost / (base value / scale)) = ceil({exact})");
            }
            Assert.AreEqual(8, byId["base_metals"].deliveries[0].quantity, "C10b: Hematite 8 for Base Metals (the opening)");
        }

        [Test]
        public void OreProspecting_AndTheGridExpansions_HaveNoGoods()
        {
            foreach (var r in AllResearch.Where(ResearchService.IsCrewResearch))
            {
                if (SimGoods.ContainsKey(r.id)) continue;
                Assert.IsFalse(ResearchDeliveries.Needs(r), $"{r.id} has no goods");
            }
            Assert.IsTrue(AllResearch.Any(r => r.id == "ore_prospecting"));
            Assert.IsTrue(AllResearch.Any(r => r.id.StartsWith("grid_expansion_engineering")));
        }

        [Test]
        public void TheLab_IsAFreeBaseBuilding_AtItsCell_ThatCantBeMovedOrRemoved()
        {
            var site = Foundry();
            var bb = site.baseBuildings.Single(b => b.buildingId == "crew_lab");
            Assert.AreEqual(new Vector2Int(14, 6), new Vector2Int(bb.x, bb.y), "the lab's cell");
            var lab = Building("crew_lab");
            Assert.AreEqual(new Vector2Int(2, 2), lab.footprint);
            Assert.AreEqual(0, lab.moneyCost);
            Assert.AreEqual(0, lab.entropyCost);
            Assert.IsTrue(lab.baseOnly);
            Assert.IsEmpty(lab.crewRole ?? "", "no workers");
            Assert.AreEqual(WorldGate.Engineering, lab.world);
            Assert.IsFalse(BaseBuildingRules.CanMove(lab));
            Assert.IsFalse(BaseBuildingRules.CanRemove(lab));
            StringAssert.Contains("research lab", BaseBuildingRules.RefusalText(lab));
            StringAssert.Contains("truck dock", BaseBuildingRules.RefusalText(Building("truck_dock")));

            var dock = site.baseBuildings.Single(b => b.buildingId == "truck_dock");
            var dockSize = Building("truck_dock").footprint;
            var area = BuildAreaRules.Area(0, 22, 22);
            for (int x = 0; x < lab.footprint.x; x++)
                for (int y = 0; y < lab.footprint.y; y++)
                {
                    var c = new Vector2Int(bb.x + x, bb.y + y);
                    Assert.IsTrue(area.Contains(c), $"{c} is inside the starting area");
                    Assert.IsFalse(site.baseFields.Any(f => f.x == c.x && f.y == c.y), $"{c} is not a base vein");
                    Assert.AreNotEqual(site.crewSpawn, c, "not the spawn");
                    bool onDock = c.x >= dock.x && c.x < dock.x + dockSize.x && c.y >= dock.y && c.y < dock.y + dockSize.y;
                    Assert.IsFalse(onDock, $"{c} is not on the dock");
                }
        }

        // ── The board ────────────────────────────────────────────────────────

        const int Ore = 101, Oxide = 102, Goods = 103;

        static CrewBoardBuilding Bld(int key, int x, int y) => new CrewBoardBuilding { Key = key, SpotX = x, SpotY = y, OutputCapacity = 20 };

        static CrewBoardBuilding Src(int key, int x, int y, int item, int n) { var b = Bld(key, x, y); b.Out[item] = n; return b; }

        static CrewBoardBuilding Lab(int key, int x, int y, CrewLabMode mode, double money, long cost, int remaining, double payroll = 0d, int item = Goods)
        {
            var b = Bld(key, x, y);
            b.IsLab = true; b.LabMode = mode; b.LabMoney = money; b.LabPayroll = payroll;
            b.LabWants.Add(new CrewLabWant { Item = item, Remaining = remaining, MoneyCost = cost });
            return b;
        }

        static CrewBoardBuilding Consumer(int key, int x, int y, int item)
        {
            var b = Bld(key, x, y); b.Running = true;
            b.Inputs.Add(new CrewBoardInput { Item = item, RecipeQty = 3, Have = 0 });
            return b;
        }

        static CrewBoardWorker W(int id, int x = 0, int y = 0) => new CrewBoardWorker { Id = id, X = x, Y = y, Level = 1 };

        [Test]
        public void LabNeeds_ComeBeforeBuildingInputs()
        {
            var ore = Src(1, 0, 0, Ore, 100);
            var goods = Src(2, 0, 1, Goods, 100);
            var consumer = Consumer(3, 3, 0, Ore);
            var lab = Lab(4, 6, 0, CrewLabMode.Now, 0d, 100000, 8);
            var plans = CrewJobBoard.Plan(new[] { consumer, ore, goods, lab }, new[] { W(1), W(2) }, Cfg);
            Assert.AreEqual(2, plans.Count);
            Assert.AreEqual(CrewJobBoard.PrioLab, plans[0].Priority);
            Assert.AreEqual(4, plans[0].Dest, "the lab first");
            Assert.AreEqual(8, plans[0].Qty);
            Assert.AreEqual(CrewJobBoard.PrioInput, plans[1].Priority, "then the building input");
            Assert.IsTrue(CrewJobBoard.PrioLab < CrewJobBoard.PrioInput);

            var one = CrewJobBoard.Plan(new[] { consumer, ore, goods, lab }, new[] { W(1) }, Cfg);
            Assert.AreEqual(4, one[0].Dest, "with one transporter, the lab gets it");
        }

        [Test]
        public void TheLabNeed_IsWhatIsLeftMinusWhatIsOnTheWay()
        {
            var goods = Src(2, 0, 1, Goods, 100);
            var lab = Lab(4, 6, 0, CrewLabMode.Now, 0d, 100000, 20);
            lab.Incoming[Goods] = 8;
            var needs = CrewJobBoard.OpenNeeds(new[] { goods, lab }, Cfg);
            Assert.AreEqual(1, needs.Count);
            Assert.IsTrue(needs[0].IsLab);
            Assert.IsFalse(needs[0].IsOrder);
            Assert.AreEqual(12, needs[0].Wanted);
            Assert.AreEqual(8, needs[0].OnTheWay);
            lab.Incoming[Goods] = 20;
            Assert.IsEmpty(CrewJobBoard.OpenNeeds(new[] { goods, lab }, Cfg), "fully covered");
        }

        [Test]
        public void OnlyAvailableCrewResearchWithUnmetDeliveries_Counts()
        {
            var made = new List<Object>();
            try
            {
                var item = Fake<ItemSO>(made); item.id = "hematite"; item.itemId = Goods; item.displayName = "Hematite";
                var other = Fake<ItemSO>(made); other.id = "chalcopyrite"; other.itemId = Goods + 1; other.displayName = "Chalcopyrite";
                var first = Crew(made, "a", null, (item, 10));
                var second = Crew(made, "b", first, (other, 10));
                var done = Crew(made, "c", null, (item, 5));
                var plain = Crew(made, "d", null);                       // crew research with no goods
                var physics = Crew(made, "p", null, (item, 5)); physics.world = WorldGate.Physics;
                var save = new SaveData();
                ResearchDeliveries.Complete(save, done);
                var all = new[] { first, second, done, plain, physics };
                Func<string, bool> none = _ => false;

                CollectionAssert.AreEqual(new[] { first }, CrewLab.Wanted(all, save, none, none), "only the one whose prerequisites are met");
                var wants = CrewLab.Wants(CrewLab.Wanted(all, save, none, none), save, r => 777);
                Assert.AreEqual(1, wants.Count);
                Assert.AreEqual(Goods, wants[0].Item);
                Assert.AreEqual(10, wants[0].Remaining);
                Assert.AreEqual(777, wants[0].MoneyCost);

                Assert.IsEmpty(CrewLab.Wanted(all, save, id => id == "a", none).Where(r => r == first), "owned: no longer wanted");
                CollectionAssert.AreEqual(new[] { second }, CrewLab.Wanted(all, save, id => id == "a", none), "its prerequisite owned: the next is available");
                Assert.IsFalse(CrewLab.Wanted(all, save, none, id => id == "a").Contains(first), "in a lab: not wanted");

                ResearchDeliveries.Credit(save, all, none, WorldGate.Engineering, Goods, 4);
                Assert.AreEqual(6, CrewLab.Wants(CrewLab.Wanted(all, save, none, none), save, null)[0].Remaining, "progress lowers what is left");
            }
            finally { foreach (var o in made) Object.DestroyImmediate(o); ResearchDeliveries.PendingAnnouncements.Clear(); }
        }

        [Test]
        public void Hold_PostsNone_Now_AlwaysPosts()
        {
            var goods = Src(2, 0, 1, Goods, 100);
            var hold = Lab(4, 6, 0, CrewLabMode.Hold, 1e9, 100000, 8);
            Assert.IsEmpty(CrewJobBoard.Plan(new[] { goods, hold }, new[] { W(1) }, Cfg), "Hold posts none, however rich");
            Assert.IsEmpty(CrewJobBoard.OpenNeeds(new[] { goods, hold }, Cfg));
            var now = Lab(4, 6, 0, CrewLabMode.Now, 0d, 100000, 8, payroll: 5000d);
            Assert.AreEqual(1, CrewJobBoard.Plan(new[] { goods, now }, new[] { W(1) }, Cfg).Count, "Now posts with no money at all");
        }

        [Test]
        public void Auto_PostsOnlyAtTheCashThreshold_AndAtIt()
        {
            var goods = Src(2, 0, 1, Goods, 100);
            // threshold = 0.2 x 100,000 + 2 x 300 = 20,600
            double threshold = (double)Cfg.GoodsStartAt * 100000 + CrewLab.ReservePaydays * 300d;
            Assert.AreEqual(20600d, threshold, 0.01);
            var below = Lab(4, 6, 0, CrewLabMode.Auto, threshold - 1d, 100000, 8, payroll: 300d);
            Assert.IsEmpty(CrewJobBoard.Plan(new[] { goods, below }, new[] { W(1) }, Cfg), "just under: nothing");
            var at = Lab(4, 6, 0, CrewLabMode.Auto, threshold, 100000, 8, payroll: 300d);
            Assert.AreEqual(1, CrewJobBoard.Plan(new[] { goods, at }, new[] { W(1) }, Cfg).Count, "at it: posts");
            Assert.IsTrue(CrewLab.Allows(CrewLabMode.Auto, threshold, 100000, 300d, Cfg.GoodsStartAt));
            Assert.IsFalse(CrewLab.Allows(CrewLabMode.Auto, threshold - 0.01, 100000, 300d, Cfg.GoodsStartAt));
            Assert.AreEqual(CrewLabMode.Auto, CrewLab.ModeFrom(0));
            Assert.AreEqual(CrewLabMode.Auto, CrewLab.ModeFrom(99), "an unknown number reads as Auto");
        }

        [Test]
        public void SphereHolds_DoNotBlockResearchGoods()
        {
            var goods = Src(2, 0, 1, Goods, 100);
            var lab = Lab(4, 6, 0, CrewLabMode.Now, 0d, 100000, 8);
            var plans = CrewJobBoard.Plan(new[] { goods, lab }, new[] { W(1) }, Cfg, null, item => item == Goods ? 50 : 0);
            Assert.AreEqual(1, plans.Count, "a held item is still hauled to the lab");
            Assert.AreEqual(4, plans[0].Dest);
        }

        [Test]
        public void TheLab_IsNeverASurplusOrigin_AndIsAlwaysNormal()
        {
            var lab = Lab(4, 6, 0, CrewLabMode.Hold, 0d, 100000, 8);
            lab.Out[Oxide] = 20;                                   // even a full output is not hauled away
            lab.Priority = CrewPriority.Off;
            Assert.AreEqual(CrewPriority.Normal, lab.EffectivePriority);
            var pile = new CrewBoardBuilding { Key = 5, SpotX = 3, SpotY = 0, IsPile = true, PileCapacity = 100 };
            Assert.IsEmpty(CrewJobBoard.Plan(new[] { lab, pile }, new[] { W(1) }, Cfg));
        }

        [Test]
        public void TheJobsView_MarksLabNeedsWithALabBadge()
        {
            var goods = Src(2, 0, 1, Goods, 100);
            var lab = Lab(4, 6, 0, CrewLabMode.Now, 0d, 100000, 8);
            var m = CrewJobView.Build(new[] { goods, lab }, Cfg, new CrewViewWorker[0], k => k == 4 ? "Research Lab" : "x", k => "Hematite");
            Assert.AreEqual(1, m.Waiting.Count);
            Assert.IsTrue(m.Waiting[0].IsLab);
            Assert.IsFalse(m.Waiting[0].IsOrder);
            Assert.AreEqual("Lab", m.Waiting[0].LabBadge);
        }

        // ── The lab drop ─────────────────────────────────────────────────────

        static T Fake<T>(List<Object> made) where T : ScriptableObject
        {
            var o = ScriptableObject.CreateInstance<T>(); made.Add(o);
            return o;
        }

        static ResearchSO Crew(List<Object> made, string id, ResearchSO prerequisite, params (ItemSO item, int qty)[] goods)
        {
            var r = Fake<ResearchSO>(made);
            r.id = id; r.displayName = id; r.world = WorldGate.Engineering;
            r.prerequisites = prerequisite != null ? new[] { prerequisite } : new ResearchSO[0];
            r.deliveries = goods.Select(g => new RecipeIngredient { item = g.item, quantity = g.qty }).ToArray();
            return r;
        }

        [Test]
        public void ADrop_AddsToTheDeliveryProgress_AndTheGateTurnsTrueAtTheQuantity()
        {
            var made = new List<Object>();
            try
            {
                var item = Fake<ItemSO>(made); item.id = "hematite"; item.itemId = Goods; item.displayName = "Hematite";
                var r = Crew(made, "base_metals", null, (item, 168));
                var save = new SaveData();
                Func<string, bool> none = _ => false;
                ResearchDeliveries.PendingAnnouncements.Clear();

                Assert.AreEqual(40, CrewLab.Drop(save, new[] { r }, none, none, Goods, 40));
                Assert.AreEqual(40, ResearchDeliveries.Delivered(save, r, Goods));
                Assert.IsFalse(ResearchDeliveries.IsDone(save, r), "DeliveriesMet is still false");
                StringAssert.Contains("Hematite 40/168", ResearchDeliveries.LockText(save, r));

                Assert.AreEqual(128, CrewLab.Drop(save, new[] { r }, none, none, Goods, 128));
                Assert.IsTrue(ResearchDeliveries.IsDone(save, r), "DeliveriesMet turns true at the quantity");
                Assert.IsNull(ResearchDeliveries.LockText(save, r));
                CollectionAssert.AreEqual(new[] { r }, ResearchDeliveries.PendingAnnouncements);
            }
            finally { foreach (var o in made) Object.DestroyImmediate(o); ResearchDeliveries.PendingAnnouncements.Clear(); }
        }

        [Test]
        public void ExtraItems_BeyondTheNeed_AreNotKept_AsForPacks()
        {
            var made = new List<Object>();
            try
            {
                var item = Fake<ItemSO>(made); item.id = "hematite"; item.itemId = Goods; item.displayName = "Hematite";
                var r = Crew(made, "base_metals", null, (item, 10));
                var save = new SaveData();
                Func<string, bool> none = _ => false;
                Assert.AreEqual(10, CrewLab.Drop(save, new[] { r }, none, none, Goods, 25), "only the need counts");
                Assert.AreEqual(10, ResearchDeliveries.Delivered(save, r, Goods), "progress is capped at the quantity");
                Assert.AreEqual(0, CrewLab.Drop(save, new[] { r }, none, none, Goods, 5), "a finished set takes no more");
                Assert.AreEqual(10, ResearchDeliveries.Delivered(save, r, Goods));

                var later = Crew(made, "roasting", r, (item, 10));
                Assert.AreEqual(0, CrewLab.Drop(new SaveData(), new[] { later }, none, none, Goods, 5), "research whose prerequisite is open is not available");
            }
            finally { foreach (var o in made) Object.DestroyImmediate(o); ResearchDeliveries.PendingAnnouncements.Clear(); }
        }

        // The hauler end to end, in a small ECS world (as CrewTruckTests does for the dock).
        sealed class Rig : IDisposable
        {
            public World World = new World("CrewLabHaulTest");
            public EntityManager Em;
            public CrewFlowFieldCache Cache = new CrewFlowFieldCache(20, 20, 64);
            public CrewAgentSync Sync;
            public CrewHauler Hauler;
            public readonly List<CrewWorkerSaveData> Roster = new List<CrewWorkerSaveData>();
            public readonly List<CrewBuildingInfo> Infos = new List<CrewBuildingInfo>();
            public readonly List<(Entity e, int key, bool lab)> Defs = new List<(Entity, int, bool)>();
            public int Hematite;

            public Rig()
            {
                Em = World.EntityManager;
                Sync = new CrewAgentSync(Em);
                Hauler = new CrewHauler(Em, Sync);
                Hematite = Resources.Load<ItemSO>("Items/hematite").itemId;
            }

            public Entity Add(int x, int y, bool lab = false, int stockOut = 0)
            {
                var e = Em.CreateEntity();
                Em.AddComponentData(e, new BuildingInventoryConfig { OutputCapacity = 20, InputCapacity = 20 });
                Em.AddBuffer<BuildingInputSlot>(e);
                var outs = Em.AddBuffer<BuildingOutputSlot>(e);
                if (stockOut > 0) outs.Add(new BuildingOutputSlot { ItemID = Hematite, Quantity = stockOut });
                Cache.SetBlocked(x, y, true);
                var info = new CrewBuildingInfo { PosKey = CrewRules.PosKey(x, y), Box = new CrewBox(x, y, 1, 1) };
                Infos.Add(info);
                Defs.Add((e, info.PosKey, lab));
                return e;
            }

            public List<CrewHaulBuilding> Snapshot(int wanted = 0)
            {
                var list = new List<CrewHaulBuilding>();
                foreach (var d in Defs)
                {
                    var hb = CrewHaulBuilding.Read(Em, d.e, d.key, false);
                    int spot = Sync.SpotCell(d.key);
                    hb.Board.HasSpot = spot >= 0;
                    if (spot >= 0) { hb.Board.SpotX = spot % Cache.Width; hb.Board.SpotY = spot / Cache.Width; }
                    hb.Board.IsLab = d.lab;
                    if (d.lab && wanted > 0)
                    {
                        hb.Board.LabMode = CrewLabMode.Now;
                        hb.Board.LabWants.Add(new CrewLabWant { Item = Hematite, Remaining = wanted, MoneyCost = 1000 });
                    }
                    list.Add(hb);
                }
                return list;
            }

            public void Arrive(int id)
            {
                Assert.IsTrue(Sync.TryGetAgent(id, out var e));
                var a = Em.GetComponentData<CrewAgent>(e);
                int cell = Cache.DestCells[a.Target];
                a.Position = new float2(cell % Cache.Width + 0.5f, cell / Cache.Width + 0.5f);
                a.State = CrewAgentState.Arrived;
                Em.SetComponentData(e, a);
            }

            public void Dispose() { World.Dispose(); Cache.Dispose(); }
        }

        [Test]
        public void ATransportersDropAtTheLab_CreditsTheResearch_ThroughTheSameCodeAsAPack()
        {
            var made = new List<Object>();
            try
            {
                using var rig = new Rig();
                var item = Resources.Load<ItemSO>("Items/hematite");
                var r = Crew(made, "base_metals", null, (item, 12));
                var save = new SaveData();
                Func<string, bool> none = _ => false;
                var credited = new List<(int item, int qty)>();
                rig.Hauler.LabDrop = (i, q) =>
                {
                    credited.Add((i, q));
                    return CrewLab.Drop(save, new[] { r }, none, none, i, q);
                };

                rig.Add(4, 10, stockOut: 20);
                var lab = rig.Add(14, 10, lab: true);
                rig.Roster.Add(new CrewWorkerSaveData { id = 1, role = CrewRules.Transporter, level = 1, postPosKey = CrewRules.NoPost });
                rig.Sync.Sync(rig.Roster, rig.Infos, new Vector2Int(10, 3), true, Cfg, rig.Cache, true);

                Assert.AreEqual(1, rig.Hauler.Tick(rig.Roster, Cfg, rig.Cache, rig.Snapshot(wanted: 12)), "the lab's need is hauled");
                rig.Arrive(1); rig.Hauler.Tick(rig.Roster, Cfg, rig.Cache, rig.Snapshot(12));   // pickup: 8 (a level-1 cart)
                rig.Arrive(1); rig.Hauler.Tick(rig.Roster, Cfg, rig.Cache, rig.Snapshot(12));   // drop
                Assert.AreEqual(1, credited.Count);
                Assert.AreEqual(8, credited[0].qty);
                Assert.AreEqual(8, ResearchDeliveries.Delivered(save, r, rig.Hematite), "added to the delivery progress");
                Assert.AreEqual(0, SlotBufferUtils.CountInInputBuffer(rig.Em.GetBuffer<BuildingInputSlot>(lab), rig.Hematite), "the lab keeps nothing itself");
                Assert.IsFalse(ResearchDeliveries.IsDone(save, r));
            }
            finally { foreach (var o in made) Object.DestroyImmediate(o); ResearchDeliveries.PendingAnnouncements.Clear(); }
        }

        // ── Prestige ─────────────────────────────────────────────────────────

        [Test]
        public void CrewDeliveryProgress_ResetsOnPrestige_ButPhysicsPacksDoNot()
        {
            var made = new List<Object>();
            try
            {
                var item = Fake<ItemSO>(made); item.id = "hematite"; item.itemId = Goods; item.displayName = "Hematite";
                var li = Fake<ItemSO>(made); li.id = "lithium"; li.itemId = Goods + 7; li.displayName = "Lithium";
                var crew = Crew(made, "base_metals", null, (item, 168));
                var physics = Crew(made, "fusion_ii", null, (li, 20)); physics.world = WorldGate.Physics;
                ResearchDeliveries.All = new[] { crew, physics };

                var save = new SaveData();
                ResearchDeliveries.Credit(save, new[] { crew }, _ => false, WorldGate.Engineering, Goods, 40);
                ResearchDeliveries.Credit(save, new[] { physics }, _ => false, WorldGate.Physics, Goods + 7, 20);
                Assert.AreEqual(40, ResearchDeliveries.Delivered(save, crew, Goods));
                Assert.AreEqual(20, ResearchDeliveries.Delivered(save, physics, Goods + 7));

                PrestigeRunReset.ResetRun(save, 250);

                Assert.AreEqual(0, ResearchDeliveries.Delivered(save, crew, Goods), "the crew research's goods start over");
                Assert.AreEqual(20, ResearchDeliveries.Delivered(save, physics, Goods + 7), "a Physics pack keeps its progress");
                Assert.AreEqual(save.researchDeliveryKeys.Count, save.researchDeliveryValues.Count, "the lists stay parallel");
                Assert.AreEqual(1, save.researchDeliveryKeys.Count);
                Assert.AreEqual(CrewLabMode.Auto, CrewLab.ModeFrom(save.currentRun.crewLabMode), "the lab mode is run-scoped: Auto again");
            }
            finally
            {
                foreach (var o in made) Object.DestroyImmediate(o);
                ResearchDeliveries.All = null;
                ResearchDeliveries.PendingAnnouncements.Clear();
            }
        }

        // ── Text ─────────────────────────────────────────────────────────────

        [Test]
        public void TheLockText_SaysLabInTheCrewWorld_AndDemonElsewhere()
        {
            var made = new List<Object>();
            try
            {
                var item = Fake<ItemSO>(made); item.id = "hematite"; item.itemId = Goods; item.displayName = "Hematite";
                var crew = Crew(made, "base_metals", null, (item, 168));
                var physics = Crew(made, "fusion_ii", null, (item, 20)); physics.world = WorldGate.Physics;
                var save = new SaveData();
                ResearchDeliveries.Credit(save, new[] { crew }, _ => false, WorldGate.Engineering, Goods, 40);
                Assert.AreEqual("Deliver to the lab: Hematite 40/168", ResearchDeliveries.LockText(save, crew));
                Assert.AreEqual("Deliver to the Demon: Hematite 0/20", ResearchDeliveries.LockText(save, physics));
                Assert.AreEqual("Hematite 40/168", CrewLab.ProgressText("Hematite", 40, 168));
                StringAssert.Contains("20%", CrewLab.ModeNote(CrewLabMode.Auto, 0.2f));
                Assert.AreNotEqual(CrewLab.ModeNote(CrewLabMode.Now, 0.2f), CrewLab.ModeNote(CrewLabMode.Hold, 0.2f));
            }
            finally { foreach (var o in made) Object.DestroyImmediate(o); ResearchDeliveries.PendingAnnouncements.Clear(); }
        }

        // ── Saves ────────────────────────────────────────────────────────────

        [Test]
        public void TheLabMode_RoundTrips_AndAnOldSaveLoadsOnAuto()
        {
            var run = new CurrentRunData();
            Assert.AreEqual(CrewLabMode.Auto, CrewLab.ModeFrom(run.crewLabMode), "a new or old run is on Auto");
            run.crewLabMode = (int)CrewLabMode.Hold;
            var back = JsonUtility.FromJson<CurrentRunData>(JsonUtility.ToJson(run));
            Assert.AreEqual(CrewLabMode.Hold, CrewLab.ModeFrom(back.crewLabMode));
            run.crewLabMode = (int)CrewLabMode.Now;
            Assert.AreEqual(CrewLabMode.Now, CrewLab.ModeFrom(JsonUtility.FromJson<CurrentRunData>(JsonUtility.ToJson(run)).crewLabMode));

            var old = JsonUtility.FromJson<CurrentRunData>("{\"baseCurrency\":5}");   // a save from before the lab
            Assert.AreEqual(CrewLabMode.Auto, CrewLab.ModeFrom(old.crewLabMode));
        }

        [Test]
        public void AnOldSave_GainsTheLab_ThroughTheBaseBuildingPath()
        {
            var wanted = Foundry().baseBuildings;
            Assert.IsTrue(wanted.Any(b => b.buildingId == "truck_dock"));
            var missing = BaseBuildingRules.Missing(wanted, id => id == "truck_dock", bb => true);
            Assert.AreEqual(2, missing.Count, "the dock stands, the lab and (C6a) the power plant are missing");
            var lab = missing.Single(m => m.BuildingId == "crew_lab");
            Assert.AreEqual(new Vector2Int(14, 6), lab.Cell);
            Assert.IsEmpty(BaseBuildingRules.Missing(wanted, id => true, bb => true), "a second load adds nothing");
        }
    }
}
