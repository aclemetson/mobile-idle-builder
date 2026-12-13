using System.Collections.Generic;
using NUnit.Framework;
using Unity.Core;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Items going into buildings (intake effects): ConveyorSystem logs every item a building takes
    /// (<see cref="BeltIntakeLog"/>) with the slot it left, ConveyorVisualizer moves the visuals behind it up a slot,
    /// and the Demon counts items riding its feeds against its burns.
    /// </summary>
    [TestFixture]
    public class ItemIntakeTests
    {
        const int North = 0, East = 1, South = 2;
        const int ItemId = 7;

        World _world;
        EntityManager _em;
        readonly List<BeltTick.Intake> _log = new();

        [SetUp]
        public void SetUp()
        {
            _world = new World("ItemIntakeTest");
            _em    = _world.EntityManager;
            var sim = _world.CreateSystemManaged<SimulationSystemGroup>();
            sim.AddSystemToUpdateList(_world.CreateSystem<StreamFlowSystem>());
            sim.AddSystemToUpdateList(_world.CreateSystem<ConveyorSystem>());
            TestSystemOrder.Apply(sim, typeof(StreamFlowSystem), typeof(ConveyorSystem));
            BeltIntakeLog.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            if (_world != null && _world.IsCreated) _world.Dispose();
            BeltIntakeLog.Clear();
            BeltOutflowLog.Clear();
        }

        void Tick(float dt = 1f)
        {
            _world.SetTime(new TimeData(elapsedTime: 0, deltaTime: dt));
            _world.Update();
            BeltIntakeLog.Drain(_log);
        }

        Entity Building(int2 cell, int inputFacing, int capacity = 10)
        {
            var e = _em.CreateEntity();
            _em.AddComponentData(e, new BuildingData { IsActive = true, ProductionSpeed = 1f });
            _em.AddComponentData(e, new GridPosition { Cell = cell });
            _em.AddBuffer<PlacedPortData>(e).Add(new PlacedPortData
                { PortType = (int)PortType.Input, CellX = cell.x, CellY = cell.y, Facing = inputFacing });
            _em.AddBuffer<BuildingInputSlot>(e);
            _em.AddBuffer<BuildingOutputSlot>(e);
            _em.AddComponentData(e, new BuildingInventoryConfig { OutputCapacity = 10, InputCapacity = capacity });
            return e;
        }

        Entity Tail(int2 cell, int exitDir, int itemId)
        {
            var e = _em.CreateEntity();
            _em.AddComponentData(e, new ConveyorSegmentData
            {
                Cell = cell, EntryDir = exitDir, ExitDir = exitDir, TransportTime = 1f, IsChainHead = true,
            });
            ConveyorItems.Add(_em, e, itemId, 1f);
            return e;
        }

        // ── ECS: what gets logged ─────────────────────────────────────────────

        [Test]
        public void TailDeposit_LogsOneDeliveryFromSlotZero()
        {
            var building = Building(new int2(1, 0), East);
            var tail     = Tail(new int2(0, 0), East, ItemId);

            Tick();

            Assert.AreEqual(1, _log.Count);
            var it = _log[0];
            Assert.AreEqual(tail, it.Segment);
            Assert.AreEqual(building, it.Building);
            Assert.AreEqual(0, it.Index);
            Assert.AreEqual(ItemId, it.ItemID);
            Assert.AreEqual(new int2(0, 0), it.Cell);
            Assert.AreEqual(East, it.Dir, "toward the building");
            Assert.AreEqual(BeltIntakeLog.Deliver, it.Kind);
        }

        [Test]
        public void ItemWaitingAtAFullInput_LogsNothing()
        {
            var building = Building(new int2(1, 0), East, capacity: 1);
            SlotBufferUtils.AddToInputBuffer(_em.GetBuffer<BuildingInputSlot>(building), ItemId, 1);
            Tail(new int2(0, 0), North, ItemId);

            Tick();

            Assert.AreEqual(0, _log.Count, "the item stays on the belt");
        }

        [Test]
        public void SurplusSoldAtAFullInput_LogsASale()
        {
            const int up = 1, down = 2;
            var building = Building(new int2(1, 0), East, capacity: 30);
            _em.AddComponentData(building, new RecipeProcessData { RecipeID = 4, CraftTime = 1f });
            var inputs = _em.AddBuffer<RecipeInputSlot>(building);
            inputs.Add(new RecipeInputSlot { ItemID = up,   Quantity = 2 });
            inputs.Add(new RecipeInputSlot { ItemID = down, Quantity = 1 });
            SlotBufferUtils.AddToInputBuffer(_em.GetBuffer<BuildingInputSlot>(building), down, 30);
            var progress = _em.CreateEntity();
            _em.AddComponentData(progress, new PlayerProgressData { BaseCurrency = 100 });
            Tail(new int2(0, 0), East, down);

            Tick();

            Assert.AreEqual(1, _log.Count);
            Assert.AreEqual(BeltIntakeLog.Sold, _log[0].Kind);
            Assert.AreEqual(building, _log[0].Building, "it still went into that building");
        }

        [Test]
        public void StreamBankPickup_LogsTheSlotTheItemLeft()
        {
            // Spring at (0,1) pouring South onto a stream along y = 0; a bank building at (1,1) takes item 5.
            var spring = _em.CreateEntity();
            _em.AddComponentData(spring, new BuildingData { IsActive = true, ProductionSpeed = 1f });
            _em.AddComponentData(spring, new GridPosition { Cell = new int2(0, 1) });
            _em.AddComponentData(spring, new StreamSource { Flow = 10f });
            _em.AddBuffer<PlacedPortData>(spring).Add(new PlacedPortData { PortType = (int)PortType.Output, CellX = 0, CellY = 1, Facing = South });
            _em.AddBuffer<BuildingOutputSlot>(spring);

            var segs = new Entity[4];
            for (int x = 0; x < segs.Length; x++)
            {
                segs[x] = _em.CreateEntity();
                _em.AddComponentData(segs[x], new GridPosition { Cell = new int2(x, 0) });
                _em.AddComponentData(segs[x], new StreamSegment());
                _em.AddBuffer<ConveyorItem>(segs[x]);
            }
            for (int x = 0; x < segs.Length; x++)
                _em.AddComponentData(segs[x], new ConveyorSegmentData
                {
                    Cell = new int2(x, 0), EntryDir = East, ExitDir = East, TransportTime = 1f,
                    NextSegment = x + 1 < segs.Length ? segs[x + 1] : Entity.Null,
                    PrevSegment = x > 0 ? segs[x - 1] : Entity.Null,
                    IsChainHead = x == 0,
                });

            var bank = _em.CreateEntity();
            _em.AddComponentData(bank, new BuildingData { IsActive = true, ProductionSpeed = 1f });
            _em.AddComponentData(bank, new GridPosition { Cell = new int2(1, 1) });
            _em.AddBuffer<PlacedPortData>(bank).Add(new PlacedPortData { PortType = (int)PortType.Input, CellX = 1, CellY = 1, Facing = North });
            _em.AddBuffer<BuildingInputSlot>(bank);
            _em.AddBuffer<BuildingOutputSlot>(bank);
            _em.AddComponentData(bank, new BuildingInventoryConfig { InputCapacity = 10, OutputCapacity = 10 });
            _em.AddComponentData(bank, new StreamConsumer { Draw = 3f });
            _em.AddComponentData(bank, new StreamStatus());
            _em.AddComponentData(bank, new RecipeProcessData { RecipeID = 1 });
            _em.AddBuffer<RecipeInputSlot>(bank).Add(new RecipeInputSlot { ItemID = 5, Quantity = 2 });

            ConveyorItems.Add(_em, segs[1], 9, 0.8f);   // unused: floats past
            ConveyorItems.Add(_em, segs[1], 5, 0.2f);   // used: taken from behind it, slot 1

            Tick(0.02f);

            Assert.AreEqual(1, _log.Count);
            Assert.AreEqual(segs[1], _log[0].Segment);
            Assert.AreEqual(1, _log[0].Index, "taken from the second slot, not the front");
            Assert.AreEqual(5, _log[0].ItemID);
            Assert.AreEqual(bank, _log[0].Building);
            Assert.AreEqual(North, _log[0].Dir, "the bank is North of the stream tile");
        }

        // ── ECS: outgoing (the reverse) ──────────────────────────────────────

        readonly List<BeltTick.Emission> _out = new();

        [Test]
        public void BuildingFeedingABeltHead_LogsAnEmission()
        {
            var building = _em.CreateEntity();
            _em.AddComponentData(building, new BuildingData { IsActive = true, ProductionSpeed = 1f });
            _em.AddComponentData(building, new GridPosition { Cell = new int2(0, 0) });
            _em.AddBuffer<PlacedPortData>(building).Add(new PlacedPortData
                { PortType = (int)PortType.Output, CellX = 0, CellY = 0, Facing = East });
            _em.AddBuffer<BuildingInputSlot>(building);
            SlotBufferUtils.AddToOutputBuffer(_em.AddBuffer<BuildingOutputSlot>(building), ItemId, 1);
            _em.AddComponentData(building, new BuildingInventoryConfig { OutputCapacity = 10, InputCapacity = 10 });

            var head = _em.CreateEntity();
            _em.AddComponentData(head, new ConveyorSegmentData
            {
                Cell = new int2(1, 0), EntryDir = East, ExitDir = East, TransportTime = 1f, IsChainHead = true,
            });
            _em.AddBuffer<ConveyorItem>(head);
            BeltOutflowLog.Clear();

            Tick(0.02f);
            BeltOutflowLog.Drain(_out);

            Assert.AreEqual(1, _out.Count);
            Assert.AreEqual(head, _out[0].Segment);
            Assert.AreEqual(building, _out[0].Building);
            Assert.AreEqual(ItemId, _out[0].ItemID);
            Assert.AreEqual(0, _out[0].Index);
            Assert.AreEqual(new int2(1, 0), _out[0].Cell);
            Assert.AreEqual(3, _out[0].Dir, "from the belt tile back toward the building (West)");
        }

        [Test]
        public void ShiftSlotsUp_FreesTheSlotForAnInsert()
        {
            var seg   = new Entity { Index = 3, Version = 1 };
            var other = new Entity { Index = 4, Version = 1 };
            var map = new Dictionary<(Entity, int), string>
            {
                [(seg, 0)] = "a", [(seg, 1)] = "b", [(seg, 2)] = "c", [(other, 1)] = "x",
            };

            ConveyorVisualizer.ShiftSlotsUp(map, seg, 1);

            Assert.AreEqual("a", map[(seg, 0)]);
            Assert.IsFalse(map.ContainsKey((seg, 1)), "free for the new item");
            Assert.AreEqual("b", map[(seg, 2)]);
            Assert.AreEqual("c", map[(seg, 3)]);
            Assert.AreEqual("x", map[(other, 1)], "other tiles are untouched");
        }

        [Test]
        public void OutgoingTween_IsTheIntakeBackwards()
        {
            Assert.AreEqual(0f, ItemIntakeAnimator.Grow(0f), 1e-6f, "nothing at the centre");
            Assert.AreEqual(1f, ItemIntakeAnimator.Grow(1f), 1e-6f, "whole on the belt");
            Assert.AreEqual(0f, ItemIntakeAnimator.EmergeTravel(0f), 1e-6f);
            Assert.AreEqual(1f, ItemIntakeAnimator.EmergeTravel(1f), 1e-6f);
            for (float t = 0f; t <= 1f; t += 0.125f)
            {
                Assert.AreEqual(ItemIntakeAnimator.Shrink(1f - t), ItemIntakeAnimator.Grow(t), 1e-6f);
                Assert.AreEqual(1f - ItemIntakeAnimator.Travel(1f - t), ItemIntakeAnimator.EmergeTravel(t), 1e-6f);
            }
            Assert.Greater(ItemIntakeAnimator.EmergeTravel(0.5f), 0.5f, "fast out of the building, easing onto the belt");
        }

        // ── Visual side: pure helpers ─────────────────────────────────────────

        [Test]
        public void ShiftSlotsDown_MovesTheSlotsBehindUpOne()
        {
            var seg   = new Entity { Index = 3, Version = 1 };
            var other = new Entity { Index = 4, Version = 1 };
            var map = new Dictionary<(Entity, int), string>
            {
                [(seg, 0)] = "a", [(seg, 2)] = "c", [(seg, 3)] = "d", [(other, 2)] = "x",
            };
            // Slot 1 ("b") left; its key was already removed by the caller.

            ConveyorVisualizer.ShiftSlotsDown(map, seg, 1);

            Assert.AreEqual("a", map[(seg, 0)]);
            Assert.AreEqual("c", map[(seg, 1)]);
            Assert.AreEqual("d", map[(seg, 2)]);
            Assert.IsFalse(map.ContainsKey((seg, 3)));
            Assert.AreEqual("x", map[(other, 2)], "other tiles are untouched");
        }

        [Test]
        public void IntakeTween_StartsWholeAtTheBelt_EndsGoneAtTheCentre()
        {
            Assert.AreEqual(0f, ItemIntakeAnimator.Travel(0f), 1e-6f);
            Assert.AreEqual(1f, ItemIntakeAnimator.Travel(1f), 1e-6f);
            Assert.AreEqual(1f, ItemIntakeAnimator.Shrink(0f), 1e-6f);
            Assert.AreEqual(0f, ItemIntakeAnimator.Shrink(1f), 1e-6f);
            Assert.Greater(ItemIntakeAnimator.Shrink(0.5f), 0.5f, "still readable halfway");
            Assert.Less(ItemIntakeAnimator.Travel(0.5f), 0.5f, "drawn in: slow first, fast at the end");
        }

        [Test]
        public void OnlyIntakesInView_AreAnimated()
        {
            // A camera at the origin looking down +Z, 60 degree view (matrix only: no camera or graphics device needed).
            var viewProj = Matrix4x4.Perspective(60f, 1f, 0.1f, 100f) * Matrix4x4.Scale(new Vector3(1f, 1f, -1f));
            var frustum = GeometryUtility.CalculateFrustumPlanes(viewProj);

            Assert.IsTrue(ItemIntakeAnimator.PathVisible(frustum, new Vector3(0f, 0f, 10f), new Vector3(1f, 0f, 10f), 0.5f));
            Assert.IsFalse(ItemIntakeAnimator.PathVisible(frustum, new Vector3(40f, 0f, 10f), new Vector3(41f, 0f, 10f), 0.5f),
                "well off to the side");
            Assert.IsFalse(ItemIntakeAnimator.PathVisible(frustum, new Vector3(0f, 0f, -10f), new Vector3(1f, 0f, -10f), 0.5f),
                "behind the camera");
            Assert.IsTrue(ItemIntakeAnimator.PathVisible(frustum, new Vector3(6.2f, 0f, 10f), new Vector3(7f, 0f, 10f), 1f),
                "just past the edge, but its padding (trail, sparks) reaches into view");
        }

        [Test]
        public void BuildingCentre_IsTheFootprintCentre()
        {
            Assert.AreEqual(new Vector3(2f, 0f, 3f), BuildingCentre.Of(new int2(2, 3), 1, 1, 1f));
            Assert.AreEqual(new Vector3(3f, 0f, 4f), BuildingCentre.Of(new int2(2, 3), 3, 3, 1f));
            Assert.AreEqual(new Vector3(5f, 0f, 3f), BuildingCentre.Of(new int2(2, 1), 2, 2, 2f));
        }

        // ── Demon: carried items vs burns ─────────────────────────────────────

        [Test]
        public void Demon_BurnOfACarriedItem_RaisesNoGateOrb_SameFrame()
        {
            int held = 0, carried = 1;
            Assert.AreEqual(0, EntropySinkStructure.MatchBurns(ref held, ref carried, 1));
            Assert.AreEqual(0, EntropySinkStructure.MatchBurns(ref held, ref carried, 0));
            Assert.AreEqual(0, carried);
        }

        [Test]
        public void Demon_BurnSeenBeforeItsIntake_IsMatchedNextFrame()
        {
            int held = 0, carried = 0;
            Assert.AreEqual(0, EntropySinkStructure.MatchBurns(ref held, ref carried, 1), "held a frame");
            carried = 1;   // the intake is processed later that frame
            Assert.AreEqual(0, EntropySinkStructure.MatchBurns(ref held, ref carried, 0));
            Assert.AreEqual(0, held);
            Assert.AreEqual(0, carried);
        }

        [Test]
        public void Demon_HandDeposit_RaisesAnOrbAfterOneFrame()
        {
            int held = 0, carried = 0;
            Assert.AreEqual(0, EntropySinkStructure.MatchBurns(ref held, ref carried, 3));
            Assert.AreEqual(3, EntropySinkStructure.MatchBurns(ref held, ref carried, 0));
        }
    }
}
