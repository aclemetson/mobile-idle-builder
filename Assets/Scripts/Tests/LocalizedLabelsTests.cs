using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder.Tests
{
    /// <summary>UXML text in the player's language (f7), on the real GameHUD.uxml and the shipped Spanish table.</summary>
    [TestFixture]
    public class LocalizedLabelsTests
    {
        VisualElement _root;

        [SetUp]
        public void SetUp() =>
            _root = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/GameHUD.uxml").CloneTree();

        [TearDown]
        public void TearDown() => Loc.ResetForTesting();

        static void UseSpanish() => Loc.UseTablesForTesting("es", new Loc.Table(), new Loc.Table(), "es-ES",
            JsonUtility.FromJson<Loc.Table>(Resources.Load<TextAsset>("Localization/Data/es").text));

        Label Caption(string button) => DrawerTile.Caption(_root.Q<Button>(button));

        // The tutorial hints send players to these menus by name.
        [TestCase("btn-buildings", "Construir")]
        [TestCase("btn-research", "Investigación")]
        [TestCase("btn-worlds", "Mundos")]
        [TestCase("btn-tournament", "Torneo")]
        public void MenuButtons_UseTheWordsTheHintsUse(string button, string caption)
        {
            UseSpanish();
            LocalizedLabels.Bind(_root);
            Assert.AreEqual(caption, Caption(button).text);
        }

        [Test]
        public void LanguageChange_UpdatesLabels_ButNotTextSetByCode()
        {
            var labels = LocalizedLabels.Bind(_root);
            Caption("btn-worlds").text = "3 new";
            UseSpanish();
            labels.Apply();
            Assert.AreEqual("Investigación", Caption("btn-research").text);
            Assert.AreEqual("3 new", Caption("btn-worlds").text);

            Loc.ResetForTesting();
            labels.Apply();
            Assert.AreEqual("Research", Caption("btn-research").text);
        }
    }
}
