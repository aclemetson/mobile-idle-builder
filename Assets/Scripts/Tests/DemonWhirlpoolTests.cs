using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    public class DemonWhirlpoolTests
    {
        [Test]
        public void SwirlPath_StartsAtTheRimAndSpiralsInward()
        {
            var start = EntropySinkStructure.SwirlPath(0.7f, 0f);
            Assert.AreEqual(1f, start.x, 1e-5f);
            Assert.AreEqual(0.7f, start.y, 1e-5f);

            float prevR = 1f, prevA = 0.7f;
            for (float s = 0.5f; s <= 5f; s += 0.5f)
            {
                var p = EntropySinkStructure.SwirlPath(0.7f, s);
                Assert.Less(p.x, prevR, "sinks toward the eye");
                Assert.Greater(p.y, prevA, "turns the same way the whole time");
                Assert.Greater(p.y - prevA, 0f);
                prevR = p.x; prevA = p.y;
            }
        }

        [Test]
        public void SwirlPath_TurnsFasterNearTheEye()
        {
            float outer = EntropySinkStructure.SwirlPath(0f, 0.5f).y - EntropySinkStructure.SwirlPath(0f, 0f).y;
            float inner = EntropySinkStructure.SwirlPath(0f, 4.5f).y - EntropySinkStructure.SwirlPath(0f, 4f).y;
            Assert.Greater(inner, outer * 2f);
        }

        [Test]
        public void SurfaceHeight_FunnelsDownToTheEyeAndMeetsTheGroundOutside()
        {
            Assert.Less(EntropySinkStructure.SurfaceHeight(0f), EntropySinkStructure.SurfaceHeight(0.3f));
            Assert.Less(EntropySinkStructure.SurfaceHeight(0.3f), EntropySinkStructure.SurfaceHeight(1f));
            Assert.Greater(EntropySinkStructure.SurfaceHeight(0f), 0f, "eye sits above the tiles");
            float outerEdge = 0.49f / EntropySinkStructure.Rim;
            Assert.AreEqual(0f, EntropySinkStructure.SurfaceHeight(outerEdge), 1e-5f);
        }
    }
}
