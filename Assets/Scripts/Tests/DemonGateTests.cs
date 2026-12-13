using System.Collections.Generic;
using NUnit.Framework;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>Maxwell's Demon sorting gate: belts flow on into the gate along <see cref="EntropySinkStructure.FeedPath"/>.</summary>
    public class DemonGateTests
    {
        // the 12 edge cells of the 3x3 footprint, with the direction items travel in
        static readonly (Vector2 edge, Vector2 dir)[] Inlets =
        {
            (new Vector2(-1.5f, -1f), Vector2.right), (new Vector2(-1.5f, 0f), Vector2.right), (new Vector2(-1.5f, 1f), Vector2.right),
            (new Vector2(1.5f, -1f), Vector2.left),   (new Vector2(1.5f, 0f), Vector2.left),   (new Vector2(1.5f, 1f), Vector2.left),
            (new Vector2(-1f, -1.5f), Vector2.up),    (new Vector2(0f, -1.5f), Vector2.up),    (new Vector2(1f, -1.5f), Vector2.up),
            (new Vector2(-1f, 1.5f), Vector2.down),   (new Vector2(0f, 1.5f), Vector2.down),   (new Vector2(1f, 1.5f), Vector2.down),
        };

        [Test]
        public void Feed_StartsAtTheEdge_OnTheBeltsHeading()
        {
            foreach (var (edge, dir) in Inlets)
            {
                var path = EntropySinkStructure.FeedPath(edge, dir, EntropySinkStructure.GateRadius);
                Assert.Less((path[0] - edge).magnitude, 1e-4f);
                var first = (path[1] - path[0]).normalized;
                Assert.Greater(Vector2.Dot(first, dir), 0.995f, $"feed from {edge} kinks at the footprint edge");
            }
        }

        [Test]
        public void Feed_EndsOnTheGateRing_ComingStraightIn()
        {
            foreach (var (edge, dir) in Inlets)
            {
                var path = EntropySinkStructure.FeedPath(edge, dir, EntropySinkStructure.GateRadius);
                var end = path[path.Count - 1];
                Assert.AreEqual(EntropySinkStructure.GateRadius, end.magnitude, 1e-4f);
                var last = (path[path.Count - 1] - path[path.Count - 2]).normalized;
                Assert.Greater(Vector2.Dot(last, -end.normalized), 0.99f, $"feed from {edge} meets the gate at an angle");
            }
        }

        [Test]
        public void Feed_StaysInsideTheFootprint()
        {
            foreach (var (edge, dir) in Inlets)
                foreach (var p in EntropySinkStructure.FeedPath(edge, dir, EntropySinkStructure.GateRadius))
                {
                    Assert.LessOrEqual(Mathf.Abs(p.x), 1.5f + 1e-4f);
                    Assert.LessOrEqual(Mathf.Abs(p.y), 1.5f + 1e-4f);
                }
        }

        [TestCase(1.1f, 7f, 1.6f)]    // hot
        [TestCase(0.16f, 0.35f, 0.15f)] // cold
        public void Gas_StaysInTheDish_AndKeepsMoving(float speed, float turn, float kick)
        {
            var rng = new System.Random(7);
            Vector2 R() => new Vector2((float)rng.NextDouble() * 2f - 1f, (float)rng.NextDouble() * 2f - 1f);
            Vector2 p = Vector2.zero, v = Vector2.right * speed, start = p;
            float travelled = 0f;
            for (int i = 0; i < 2000; i++)
            {
                var before = p;
                EntropySinkStructure.StepGas(ref p, ref v, 1f / 30f, speed, turn, kick, 0.5f, R() * speed, R(), (float)rng.NextDouble());
                Assert.LessOrEqual(p.magnitude, 0.5f + 1e-4f, "a particle left its dish");
                travelled += (p - before).magnitude;
            }
            Assert.Greater(travelled, speed * 2000f / 30f * 0.5f, "the gas stalled");
        }

        [Test]
        public void FeedWidth_MatchesTheBeltAtTheEdge_AndNarrows()
        {
            Assert.AreEqual(ConveyorFlowMeshBuilder.WaterWidthFrac, EntropySinkStructure.FeedWidth(0f), 1e-5f);
            Assert.Less(EntropySinkStructure.FeedWidth(1f), EntropySinkStructure.FeedWidth(0.5f));
        }

        // ── Which feeds show (#814): only belts that deliver into the Demon ──────────────────────────────────

        // The Demon's input port at (5, 5) takes items travelling North, so its feed cell is (5, 4) below it.
        const int North = (int)OutputDirection.North, East = (int)OutputDirection.East, South = (int)OutputDirection.South;
        static readonly int2 FeedCell = new int2(5, 4);

        static Dictionary<(int, int, int), bool> DemonPort(bool alsoAnotherInputEast = false)
        {
            var ports = new Dictionary<(int, int, int), bool> { [(5, 5, North)] = true };
            if (alsoAnotherInputEast) ports[(6, 4, East)] = false;   // a building to the east, its input facing the belt
            return ports;
        }

        static bool Shows(ConveyorSegmentData seg, Dictionary<(int, int, int), bool> ports)
        {
            bool isTail = seg.NextSegment == Entity.Null;
            int drawn = isTail ? ConveyorVisualizer.DrawnExit(seg, ports, new bool[4], new bool[4]) : seg.ExitDir;
            return EntropySinkStructure.FeedShows(true, isTail, drawn, North);
        }

        [Test]
        public void Feed_HiddenForABeltThatOnlyPassesBy()
        {
            TailDeliveryLog.Clear();
            var passing = new ConveyorSegmentData
            {
                Cell = FeedCell, EntryDir = East, ExitDir = East, NextSegment = new Entity { Index = 7, Version = 1 },
            };
            Assert.IsFalse(Shows(passing, DemonPort()), "a belt running along the Demon's edge feeds nothing");
        }

        [Test]
        public void Feed_ShowsForABeltThatEndsAtTheInlet()
        {
            TailDeliveryLog.Clear();
            var straightIn = new ConveyorSegmentData { Cell = FeedCell, EntryDir = North, ExitDir = North };
            Assert.IsTrue(Shows(straightIn, DemonPort()));

            // A tail delivers to any input that faces it, so one that ends beside the port still feeds the Demon.
            var endsSideways = new ConveyorSegmentData { Cell = FeedCell, EntryDir = East, ExitDir = East };
            Assert.IsTrue(Shows(endsSideways, DemonPort()));
        }

        [Test]
        public void Feed_HiddenWhenTheTailDeliversElsewhere()
        {
            TailDeliveryLog.Clear();
            // Heading East into another building's input: that input ranks ahead of the Demon (Demon last).
            var tail = new ConveyorSegmentData { Cell = FeedCell, EntryDir = East, ExitDir = East };
            Assert.IsFalse(Shows(tail, DemonPort(alsoAnotherInputEast: true)));
        }

        [Test]
        public void Feed_FollowsWhereTheTailHasBeenDelivering()
        {
            TailDeliveryLog.Clear();
            var tail = new ConveyorSegmentData { Cell = FeedCell, EntryDir = East, ExitDir = East };
            TailDeliveryLog.Record(FeedCell, North);   // it has been feeding the Demon
            Assert.IsTrue(Shows(tail, DemonPort(alsoAnotherInputEast: true)));
            TailDeliveryLog.Clear();
        }

        [Test]
        public void FeedShows_NeedsABelt()
        {
            Assert.IsFalse(EntropySinkStructure.FeedShows(false, true, North, North));
            Assert.IsFalse(EntropySinkStructure.FeedShows(true, true, South, North));
        }
    }
}
