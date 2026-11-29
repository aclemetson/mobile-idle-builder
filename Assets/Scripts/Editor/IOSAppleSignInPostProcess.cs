#if UNITY_IOS
using System.IO;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.iOS.Xcode;
using UnityEngine;

namespace MobileIdleBuilder.Editor
{
    /// <summary>
    /// Xcode-side setup for Sign in with Apple (Assets/Plugins/iOS/AppleSignIn.mm, issue #564): links
    /// AuthenticationServices.framework into UnityFramework, where the plugin is compiled, and adds the
    /// <c>com.apple.developer.applesignin</c> entitlement plus the capability to the app target.
    /// <para>
    /// The app has one entitlements file: the mobile notifications package writes the push entitlement into the
    /// one CODE_SIGN_ENTITLEMENTS names (or creates "&lt;bundle id tail&gt;.entitlements"). This runs after it
    /// (order 100) and adds to that same file instead of replacing it. The provisioning profile must include
    /// the Sign in with Apple capability (Apple Developer portal, App ID).
    /// </para>
    /// </summary>
    public static class IOSAppleSignInPostProcess
    {
        internal const string EntitlementKey = "com.apple.developer.applesignin";

        [PostProcessBuild(100)]
        public static void OnPostProcessBuild(BuildTarget target, string pathToBuiltProject)
        {
            if (target != BuildTarget.iOS) return;

            string projectPath = PBXProject.GetPBXProjectPath(pathToBuiltProject);
            var project = new PBXProject();
            project.ReadFromFile(projectPath);
            string mainTarget = project.GetUnityMainTargetGuid();
            project.AddFrameworkToProject(project.GetUnityFrameworkTargetGuid(), "AuthenticationServices.framework", weak: false);

            string entitlements = project.GetBuildPropertyForAnyConfig(mainTarget, "CODE_SIGN_ENTITLEMENTS");
            if (string.IsNullOrEmpty(entitlements))
            {
                string bundleId = PlayerSettings.GetApplicationIdentifier(BuildTargetGroup.iOS);
                entitlements = bundleId.Substring(bundleId.LastIndexOf('.') + 1) + ".entitlements";
            }

            string fullPath = Path.Combine(pathToBuiltProject, entitlements);
            var plist = new PlistDocument();
            if (File.Exists(fullPath)) plist.ReadFromFile(fullPath);
            AddSignInWithApple(plist.root);
            plist.WriteToFile(fullPath);

            if (!project.ContainsFileByProjectPath(entitlements)) project.AddFile(entitlements, entitlements);
            project.SetBuildProperty(mainTarget, "CODE_SIGN_ENTITLEMENTS", entitlements);
            project.AddCapability(mainTarget, PBXCapabilityType.SignInWithApple, entitlements);
            project.WriteToFile(projectPath);

            Debug.Log($"[IOSAppleSignInPostProcess] Sign in with Apple added ({entitlements}, AuthenticationServices.framework).");
        }

        /// <summary>Adds the Sign in with Apple entitlement ("Default") without touching any other key.</summary>
        internal static void AddSignInWithApple(PlistElementDict root)
        {
            var array = root[EntitlementKey] as PlistElementArray ?? root.CreateArray(EntitlementKey);
            foreach (var v in array.values)
                if (v is PlistElementString s && s.value == "Default") return;
            array.AddString("Default");
        }
    }
}
#endif
