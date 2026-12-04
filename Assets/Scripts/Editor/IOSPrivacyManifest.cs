using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
#if UNITY_IOS
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.iOS.Xcode;
using UnityEngine;
#endif

namespace MobileIdleBuilder.Editor
{
    /// <summary>
    /// The app's own privacy manifest and the iOS ad-privacy build check (f5, #176).
    ///
    /// Unity writes a PrivacyInfo.xcprivacy for UnityFramework (the engine's required-reason APIs, such as
    /// PlayerPrefs on NSUserDefaults), and the IronSource and GoogleSignIn pods bring their own. The app target
    /// had none, so nothing declared which data the app collects, or that the device id is used for tracking (IDFA
    /// through LevelPlay, after the ATT yes). This manifest says that, and Xcode's privacy report merges all of them.
    ///
    /// <see cref="DataTypes"/> must match "App Store Connect: App Privacy" in
    /// docs/runbooks/store-privacy-declarations.md: change both together.
    ///
    /// The native plugins in Assets/Plugins/iOS call no required-reason API, so NSPrivacyAccessedAPITypes is
    /// left out (Apple rejects an empty list). A plugin that starts using one (NSUserDefaults, file timestamps,
    /// system boot time, disk space) must add the key with its reason here.
    /// </summary>
    public static class IOSPrivacyManifest
    {
        public const string FileName = "PrivacyInfo.xcprivacy";

        /// <summary>
        /// Fewer SKAdNetwork ids than this means LevelPlay's build-time download failed. Build 0.6.201 had 82.
        /// </summary>
        public const int MinSkAdNetworkIds = 40;

        const string Functionality = "NSPrivacyCollectedDataTypePurposeAppFunctionality";
        const string Analytics     = "NSPrivacyCollectedDataTypePurposeAnalytics";
        const string Advertising   = "NSPrivacyCollectedDataTypePurposeThirdPartyAdvertising";

        public readonly struct DataType
        {
            public readonly string Type;
            public readonly bool Linked;
            public readonly bool Tracking;
            public readonly string[] Purposes;

            public DataType(string type, bool linked, bool tracking, params string[] purposes)
            {
                Type = "NSPrivacyCollectedDataType" + type;
                Linked = linked;
                Tracking = tracking;
                Purposes = purposes;
            }
        }

        /// <summary>One entry per Apple data type; see the store-privacy-declarations table.</summary>
        public static readonly DataType[] DataTypes =
        {
            new DataType("UserID",             linked: true,  tracking: false, Functionality, Analytics),
            new DataType("Name",               linked: true,  tracking: false, Functionality),
            // In the Google or Apple sign-in token sent to UGS Authentication.
            new DataType("EmailAddress",       linked: true,  tracking: false, Functionality),
            new DataType("PurchaseHistory",    linked: true,  tracking: false, Functionality, Analytics),
            new DataType("ProductInteraction", linked: true,  tracking: false, Analytics, Advertising),
            new DataType("AdvertisingData",    linked: true,  tracking: false, Advertising),
            new DataType("GameplayContent",    linked: true,  tracking: false, Functionality),
            // From the IP address: Unity Gaming Services and the ad networks.
            new DataType("CoarseLocation",     linked: true,  tracking: false, Functionality, Analytics, Advertising),
            // The push token (app functionality) and the IDFA, only after the ATT yes (tracking).
            new DataType("DeviceID",           linked: true,  tracking: true,  Advertising, Functionality, Analytics),
            new DataType("CrashData",          linked: false, tracking: false, Functionality, Analytics),
            // Linked: UGS Analytics sends these with the player id.
            new DataType("PerformanceData",    linked: true,  tracking: false, Functionality, Analytics, Advertising),
            new DataType("OtherDiagnosticData", linked: true, tracking: false, Functionality, Analytics),
        };

