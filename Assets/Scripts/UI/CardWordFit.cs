using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Card text wraps between words, never inside one (owner playtest 2026-12-22: "Neutro / n"). Unity only splits a
    /// word when that word alone is wider than the label, so a card label whose longest word does not fit gets a smaller
    /// font, just enough for that word (never below <see cref="MinScale"/> of its own size); wrapping then happens at
    /// spaces only. Covers every Label inside a card or tile (an ancestor class containing "card" or "tile"), including
    /// cards built later: a light rescan once a second picks up new labels, each label is looked at once.
    /// </summary>
    public static class CardWordFit
    {
        public const float MinScale = 0.6f;
        const string Seen = "word-fit--seen";
        const int AncestorDepth = 4;

        sealed class BaseSize { public float Value; }
        static readonly ConditionalWeakTable<Label, BaseSize> s_base = new();

        public static void Attach(VisualElement root)
        {
            if (root == null) return;
            Scan(root);
            root.schedule.Execute(() => Scan(root)).Every(1000);
        }

        static void Scan(VisualElement root) =>
            root.Query<Label>().ForEach(l =>
            {
                if (l.ClassListContains(Seen)) return;
                l.AddToClassList(Seen);
                if (!InCard(l)) return;
                l.RegisterCallback<GeometryChangedEvent>(OnLayout);
                l.parent?.RegisterCallback<GeometryChangedEvent>(OnParentLayout);
                l.RegisterValueChangedCallback(OnText);
                Fit(l);
            });

        static bool InCard(VisualElement e)
        {
            for (int i = 0; i < AncestorDepth && e != null; i++, e = e.parent)
                foreach (var c in e.GetClasses())
                    if (c.IndexOf("card", StringComparison.Ordinal) >= 0 || c.IndexOf("tile", StringComparison.Ordinal) >= 0)
                        return true;
            return false;
        }

        static void OnLayout(GeometryChangedEvent e) => Fit(e.currentTarget as Label);

        // A card that widens (rotation, a panel opening) gives its labels more room; refit them.
        static void OnParentLayout(GeometryChangedEvent e)
        {
            if (e.currentTarget is not VisualElement p) return;
            foreach (var child in p.Children())
                if (child is Label l && l.ClassListContains(Seen)) Fit(l);
        }
        static void OnText(ChangeEvent<string> e) => Fit(e.currentTarget as Label);

        static void Fit(Label label)
        {
            if (label == null || label.panel == null || string.IsNullOrEmpty(label.text)) return;
            float width = AvailableWidth(label);
            float current = label.resolvedStyle.fontSize;
            if (float.IsNaN(width) || width <= 1f || current <= 0f) return;

            var b = s_base.GetOrCreateValue(label);
            if (b.Value <= 0f) b.Value = current;

            float widest = 0f;
            foreach (var word in label.text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
                if (word.IndexOf('<') < 0)   // rich-text tags are not words
                    widest = Mathf.Max(widest, label.MeasureTextSize(word, 0, VisualElement.MeasureMode.Undefined, 0,
                                                                     VisualElement.MeasureMode.Undefined).x);
            if (widest <= 0f) return;

            float target = TargetSize(b.Value, current, widest, width);
            if (Mathf.Abs(target - current) < 0.5f) return;
            if (Mathf.Approximately(target, b.Value)) label.style.fontSize = StyleKeyword.Null;
            else label.style.fontSize = target;
        }

        /// <summary>
        /// The room the card gives the label: its parent's inner width less the label's own margins, padding and borders.
        /// Not the label's own width, which follows its text when the label is sized to its content: a shrunken font
        /// then shrank the label, and a word that fits never got its size back (Build menu "Harvester", 2026-12-22).
        /// In a row with an icon beside it this over-counts, which can only shrink less.
        /// </summary>
        static float AvailableWidth(Label label)
        {
            var p = label.parent;
            if (p == null) return label.contentRect.width;
            var s = label.resolvedStyle;
            return p.contentRect.width - s.marginLeft - s.marginRight - s.paddingLeft - s.paddingRight
                   - s.borderLeftWidth - s.borderRightWidth;
        }

        /// <summary>
        /// The font size that makes the widest word (measured at <paramref name="current"/>) fit <paramref name="width"/>,
        /// with a little slack: the label's own size when it already fits, never below <see cref="MinScale"/> of it.
        /// </summary>
        public static float TargetSize(float baseSize, float current, float widestAtCurrent, float width)
        {
            float widestAtBase = widestAtCurrent * baseSize / current;
            if (widestAtBase <= width * 0.98f) return baseSize;
            return Mathf.Max(baseSize * MinScale, Mathf.Floor(baseSize * width * 0.96f / widestAtBase));
        }
    }
}
