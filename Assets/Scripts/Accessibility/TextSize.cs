using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Settings > Accessibility > Text size (p3). Four steps, Small to Extra large. The HUD's text sizes all come from
    /// the four <c>--font-size-*</c> tokens in <c>tokens.uss</c>, so a step is one class on the HUD root
    /// (<c>text-size--0</c> .. <c>text-size--3</c>) that redefines those tokens for everything under it. Only text
    /// grows; buttons and panels keep their size. The top bar keeps the normal sizes (it has no room to spare,
    /// <c>TopBarLayoutTests</c>). Pure apart from the class toggle, which is plain UI Toolkit.
    /// </summary>
    public static class TextSize
    {
        public const int Small = 0, Normal = 1, Large = 2, ExtraLarge = 3;
        public const int Steps = 4;
        public const string ClassPrefix = "text-size--";

        /// <summary>How much each step scales the font tokens (matches the classes in tokens.uss).</summary>
        public static readonly float[] Factors = { 0.85f, 1f, 1.2f, 1.4f };

        /// <summary>A stored step brought back into range (an unknown value reads as Normal).</summary>
        public static int Clamp(int step) => step >= Small && step <= ExtraLarge ? step : Normal;

        public static string ClassFor(int step) => ClassPrefix + Clamp(step);

        /// <summary>Puts exactly one text-size class on <paramref name="root"/>.</summary>
        public static void Apply(VisualElement root, int step)
        {
            if (root == null) return;
            int s = Clamp(step);
            for (int i = 0; i < Steps; i++)
                root.EnableInClassList(ClassPrefix + i, i == s);
        }

        /// <summary>The step whose class is on <paramref name="root"/>, or Normal when none is.</summary>
        public static int On(VisualElement root)
        {
            if (root != null)
                for (int i = 0; i < Steps; i++)
                    if (root.ClassListContains(ClassPrefix + i)) return i;
            return Normal;
        }
    }
}
