using System.Collections.Generic;

using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>A taken tutorial spot glows the nearest free place instead of nothing (owner playtest 2026-12-22).</summary>
    [TestFixture]
    public class TutorialSpotFallbackTests
    {
        static readonly Vector2Int AtomGen = new Vector2Int(1, 2);   // 2x1 turned once: one wide, two tall

        [Test]
        public void BeltOnTheSpot_GlowsTheNextColumn()
        {
            var taken = new HashSet<Vector2Int> { new Vector2Int(7, 12) };
            var near = TutorialRouteGuide.NearestFreeSpot(new TutorialRouteGuide.Spot(new Vector2Int(7, 12), 3), AtomGen,
                (x, y) => taken.Contains(new Vector2Int(x, y)), 3);

            Assert.IsTrue(near.HasValue);
            Assert.AreEqual(3, near.Value.Orientation, "keeps the spot's rotation");
            Assert.AreEqual(1, Mathf.Abs(near.Value.Anchor.x - 7) + Mathf.Abs(near.Value.Anchor.y - 12), "one tile away");
            Assert.IsTrue(TutorialRouteGuide.Fits(near.Value.Anchor, AtomGen, (x, y) => taken.Contains(new Vector2Int(x, y))));
        }

        [Test]
        public void NothingFreeNearby_GlowsNothing()
        {
            var near = TutorialRouteGuide.NearestFreeSpot(new TutorialRouteGuide.Spot(new Vector2Int(7, 12), 3), AtomGen,
                (x, y) => true, 3);
            Assert.IsFalse(near.HasValue);
        }
    }
}
