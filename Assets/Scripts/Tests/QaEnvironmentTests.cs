using MobileIdleBuilder.Editor;
using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    /// <summary>f6: the QA build variant, its UGS environment, and what testers see.</summary>
    public class QaEnvironmentTests
    {
        [Test]
        public void QaVariant_UploadsStoreCodeEndingInOne_WithOnlyTheQaDefine()
        {
            Assert.AreEqual(1, (int)BuildVariant.Qa, "the last store-code digit; never renumber");
            Assert.AreEqual(6061, StoreVersion.StoreCode(606, BuildVariant.Qa));
            Assert.Less(StoreVersion.StoreCode(606, BuildVariant.Development), StoreVersion.StoreCode(606, BuildVariant.Qa));
            Assert.Less(StoreVersion.StoreCode(606, BuildVariant.Qa), StoreVersion.StoreCode(606, BuildVariant.Production));
            CollectionAssert.AreEqual(new[] { "QA_ENVIRONMENT" }, StoreVersion.ExtraDefines(BuildVariant.Qa),
                                      "no DEVELOPMENT_BUILD: QA builds have no dev console");
        }

        [Test]
        public void Environment_EditorAndDevWin_ThenQa_ElseProduction()
        {
            Assert.AreEqual("development", UgsEnvironment.Resolve(dev: true, qa: false));
            Assert.AreEqual("development", UgsEnvironment.Resolve(dev: true, qa: true), "the Editor never talks to qa");
            Assert.AreEqual("qa", UgsEnvironment.Resolve(dev: false, qa: true));
            Assert.AreEqual("production", UgsEnvironment.Resolve(dev: false, qa: false));
            Assert.AreEqual("development", UgsEnvironment.Name, "Editor");
            Assert.IsFalse(FeatureFlags.IsQaBuild, "never in the Editor");
        }

        [Test]
        public void VersionLabel_NamesTestEnvironments_Only()
        {
            Assert.AreEqual("v0.6.250 QA", VersionLabel.Format("0.6.250", "qa"));
            Assert.AreEqual("v0.6.250 DEV", VersionLabel.Format("0.6.250", "development"));
            Assert.AreEqual("v0.6.250", VersionLabel.Format("0.6.250", "production"));
            Assert.AreEqual("", VersionLabel.Format("", "qa"));
        }

        [Test]
        public void BugReport_StartsWithTheBuildDetails()
        {
            string d = HUDSettingsSubController.BugReportDetails("0.6.250", "qa", null, "Pixel 8 / Android 15");
            StringAssert.StartsWith("Version: 0.6.250\nEnvironment: qa\nPlayer ID: unknown\nDevice: Pixel 8 / Android 15\n", d);
            StringAssert.Contains("Steps:", d);
        }

        [Test]
        public void FeedbackMail_NamesTheEnvironment_ExceptInProduction()
        {
            string qa = System.Uri.UnescapeDataString(
                HUDSettingsSubController.BuildFeedbackMailto("a@b.c", "0.6.250", "p1", "dev", "qa"));
            StringAssert.Contains("Environment: qa", qa);
            string prod = System.Uri.UnescapeDataString(
                HUDSettingsSubController.BuildFeedbackMailto("a@b.c", "0.6.250", "p1", "dev", "production"));
            StringAssert.DoesNotContain("Environment:", prod);
        }

        [Test]
        public void Iap_QaDefaultsToABudget_AndTheStoreElsewhere([Values("", null, "junk")] string value)
        {
            Assert.AreEqual(IapMode.SimulatedBudget, FeatureFlags.ResolveIapMode(value, isDev: false, isQa: true),
                            "closed-beta testers never reach the store, even without a Remote Config fetch");
            Assert.AreEqual(IapMode.Real, FeatureFlags.ResolveIapMode(value, isDev: true, isQa: false),
                            "the Editor and dev builds keep the store flow for internal testing");
            Assert.AreEqual(IapMode.Real, FeatureFlags.ResolveIapMode(value, isDev: false, isQa: false));
        }

        [TestCase("disabled", IapMode.Disabled)]
        [TestCase("simulated", IapMode.Simulated)]
        [TestCase("simulated_budget", IapMode.SimulatedBudget)]
        [TestCase("real", IapMode.Real)]
        public void Iap_TestBuildsFollowTheFlag(string value, IapMode expected)
        {
            Assert.AreEqual(expected, FeatureFlags.ResolveIapMode(value, isDev: true,  isQa: false));
            Assert.AreEqual(expected, FeatureFlags.ResolveIapMode(value, isDev: false, isQa: true));
        }

        [TestCase("disabled", IapMode.Disabled)]
        [TestCase("simulated", IapMode.Real)]
        [TestCase("simulated_budget", IapMode.Real)]
        [TestCase("real", IapMode.Real)]
        public void Iap_ProductionNeverSimulates(string value, IapMode expected) =>
            Assert.AreEqual(expected, FeatureFlags.ResolveIapMode(value, isDev: false, isQa: false));
    }
}
