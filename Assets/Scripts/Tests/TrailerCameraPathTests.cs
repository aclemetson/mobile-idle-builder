using MobileIdleBuilder.Capture.Editor;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>Trailer capture camera moves (<see cref="TrailerCameraPath"/>): a constant rate that carries on past the keys.</summary>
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
        public void Evaluate_KeepsMovingPastTheEndKeys()
        {
            var path = TwoKeys();   // dist 10 -> 20 over 4 s: 2.5 per second
            Assert.AreEqual(7.5f, path.Evaluate(-1f).Dist, 1e-4f, "before the first key it carries the first leg's rate");
            Assert.AreEqual(22.5f, path.Evaluate(5f).Dist, 1e-4f, "after the last key it carries the last leg's rate");
        }

        [Test]
        public void Evaluate_MovesAtAConstantRate_AndTurnsTheShortWayRound()
        {
            var path = TwoKeys();
            var mid = path.Evaluate(2f);
            Assert.AreEqual(15f, mid.Dist, 1e-3f);
            Assert.AreEqual(new Vector2(4, 2), mid.At);
            Assert.AreEqual(0f, Mathf.DeltaAngle(0f, mid.Yaw), 1e-3f, "350 -> 10 should pass through 0, not 180");
            float start = path.Evaluate(0.1f).Dist - path.Evaluate(0f).Dist;
            float middle = path.Evaluate(2.1f).Dist - path.Evaluate(2f).Dist;
            Assert.AreEqual(middle, start, 1e-4f, "no ease: as fast leaving a key as in the middle");
        }

        [Test]
        public void Evaluate_UsesTheLegTheTimeFallsIn()
        {
            var path = TwoKeys();
            path.Keys.Add(new TrailerCameraPath.Key { T = 6f, At = new Vector2(8, 4), Yaw = 10f, Pitch = 50f, Dist = 30f, Fov = 40f });
            Assert.AreEqual(25f, path.Evaluate(5f).Dist, 1e-4f);
            Assert.AreEqual(17.5f, path.Evaluate(3f).Dist, 1e-4f);
        }

        [Test]
        public void UnspinSky_UndoesTheShadersSpin_AndAnglesOfAimsAlongIt()
        {
            var axis = new Vector3(0.15f, 1f, 0.1f).normalized;
            var b = new Vector3(0.42f, -0.30f, 0.86f).normalized;
            const float angle = 0.3f;
            var world = TrailerCameraPath.UnspinSky(b, axis, angle);
            // the shader's rotateAxis(world, axis, angle) must give back b
            float s = Mathf.Sin(angle), c = Mathf.Cos(angle);
            var spun = world * c + Vector3.Cross(axis, world) * s + axis * Vector3.Dot(axis, world) * (1f - c);
            Assert.Less((spun - b).magnitude, 1e-4f);

            var (yaw, pitch) = TrailerCameraPath.AnglesOf(world);
            var forward = Quaternion.Euler(pitch, yaw, 0f) * Vector3.forward;
            Assert.Greater(Vector3.Dot(forward, world.normalized), 0.9999f);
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

        [Test]
        public void Settle_EasesToAStopOnTheLastKey_AndHoldsThere()
        {
            var path = new TrailerCameraPath { Settle = true };
            path.Keys.Add(new TrailerCameraPath.Key { T = 0f, Fov = 60f, Dist = 6f });
            path.Keys.Add(new TrailerCameraPath.Key { T = 5f, Fov = 30f, Dist = 6f });

            Assert.That(path.Evaluate(5f).Fov, Is.EqualTo(30f).Within(1e-4f));
            Assert.That(path.Evaluate(9f).Fov, Is.EqualTo(30f).Within(1e-4f), "holds after the last key");
            float late = path.Evaluate(4.9f).Fov - path.Evaluate(5f).Fov;
            float early = path.Evaluate(0f).Fov - path.Evaluate(0.1f).Fov;
            Assert.That(late, Is.LessThan(early * 0.01f), "slows to a stop");
            Assert.That(path.Evaluate(-0.5f).Fov, Is.GreaterThan(60f), "still moving before the first key (preroll)");
        }
    }
}
