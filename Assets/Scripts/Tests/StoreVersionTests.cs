using System.IO;
using System.Text.RegularExpressions;
using MobileIdleBuilder.Editor;
using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    // #416: store version codes (N*10 + variant) and the dev/prod compile symbols.
    public class StoreVersionTests
    {
        [Test]
        public void StoreCode_AppendsTheVariantDigit()
        {
            Assert.AreEqual(5720, StoreVersion.StoreCode(572, BuildVariant.Development));
            Assert.AreEqual(5722, StoreVersion.StoreCode(572, BuildVariant.Production));
        }

        [Test]
        public void StoreCode_DevAndProdOfOneCommitNeverCollide()
        {
            Assert.AreNotEqual(StoreVersion.StoreCode(600, BuildVariant.Development),
                               StoreVersion.StoreCode(600, BuildVariant.Production));
        }

        [Test]
        public void StoreCode_EveryBuildOfALaterCommitIsHigher()
        {
            int newestOfEarlier = StoreVersion.StoreCode(600, BuildVariant.Production);
            int oldestOfLater = StoreVersion.StoreCode(601, BuildVariant.Development);
            Assert.Greater(oldestOfLater, newestOfEarlier);
        }

        [Test]
        public void StoreCode_VariantsFitInOneDigit()
        {
            foreach (BuildVariant v in System.Enum.GetValues(typeof(BuildVariant)))
                Assert.That((int)v, Is.InRange(0, StoreVersion.Multiplier - 1), v.ToString());
        }

        [Test]
        public void StoreCode_StaysUnderPlaysLimit()
        {
            // Google Play's maximum versionCode is 2100000000.
            Assert.LessOrEqual(StoreVersion.StoreCode(209_999_999, BuildVariant.Production), 2_100_000_000);
        }

        [Test]
        public void ExtraDefines_DevelopmentGetsDevConsoleAndDevEnvironment()
        {
            CollectionAssert.AreEquivalent(new[] { "DEVELOPMENT_BUILD", "DEV_ENVIRONMENT" },
                                           StoreVersion.ExtraDefines(BuildVariant.Development));
        }

        [Test]
        public void ExtraDefines_ProductionGetsNone()
        {
            Assert.IsNull(StoreVersion.ExtraDefines(BuildVariant.Production));
        }

        // The regression #416 fixed: DEV_ENVIRONMENT committed in ProjectSettings made every build a dev build.
        [Test]
        public void ProjectSettings_DoNotDefineDevEnvironment()
        {
            string text = File.ReadAllText(Path.Combine("ProjectSettings", "ProjectSettings.asset"));
            Match block = Regex.Match(text, @"scriptingDefineSymbols:\s*\n((?:    .*\n)*)");
            Assert.IsTrue(block.Success, "scriptingDefineSymbols block not found");
            StringAssert.DoesNotContain("DEV_ENVIRONMENT", block.Groups[1].Value);
        }
    }
}
