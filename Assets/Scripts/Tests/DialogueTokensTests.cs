using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// $id.property references in dialogue and hints (DialogueTokens). The format cases are shared with
    /// scripts/dialogue_tokens.py (its self_check), so the editor's preview matches the game.
    /// </summary>
    [TestFixture]
    public class DialogueTokensTests
    {
        [TearDown] public void TearDown() => DialogueTokens.ClearCache();

        [TestCase(0,      "0s")]
        [TestCase(2.5,    "2.5s")]
        [TestCase(10,     "10s")]
        [TestCase(59.96,  "60s")]
        [TestCase(90,     "1m 30s")]
        [TestCase(120,    "2m")]
        [TestCase(3660,   "1h 01m")]
        [TestCase(7200,   "2h")]
        public void FormatDuration_MatchesEditor(double seconds, string expected) =>
            Assert.AreEqual(expected, DialogueTokens.FormatDuration(seconds));

        [TestCase(0,        "0")]
        [TestCase(2.5,      "2.5")]
        [TestCase(12.5,     "12.5")]
        [TestCase(40,       "40")]
        [TestCase(6500,     "6,500")]
        [TestCase(12345,    "12.3K")]
        [TestCase(2.02e9,   "2.02B")]
        public void FormatNumber_MatchesEditor(double v, string expected) =>
            Assert.AreEqual(expected, DialogueTokens.FormatNumber(v));

        static string Fake(string kind, string id, string prop) => (kind, id, prop) switch
        {
            ("item", "helium_4", "value")       => "40",
            ("recipe", "helium_4", "time")      => "20s",
            ("research", "electrolysis", "time") => "1m",
            ("recipe", "electrolysis", "time")  => "5s",
            _ => null,
        };

        [Test]
        public void ShortForm_TakesFirstKindWithTheProperty()
        {
            Assert.AreEqual("Sells for 40, takes 20s.", DialogueTokens.Resolve("Sells for $helium_4.value, takes $helium_4.time.", Fake));
            Assert.AreEqual("1m", DialogueTokens.Resolve("$electrolysis.time", Fake));
            Assert.AreEqual("5s", DialogueTokens.Resolve("$recipe.electrolysis.time", Fake));
        }

        [Test]
        public void UnknownReference_StaysAsTyped()
        {
            UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
            Assert.AreEqual("costs $nope.cost", DialogueTokens.Resolve("costs $nope.cost", Fake));
            CollectionAssert.AreEqual(new[] { "$nope.cost" }, DialogueTokens.Unresolved("$helium_4.value $nope.cost", Fake));
        }

        [Test]
        public void TextWithoutReferences_IsUnchanged() =>
            Assert.AreEqual("Hydrogen. 1 proton.", DialogueTokens.Resolve("Hydrogen. 1 proton.", Fake));

        /// <summary>Every reference written into game_data.json dialogue, hints and completion messages resolves
        /// against the imported assets. Run Import Game Data first.</summary>
        [Test]
        public void EveryReferenceInGameData_Resolves()
        {
            // Fields and tutorial flows are found among loaded objects (the scene loads them in play); load them here.
            foreach (var filter in new[] { "t:FieldSO", "t:TutorialFlowSO" })
                foreach (var guid in UnityEditor.AssetDatabase.FindAssets(filter))
                    UnityEditor.AssetDatabase.LoadAssetAtPath<ScriptableObject>(UnityEditor.AssetDatabase.GUIDToAssetPath(guid));
            DialogueTokens.ClearCache();
            var path = Path.Combine(Application.dataPath, "Data", "game_data.json");
            var strings = new Regex("\"(?:text|hint|completion_message)\": \"((?:[^\"\\\\]|\\\\.)*)\"");
            var bad = new List<string>();
            int found = 0;
            foreach (var line in File.ReadLines(path))
                foreach (Match m in strings.Matches(line))
                {
                    found += DialogueTokens.Pattern.Matches(m.Groups[1].Value).Count;
                    bad.AddRange(DialogueTokens.Unresolved(m.Groups[1].Value, DialogueTokens.RuntimeLookup));
                }
            Assert.IsEmpty(bad, "Unknown references: " + string.Join(", ", bad.Distinct()));
            Assert.Greater(found, 0, "expected the tutorial to use at least one reference");
        }
    }
}
