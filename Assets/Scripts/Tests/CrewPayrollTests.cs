using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Unity.Core;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// C2c: workers, payroll and strikes in the crew world. The rules (<see cref="CrewRules"/>) are plain functions, so
    /// they are tested without Unity; the data, the save and the two ECS hooks (ProductionSystem, CollectorSystem) after.
    /// Data tests need Import Game Data to have run.
    /// </summary>
    [TestFixture]
    public class CrewRulesTests
    {
        static readonly CrewConfig C = CrewConfig.Default;

        static CrewWorkerSaveData W(int id, string role, int level = 1, int post = -1, bool striking = false) =>
            new CrewWorkerSaveData { id = id, role = role, level = level, postPosKey = post, striking = striking };

        static List<CrewWorkerSaveData> Roster(params CrewWorkerSaveData[] w) => w.ToList();

        // ── Salary, payroll, beds ────────────────────────────────────────────

        [Test]
        public void Salary_GrowsByTheFactorEachLevel()
        {
            Assert.AreEqual(15d, CrewRules.Salary(C, "miner", 1), 1e-9);
            Assert.AreEqual(18.75d, CrewRules.Salary(C, "miner", 2), 1e-9);
            Assert.AreEqual(15d * System.Math.Pow(1.25, 4), CrewRules.Salary(C, "miner", 5), 1e-9);
            Assert.AreEqual(25d, CrewRules.Salary(C, "smelter", 1), 1e-9);
            Assert.AreEqual(30d, CrewRules.Salary(C, "forger", 1), 1e-9);
            Assert.AreEqual(0d, CrewRules.Salary(C, "wizard", 1), "an unknown role has no salary");
        }

        [Test]
        public void SalaryTable_MatchesTheBrief()
        {
            var expected = new Dictionary<string, double>
            { {"miner",15},{"smelter",25},{"forger",30},{"operator",15},{"transporter",10},{"loader",10},{"builder",12} };
            foreach (var kv in expected) Assert.AreEqual(kv.Value, CrewRules.Salary(C, kv.Key, 1), kv.Key);
        }

        [Test]
        public void Payroll_IsTheSumOfEverySalary_StrikersIncluded()
        {
            var r = Roster(W(1, "miner"), W(2, "miner", 2), W(3, "smelter", striking: true));
            Assert.AreEqual(15d + 18.75d + 25d, CrewRules.Payroll(C, r), 1e-9);
            Assert.AreEqual(0d, CrewRules.Payroll(C, Roster()));
        }

        [Test]
        public void Beds_TenFree_TwentyPerQuarters_CappedAtAHundred()
        {
            Assert.AreEqual(10, CrewRules.Beds(C, 0));
            Assert.AreEqual(30, CrewRules.Beds(C, 1));
            Assert.AreEqual(90, CrewRules.Beds(C, 4));
            Assert.AreEqual(100, CrewRules.Beds(C, 5), "10 + 100 is over the cap");
            Assert.AreEqual(100, CrewRules.Beds(C, 50));
        }

        [Test]
        public void CanRemoveQuarters_OnlyWhileTheBedsStillCoverTheCrew()
        {
            Assert.IsTrue(CrewRules.CanRemoveQuarters(C, 2, 30), "2 quarters = 50 beds, 1 left = 30");
            Assert.IsFalse(CrewRules.CanRemoveQuarters(C, 2, 31));
            Assert.IsTrue(CrewRules.CanRemoveQuarters(C, 1, 10), "the 10 free beds stay");
            Assert.IsFalse(CrewRules.CanRemoveQuarters(C, 1, 11));
        }

        // ── Hiring ───────────────────────────────────────────────────────────

        [Test]
        public void CanHire_EveryRole_TheBuilderToo_FromC6b()
        {
            foreach (var role in new[] { "miner", "smelter", "forger", "operator", "transporter", "loader", "builder" })
                Assert.AreEqual(CrewResult.Ok, CrewRules.CanHire(C, Roster(), 0, 2000, role), role);
            Assert.AreEqual(CrewResult.UnknownRole, CrewRules.CanHire(C, Roster(), 0, 2000, "wizard"));
        }

        [Test]
        public void CanHire_NeedsAFreeBed()
        {
            var full = Enumerable.Range(1, 10).Select(i => W(i, "miner")).ToList();
            Assert.AreEqual(CrewResult.NoBed, CrewRules.CanHire(C, full, 0, 1_000_000, "miner"));
            Assert.AreEqual(CrewResult.Ok, CrewRules.CanHire(C, full, 1, 1_000_000, "miner"), "quarters add 20 beds");
        }

        [Test]
        public void CanHire_NeedsMoneyForPayrollPlusTheNewSalary()
        {
            var r = Roster(W(1, "miner"), W(2, "smelter"));          // payroll 40
            Assert.AreEqual(CrewResult.CantCoverPayday, CrewRules.CanHire(C, r, 0, 54.99, "miner"));   // 40 + 15
            Assert.AreEqual(CrewResult.Ok, CrewRules.CanHire(C, r, 0, 55, "miner"));
            Assert.AreEqual(CrewResult.CantCoverPayday, CrewRules.CanHire(C, Roster(), 0, 29.9, "forger"));
        }

        [Test]
        public void Hire_AddsAWorkerWithNoPost_AndIdsGrow()
        {
            var run = new CurrentRunData();
            Assert.AreEqual(CrewResult.Ok, CrewRules.Hire(C, run, 0, 2000, "miner", out var a));
            Assert.AreEqual(CrewResult.Ok, CrewRules.Hire(C, run, 0, 2000, "smelter", out var b));
            Assert.AreEqual(1, a.id);
            Assert.AreEqual(2, b.id);
            Assert.AreEqual(-1, a.postPosKey);
            Assert.AreEqual(1, a.level);
            Assert.AreEqual(2, run.crew.Count);
            Assert.AreEqual(CrewResult.Ok, CrewRules.Hire(C, run, 0, 2000, "builder", out var bld), "C6b: builders are hireable");
            Assert.AreEqual(3, bld.id);
            CrewRules.Fire(run, 3);
            CrewRules.Fire(run, 1);
            CrewRules.Hire(C, run, 0, 2000, "miner", out var c);
            Assert.AreEqual(4, c.id, "ids are never reused, so newest = highest");
        }

        // ── Promotion ────────────────────────────────────────────────────────

        [Test]
        public void PromotionFee_IsTenPaydaysOfTheNewSalary()
        {
            Assert.AreEqual(187.5d, CrewRules.PromotionFee(C, "miner", 1), 1e-9);   // 10 x 18.75
            Assert.AreEqual(10d * 25d * 1.25 * 1.25, CrewRules.PromotionFee(C, "smelter", 2), 1e-9);
        }

        [Test]
        public void CanPromote_NeedsTheFee_AndALeftoverThatCoversTheRaisedPayroll()
        {
            var r = Roster(W(1, "miner"));                                // payroll 15; fee 187.5; raise 3.75
            Assert.AreEqual(CrewResult.NotEnoughMoney, CrewRules.CanPromote(C, r, 1, 187.4));
            Assert.AreEqual(CrewResult.CantCoverPayday, CrewRules.CanPromote(C, r, 1, 187.5), "nothing left for payday");
            Assert.AreEqual(CrewResult.CantCoverPayday, CrewRules.CanPromote(C, r, 1, 187.5 + 18.74));
            Assert.AreEqual(CrewResult.Ok, CrewRules.CanPromote(C, r, 1, 187.5 + 18.75));
            Assert.AreEqual(CrewResult.NotFound, CrewRules.CanPromote(C, r, 9, 1_000_000));
        }

        [Test]
        public void CanPromote_StopsAtMaxLevel()
        {
            var r = Roster(W(1, "forger", 5));
            Assert.AreEqual(CrewResult.MaxLevel, CrewRules.CanPromote(C, r, 1, 1_000_000));
        }

        // ── Payday ───────────────────────────────────────────────────────────

        [Test]
        public void Payday_PaidInFull_WhenMoneyCoversIt()
        {
            var r = Roster(W(1, "miner"), W(2, "miner"), W(3, "smelter"));
            var p = CrewRules.Payday(C, r, 100);
            Assert.AreEqual(55d, p.Paid, 1e-9);
            Assert.AreEqual(45d, p.MoneyAfter, 1e-9);
            Assert.AreEqual(0, p.Strikers.Count);
        }

        [Test]
        public void Payday_ExactMoney_PaysEveryone()
        {
            var r = Roster(W(1, "miner"), W(2, "smelter"));
            var p = CrewRules.Payday(C, r, 40);
            Assert.AreEqual(0, p.Strikers.Count);
            Assert.AreEqual(0d, p.MoneyAfter, 1e-9);
        }

        [Test]
        public void Payday_Short_TheNewestStrike_AndTheRestArePaidExactly()
        {
            var r = Roster(W(1, "miner"), W(2, "miner"), W(3, "smelter"));    // 15 + 15 + 25
            var p = CrewRules.Payday(C, r, 40);
            CollectionAssert.AreEqual(new[] { 3 }, p.Strikers, "the smelter is newest: it strikes, 30 covers the miners");
            Assert.AreEqual(30d, p.Paid, 1e-9);
            Assert.AreEqual(10d, p.MoneyAfter, 1e-9);

            p = CrewRules.Payday(C, r, 20);
            CollectionAssert.AreEqual(new[] { 3, 2 }, p.Strikers, "newest first, until the rest can be paid");
            Assert.AreEqual(15d, p.Paid, 1e-9);
            Assert.AreEqual(5d, p.MoneyAfter, 1e-9);

            p = CrewRules.Payday(C, r, 10);
            CollectionAssert.AreEqual(new[] { 3, 2, 1 }, p.Strikers);
            Assert.AreEqual(0d, p.Paid);
            Assert.AreEqual(10d, p.MoneyAfter, 1e-9, "nobody paid: the money is kept");
        }

        [Test]
        public void Payday_StrikerOrderFollowsIds_NotTheListOrder()
        {
            var r = Roster(W(7, "miner"), W(2, "miner"), W(9, "miner"));
            var p = CrewRules.Payday(C, r, 30);          // payroll 45: the id-9 miner strikes, 30 covers ids 2 and 7
            CollectionAssert.AreEqual(new[] { 9 }, p.Strikers);
            p = CrewRules.Payday(C, r, 20);              // then id 7
            CollectionAssert.AreEqual(new[] { 9, 7 }, p.Strikers);
        }

        [Test]
        public void ApplyPayday_SetsFlags_AndStrikersReturnWhenTheMoneyCoversThem()
        {
            var r = Roster(W(1, "miner"), W(2, "miner"), W(3, "smelter"));
            double money = 40;
            CrewRules.ApplyPayday(C, r, ref money);
            Assert.AreEqual(10d, money, 1e-9);
            CollectionAssert.AreEqual(new[] { false, false, true }, r.Select(w => w.striking).ToArray());

            money = 100;                                                     // earned enough: the next payday covers all
            var p = CrewRules.ApplyPayday(C, r, ref money);
            Assert.AreEqual(0, p.Strikers.Count);
            Assert.AreEqual(45d, money, 1e-9, "the returned striker is paid too");
            Assert.IsTrue(r.All(w => !w.striking));

            money = 20;                                                      // partial recovery: oldest return first
            CrewRules.ApplyPayday(C, r, ref money);
            CollectionAssert.AreEqual(new[] { false, true, true }, r.Select(w => w.striking).ToArray());
        }

        [Test]
        public void Tick_PaysEverySixtySeconds_AndNotAtAll_WithoutACrew()
        {
            var run = new CurrentRunData();
            double money = 500;
            Assert.AreEqual(0, CrewRules.Tick(C, run, 120f, ref money, out _), "an empty crew costs nothing");
            Assert.AreEqual(500d, money);
            CrewRules.Hire(C, run, 0, money, "miner", out _);
            Assert.AreEqual(0, CrewRules.Tick(C, run, 59f, ref money, out _));
            Assert.AreEqual(1, CrewRules.Tick(C, run, 1.5f, ref money, out var last));
            Assert.AreEqual(485d, money, 1e-9);
            Assert.AreEqual(15d, last.Paid, 1e-9);
            Assert.AreEqual(0.5f, run.paydayTimer, 1e-4f, "the remainder carries");
            Assert.AreEqual(2, CrewRules.Tick(C, run, 120f, ref money, out _), "a long frame settles each payday");
        }

        // ── Work units ───────────────────────────────────────────────────────

        [Test]
        public void WorkUnits_TwoLevelOneWorkers_RunAtDouble()
        {
            Assert.AreEqual(2f, CrewRules.WorkUnits(C, new[] { W(1, "miner"), W(2, "miner") }, "miner"), 1e-6f);
            Assert.AreEqual(1f, CrewRules.WorkUnits(C, new[] { W(1, "miner") }, "miner"), 1e-6f, "one L1 worker = today's speed");
        }

        [Test]
        public void WorkUnits_LevelThreePlusLevelOne_IsFour()
        {
            Assert.AreEqual(4f, CrewRules.WorkUnits(C, new[] { W(1, "forger", 3), W(2, "forger", 1) }, "forger"), 1e-6f);
            Assert.AreEqual(5f, CrewRules.Units(C, 5), 1e-6f);
        }

        [Test]
        public void WorkUnits_WrongRole_Strikers_AndNoRole_GiveNothing()
        {
            Assert.AreEqual(0f, CrewRules.WorkUnits(C, new[] { W(1, "smelter", 4) }, "forger"), "the recipe changed: counts 0");
            Assert.AreEqual(0f, CrewRules.WorkUnits(C, new[] { W(1, "miner", 3, striking: true) }, "miner"));
            Assert.AreEqual(1f, CrewRules.WorkUnits(C, new[] { W(1, "miner", striking: true), W(2, "miner") }, "miner"));
            Assert.AreEqual(0f, CrewRules.WorkUnits(C, new[] { W(1, "miner") }, null));
            Assert.AreEqual(0f, CrewRules.WorkUnits(C, new CrewWorkerSaveData[0], "miner"));
        }

        // ── Posts ────────────────────────────────────────────────────────────

        [Test]
        public void Assign_NeedsTheRight_Role_AndASlot()
        {
            var run = new CurrentRunData();
            for (int i = 0; i < 4; i++) CrewRules.Hire(C, run, 1, 1000, "miner", out _);
            CrewRules.Hire(C, run, 1, 1000, "smelter", out var smelter);
            int post = CrewRules.PosKey(3, 4);
            Assert.AreEqual(30004, post);
            Assert.AreEqual(CrewResult.Ok, CrewRules.Assign(C, run, 1, post, "miner"));
            Assert.AreEqual(CrewResult.Ok, CrewRules.Assign(C, run, 1, post, "miner"), "already there is fine");
            Assert.AreEqual(CrewResult.Ok, CrewRules.Assign(C, run, 2, post, "miner"));
            Assert.AreEqual(CrewResult.SlotsFull, CrewRules.Assign(C, run, 3, post, "miner"), "2 slots a building");
            Assert.AreEqual(CrewResult.WrongRole, CrewRules.Assign(C, run, smelter.id, post, "miner"));
            Assert.AreEqual(CrewResult.WrongRole, CrewRules.Assign(C, run, 3, post, null), "a building with no jobs");
            Assert.AreEqual(CrewResult.NotFound, CrewRules.Assign(C, run, 99, post, "miner"));
        }

        [Test]
        public void Retrain_KeepsTheLevel_DropsThePost_AndRefusesRolesWithNoPost()
        {
            var run = new CurrentRunData();
            CrewRules.Hire(C, run, 0, 1000, "miner", out var w);
            w.level = 3; w.postPosKey = 10005;
            Assert.AreEqual(CrewResult.Ok, CrewRules.Retrain(C, run, w.id, "forger"));
            Assert.AreEqual("forger", w.role);
            Assert.AreEqual(3, w.level);
            Assert.AreEqual(-1, w.postPosKey);
            Assert.AreEqual(CrewResult.Ok, CrewRules.Retrain(C, run, w.id, "builder"), "C6b: a builder is a role like any other");
            Assert.AreEqual(-1, w.postPosKey);
            Assert.AreEqual(CrewResult.Ok, CrewRules.Retrain(C, run, w.id, "forger"));
            Assert.AreEqual(CrewResult.UnknownRole, CrewRules.Retrain(C, run, w.id, "wizard"));
        }

        [Test]
        public void Retrain_AtTheCap_NeedsNoBedAndNoMoney()
        {
            var run = new CurrentRunData();
            for (int i = 0; i < 10; i++) CrewRules.Hire(C, run, 0, 10_000, "miner", out _);
            Assert.AreEqual(CrewResult.NoBed, CrewRules.CanHire(C, run.crew, 0, 10_000, "forger"));
            Assert.AreEqual(CrewResult.Ok, CrewRules.Retrain(C, run, 1, "forger"));
        }

        [Test]
        public void Fire_FreesTheBed_AndDropPosts_ClearsADemolishedBuildingsWorkers()
        {
            var run = new CurrentRunData();
            CrewRules.Hire(C, run, 0, 1000, "miner", out var a);
            CrewRules.Hire(C, run, 0, 1000, "miner", out var b);
            a.postPosKey = b.postPosKey = 20001;
            Assert.AreEqual(2, CrewRules.DropPosts(run, 20001));
            Assert.AreEqual(-1, a.postPosKey);
            Assert.AreEqual(CrewResult.Ok, CrewRules.Fire(run, a.id));
            Assert.AreEqual(1, run.crew.Count);
            Assert.AreEqual(CrewResult.NotFound, CrewRules.Fire(run, a.id));
        }

        [Test]
        public void WorkedExample_TwoMinersAndASmelterFromTheSeed()
        {
            var run = new CurrentRunData();
            double money = 2000;                                       // the seed grant
            CrewRules.Hire(C, run, 0, money, "miner", out _);
            CrewRules.Hire(C, run, 0, money, "miner", out _);
            CrewRules.Hire(C, run, 0, money, "smelter", out _);
            Assert.AreEqual(55d, CrewRules.Payroll(C, run.crew), 1e-9, "payday costs 55");
            var p = CrewRules.ApplyPayday(C, run.crew, ref money);
            Assert.AreEqual(1945d, money, 1e-9);
            Assert.AreEqual(0, p.Strikers.Count);
            money = 40;                                                // short: the smelter strikes, the miners are paid 30
            p = CrewRules.ApplyPayday(C, run.crew, ref money);
            CollectionAssert.AreEqual(new[] { 3 }, p.Strikers);
            Assert.AreEqual(10d, money, 1e-9);
            Assert.IsTrue(run.crew[2].striking);
        }

        // ── Save ─────────────────────────────────────────────────────────────

        [Test]
        public void Save_RoundTripsTheCrew_ThroughJson()
        {
            var run = new CurrentRunData { crewNextId = 4, paydayTimer = 12.5f };
            run.crew.Add(W(1, "miner", 2, 30004));
            run.crew.Add(W(3, "smelter", 1, -1, striking: true));
            var back = JsonUtility.FromJson<CurrentRunData>(JsonUtility.ToJson(run));
            Assert.AreEqual(4, back.crewNextId);
            Assert.AreEqual(12.5f, back.paydayTimer, 1e-5f);
            Assert.AreEqual(2, back.crew.Count);
            Assert.AreEqual("miner", back.crew[0].role);
            Assert.AreEqual(2, back.crew[0].level);
            Assert.AreEqual(30004, back.crew[0].postPosKey);
            Assert.IsTrue(back.crew[1].striking);
            Assert.AreEqual(-1, back.crew[1].postPosKey);
        }

        [Test]
        public void Save_OldSaveWithoutTheCrew_LoadsEmpty()
        {
            var old = JsonUtility.FromJson<CurrentRunData>("{\"baseCurrency\":5}");
            Assert.IsNotNull(old.crew);
            Assert.AreEqual(0, old.crew.Count);
            Assert.AreEqual(0f, old.paydayTimer);
            // and a hire on such a save still gets id 1
            Assert.AreEqual(CrewResult.Ok, CrewRules.Hire(C, old, 0, 100, "miner", out var w));
            Assert.AreEqual(1, w.id);
        }

        [Test]
        public void Prestige_EmptiesTheCrew()
        {
            var save = new SaveData();
            CrewRules.Hire(C, save.currentRun, 0, 1000, "miner", out _);
            save.currentRun.paydayTimer = 30f;
            PrestigeRunReset.ResetRun(save, 250);
            Assert.AreEqual(0, save.currentRun.crew.Count);
            Assert.AreEqual(0, save.currentRun.crewNextId);
            Assert.AreEqual(0f, save.currentRun.paydayTimer);
        }
    }

    /// <summary>The crew data: roles, config, the crew recipes' roles and the quarters building (Import Game Data).</summary>
    [TestFixture]
    public class CrewPayrollDataTests
    {
        RecipeSO[]   _recipes;
        BuildingSO[] _buildings;

        [OneTimeSetUp]
        public void Load()
        {
            _recipes   = Resources.Load<RecipeDatabaseSO>("RecipeDatabase").allRecipes.Where(r => r != null).ToArray();
            _buildings = Resources.Load<BuildingDatabaseSO>("BuildingDatabase").allBuildings.Where(b => b != null).ToArray();
        }

        static readonly string[] CrewBuildings = { "metal_harvester", "roaster", "blast_furnace", "rolling_mill", "electrolysis_cell", "alloy_forge", "fab", "assembly_line", "clean_room", "antimatter_lab" };

        IEnumerable<RecipeSO> CrewRecipes() =>
            _recipes.Where(r => r.validBuildings != null && r.validBuildings.Any(b => b != null && CrewBuildings.Contains(b.id)));

        RecipeSO Recipe(string id) => _recipes.Single(r => r.id == id);

        [Test]
        public void EveryCrewRecipe_HasACrewRole_ThatIsAHireableRole()
        {
            var cfg = CrewConfig.From(FindConfig());
            Assert.Greater(CrewRecipes().Count(), 15);
            foreach (var r in CrewRecipes())
            {
                Assert.IsFalse(string.IsNullOrEmpty(r.crewRole), $"{r.id} has no crew_role");
                Assert.IsTrue(cfg.TryRole(r.crewRole, out var def) && def.hireable, $"{r.id}: {r.crewRole} is not a hireable role");
            }
        }

        [Test]
        public void BuildingRole_HarvesterMines_RoasterFurnaceAndCellSmelt_MillForgeFabAndTheAssemblyBuildingsForge()
        {
            foreach (var r in CrewRecipes().Where(r => r.validBuildings.Any(b => b.id == "metal_harvester")))
                Assert.AreEqual("miner", r.crewRole, r.id);
            Assert.AreEqual("smelter", Recipe("iron_oxide").crewRole);
            Assert.AreEqual("smelter", Recipe("aluminium_ingot").crewRole);
            Assert.AreEqual("forger", Recipe("steel").crewRole);
            foreach (var b in new[] { "roaster", "blast_furnace", "electrolysis_cell" })
                foreach (var r in CrewRecipes().Where(r => r.validBuildings.Any(v => v.id == b)))
                    Assert.AreEqual("smelter", r.crewRole, $"{b}: {r.id}");
            foreach (var b in new[] { "rolling_mill", "alloy_forge", "fab", "assembly_line", "clean_room", "antimatter_lab" })
                foreach (var r in CrewRecipes().Where(r => r.validBuildings.Any(v => v.id == b)))
                    Assert.AreEqual("forger", r.crewRole, $"{b}: {r.id}");
        }

        [Test]
        public void OtherWorldsRecipes_HaveNoCrewRole()
        {
            Assert.IsTrue(string.IsNullOrEmpty(Recipe("collect_up_quark").crewRole));
        }

        [Test]
        public void CrewQuarters_Exists_TwoByTwo_1500Dollars_NoRecipeNoPower_InEngineering()
        {
            var q = _buildings.Single(b => b.id == CrewService.QuartersId);
            Assert.AreEqual(1500, q.moneyCost);
            Assert.AreEqual(2, q.footprint.x);
            Assert.AreEqual(2, q.footprint.y);
            Assert.AreEqual(WorldGate.Engineering, q.world);
            Assert.IsFalse(q.requiresPower);
            Assert.AreEqual(0, q.supportedRecipes?.Length ?? 0);
            Assert.AreEqual(1500L, MoneyWallet.PlacementMoney(q));
            Assert.IsTrue(q.availableFromStart);
            Assert.AreEqual(1, _buildings.Count(b => b.buildingId == q.buildingId), "its building id is unique");
        }

        [Test]
        public void Config_SevenHireableRoles_AndTheBriefsNumbers()
        {
            var so = FindConfig();
            var cfg = CrewConfig.From(so);
            Assert.AreEqual(7, cfg.Roles.Length);
            CollectionAssert.AreEquivalent(new[] { "miner", "smelter", "forger", "operator", "transporter", "loader", "builder" }, cfg.Roles.Where(r => r.hireable).Select(r => r.id).ToArray());
            var d = CrewConfig.Default;
            Assert.AreEqual(d.PaydaySeconds, cfg.PaydaySeconds);
            Assert.AreEqual(d.SalaryGrowth, cfg.SalaryGrowth);
            Assert.AreEqual(d.PromoPaydays, cfg.PromoPaydays);
            Assert.AreEqual(d.PromoEffect, cfg.PromoEffect);
            Assert.AreEqual(d.MaxLevel, cfg.MaxLevel);
            Assert.AreEqual(d.SlotsPerBuilding, cfg.SlotsPerBuilding);
            Assert.AreEqual(d.BaseBeds, cfg.BaseBeds);
            Assert.AreEqual(d.BedsPerQuarters, cfg.BedsPerQuarters);
            Assert.AreEqual(d.Cap, cfg.Cap);
            foreach (var r in d.Roles)
            {
                Assert.IsTrue(cfg.TryRole(r.id, out var got), r.id);
                Assert.AreEqual(r.salary, got.salary, r.id);
                Assert.AreEqual(r.hireable, got.hireable, r.id);
            }
        }

        static GameConfigSO FindConfig()
        {
            var so = UnityEditor.AssetDatabase.LoadAssetAtPath<GameConfigSO>("Assets/Data/settings/game_config.asset");
            Assert.IsNotNull(so, "game config asset");
            return so;
        }
    }

    /// <summary>ProductionSystem and CollectorSystem read CrewStaff: 0 = does not run, 2 = double speed, absent = as before.</summary>
    [TestFixture]
    public class CrewStaffSystemTests
    {
        World _world; EntityManager _em;

        [SetUp] public void SetUp() { _world = new World("CrewStaffTest"); _em = _world.EntityManager; }
        [TearDown] public void TearDown() { if (_world.IsCreated) _world.Dispose(); }

        void Tick<T>(float dt) where T : unmanaged, ISystem
        {
            if (_world.GetExistingSystem<T>() == SystemHandle.Null)
            {
                var sim = _world.CreateSystemManaged<SimulationSystemGroup>();
                sim.AddSystemToUpdateList(_world.CreateSystem<T>());
                sim.SortSystems();
            }
            _world.SetTime(new TimeData(0, dt));
            _world.Update();
        }

        Entity Crafter(float? workMult)
        {
            var player = _em.CreateEntity();
            _em.AddComponent<PlayerInventoryTag>(player);
            var inv = _em.AddBuffer<InventorySlot>(player);
            SlotBufferUtils.AddToInventory(ref inv, 1, 50);
            var e = _em.CreateEntity();
            _em.AddComponentData(e, new BuildingData { IsActive = true, ProductionSpeed = 1f });
            _em.AddComponentData(e, new RecipeProcessData { RecipeID = 1, CraftTime = 10f });
            _em.AddBuffer<RecipeInputSlot>(e).Add(new RecipeInputSlot { ItemID = 1, Quantity = 2 });
            _em.AddBuffer<RecipeOutputSlot>(e).Add(new RecipeOutputSlot { ItemID = 4, Quantity = 1 });
            _em.AddBuffer<BuildingInputSlot>(e);
            _em.AddBuffer<BuildingOutputSlot>(e);
            _em.AddComponentData(e, new BuildingInventoryConfig { OutputCapacity = 20, InputCapacity = 20 });
            if (workMult.HasValue) _em.AddComponentData(e, new CrewStaff { WorkMult = workMult.Value });
            return e;
        }

        Entity Harvester(float? workMult)
        {
            var e = _em.CreateEntity();
            _em.AddComponentData(e, new CollectorData { OutputRate = 1f, Timer = 0f });
            _em.AddComponentData(e, new BuildingData { IsActive = true });
            _em.AddBuffer<RecipeOutputSlot>(e).Add(new RecipeOutputSlot { ItemID = 3, Quantity = 1 });
            _em.AddBuffer<BuildingOutputSlot>(e);
            _em.AddComponentData(e, new BuildingInventoryConfig { OutputCapacity = 20 });
            if (workMult.HasValue) _em.AddComponentData(e, new CrewStaff { WorkMult = workMult.Value });
            return e;
        }

        float Progress(Entity e) => _em.GetComponentData<RecipeProcessData>(e).Progress;
        int Harvested(Entity e) => SlotBufferUtils.CountInOutputBuffer(_em.GetBuffer<BuildingOutputSlot>(e), 3);

        [Test]
        public void Production_WorkMultZero_MakesNoProgress()
        {
            var e = Crafter(0f);
            Tick<ProductionSystem>(1f);
            Assert.AreEqual(0f, Progress(e), "an unstaffed building does not run");
        }

        [Test]
        public void Production_WorkMultTwo_MakesDoubleTheProgress_OfNoComponent()
        {
            var plain = Crafter(null);
            Tick<ProductionSystem>(1f);
            float one = Progress(plain);
            Assert.AreEqual(1f, one, 1e-4f, "no CrewStaff = today's speed");

            _world.Dispose(); SetUp();
            var staffed = Crafter(2f);
            Tick<ProductionSystem>(1f);
            Assert.AreEqual(2f * one, Progress(staffed), 1e-4f);
        }

        [Test]
        public void Production_WorkMultOne_RunsAtTodaysSpeed()
        {
            var e = Crafter(1f);
            Tick<ProductionSystem>(1f);
            Assert.AreEqual(1f, Progress(e), 1e-4f);
        }

        [Test]
        public void Collector_WorkMultZero_HarvestsNothing_AndItsTimerHolds()
        {
            var e = Harvester(0f);
            Tick<CollectorSystem>(5f);
            Assert.AreEqual(0, Harvested(e));
            Assert.AreEqual(0f, _em.GetComponentData<CollectorData>(e).Timer, 1e-5f);
        }

        [Test]
        public void Collector_WorkMultTwo_HarvestsOnAHalfSecondInterval()
        {
            var plain = Harvester(null);
            Tick<CollectorSystem>(0.5f);
            Assert.AreEqual(0, Harvested(plain), "0.5 s of a 1 s interval");

            _world.Dispose(); SetUp();
            var staffed = Harvester(2f);
            Tick<CollectorSystem>(0.5f);
            Assert.AreEqual(1, Harvested(staffed), "two units of work halve the interval");
        }
    }
}
