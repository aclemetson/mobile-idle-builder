using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Where the "Show hint" pill and the tutorial dialogue go beside an open slide panel (PanelDock), the
    /// research tree's pan clamp, and the landscape switch (2026-11-19 device screenshots).
    /// </summary>
    public class PanelDockTests
    {
        static readonly Vector2 Portrait  = new(540, 1120);
        static readonly Vector2 Landscape = new(1170, 520);

        [Test]
        public void PortraitBottomSheet_DocksAboveThePanel()
        {
            var panel = new Rect(0, 1120 * 0.35f, 540, 1120 * 0.65f);
            var dock = PanelDock.For(Portrait, panel, 60, 200, 240);
            Assert.AreEqual(PanelDock.Side.Above, dock.Where);
            Assert.LessOrEqual(dock.Free.yMax, panel.yMin - PanelDock.Gap + 0.01f, "overlaps the panel");
            Assert.GreaterOrEqual(dock.Free.yMin, 60f, "overlaps the top bar");
            Assert.AreEqual(1120 - panel.yMin + PanelDock.Gap, dock.BottomInset(Portrait), 0.01f);
        }

        [Test]
        public void LandscapeSideSheet_DocksLeftOfThePanel()
        {
            var panel = new Rect(1170 * 0.4f, 60, 1170 * 0.6f, 460);
            var dock = PanelDock.For(Landscape, panel, 60, 200, 240);
            Assert.AreEqual(PanelDock.Side.Left, dock.Where);
            Assert.LessOrEqual(dock.Free.xMax, panel.xMin - PanelDock.Gap + 0.01f, "overlaps the panel");
            Assert.AreEqual(1170 - panel.xMin + PanelDock.Gap, dock.RightInset(Landscape), 0.01f);
        }

        // ── The compass beside a side sheet (2026-12-08: it sat on the Research and Builder tabs in landscape) ──

        [Test]
        public void Compass_MovesLeftOfALandscapeSideSheet()
        {
            var panel = new Rect(1170 * 0.4f, 60, 1170 * 0.6f, 460);
            float right = DrawerSubController.CompassRightBeside(Landscape, panel);
            Assert.AreEqual(1170 - panel.xMin + 12f, right, 0.01f);
            Assert.LessOrEqual(1170 - right, panel.xMin, "the compass's right edge is clear of the panel");
        }

        [Test]
        public void Compass_StaysPut_ForAPortraitBottomSheet()
        {
            var panel = new Rect(0, 1120 * 0.35f, 540, 1120 * 0.65f);
            Assert.IsNaN(DrawerSubController.CompassRightBeside(Portrait, panel));
        }

        // 2026-12-10: portrait menus and the building card fill the screen under the top bar, and the compass sat on their tabs.
        [Test]
        public void Compass_Hides_UnderAFullScreenPortraitPanel()
        {
            var panel   = new Rect(0, 60, 540, 1060);
            var compass = new Rect(540 - 16 - 48, 1120 * 0.25f, 48, 48);
            Assert.IsNaN(DrawerSubController.CompassRightBeside(Portrait, panel), "no map beside it to move onto");
            Assert.IsTrue(DrawerSubController.CompassCovered(panel, compass));
        }

        [Test]
        public void Compass_Shows_WhenThePanelIsClearOfIt()
        {
            var compass = new Rect(540 - 16 - 48, 1120 * 0.25f, 48, 48);
            Assert.IsFalse(DrawerSubController.CompassCovered(new Rect(0, 1120 * 0.5f, 540, 560), compass), "a low bottom sheet");
            Assert.IsFalse(DrawerSubController.CompassCovered(Rect.zero, compass), "no panel");
        }

        [Test]
        public void NoRoom_KeepsTheNormalPlace()
        {
            var fullScreen = new Rect(0, 60, 540, 1060);
            Assert.AreEqual(PanelDock.Side.None, PanelDock.For(Portrait, fullScreen, 60, 200, 240).Where);
        }

        [Test]
        public void SmallPill_FitsWhereTheDialogueDoesNot()
        {
            // A short landscape bottom sheet leaves ~110px above it: enough for the pill, not the dialogue.
            var panel = new Rect(0, 520 * 0.35f, 1170, 520 * 0.65f);
            Assert.AreEqual(PanelDock.Side.Above, PanelDock.For(Landscape, panel, 60, 52, 120).Where);
            Assert.AreEqual(PanelDock.Side.None,  PanelDock.For(Landscape, panel, 60, 200, 240).Where);
        }

        [Test]
        public void UnsizedPanel_DocksNowhere()
            => Assert.AreEqual(PanelDock.Side.None, PanelDock.For(Portrait, Rect.zero, 60, 52, 120).Where);

        [TestCase(-500f, 300f, 600f, 8f)]    // fits: pinned to the start, never centred with a gap above
        [TestCase(250f, 300f, 600f, 8f)]
        [TestCase(-5000f, 2000f, 600f, -1408f)]  // far edge stops at the viewport's
        [TestCase(400f, 2000f, 600f, 8f)]     // near edge stops at the viewport's
        [TestCase(-300f, 2000f, 600f, -300f)] // in range: unchanged
        public void ResearchTree_ClampAxis(float offset, float content, float view, float expected)
            => Assert.AreEqual(expected, ResearchTreeView.ClampAxis(offset, content, view, 8f), 0.01f);

        // ── Full-screen menus (owner 2026-12-10) ──

        [Test]
        public void AFullScreenMenu_HasNoMapToDockOn()
        {
            var panel = new Rect(0, 60, 540, 1060);
            Assert.AreEqual(PanelDock.Side.None, PanelDock.For(Portrait, panel, 60, 200, 240).Where);
            var side = new Rect(0, 60, 1170, 460);
            Assert.AreEqual(PanelDock.Side.None, PanelDock.For(Landscape, side, 60, 200, 240).Where);
        }

        [Test]
        public void TheMenu_StopsAboveTheTutorialDialogue()
        {
            // The dialogue's top at y=780 of 1120: the menu's bottom inset leaves a gap above it.
            float inset = DrawerSubController.LiftAbove(1120f, 780f);
            Assert.AreEqual(1120f - 780f + PanelDock.Gap, inset, 0.01f);
            Assert.LessOrEqual(1120f - inset, 780f - PanelDock.Gap + 0.01f, "the menu's bottom edge is above the dialogue");
        }

        [Test]
        public void Landscape_IsWiderThanTall()
        {
            Assert.IsTrue(HudText.IsLandscape(1170, 520));
            Assert.IsFalse(HudText.IsLandscape(540, 1120));
            Assert.IsFalse(HudText.IsLandscape(100, 0));
        }
    }
}
