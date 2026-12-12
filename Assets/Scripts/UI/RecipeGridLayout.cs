namespace MobileIdleBuilder
{
    /// <summary>
    /// The building card's Recipe tab grid (#908): cards in <see cref="Columns"/> even columns. The grid lays rows
    /// out with <c>justify-content: space-between</c>, so the last row is padded with invisible filler cards to keep
    /// its cards under the columns above (one or two cards would otherwise spread out or hug the left edge).
    /// </summary>
    public static class RecipeGridLayout
    {
        /// <summary>Cards per row. Matches <c>.recipe-grid &gt; *</c> in GameHUD.uss (width 32%, 2% gaps).</summary>
        public const int Columns = 3;

        /// <summary>Invisible cards that complete the last row of <paramref name="cards"/> (0 when it is full).</summary>
        public static int Fillers(int cards, int columns = Columns)
        {
            if (cards <= 0 || columns <= 1) return 0;
            int rest = cards % columns;
            return rest == 0 ? 0 : columns - rest;
        }
    }
}
