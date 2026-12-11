using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Unity.Core;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using MobileIdleBuilder.Crew;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// C6c: wear and maintenance. The pure rules (<see cref="CrewWear"/>), their effect on production, harvesting, the plant's supply and the
    /// dock's loading, the builders on Maintain in an ECS world (<see cref="CrewHauler"/>), which buildings wear, the saves and the data.
    /// </summary>
    [TestFixture]
    public class CrewWearTests
    {
        static readonly CrewConfig Cfg = CrewConfig.Default;

        static CrewWearTarget T(int key, int x, int y, float cond) => new CrewWearTarget { Key = key, SpotX = x, SpotY = y, Condition = cond };

        // ── Wear ─────────────────────────────────────────────────────────────

        [Test]
        public void Wear_IsFifteenPercentAnHour_AndEachResearchStepCutsItWithoutCompounding()
        {
            Assert.AreEqual(15f, CrewWear.WearPerHour(Cfg, 0f), 1e-5f);
            Assert.AreEqual(12f, CrewWear.WearPerHour(Cfg, 0.2f), 1e-5f, "Preventive Maintenance I: -20%");
            Assert.AreEqual(9f, CrewWear.WearPerHour(Cfg, 0.4f), 1e-5f, "II: -40%");
            Assert.AreEqual(6f, CrewWear.WearPerHour(Cfg, 0.6f), 1e-5f, "III: -60% (not 0.8 x 0.8 x 0.8)");
            Assert.AreEqual(100f - 15f, CrewWear.Worn(Cfg, 100f, 0f, 3600f), 1e-4f, "an hour");
            Assert.AreEqual(100f - 9f, CrewWear.Worn(Cfg, 100f, 0.4f, 3600f), 1e-4f, "an hour with II");
            Assert.AreEqual(100f - 7.5f, CrewWear.Worn(Cfg, 100f, 0f, 1800f), 1e-4f, "half an hour");
        }

        [Test]
        public void Wear_NeverGoesBelowZero_AndNoTimeIsNoWear()
        {
            Assert.AreEqual(0f, CrewWear.Worn(Cfg, 5f, 0f, 36000f));
            Assert.AreEqual(80f, CrewWear.Worn(Cfg, 80f, 0f, 0f));
            Assert.AreEqual(80f, CrewWear.Worn(Cfg, 80f, 0f, -5f));
        }

        [Test]
        public void Reduction_IsKeptBetweenZeroAndOne()
        {
            Assert.AreEqual(0.6f, CrewWear.Reduction(0.6f));
            Assert.AreEqual(1f, CrewWear.Reduction(3f));
            Assert.AreEqual(0f, CrewWear.Reduction(-1f));
            Assert.AreEqual(0f, CrewWear.WearPerHour(Cfg, 5f), "a full reduction stops the wear");
        }

        [Test]
        public void ABuildingLastsSixAndAHalfHoursNew_AndLongerWithTheResearch()
        {
            // 100 / 15 = 6.67 h to broken; the sim's wear is linear. With III (-60%): 100 / 6 = 16.7 h.
            float cond = 100f;
            for (int i = 0; i < 400; i++) cond = CrewWear.Worn(Cfg, cond, 0f, 60f);   // 400 min
            Assert.AreEqual(0f, cond, 1e-3f);
            Assert.AreEqual(100f / 15f * 60f, 400f, 1e-3f);
            float c3 = 100f;
            for (int i = 0; i < 400; i++) c3 = CrewWear.Worn(Cfg, c3, 0.6f, 60f);
            Assert.AreEqual(100f - 6f * 400f / 60f, c3, 1e-3f);
        }

        // ── Effect on speed ──────────────────────────────────────────────────

        [TestCase(100f, 1f)]
        [TestCase(75f, 1f)]
        [TestCase(50f, 1f)]
        [TestCase(25f, 0.5f)]
        [TestCase(10f, 0.2f)]
        [TestCase(0f, 0f)]
        public void Factor_IsFullFromFiftyUp_ProportionalBelow_AndZeroWhenBroken(float cond, float want) =>
            Assert.AreEqual(want, CrewWear.Factor(cond), 1e-5f);

        [Test]
        public void Broken_OnlyAtZero()
        {
            Assert.IsTrue(CrewWear.IsBroken(0f));
            Assert.IsFalse(CrewWear.IsBroken(0.01f));
            Assert.AreEqual(0, CrewWear.Percent(0.5f), "a sliver is not 1%");
            Assert.AreEqual(99, CrewWear.Percent(99.9f), "never reads 100 while worn");
            Assert.AreEqual(100, CrewWear.Percent(100f));
            Assert.AreEqual(72, CrewWear.Percent(72.4f));
        }

        [Test]
        public void PlantSupply_ScalesWithItsCondition()
        {
            Assert.AreEqual(400f, CrewPower.PlantSupply(Cfg, 2f, 5), "no condition given: as new");
            Assert.AreEqual(400f, CrewPower.PlantSupply(Cfg, 2f, 5, 100f));
            Assert.AreEqual(400f, CrewPower.PlantSupply(Cfg, 2f, 5, 50f));
            Assert.AreEqual(200f, CrewPower.PlantSupply(Cfg, 2f, 5, 25f), "a quarter-worn plant makes half");
            Assert.AreEqual(0f, CrewPower.PlantSupply(Cfg, 2f, 5, 0f), "a broken plant makes nothing");
        }

        [Test]
        public void DockLoading_ScalesWithItsCondition()
        {
            var roster = new List<CrewWorkerSaveData> { new CrewWorkerSaveData { id = 1, role = CrewRules.Loader, level = 1, postPosKey = 30030 } };
            Assert.AreEqual(0.5f, CrewTrucks.LoadPerSecond(Cfg, roster, 30030, null), 1e-5f);
            Assert.AreEqual(0.5f, CrewTrucks.LoadPerSecond(Cfg, roster, 30030, null, 60f), 1e-5f);
            Assert.AreEqual(0.25f, CrewTrucks.LoadPerSecond(Cfg, roster, 30030, null, 25f), 1e-5f);
            Assert.AreEqual(0f, CrewTrucks.LoadPerSecond(Cfg, roster, 30030, null, 0f), "a broken dock loads nothing");
        }

        // ── Which buildings wear ─────────────────────────────────────────────

        static BuildingSO Building(string id) => Resources.Load<BuildingDatabaseSO>("BuildingDatabase").allBuildings.Single(b => b != null && b.id == id);

        [Test]
        public void Wears_HarvestersProductionBuildingsThePlantAndTheDock()
        {
            foreach (var id in new[] { "metal_harvester", "roaster", "blast_furnace", "rolling_mill", "electrolysis_cell", "alloy_forge", "fab",
                                       "assembly_line", "clean_room", "antimatter_lab", "coal_power_plant", "truck_dock" })
                Assert.IsTrue(CrewWear.Wears(id), id + " wears");
        }

        [Test]
        public void Wears_NotPolesPilesQuartersOrTheLab()
        {
            foreach (var id in new[] { "power_pole", "storage_pile", "crew_quarters", "crew_lab" })
                Assert.IsFalse(CrewWear.Wears(id), id + " does not wear");
            Assert.IsFalse(CrewWear.Wears(null));
            Assert.IsFalse(CrewWear.Wears(""));
        }

        [Test]
        public void Wears_EveryCrewBuildingInTheDatabaseIsSortedOneWayOrTheOther()
        {
            // A crew building is exempt only when it has no crew role and no power class: the five ids, and nothing else.
            var crew = Resources.Load<BuildingDatabaseSO>("BuildingDatabase").allBuildings
                .Where(b => b != null && b.world == WorldGate.Engineering).ToList();
            Assert.AreEqual(17, crew.Count, "the crew world's 17 buildings (a new one needs a decision here)");
            Assert.AreEqual(12, crew.Count(b => CrewWear.Wears(b.id)), "C11c: the Assembly Line, Clean Room and Antimatter Lab wear");
            CollectionAssert.AreEquivalent(new[] { "power_pole", "storage_pile", "crew_quarters", "crew_lab", "megastructure_site" }, crew.Where(b => !CrewWear.Wears(b.id)).Select(b => b.id));
        }

        [Test]
        public void ASite_HasNoConditionYet_TheBoardSnapshotKeepsAsiteAndAWearingBuildingApart()
        {
            // A site is not built, so the board marks it a site and the builders never maintain it; once built it is a wearing building.
            var site = new CrewBoardBuilding { Key = 1, UnderConstruction = true, Wears = false };
            Assert.IsFalse(site.Wears);
            var built = new CrewBoardBuilding { Key = 2, Wears = true };
            Assert.AreEqual(100f, built.Condition, "a building with no CrewCondition yet is as new");
        }

        // ── Repair ───────────────────────────────────────────────────────────

        [Test]
        public void Repair_IsTwoPercentAMinuteTimesTheLevel_CappedAtAHundred()
        {
            Assert.AreEqual(2f / 60f, CrewWear.RepairPerSecond(Cfg, 1), 1e-6f);
            Assert.AreEqual(6f / 60f, CrewWear.RepairPerSecond(Cfg, 3), 1e-6f, "a level-3 builder is x3");
            Assert.AreEqual(52f, CrewWear.Repaired(Cfg, 50f, 1, 60f, true, false), 1e-4f, "a minute at level 1");
            Assert.AreEqual(56f, CrewWear.Repaired(Cfg, 50f, 3, 60f, true, false), 1e-4f, "a minute at level 3");
            Assert.AreEqual(100f, CrewWear.Repaired(Cfg, 99f, 1, 600f, true, false), "capped at 100");
        }

        [Test]
        public void Repair_NeedsTheBuilderAtTheEntrance_AndNotOnStrike()
        {
            Assert.AreEqual(50f, CrewWear.Repaired(Cfg, 50f, 1, 60f, atBuilding: false, striking: false), "still walking");
            Assert.AreEqual(50f, CrewWear.Repaired(Cfg, 50f, 1, 60f, atBuilding: true, striking: true), "on strike");
            Assert.AreEqual(50f, CrewWear.Repaired(Cfg, 50f, 1, 0f, true, false), "no time");
        }

        [Test]
        public void Sizing_OneLevelOneBuilderOnMaintainHoldsAbout120PercentAnHour_EightBuildings()
        {
            float perHour = CrewWear.RepairPerSecond(Cfg, 1) * 3600f;
            Assert.AreEqual(120f, perHour, 1e-3f);
            Assert.AreEqual(8f, perHour / Cfg.WearRate, 1e-3f, "120 / 15 = 8 buildings");
            Assert.AreEqual(20f, perHour / (Cfg.WearRate * 0.4f), 1e-3f, "with Preventive Maintenance III: 20 buildings");
        }

        // ── The pick ─────────────────────────────────────────────────────────

        [Test]
        public void Pick_TheLowestConditionWins_NotTheNearest()
        {
            var list = new[] { T(1, 5, 5, 80f), T(2, 9, 9, 30f), T(3, 6, 5, 60f) };
            Assert.AreEqual(1, CrewWear.PickTarget(list, 5, 5, null), "30% is the lowest even though it is farthest");
        }

        [Test]
        public void Pick_OnlyBuildingsBelowNinetyCount()
        {
            Assert.AreEqual(-1, CrewWear.PickTarget(new[] { T(1, 5, 5, 90f), T(2, 6, 5, 100f), T(3, 7, 5, 95f) }, 5, 5, null));
            Assert.AreEqual(0, CrewWear.PickTarget(new[] { T(1, 5, 5, 89.9f) }, 5, 5, null));
            Assert.AreEqual(-1, CrewWear.PickTarget(new CrewWearTarget[0], 5, 5, null));
            Assert.AreEqual(-1, CrewWear.PickTarget(null, 5, 5, null));
        }

        [Test]
        public void Pick_AMaintainBuilder_MovesOnToTheNextLowest_AboveNinety()
        {
            // Owner 2026-12-10: a Maintain builder stood at the building it had brought to 100% while others were worn above 90%.
            var list = new[] { T(1, 5, 5, 100f), T(2, 6, 5, 97f), T(3, 7, 5, 93f) };
            float maintain = CrewWear.PickBelow(CrewWear.ModeMaintain);
            Assert.AreEqual(2, CrewWear.PickTarget(list, 5, 5, null, null, maintain), "93% is the lowest");
            Assert.AreEqual(-1, CrewWear.PickTarget(new[] { T(1, 5, 5, 100f) }, 5, 5, null, null, maintain), "as new: nothing to do");
            Assert.AreEqual(-1, CrewWear.PickTarget(list, 5, 5, null, null, CrewWear.PickBelow(CrewWear.ModeBuild)), "a Build builder still waits for 90%");
        }

        [Test]
        public void Pick_TiesGoToTheNearest_ThenTheEarlier()
        {
            var list = new[] { T(1, 15, 5, 70f), T(2, 6, 5, 70f), T(3, 5, 7, 70f), T(4, 5, 7, 70f) };
            Assert.AreEqual(1, CrewWear.PickTarget(list, 5, 5, null), "(6,5) is 1 away");
            Assert.AreEqual(1, CrewWear.PickTarget(new[] { T(1, 15, 5, 70f), T(2, 5, 7, 70f), T(3, 5, 7, 70f) }, 5, 5, null), "equal distance: the earlier");
        }

        [Test]
        public void Pick_AnotherBuildersBuildingIsPassedOver_WhileOthersAreBelowNinety()
        {
            var list = new[] { T(1, 5, 5, 20f), T(2, 9, 9, 60f), T(3, 7, 7, 70f) };
            var taken = new HashSet<int> { 1 };
            Assert.AreEqual(1, CrewWear.PickTarget(list, 5, 5, taken), "the worst one is taken: the next worst, key 2");
            taken.Add(2);
            Assert.AreEqual(2, CrewWear.PickTarget(list, 5, 5, taken), "then key 3");
        }

        [Test]
        public void Pick_WithEveryWornBuildingTaken_ASecondBuilderMayShareTheWorst()
        {
            var list = new[] { T(1, 5, 5, 20f), T(2, 9, 9, 60f) };
            var taken = new HashSet<int> { 1, 2 };
            Assert.AreEqual(0, CrewWear.PickTarget(list, 5, 5, taken), "nothing else is below 90: it helps with the lowest");
        }

        [Test]
        public void Pick_SkipsABuildingItCannotWalkTo()
        {
            var list = new[] { T(1, 5, 5, 10f), T(2, 9, 9, 60f) };
            int Dist(int ax, int ay, int bx, int by) => bx == 5 ? CrewJobBoard.Unreachable : CrewJobBoard.Manhattan(ax, ay, bx, by);
            Assert.AreEqual(1, CrewWear.PickTarget(list, 0, 0, null, Dist));
        }

        [Test]
        public void Maintains_AMaintainBuilderAlways_ABuildBuilderOnlyWhenNoSiteIsOpen()
        {
            Assert.IsTrue(CrewWear.Maintains(CrewWear.ModeMaintain, anySiteOpen: true));
            Assert.IsTrue(CrewWear.Maintains(CrewWear.ModeMaintain, anySiteOpen: false));
            Assert.IsFalse(CrewWear.Maintains(CrewWear.ModeBuild, anySiteOpen: true), "a Build builder goes to the site");
            Assert.IsTrue(CrewWear.Maintains(CrewWear.ModeBuild, anySiteOpen: false), "with no site it maintains, so a small crew is never stuck");
        }

        [Test]
        public void Look_NothingAtNinety_PaleToFifty_AmberBelow_RedWhenBroken()
        {
            Assert.IsFalse(CrewWear.ShowsBar(100f));
            Assert.IsFalse(CrewWear.ShowsBar(90f));
            Assert.IsTrue(CrewWear.ShowsBar(89.9f));
            Assert.AreEqual(0, CrewWear.BarKind(70f));
            Assert.AreEqual(0, CrewWear.BarKind(50f));
            Assert.AreEqual(1, CrewWear.BarKind(49.9f));
            Assert.AreEqual(1, CrewWear.BarKind(0.1f));
            Assert.AreEqual(2, CrewWear.BarKind(0f));
        }

        // ── Worked example ───────────────────────────────────────────────────

        [Test]
        public void WorkedExample_TenBuildingsAndOneBuilderOnMaintain_WithAndWithoutPreventiveMaintenanceII()
        {
            // Ten wearing buildings wear 10 x 15 = 150 points an hour; one level-1 builder repairs 2 a minute = 120 an hour.
            float wearNo = 10 * CrewWear.WearPerHour(Cfg, 0f);
            float wearII = 10 * CrewWear.WearPerHour(Cfg, 0.4f);
            float repair = CrewWear.RepairPerSecond(Cfg, 1) * 3600f;
            Assert.AreEqual(150f, wearNo, 1e-3f);
            Assert.AreEqual(90f, wearII, 1e-3f, "with II: 10 x 9");
            Assert.AreEqual(120f, repair, 1e-3f);
            Assert.AreEqual(-30f, repair - wearNo, 1e-3f, "without the research the crew loses 30 points an hour net");
            Assert.AreEqual(30f, repair - wearII, 1e-3f, "with II one builder out-repairs the wear by 30 points an hour");

            // The same, played out: the builder always repairs the lowest building below 90, 30 s steps, no walking time.
            float broke = HoursToFirstBreak(0f, 10, 200);
            Assert.That(broke, Is.InRange(29f, 32f), "no research: the lowest-first pick holds them all up for ~30 hours, then they fall together");
            Assert.AreEqual(-1f, HoursToFirstBreak(0.4f, 10, 200), "with II: nothing ever breaks (they sit at about 90%)");
            Assert.AreEqual(-1f, HoursToFirstBreak(0.2f, 10, 200), "even I alone: 10 x 12 = 120 = what one builder repairs");
        }

        // Hours until a building of the group is broken (-1 if none is within maxHours), with one level-1 maintainer who always repairs the lowest below 90.
        static float HoursToFirstBreak(float reduction, int buildings, int maxHours)
        {
            var cond = Enumerable.Repeat(100f, buildings).ToArray();
            const float dt = 30f;
            for (float t = 0f; t < maxHours * 3600f; t += dt)
            {
                for (int i = 0; i < cond.Length; i++) cond[i] = CrewWear.Worn(Cfg, cond[i], reduction, dt);
                var targets = cond.Select((c, i) => T(i + 1, i, 0, c)).ToList();
                int pick = CrewWear.PickTarget(targets, 0, 0, null, (ax, ay, bx, by) => 0);
                if (pick >= 0) cond[pick] = CrewWear.Repaired(Cfg, cond[pick], 1, dt, true, false);
                if (cond.Any(CrewWear.IsBroken)) return t / 3600f;
            }
            return -1f;
        }

        // ── Production and harvesting at a condition ─────────────────────────

        [TestFixture]
        public class SystemTests
        {
            World _world; EntityManager _em;

            [SetUp] public void SetUp() { _world = new World("CrewWearTest"); _em = _world.EntityManager; _hasPlayer = false; }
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

            bool _hasPlayer;

            Entity Crafter(float? condition)
            {
                if (!_hasPlayer)
                {
                    _hasPlayer = true;
                    var player = _em.CreateEntity();
                    _em.AddComponent<PlayerInventoryTag>(player);
                    var inv = _em.AddBuffer<InventorySlot>(player);
                    SlotBufferUtils.AddToInventory(ref inv, 1, 500);
                }
                var e = _em.CreateEntity();
                _em.AddComponentData(e, new BuildingData { IsActive = true, ProductionSpeed = 1f });
                _em.AddComponentData(e, new RecipeProcessData { RecipeID = 1, CraftTime = 10f });
                _em.AddBuffer<RecipeInputSlot>(e).Add(new RecipeInputSlot { ItemID = 1, Quantity = 2 });
                _em.AddBuffer<RecipeOutputSlot>(e).Add(new RecipeOutputSlot { ItemID = 4, Quantity = 1 });
                _em.AddBuffer<BuildingInputSlot>(e);
                _em.AddBuffer<BuildingOutputSlot>(e);
                _em.AddComponentData(e, new BuildingInventoryConfig { OutputCapacity = 20, InputCapacity = 20 });
                _em.AddComponentData(e, new CrewStaff { WorkMult = 1f });
                if (condition.HasValue) _em.AddComponentData(e, new CrewCondition { Value = condition.Value });
                return e;
            }

            Entity Harvester(float? condition)
            {
                var e = _em.CreateEntity();
                _em.AddComponentData(e, new CollectorData { OutputRate = 1f, Timer = 0f });
                _em.AddComponentData(e, new BuildingData { IsActive = true });
                _em.AddBuffer<RecipeOutputSlot>(e).Add(new RecipeOutputSlot { ItemID = 3, Quantity = 1 });
                _em.AddBuffer<BuildingOutputSlot>(e);
                _em.AddComponentData(e, new BuildingInventoryConfig { OutputCapacity = 20 });
                _em.AddComponentData(e, new CrewStaff { WorkMult = 1f });
                if (condition.HasValue) _em.AddComponentData(e, new CrewCondition { Value = condition.Value });
                return e;
            }

            float Progress(Entity e) => _em.GetComponentData<RecipeProcessData>(e).Progress;

            [Test]
            public void Production_At25Percent_RunsAtHalfSpeed()
            {
                var e = Crafter(25f);
                Tick<ProductionSystem>(1f);
                Assert.AreEqual(0.5f, Progress(e), 1e-4f, "condition 25 -> x0.5");
            }

            [Test]
            public void Production_AtFiftyOrMore_RunsAtFullSpeed_AndAnUnwornBuildingToo()
            {
                var worn = Crafter(50f);
                var fresh = Crafter(null);   // no CrewCondition: every other world, a building not yet given one
                var newer = Crafter(100f);
                Tick<ProductionSystem>(1f);
                Assert.AreEqual(1f, Progress(worn), 1e-4f);
                Assert.AreEqual(1f, Progress(fresh), 1e-4f);
                Assert.AreEqual(1f, Progress(newer), 1e-4f);
            }

            [Test]
            public void Production_ABrokenBuildingDoesNotRun_AndRunsAgainOnceRepaired()
            {
                var e = Crafter(0f);
                Tick<ProductionSystem>(5f);
                Assert.AreEqual(0f, Progress(e), "broken: no progress");
                _em.SetComponentData(e, new CrewCondition { Value = 40f });
                Tick<ProductionSystem>(1f);
                Assert.AreEqual(0.8f, Progress(e), 1e-4f, "repaired to 40: x0.8");
            }

            [Test]
            public void Production_TheWearFactorMultipliesTheStaffing()
            {
                var e = Crafter(25f);
                _em.SetComponentData(e, new CrewStaff { WorkMult = 2f });
                Tick<ProductionSystem>(1f);
                Assert.AreEqual(1f, Progress(e), 1e-4f, "staff x2 and condition x0.5");
            }

            [Test]
            public void Collector_AtTwentyFivePercent_FillsItsTimerAtHalfSpeed_AndABrokenOneNotAtAll()
            {
                var worn = Harvester(25f);
                var broken = Harvester(0f);
                Tick<CollectorSystem>(0.5f);
                Assert.AreEqual(0.25f, _em.GetComponentData<CollectorData>(worn).Timer, 1e-4f, "0.5 s x 0.5");
                Assert.AreEqual(0f, _em.GetComponentData<CollectorData>(broken).Timer, "broken: its timer holds");
                Assert.AreEqual(0, SlotBufferUtils.CountInOutputBuffer(_em.GetBuffer<BuildingOutputSlot>(broken), 3));
            }
        }

        // ── Builders on Maintain in an ECS world ─────────────────────────────

        sealed class Def { public Entity E; public int Key; }

        sealed class Rig : IDisposable
        {
            public World World = new World("CrewWearRig");
            public EntityManager Em;
            public CrewFlowFieldCache Cache;
            public CrewAgentSync Sync;
            public CrewHauler Hauler;
            public CrewConfig Cfg = CrewConfig.Default;
            public readonly Vector2Int Spawn = new Vector2Int(10, 3);
            public readonly List<CrewWorkerSaveData> Roster = new List<CrewWorkerSaveData>();
            public readonly List<CrewBuildingInfo> Infos = new List<CrewBuildingInfo>();
            public readonly List<Def> Defs = new List<Def>();

            public Rig(int size = 20)
            {
                Em = World.EntityManager;
                Cache = new CrewFlowFieldCache(size, size, 64);
                Sync = new CrewAgentSync(Em);
                Hauler = new CrewHauler(Em, Sync);
            }

            /// <summary>A built, wearing building at its condition, or (work > 0) a construction site.</summary>
            public Def Place(int x, int y, float condition = 100f, float work = 0f)
            {
                var e = Em.CreateEntity();
                Em.AddComponentData(e, new BuildingInventoryConfig { OutputCapacity = 20, InputCapacity = 20 });
                Em.AddBuffer<BuildingInputSlot>(e);
                Em.AddBuffer<BuildingOutputSlot>(e);
                if (work > 0f) Em.AddComponentData(e, new UnderConstruction { WorkLeft = work, Total = 30f });
                else Em.AddComponentData(e, new CrewCondition { Value = condition });
                Cache.SetBlocked(x, y, true);
                var info = new CrewBuildingInfo { PosKey = CrewRules.PosKey(x, y), Box = new CrewBox(x, y, 1, 1) };
                Infos.Add(info);
                var d = new Def { E = e, Key = info.PosKey };
                Defs.Add(d);
                return d;
            }

            public CrewWorkerSaveData Hire(int id, int mode = CrewWear.ModeMaintain, int level = 1)
            {
                var w = new CrewWorkerSaveData { id = id, role = CrewRules.Builder, level = level, postPosKey = CrewRules.NoPost, buildMode = mode };
                Roster.Add(w);
                return w;
            }

            public void Sync_(bool entering = false) => Sync.Sync(Roster, Infos, Spawn, true, Cfg, Cache, entering);

            public List<CrewHaulBuilding> Snapshot()
            {
                var list = new List<CrewHaulBuilding>();
                foreach (var d in Defs)
                {
                    var hb = CrewHaulBuilding.Read(Em, d.E, d.Key, false);
                    int spot = Sync.SpotCell(d.Key);
                    hb.Board.HasSpot = spot >= 0;
                    if (spot >= 0) { hb.Board.SpotX = spot % Cache.Width; hb.Board.SpotY = spot / Cache.Width; }
                    if (Em.HasComponent<UnderConstruction>(d.E))
                    {
                        hb.Board.UnderConstruction = true;
                        hb.Board.BuildLeft = Em.GetComponentData<UnderConstruction>(d.E).WorkLeft;
                    }
                    else
                    {
                        hb.Board.Wears = true;
                        hb.Board.Condition = Em.HasComponent<CrewCondition>(d.E) ? Em.GetComponentData<CrewCondition>(d.E).Value : 100f;
                    }
                    list.Add(hb);
                }
                return list;
            }

            public void Tick(float dt = 0.25f) => Hauler.Tick(Roster, Cfg, Cache, Snapshot(), null, dt);

            public Entity AgentEntity(int id)
            {
                Assert.IsTrue(Sync.TryGetAgent(id, out var e), "agent " + id);
                return e;
            }

            public CrewAgent Agent(int id) => Em.GetComponentData<CrewAgent>(AgentEntity(id));
            public int DestCell(int id) => Cache.DestCells[Agent(id).Target];
            public int SpotOf(Def d) => Sync.SpotCell(d.Key);
            public float Cond(Def d) => Em.GetComponentData<CrewCondition>(d.E).Value;
            public float Left(Def d) => Em.HasComponent<UnderConstruction>(d.E) ? Em.GetComponentData<UnderConstruction>(d.E).WorkLeft : 0f;

            public void Arrive(int id)
            {
                var e = AgentEntity(id);
                var a = Em.GetComponentData<CrewAgent>(e);
                int cell = Cache.DestCells[a.Target];
                a.Position = new float2(cell % Cache.Width + 0.5f, cell / Cache.Width + 0.5f);
                a.State = CrewAgentState.Arrived;
                a.Timer = 0f;
                Em.SetComponentData(e, a);
            }

            public void Dispose()
            {
                World.Dispose();
                Cache.Dispose();
            }
        }

        [Test]
        public void Maintain_TheBuilderWalksToTheLowestConditionBuilding_AndMirrorsTheTarget()
        {
            using var rig = new Rig();
            rig.Place(10, 7, 80f);
            var worst = rig.Place(3, 15, 35f);
            rig.Place(15, 7, 100f);
            var w = rig.Hire(1);
            rig.Sync_(entering: true);
            rig.Tick();
            Assert.AreEqual(worst.Key, w.buildSite, "35% is the lowest, though it is the farthest");
            Assert.AreEqual(rig.SpotOf(worst), rig.DestCell(1), "it walks to its entrance");
            Assert.AreEqual(35f, rig.Cond(worst), "no repair while it walks");
        }

        [Test]
        public void Maintain_RepairsTwoPercentAMinuteAtTheEntrance_AndNothingWhileStriking()
        {
            using var rig = new Rig();
            var b = rig.Place(10, 7, 50f);
            var w = rig.Hire(1, level: 1);
            rig.Sync_(entering: true);
            rig.Tick();
            rig.Tick(60f);
            Assert.AreEqual(50f, rig.Cond(b), "still walking");

            rig.Arrive(1);
            w.striking = true;
            rig.Tick(60f);
            Assert.AreEqual(50f, rig.Cond(b), "on strike: nothing");
            w.striking = false;
            rig.Tick(60f);
            Assert.AreEqual(52f, rig.Cond(b), 1e-3f, "a minute: 2%");
        }

        [Test]
        public void Maintain_LevelThreeRepairsThreeTimesAsFast()
        {
            using var rig = new Rig();
            var b = rig.Place(10, 7, 50f);
            rig.Hire(1, level: 3);
            rig.Sync_(entering: true);
            rig.Tick(); rig.Arrive(1);
            rig.Tick(60f);
            Assert.AreEqual(56f, rig.Cond(b), 1e-3f);
        }

        [Test]
        public void Maintain_ItRepairsUpToAHundred_ThenPicksTheNextBuilding()
        {
            using var rig = new Rig();
            var first = rig.Place(10, 7, 85f);
            var second = rig.Place(15, 7, 100f);   // as new for now: the only candidate is the first
            var w = rig.Hire(1);
            rig.Sync_(entering: true);
            rig.Tick(); rig.Arrive(1);
            Assert.AreEqual(first.Key, w.buildSite);
            rig.Tick(600f);   // 10 minutes x 2% = 20 points: more than the 15 it needs
            Assert.AreEqual(100f, rig.Cond(first), "capped");
            rig.Em.SetComponentData(second.E, new CrewCondition { Value = 70f });   // another building has worn in the meantime
            rig.Tick();
            Assert.AreEqual(second.Key, w.buildSite, "it picks again");
            Assert.AreEqual(rig.SpotOf(second), rig.DestCell(1));
        }

        [Test]
        public void Maintain_AFreshBuildingIsNotATarget_SoTheBuilderGoesHome()
        {
            using var rig = new Rig();
            rig.Place(10, 7, 100f);
            var w = rig.Hire(1);
            rig.Sync_(entering: true);
            rig.Tick();
            Assert.AreEqual(0, w.buildSite, "every building is as new");
            Assert.AreEqual(CrewAgentState.Arrived, rig.Agent(1).State);
        }

        [Test]
        public void Maintain_ABuildingWornAboveNinety_IsStillATarget_ButNotForABuildBuilder()
        {
            // Owner 2026-12-10: a Maintain builder keeps going to the next lowest, however little it is worn.
            using var rig = new Rig();
            var b = rig.Place(10, 7, 95f);
            var maintain = rig.Hire(1);
            var build = rig.Hire(2, CrewWear.ModeBuild);
            rig.Sync_(entering: true);
            rig.Tick();
            Assert.AreEqual(b.Key, maintain.buildSite, "the Maintain builder takes the 95% building");
            Assert.AreEqual(0, build.buildSite, "a Build builder with no site only keeps up buildings below 90%");
        }

        [Test]
        public void Maintain_TwoBuildersDoNotPickTheSameBuilding_WhileOthersAreBelowNinety()
        {
            using var rig = new Rig();
            var a = rig.Place(10, 7, 30f);
            var b = rig.Place(15, 7, 60f);
            rig.Place(3, 15, 100f);
            var w1 = rig.Hire(1); var w2 = rig.Hire(2);
            rig.Sync_(entering: true);
            rig.Tick();
            Assert.AreNotEqual(w1.buildSite, w2.buildSite, "two builders, two buildings");
            CollectionAssert.AreEquivalent(new[] { a.Key, b.Key }, new[] { w1.buildSite, w2.buildSite });
            Assert.AreEqual(a.Key, w1.buildSite, "the first takes the worst");
        }

        [Test]
        public void Maintain_AMaintainBuilderIgnoresSites()
        {
            using var rig = new Rig();
            var worn = rig.Place(15, 7, 60f);
            rig.Place(10, 7, work: 30f);   // a nearer site
            var w = rig.Hire(1, CrewWear.ModeMaintain);
            rig.Sync_(entering: true);
            rig.Tick();
            Assert.AreEqual(worn.Key, w.buildSite, "it goes to the worn building, not the site");
        }

        [Test]
        public void Build_ABuildBuilderMaintainsWhenThereAreNoSites_AndReturnsToASiteWhenOneAppears()
        {
            using var rig = new Rig();
            var worn = rig.Place(15, 7, 60f);
            var w = rig.Hire(1, CrewWear.ModeBuild);
            rig.Sync_(entering: true);
            rig.Tick();
            Assert.AreEqual(worn.Key, w.buildSite, "no site: a Build builder maintains");
            rig.Arrive(1);
            rig.Tick(60f);
            Assert.AreEqual(62f, rig.Cond(worn), 1e-3f);

            var site = rig.Place(10, 7, work: 30f);   // a site is placed
            rig.Sync_();
            rig.Tick();
            Assert.AreEqual(site.Key, w.buildSite, "it drops the repair and goes to the site");
        }

        [Test]
        public void Build_ABuildBuilderPrefersASiteOverAWornBuilding()
        {
            using var rig = new Rig();
            rig.Place(15, 7, 10f);
            var site = rig.Place(3, 15, work: 30f);
            var w = rig.Hire(1, CrewWear.ModeBuild);
            rig.Sync_(entering: true);
            rig.Tick();
            Assert.AreEqual(site.Key, w.buildSite);
        }

        [Test]
        public void Maintain_SwitchingTheModeMidJobPicksAFreshTarget()
        {
            using var rig = new Rig();
            var worn = rig.Place(15, 7, 60f);
            var site = rig.Place(10, 7, work: 30f);
            var w = rig.Hire(1, CrewWear.ModeBuild);
            rig.Sync_(entering: true);
            rig.Tick();
            Assert.AreEqual(site.Key, w.buildSite);
            w.buildMode = CrewWear.ModeMaintain;
            rig.Tick();
            Assert.AreEqual(worn.Key, w.buildSite, "now it keeps buildings up");
        }

        [Test]
        public void Maintain_ASiteIsNeverRepairedAndABuiltBuildingWithNoConditionIsAsNew()
        {
            using var rig = new Rig();
            var site = rig.Place(10, 7, work: 30f);
            var w = rig.Hire(1, CrewWear.ModeMaintain);
            rig.Sync_(entering: true);
            rig.Tick();
            Assert.AreEqual(0, w.buildSite, "a site wears nothing, so there is nothing to maintain");
            Assert.IsFalse(rig.Em.HasComponent<CrewCondition>(site.E));
        }

        // ── Saves ────────────────────────────────────────────────────────────

        [Test]
        public void Save_ConditionAndBuilderMode_RoundTrip_AndAnOldSaveLoadsAtOneHundred()
        {
            var b = new BuildingSaveData { buildingId = 12, recipeId = -1, position = new[] { 5, 5 }, level = 1, crewWear = 27.5f };
            Assert.AreEqual(27.5f, JsonUtility.FromJson<BuildingSaveData>(JsonUtility.ToJson(b)).crewWear);
            var old = JsonUtility.FromJson<BuildingSaveData>("{\"buildingId\":12,\"recipeId\":-1,\"position\":[5,5],\"level\":1}");
            Assert.AreEqual(0f, old.crewWear, "an older save has no wear: as new");

            var w = new CrewWorkerSaveData { id = 4, role = "builder", level = 2, postPosKey = -1, buildSite = 60030, buildMode = CrewWear.ModeMaintain };
            var back = JsonUtility.FromJson<CrewWorkerSaveData>(JsonUtility.ToJson(w));
            Assert.AreEqual(CrewWear.ModeMaintain, back.buildMode);
            Assert.AreEqual(60030, back.buildSite);
            var oldWorker = JsonUtility.FromJson<CrewWorkerSaveData>("{\"id\":3,\"role\":\"builder\",\"level\":1,\"postPosKey\":-1}");
            Assert.AreEqual(CrewWear.ModeBuild, oldWorker.buildMode, "an older save's builders Build");
        }

        [Test]
        public void Save_BuildingPlacerRestoresTheSavedCondition_AndANewBuildingGetsNone()
        {
            using var world = new World("CrewWearPlacer");
            var go = new GameObject("placer");
            try
            {
                var placer = go.AddComponent<BuildingPlacer>();
                typeof(BuildingPlacer).GetField("_em", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .SetValue(placer, world.EntityManager);
                var roaster = Building("roaster");
                Assert.IsTrue(placer.PlaceBuilding(2, 2, roaster, null, crewWear: 28f));
                Assert.IsTrue(placer.PlaceBuilding(8, 8, roaster, null));
                Assert.IsTrue(placer.PlaceBuilding(14, 14, roaster, null, buildWork: 12f, crewWear: 40f));

                using var q = world.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<BuildingData>(), ComponentType.ReadOnly<GridPosition>());
                using var all = q.ToEntityArray(Unity.Collections.Allocator.Temp);
                foreach (var e in all)
                {
                    int x = world.EntityManager.GetComponentData<GridPosition>(e).Cell.x;
                    bool has = world.EntityManager.HasComponent<CrewCondition>(e);
                    if (x == 2) { Assert.IsTrue(has); Assert.AreEqual(72f, world.EntityManager.GetComponentData<CrewCondition>(e).Value, 1e-4f); }
                    if (x == 8) Assert.IsFalse(has, "as new: CrewService gives it 100 once it is up");
                    if (x == 14) Assert.IsFalse(has, "a site carries no condition");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                Crew.CrewNavHost.SetFootprint(2, 2, 1, 1, false);
                Crew.CrewNavHost.SetFootprint(8, 8, 1, 1, false);
                Crew.CrewNavHost.SetFootprint(14, 14, 1, 1, false);
            }
        }

        [Test]
        public void ConditionOf_IsAHundredForABuildingWithNone()
        {
            using var world = new World("CrewWearCondition");
            var em = world.EntityManager;
            var plain = em.CreateEntity();
            var worn = em.CreateEntity();
            em.AddComponentData(worn, new CrewCondition { Value = 33f });
            Assert.AreEqual(100f, CrewService.ConditionOf(em, plain));
            Assert.AreEqual(33f, CrewService.ConditionOf(em, worn));
            Assert.AreEqual(100f, CrewService.ConditionOf(em, Entity.Null));
        }

        // ── Data ─────────────────────────────────────────────────────────────

        static GameConfigSO Config()
        {
            var so = UnityEditor.AssetDatabase.LoadAssetAtPath<GameConfigSO>("Assets/Data/settings/game_config.asset");
            Assert.IsNotNull(so, "game config asset");
            return so;
        }

        static ResearchSO Research(string id)
        {
            var so = UnityEditor.AssetDatabase.LoadAssetAtPath<ResearchSO>("Assets/Data/research/" + id + ".asset");
            Assert.IsNotNull(so, id);
            return so;
        }

        [Test]
        public void Data_WearAndMaintainRatesAreInTheConfig()
        {
            Assert.AreEqual(15f, Config().crewWearRate);
            Assert.AreEqual(2f, Config().crewMaintainRate);
            var c = CrewConfig.From(Config());
            Assert.AreEqual(15f, c.WearRate);
            Assert.AreEqual(2f, c.MaintainRate);
            Assert.AreEqual(15f, CrewConfig.Default.WearRate, "and in the built-in defaults");
            Assert.AreEqual(2f, CrewConfig.Default.MaintainRate);
        }

        [Test]
        public void Data_PreventiveMaintenance_CostsPrerequisitesAndEffectsMatchCrewMoney()
        {
            // scripts/crew_money.py MAINTENANCE: step n follows step n-1 and its gate research, costs $5,000 / $8,000 / $20,000 (owner 2026-12-09), no goods,
            // and cuts wear by 0.2 (summing to 0.2 / 0.4 / 0.6).
            var gates = new[] { "base_metals", "electrolysis", "semiconductors" };
            var want = new[] { 5000L, 8000L, 20000L };   // C10b: the owner's prices (2026-12-09)
            for (int i = 0; i < 3; i++)
            {
                var r = Research("preventive_maintenance_" + (i + 1));
                var gate = Research(gates[i]);
                Assert.AreEqual(want[i], r.moneyCost, r.id + " money");
                Assert.Less(r.moneyCost, gate.costBaseCurrency / 100000L, r.id + " costs less than its gate");
                Assert.AreEqual(r.moneyCost * 100000L, r.costBaseCurrency, r.id + " cost_base_currency = money x crew_money_scale");
                Assert.AreEqual(ResearchTrack.Improvement, r.track, r.id);
                Assert.AreEqual("world_engineering", r.world, r.id);
                Assert.IsTrue(r.resetsOnPrestige, r.id + " resets with the run");
                Assert.IsTrue(r.deliveries == null || r.deliveries.Length == 0, r.id + " needs no goods");
                Assert.AreEqual(1, r.effects.Length);
                Assert.AreEqual(ResearchEffectType.CrewWearReduction, r.effects[0].type);
                Assert.AreEqual(0.2f, r.effects[0].value, 1e-6f);
                var pre = r.prerequisites.Select(p => p.id).ToList();
                CollectionAssert.Contains(pre, gates[i]);
                if (i > 0) CollectionAssert.Contains(pre, "preventive_maintenance_" + i);
            }
        }

        [Test]
        public void Data_TheThreeStepsAddUpToTwentyFortySixtyPercent()
        {
            float sum = 0f;
            var got = new List<float>();
            for (int i = 1; i <= 3; i++) { sum += Research("preventive_maintenance_" + i).effects[0].value; got.Add(CrewWear.Reduction(sum)); }
            Assert.AreEqual(0.2f, got[0], 1e-5f);
            Assert.AreEqual(0.4f, got[1], 1e-5f);
            Assert.AreEqual(0.6f, got[2], 1e-5f);
            Assert.AreEqual("Buildings wear 20% slower", ResearchEffectText.Describe(Research("preventive_maintenance_1").effects[0]));
        }
    }
}
