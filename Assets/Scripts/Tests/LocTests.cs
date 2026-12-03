using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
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

        // ── Game data (looked up by its English text) ────────────────────────

        [Test]
        public void Data_TranslatesByEnglishText_AndFallsBackWhenItChanged()
        {
            Loc.UseTablesForTesting("es", En, Table(), "es-ES", Table(("item.proton.name", "Protón", "Proton")));
            Assert.AreEqual("Protón", Loc.Data("Proton"));
            Assert.AreEqual("Proton Mk2", Loc.Data("Proton Mk2"), "changed English shows in English");
            Assert.IsNull(Loc.Data(null));
            Loc.UseTablesForTesting("en", En, null);
            Assert.AreEqual("Proton", Loc.Data("Proton"));
        }

        [Test]
        public void ScriptableObjects_ShowTheirTranslation_AndKeepTheEnglishField()
        {
            Loc.UseTablesForTesting("es", En, Table(), "es-ES", Table(("item.proton.name", "Protón", "Proton")));
            var item = ScriptableObject.CreateInstance<ItemSO>();
            item.displayName = "Proton";
            Assert.AreEqual("Protón", item.DisplayName);
            Assert.AreEqual("Proton", item.displayName);
            Object.DestroyImmediate(item);
        }

        [Test]
        public void ShippedGameData_IsTranslatedInSpanish()
        {
            // scripts/localization/game_text.py --check covers every text; this proves the game finds the table and
            // that the imported assets hold the same English as game_data.json.
            Loc.UseTablesForTesting("es", En, Table(), "es-ES",
                JsonUtility.FromJson<Loc.Table>(Resources.Load<TextAsset>("Localization/Data/es").text));
            var research = Resources.Load<ResearchDatabaseSO>("ResearchDatabase").allResearch;
            var same = new HashSet<string>();
            foreach (var r in research.Where(r => r != null && !string.IsNullOrEmpty(r.description)))
                if (r.Description == r.description) same.Add(r.id);
            Assert.IsEmpty(same, "research descriptions with no Spanish");
        }

        [Test]
        public void UiCode_ShowsTranslatedNames()
        {
            // The lowercase fields hold the English source. UI must read DisplayName (Description, ...) instead.
            var raw = new System.Text.RegularExpressions.Regex(@"\.(displayName|codexEntry|obsoleteCondition)\b");
            var bad = new List<string>();
            foreach (var file in Directory.GetFiles(Path.Combine(Application.dataPath, "Scripts", "UI"), "*.cs"))
            {
                string name = Path.GetFileName(file);
                int n = 0;
                foreach (var line in File.ReadLines(file))
                {
                    n++;
                    if (raw.IsMatch(line) && !line.Contains("GameLogger") && !line.Contains("Names[")) bad.Add($"{name}:{n}");
                }
            }
            Assert.IsEmpty(bad, "English-only names shown to players");
        }

        [Test]
        public void Code_ShowsNoUntranslatedText()
        {
            // Text a player reads is written Loc.Ui("...") (f8). Looks at the lines that put text on screen; what they
            // call is not checked, so this catches the usual slip, not every one.
            var sink    = new Regex(@"(\btext\s*=(?!=)|new Label\(|\bNotify\w*\(|ShowNotification\(|ShowTutorialHint\(|ConfirmPrompt\.Show\(|RaiseNotice\(|AddInspectorRow\()");
            var locCall = new Regex(@"Loc\.\w+\(\s*""(?:\\.|[^""\\])*""");
            var hole    = new Regex(@"\{[^{}""]*\}");
            var literal = new Regex(@"""((?:\\.|[^""\\])*)""");
            var prose   = new Regex(@"[A-Z][a-z]|[A-Za-z]{2,} [A-Za-z]|[A-Z]{3}");
            string[] skip = { "Tests", "PlayModeTests", "Editor", "DevConsole", "Playtest" };
            var bad = new List<string>();
            string root = Path.Combine(Application.dataPath, "Scripts");
            foreach (var file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                if (skip.Contains(file.Substring(root.Length + 1).Split('/', '\\')[0])) continue;
                int n = 0;
                foreach (var line in File.ReadLines(file))
                {
                    n++;
                    var m = sink.Match(line);
                    if (!m.Success || line.Contains("GameLogger") || line.Contains("// loc:dev")) continue;
                    string rest = hole.Replace(locCall.Replace(line.Substring(m.Index + m.Length), ""), "");
                    if (literal.Matches(rest).Cast<Match>().Any(l => prose.IsMatch(l.Groups[1].Value)))
                        bad.Add($"{Path.GetFileName(file)}:{n}");
                }
            }
            Assert.IsEmpty(bad, "English-only text: write Loc.Ui(\"...\"), or end the line with // loc:dev if only we see it");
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