        /// <summary>The PrivacyInfo.xcprivacy plist for the app target.</summary>
        public static string BuildXml()
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
            sb.Append("<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n");
            sb.Append("<plist version=\"1.0\">\n<dict>\n");
            // No NSPrivacyTracking or NSPrivacyTrackingDomains: Apple rejects tracking = true with no domains
            // (ITMS-91064, build 0.6.277; see TN3181), and iOS blocks every listed domain until the ATT yes, which
            // could stop ads for players who decline. The ad pods list no domains either. The device id's own
            // tracking flag below still declares the IDFA.
            sb.Append("\t<key>NSPrivacyCollectedDataTypes</key>\n\t<array>\n");
            foreach (var t in DataTypes)
            {
                sb.Append("\t\t<dict>\n");
                sb.Append($"\t\t\t<key>NSPrivacyCollectedDataType</key>\n\t\t\t<string>{t.Type}</string>\n");
                sb.Append($"\t\t\t<key>NSPrivacyCollectedDataTypeLinked</key>\n\t\t\t<{(t.Linked ? "true" : "false")}/>\n");
                sb.Append($"\t\t\t<key>NSPrivacyCollectedDataTypeTracking</key>\n\t\t\t<{(t.Tracking ? "true" : "false")}/>\n");
                sb.Append("\t\t\t<key>NSPrivacyCollectedDataTypePurposes</key>\n\t\t\t<array>\n");
                foreach (string p in t.Purposes) sb.Append($"\t\t\t\t<string>{p}</string>\n");
                sb.Append("\t\t\t</array>\n\t\t</dict>\n");
            }
            sb.Append("\t</array>\n</dict>\n</plist>\n");
            return sb.ToString();
        }

        /// <summary>SKAdNetworkIdentifier entries in an Info.plist's text.</summary>
        public static int CountSkAdNetworkIds(string infoPlist) =>
            string.IsNullOrEmpty(infoPlist) ? 0
                : Regex.Matches(infoPlist, @"<key>\s*SKAdNetworkIdentifier\s*</key>").Count;

        /// <summary>
        /// What is missing from a built Info.plist for ads on iOS: the ATT usage string (iOS kills the app on the
        /// prompt without it) and LevelPlay's SKAdNetwork ids (downloaded at build time; a failed download only
        /// logs an error, and the build shipped without ad attribution). Empty when all is there.
        /// </summary>
        public static List<string> MissingAdPrivacyEntries(string infoPlist)
        {
            var missing = new List<string>();
            if (infoPlist == null || !infoPlist.Contains("<key>NSUserTrackingUsageDescription</key>"))
                missing.Add("NSUserTrackingUsageDescription (IOSTrackingPostProcess)");
            int ids = CountSkAdNetworkIds(infoPlist);
            if (ids < MinSkAdNetworkIds)
                missing.Add($"SKAdNetworkItems: {ids} ids, expected at least {MinSkAdNetworkIds} (LevelPlay's " +
                            "build-time download, NetworkManagerSettings.AddNetworksSkadnetworkID)");
            return missing;
        }

#if UNITY_IOS
        /// <summary>
        /// Runs after LevelPlay's SKAdNetwork step (order 0) and IOSTrackingPostProcess (order 3): adds the app
        /// manifest to the main target's resources, then fails the build when Info.plist lacks the ad-privacy entries.
        /// </summary>
        public sealed class PostProcess : IPostprocessBuildWithReport
        {
            public int callbackOrder => 1000;

            public void OnPostprocessBuild(BuildReport report)
            {
                if (report.summary.platform != BuildTarget.iOS) return;
                string buildPath = report.summary.outputPath;

                File.WriteAllText(Path.Combine(buildPath, FileName), BuildXml());
                string projectPath = PBXProject.GetPBXProjectPath(buildPath);
                var project = new PBXProject();
                project.ReadFromFile(projectPath);
                if (!project.ContainsFileByProjectPath(FileName))
                {
                    string target = project.GetUnityMainTargetGuid();
                    string file = project.AddFile(FileName, FileName);
                    project.AddFileToBuildSection(target, project.GetResourcesBuildPhaseByTarget(target), file);
                    project.WriteToFile(projectPath);
                }
                Debug.Log("[IOSPrivacyManifest] Added the app's PrivacyInfo.xcprivacy to the main target.");

                string plist = File.ReadAllText(Path.Combine(buildPath, "Info.plist"));
                var missing = MissingAdPrivacyEntries(plist);
                if (missing.Count > 0)
                    throw new BuildFailedException("[IOSPrivacyManifest] Info.plist is missing: " +
                                                   string.Join("; ", missing) + ". Rebuild with network access.");
                Debug.Log($"[IOSPrivacyManifest] Info.plist has the ATT string and {CountSkAdNetworkIds(plist)} SKAdNetwork ids.");
            }
        }
#endif
    }
}
