using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using MobileIdleBuilder.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.TextCore.Text;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Every symbol typed in UI text must come from a font the game ships: the HUD's default font or our icon font. A
    /// symbol only the phone's own fonts have can come out blank (the drawer handle's three lines did, 0.8.17).
    /// </summary>
    public class UiGlyphCoverageTests
    {
        /// <summary>Symbols seen drawn by the HUD's default font (NotInter) in the running game. Look before adding one.</summary>
        const string DefaultFontHas = "\u2013\u2014\u2018\u2019\u201C\u201D\u2022\u2026←↑→↓−∞≈○★⚠⬆✓◆⁰⁺⁻₁₂₃₄₆₈";

        static FontAsset IconFont => AssetDatabase.LoadAssetAtPath<FontAsset>(CurrencyIconFontBuilder.FontAssetPath);

        [Test]
        public void TheIconFont_HoldsEverySymbolItIsBuiltFrom()
        {
            var font = IconFont;
            foreach (uint c in CurrencyIconFontBuilder.CodePoints(CurrencyIconFontBuilder.Symbols + CurrencyIconFontBuilder.HudSymbols))
                Assert.IsTrue(font.characterLookupTable.ContainsKey(c), $"U+{c:X4}: run MobileIdleBuilder > Build Currency Icon Font");
        }

        [Test]
        public void EverySymbolInUiText_IsInAFontTheGameShips()
        {
            var ok = new HashSet<uint>(CurrencyIconFontBuilder.CodePoints(DefaultFontHas));
            ok.UnionWith(IconFont.characterLookupTable.Keys);

            var bad = new List<string>();
            foreach (var (where, text) in UiStrings())
                foreach (uint c in CurrencyIconFontBuilder.CodePoints(text))
                    if (c >= 0x2010 && !ok.Contains(c) && c != 0xFE0F) bad.Add($"U+{c:X4} in {where}");
            CollectionAssert.IsEmpty(bad.Distinct(), "draw it (GlyphIcon) or add it to scripts/currency_icons/build_font.py");
        }

        [TestCase("A\U0001F3C6B", 3)]
        [TestCase("▶ Watch", 7)]
        public void CodePoints_CountsAnEmojiOnce(string text, int count) =>
            Assert.AreEqual(count, CurrencyIconFontBuilder.CodePoints(text).Length);

        static IEnumerable<(string where, string text)> UiStrings()
        {
            foreach (var f in Directory.GetFiles("Assets/UI", "*.uxml", SearchOption.AllDirectories))
                foreach (Match m in Regex.Matches(File.ReadAllText(f), "text=\"([^\"]*)\""))
                    yield return (Path.GetFileName(f), m.Groups[1].Value);

            foreach (var f in Directory.GetFiles("Assets/Resources/Localization/Data", "*.json"))
                yield return (Path.GetFileName(f), File.ReadAllText(f));

            foreach (var f in Directory.GetFiles("Assets/Scripts", "*.cs", SearchOption.AllDirectories))
            {
                string path = f.Replace('\\', '/');
                if (path.Contains("/Tests/") || path.Contains("/PlayModeTests/") || path.Contains("/Editor/")) continue;
                int line = 0;
                foreach (var raw in File.ReadLines(f))
                {
                    line++;
                    if (raw.TrimStart().StartsWith("//")) continue;
                    foreach (Match m in Regex.Matches(raw, "//.*$|\"((?:[^\"\\\\]|\\\\.)*)\""))
                        if (m.Groups[1].Success)
                            yield return ($"{Path.GetFileName(f)}:{line}", Unescape(m.Groups[1].Value));
                }
            }
        }

        static string Unescape(string s) =>
            Regex.Replace(s, @"\\u([0-9A-Fa-f]{4})|\\U([0-9A-Fa-f]{8})", m => m.Groups[1].Success
                ? ((char)System.Convert.ToInt32(m.Groups[1].Value, 16)).ToString()
                : char.ConvertFromUtf32(System.Convert.ToInt32(m.Groups[2].Value, 16)));
    }
}
