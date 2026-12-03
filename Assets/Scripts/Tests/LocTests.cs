using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>Loc (f7): lookup, fallback, stale detection, plurals, culture numbers, pseudo-locale, shipped tables.</summary>
    [TestFixture]
    public class LocTests
    {
        [TearDown] public void TearDown() => Loc.ResetForTesting();

        static Loc.Table Table(params (string key, string text, string src)[] rows) =>
            new() { entries = rows.Select(r => new Loc.Entry { key = r.key, text = r.text, src = r.src }).ToList() };

        static readonly Loc.Table En = Table(("greet", "Hello", null), ("cost", "Costs {0} entropy", null),
                                             ("strings", "{0|# String|# Strings}", null), ("only.en", "English only", null));

        [Test]
        public void English_ReturnsSourceText()
        {
            Loc.UseTablesForTesting("en", En, null);
            Assert.AreEqual("Hello", Loc.T("greet"));
        }

        [Test]
        public void Translation_IsUsed_WhenItsSourceMatches()
        {
            Loc.UseTablesForTesting("es", En, Table(("greet", "Hola", "Hello")), "es-ES");
            Assert.AreEqual("Hola", Loc.T("greet"));
            Assert.IsTrue(Loc.IsTranslated("greet"));
        }

        [Test]
        public void StaleTranslation_FallsBackToEnglish()
        {
            Loc.UseTablesForTesting("es", En, Table(("greet", "Buenos días", "Good morning")), "es-ES");
            Assert.AreEqual("Hello", Loc.T("greet"));
            Assert.IsFalse(Loc.IsTranslated("greet"));
        }

        [Test]
        public void MissingTranslation_FallsBackToEnglish_AndMissingKey_ReturnsKey()
        {
            Loc.UseTablesForTesting("es", En, Table(), "es-ES");
            Assert.AreEqual("English only", Loc.T("only.en"));
            Assert.AreEqual("no.such.key", Loc.T("no.such.key"));
        }

        [Test]
        public void Arguments_UseTheLanguagesNumberFormat()
        {
            Loc.UseTablesForTesting("es", En, Table(("cost", "Cuesta {0:N1} de entropía", "Costs {0} entropy")), "es-ES");
            Assert.AreEqual("Cuesta 1.234,5 de entropía", Loc.T("cost", 1234.5));
        }

        [TestCase("en", 1, "1 String")]
        [TestCase("en", 0, "0 Strings")]
        [TestCase("en", 2500, "2,500 Strings")]
        public void Plurals_PickTheForm(string lang, int n, string expected)
        {
            Loc.UseTablesForTesting(lang, En, null);
            Assert.AreEqual(expected, Loc.T("strings", n));
        }

        [Test]
        public void French_TreatsZeroAsSingular()
        {
            Assert.IsTrue(Loc.IsOne(0, "fr"));
            Assert.IsFalse(Loc.IsOne(0, "es"));
            Assert.IsTrue(Loc.IsOne(1, "es"));
        }

        [Test]
        public void BadPattern_ReturnsTextInsteadOfThrowing()
        {
            Loc.UseTablesForTesting("en", Table(("bad", "Broken {x", null)), null);
            Assert.AreEqual("Broken {x", Loc.T("bad", 1));
        }

        [Test]
        public void Pseudo_AccentsPadsAndKeepsPlaceholders()
        {
            string p = Loc.PseudoText("Sells for {0}, see $helium_4.value <b>now</b>");
            StringAssert.StartsWith("[", p);
            StringAssert.EndsWith("]", p);
            StringAssert.Contains("{0}", p);
            StringAssert.Contains("$helium_4.value", p);
            StringAssert.Contains("<b>", p);
            StringAssert.Contains("Séll", p);
            Assert.Greater(p.Length, "Sells for {0}, see $helium_4.value <b>now</b>".Length);
        }

        [Test]
        public void NumberFormat_FollowsLanguage()
        {
            Loc.UseTablesForTesting("es", En, Table(), "es-ES");
            Assert.AreEqual("7,5", NumberFormat.Compact(7.5));
            Assert.AreEqual("12,3K", NumberFormat.Compact(12_345));
            Assert.AreEqual("6.500", DialogueTokens.FormatNumber(6500));
            Loc.UseTablesForTesting("en", En, null);
            Assert.AreEqual("6,500", DialogueTokens.FormatNumber(6500));
        }

        [Test]
        public void DeviceLanguage_MapsShippedLanguages()
        {
            Assert.AreEqual("es", Loc.DeviceLanguage(SystemLanguage.Spanish));
            Assert.AreEqual("en", Loc.DeviceLanguage(SystemLanguage.English));
            Assert.IsNull(Loc.DeviceLanguage(SystemLanguage.Japanese));
        }

        // ── Shipped tables ───────────────────────────────────────────────────

        static string Dir => Path.Combine(Application.dataPath, "Resources", "Localization");

        static Loc.Table Read(string code) => JsonUtility.FromJson<Loc.Table>(File.ReadAllText(Path.Combine(Dir, code + ".json")));

        [Test]
        public void ShippedTables_Parse_HaveUniqueKeys_AndNoOrphans()
        {
            var en = Read("en");
            var dupes = en.entries.GroupBy(e => e.key).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            Assert.IsEmpty(dupes, "duplicate English keys");
            var keys = new HashSet<string>(en.entries.Select(e => e.key));
            foreach (var file in Directory.GetFiles(Dir, "*.json"))
            {
                string code = Path.GetFileNameWithoutExtension(file);
                if (code == "en" || code == "languages") continue;
                var orphans = Read(code).entries.Where(e => !keys.Contains(e.key)).Select(e => e.key).ToList();
                Assert.IsEmpty(orphans, $"{code}.json has keys English no longer has");
            }
        }

        [Test]
        public void EveryShippedLanguage_HasAFlag()
        {
            // Settings > Language shows flags (owner, 2026-12-02); a language without one would show a bare name.
            foreach (var file in Directory.GetFiles(Dir, "*.json"))
            {
                string code = Path.GetFileNameWithoutExtension(file);
                if (code == "languages") continue;
                Assert.IsTrue(File.Exists(Path.Combine(Dir, "Flags", code + ".png")), $"no flag for {code} (scripts/localization/draw_flags.py)");
            }
            Assert.IsTrue(File.Exists(Path.Combine(Dir, "Flags", Loc.Pseudo + ".png")), "no flag for the test language");
        }

        [Test]
        public void Spanish_IsUpToDate()
        {
            // The owner reviews Spanish alongside English (2026-12-02): every English string has a current translation.
            var en = Read("en").entries.ToDictionary(e => e.key, e => e.text);
            var es = Read("es").entries.ToDictionary(e => e.key, e => e);
            var missing = en.Keys.Where(k => !es.ContainsKey(k)).ToList();
            var stale = es.Values.Where(e => en.TryGetValue(e.key, out var t) && e.src != t).Select(e => e.key).ToList();
            Assert.IsEmpty(missing, "untranslated: " + string.Join(", ", missing));
            Assert.IsEmpty(stale, "stale (English changed): " + string.Join(", ", stale));
        }
    }
}
