using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.UIElements;

namespace MobileIdleBuilder.Tests
{
    /// <summary>The first-launch language window (f7) on the real LoadingScreen.uxml.</summary>
    [TestFixture]
    public class LanguagePromptTests
    {
        VisualElement _root;
        string _saved;

        [SetUp]
        public void SetUp()
        {
            _saved = null;
            LanguagePrompt.HasChoice  = () => _saved != null;
            LanguagePrompt.SaveChoice = code => _saved = code;
            _root = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/LoadingScreen.uxml").CloneTree();
            LanguagePrompt.InitLoadingScreen(_root);
        }

        [TearDown]
        public void TearDown()
        {
            LanguagePrompt.ReleaseLoadingScreen();
            LanguagePrompt.HasChoice  = () => Loc.HasChoice;
            LanguagePrompt.SaveChoice = Loc.SetLanguage;
        }

        VisualElement Card => _root.Q("language-choice");

        [Test]
        public void FirstLaunch_WaitsForAPick_ThenSavesIt()
        {
            Assert.IsTrue(Card.ClassListContains("hidden"));
            var ask = LanguagePrompt.AskIfNeeded();
            Assert.IsTrue(ask.MoveNext());
            Assert.IsFalse(Card.ClassListContains("hidden"));
            Assert.IsTrue(ask.MoveNext(), "keeps waiting until a flag is tapped");

            LanguagePrompt.Current.Pick("es");
            Assert.IsFalse(ask.MoveNext());
            Assert.AreEqual("es", _saved);
            Assert.IsTrue(Card.ClassListContains("hidden"));
        }

        [Test]
        public void OffersTheSameLanguagesAsSettings()
        {
            LanguagePrompt.AskIfNeeded().MoveNext();
            CollectionAssert.AreEqual(Loc.Available.Select(l => "btn-language-" + l.code),
                                      Card.Query<Button>().ToList().Select(b => b.name));
        }

        [Test]
        public void AlreadyPicked_IsNotAskedAgain()
        {
            _saved = "en";
            Assert.IsFalse(LanguagePrompt.AskIfNeeded().MoveNext());
            Assert.IsTrue(Card.ClassListContains("hidden"));
        }
    }
}
