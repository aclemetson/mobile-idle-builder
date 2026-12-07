using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// The notification banner's spot while the building inspector is open (BannerSlot). Layout of a 540x1170
    /// portrait HUD: top bar 0-60, a power strip 60-80, the belt button bottom right.
    /// </summary>
    public class BannerSlotTests
    {
        static readonly Rect Area     = Rect.MinMaxRect(56, 0, 520, 1170);
        static readonly Rect TopBar   = Rect.MinMaxRect(0, 0, 540, 60);
        static readonly Rect Power    = Rect.MinMaxRect(0, 60, 540, 80);
        static readonly Rect BeltBtn  = Rect.MinMaxRect(468, 1106, 520, 1158);
        const float H = 48f, Gap = 8f;

        static Rect? Pick(Rect inspector, params Rect[] extra)
        {
            var avoid = new System.Collections.Generic.List<Rect> { TopBar, Power, BeltBtn, inspector };
            avoid.AddRange(extra);
            return BannerSlot.Pick(Area, H, Gap, inspector, Power.yMax, avoid);
        }

        static bool CoversAny(Rect r, params Rect[] others)
        {
            foreach (var o in others) if (o.Overlaps(r)) return true;
            return false;
        }

        [Test]
        public void ShortBottomSheet_BannerGoesJustAboveIt_ClearOfThePowerStrip()
        {
            var inspector = Rect.MinMaxRect(32, 400, 508, 1098);   // a crafter's bottom sheet
            var r = Pick(inspector).Value;
            Assert.AreEqual(inspector.yMin - Gap - H, r.yMin, 0.01f);
            Assert.AreEqual(Area.width, r.width, 0.01f, "full width");
            Assert.IsFalse(CoversAny(r, TopBar, Power, inspector, BeltBtn));
        }

        [Test]
        public void TopRightCard_BannerGoesBelowIt()
        {
            var card = Rect.MinMaxRect(244, 60, 508, 420);   // a generator's compact card under the top bar
            var r = Pick(card).Value;
            Assert.AreEqual(card.yMax + Gap, r.yMin, 0.01f);
            Assert.IsFalse(CoversAny(r, TopBar, Power, card, BeltBtn));
        }

        [Test]
        public void TallInspector_BannerGoesUnderIt_NarrowedToClearTheBeltButton()
        {
            var inspector = Rect.MinMaxRect(32, 80, 508, 1098);   // nearly full height: no room above
            var r = Pick(inspector).Value;
            Assert.AreEqual(inspector.yMax + Gap, r.yMin, 0.01f);
            Assert.LessOrEqual(r.xMax, BeltBtn.xMin - Gap + 0.01f, "ends before the belt button");
            Assert.IsFalse(CoversAny(r, TopBar, Power, inspector, BeltBtn));
        }

        [Test]
        public void NoFreeSpot_IsNull_SoTheCallerFallsBack()
        {
            var inspector = Rect.MinMaxRect(32, 80, 508, 1098);
            var hint = Rect.MinMaxRect(20, 1100, 520, 1166);   // a tutorial hint across the bottom
            Assert.IsNull(Pick(inspector, hint));
        }

        [Test]
        public void SomethingOnTheLeft_IsNeverNarrowedAround()
        {
            var inspector = Rect.MinMaxRect(32, 400, 508, 1098);
            var leftThing = Rect.MinMaxRect(40, 330, 120, 360);   // overlaps the spot above the inspector from the left
            var r = Pick(inspector, leftThing).Value;
            Assert.IsFalse(CoversAny(r, leftThing, TopBar, Power, inspector, BeltBtn));
        }

        [Test]
        public void ZeroHeight_IsNull()
        {
            Assert.IsNull(BannerSlot.Pick(Area, 0f, Gap, Rect.MinMaxRect(32, 400, 508, 1098), 80f, new Rect[0]));
        }
    }
}
