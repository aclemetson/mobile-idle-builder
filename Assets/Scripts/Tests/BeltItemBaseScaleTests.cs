using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Items a building drops onto a belt or stream (Seep/Vent gases, reaction products, stream stacks) were drawn at
    /// size 0. <see cref="ItemIntakeAnimator.LaunchOut"/> zeroes a new visual so it can grow out of the building, and the
    /// belt pass then read that 0 as the visual's own size. The visual stayed invisible, and so did every later item
    /// the pool handed it to (2026-12-08 Chemistry playthrough: 6 of 12 visuals had a zero size). The size is now
    /// recorded when the visual is made.
    /// </summary>
    [TestFixture]
    public class BeltItemBaseScaleTests
    {
        GameObject _host, _item;
        ConveyorVisualizer _cv;

        [SetUp]
        public void SetUp()
        {
            _host = new GameObject("ConveyorVisualizerTest");
            _cv   = _host.AddComponent<ConveyorVisualizer>();
            _item = new GameObject("BeltParticle_test");
            _item.transform.localScale = Vector3.one * 0.3f;
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_item);
            Object.DestroyImmediate(_host);
        }

        [Test]
        public void BaseScale_IsTheSizeAtCreation_NotTheZeroAnOutflowSets()
        {
            _cv.RememberBaseScale(_item);
            _item.transform.localScale = Vector3.zero;   // LaunchOut: start hidden at the building's centre

            Assert.AreEqual(Vector3.one * 0.3f, _cv.BaseScaleOf(_item));
        }

        [Test]
        public void ReusedVisual_KeepsItsFirstSize()
        {
            _cv.RememberBaseScale(_item);
            _item.transform.localScale = Vector3.zero;   // mid-emerge when it went back to the pool
            _cv.RememberBaseScale(_item);                // handed out again

            Assert.AreEqual(Vector3.one * 0.3f, _cv.BaseScaleOf(_item));
        }

        [Test]
        public void RememberBaseScale_ReturnsTheVisual_AndIgnoresNull()
        {
            Assert.AreSame(_item, _cv.RememberBaseScale(_item));
            Assert.IsNull(_cv.RememberBaseScale(null));
        }
    }
}
