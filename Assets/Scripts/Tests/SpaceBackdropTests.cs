using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    public class SpaceBackdropTests
    {
        [Test]
        public void WantsSpace_OnlyForSpaceBackdrop()
        {
            Assert.IsFalse(SpaceBackdrop.WantsSpace(null));
            Assert.IsFalse(SpaceBackdrop.WantsSpace(new WorldTheme()));
            Assert.IsFalse(SpaceBackdrop.WantsSpace(new WorldTheme { backdrop = "lab" }));
            Assert.IsTrue(SpaceBackdrop.WantsSpace(new WorldTheme { backdrop = "space" }));
            Assert.IsTrue(SpaceBackdrop.WantsSpace(new WorldTheme { backdrop = " Space " }));
        }

        [Test]
        public void MakeMeteor_StartsInViewAndArcsAlongTheSky()
        {
            var fwd = new Vector3(0f, -0.8f, 0.6f).normalized;
            var right = Vector3.right;
            var up = Vector3.Cross(fwd, right).normalized;
            float[] rs = { 0f, 0.25f, 0.5f, 0.75f, 1f };
            foreach (float a in rs)
            foreach (float b in rs)
            {
                var m = SpaceBackdrop.MakeMeteor(fwd, right, up, a, b, a, b, 1f - a);
                Assert.AreEqual(1f, m.start.magnitude, 1e-4f, "start is a unit direction");
                Assert.Greater(Vector3.Dot(m.start, fwd), 0.8f, "starts inside the view");
                Assert.AreEqual(0f, Vector3.Dot(m.start, m.arc), 1e-4f, "arc is tangent to the sky");
                Assert.That(m.arc.magnitude, Is.InRange(0.25f - 1e-4f, 0.5f + 1e-4f));
                Assert.That(m.duration, Is.InRange(0.6f, 1.3f));
                Assert.Less(Vector3.Dot(m.arc, up), 0f, "falls down the screen");
            }
        }
    }
}
