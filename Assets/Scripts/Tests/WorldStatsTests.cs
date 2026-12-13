using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>Statistics panel world tabs (#782): per-world rates from the live tracker and the site snapshots.</summary>
    [TestFixture]
    public class WorldStatsTests
    {
        readonly List<Object> _made = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _made) if (o != null) Object.DestroyImmediate(o);
            _made.Clear();
        }

        static IdleCollectionSnapshot Snap(params (float perSecond, float value, bool sink)[] chains)
        {
            var s = new IdleCollectionSnapshot();
            foreach (var c in chains)
                s.chains.Add(new IdleChainEntry { itemId = 1, itemsPerSecond = c.perSecond, baseSellValue = c.value, endsAtEntropySink = c.sink });
            return s;
        }

        // Physics owns sites 0 and 1, Chemistry site 2.
        (WorldDatabaseSO, SiteDatabaseSO) Databases()
        {
            T Make<T>() where T : ScriptableObject { var o = ScriptableObject.CreateInstance<T>(); _made.Add(o); return o; }
            var sites = Make<SiteDatabaseSO>();
            sites.allSites = new SiteSO[3];
            for (int i = 0; i < 3; i++) { sites.allSites[i] = Make<SiteSO>(); sites.allSites[i].id = "site_" + i; }
            var physics   = Make<WorldSO>(); physics.id   = WorldGate.Physics;   physics.siteIds   = new List<string> { "site_0", "site_1" };
            var chemistry = Make<WorldSO>(); chemistry.id = WorldGate.Chemistry; chemistry.siteIds = new List<string> { "site_2" };
            var worlds = Make<WorldDatabaseSO>();
            worlds.allWorlds = new[] { physics, chemistry };
            return (worlds, sites);
        }

        [Test]
        public void LayoutRate_CountsOnlyChainsThatEndAtASink()
        {
            var snap = Snap((2f, 10f, true), (1f, 50f, false), (0.5f, 4f, true));
            Assert.AreEqual(22.0, WorldStats.LayoutRate(snap), 1e-6, "2 x 10 + 0.5 x 4; the item chain pays no entropy");
            Assert.AreEqual(0.0, WorldStats.LayoutRate((IdleCollectionSnapshot)null));
        }

        [Test]
        public void LayoutRate_ForAWorld_SumsItsSitesOnly()
        {
            var (worlds, sites) = Databases();
            var save = new SaveData();
            save.siteSnapshots = new List<IdleCollectionSnapshot> { Snap((1f, 10f, true)), Snap((1f, 5f, true)), Snap((2f, 100f, true)) };

            Assert.AreEqual(15.0,  WorldStats.LayoutRate(save, worlds, sites, 0), 1e-6, "Physics: sites 0 and 1");
            Assert.AreEqual(200.0, WorldStats.LayoutRate(save, worlds, sites, 1), 1e-6, "Chemistry: site 2");
        }

        [Test]
        public void LayoutRate_OldSaveWithOneSnapshot_BelongsToTheActiveWorld()
        {
            var (worlds, sites) = Databases();
            var save = new SaveData { idleSnapshot = Snap((1f, 7f, true)) };
            save.siteSnapshots = new List<IdleCollectionSnapshot>();
            save.currentRun.activeWorldIndex = 1;

            Assert.AreEqual(7.0, WorldStats.LayoutRate(save, worlds, sites, 1), 1e-6);
            Assert.AreEqual(0.0, WorldStats.LayoutRate(save, worlds, sites, 0), 1e-6);
        }

        [Test]
        public void Income_LiveForTheWorldYouAreIn_LayoutForTheOthers()
        {
            Assert.AreEqual(40.0, WorldStats.Income(true, 40.0, 25.0));
            Assert.AreEqual(25.0, WorldStats.Income(false, 40.0, 25.0));
        }

        [Test]
        public void AllWorldsIncome_AddsTheOtherWorldsLayouts_BecauseTimeAwayPaysThemAll()
        {
            Assert.AreEqual(70.0, WorldStats.AllWorldsIncome(40.0, new[] { 10.0, 20.0 }), 1e-6);
            Assert.AreEqual(40.0, WorldStats.AllWorldsIncome(40.0, null), 1e-6);
        }

        [Test]
        public void Tabs_ShowOnlyWithTwoOrMoreWorlds()
        {
            Assert.IsFalse(WorldStats.ShowTabs(1));
            Assert.IsTrue(WorldStats.ShowTabs(2));
        }
    }
}
