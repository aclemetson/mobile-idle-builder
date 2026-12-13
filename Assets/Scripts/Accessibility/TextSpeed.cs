namespace MobileIdleBuilder
{
    /// <summary>
    /// Settings > Accessibility > Text speed (#809): how fast dialogue lines appear, letter by letter. Four steps,
    /// Slow to Instant. Instant shows the whole line at once, exactly like the dialogue box did before the reveal.
    /// Speeds are grapheme clusters per second (what a reader sees as one letter), before the language's
    /// <c>revealScale</c> from languages.json. Pure, like <see cref="TextSize"/>.
    /// </summary>
    public static class TextSpeed
    {
        public const int Slow = 0, Normal = 1, Fast = 2, Instant = 3;
        public const int Steps = 4;

        /// <summary>Letters (grapheme clusters) per second for each step. 0 = everything at once.</summary>
        public static readonly float[] CharsPerSecond = { 20f, 40f, 80f, 0f };

        /// <summary>A stored step brought back into range (an unknown value reads as Normal).</summary>
        public static int Clamp(int step) => step >= Slow && step <= Instant ? step : Normal;

        public static bool IsInstant(int step) => Clamp(step) == Instant;

        /// <summary>
        /// Reveal speed for <paramref name="step"/> in a language whose <c>revealScale</c> is
        /// <paramref name="languageScale"/> (dense scripts such as Chinese can reveal fewer per second). 0 = instant.
        /// </summary>
        public static float For(int step, float languageScale = 1f)
        {
            float cps = CharsPerSecond[Clamp(step)];
            if (cps <= 0f) return 0f;
            return cps * (languageScale > 0f ? languageScale : 1f);
        }
    }
}
