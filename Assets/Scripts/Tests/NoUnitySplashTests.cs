using System.IO;
using NUnit.Framework;
using UnityEditor;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// The Unity splash screen must stay off (owner rule, 2026-12-10). Reads the committed settings file, so a PR
    /// that brings the setting back (including integration -> release) fails CI. NoUnitySplash also turns it off
    /// at build time as a second guard.
    /// </summary>
    public class NoUnitySplashTests
    {
        static string Settings => File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(), "ProjectSettings", "ProjectSettings.asset"));

        [Test]
        public void ProjectSettings_HasTheUnitySplashOff()
        {
            StringAssert.Contains("m_ShowUnitySplashScreen: 0", Settings,
                "Player Settings > Splash Image > Show Splash Screen is on: turn it off and commit ProjectSettings.asset");
        }

        [Test]
        public void ProjectSettings_HasTheUnityLogoOff()
        {
            StringAssert.Contains("m_ShowUnitySplashLogo: 0", Settings,
                "Player Settings > Splash Image > Show Unity Logo is on: turn it off and commit ProjectSettings.asset");
        }

        [Test]
        public void TheBuildHook_TurnsBothOff()
        {
            bool show = PlayerSettings.SplashScreen.show, logo = PlayerSettings.SplashScreen.showUnityLogo;
            try
            {
                MobileIdleBuilder.Editor.NoUnitySplash.Apply();
                Assert.IsFalse(PlayerSettings.SplashScreen.show);
                Assert.IsFalse(PlayerSettings.SplashScreen.showUnityLogo);
            }
            finally
            {
                PlayerSettings.SplashScreen.show          = show;
                PlayerSettings.SplashScreen.showUnityLogo = logo;
            }
        }
    }
}
