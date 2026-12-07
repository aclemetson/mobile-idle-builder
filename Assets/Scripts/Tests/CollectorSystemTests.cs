using NUnit.Framework;
using Unity.Core;
using Unity.Entities;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Edit Mode ECS tests for CollectorSystem.
    ///
    /// Collector buildings produce items autonomously at a fixed rate (OutputRate items/sec)
    /// into their BuildingOutputSlot. The timer remainder is preserved across frames so
    /// fractional intervals don't lose time.
    /// </summary>
    [TestFixture]
    public class CollectorSystemTests
    {
        private World         _world;
        private EntityManager _em;
        private Entity        _buildingEntity;

        private const int OutputItemId = 3;

        [SetUp]
        public void SetUp()
        {
            _world = new World("CollectorTest");
            _em    = _world.EntityManager;

            var simGroup = _world.CreateSystemManaged<SimulationSystemGroup>();
            simGroup.AddSystemToUpdateList(_world.CreateSystem<CollectorSystem>());
            simGroup.SortSystems();

            _buildingEntity = _em.CreateEntity();
            _em.AddComponentData(_buildingEntity, new CollectorData { OutputRate = 1f, Timer = 0f });
            _em.AddComponentData(_buildingEntity, new BuildingData  { IsActive = true });
            var recipeOut = _em.AddBuffer<RecipeOutputSlot>(_buildingEntity);
            recipeOut.Add(new RecipeOutputSlot { ItemID = OutputItemId, Quantity = 1 });
            _em.AddBuffer<BuildingOutputSlot>(_buildingEntity);
            _em.AddComponentData(_buildingEntity, new BuildingInventoryConfig { OutputCapacity = 20 });
        }

        [TearDown]
        public void TearDown()
        {
            if (_world.IsCreated) _world.Dispose();
        }

        private void Tick(float deltaTime)
        {
            _world.SetTime(new TimeData(elapsedTime: 0, deltaTime: deltaTime));
            _world.Update();
        }

        private int OutputCount() =>
            SlotBufferUtils.CountInOutputBuffer(_em.GetBuffer<BuildingOutputSlot>(_buildingEntity), OutputItemId);

        // ── Guard conditions ─────────────────────────────────────────────────

        [Test]
        public void WhenBuildingInactive_NothingProduced()
        {
            _em.SetComponentData(_buildingEntity, new BuildingData { IsActive = false });

            Tick(deltaTime: 10f); // way past interval

            Assert.AreEqual(0, OutputCount(), "Inactive building must produce nothing");
        }

        [Test]
        public void SwitchedOff_HarvestsNothing_AndKeepsItsTimer()   // #827
        {
            _em.SetComponentData(_buildingEntity, new CollectorData { OutputRate = 1f, Timer = 0.6f });
            _em.AddComponent<InputOff>(_buildingEntity);

            Tick(deltaTime: 10f);

            Assert.AreEqual(0, OutputCount(), "an off harvester harvests nothing");
            Assert.AreEqual(0.6f, _em.GetComponentData<CollectorData>(_buildingEntity).Timer, 1e-4f, "its timer holds");

            _em.RemoveComponent<InputOff>(_buildingEntity);
            Tick(deltaTime: 0.5f);   // 0.6 + 0.5 passes the 1 s interval
            Assert.AreEqual(1, OutputCount(), "back on, it carries on from where it stopped");
        }

        [Test]
        public void WhenNoRecipeOutputSlots_NothingProduced()
        {
            // Replace the buffer with an empty one
            _em.GetBuffer<RecipeOutputSlot>(_buildingEntity).Clear();

            Tick(deltaTime: 10f);

            Assert.AreEqual(0, OutputCount(), "Building with no RecipeOutputSlots must produce nothing");
        }

        // ── Rate-based production ────────────────────────────────────────────

        [Test]
        public void AtOutputRate2_ProducesOneItemEvery0p5Seconds()
        {
            _em.SetComponentData(_buildingEntity, new CollectorData { OutputRate = 2f, Timer = 0f });

            Tick(deltaTime: 0.5f); // exactly one interval

            Assert.AreEqual(1, OutputCount(), "OutputRate=2 should produce 1 item after 0.5s");
        }

        [Test]
        public void BelowInterval_NothingProduced()
        {
            _em.SetComponentData(_buildingEntity, new CollectorData { OutputRate = 2f, Timer = 0f });

            Tick(deltaTime: 0.4f); // 0.4 < 0.5 interval

            Assert.AreEqual(0, OutputCount(), "Tick below interval must not produce an item");
        }

        [Test]
        public void TimerRemainder_PreservedAcrossFrames()
        {
            // OutputRate=2 → interval=0.5s; two ticks of 0.3s each = 0.6s total = 1 item
            _em.SetComponentData(_buildingEntity, new CollectorData { OutputRate = 2f, Timer = 0f });

            Tick(deltaTime: 0.3f);
            Tick(deltaTime: 0.3f);

            Assert.AreEqual(1, OutputCount(),
                "Remainder must be preserved: 0.3+0.3=0.6 > 0.5 interval → exactly 1 item");
        }

        // ── Speed burst: FactoryClock ────────────────────────────────────────

        [Test]
        public void FactoryClockAt2_HalfTheTimeMakesAnItem()
        {
            _em.CreateSingleton(new FactoryClock { Rate = 2f });

            Tick(deltaTime: 0.5f); // OutputRate=1 → 1 s interval; the 2x clock covers it in 0.5 s

            Assert.AreEqual(1, OutputCount(), "A 2x factory clock must make a 1 s harvest in 0.5 s");
        }

        [Test]
        public void FactoryClockAt1_IsNormalSpeed()
        {
            _em.CreateSingleton(new FactoryClock { Rate = 1f });

            Tick(deltaTime: 0.5f);

            Assert.AreEqual(0, OutputCount());
        }

        // ── Manager OutputQuantity bonus ──────────────────────────────────────

        [Test]
        public void WithOutputQuantityManager_DepositsMultipliedAmountPerInterval()
        {
            // 3x OutputQuantity manager baked onto the collector.
            _em.AddComponentData(_buildingEntity, new ManagerAssignmentData
            {
                ManagerIndex = 0, PreBonusSpeed = 0f, AppliedOutputMult = 3f, AppliedPowerMult = 1f
            });

            Tick(deltaTime: 1f); // OutputRate=1 → one interval

            Assert.AreEqual(3, OutputCount(),
                "OutputQuantity 3x manager must deposit 3 items per collector interval");
        }

        // ── Power (Nucleon Harvester, Deuterium Extractor) ───────────────────

        [Test]
        public void PoweredCollector_OutOfGeneratorRange_MakesNothing()
        {
            _em.AddComponentData(_buildingEntity, new PowerStatus { IsConnected = 0, ThrottleRatio = 0f });

            Tick(deltaTime: 10f);

            Assert.AreEqual(0, OutputCount(), "An unpowered collector must stall like an unpowered crafter");
        }

        [Test]
        public void PoweredCollector_InBrownout_RunsAtTheThrottle()
        {
            _em.AddComponentData(_buildingEntity, new PowerStatus { IsConnected = 1, ThrottleRatio = 0.5f });

            Tick(deltaTime: 1f);
            Assert.AreEqual(0, OutputCount(), "At 50% power a 1 s harvest takes 2 s");
            Tick(deltaTime: 1f);
            Assert.AreEqual(1, OutputCount());
        }

        [Test]
        public void PoweredCollector_FullyPowered_RunsAtFullSpeed()
        {
            _em.AddComponentData(_buildingEntity, new PowerStatus { IsConnected = 1, ThrottleRatio = 1f });

            Tick(deltaTime: 1f);

            Assert.AreEqual(1, OutputCount());
        }

        // ── Output capacity ──────────────────────────────────────────────────

        [Test]
        public void WhenOutputAtCapacity_ItemNotAdded()
        {
            var config  = _em.GetComponentData<BuildingInventoryConfig>(_buildingEntity);
            var outBuf  = _em.GetBuffer<BuildingOutputSlot>(_buildingEntity);
            outBuf.Add(new BuildingOutputSlot { ItemID = OutputItemId, Quantity = config.OutputCapacity });

            Tick(deltaTime: 10f);

            Assert.AreEqual(config.OutputCapacity,
                SlotBufferUtils.TotalInOutputBuffer(outBuf),
                "Full output buffer must not overflow");
        }
    
        // ── Prestige shop multipliers ─────────────────────────────────────────

        private void AddPrestige(float speed, float output)
        {
            var player = _em.CreateEntity();
            _em.AddComponentData(player, new PrestigeData { SpeedMultiplier = speed, OutputMultiplier = output });
        }

        [Test]
        public void PrestigeSpeed_HarvestsFaster()
        {
            // OutputRate 1 -> 1 s interval; at 2x speed 0.5 s of real time is a full interval.
            AddPrestige(speed: 2f, output: 1f);
            Tick(deltaTime: 0.5f);
            Assert.AreEqual(1, OutputCount(), "Speed bonuses lift harvesters too, as in the idle model");
        }

        [Test]
        public void PrestigeOutput_FractionCarriesBetweenIntervals()
        {
            AddPrestige(speed: 1f, output: 1.25f);
            for (int i = 0; i < 4; i++) Tick(deltaTime: 1f);
            Assert.AreEqual(5, OutputCount(), "4 intervals x 1.25 = 5 items");
        }
    }
}
