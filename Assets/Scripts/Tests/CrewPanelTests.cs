using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Unity.Entities;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// C2d: the Crew panel, the inspector Crew section, the payday wheel, net income and the base ore veins. The rules
    /// are pure (<see cref="CrewLedger"/>, <see cref="CrewText"/>, <see cref="CrewRules.HireInto"/>,
    /// <see cref="BaseFieldRules"/>); the data tests need Import Game Data to have run.
    /// </summary>
    [TestFixture]
    public class CrewPanelTests
    {
        static readonly CrewConfig C = CrewConfig.Default;

        static CrewWorkerSaveData W(int id, string role, int level = 1, int post = -1, bool striking = false) =>
            new CrewWorkerSaveData { id = id, role = role, level = level, postPosKey = post, striking = striking };

        // ── Net income (pure averaging) ──────────────────────────────────────

        [Test]
        public void NetIncome_IsZero_BeforeTheFirstPayday()
        {
            var l = new CrewLedger();
            l.Observe(100);
            l.Observe(500);
            Assert.AreEqual(0, l.Paydays);
            Assert.AreEqual(0d, l.NetPerMinute(60f));
            Assert.AreEqual(400d, l.EarnedThisWindow, 1e-9, "earned so far this window");
        }

        [Test]
        public void NetIncome_IsEarnedMinusPayroll_PerMinute()
        {
            var l = new CrewLedger();
            l.Observe(0);
            l.Observe(300);          // $300 earned in the 60 s window
            l.ClosePayday(100);      // payroll $100
            Assert.AreEqual(1, l.Paydays);
            Assert.AreEqual(200d, l.NetPerMinute(60f), 1e-9, "(300 - 100) over one 60 s window = $200 a minute");
            Assert.AreEqual(0d, l.EarnedThisWindow, "the next window starts empty");
        }

        [Test]
        public void NetIncome_AveragesTheLastFivePaydays()
        {
            var l = new CrewLedger();
            double life = 0;
            l.Observe(life);
            // Seven paydays earning 100, 200 ... 700 and paying 50 each: only the last five count (300..700).
            for (int i = 1; i <= 7; i++)
            {
                life += i * 100; l.Observe(life);
                l.ClosePayday(50);
            }
            Assert.AreEqual(CrewLedger.Windows, l.Paydays);
            double expectedNet = (300 + 400 + 500 + 600 + 700) / 5.0 - 50;   // 450 per window
            Assert.AreEqual(expectedNet, l.NetPerMinute(60f), 1e-9);
            Assert.AreEqual(expectedNet / 2.0, l.NetPerMinute(120f), 1e-9, "a 120 s payday halves the per-minute figure");
        }

        [Test]
        public void NetIncome_GoesNegative_WhenPayrollOutrunsEarnings_AndIgnoresALifetimeDrop()
        {
            var l = new CrewLedger();
            l.Observe(1000);
            l.Observe(1010);
            l.ClosePayday(70);
            Assert.AreEqual(-60d, l.NetPerMinute(60f), 1e-9);
            l.Observe(0);    // a reload or prestige: no negative earnings
            l.Observe(25);
            Assert.AreEqual(25d, l.EarnedThisWindow, 1e-9);
            l.Reset();
            Assert.AreEqual(0, l.Paydays);
            Assert.AreEqual(0d, l.EarnedThisWindow);
        }

        // ── Panel visibility, words ──────────────────────────────────────────

        [Test]
        public void CrewTile_ShowsOnlyWhileTheCrewWorldIsLive()
        {
            Assert.IsTrue(CrewText.TileVisible(crewLive: true, ecsLoaded: true));
            Assert.IsFalse(CrewText.TileVisible(crewLive: false, ecsLoaded: true), "not in another world");
            Assert.IsFalse(CrewText.TileVisible(crewLive: true, ecsLoaded: false), "not before the save is in");
        }

        [Test]
        public void PaydayWheel_NeedsALiveCrewWorld_AndAPayroll()
        {
            Assert.IsTrue(CrewText.WheelVisible(true, 15d));
            Assert.IsFalse(CrewText.WheelVisible(true, 0d), "no salaries yet");
            Assert.IsFalse(CrewText.WheelVisible(false, 15d));
        }

        [Test]
        public void Reasons_AreWords_ForEveryRefusal()
        {
            foreach (CrewResult r in System.Enum.GetValues(typeof(CrewResult)))
            {
                if (r == CrewResult.Ok) { Assert.AreEqual("", CrewText.Reason(r)); continue; }
                Assert.IsNotEmpty(CrewText.Reason(r), r.ToString());
            }
            StringAssert.Contains("bed", CrewText.Reason(CrewResult.NoBed));
            StringAssert.Contains("payday", CrewText.Reason(CrewResult.CantCoverPayday));
        }

        [Test]
        public void StrikeBanner_NamesHowManyAreOut()
        {
            Assert.AreEqual("", CrewText.StrikeBanner(0));
            StringAssert.Contains("3 workers on strike", CrewText.StrikeBanner(3));
            StringAssert.Contains("1 worker on strike", CrewText.StrikeBanner(1));
        }

        [Test]
        public void NetText_ShowsASign_OrADashBeforeData()
        {
            Assert.AreEqual("-", CrewText.NetText(0, false));
            StringAssert.StartsWith("+$", CrewText.NetText(12.4, true));
            StringAssert.StartsWith("-$", CrewText.NetText(-8, true));
        }

        // ── Inspector: needed role and work text ─────────────────────────────

        [Test]
        public void Roaster_NeedsASmelterOnIronOxide_AndTheRollingMillAForgerOnSteel()
        {
            var all = Resources.Load<BuildingDatabaseSO>("BuildingDatabase").allBuildings;
            var roaster = all.Single(b => b != null && b.id == "roaster");
            var mill    = all.Single(b => b != null && b.id == "rolling_mill");
            var ironOxide = roaster.supportedRecipes.First(r => r.outputItem != null && r.outputItem.id == "iron_oxide");
            var steel     = mill.supportedRecipes.First(r => r.outputItem != null && r.outputItem.id == "steel");
            Assert.AreEqual("Needs: Smelter", CrewText.NeededRole(ironOxide.crewRole));
            Assert.AreEqual("Needs: Forger",  CrewText.NeededRole(steel.crewRole));
            StringAssert.Contains("set a recipe", CrewText.NeededRole(null));
        }

        [Test]
        public void WorkText_IsTheMultiplier_OrWhyItStopped()
        {
            Assert.AreEqual("x2.0", CrewText.WorkText(2f, "smelter", false));
            Assert.AreEqual("x1.0", CrewText.WorkText(1f, "forger", false));
            Assert.AreEqual("stopped: no smelter", CrewText.WorkText(0f, "smelter", false));
            Assert.AreEqual("stopped: on strike", CrewText.WorkText(0f, "smelter", true));
            Assert.AreEqual("stopped: no recipe", CrewText.WorkText(0f, null, false));
        }

        [Test]
        public void SlotText_ShowsTheWorkerAndLevel_OrEmpty()
        {
            Assert.AreEqual("empty", CrewText.SlotText(null));
            Assert.AreEqual("Miner L3", CrewText.SlotText(W(1, "miner", 3)));
            StringAssert.Contains("on strike", CrewText.SlotText(W(1, "miner", 1, striking: true)));
        }

        [Test]
        public void PostText_NamesTheBuildingAndCell_OrUnassigned()
        {
            Assert.AreEqual("unassigned", CrewText.PostText(null, -1));
            Assert.AreEqual("Metal Harvester (6, 8)", CrewText.PostText("Metal Harvester", CrewRules.PosKey(6, 8)));
        }

        // ── Hire into a slot = hire + assign ─────────────────────────────────

        [Test]
        public void HireInto_HiresAndPostsTheWorkerInOneStep()
        {
            var run = new CurrentRunData();
            int post = CrewRules.PosKey(6, 8);
            var r = CrewRules.HireInto(C, run, 0, 2000, "miner", post, "miner", out var w);
            Assert.AreEqual(CrewResult.Ok, r);
            Assert.AreEqual(1, run.crew.Count);
            Assert.AreEqual(post, w.postPosKey, "posted, not just hired");
            Assert.AreEqual(1, CrewRules.SlotsUsed(run.crew, post));
        }

        [Test]
        public void HireInto_IsRefused_WhenTheSlotsAreFull_AndNothingChanges()
        {
            var run = new CurrentRunData();
            int post = CrewRules.PosKey(6, 8);
            Assert.AreEqual(CrewResult.Ok, CrewRules.HireInto(C, run, 0, 2000, "miner", post, "miner", out _));
            Assert.AreEqual(CrewResult.Ok, CrewRules.HireInto(C, run, 0, 2000, "miner", post, "miner", out _));
            int nextId = run.crewNextId;
            var r = CrewRules.HireInto(C, run, 0, 2000, "miner", post, "miner", out var w);
            Assert.AreEqual(CrewResult.SlotsFull, r);
            Assert.IsNull(w);
            Assert.AreEqual(2, run.crew.Count, "no third worker");
            Assert.AreEqual(nextId, run.crewNextId, "no id was spent");
        }

        [Test]
        public void HireInto_IsRefused_ForTheWrongRole_NoJobs_NoBed_OrNoMoney()
        {
            var run = new CurrentRunData();
            int post = CrewRules.PosKey(9, 8);
            Assert.AreEqual(CrewResult.WrongRole, CrewRules.HireInto(C, run, 0, 2000, "smelter", post, "forger", out _));
            Assert.AreEqual(CrewResult.WrongRole, CrewRules.HireInto(C, run, 0, 2000, "miner", post, null, out _), "no recipe = no jobs");
            Assert.AreEqual(CrewResult.CantCoverPayday, CrewRules.HireInto(C, run, 0, 10, "miner", post, "miner", out _));
            for (int i = 0; i < 10; i++) run.crew.Add(W(100 + i, "forger"));   // every free bed taken
            Assert.AreEqual(CrewResult.NoBed, CrewRules.HireInto(C, run, 0, 99999, "miner", post, "miner", out _));
            Assert.AreEqual(10, run.crew.Count);
        }

        [Test]
        public void IdleOfRole_ListsTheUnassignedWorkersOfThatRole_OldestFirst()
        {
            var roster = new List<CrewWorkerSaveData> { W(5, "miner"), W(2, "miner", post: 60008), W(1, "smelter"), W(3, "miner") };
            CollectionAssert.AreEqual(new[] { 3, 5 }, CrewRules.IdleOfRole(roster, "miner").Select(w => w.id).ToArray());
        }

        // ── Base ore veins ───────────────────────────────────────────────────

        static SiteSO Foundry() => Resources.Load<SiteDatabaseSO>("SiteDatabase").allSites.Single(s => s != null && s.id == "site_foundry");

        [Test]
        public void FoundryData_ListsTheThreeBaseVeins_InsideTheStartArea()
        {
            var site = Foundry();
            CollectionAssert.AreEquivalent(new[] { "hematite_field", "coal_field", "quartz_sand_field" },
                                           site.baseFields.Select(b => b.field.id).ToArray());
            var area = BuildAreaRules.Area(0, 22, 22);
            foreach (var b in site.baseFields)
                Assert.IsTrue(area.Contains(new Vector2Int(b.x, b.y)), $"{b.field.id} at ({b.x},{b.y}) is outside the start area {area}");
            Assert.AreEqual(3, site.baseFields.Select(b => new Vector2Int(b.x, b.y)).Distinct().Count(), "three different cells");
            foreach (var other in Resources.Load<SiteDatabaseSO>("SiteDatabase").allSites.Where(s => s != null && s != site))
                Assert.IsEmpty(other.baseFields, other.id + " has no base veins");
        }

        [Test]
        public void MissingBaseFields_AreAdded_AndNeverDuplicated()
        {
            var site = Foundry();
            var placed = new HashSet<Vector2Int>();
            var first = BaseFieldRules.Missing(site.baseFields, c => placed.Contains(c), c => false);
            Assert.AreEqual(3, first.Count, "all three are missing on an empty grid");
            foreach (var s in first) placed.Add(s.Cell);
            Assert.IsEmpty(BaseFieldRules.Missing(site.baseFields, c => placed.Contains(c), c => false), "a second load adds nothing");

            placed.Remove(new Vector2Int(site.baseFields[1].x, site.baseFields[1].y));
            var again = BaseFieldRules.Missing(site.baseFields, c => placed.Contains(c), c => false);
            Assert.AreEqual(1, again.Count, "only the lost one comes back");
            Assert.AreEqual(site.baseFields[1].field, again[0].Field);
        }

        [Test]
        public void MissingBaseFields_SkipACellWithABuilding_ADuplicateCell_AndANullField()
        {
            var f = ScriptableObject.CreateInstance<FieldSO>();
            try
            {
                var wanted = new List<SiteBaseField>
                {
                    new SiteBaseField { field = f, x = 5, y = 5 },
                    new SiteBaseField { field = f, x = 5, y = 5 },
                    new SiteBaseField { field = null, x = 7, y = 7 },
                    new SiteBaseField { field = f, x = 8, y = 8 },
                };
                var r = BaseFieldRules.Missing(wanted, c => false, c => c == new Vector2Int(8, 8));
                Assert.AreEqual(1, r.Count);
                Assert.AreEqual(new Vector2Int(5, 5), r[0].Cell);
            }
            finally { Object.DestroyImmediate(f); }
        }

        [Test]
        public void BaseVeins_CantBeRemovedOrMoved()
        {
            var go = new GameObject("FieldGeneratorTest");
            try
            {
                var gen = go.AddComponent<FieldGenerator>();
                var baseCell = new Vector2Int(6, 8);
                var otherCell = new Vector2Int(4, 4);
                FieldGenerator.ClearRegistryForTests();
                FieldGenerator.RegisterInstanceForTests(baseCell, null);
                FieldGenerator.RegisterInstanceForTests(otherCell, null);
                FieldGenerator.SetBaseCellsForTests(new[] { baseCell });

                Assert.IsTrue(FieldGenerator.IsBaseField(baseCell));
                Assert.IsFalse(BaseFieldRules.CanRemove(true));
                Assert.IsFalse(BaseFieldRules.CanMove(true));
                Assert.IsFalse(gen.TryRemoveField(baseCell), "removal is refused");
                Assert.IsNotNull(FieldGenerator.GetAllFields().FirstOrDefault(kv => kv.Key == baseCell).Key, "still registered");
                Assert.AreEqual(2, FieldGenerator.GetAllFields().Count());

                Assert.IsTrue(gen.TryRemoveField(otherCell), "an ordinary field can still go");
                Assert.AreEqual(1, FieldGenerator.GetAllFields().Count());
            }
            finally
            {
                FieldGenerator.ClearRegistryForTests();
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void ACrewVeinTap_WaitsTheVeinCooldown_SixTapsAMinuteAcrossThreeVeins()
        {
            var cfg = UnityEditor.AssetDatabase.LoadAssetAtPath<GameConfigSO>("Assets/Data/settings/game_config.asset");
            Assert.AreEqual(30f, cfg.crewVeinCooldown, 1e-6, "crew_vein_cooldown");
            Assert.AreEqual(6f, 3 * 60f / BaseFieldRules.TapCooldown(true, 3f, cfg.crewVeinCooldown), 1e-4, "the sandbox's 6 taps a minute");
            Assert.AreEqual(2.4f, BaseFieldRules.TapCooldown(false, 2.4f, 30f), 1e-6, "ordinary taps keep their own (reduced) cooldown");
            Assert.AreEqual(30f, BaseFieldRules.TapCooldown(true, 2.4f, 0f), 1e-6, "unset config falls back to 30 s");
        }

        static (World world, EntityQuery inventory, EntityQuery money) SaleWorld(string name, bool live, int hematiteId, int held)
        {
            var world = new World(name);
            var em = world.EntityManager;
            var inv = em.CreateEntity();
            var buf = em.AddBuffer<InventorySlot>(inv);
            buf.Add(new InventorySlot { ItemID = 999, Quantity = 4 });
            if (held > 0) buf.Add(new InventorySlot { ItemID = hematiteId, Quantity = held });
            var invQuery = em.CreateEntityQuery(ComponentType.ReadWrite<InventorySlot>());
            var money = MoneyWallet.CreateQuery(em);
            money.SetSingleton(new CrewMoney { Money = 10d, Lifetime = 100d, Live = (byte)(live ? 1 : 0) });
            return (world, invQuery, money);
        }

        [Test]
        public void SellingTappedOre_FromTheInventory_PaysEightyPercentEach_IntoMoneyAndLifetime()
        {
            var cfg = UnityEditor.AssetDatabase.LoadAssetAtPath<GameConfigSO>("Assets/Data/settings/game_config.asset");
            Assert.AreEqual(0.8f, cfg.crewVeinPrice, 1e-6, "crew_vein_price");
            var hematite = Resources.Load<ItemSO>("Items/hematite");
            Assert.AreEqual(34.8f, hematite.moneyValue, 0.01f);

            var (world, inv, money) = SaleWorld("InventorySale", true, hematite.itemId, 3);
            using (world)
            {
                var em = world.EntityManager;
                double paid = CrewInventorySale.SellAll(em, inv, money, hematite.itemId, hematite.moneyValue, cfg.crewVeinPrice);
                Assert.AreEqual(3 * 27.84d, paid, 0.01d, "3 x 80% of $34.80");
                var m = money.GetSingleton<CrewMoney>();
                Assert.AreEqual(10d + paid, m.Money, 1e-6);
                Assert.AreEqual(100d + paid, m.Lifetime, 1e-6, "a sale is earned money (the tutorial's first sale)");
                var buf = em.GetBuffer<InventorySlot>(inv.GetSingletonEntity());
                Assert.AreEqual(0, CrewInventorySale.Held(buf, hematite.itemId), "all of it is sold");
                Assert.AreEqual(4, CrewInventorySale.Held(buf, 999), "other items stay");
            }
        }

        [Test]
        public void SellingFromTheInventory_SellsNothing_UnpricedOrOutsideTheCrewWorld()
        {
            var hematite = Resources.Load<ItemSO>("Items/hematite");
            var (world, inv, money) = SaleWorld("InventorySaleRefused", false, hematite.itemId, 2);
            using (world)
            {
                var em = world.EntityManager;
                Assert.AreEqual(0d, CrewInventorySale.SellAll(em, inv, money, hematite.itemId, hematite.moneyValue, 0.8f), "not live");
                money.SetSingleton(new CrewMoney { Money = 10d, Lifetime = 100d, Live = 1 });
                Assert.AreEqual(0d, CrewInventorySale.SellAll(em, inv, money, hematite.itemId, 0d, 0.8f), "no money value");
                Assert.AreEqual(0d, CrewInventorySale.SellAll(em, inv, money, 12345, 10d, 0.8f), "none held");
                Assert.AreEqual(2, CrewInventorySale.Held(em.GetBuffer<InventorySlot>(inv.GetSingletonEntity()), hematite.itemId));
                Assert.AreEqual(10d, money.GetSingleton<CrewMoney>().Money);
            }
        }

        [Test]
        public void OnlyABaseVein_InTheCrewWorld_IsACrewVein_AndSaysWhatItIsWhileResting()
        {
            Assert.IsTrue(BaseFieldRules.IsCrewVein(true, true));
            Assert.IsFalse(BaseFieldRules.IsCrewVein(true, false), "other crew fields keep their behaviour");
            Assert.IsFalse(BaseFieldRules.IsCrewVein(false, true), "outside the crew world a tap is an ordinary tap");
            Assert.AreEqual("Hematite: ready in 22 s", BaseFieldRules.RestingText("Hematite", 21.2));
            Assert.AreEqual("Coal: ready in 1 s", BaseFieldRules.RestingText("Coal", 0.01));
        }

        [Test]
        public void TheCrewWorld_DrawsNoPortArrows_AndNoValueRows()
        {
            Assert.IsFalse(PortArrowRules.DrawsPorts(WorldGate.Engineering), "no belts, no outputs to point at");
            Assert.IsTrue(PortArrowRules.DrawsPorts(WorldGate.Biology));
            Assert.IsTrue(PortArrowRules.DrawsPorts(null), "before the first grid load = Physics");
            Assert.IsFalse(HUDBuildingInspectorSubController.ShowsValueRows(true), "money comes from trucks, not buildings");
            Assert.IsTrue(HUDBuildingInspectorSubController.ShowsValueRows(false));
        }

        [Test]
        public void Roasting_AsksForCoal_FromABaseVein_NotAnOreNoVeinGives()
        {
            var site = UnityEditor.AssetDatabase.LoadAssetAtPath<SiteSO>("Assets/Data/sites/site_foundry.asset");
            var roasting = UnityEditor.AssetDatabase.LoadAssetAtPath<ResearchSO>("Assets/Data/research/roasting.asset");
            var baseMetals = UnityEditor.AssetDatabase.LoadAssetAtPath<ResearchSO>("Assets/Data/research/base_metals.asset");
            Assert.AreEqual(1, roasting.deliveries.Length);
            Assert.AreEqual("coal", roasting.deliveries[0].item.name);
            Assert.AreEqual(5, roasting.deliveries[0].quantity);
            // Every tutorial research's goods come from a vein the run starts with.
            var veinOres = new System.Collections.Generic.HashSet<string>();
            foreach (var f in site.baseFields)
                foreach (var d in f.field.drops) veinOres.Add(d.item.name);
            foreach (var r in new[] { baseMetals, roasting })
                foreach (var d in r.deliveries)
                    Assert.IsTrue(veinOres.Contains(d.item.name), r.id + " asks for " + d.item.name + ", which no base vein gives");
        }

        [Test]
        public void TheThreeVeinOres_AllHaveAMoneyValue()
        {
            foreach (var id in new[] { "hematite", "coal", "silica" })
                Assert.Greater(Resources.Load<ItemSO>("Items/" + id).moneyValue, 0f, id);
        }

        // ── UI structure ─────────────────────────────────────────────────────

        [Test]
        public void GameHud_HasTheCrewPanelTileAndWheel()
        {
            var uxml = UnityEditor.AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/GameHUD.uxml");
            Assert.IsNotNull(uxml);
            var root = uxml.Instantiate();
            foreach (var name in new[] { "crew-panel", "btn-crew", "btn-close-crew", "crew-money", "crew-payroll", "crew-net",
                                         "crew-beds", "crew-strike-banner", "crew-list", "payday-wheel" })
                Assert.IsNotNull(root.Q(name), name + " is in GameHUD.uxml");
            Assert.IsTrue(root.Q("crew-panel").ClassListContains("slide-panel"));
            Assert.IsTrue(root.Q("crew-panel").ClassListContains("hidden"), "closed at start");
            Assert.IsTrue(root.Q("btn-crew").ClassListContains("hidden"), "the tile starts hidden");
            Assert.IsTrue(root.Q("payday-wheel").ClassListContains("hidden"), "the wheel starts hidden");
            Assert.IsInstanceOf<PaydayWheel>(root.Q("payday-wheel"));
        }

        [Test]
        public void PaydayWheel_FlashesRed_ThenSettles()
        {
            var wheel = new PaydayWheel();
            wheel.SetTime(30f, 60f);
            Assert.IsFalse(wheel.Flashing);
            wheel.Flash();
            Assert.IsTrue(wheel.Flashing);
            Assert.IsTrue(wheel.ClassListContains("payday-wheel--short"));
            wheel.Tick(PaydayWheel.FlashSeconds + 0.1f);
            Assert.IsFalse(wheel.Flashing);
            Assert.IsFalse(wheel.ClassListContains("payday-wheel--short"));
        }
    }
}
