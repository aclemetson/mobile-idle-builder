using System;
using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Pictures for the research tree's same-size tiles (p15, owner 2026-12-17). <see cref="ResearchSO.icon"/> is set
    /// by GameDataImporter, in this order: an explicit <c>icon_path</c>; the research's <c>icon</c> field (an item or
    /// building id, or an asset path); <c>Assets/Art/Icons/Research/{id}.png</c>; then <see cref="DefaultSource"/>.
    /// A research still without a sprite draws <see cref="FallbackGlyph"/> instead. Pure (tested).
    /// </summary>
    public static class ResearchIcons
    {
        /// <summary>Folder for art made for research only (one PNG per research id, 256x256 like the item icons).</summary>
        public const string Dir = "Assets/Art/Icons/Research";

        public enum SourceKind { None, Item, Building }

        /// <summary>
        /// The default picture: the LAST unlocked item whose icon is a real render (the newest thing the research
        /// gives, not a placeholder letter tile), else the FIRST unlocked building that has an icon.
        /// </summary>
        public static (SourceKind kind, string id) DefaultSource(IReadOnlyList<string> unlockedItems, Func<string, bool> itemHasRender,
                                                                 IReadOnlyList<string> unlockedBuildings, Func<string, bool> buildingHasIcon)
        {
            if (unlockedItems != null && itemHasRender != null)
                for (int i = unlockedItems.Count - 1; i >= 0; i--)
                    if (!string.IsNullOrEmpty(unlockedItems[i]) && itemHasRender(unlockedItems[i]))
                        return (SourceKind.Item, unlockedItems[i]);
            if (unlockedBuildings != null && buildingHasIcon != null)
                foreach (var b in unlockedBuildings)
                    if (!string.IsNullOrEmpty(b) && buildingHasIcon(b))
                        return (SourceKind.Building, b);
            return (SourceKind.None, null);
        }

        /// <summary>
        /// The vector glyph a tile draws while the research has no sprite (the improvement lines whose Blender icons
        /// wait for the owner's style pick): belts for belt research, the Build glyph for build area, a gear for wear,
        /// else the Research flask.
        /// </summary>
        public static GlyphIcon.Kind FallbackGlyph(ResearchSO r)
        {
            if (r?.effects != null)
                foreach (var e in r.effects)
                    switch (e.type)
                    {
                        case ResearchEffectType.ConveyorSpeed:
                        case ResearchEffectType.OverpassSpan:
                        case ResearchEffectType.BeltFilters:
                            return GlyphIcon.Kind.Belt;
                        case ResearchEffectType.BuildArea:
                            return GlyphIcon.Kind.Build;
                        case ResearchEffectType.CrewWearReduction:
                            return GlyphIcon.Kind.Settings;
                    }
            return GlyphIcon.Kind.Research;
        }

        static readonly string[] Romans = { "", "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X",
                                            "XI", "XII", "XIII", "XIV", "XV", "XVI", "XVII", "XVIII", "XIX", "XX" };

        /// <summary>1 -> "I" ... 20 -> "XX"; anything else as digits ("" for 0 or less).</summary>
        public static string Roman(int n) => n <= 0 ? "" : n < Romans.Length ? Romans[n] : n.ToString();

        static int ParseRoman(string s)
        {
            for (int i = 1; i < Romans.Length; i++)
                if (string.Equals(Romans[i], s, StringComparison.OrdinalIgnoreCase)) return i;
            return 0;
        }

        /// <summary>
        /// The level of a research in an improvement line, from its id: "transportation_3" = 3,
        /// "surplus_containment_iii" = 3, and a line's first one without a suffix ("surplus_containment", when
        /// "surplus_containment_ii" exists) = 1. 0 for a research that is not part of a numbered line.
        /// </summary>
        public static int LineLevel(string id, ICollection<string> allIds)
        {
            if (string.IsNullOrEmpty(id)) return 0;
            int cut = id.LastIndexOf('_');
            if (cut > 0 && cut < id.Length - 1)
            {
                string tail = id.Substring(cut + 1);
                if (int.TryParse(tail, out int n) && n > 0) return n;
                int roman = ParseRoman(tail);
                // "_i" alone could be a word ending; only count it when the line goes on ("_ii" exists).
                if (roman > 1 || (roman == 1 && allIds != null && allIds.Contains(id.Substring(0, cut) + "_ii"))) return roman;
            }
            if (allIds != null && (allIds.Contains(id + "_ii") || allIds.Contains(id + "_2"))) return 1;
            return 0;
        }
    }
}
