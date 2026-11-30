using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    [TestFixture]
    public class CameraControllerTests
    {
        // ── ClassifyTwoFingerGesture (gesture lock: pinch, twist and tilt never mix) ──

        [Test]
        public void Classify_BelowSlop_IsNone()
        {
            Assert.AreEqual(CameraController.TwoFingerGesture.None,
                CameraController.ClassifyTwoFingerGesture(10f, -8f, 5f, 20f));
        }

        [Test]
        public void Classify_SpacingDominant_IsPinch()
        {
            // Fingers spread 40 px with a slight accidental twist and drift.
            Assert.AreEqual(CameraController.TwoFingerGesture.Pinch,
                CameraController.ClassifyTwoFingerGesture(-40f, 12f, 6f, 20f));
        }

        [Test]
        public void Classify_TwistDominant_IsTwist()
        {
            Assert.AreEqual(CameraController.TwoFingerGesture.Twist,
                CameraController.ClassifyTwoFingerGesture(8f, -35f, 4f, 20f));
        }

        [Test]
        public void Classify_VerticalDragDominant_IsTilt()
        {
            Assert.AreEqual(CameraController.TwoFingerGesture.Tilt,
                CameraController.ClassifyTwoFingerGesture(5f, 3f, 30f, 20f));
        }

        // ── ResetView (compass) ──────────────────────────────────────────────

        [Test]
        public void ResetView_RestoresLaunchYawAndPitch()
        {
            var go  = new GameObject("cam");
            var cam = go.AddComponent<CameraController>();
            try
            {
                SetField(cam, "_launchYaw", 0f);
                SetField(cam, "_launchPitch", 53f);
                SetField(cam, "_yaw", 135f);
                SetField(cam, "_pitch", 20f);
                SetField(cam, "_panVelocity", new Vector3(4f, 0f, 0f));

                cam.ResetView();

                Assert.AreEqual(0f, cam.YawDegrees, 1e-4f);
                Assert.AreEqual(Vector3.zero, cam.PanVelocity, "reset stops the glide");
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void ResetView_IgnoredWhileLocked()
        {
            var go  = new GameObject("cam");
            var cam = go.AddComponent<CameraController>();
            try
            {
                SetField(cam, "_yaw", 90f);
                cam.SetPanLocked(true);   // e.g. Maxwell's Demon
                cam.ResetView();
                Assert.AreEqual(90f, cam.YawDegrees, 1e-4f);
            }
            finally { Object.DestroyImmediate(go); }
        }

        // ── SignedAngleDelta (two-finger twist -> yaw) ───────────────────────

        [Test]
        public void SignedAngleDelta_NoTwist_IsZero()
        {
            // Fingers move apart (pinch) but the connecting angle is unchanged -> no yaw.
            float twist = CameraController.SignedAngleDelta(
                new Vector2(0, 0), new Vector2(1, 0),   // prev vector (1,0)
                new Vector2(0, 0), new Vector2(2, 0));  // cur  vector (2,0), same angle
            Assert.AreEqual(0f, twist, 1e-3f);
        }

        [Test]
        public void SignedAngleDelta_QuarterTurn_Is90Degrees()
        {
            float twist = CameraController.SignedAngleDelta(
                new Vector2(0, 0), new Vector2(1, 0),   // prev vector (1,0)
                new Vector2(0, 0), new Vector2(0, 1));  // cur  vector (0,1) -> +90
            Assert.AreEqual(90f, twist, 1e-3f);
        }

        [Test]
        public void SignedAngleDelta_DegenerateInput_IsZero()
        {
            float twist = CameraController.SignedAngleDelta(
                new Vector2(1, 1), new Vector2(1, 1),   // zero-length prev
                new Vector2(0, 0), new Vector2(0, 1));
            Assert.AreEqual(0f, twist, 1e-4f);
        }

        // ── DecayVelocity (pan inertia) ──────────────────────────────────────

        [Test]
        public void DecayVelocity_ZeroDamping_KeepsVelocity()
        {
            Vector3 v = new Vector3(3, 0, 4);
            Assert.AreEqual(v, CameraController.DecayVelocity(v, 0f, 0.016f));
        }

        [Test]
        public void DecayVelocity_HalfStep_HalvesVelocity()
        {
            Vector3 v = new Vector3(4, 0, 8);
            Vector3 r = CameraController.DecayVelocity(v, 1f, 0.5f); // damping*dt = 0.5
            Assert.AreEqual(2f, r.x, 1e-4f);
            Assert.AreEqual(4f, r.z, 1e-4f);
        }

        [Test]
        public void DecayVelocity_OverfullStep_ClampsToZero()
        {
            Vector3 r = CameraController.DecayVelocity(new Vector3(5, 0, 5), 100f, 1f);
            Assert.AreEqual(Vector3.zero, r);
        }

        // ── Background / resume (#222) ───────────────────────────────────────

        [Test]
        public void GlideDelta_NormalFrame_IsUnchanged()
        {
            Assert.AreEqual(0.016f, CameraController.GlideDelta(0.016f), 1e-6f);
        }

        [Test]
        public void GlideDelta_LongResumeFrame_IsCapped()
        {
            // First frame after a minute in background must not integrate a minute of glide.
            Assert.AreEqual(CameraController.MaxGlideDelta, CameraController.GlideDelta(60f), 1e-6f);
        }

        [Test]
        public void SuspendResume_RestoresPivot_AndDropsGlide()
        {
            var go  = new GameObject("cam");
            var cam = go.AddComponent<CameraController>();
            try
            {
                SetField(cam, "_pivot", new Vector3(3f, 0f, 7f));
                SetField(cam, "_panVelocity", new Vector3(50f, 0f, 0f));
                SetField(cam, "_isPanActive", true);

                cam.Suspend();
                Assert.IsTrue(cam.IsSuspended);
                Assert.AreEqual(Vector3.zero, cam.PanVelocity, "suspend must drop the glide");

                // Simulate a stale drag moving the camera while unfocused.
                SetField(cam, "_pivot", new Vector3(40f, 0f, 40f));

                cam.Resume();
                Assert.IsFalse(cam.IsSuspended);
                Assert.AreEqual(new Vector3(3f, 0f, 7f), cam.Pivot, "resume returns to where it was left");
                Assert.AreEqual(Vector3.zero, cam.PanVelocity);
                Assert.IsFalse(cam.IsPanning);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void Suspend_IsIdempotent_FocusAndPauseBothFire()
        {
            var go  = new GameObject("cam");
            var cam = go.AddComponent<CameraController>();
            try
            {
                SetField(cam, "_pivot", new Vector3(1f, 0f, 2f));
                cam.Suspend();                               // focus lost
                SetField(cam, "_pivot", new Vector3(9f, 0f, 9f));
                cam.Suspend();                               // pause: must not overwrite the snapshot
                cam.Resume();
                cam.Resume();                                // second resume is a no-op
                Assert.AreEqual(new Vector3(1f, 0f, 2f), cam.Pivot);
            }
            finally { Object.DestroyImmediate(go); }
        }

        private static void SetField(object target, string name, object value)
        {
            var f = target.GetType().GetField(name,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.IsNotNull(f, $"field {name} not found");
            f.SetValue(target, value);
        }
    }
}
