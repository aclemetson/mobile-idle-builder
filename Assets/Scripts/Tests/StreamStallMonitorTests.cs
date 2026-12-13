using System.Collections.Generic;
using NUnit.Framework;
using Unity.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace MobileIdleBuilder.Tests
{
    /// <summary>Stream stall diagnostics (#784): <see cref="StallTracker"/> and the <see cref="StreamStallMonitor"/> report.</summary>
    public class StreamStallMonitorTests
    {
        const int North = 0, East = 1;

        // ── StallTracker ──────────────────────────────────────────────────────

        [Test]
        public void Tracker_StillItem_StallsAfterTheThreshold()
        {
            var t = new StallTracker(10f);
            var e = new Entity { Index = 1, Version = 1 };
            // The first sighting only sets the baseline (0 s still); each later one adds the time since the last.
            for (int i = 0; i < 10; i++) Assert.IsFalse(t.Observe(e, 5, 3, 0.5f, 1f), $"{i} s still");
            Assert.IsTrue(t.Observe(e, 5, 3, 0.5f, 1f), "10 s still");
            Assert.IsTrue(t.MarkReported(e), "reported once");
            Assert.IsFalse(t.MarkReported(e), "not again while it lasts");
        }

        [Test]
        public void Tracker_MovingOrChangedItem_StartsOver_AndAReportedStallClears()
        {
            var t = new StallTracker(2f);
            var e = new Entity { Index = 1, Version = 1 };
            t.Observe(e, 5, 3, 0.5f, 1f);
            t.Observe(e, 5, 3, 0.5f, 1f);
            Assert.IsTrue(t.Observe(e, 5, 3, 0.5f, 1f));
            t.MarkReported(e);

            Assert.IsFalse(t.Observe(e, 5, 3, 0.6f, 1f), "it moved");
            CollectionAssert.AreEqual(new[] { e }, t.TakeCleared());
            Assert.IsFalse(t.Observe(e, 6, 1, 0.6f, 5f), "a different item is a fresh start");
            Assert.IsEmpty(t.TakeCleared(), "the cleared note is given once");
        }

        [Test]
        public void Tracker_ForgetsGoneSegments_ReturningReportedOnes()
        {
            var t = new StallTracker(1f);
            var a = new Entity { Index = 1, Version = 1 };
            var b = new Entity { Index = 2, Version = 1 };
            t.Observe(a, 5, 1, 0.5f, 1f); t.MarkReported(a);
            t.Observe(b, 5, 1, 0.5f, 1f);
            var reported = t.Forget(new HashSet<Entity>());
            CollectionAssert.AreEqual(new[] { a }, reported);
            Assert.AreEqual(0f, t.StalledFor(b));
        }

        // ── Monitor ───────────────────────────────────────────────────────────

        World _world;
        EntityManager _em;
        readonly List<string> _reports = new();

        [SetUp]
        public void SetUp()
        {
            StreamStallMonitor.WriteToFile = false;
            StreamStallMonitor.Reported += _reports.Add;
            _world = new World("StreamStallTest");
            _em    = _world.EntityManager;
            var sim = _world.CreateSystemManaged<SimulationSystemGroup>();
            sim.AddSystemToUpdateList(_world.CreateSystemManaged<StreamStallMonitor>());
            TestSystemOrder.Apply(sim, typeof(StreamStallMonitor));
        }

        [TearDown]
        public void TearDown()
        {
            StreamStallMonitor.Reported -= _reports.Add;
            StreamStallMonitor.WriteToFile = true;
            _reports.Clear();
            if (_world != null && _world.IsCreated) _world.Dispose();
        }

        void Tick(int seconds)
        {
            for (int i = 0; i < seconds; i++)
            {
                _world.SetTime(new TimeData(elapsedTime: i, deltaTime: 1f));
                _world.Update();
            }
        }

        Entity Segment(int x, Entity next)
        {
            var e = _em.CreateEntity();
            _em.AddComponentData(e, new ConveyorSegmentData
            {
                Cell = new int2(x, 0), EntryDir = East, ExitDir = East, TransportTime = 1f, NextSegment = next,
            });
            _em.AddComponentData(e, new StreamSegment { Flow = 4f, HasSource = 1 });
            _em.AddBuffer<ConveyorItem>(e);
            return e;
        }

        // A bank building above (x, 0) whose recipe needs item 5 and holds 3 of a 4 input.
        void Bank(int x)
        {
            var e = _em.CreateEntity();
            _em.AddComponentData(e, new BuildingData { IsActive = true, BuildingType = 777 });
            _em.AddBuffer<PlacedPortData>(e).Add(new PlacedPortData { PortType = (int)PortType.Input, CellX = x, CellY = 1, Facing = North });
            SlotBufferUtils.AddToInputBuffer(_em.AddBuffer<BuildingInputSlot>(e), 5, 3);
            _em.AddComponentData(e, new BuildingInventoryConfig { InputCapacity = 4, OutputCapacity = 10 });
            _em.AddComponentData(e, new RecipeProcessData { RecipeID = 1 });
            _em.AddBuffer<RecipeInputSlot>(e).Add(new RecipeInputSlot { ItemID = 5, Quantity = 2 });
        }

        [Test]
        public void AStackStandingStill_IsReportedOnce_WithTheBuildingBesideIt()
        {
            var seg = Segment(0, Entity.Null);
            Bank(0);
            _em.GetBuffer<ConveyorItem>(seg).Add(new ConveyorItem { ItemID = 5, Progress = 0.4f, Stack = 3 });

            Tick(9);
            Assert.IsEmpty(_reports, "not yet: under the threshold");
            Tick(10);

            Assert.AreEqual(1, _reports.Count, "one report per stall");
            StringAssert.Contains("x3", _reports[0]);
            StringAssert.Contains("holds 3/4 of it (stack fits: NO)", _reports[0]);
            StringAssert.Contains("uses it", _reports[0]);
        }

        [Test]
        public void OnlyTheHeadOfAJam_IsReported()
        {
            var tail = Segment(1, Entity.Null);
            var head = Segment(0, tail);
            _em.GetBuffer<ConveyorItem>(tail).Add(new ConveyorItem { ItemID = 5, Progress = 0.9f });
            _em.GetBuffer<ConveyorItem>(head).Add(new ConveyorItem { ItemID = 6, Progress = 0.9f });

            Tick(12);

            Assert.AreEqual(1, _reports.Count);
            StringAssert.Contains("at (1,0)", _reports[0], "the tile the jam starts at, not the queue behind it");
        }

        [Test]
        public void AMovingItem_IsNeverReported()
        {
            var seg = Segment(0, Entity.Null);
            for (int i = 0; i < 20; i++)
            {
                var items = _em.GetBuffer<ConveyorItem>(seg);
                items.Clear();
                items.Add(new ConveyorItem { ItemID = 5, Progress = (i % 10) / 10f });
                Tick(1);
            }
            Assert.IsEmpty(_reports);
        }
    }
}
