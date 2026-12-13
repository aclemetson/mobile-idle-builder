using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Keeps a ScrollView from being dragged past its content (owner 2026-12-12: menus pulled past the text and
    /// sprang back). Every ScrollView here is already Clamped, but when a list is shorter than its window Unity gives
    /// the scroller a negative high value (content height minus window height), and its touch code clamps the drag
    /// between low and high whichever way round they are: a finger could pull the list down by the gap, and the next
    /// layout snapped it back. Lifting a negative high value to 0 after every layout leaves nothing to drag.
    /// Long lists are untouched; they already stop at both ends.
    /// </summary>
    public static class ScrollEnds
    {
        /// <summary>Every ScrollView under <paramref name="root"/> (call once the tree is built).</summary>
        public static void ClampAll(VisualElement root) => root?.Query<ScrollView>().ForEach(Clamp);

        /// <summary>One ScrollView, e.g. one built in code after <see cref="ClampAll"/> ran. Safe to call twice.</summary>
        public static void Clamp(ScrollView scroll)
        {
            if (scroll == null) return;
            // A static method is the same callback each time, so a second call does not register it twice.
            scroll.contentContainer.RegisterCallback<GeometryChangedEvent>(OnLayout);
            scroll.contentViewport.RegisterCallback<GeometryChangedEvent>(OnLayout);
            Fix(scroll);
        }

        // Registered after the ScrollView's own layout callbacks, so it runs after Unity has set the scrollers.
        static void OnLayout(GeometryChangedEvent e) =>
            Fix((e.currentTarget as VisualElement)?.GetFirstAncestorOfType<ScrollView>());

        /// <summary>Lifts a negative scroller range (content shorter than the window) to 0.</summary>
        internal static void Fix(ScrollView scroll)
        {
            if (scroll == null) return;
            if (scroll.verticalScroller.highValue   < 0f) scroll.verticalScroller.highValue   = 0f;
            if (scroll.horizontalScroller.highValue < 0f) scroll.horizontalScroller.highValue = 0f;
        }
    }
}
