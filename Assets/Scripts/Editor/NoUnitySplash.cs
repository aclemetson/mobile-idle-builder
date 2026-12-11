using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace MobileIdleBuilder.Editor
{
    /// <summary>
    /// The game never ships Unity's "Made with Unity" splash: our own company logo (SplashScreenController) is the
    /// only intro. The Player Settings checkbox has been switched back on more than once (an Editor saving the
    /// project settings, a branch without the change), so every build turns it off itself before it starts, and
    /// <c>NoUnitySplashTests</c> fails any PR whose committed ProjectSettings has it on.
    /// </summary>
    public class NoUnitySplash : IPreprocessBuildWithReport
    {
        public int callbackOrder => -1000;   // before anything else reads the player settings

        public void OnPreprocessBuild(BuildReport report)
        {
            if (!PlayerSettings.SplashScreen.show && !PlayerSettings.SplashScreen.showUnityLogo) return;
            Debug.LogWarning("[NoUnitySplash] The Unity splash screen was on in Player Settings; turned off for this build. " +
                             "Commit ProjectSettings/ProjectSettings.asset with m_ShowUnitySplashScreen: 0.");
            Apply();
        }

        /// <summary>Unity splash and its logo off.</summary>
        public static void Apply()
        {
            PlayerSettings.SplashScreen.show          = false;
            PlayerSettings.SplashScreen.showUnityLogo = false;
        }
    }
}
