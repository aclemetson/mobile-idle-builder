using NUnit.Framework;
using UnityEditor;
using UnityEngine.UIElements;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// The first-launch sign-in window (Apple / Google / guest) and the shared sign-in button style. Before this a
    /// fresh install opened the Google account picker by itself, so iOS never offered Sign in with Apple at first
    /// launch, and Settings' Google button was a plain text button.
    /// </summary>
    [TestFixture]
    public class SignInChooserTests
    {
        VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            SignInChooserPrompt.ResetForTests();
            _root = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/LoadingScreen.uxml").CloneTree();
            SignInChooserPrompt.InitLoadingScreen(_root);
        }

        [TearDown]
        public void TearDown()
        {
            SignInChooserPrompt.Current?.Close();
            SignInChooserPrompt.ResetForTests();
        }

        [TestCase(true,  true,  true)]
        [TestCase(false, true,  false)]   // no window host: the old Google picker path
        [TestCase(true,  false, false)]   // policy says silent: no UI at all
        public void FreshInstall_UsesTheWindow_OnlyWhenShowable_AndInteractive(bool canShow, bool interactive, bool expected) =>
            Assert.AreEqual(expected, UGSCloudSaveService.UseChooser(canShow, interactive));

        [Test]
        public void ErrorText_NamesTheProvider_AndOffersGuest()
        {
            StringAssert.Contains("Apple", UGSCloudSaveService.ChooserErrorText(FirstSignInChoice.Apple));
            StringAssert.Contains("Google", UGSCloudSaveService.ChooserErrorText(FirstSignInChoice.Google));
            StringAssert.Contains("guest", UGSCloudSaveService.ChooserErrorText(FirstSignInChoice.Google));
        }

        [Test]
        public void LoadingScreen_RegistersTheWindow_HiddenUntilAsked()
        {
            Assert.IsNotNull(SignInChooserPrompt.Current);
            Assert.AreSame(SignInChooserPrompt.Current, UGSCloudSaveService.FirstSignInChooser);
            Assert.IsFalse(SignInChooserPrompt.IsOpen);
            Assert.IsTrue(_root.Q("sign-in-chooser").ClassListContains("hidden"));
        }

        [Test]
        public void Choose_WithoutApple_HidesTheAppleButton_AndAnswersTheTap()
        {
            var prompt = SignInChooserPrompt.Current;
            var task = prompt.ChooseAsync(appleAvailable: false, error: null);

            Assert.IsTrue(SignInChooserPrompt.IsOpen);
            Assert.IsFalse(_root.Q("sign-in-chooser").ClassListContains("hidden"));
            Assert.IsTrue(_root.Q("sign-in-chooser__apple").ClassListContains("hidden"));
            Assert.IsFalse(_root.Q("sign-in-chooser__google").ClassListContains("hidden"));
            Assert.IsTrue(_root.Q("sign-in-chooser__error").ClassListContains("hidden"));

            prompt.Choose(FirstSignInChoice.Google);
            Assert.IsTrue(task.IsCompleted);
            Assert.AreEqual(FirstSignInChoice.Google, task.Result);
        }

        [Test]
        public void Choose_WithApple_AndAnError_ShowsBoth()
        {
            SignInChooserPrompt.Current.ChooseAsync(appleAvailable: true, error: "Couldn't sign in with Apple.");
            Assert.IsFalse(_root.Q("sign-in-chooser__apple").ClassListContains("hidden"));
            var error = _root.Q<Label>("sign-in-chooser__error");
            Assert.IsFalse(error.ClassListContains("hidden"));
            Assert.AreEqual("Couldn't sign in with Apple.", error.text);
        }

        [Test]
        public void Busy_HidesTheButtons_UntilClosed()
        {
            var prompt = SignInChooserPrompt.Current;
            prompt.ChooseAsync(true, null);
            prompt.Choose(FirstSignInChoice.Apple);
            prompt.ShowBusy("Signing in...");

            Assert.IsTrue(_root.Q("sign-in-chooser__buttons").ClassListContains("hidden"));
            Assert.AreEqual("Signing in...", _root.Q<Label>("sign-in-chooser__message").text);
            Assert.IsTrue(SignInChooserPrompt.IsOpen, "the load keeps waiting while the provider signs in");

            prompt.Close();
            Assert.IsFalse(SignInChooserPrompt.IsOpen);
            Assert.IsTrue(_root.Q("sign-in-chooser").ClassListContains("hidden"));
        }

        [Test]
        public void LoadingScreenGoingAway_AnswersGuest_SoSignInNeverHangs()
        {
            var task = SignInChooserPrompt.Current.ChooseAsync(true, null);
            SignInChooserPrompt.ReleaseLoadingScreen();

            Assert.IsTrue(task.IsCompleted);
            Assert.AreEqual(FirstSignInChoice.Guest, task.Result);
            Assert.IsFalse(SignInChooserPrompt.IsOpen);
            Assert.IsNull(UGSCloudSaveService.FirstSignInChooser);
        }

        [Test]
        public void OpenWindow_KeepsTheLoadWaiting()
        {
            // ECSLoadBridge passes IsOpen as both "awaiting a choice" and "the loading screen hosts it".
            Assert.IsTrue(ECSLoadBridge.ShouldKeepWaitingForCloud(true, true, elapsed: 120f, timeout: 5f));
        }

        [TestCase(AccountProvider.Apple,  "apple-sign-in-btn",  "Sign in with Apple")]
        [TestCase(AccountProvider.Google, "google-sign-in-btn", "Sign in with Google")]
        public void ButtonStyle_BuildsTheTitle_Once(AccountProvider provider, string cssClass, string title)
        {
            var button = new Button { text = "old" };
            SignInButtonStyle.Apply(button, provider);
            SignInButtonStyle.Apply(button, provider);

            Assert.AreEqual("", button.text);
            Assert.IsTrue(button.ClassListContains("sign-in-btn"));
            Assert.IsTrue(button.ClassListContains(cssClass));
            Assert.AreEqual(1, button.Query<Label>(SignInButtonStyle.LabelName).ToList().Count);
            Assert.AreEqual(title, button.Q<Label>(SignInButtonStyle.LabelName).text);

            SignInButtonStyle.SetText(button, "Signing in...");
            Assert.AreEqual("Signing in...", button.Q<Label>(SignInButtonStyle.LabelName).text);
        }

        [Test]
        public void Settings_GoogleButton_UsesTheSharedStyle()
        {
            var uxml = System.IO.File.ReadAllText("Assets/UI/GameHUD.uxml");
            StringAssert.Contains("sign-in-btn google-sign-in-btn hidden", uxml);
            StringAssert.Contains("SignInButtons.uss", uxml);
            StringAssert.Contains("SignInButtons.uss", System.IO.File.ReadAllText("Assets/UI/LoadingScreen.uxml"));
        }

        // iOS has no font with U+2699, so the gear text glyph drew as a box there.
        [Test]
        public void SettingsGear_IsDrawn_NotAFontGlyph()
        {
            var root = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/GameHUD.uxml").CloneTree();
            var gear = root.Q<Button>("btn-settings");
            Assert.AreEqual("", gear.text);
            Assert.AreEqual(GlyphIcon.Kind.Settings, gear.Q<GlyphIcon>().Icon);
        }

        // U+23E9 boxed on iOS too (device check 2026-11-29).
        [Test]
        public void ShopWarpTab_IsDrawn_NotAFontGlyph()
        {
            var root = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/GameHUD.uxml").CloneTree();
            var tab = root.Q<Button>("shop-tab-timewarp");
            Assert.AreEqual(GlyphIcon.Kind.FastForward, tab.Q<GlyphIcon>().Icon);
            Assert.AreEqual("Warp", tab.Q<Label>(className: "glyph-label").text);
            // Ordinal: a culture-aware search treats the symbol as ignorable and "finds" it anywhere.
            Assert.IsFalse(System.IO.File.ReadAllText("Assets/UI/GameHUD.uxml").Contains("⏩"));
        }
    }
}
