using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// #809: dialogue lines appear letter by letter (TextReveal) at the player's Text speed (TextSpeed), in every
    /// script: steps are grapheme clusters, in reading order, tags never counted, joining scripts never cut
    /// mid-word.
    /// </summary>
    public class TextRevealTests
    {
        /// <summary>The source text shown with <paramref name="k"/> clusters revealed (everything before the hidden part).</summary>
        static string VisibleAt(string text, int k) => text.Substring(0, CutAt(text, k));

        static int CutAt(string text, int k)
        {
            var r = new TextReveal(text);
            r.ShowUpTo(k);
            return r.CutIndex;
        }

        static int Count(string text) => new TextReveal(text).Count;

        // ── Clusters ─────────────────────────────────────────────────────────

        [Test]
        public void CombiningAccent_IsOneStep()
        {
            Assert.AreEqual(4, Count("Café"));                 // C a f é(e + U+0301)
            Assert.AreEqual("Caf", VisibleAt("Café", 3), "the accent is never left off its letter");
            Assert.AreEqual("Café", VisibleAt("Café", 4));
        }

        [Test]
        public void Emoji_SurrogatePairs_ZwjFamilies_SkinTones_Flags_AreOneStepEach()
        {
            Assert.AreEqual(3, Count("a😀b"), "surrogate pair");
            Assert.AreEqual(1, Count("👨‍👩‍👧"), "family (ZWJ sequence)");
            Assert.AreEqual(1, Count("👍🏽"), "thumbs up + skin tone");
            Assert.AreEqual(2, Count("🇪🇸🇫🇷"), "two flags (ES, FR)");
            Assert.AreEqual(1, Count("❤️"), "heart + variation selector");
        }

        [Test]
        public void HindiConjunct_AndThaiVowel_StayWhole()
        {
            Assert.AreEqual(1, Count("क्षि"), "kṣi: the virama joins the next consonant");
            Assert.AreEqual(2, Count("กิน"), "Thai: the vowel mark stays on its consonant");
        }

        [Test]
        public void NoStep_EverCutsAString_InsideASurrogatePair()
        {
            string text = "x👨‍👩 🇪🇸 é क्ष";
            var r = new TextReveal(text);
            for (int k = 0; k <= r.Count; k++)
            {
                int cut = CutAt(text, k);
                if (cut > 0 && cut < text.Length)
                {
                    Assert.IsFalse(char.IsLowSurrogate(text[cut]), $"step {k} cuts a surrogate pair");
                    Assert.AreNotEqual('‍', text[cut], $"step {k} cuts at a ZWJ");
                    Assert.IsFalse(char.GetUnicodeCategory(text[cut]) == System.Globalization.UnicodeCategory.NonSpacingMark,
                                   $"step {k} leaves a combining mark behind");
                }
            }
        }

        // ── Right to left, joining scripts ───────────────────────────────────

        [Test]
        public void Hebrew_StepsInReadingOrder_LetterByLetter()
        {
            string shalom = "שלום";   // שלום, stored in reading order
            Assert.AreEqual(4, Count(shalom));
            Assert.AreEqual("ש", VisibleAt(shalom, 1), "the first letter read (rightmost on screen) comes first");
            Assert.AreEqual("של", VisibleAt(shalom, 2));
        }

        [Test]
        public void Arabic_StepsInReadingOrder_AndOnlyShowsWholeWords()
        {
            string line = "مرحبا بك";   // مرحبا بك
            var r = new TextReveal(line);
            Assert.AreEqual(8, r.Count, "every letter is a step (the timing stays per letter)");
            Assert.AreEqual("", VisibleAt(line, 3), "half a joined word is never shown: its letters would change shape");
            Assert.AreEqual("مرحبا", VisibleAt(line, 5), "the first word, whole");
            Assert.AreEqual("مرحبا ", VisibleAt(line, 6));
            Assert.AreEqual(line, VisibleAt(line, 8));
        }

        [Test]
        public void Arabic_WithANumberAndLatin_InReadingOrder()
        {
            string line = "لديك 40 ATP";   // لديك 40 ATP
            Assert.AreEqual("لديك 4", VisibleAt(line, 6), "digits appear one by one after the Arabic word");
            Assert.AreEqual("لديك 40 A", VisibleAt(line, 9));
            Assert.AreEqual("", VisibleAt(line, 2));
        }

        [Test]
        public void Arabic_LetterWithHarakat_IsOneStep()
        {
            Assert.AreEqual(2, Count("بَت"), "the fatha stays on its letter");
        }

        // ── Tags and tokens ──────────────────────────────────────────────────

        [Test]
        public void RichTextTags_AreSkipped_AndNeverCounted()
        {
            string text = "<b>Hi</b> <color=#ff0000>you</color>";
            Assert.AreEqual(6, Count(text));   // H i ␠ y o u
            Assert.AreEqual("<b>H", VisibleAt(text, 1));
            Assert.AreEqual("<b>Hi</b> <color=#ff0000>y", VisibleAt(text, 4));
        }

        [Test]
        public void AngleBracketThatIsNotATag_IsText()
        {
            Assert.AreEqual(4, Count("a <3"));
            Assert.AreEqual(5, Count("1 < 2"));
        }

        [Test]
        public void Tokens_AreResolvedBeforeTheReveal()
        {
            string resolved = DialogueTokens.Resolve("Sells for $helium_4.value.", (kind, id, prop) =>
                kind == "item" && id == "helium_4" && prop == "value" ? "40" : null);
            Assert.AreEqual("Sells for 40.", resolved);
            Assert.AreEqual("Sells for 4", VisibleAt(resolved, 11), "the number appears letter by letter, never the token");
        }

        [Test]
        public void Markup_AClosingColourInTheHiddenPart_CannotShowTheRest()
        {
            var r = new TextReveal("<color=#ff0000>red</color> plain");
            r.ShowUpTo(1);
            Assert.AreEqual("<color=#ff0000>r" + TextReveal.HideTag + "ed plain", r.Markup());
        }

        [Test]
        public void Markup_HidesTheRest_WithoutMovingAnything()
        {
            var r = new TextReveal("Hello there");
            Assert.AreEqual(TextReveal.HideTag + "Hello there", r.Markup(), "the whole line is laid out from the first frame");
            r.Advance(1f, 3f);
            Assert.AreEqual("Hel" + TextReveal.HideTag + "lo there", r.Markup());
            r.Complete();
            Assert.AreEqual("Hello there", r.Markup(), "complete: exactly the plain line");
        }

        // ── Timing ───────────────────────────────────────────────────────────

        [Test]
        public void Instant_ShowsEverythingAtOnce()
        {
            var r = new TextReveal("Hello there");
            r.Advance(0f, TextSpeed.For(TextSpeed.Instant));
            Assert.IsTrue(r.IsComplete);
            Assert.AreEqual("Hello there", r.Markup());
        }

        [Test]
        public void Advance_ZeroNegativeNaN_ShowNothing_HugeDtShowsAll()
        {
            var r = new TextReveal("abcdef");
            r.Advance(0f, 40f); r.Advance(-1f, 40f); r.Advance(float.NaN, 40f);
            Assert.AreEqual(0, r.Visible);
            r.Advance(1e9f, 40f);
            Assert.IsTrue(r.IsComplete);
            Assert.AreEqual(r.Count, r.Advance(1f, 40f), "advancing a finished line is harmless");
        }

        [Test]
        public void Complete_FinishesALineMidReveal()
        {
            var r = new TextReveal("abcdef");
            r.Advance(0.06f, 40f);
            Assert.AreEqual(2, r.Visible);
            r.Complete();
            Assert.IsTrue(r.IsComplete);
            Assert.AreEqual(6, r.Visible);
        }

        [Test]
        public void Speed_IsClustersPerSecond()
        {
            var r = new TextReveal(new string('a', 100));
            float t = 0f;
            while (!r.IsComplete) { r.Advance(1f / 30f, TextSpeed.For(TextSpeed.Normal)); t += 1f / 30f; }
            Assert.AreEqual(100f / 40f, t, 0.05f, "Normal shows 40 a second, at 30 fps too");
        }

        [Test]
        public void SentenceAndClauseEnds_Pause_DecimalsDoNot()
        {
            Assert.AreEqual(TextReveal.SentencePause, TextReveal.PauseAfter("Hi. Yo", 2, 3));
            Assert.AreEqual(TextReveal.ClausePause, TextReveal.PauseAfter("a, b", 1, 2));
            Assert.AreEqual(0f, TextReveal.PauseAfter("7.5", 1, 2), "a decimal point");
            Assert.AreEqual(0f, TextReveal.PauseAfter("3:00", 1, 2), "a time");
            Assert.AreEqual(0f, TextReveal.PauseAfter("¿Qué?", 0, 1), "¿ opens a sentence");
            Assert.AreEqual(TextReveal.SentencePause, TextReveal.PauseAfter("好。你", 1, 2), "。 pauses with no space after");
            Assert.AreEqual(TextReveal.SentencePause, TextReveal.PauseAfter("؟ ا", 0, 1), "Arabic ؟");
            Assert.AreEqual(TextReveal.ClausePause, TextReveal.PauseAfter("، ا", 0, 1), "Arabic ،");
            Assert.AreEqual(TextReveal.SentencePause, TextReveal.PauseAfter("। क", 0, 1), "Devanagari danda");
        }

        [Test]
        public void APause_SlowsTheLine()
        {
            var plain = new TextReveal("abcdef"); var stop = new TextReveal("abc. ef");
            plain.Advance(0.15f, 40f); stop.Advance(0.15f, 40f);
            Assert.AreEqual(6, plain.Visible);
            Assert.AreEqual(4, stop.Visible, "the full stop holds the line for a moment");
        }

        // ── Setting ──────────────────────────────────────────────────────────

        [TestCase(-1, TextSpeed.Normal)]
        [TestCase(0, TextSpeed.Slow)]
        [TestCase(3, TextSpeed.Instant)]
        [TestCase(7, TextSpeed.Normal)]
        public void TextSpeed_Clamp(int stored, int expected) => Assert.AreEqual(expected, TextSpeed.Clamp(stored));

        [Test]
        public void TextSpeed_Table_AndLanguageScale()
        {
            Assert.AreEqual(20f, TextSpeed.For(TextSpeed.Slow));
            Assert.AreEqual(40f, TextSpeed.For(TextSpeed.Normal));
            Assert.AreEqual(80f, TextSpeed.For(TextSpeed.Fast));
            Assert.AreEqual(0f, TextSpeed.For(TextSpeed.Instant));
            Assert.AreEqual(20f, TextSpeed.For(TextSpeed.Normal, 0.5f), "a dense script reveals fewer a second");
            Assert.AreEqual(40f, TextSpeed.For(TextSpeed.Normal, 0f), "a missing revealScale reads as 1");
            Assert.AreEqual(0f, TextSpeed.For(TextSpeed.Instant, 0.5f));
        }

        [Test]
        public void Settings_DefaultNormal_AndOldSavesLoadAsNormal()
        {
            Assert.AreEqual(TextSpeed.Normal, new SettingsData().textSpeed);
            var old = JsonUtility.FromJson<SettingsData>("{\"masterVolume\":0.5,\"textSize\":2}");
            Assert.AreEqual(TextSpeed.Normal, old.textSpeed);
            Assert.AreEqual(2, old.textSize);
        }

        [Test]
        public void LanguagesJson_RevealScale_DefaultsToOne()
        {
            var info = JsonUtility.FromJson<Loc.LanguageInfo>("{\"code\":\"xx\",\"name\":\"X\",\"culture\":\"en-US\"}");
            Assert.AreEqual(1f, info.revealScale);
            var dense = JsonUtility.FromJson<Loc.LanguageInfo>("{\"code\":\"zh\",\"revealScale\":0.5}");
            Assert.AreEqual(0.5f, dense.revealScale);
        }
    }
}
