using System.IO;
using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// The External Dependency Manager must deliver the iOS SDKs as CocoaPods. With its Swift Package Manager
    /// setting on (its default) it leaves every pod that has a Swift package (the LevelPlay ones) out of the Podfile,
    /// and IOSPodfileVerifier then fails the iOS build. Only that build would notice, so check the committed files here.
    /// </summary>
    public class IosPodSettingsTests
    {
        const string Fix = "Turn off Project Settings > External Dependency Manager > iOS Resolver > " +
                           "Swift Package Manager Integration and commit both files (docs/runbooks/ci-setup.md)";

        static string Settings(string file) =>
            File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(), "ProjectSettings", file));

        /// <summary>The file builds read. A missing line means on.</summary>
        [Test]
        public void ResolverSettings_HaveSwiftPackagesOff()
        {
            StringAssert.Contains("name=\"Google.IOSResolver.SwiftPackageManagerEnabled\" value=\"False\"",
                Settings("GvhProjectSettings.xml"), Fix);
        }

        /// <summary>The copy the settings window shows; saving that window writes it back to the file above.</summary>
        [Test]
        public void SettingsWindow_HasSwiftPackagesOff()
        {
            StringAssert.IsMatch(@"swiftPackageManagerEnabled:\s+value: 0\b",
                Settings("ExternalDependencyManagerResolverSettings.asset"), Fix);
        }
    }
}
