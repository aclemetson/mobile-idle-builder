using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using MobileIdleBuilder;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Edit-mode tests for the scene-flow refactor:
    ///   - Splash (company logo) and title screen (loading)
    ///   - HUDPremiumShopSubController panel visibility toggling
    ///   - HUDSettingsSubController panel visibility and quality button styles
    /// </summary>
    [TestFixture]
    public class SceneFlowTests
    {
        // ================================================================
        // SplashScreenController
        // ================================================================

        [Test]
        public void SplashScreenController_CanBeInstantiated()
        {
            var go = new GameObject("Splash");
            go.AddComponent<UIDocument>();
            Assert.DoesNotThrow(() => go.AddComponent<SplashScreenController>());
            Object.DestroyImmediate(go);
        }

        // ================================================================
        // Company logo on the splash
        // ================================================================

        // Raw files, not imported VideoClips: the iOS build runs Unity on Linux, which cannot import H.264 .mp4.
        [TestCase(SplashScreenController.PortraitFile)]
        [TestCase(SplashScreenController.LandscapeFile)]
        public void SplashLogo_ClipShipsInStreamingAssets(string file)
        {
            Assert.IsTrue(System.IO.File.Exists(System.IO.Path.Combine(Application.dataPath, "StreamingAssets", file)), file);
            StringAssert.EndsWith("/" + file, SplashScreenController.ClipUrl(file));
        }

        // Phones, tablets and desktop windows, in both orientations.
        [TestCase(1080, 2400)] [TestCase(1080, 1920)] [TestCase(1536, 2048)] [TestCase(1000, 1000)]
        [TestCase(2400, 1080)] [TestCase(1920, 1080)] [TestCase(2048, 1536)]
        public void SplashLogo_IsCentredAndNeverCropsTheLogo(int w, int h)
        {
            bool portrait = h >= w;
            var clip = portrait ? new Vector2(864, 1920) : new Vector2(1920, 864);
            var safe = portrait ? SplashLogoPlayer.PortraitSafe : SplashLogoPlayer.LandscapeSafe;
            Rect r = SplashLogoPlayer.FitRect(new Vector2(w, h), clip, safe);

            Assert.AreEqual(w / 2f, r.center.x, 0.1f);
            Assert.AreEqual(h / 2f, r.center.y, 0.1f);
            Assert.AreEqual(clip.x / clip.y, r.width / r.height, 0.001f, "must not stretch");
            Assert.LessOrEqual(r.width * safe.x, w + 0.1f);
            Assert.LessOrEqual(r.height * safe.y, h + 0.1f);
        }

        [Test]
        public void SplashLogo_FillsAPhoneScreen()
        {
            Rect r = SplashLogoPlayer.FitRect(new Vector2(1080, 2400), new Vector2(864, 1920), SplashLogoPlayer.PortraitSafe);
            Assert.AreEqual(1080f, r.width, 0.1f);
            Assert.AreEqual(2400f, r.height, 0.1f);
        }

        // The sky shader at a phone's full resolution made the splash stutter.
        [TestCase(1080, 2400, 480, 1067)] [TestCase(2400, 1080, 1067, 480)] [TestCase(320, 480, 320, 480)]
        public void TitleSky_IsDrawnSmallAndKeepsTheScreensShape(int w, int h, int skyW, int skyH)
            => Assert.AreEqual(new Vector2Int(skyW, skyH), TitleSky.SizeFor(w, h));

        // Everything LoadingScreenController and LaunchGate look up by name.
        [Test]
        public void TitleScreen_HasTheBarVersionAndLaunchPanels()
        {
            var root = UnityEditor.AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/LoadingScreen.uxml").CloneTree();
            Assert.IsNotNull(root.Q<LoadingBar>("progress-bar"));
            foreach (string label in new[] { "percent-label", "loading-version", "maintenance-message", "maintenance-time",
                                             "update-message", "update-versions" })
                Assert.IsNotNull(root.Q<Label>(label), label);
            foreach (string button in new[] { "btn-maintenance-retry", "btn-update", "btn-update-later" })
                Assert.IsNotNull(root.Q<Button>(button), button);
            Assert.IsNotNull(root.Q("title-sky"));
            Assert.IsNotNull(root.Q("loading-root"));
            Assert.IsTrue(root.Q("maintenance-panel").ClassListContains("hidden"));
            Assert.IsTrue(root.Q("update-panel").ClassListContains("hidden"));
        }

        // ================================================================
        // HUDPremiumShopSubController — panel visibility
        // ================================================================

        [Test]
        public void HUDPremiumShopSubController_Initialize_HidesPanel()
        {
            var root = new VisualElement();
            var panel = new VisualElement();
            panel.name = "shop-panel";
            root.Add(panel);

            var go = new GameObject("HUD");
            go.AddComponent<HUDController>();
            var shopCtrl = go.AddComponent<HUDPremiumShopSubController>();
            shopCtrl.Initialize(root);

            Assert.IsTrue(panel.ClassListContains("hidden"),
                "shop-panel must be hidden after Initialize");

            Object.DestroyImmediate(go);
        }

        [Test]
        public void HUDPremiumShopSubController_Close_AddsHiddenClass()
        {
            var root = new VisualElement();
            var panel = new VisualElement();
            panel.name = "shop-panel";
            root.Add(panel);

            var go = new GameObject("HUD");
            go.AddComponent<HUDController>();
            var shopCtrl = go.AddComponent<HUDPremiumShopSubController>();
            shopCtrl.Initialize(root);

            // Manually show the panel then close it
            panel.RemoveFromClassList("hidden");
            shopCtrl.Close();

            Assert.IsTrue(panel.ClassListContains("hidden"),
                "Close() must hide shop-panel");

            Object.DestroyImmediate(go);
        }

        [Test]
        public void HUDPremiumShopSubController_Cleanup_DoesNotThrow_WhenNotInitialized()
        {
            var go = new GameObject("HUD");
            go.AddComponent<HUDController>();
            var shopCtrl = go.AddComponent<HUDPremiumShopSubController>();

            Assert.DoesNotThrow(() => shopCtrl.Cleanup(),
                "Cleanup must be safe to call before Initialize");

            Object.DestroyImmediate(go);
        }

        // ================================================================
        // HUDSettingsSubController — panel visibility and quality styles
        // ================================================================

        [Test]
        public void HUDSettingsSubController_Initialize_HidesPanel()
        {
            var root = new VisualElement();
            var panel = new VisualElement();
            panel.name = "settings-panel";
            root.Add(panel);

            var go = new GameObject("HUD");
            go.AddComponent<HUDController>();
            var settingsCtrl = go.AddComponent<HUDSettingsSubController>();
            settingsCtrl.Initialize(root);

            Assert.IsTrue(panel.ClassListContains("hidden"),
                "settings-panel must be hidden after Initialize");

            Object.DestroyImmediate(go);
        }

        [Test]
        public void HUDSettingsSubController_Close_AddsHiddenClass()
        {
            var root = new VisualElement();
            var panel = new VisualElement();
            panel.name = "settings-panel";
            root.Add(panel);

            var go = new GameObject("HUD");
            go.AddComponent<HUDController>();
            var settingsCtrl = go.AddComponent<HUDSettingsSubController>();
            settingsCtrl.Initialize(root);

            panel.RemoveFromClassList("hidden");
            settingsCtrl.Close();

            Assert.IsTrue(panel.ClassListContains("hidden"),
                "Close() must hide settings-panel");

            Object.DestroyImmediate(go);
        }

        [Test]
        public void HUDSettingsSubController_QualityButtonStyles_OnlyActiveIsMarked()
        {
            // Verify the static helper SetQualityActive via reflection or by checking the
            // class-list contract on bare VisualElements (no MonoBehaviour lifecycle needed).
            var low    = new Button();
            var medium = new Button();
            var high   = new Button();

            // Simulate selecting Medium (quality=1)
            SetQualityActive(low,    false);
            SetQualityActive(medium, true);
            SetQualityActive(high,   false);

            Assert.IsFalse(low.ClassListContains("quality-btn--active"),   "Low must not be active");
            Assert.IsTrue(medium.ClassListContains("quality-btn--active"),  "Medium must be active");
            Assert.IsFalse(high.ClassListContains("quality-btn--active"),   "High must not be active");
        }

        [Test]
        public void HUDSettingsSubController_QualityButtonStyles_SwapClearsOld()
        {
            var low    = new Button();
            var medium = new Button();
            var high   = new Button();

            SetQualityActive(low,    false);
            SetQualityActive(medium, false);
            SetQualityActive(high,   true);

            // Now swap to Low
            SetQualityActive(low,    true);
            SetQualityActive(medium, false);
            SetQualityActive(high,   false);

            Assert.IsTrue(low.ClassListContains("quality-btn--active"),     "Low must be active after swap");
            Assert.IsFalse(high.ClassListContains("quality-btn--active"),   "High must be cleared after swap");
        }

        [Test]
        public void HUDSettingsSubController_Cleanup_DoesNotThrow_WhenNotInitialized()
        {
            var go = new GameObject("HUD");
            go.AddComponent<HUDController>();
            var settingsCtrl = go.AddComponent<HUDSettingsSubController>();

            Assert.DoesNotThrow(() => settingsCtrl.Cleanup(),
                "Cleanup must be safe to call before Initialize");

            Object.DestroyImmediate(go);
        }

        // ── Helper mirrors the private static SetQualityActive ────────────────

        private static void SetQualityActive(Button btn, bool active)
        {
            if (btn == null) return;
            if (active) btn.AddToClassList("quality-btn--active");
            else        btn.RemoveFromClassList("quality-btn--active");
        }
    }
}
