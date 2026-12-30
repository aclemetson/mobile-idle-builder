using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace MobileIdleBuilder.Editor
{
    public static class BuildScript
    {
        // The name under the icon on an Android device. Set for the build only: productName in ProjectSettings is
        // also the Editor's save folder (persistentDataPath), so changing it there would orphan local saves.
        public const string AndroidAppName = "Quantum Foundry";

        // Store builds (#416): no dev console, UGS production environment, store code N*10+2 (StoreVersion).
        public static void BuildAndroid()    => BuildAndroidInternal(appBundle: true, BuildVariant.Production);
        public static void BuildAndroidApk() => BuildAndroidInternal(appBundle: false, BuildVariant.Production);

        // Internal testing build: compiles in the dev console and dev-only tooling (DEVELOPMENT_BUILD) and points
        // at the UGS development environment (DEV_ENVIRONMENT), but produces a normal (non-debuggable) release
        // bundle. We do NOT use BuildOptions.Development -- in Unity 6 that sets android:debuggable="true" in the
        // manifest, which Google Play rejects ("APK is marked as debuggable").
        public static void BuildAndroidDevelopment() => BuildAndroidInternal(appBundle: true, BuildVariant.Development);

        // Same dev tooling as BuildAndroidDevelopment, as an APK for sideloading with
        // `adb install -r` (device testing without a Play upload, e.g. notifications).
        public static void BuildAndroidDevelopmentApk() => BuildAndroidInternal(appBundle: false, BuildVariant.Development);

        // External testers (f6): the store build (no dev console) on the UGS qa environment, store code N*10+1.
        // Play closed track "qa" via release-qa.yml.
        public static void BuildAndroidQa() => BuildAndroidInternal(appBundle: true, BuildVariant.Qa);

        public static void BuildWindows()
        {
            string version    = PlayerSettings.bundleVersion;
            string outputDir  = Path.Combine(Directory.GetCurrentDirectory(), "build", "Windows");
            Directory.CreateDirectory(outputDir);
            string outputPath = Path.Combine(outputDir, $"{Application.productName}-v{version}.exe");

            var options = new BuildPlayerOptions
            {
                scenes           = ScenePaths(BuildVariant.Development),
                locationPathName = outputPath,
                target           = BuildTarget.StandaloneWindows64,
                options          = BuildOptions.None,
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result != BuildResult.Succeeded)
            {
                GameLogger.Error($"Windows build failed: {report.summary.result}");
                EditorApplication.Exit(1);
            }
            else
            {
                GameLogger.Info($"Windows build succeeded: {outputPath}");
                EditorApplication.Exit(0);
            }
        }

        // App Store build (#416): no dev console, UGS production environment.
        public static void BuildIOS() => BuildIOSInternal(BuildVariant.Production);

        // TestFlight internal build: dev console + UGS development environment, the iOS twin of
        // BuildAndroidDevelopment.
        public static void BuildIOSDevelopment() => BuildIOSInternal(BuildVariant.Development);

        // External TestFlight group (f6): the QA twin of BuildAndroidQa.
        public static void BuildIOSQa() => BuildIOSInternal(BuildVariant.Qa);

        private static void BuildIOSInternal(BuildVariant variant)
        {
            string outputDir = Path.Combine(Directory.GetCurrentDirectory(), "build", "iOS");
            Directory.CreateDirectory(outputDir);

            ConfigureIOSSigning();

            string[] extraDefines = StoreVersion.ExtraDefines(variant);
            LogVariant("iOS", variant, extraDefines);

            // iOS build output is a folder (Xcode project), not a single file.
            var options = new BuildPlayerOptions
            {
                scenes           = ScenePaths(variant),
                locationPathName = outputDir,
                target           = BuildTarget.iOS,
                options          = BuildOptions.None,
                // Same as Android: the symbols only, not BuildOptions.Development (no debuggable player).
                extraScriptingDefines = extraDefines,
            };

            BuildResult result = BuildWithStoreCode(options, variant);
            if (result != BuildResult.Succeeded)
            {
                GameLogger.Error($"iOS build failed: {result}");
                EditorApplication.Exit(1);
            }
            else
            {
                GameLogger.Info($"iOS Xcode project generated: {outputDir}");
                // game-ci/unity-builder v6 (game-ci CLI) fails the job unless the log contains this exact text
                // or its own "# Build results #" block, which a custom buildMethod never prints.
                UnityEngine.Debug.Log("Build succeeded!");
                EditorApplication.Exit(0);
            }
        }

        private static void BuildAndroidInternal(bool appBundle, BuildVariant variant)
        {
            string version   = PlayerSettings.bundleVersion;
            string ext       = appBundle ? "aab" : "apk";
            string outputDir = Path.Combine(Directory.GetCurrentDirectory(), "build", "Android");
            Directory.CreateDirectory(outputDir);
            string outputPath = Path.Combine(outputDir, $"{Application.productName}-v{version}.{ext}");

            ConfigureAndroidKeystore();

            EditorUserBuildSettings.buildAppBundle = appBundle;
            ConfigureAndroidDebugSymbols();

            // The defines go in for compilation only (extraScriptingDefines), while options stays
            // BuildOptions.None so the bundle is a normal release build. Nothing reads Debug.isDebugBuild
            // at runtime.
            string[] extraDefines = StoreVersion.ExtraDefines(variant);
            LogVariant("Android", variant, extraDefines);

            var options = new BuildPlayerOptions
            {
                scenes = ScenePaths(variant),
                locationPathName = outputPath,
                target = BuildTarget.Android,
                options = BuildOptions.None,
                extraScriptingDefines = extraDefines,
            };

            string committedName = PlayerSettings.productName;
            BuildResult result;
            try
            {
                PlayerSettings.productName = AndroidAppName;
                result = BuildWithStoreCode(options, variant);
            }
            finally
            {
                PlayerSettings.productName = committedName;
            }

            if (result != BuildResult.Succeeded)
            {
                GameLogger.Error($"Android build failed: {result}");
                EditorApplication.Exit(1);
            }
            else
            {
                GameLogger.Info($"Android build succeeded: {outputPath}");
                EditorApplication.Exit(0);
            }
        }

        // Builds with the store version code (StoreVersion: N*10 + variant) as both the Android versionCode and
        // the iOS CFBundleVersion, so one monotonic counter feeds both stores. The committed values are put back
        // afterwards, so a local build never leaves a x10 code in ProjectSettings for the pre-commit hook to bump.
        private static BuildResult BuildWithStoreCode(BuildPlayerOptions options, BuildVariant variant)
        {
            int committed = PlayerSettings.Android.bundleVersionCode;
            string committedIosBuild = PlayerSettings.iOS.buildNumber;
            int storeCode = StoreVersion.StoreCode(committed, variant);
            try
            {
                PlayerSettings.Android.bundleVersionCode = storeCode;
                PlayerSettings.iOS.buildNumber = storeCode.ToString();
                GameLogger.Info($"Store version code {storeCode} (committed {committed}, variant {variant})");
                return BuildPipeline.BuildPlayer(options).summary.result;
            }
            finally
            {
                PlayerSettings.Android.bundleVersionCode = committed;
                PlayerSettings.iOS.buildNumber = committedIosBuild;
            }
        }

        // prod-release.yml greps the log for "Android build variant: Production, extra defines: (none)" to prove
        // what it built. Debug.Log, not GameLogger: an EditorPrefs log level must never hide this line.
        private static void LogVariant(string platform, BuildVariant variant, string[] extraDefines)
        {
            UnityEngine.Debug.Log($"{platform} build variant: {variant}, extra defines: " +
                                  (extraDefines == null ? "(none)" : string.Join(";", extraDefines)));
        }

        // Signing is automatic / cloud-managed in CI (xcodebuild -allowProvisioningUpdates + an App Store
        // Connect API key), so all we configure here is the team id and automatic signing -- there is no
        // keystore/.p12 to apply at build time.
        private static void ConfigureIOSSigning()
        {
            string teamId = Environment.GetEnvironmentVariable("APPLE_TEAM_ID");
            if (!string.IsNullOrEmpty(teamId))
            {
                PlayerSettings.iOS.appleDeveloperTeamID = teamId;
                PlayerSettings.iOS.appleEnableAutomaticSigning = true;
                GameLogger.Info($"iOS automatic signing enabled for team {teamId}");
            }
            else
            {
                GameLogger.Warning("APPLE_TEAM_ID not set; leaving iOS signing configuration unchanged.");
            }
        }

        // Writes <product>-<version>-v<code>.symbols.zip next to the build so IL2CPP crash frames can be
        // symbolicated (Cloud Diagnostics, and Play Console's native crash view). Full = with line numbers.
        // Zip only, not IncludeInBundle: full IL2CPP symbols inside the AAB would push it past Play's size
        // check. CI keeps the zip as an artifact; see docs/runbooks/cloud-diagnostics-setup.md.
        private static void ConfigureAndroidDebugSymbols()
        {
#if UNITY_ANDROID
            UnityEditor.Android.UserBuildSettings.DebugSymbols.level = Unity.Android.Types.DebugSymbolLevel.Full;
            UnityEditor.Android.UserBuildSettings.DebugSymbols.format = Unity.Android.Types.DebugSymbolFormat.Zip;
            GameLogger.Info("Android debug symbols: Full, symbols.zip");
#endif
        }

        private static void ConfigureAndroidKeystore()
        {
            string keystorePath = Path.Combine(Directory.GetCurrentDirectory(), "secrets", "user.keystore");

            // useCustomKeystore must be enabled BEFORE the keystore name and passwords are
            // assigned: Unity ignores the password setters while it is false, which yields an
            // unsigned AAB that Google Play rejects ("All uploaded bundles must be signed").
            PlayerSettings.Android.useCustomKeystore = true;
            PlayerSettings.Android.keystoreName = keystorePath;
            PlayerSettings.Android.keystorePass = GetEnvOrArg("ANDROID_KEYSTORE_PASS");
            PlayerSettings.Android.keyaliasName = GetEnvOrArg("ANDROID_KEY_ALIAS");
            PlayerSettings.Android.keyaliasPass = GetEnvOrArg("ANDROID_KEY_PASS");
        }

        private static string GetEnvOrArg(string name)
        {
            string value = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrEmpty(value))
                throw new Exception($"Missing required environment variable: {name}");
            return value;
        }

        // Scenes that only the dev console opens (DevBootScene). They stay enabled in the build list for development
        // builds; QA and store builds leave them out, since nothing there can open them.
        private const string DevScenes = "Assets/Scenes/Dev/";

        /// <summary>The scenes a build of <paramref name="variant"/> ships.</summary>
        public static string[] ScenePaths(BuildVariant variant)
        {
            var scenes = new System.Collections.Generic.List<string>();
            foreach (EditorBuildSettingsScene scene in EditorBuildSettings.scenes)
                if (scene.enabled && (variant == BuildVariant.Development || !scene.path.StartsWith(DevScenes, StringComparison.Ordinal)))
                    scenes.Add(scene.path);
            return scenes.ToArray();
        }
    }
}
