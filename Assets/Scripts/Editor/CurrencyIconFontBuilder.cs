using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace MobileIdleBuilder.Editor
{
    /// <summary>
    /// Bakes Assets/Fonts/CurrencyIcons.ttf (from scripts/currency_icons/build_font.py) into a static font
    /// asset and makes it the HUD's fallback font, so the currency symbols (and the other symbols HUD text uses) come from the game on every
    /// device instead of whatever fonts the OS has (#165). Static so play sessions don't dirty the asset.
    /// </summary>
    public static class CurrencyIconFontBuilder
    {
        public const string Symbols         = "◈✦♦⚡";   // entropy, Higgs Bosons (prestige), crystal, power
        /// <summary>Other symbols HUD text types that the default font lacks (UiGlyphCoverageTests finds new ones).</summary>
        public const string HudSymbols      = "▶⏳◉⚗⚛✉🎁🎬🏆💧📥📦🔬🧪";
        public const string FontPath        = "Assets/Fonts/CurrencyIcons.ttf";
        public const string FontAssetPath   = "Assets/Fonts/CurrencyIcons SDF.asset";
        public const string TextSettingsPath = "Assets/Data/settings/gamePanelTextSettings.asset";
        public const string TmpFontAssetPath = "Assets/Resources/Fonts/CurrencyIcons TMP SDF.asset";
        const string PanelSettingsPath      = "Assets/Data/settings/gamePanelSettings.asset";

        [MenuItem("MobileIdleBuilder/Build Currency Icon Font")]
        public static void Build()
        {
            var importer = (TrueTypeFontImporter)AssetImporter.GetAtPath(FontPath);
            if (importer == null)
            {
                Debug.LogError($"[CurrencyIcons] {FontPath} not found. Run scripts/currency_icons/build_font.py first.");
                return;
            }
            // Only when needed: baking straight after a reimport read freed font data and crashed the Editor.
            if (!importer.includeFontData)
            {
                importer.includeFontData = true;
                importer.SaveAndReimport();
            }

            var font = AssetDatabase.LoadAssetAtPath<Font>(FontPath);
            // A high sampling size with wide padding keeps the fine gaps in the gem and the Demon's chamber
            // crisp when the distance field is drawn at 13px.
            var fontAsset = FontAsset.CreateFontAsset(font, 96, 12, GlyphRenderMode.SDFAA, 1024, 512,
                                                      AtlasPopulationMode.Dynamic, false);
            fontAsset.name = "CurrencyIcons SDF";
            // TryAddCharacters cuts a code point to 16 bits, so an emoji is baked through the private-use code the font
            // also maps to its glyph (build_font.py), then registered under its real code point.
            var points = CodePoints(Symbols + HudSymbols);
            if (!fontAsset.TryAddCharacters(System.Array.ConvertAll(points, c => c & 0xFFFF), out uint[] missing))
            {
                Debug.LogError("[CurrencyIcons] Not added: " +
                               string.Join(" ", System.Array.ConvertAll(missing ?? new uint[0], c => $"U+{c:X4}")));
                return;
            }
            foreach (uint c in points)
                if (c > 0xFFFF)
                    fontAsset.characterTable.Add(new Character(c, fontAsset, fontAsset.characterLookupTable[c & 0xFFFF].glyph));
            fontAsset.ReadFontAssetDefinition();
            fontAsset.atlasPopulationMode = AtlasPopulationMode.Static;

            if (AssetDatabase.LoadAssetAtPath<FontAsset>(FontAssetPath) != null)
                AssetDatabase.DeleteAsset(FontAssetPath);
            AssetDatabase.CreateAsset(fontAsset, FontAssetPath);
            foreach (var atlas in fontAsset.atlasTextures)
            {
                atlas.name = "CurrencyIcons Atlas";
                AssetDatabase.AddObjectToAsset(atlas, fontAsset);
            }
            fontAsset.material.name = "CurrencyIcons Material";
            AssetDatabase.AddObjectToAsset(fontAsset.material, fontAsset);
            EditorUtility.SetDirty(fontAsset);

            var settings = AssetDatabase.LoadAssetAtPath<PanelTextSettings>(TextSettingsPath);
            if (settings == null)
            {
                settings = ScriptableObject.CreateInstance<PanelTextSettings>();
                AssetDatabase.CreateAsset(settings, TextSettingsPath);
            }
            settings.fallbackFontAssets = new System.Collections.Generic.List<FontAsset> { fontAsset };
            EditorUtility.SetDirty(settings);

            var panel = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelSettingsPath);
            panel.textSettings = settings;   // only the text settings: the saved scale (2) is intentional, leave it
            EditorUtility.SetDirty(panel);

            RefreshTmpFallback();

            AssetDatabase.SaveAssets();
            Debug.Log($"[CurrencyIcons] Built {FontAssetPath} and wired it into {PanelSettingsPath}.");
        }

        /// <summary>The code points of <paramref name="text"/>: an emoji is one, though it is two chars in a string.</summary>
        public static uint[] CodePoints(string text)
        {
            var points = new System.Collections.Generic.List<uint>();
            for (int i = 0; i < text.Length; i += char.IsSurrogatePair(text, i) ? 2 : 1)
                points.Add((uint)char.ConvertToUtf32(text, i));
            return points.ToArray();
        }

        /// <summary>
        /// The world-space popups (Exo 2 Bold) fall back to a dynamic TMP copy of the same font. Its atlas keeps the
        /// glyphs it already rendered, so a redrawn symbol only shows there once that data is cleared and re-added.
        /// </summary>
        static void RefreshTmpFallback()
        {
            var tmp = AssetDatabase.LoadAssetAtPath<TMPro.TMP_FontAsset>(TmpFontAssetPath);
            if (tmp == null)
            {
                Debug.LogWarning($"[CurrencyIcons] {TmpFontAssetPath} not found; the popups keep their old glyphs.");
                return;
            }
            tmp.ClearFontAssetData(true);
            if (!tmp.TryAddCharacters(Symbols, out string missing))
                Debug.LogError($"[CurrencyIcons] The TMP fallback is missing '{missing}'.");
            EditorUtility.SetDirty(tmp);
        }
    }
}
