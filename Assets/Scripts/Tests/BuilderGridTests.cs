using NUnit.Framework;
using UnityEngine.UIElements;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// #775: the Build menu keeps three tiles a row at any width (the vertical scroller appearing used to drop it
    /// to two), tiles stop at a natural width in landscape, and the leftover space is shared equally with the
    /// group centred.
    /// </summary>
    public class BuilderGridTests
    {
        static readonly float[] Widths = { 300f, 360f, 412f, 440f, 476f, 480f, 492f, 500f, 520f, 640f, 800f, 1200f, 2000f };

        [Test]
        public void ThreeTilesAlwaysFitInARow([ValueSource(nameof(Widths))] float width)
        {
            var g = BuilderGrid.For(width);
            Assert.LessOrEqual(g.RowWidth, width, "a row must never overflow, or it wraps to two");
            Assert.LessOrEqual(g.TileWidth, BuilderGrid.NaturalWidth);
            Assert.GreaterOrEqual(g.Gap, 0f);
            Assert.GreaterOrEqual(g.Side, 0f);
        }

        [Test]
        public void ScrollbarAppearingKeepsThreeAcross()
        {
            // The #719 case: a portrait page that just fit three 148px tiles, then lost ~10px to the scroller.
            foreach (float width in new[] { 484f, 474f })
            {
                var g = BuilderGrid.For(width);
                Assert.LessOrEqual(g.RowWidth, width);
                Assert.GreaterOrEqual(g.Gap, BuilderGrid.MinGap);
            }
        }

        [Test]
        public void NarrowPortraitShrinksTilesAndKeepsTheMinimumGap()
        {
            var g = BuilderGrid.For(360f);
            Assert.Less(g.TileWidth, BuilderGrid.NaturalWidth);
            Assert.GreaterOrEqual(g.Gap, BuilderGrid.MinGap);
            Assert.GreaterOrEqual(g.Side, BuilderGrid.MinGap);
        }

        [Test]
        public void LandscapeUsesTheNaturalWidthAndCentresTheGroup()
        {
            var g = BuilderGrid.For(1200f);
            Assert.AreEqual(BuilderGrid.NaturalWidth, g.TileWidth);
            Assert.AreEqual(BuilderGrid.MaxGap, g.Gap, "gaps stop growing; the rest goes to the sides");
            Assert.Greater(g.Side, g.Gap);
            Assert.That(1200f - g.RowWidth, Is.LessThanOrEqualTo(3f), "the group is centred: both sides take the same share");
        }

        [Test]
        public void LeftoverSpaceIsSharedEquallyUntilTheGapCap()
        {
            // Wide enough for natural tiles, not so wide the gap caps: four equal spaces (two sides, two gaps).
            float width = 3 * BuilderGrid.NaturalWidth + 4 * 20f + 1f;   // + the spare pixel
            var g = BuilderGrid.For(width);
            Assert.AreEqual(BuilderGrid.NaturalWidth, g.TileWidth);
            Assert.AreEqual(20f, g.Gap);
            Assert.AreEqual(20f, g.Side);
        }

        [Test]
        public void UnknownWidthFallsBackToTheNaturalTile()
        {
            Assert.AreEqual(BuilderGrid.NaturalWidth, BuilderGrid.For(float.NaN).TileWidth);
            Assert.AreEqual(BuilderGrid.NaturalWidth, BuilderGrid.For(0f).TileWidth);
        }

        [Test]
        public void ApplySizesEveryTileAndPadsThePage()
        {
            var page = new VisualElement();
            for (int i = 0; i < 5; i++) page.Add(new VisualElement());
            var g = BuilderGrid.For(800f);
            BuilderGrid.Apply(page, g);

            float half = g.Gap / 2f;
            Assert.AreEqual(g.Side - half, page.style.paddingLeft.value.value);
            Assert.AreEqual(g.Side - half, page.style.paddingRight.value.value);
            Assert.AreEqual(Wrap.Wrap, page.style.flexWrap.value);
            foreach (var tile in page.Children())
            {
                Assert.AreEqual(g.TileWidth, tile.style.width.value.value);
                Assert.AreEqual(half, tile.style.marginLeft.value.value);
                Assert.AreEqual(half, tile.style.marginRight.value.value);
            }
            // Page padding plus three tiles with their margins is exactly one row.
            float row = 2 * (g.Side - half) + BuilderGrid.Columns * (g.TileWidth + g.Gap);
            Assert.AreEqual(g.RowWidth, row, 0.001f);
        }

        // ── Recipes (#812): same grid, wider natural card ────────────────────

        [Test]
        public void NaturalWidth_DefaultsToTheBuilders_SoTheBuilderIsUnchanged()
        {
            foreach (float w in new[] { 300f, 360f, 420f, 600f, 800f, 1200f })
            {
                var a = BuilderGrid.For(w); var b = BuilderGrid.For(w, BuilderGrid.NaturalWidth);
                Assert.AreEqual(a.TileWidth, b.TileWidth, $"width {w}");
                Assert.AreEqual(a.Gap, b.Gap, $"width {w}");
                Assert.AreEqual(a.Side, b.Side, $"width {w}");
            }
        }

        [Test]
        public void RecipeCards_StopAtTheirNaturalWidth_AndShrinkOnAPhone()
        {
            var wide = BuilderGrid.For(1200f, RecipeMenu.CardWidth);
            Assert.AreEqual(RecipeMenu.CardWidth, wide.TileWidth, "landscape: natural width, group centred");
            Assert.LessOrEqual(wide.RowWidth, 1200f);

            foreach (float w in new[] { 340f, 360f, 380f, 420f })
            {
                var g = BuilderGrid.For(w, RecipeMenu.CardWidth);
                Assert.Less(g.TileWidth, RecipeMenu.CardWidth, $"portrait {w}");
                Assert.LessOrEqual(g.RowWidth, w, $"three cards fit in {w}");
            }
            Assert.AreEqual(RecipeMenu.CardWidth, BuilderGrid.For(float.NaN, RecipeMenu.CardWidth).TileWidth);
        }
    }
}
