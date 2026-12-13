using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Where the notification banner goes while the building inspector is open, so it covers no other UI
    /// (an upgrade's banner used to sit over the top bar and, when taller than it, over Physics' power strip).
    /// Pure (rects in panel coordinates) so EditMode tests need no panel.
    /// <para>
    /// Candidates, first that fits wins: just above the inspector, just below it, then just under the top HUD
    /// (top bar and its status strips). A spot fits when it stays inside <c>area</c> and overlaps none of
    /// <c>avoid</c>; when only things on its right are in the way (the belt button in the corner) it is narrowed
    /// to end before them, if it keeps at least <see cref="MinWidth"/>. Null when nothing fits.
    /// </para>
    /// </summary>
    public static class BannerSlot
    {
        /// <summary>Narrowest the banner may get to clear a corner button.</summary>
        public const float MinWidth = 220f;

        /// <param name="area">Where the banner may go: the HUD less its side insets.</param>
        /// <param name="height">The banner's height.</param>
        /// <param name="gap">Space kept from the inspector, the top HUD and anything it narrows for.</param>
        /// <param name="inspector">The open inspector's bounds.</param>
        /// <param name="belowTopY">The bottom of the top bar and its visible status strips.</param>
        /// <param name="avoid">Everything visible the banner must not cover (inspector included).</param>
        public static Rect? Pick(Rect area, float height, float gap, Rect inspector, float belowTopY, IReadOnlyList<Rect> avoid)
        {
            if (height <= 0f || area.width <= 0f) return null;
            float[] tops =
            {
                inspector.yMin - gap - height,   // above the inspector (a short bottom sheet leaves the map free there)
                inspector.yMax + gap,            // below it (a top-right card such as a generator's)
                belowTopY + gap,                 // under the top HUD
            };
            foreach (float y in tops)
            {
                var r = Fit(new Rect(area.xMin, y, area.width, height), area, gap, avoid);
                if (r.HasValue) return r;
            }
            return null;
        }

        static Rect? Fit(Rect r, Rect area, float gap, IReadOnlyList<Rect> avoid)
        {
            if (r.yMin < area.yMin || r.yMax > area.yMax) return null;

            // Narrow from the right for whatever overlaps, as long as all of it starts right of the banner's start.
            float right = r.xMax;
            if (avoid != null)
                foreach (var a in avoid)
                {
                    if (!a.Overlaps(r)) continue;
                    if (a.xMin - gap <= r.xMin) return null;          // in the way on the left or across: no fit
                    right = Mathf.Min(right, a.xMin - gap);
                }
            if (right - r.xMin < MinWidth) return null;
            var fitted = new Rect(r.xMin, r.yMin, right - r.xMin, r.height);

            // Narrowing can't bring a new overlap, but check once so a fit never covers anything.
            if (avoid != null)
                foreach (var a in avoid)
                    if (a.Overlaps(fitted)) return null;
            return fitted;
        }
    }
}
