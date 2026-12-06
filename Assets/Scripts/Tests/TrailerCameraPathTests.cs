using MobileIdleBuilder.Capture.Editor;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>Trailer capture camera moves (<see cref="TrailerCameraPath"/>): keys hold at the ends and ease between.</summary>
    public class TrailerCameraPathTests
    {
        static TrailerCameraPath TwoKeys()
        {
            var path = new TrailerCameraPath();
            path.Keys.Add(new TrailerCameraPath.Key { T = 0f, At = new Vector2(0, 0), Yaw = 350f, Pitch = 30f, Dist = 10f, Fov = 50f });
            path.Keys.Add(new TrailerCameraPath.Key { T = 4f, At = new Vector2(8, 4), Yaw = 10f, Pitch = 50f, Dist = 20f, Fov = 40f });
            return path;
        }

        [Test]
        public void Evaluate_HoldsTheEndKeys()
        {
            var path = TwoKeys();
            Assert.AreEqual(10f, path.Evaluate(-1f).Dist, 1e-4f);
            Assert.AreEqual(20f, path.Evaluate(9f).Dist, 1e-4f);
        }

        [Test]
        public void Evaluate_EasesBetweenKeys_AndTurnsTheShortWayRound()
        {
            var mid = TwoKeys().Evaluate(2f);
            Assert.AreEqual(15f, mid.Dist, 1e-3f);
            Assert.AreEqual(new Vector2(4, 2), mid.At);
            Assert.AreEqual(0f, Mathf.DeltaAngle(0f, mid.Yaw), 1e-3f, "350 -> 10 should pass through 0, not 180");
            Assert.Less(TwoKeys().Evaluate(0.4f).Dist - 10f, 0.4f, "eased: slow out of the first key");
        }

        [Test]
        public void Place_LooksAtTheGroundPoint_FromDistAway()
        {
            var key = new TrailerCameraPath.Key { At = new Vector2(10, 6), Yaw = 30f, Pitch = 40f, Dist = 12f };
            var (pos, rot) = TrailerCameraPath.Place(key, 1.5f);
            var target = new Vector3(15f, 0f, 9f);
            Assert.AreEqual(12f, Vector3.Distance(pos, target), 1e-3f);
            Assert.Greater(Vector3.Dot(rot * Vector3.forward, (target - pos).normalized), 0.9999f);
            Assert.Greater(pos.y, 0f);
        }

        [Test]
        public void Landscape_UsesANarrowerVerticalFov()
        {
            var path = TwoKeys();
            var k = path.Evaluate(0f);
            Assert.AreEqual(50f, path.FovFor(k, "v"));
            Assert.Less(path.FovFor(k, "h"), 50f);
        }
    }
}
