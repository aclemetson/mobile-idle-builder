using System.Linq;
using MobileIdleBuilder.Engineering;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>The Engineering sandbox's crew economy (<see cref="EngSim"/>), run headless.</summary>
    public class EngSimTests
    {
        static EngSim NewSim() => new EngSim(EngData.Load());

        static EngBuilding Harvester(EngSim s, string ore)
        {
            for (int y = 1; y < s.H; y++)
            for (int x = 0; x < s.W; x++)
                if (s.VeinOre[s.Idx(x, y)] == ore && s.CanPlace("harvester", x, y) == null) return s.Build("harvester", x, y);
            return null;
        }

        static EngBuilding Anywhere(EngSim s, string kind)
        {
            for (int y = 2; y < s.H - 2; y++)
            for (int x = 2; x < s.W - 4; x++)
                if (s.CanPlace(kind, x, y) == null) return s.Build(kind, x, y);
            return null;
        }

        [Test]
        public void Data_LoadsAndIsConsistent()
        {
            var d = EngData.Load();
            Assert.That(d.items.Length, Is.GreaterThan(10));
            foreach (var r in d.recipes)
            {
                Assert.NotNull(d.Item(r.output), r.id);
                Assert.NotNull(d.Building(r.building), r.id);
                foreach (var q in r.inputs) Assert.NotNull(d.Item(q.item), r.id + " " + q.item);
                Assert.That(d.RoleIndex(r.role), Is.GreaterThanOrEqualTo(0), r.id);
            }
            foreach (var r in d.research)
                if (r.goodsQty > 0) Assert.NotNull(d.Item(r.goods), r.id);
            Assert.That(d.roles.Select(r => r.id), Is.EqualTo(new[] { "miner", "smelter", "forger", "operator", "transporter", "loader", "builder" }));
        }

        [Test]
        public void StartingBuildings_AreReachableFromQuarters()
        {
            var s = NewSim();
            var home = s.Buildings.First(b => b.Kind == "quarters").Entrance;
            foreach (var b in s.Buildings)
                Assert.That(s.Field(b.Entrance)[home], Is.LessThan(EngSim.Unreachable), b.Kind);
        }

        [Test]
        public void FirstMinutes_BuildMineHaulAndSell()
        {
            var s = NewSim();
            var h1 = Harvester(s, "hematite");
            var h2 = Harvester(s, "coal");
            Assert.NotNull(h1); Assert.NotNull(h2);
            Assert.NotNull(s.Hire(EngRole.Builder));
            for (int i = 0; i < 4; i++) Assert.NotNull(s.Hire(EngRole.Miner));
            for (int i = 0; i < 3; i++) Assert.NotNull(s.Hire(EngRole.Transporter));
            Assert.NotNull(s.Hire(EngRole.Loader));

            s.Advance(30 * 60f);

            Assert.True(h1.Built && h2.Built, "harvesters built");
            Assert.That(h1.Staff.Count + h2.Staff.Count, Is.EqualTo(4), "miners took the harvester jobs");
            Assert.False(s.Strike);
            Assert.That(s.Log.Any(l => l.Contains("Truck paid")), "a truck order was filled:\n" + string.Join("\n", s.Log));
            Assert.That(s.Lifetime, Is.GreaterThan(0));
            Assert.That(s.Workers.Count(w => w.State == EngWorkerState.Confused), Is.EqualTo(0));
            Debug.Log($"[EngSim] 30 min: money {s.Money:0}, earned {s.Lifetime:0}, payroll {s.Payroll:0}\n" + string.Join("\n", s.Log));
        }

        [Test]
        public void Research_NeedsMoneyAndDeliveredGoods()
        {
            var s = NewSim();
            var r = s.NextResearch;
            Assert.That(r.goodsQty, Is.GreaterThan(0));
            s.Money = r.cost * 2;
            Assert.That(s.CanStartResearch(), Does.Contain("more"));
            Assert.False(s.StartResearch());
            s.Lab.In[r.goods] = r.goodsQty;
            Assert.True(s.StartResearch());
            Assert.That(s.Money, Is.EqualTo(r.cost).Within(0.01));
            Assert.That(EngSim.Get(s.Lab.In, r.goods), Is.EqualTo(0));
            s.Advance(r.timer + 1f);
            Assert.True(s.Researched.Contains(r.id));
            Assert.AreNotSame(r, s.NextResearch);
        }

        [Test]
        public void Haulers_DeliverResearchGoodsToTheLab()
        {
            var s = NewSim();
            var r = s.NextResearch;                      // Base Metal Ores wants hematite
            s.LabMode = EngLabMode.Now;
            var h = Harvester(s, r.goods);
            h.BuildLeft = 0f;
            s.Money = 1e6;
            s.AddWorker(h); s.AddWorker(h);
            for (int i = 0; i < 3; i++) s.Hire(EngRole.Transporter);
            s.Advance(20 * 60f);
            Assert.That(s.GoodsAtLab(r), Is.GreaterThan(0), "goods reached the lab");
        }

        [Test]
        public void MissedPayday_Strikes_UntilPaid()
        {
            var s = NewSim();
            for (int i = 0; i < 5; i++) s.Hire(EngRole.Miner);
            s.Money = 0;
            s.Advance(s.PaydayIn + 0.5f);
            Assert.True(s.Strike);
            Assert.That(s.Owed, Is.GreaterThan(0));
            var x = s.Workers[0].X;
            s.Advance(5f);
            Assert.AreEqual(x, s.Workers[0].X, "nobody moves on strike");
            s.Money = s.Owed + 1;
            s.Advance(0.2f);
            Assert.False(s.Strike);
            Assert.AreEqual(5, s.Workers.Count, "nobody quits");
        }

        [Test]
        public void Hiring_StopsAtTheBeds_AndQuartersAddBeds()
        {
            var s = NewSim();
            s.Money = 1e7;
            while (s.Hire(EngRole.Transporter) != null) { }
            Assert.AreEqual(s.T.bedsPerQuarters, s.Workers.Count);
            Assert.That(s.CanHire(EngRole.Miner), Does.Contain("bed"));
            var q = Anywhere(s, "quarters");
            q.BuildLeft = 0f;
            Assert.NotNull(s.Hire(EngRole.Miner));
        }

        [Test]
        public void WalledOffPost_ShowsConfusedWorker()
        {
            var s = NewSim();
            s.Money = 1e6;
            var h = Harvester(s, "coal");
            h.BuildLeft = 0f;
            // wall in the harvester's entrance with rocks
            int ex = h.Entrance % s.W, ey = h.Entrance / s.W;
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            {
                int x = ex + dx, y = ey + dy;
                if ((dx != 0 || dy != 0) && s.InBounds(x, y) && s.Tiles[s.Idx(x, y)] != EngTile.Building) s.Tiles[s.Idx(x, y)] = EngTile.Rock;
            }
            s.Hire(EngRole.Miner, h);
            s.Advance(2f);
            Assert.AreEqual(EngWorkerState.Confused, s.Workers[0].State);
        }

        [Test]
        public void Promotion_CostsFeeAndRaisesWorkAndSalary()
        {
            var s = NewSim();
            s.Money = 1e6;
            var w = s.Hire(EngRole.Smelter);
            double sal = s.Payroll, money = s.Money;
            Assert.True(s.Promote(w));
            Assert.AreEqual(2, w.Level);
            Assert.That(money - s.Money, Is.EqualTo(s.T.promoCost * s.Salary(EngRole.Smelter, 2)).Within(0.01));
            Assert.That(s.Payroll, Is.GreaterThan(sal));
            Assert.That(s.WorkMult(w), Is.EqualTo(1f + s.T.promoEffect).Within(1e-4));
        }

        // ── Engineering chain, supply truck and megastructure (C11b) ────────────────────────────────────────────
        static readonly string[] EngRecipes =
            { "circuit_board", "plasma_containment_ring", "orbital_frame", "quantum_processor", "antimatter_cell", "graviton_lens", "dyson_node" };

        static EngSim EngineeringSim()
        {
            var s = NewSim();
            foreach (var r in s.Data.research) s.Researched.Add(r.id);
            s.Money = 1e9;
            s.PaydayIn = 1e9f;                           // no payday in the way unless a test asks for one
            return s;
        }

        static EngBuilding BuildNow(EngSim s, string kind)
        {
            var b = Anywhere(s, kind);
            Assert.NotNull(b, kind);
            b.BuildLeft = 0f;
            return b;
        }

        /// <summary>An assembly line making <paramref name="item"/>, staffed by a forger, powered by a staffed generator, with inputs.</summary>
        static EngBuilding PoweredLine(EngSim s, string item)
        {
            var gen = BuildNow(s, "generator");
            gen.In["coal"] = 10;
            Assert.NotNull(s.Hire(EngRole.Operator, gen));
            var line = BuildNow(s, "assembly_line");
            line.Recipe = s.Data.recipes.First(r => r.id == item);
            foreach (var q in line.Recipe.inputs) line.In[q.item] = 40;
            Assert.NotNull(s.Hire(EngRole.Forger, line));
            return line;
        }

        [Test]
        public void Data_HasTheEngineeringChainAndTheSphere()
        {
            var d = EngData.Load();
            foreach (var id in EngRecipes)
            {
                var r = d.recipes.FirstOrDefault(x => x.id == id);
                Assert.NotNull(r, id);
                var b = d.Building(r.building);
                Assert.NotNull(b, id + " building");
                Assert.AreEqual("forger", r.role, id);
            }
            Assert.AreEqual(3, d.buildings.Count(b => b.id == "assembly_line" || b.id == "clean_room" || b.id == "antimatter_lab"));
            Assert.AreEqual(3, d.Building("assembly_line").w); Assert.AreEqual(2, d.Building("assembly_line").h);
            Assert.AreEqual(3, d.recipes.Select(r => r.power).Max(), "antimatter lab draw class");
            var ids = d.research.Select(r => r.id).ToList();
            Assert.That(ids.IndexOf("dyson_engineering"), Is.GreaterThan(ids.IndexOf("superconductors")));
            Assert.AreEqual("dyson_engineering", ids.Last());
            Assert.AreEqual(5, d.megastructure.stages.Length);
            Assert.That(d.megastructure.stages.All(st => st.costs.Length > 0 && d.Item(st.costs[0].item) != null));
            Assert.That(d.Price("ecosystem"), Is.GreaterThan(0f));
            var site = d.Building("megasite");
            Assert.AreEqual(4, site.w); Assert.AreEqual(4, site.h); Assert.AreEqual("dyson_engineering", site.unlock);
            Assert.AreEqual("ecosystem", d.supply.item);
            Assert.That(d.supply.supplyBatch, Is.GreaterThan(0f));
            Assert.That(d.supply.supplyTrip, Is.GreaterThan(0f));
            Assert.That(d.tune.drawEVAntimatter, Is.GreaterThan(0f));
            Assert.That(d.tune.stageBuildWork, Is.GreaterThan(0f));
            Assert.That(d.tune.outCap, Is.GreaterThan(0f));
        }

        [Test]
        public void AssemblyLine_MakesCircuitBoard()
        {
            var s = EngineeringSim();
            var line = PoweredLine(s, "circuit_board");
            s.Advance(1200f);
            Assert.That(EngSim.Get(line.Out, "circuit_board"), Is.GreaterThanOrEqualTo(1), line.Status);
        }

        [Test]
        public void AntimatterLab_DrawsItsOwnPower()
        {
            var s = EngineeringSim();
            var gen = BuildNow(s, "generator");
            gen.In["coal"] = 10;
            s.Hire(EngRole.Operator, gen);
            var lab = BuildNow(s, "antimatter_lab");
            foreach (var q in lab.Recipe.inputs) lab.In[q.item] = 5;
            s.Hire(EngRole.Forger, lab);
            s.Advance(120f);
            Assert.That(s.PowerDemand, Is.EqualTo(s.T.drawEVAntimatter).Within(0.01f));
        }

        [Test]
        public void SupplyTruck_ChargesOnArrivalAndLoadersUnloadIt()
        {
            var s = EngineeringSim();
            s.Hire(EngRole.Loader);
            double start = s.Money;
            s.Advance(1f);
            Assert.True(s.SupplyActive, "starts once dyson_node is unlocked");
            Assert.AreEqual(start, s.Money, "nothing is charged on the road");
            s.Advance(s.Data.supply.supplyTrip + 120f);
            Assert.AreEqual(1, s.SupplyTrips);
            Assert.That(start - s.Money, Is.GreaterThanOrEqualTo(s.SupplyCost - 0.01));
            Assert.That(EngSim.Get(s.Dock.Out, "ecosystem"), Is.GreaterThanOrEqualTo((int)s.Data.supply.supplyBatch));
        }

        [Test]
        public void SupplyTruck_WaitsWhenCashIsShort()
        {
            var s = EngineeringSim();
            s.Hire(EngRole.Loader);
            s.Money = 0;
            s.Advance(s.Data.supply.supplyTrip + 30f);
            Assert.AreEqual(0, s.SupplyTrips);
            Assert.True(s.SupplyActive);
            Assert.AreEqual(0, EngSim.Get(s.Dock.Out, "ecosystem"));
            double payroll = s.Payroll;
            s.Money = s.SupplyCost + payroll + 1;
            s.Advance(1f);
            Assert.AreEqual(1, s.SupplyTrips);
            Assert.That(s.Money, Is.EqualTo(payroll + 1).Within(0.01), "charged the cost on arrival");
        }

        [Test]
        public void Site_PartsHauledAndBuilt_CompleteStage1_AndRaiseOutput()
        {
            var s = EngineeringSim();
            Assert.AreEqual(1f, s.SphereMult);
            var site = BuildNow(s, "megasite");
            Assert.AreSame(site, s.Site);
            Assert.AreEqual("only one", s.CanPlace("megasite", 2, 2));
            var line = BuildNow(s, "assembly_line");
            int parts = s.CurrentStage.costs[0].qty;
            line.Out[s.CurrentStage.costs[0].item] = parts;
            s.Hire(EngRole.Transporter);
            s.Hire(EngRole.Builder);
            s.Advance(s.T.stageBuildWork * 0.5f);
            Assert.AreEqual(0, s.Stage, "needs the full build work");
            s.Advance(s.T.stageBuildWork * 0.5f + 900f);
            Assert.AreEqual(1, s.Stage, string.Join("\n", s.Log));
            Assert.AreEqual(0.1f, s.OutBonus, 1e-4f);
            Assert.AreEqual(1.1f, s.SphereMult, 1e-4f);
            Assert.AreEqual(0, EngSim.Get(site.In, s.Data.megastructure.stages[0].costs[0].item), "the parts were spent");
        }

        [Test]
        public void Site_Stage5Completes_AndPrestigeIsOnlyStored()
        {
            var s = EngineeringSim();
            var site = BuildNow(s, "megasite");
            s.Stage = 4;
            s.StageWork = s.T.stageBuildWork;
            foreach (var q in s.CurrentStage.costs) site.In[q.item] = q.qty;
            for (int i = 0; i < 4; i++) s.Hire(EngRole.Builder);
            s.Advance(s.T.stageBuildWork / 4f + 300f);
            Assert.AreEqual(5, s.Stage, string.Join("\n", s.Log));
            Assert.False(s.SphereOn);
            Assert.AreEqual(1f, s.PrestigeBonus, 1e-4f);
            Assert.AreEqual(1f, s.SphereMult, 1e-4f, "stage 5 changes no crafting");
        }

        [Test]
        public void OutCap_StopsABuildingOnlyWhileTheSphereGoesUp()
        {
            // before the sphere: the plain output cap
            var s = EngineeringSim();
            var line = PoweredLine(s, "orbital_frame");
            Assert.AreEqual(EngSim.OutCap, s.OutLimit("orbital_frame"));
            line.Out["orbital_frame"] = EngSim.OutCap - 1;
            s.Advance(2400f);
            Assert.AreEqual(EngSim.OutCap, EngSim.Get(line.Out, "orbital_frame"), "made one more");
            s.Advance(2400f);
            Assert.AreEqual(EngSim.OutCap, EngSim.Get(line.Out, "orbital_frame"), "stopped at the cap");

            // the sphere is up: cap plus the parts still needed
            var s2 = EngineeringSim();
            BuildNow(s2, "megasite");
            var line2 = PoweredLine(s2, "orbital_frame");
            int limit = (int)s2.T.outCap + s2.SphereNeed("orbital_frame");
            Assert.That(s2.SphereNeed("orbital_frame"), Is.GreaterThan(0));
            Assert.AreEqual(limit, s2.OutLimit("orbital_frame"));
            line2.Out["orbital_frame"] = limit - 1;
            s2.Advance(2400f);
            Assert.AreEqual(limit, EngSim.Get(line2.Out, "orbital_frame"), "made one more");
            s2.Advance(2400f);
            Assert.AreEqual(limit, EngSim.Get(line2.Out, "orbital_frame"), "stopped at the limit");
        }

        [Test]
        public void SphereParts_AreNotSoldAtTheDock()
        {
            var s = EngineeringSim();
            s.Dock.In["orbital_frame"] = 5;
            s.PaydayIn = 0.05f;
            s.Advance(0.5f);
            Assert.AreEqual(0, EngSim.Get(s.Dock.In, "orbital_frame"), "sold before the sphere");

            var s2 = EngineeringSim();
            BuildNow(s2, "megasite");
            s2.Dock.In["orbital_frame"] = 5;
            s2.PaydayIn = 0.05f;
            s2.Advance(0.5f);
            Assert.AreEqual(5, EngSim.Get(s2.Dock.In, "orbital_frame"), "kept for the sphere");
        }

        [Test]
        public void SkipToEngineering_GrantsResearchCashAndDockStock()
        {
            var s = NewSim();
            double money = s.Money;
            s.SkipToEngineering();
            Assert.True(s.Researched.Contains("superconductors"));
            Assert.False(s.Researched.Contains("metamaterials"));
            Assert.That(s.Money, Is.GreaterThan(money + s.CostOf("assembly_line") + s.CostOf("clean_room") + s.CostOf("antimatter_lab") - 1));
            Assert.AreEqual(20, EngSim.Get(s.Dock.Out, "semiconductor_wafer"));
            Assert.AreEqual(20, EngSim.Get(s.Dock.Out, "steel"));
            Assert.AreEqual(0, EngSim.Get(s.Dock.Out, "circuit_board"), "only inputs made earlier");
            Assert.AreEqual(0, s.Workers.Count);
        }
    }
}
