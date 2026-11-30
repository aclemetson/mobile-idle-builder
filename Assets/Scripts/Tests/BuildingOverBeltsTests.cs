using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// #648: a building can be placed over belts. Which tiles still block it, the banner, and that what is left of
    /// a belt after the tiles under a footprint go is still a valid chain (middle, head, tail, overpass, split).
    /// The ghost tint and the placement itself are checked in the Editor.
    /// </summary>
    public class BuildingOverBeltsTests
    {
        // ---- Placement rule ------------------------------------------------------------------------------------

        [TestCase(false, false, false, false, TestName = "EmptyTile_Free")]
        [TestCase(true,  true,  false, false, TestName = "BeltTile_Replaced")]
        [TestCase(true,  false, false, true,  TestName = "BuildingTile_Blocks")]
        [TestCase(false, false, true,  true,  TestName = "UnderAnOverpass_Blocks")]
        [TestCase(true,  true,  true,  true,  TestName = "BeltUnderAnOverpass_Blocks")]
        public void CellBlocksBuilding(bool occupied, bool belt, bool underOverpass, bool blocks)
            => Assert.AreEqual(blocks, BuildingPlacementController.CellBlocksBuilding(occupied, belt, underOverpass));

        [Test]
        public void ReplaceMessage_CountsTheTiles_AndNamesChannelsInStreamWorlds()
        {
            Assert.IsNull(BuildingPlacementController.ReplaceMessage(0, false));
            Assert.AreEqual("Placing here removes 1 belt tile.",    BuildingPlacementController.ReplaceMessage(1, false));
            Assert.AreEqual("Placing here removes 4 belt tiles.",   BuildingPlacementController.ReplaceMessage(4, false));
            Assert.AreEqual("Placing here removes 2 channel tiles.", BuildingPlacementController.ReplaceMessage(2, true));
        }

        // ---- What is left of the belt --------------------------------------------------------------------------

        static readonly int East  = (int)OutputDirection.East;
        static readonly int North = (int)OutputDirection.North;

        World          _world;
        EntityManager  _em;
        GameObject     _go;
        ConveyorPlacer _placer;

        [SetUp]
        public void SetUp()
        {
            _world  = new World("BuildingOverBelts");
            _em     = _world.EntityManager;
            _go     = new GameObject("ConveyorPlacer");
            _placer = _go.AddComponent<ConveyorPlacer>();
            _placer.Init(_world);
        }

        [TearDown]
        public void TearDown()
        {
            if (_go != null) Object.DestroyImmediate(_go);
            if (_world != null && _world.IsCreated) _world.Dispose();
        }

        static Vector2Int V(int x, int y) => new Vector2Int(x, y);

        static List<Vector2Int> Run(int fromX, int toX, int y = 0)
        {
            var path = new List<Vector2Int>();
            for (int x = fromX; x <= toX; x++) path.Add(V(x, y));
            return path;
        }

        void Lay(List<Vector2Int> path) => Assert.IsTrue(_placer.PlaceConveyorChain(path, out string why), why);

        Entity At(int x, int y)
        {
            using var q = _em.CreateEntityQuery(typeof(ConveyorSegmentData));
            using var es = q.ToEntityArray(Allocator.Temp);
            foreach (var e in es)
            {
                var c = _em.GetComponentData<ConveyorSegmentData>(e).Cell;
                if (c.x == x && c.y == y) return e;
            }
            return Entity.Null;
        }

        ConveyorSegmentData Seg(int x, int y)
        {
            var e = At(x, y);
            Assert.AreNotEqual(Entity.Null, e, $"a belt at ({x},{y})");
            return _em.GetComponentData<ConveyorSegmentData>(e);
        }

        int Count()
        {
            using var q = _em.CreateEntityQuery(typeof(ConveyorSegmentData));
            return q.CalculateEntityCount();
        }

        [Test]
        public void Middle_SplitsTheBeltIntoATailAndAHead()
        {
            Lay(Run(0, 5));
            _em.GetBuffer<ConveyorItem>(At(2, 0)).Add(new ConveyorItem { ItemID = 7 });

            Assert.AreEqual(2, _placer.RemoveSegmentsAt(new[] { V(2, 0), V(3, 0) }));

            Assert.AreEqual(4, Count());
            Assert.AreEqual(Entity.Null, At(2, 0));
            Assert.AreEqual(Entity.Null, Seg(1, 0).NextSegment, "the belt before the building now ends");
            Assert.AreEqual(At(1, 0), Seg(0, 0).NextSegment, "the start of the belt still runs");
            Assert.IsTrue(Seg(4, 0).IsChainHead, "the belt after the building now starts");
            Assert.AreEqual(Entity.Null, Seg(4, 0).PrevSegment);
            Assert.AreEqual(At(5, 0), Seg(4, 0).NextSegment, "and still runs on");
        }

        [Test]
        public void Head_TheNextTileStartsTheBelt()
        {
            Lay(Run(0, 5));
            _placer.RemoveSegmentsAt(new[] { V(0, 0) });
            Assert.IsTrue(Seg(1, 0).IsChainHead);
            Assert.AreEqual(At(2, 0), Seg(1, 0).NextSegment);
        }

        [Test]
        public void Tail_ThePreviousTileEndsTheBelt()
        {
            Lay(Run(0, 5));
            _placer.RemoveSegmentsAt(new[] { V(5, 0), V(5, 1) });   // a 1x2 footprint, half of it on bare ground
            Assert.AreEqual(5, Count());
            Assert.AreEqual(Entity.Null, Seg(4, 0).NextSegment);
            Assert.IsFalse(Seg(4, 0).IsChainHead);
        }

        [Test]
        public void NoBelts_NothingChanges()
        {
            Lay(Run(0, 3));
            Assert.AreEqual(0, _placer.RemoveSegmentsAt(new[] { V(0, 2), V(1, 2) }));
            Assert.AreEqual(4, Count());
        }

        // (0,0) ramps up over (1..3,0) and lands at (4,0), then runs on to (6,0).
        void LayOverpass() => Lay(new List<Vector2Int> { V(0, 0), V(4, 0), V(5, 0), V(6, 0) });

        [Test]
        public void Overpass_RampDownGone_TheRampUpBecomesAPlainDeadEnd()
        {
            LayOverpass();
            Assert.IsTrue(_em.HasComponent<BeltBridge>(At(0, 0)));

            _placer.RemoveSegmentsAt(new[] { V(4, 0) });

            Assert.IsFalse(_em.HasComponent<BeltBridge>(At(0, 0)), "no span without its ramp down");
            Assert.AreEqual(0, _placer.Bridges().Count);
            Assert.AreEqual(Entity.Null, Seg(0, 0).NextSegment, "the old ramp up drops nothing onto the ground");
            Assert.IsTrue(Seg(5, 0).IsChainHead, "the belt past the landing starts again");
            Assert.AreEqual(At(6, 0), Seg(5, 0).NextSegment);
        }

        [Test]
        public void Overpass_RampUpGone_TheLandingStartsTheBelt()
        {
            LayOverpass();
            _placer.RemoveSegmentsAt(new[] { V(0, 0) });

            Assert.AreEqual(0, _placer.Bridges().Count);
            Assert.IsTrue(Seg(4, 0).IsChainHead);
            Assert.AreEqual(At(5, 0), Seg(4, 0).NextSegment);
        }

        [Test]
        public void Split_LosingOneBranch_KeepsTheOther()
        {
            Lay(Run(0, 3));
            Assert.IsTrue(_placer.SetSplit(V(1, 0), (1 << East) | (1 << North), new[] { 1, 1, 1, 1 }));
            Lay(new List<Vector2Int> { V(1, 0), V(1, 1), V(1, 2) });

            _placer.RemoveSegmentsAt(new[] { V(2, 0), V(3, 0) });

            Assert.IsTrue(_em.HasComponent<BeltSplit>(At(1, 0)), "the split stays as set");
            Assert.AreEqual(At(1, 1), Seg(1, 0).NextSegment, "and feeds the branch that is left");
            Assert.AreEqual(At(1, 2), Seg(1, 1).NextSegment);
            Assert.AreEqual(At(1, 0), Seg(0, 0).NextSegment);
        }
    }
}
