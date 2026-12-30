using NUnit.Framework;
using UnityEditor;
using UnityEngine.UIElements;

namespace MobileIdleBuilder.Tests
{
    /// <summary>Settings split into tabs (menu rethink 2026-12-10): every control is on its page, the bar follows MenuTabs naming.</summary>
    [TestFixture]
    public class SettingsTabsTests
    {
        static VisualElement Root() =>
            AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/GameHUD.uxml").Instantiate();

        [Test]
        public void EveryTab_HasItsButtonAndPage_AndOnlyGeneralStartsShown()
        {
            var root = Root();
            Assert.IsNotNull(root.Q("settings-tabs"));
            foreach (var tab in HUDSettingsSubController.Tabs)
            {
                Assert.IsNotNull(root.Q<Button>(MenuTabs.TabButtonName(HUDSettingsSubController.TabPrefix, tab)), tab + " button");
                var page = root.Q(MenuTabs.PageName(HUDSettingsSubController.TabPrefix, tab));
                Assert.IsNotNull(page, tab + " page");
                Assert.IsTrue(page.ClassListContains(MenuTabs.PageClass), tab + " page is a tab page (TutorialPulseResolver)");
                Assert.AreEqual(tab != "general", page.ClassListContains("hidden"), tab + " page visibility");
            }
        }

        [TestCase("general", "settings-language-btns")]
        [TestCase("general", "btn-quality-high")]
        [TestCase("general", "toggle-notifications")]
        [TestCase("general", "slider-pan-sensitivity")]
        [TestCase("general", "settings-version")]
        [TestCase("audio", "slider-master-volume")]
        [TestCase("audio", "slider-music-volume")]
        [TestCase("accessibility", "btn-text-size-0")]
        [TestCase("accessibility", "toggle-color-blind")]
        [TestCase("accessibility", "settings-text-speed-sample")]
        [TestCase("account", "btn-delete-account")]
        [TestCase("account", "btn-sign-out")]
        [TestCase("account", "redeem-input")]
        [TestCase("account", "toggle-analytics")]
        [TestCase("account", "btn-privacy-policy")]
        public void AControl_IsOnItsTab(string tab, string control)
        {
            var page = Root().Q(MenuTabs.PageName(HUDSettingsSubController.TabPrefix, tab));
            Assert.IsNotNull(page.Q(control), $"{control} on the {tab} tab");
        }

        [Test]
        public void TheTabLabels_AreWords()
        {
            Assert.AreEqual("General", HUDSettingsSubController.TabLabel("general"));
            Assert.AreEqual("Accessibility", HUDSettingsSubController.TabLabel("accessibility"));
        }
    }
}
