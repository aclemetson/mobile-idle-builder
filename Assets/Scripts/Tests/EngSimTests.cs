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
    }
}
