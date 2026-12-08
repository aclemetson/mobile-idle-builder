using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>C1: managers retired; every ✦ spent on them comes back once, through prestigeCurrencySpent.</summary>
    [TestFixture]
    public class ManagerRetirementTests
    {
        static SaveData Save(long earned, long spent, params string[] hired)
        {
            var save = new SaveData { prestigeCurrency = earned, prestigeCurrencySpent = spent };
            save.hiredManagers = new List<string>(hired);
            return save;
        }

        static void Star(SaveData save, string id, int stars) =>
            save.managerStars.Add(new ManagerStarEntry { managerId = id, stars = stars });

        [Test]
        public void OneHire_AtOneStar_RefundsTheHire()
        {
            var save = Save(500, 300, "mgr_packrat");
            var r = ManagerRetirement.Migrate(save);
            Assert.AreEqual(25, r.Refunded);
            Assert.AreEqual(1, r.Hires);
            Assert.AreEqual(275, save.prestigeCurrencySpent);
            Assert.AreEqual(500, save.prestigeCurrency, "lifetime earned is untouched");
            Assert.AreEqual(25, save.managerRefundPending);
        }

        [TestCase(1, 0)]
        [TestCase(2, 120)]
        [TestCase(3, 300)]
        [TestCase(4, 540)]
        [TestCase(5, 840)]
        [TestCase(9, 840)]   // clamped to the table
        public void Stars_RefundWhatEachUpgradeCost(int stars, long starPart)
        {
            var save = Save(100_000, 50_000, "mgr_conductor");
            Star(save, "mgr_conductor", stars);
            Assert.AreEqual(60 + starPart, ManagerRetirement.Migrate(save).Refunded);
        }

        [Test]
        public void EveryManager_AtFiveStars_RefundsTheFullTable()
        {
            var all = new List<string>(ManagerRetirement.Costs.Keys);
            var save = Save(100_000, 50_000, all.ToArray());
            foreach (var id in all) Star(save, id, 5);
            var r = ManagerRetirement.Migrate(save);
            Assert.AreEqual(1_395 + 19_530, r.Refunded);
            Assert.AreEqual(8, r.Hires);
        }

        [Test]
        public void UnknownAndDuplicateIds_PayNothingExtra()
        {
            var save = Save(1000, 500, "mgr_tinker", "mgr_tinker", "mgr_gone", "", null);
            Assert.AreEqual(10, ManagerRetirement.Migrate(save).Refunded);
        }

        [Test]
        public void Refund_IsClampedAtZeroSpent()
        {
            var save = Save(1000, 5, "mgr_demiurge");
            var r = ManagerRetirement.Migrate(save);
            Assert.AreEqual(0, save.prestigeCurrencySpent);
            Assert.AreEqual(5, r.Refunded, "only what was recorded as spent comes back");
            Assert.AreEqual(5, save.managerRefundPending);
        }

        [Test]
        public void Migrate_ClearsTheLists_AndRunsOnce()
        {
            var save = Save(1000, 500, "mgr_stoker");
            Star(save, "mgr_stoker", 3);
            save.managerAssignments.Add(new ManagerAssignmentEntry { managerId = "mgr_stoker", siteIndex = 0, buildingPosKey = 10005 });

            Assert.AreEqual(60, ManagerRetirement.Migrate(save).Refunded);
            Assert.IsEmpty(save.hiredManagers);
            Assert.IsEmpty(save.managerStars);
            Assert.IsEmpty(save.managerAssignments);

            var again = ManagerRetirement.Migrate(save);
            Assert.AreEqual(0, again.Refunded, "refunded once");
            Assert.AreEqual(440, save.prestigeCurrencySpent);
            Assert.AreEqual(60, save.managerRefundPending);
        }

        [Test]
        public void SaveWithoutManagers_IsUntouched()
        {
            var save = Save(1000, 500);
            Assert.AreEqual(0, ManagerRetirement.Migrate(save).Refunded);
            Assert.AreEqual(500, save.prestigeCurrencySpent);
            Assert.AreEqual(0, save.managerRefundPending);
            Assert.AreEqual(0, ManagerRetirement.Migrate(null).Refunded);
        }

        [Test]
        public void LegacyJsonSave_RoundTripsAndMigrates()
        {
            const string json = "{\"prestigeCurrency\":9000,\"prestigeCurrencySpent\":4000," +
                                "\"hiredManagers\":[\"mgr_tinker\",\"mgr_chronomancer\"]," +
                                "\"managerStars\":[{\"managerId\":\"mgr_chronomancer\",\"stars\":2}]," +
                                "\"managerAssignments\":[{\"managerId\":\"mgr_tinker\",\"siteIndex\":0,\"buildingPosKey\":20003}]}";
            var save = JsonUtility.FromJson<SaveData>(json);
            Assert.AreEqual(2, save.hiredManagers.Count);

            var r = ManagerRetirement.Migrate(save);
            Assert.AreEqual(10 + 300 + 600, r.Refunded);

            var back = JsonUtility.FromJson<SaveData>(JsonUtility.ToJson(save));
            Assert.AreEqual(4000 - 910, back.prestigeCurrencySpent);
            Assert.AreEqual(910, back.managerRefundPending, "the pending notice survives a save");
            Assert.IsEmpty(back.hiredManagers);
        }

        [Test]
        public void HeldCurrency_RisesByExactlyTheRefund()
        {
            var save = Save(20_000, 12_000, "mgr_duplicator", "mgr_overclocker");
            Star(save, "mgr_duplicator", 4);
            long heldBefore = save.prestigeCurrency - save.prestigeCurrencySpent;
            long refund = ManagerRetirement.Migrate(save).Refunded;
            Assert.AreEqual(heldBefore + refund, save.prestigeCurrency - save.prestigeCurrencySpent);
        }

        /// <summary>
        /// The hard-coded table matches the manager data it replaces. Delete this test in C1b together with
        /// ManagerSO / ManagerDatabase (the table is then the only copy).
        /// </summary>
        [Test]
        public void CostTable_MatchesTheManagerData()
        {
            var db = Resources.Load<ManagerDatabaseSO>("ManagerDatabase");
            if (db == null || db.allManagers == null) Assert.Ignore("ManagerDatabase is gone (C1b): the table is the only copy.");
            Assert.AreEqual(db.allManagers.Length, ManagerRetirement.Costs.Count);
            foreach (var m in db.allManagers)
            {
                Assert.IsTrue(ManagerRetirement.Costs.TryGetValue(m.id, out var c), m.id);
                Assert.AreEqual(m.hireCostPrestige, c.hire, m.id);
                CollectionAssert.AreEqual(m.starCosts, c.starCosts, m.id);
            }
        }
    }
}
