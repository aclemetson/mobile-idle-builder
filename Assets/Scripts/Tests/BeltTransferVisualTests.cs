using System.Collections.Generic;
using NUnit.Framework;
using Unity.Core;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Items flow across tile edges without a jump: ConveyorSystem logs every belt-to-belt hand-off
    /// (<see cref="BeltTransferLog"/>) so ConveyorVisualizer keeps each item's own visual on it, and an item is drawn edge
    /// to edge on its tile, so where it leaves one tile is exactly where it enters the next.
    /// </summary>
    [TestFixture]
    public class BeltTransferVisualTests
    {
        const int East = 1, West = 3;
        const int ItemId = 7;

        World _world;
        EntityManager _em;
        readonly List<BeltTick.Transfer> _log = new();

        [SetUp]
        public void SetUp()
        {
            _world = new World("BeltTransferVisualTest");
            _em    = _world.EntityManager;
            var sim = _world.CreateSystemManaged<SimulationSystemGroup>();
            sim.AddSystemToUpdateList(_world.CreateSystem<ConveyorSystem>());
            TestSystemOrder.Apply(sim, typeof(ConveyorSystem));
            BeltTransferLog.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            if (_world != null && _world.IsCreated) _world.Dispose();
            BeltTransferLog.Clear();
            BeltIntakeLog.Clear();
            BeltOutflowLog.Clear();
        }

        void Tick(float dt)
        {
            _world.SetTime(new TimeData(elapsedTime: 0, deltaTime: dt));
            _world.Update();
            BeltTransferLog.Drain(_log);
        }

        /// <summary>Two East-running tiles at x = 0 and x = 1; the second is a tail with nothing to deliver into.</summary>
        (Entity first, Entity second) TwoTiles()
        {
            var first  = _em.CreateEntity();
            var second = _em.CreateEntity();
            _em.AddComponentData(first, new ConveyorSegmentData
            {
                Cell = new int2(0, 0), EntryDir = East, ExitDir = East, TransportTime = 1f,
                NextSegment = second, IsChainHead = true,
            });
            _em.AddComponentData(second, new ConveyorSegmentData
            {
                Cell = new int2(1, 0), EntryDir = East, ExitDir = East, TransportTime = 1f, PrevSegment = first,
            });
            _em.AddBuffer<ConveyorItem>(first);
            _em.AddBuffer<ConveyorItem>(second);
            return (first, second);
        }

        // ── ECS: what gets logged ─────────────────────────────────────────────

        [Test]
        public void ItemCrossingATileEdge_LogsOneTransferToTheNextTilesRear()
        {
            var (first, second) = TwoTiles();
            ConveyorItems.Add(_em, first, ItemId, 0.98f);

            Tick(0.05f);

            Assert.AreEqual(1, _log.Count, "one hand-off");
            Assert.AreEqual(first, _log[0].From);
            Assert.AreEqual(second, _log[0].To);
            Assert.AreEqual(0, _log[0].ToIndex, "the only item on the next tile");
            Assert.AreEqual(ItemId, _log[0].ItemID);
            Assert.AreEqual(0, _em.GetBuffer<ConveyorItem>(first).Length);
            Assert.AreEqual(1, _em.GetBuffer<ConveyorItem>(second).Length);
        }

        [Test]
        public void ItemStillOnItsTile_LogsNothing()
        {
            var (first, _) = TwoTiles();
            ConveyorItems.Add(_em, first, ItemId, 0.2f);

            Tick(0.05f);

            Assert.AreEqual(0, _log.Count);
        }

        // ── Visual side ───────────────────────────────────────────────────────

        [Test]
        public void TakeFront_ReturnsTheLeadersVisual_AndMovesTheRestUp()
        {
            var seg   = new Entity { Index = 3, Version = 1 };
            var other = new Entity { Index = 4, Version = 1 };
            var visuals = new Dictionary<(Entity, int), string>
            {
                [(seg, 0)] = "lead", [(seg, 1)] = "second", [(seg, 2)] = "third", [(other, 0)] = "x",
            };
            var ids = new Dictionary<(Entity, int), int> { [(seg, 0)] = 7, [(seg, 1)] = 8, [(seg, 2)] = 9, [(other, 0)] = 1 };

            var (value, id) = ConveyorVisualizer.TakeFront(visuals, ids, seg);

            Assert.AreEqual("lead", value, "the item that moved keeps its own visual");
            Assert.AreEqual(7, id);
            Assert.AreEqual("second", visuals[(seg, 0)], "the item behind keeps its own visual too");
            Assert.AreEqual("third", visuals[(seg, 1)]);
            Assert.IsFalse(visuals.ContainsKey((seg, 2)));
            Assert.AreEqual(8, ids[(seg, 0)]);
            Assert.AreEqual(9, ids[(seg, 1)]);
            Assert.AreEqual("x", visuals[(other, 0)], "other tiles are untouched");
        }

        [Test]
        public void TakeFront_OnATileWithNothingShown_ReturnsNothing()
        {
            var seg = new Entity { Index = 3, Version = 1 };
            var (value, id) = ConveyorVisualizer.TakeFront(new Dictionary<(Entity, int), string>(),
                                                           new Dictionary<(Entity, int), int>(), seg);
            Assert.IsNull(value);
            Assert.AreEqual(-1, id);
        }

        [TestCase(West, East)]   // straight
        [TestCase(West, 0)]      // a corner (in from the West, out to the North)
        public void ItemIsDrawnAtTheSamePointWhereItLeavesOneTileAndEntersTheNext(int inEdge, int exitDir)
        {
            const float cs = 1.5f;
            Vector3 exitPoint = ConveyorFlowMeshBuilder.CenterlinePoint(cs, inEdge, exitDir, ConveyorVisualizer.BeltDrawT(1f));
            // The next tile sits one cell along exitDir; the item enters it through the edge facing back at this tile.
            Vector3 next      = ConveyorFlowMeshBuilder.Dir(exitDir) * cs;
            int     nextIn    = (exitDir + 2) % 4;
            Vector3 entry     = next + ConveyorFlowMeshBuilder.CenterlinePoint(cs, nextIn, exitDir, ConveyorVisualizer.BeltDrawT(0f));

            Assert.That(Vector3.Distance(exitPoint, entry), Is.LessThan(1e-4f),
                        $"no jump at the tile edge: left at {exitPoint}, entered at {entry}");
        }
    }
}
