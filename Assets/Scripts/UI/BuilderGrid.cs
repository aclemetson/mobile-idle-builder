using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Card grid shared by the Build menu (#775) and the Recipes menu (#812): always <see cref="Columns"/> tiles a
    /// row. Tiles grow to their natural width (<see cref="NaturalWidth"/> unless one is passed) at most (so landscape doesn't stretch them) and shrink to fit a narrow portrait panel. The space left over is
    /// split equally between the tiles and beside them (at most <see cref="MaxGap"/> each); anything beyond that
    /// goes to both sides equally, so the group stays centred. The last row keeps the same columns.
    ///
    /// The width comes from the ScrollView's viewport, which narrows when the vertical scroller appears. With the
    /// fixed 148px tiles of #719, that scroller (a tab long enough to scroll, e.g. Chemistry after Carbon) pushed
    /// the third tile onto the next row and every row showed two.
    /// </summary>
    public static class BuilderGrid
    {
        public const int Columns = 3;
        public const float NaturalWidth = 168f;
        public const float MinGap = 8f;
        public const float MaxGap = 32f;

        public readonly struct Layout
        {
            public readonly float TileWidth;   // each tile
            public readonly float Gap;         // between neighbouring tiles
            public readonly float Side;        // before the first and after the last column

            public Layout(float tileWidth, float gap, float side)
            {
                TileWidth = tileWidth;
                Gap = gap;
                Side = side;
            }

            /// <summary>Width one full row takes: never more than the width it was made for.</summary>
            public float RowWidth => 2f * Side + Columns * TileWidth + (Columns - 1) * Gap;
        }

        /// <summary>
        /// Layout for a page <paramref name="width"/> wide, with tiles at most <paramref name="naturalWidth"/>
        /// (the Builder's 168 by default; Recipes cards are wider). Whole pixels, rounded down, with one pixel kept
        /// spare, so pixel snapping can never push a row over the width and wrap it early.
        /// </summary>
        public static Layout For(float width, float naturalWidth = NaturalWidth)
        {
            if (float.IsNaN(width) || width <= 1f) return new Layout(naturalWidth, MinGap, 0f);
            width = Mathf.Floor(width) - 1f;

            // Columns tiles and Columns + 1 equal spaces (both sides count as one each).
            float fit  = (width - (Columns + 1) * MinGap) / Columns;
            float tile = Mathf.Max(1f, Mathf.Floor(Mathf.Min(naturalWidth, fit)));
            float gap  = Mathf.Floor(Mathf.Clamp((width - Columns * tile) / (Columns + 1), 0f, MaxGap));
            float side = Mathf.Max(0f, Mathf.Floor((width - Columns * tile - (Columns - 1) * gap) / 2f));
            return new Layout(tile, gap, side);
        }

        /// <summary>
        /// Writes <paramref name="layout"/> onto a page of tiles: the page's side padding and each tile's width and
        /// margins (half a gap each side, so neighbours sit one gap apart and the page padding makes up the rest).
        /// </summary>
        public static void Apply(VisualElement page, Layout layout)
        {
            if (page == null) return;
            float half = layout.Gap / 2f;
            float pad  = Mathf.Max(0f, layout.Side - half);
            page.style.paddingLeft  = pad;
            page.style.paddingRight = pad;
            page.style.flexWrap     = Wrap.Wrap;
            page.style.justifyContent = Justify.FlexStart;
            foreach (var tile in page.Children())
            {
                tile.style.width       = layout.TileWidth;
                tile.style.marginLeft  = half;
                tile.style.marginRight = half;
            }
        }
    }
}
