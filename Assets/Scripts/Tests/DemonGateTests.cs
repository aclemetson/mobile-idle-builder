using NUnit.Framework;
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
    }
}
