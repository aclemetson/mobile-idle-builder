using System.Linq;
using System.Xml.Linq;
using MobileIdleBuilder.Editor;
using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    /// <summary>f5 (#176): the app privacy manifest and the iOS ad-privacy build check.</summary>
    public class IOSPrivacyManifestTests
    {
        static XElement RootDict() => XDocument.Parse(IOSPrivacyManifest.BuildXml()).Root.Element("dict");

        /// <summary>The value element after a key in a plist dict.</summary>
        static XElement ValueOf(XElement dict, string key) =>
            dict.Elements("key").First(k => k.Value == key).ElementsAfterSelf().First();

        // Apple's TN3181: an empty list is invalid, and tracking = true needs at least one domain (ITMS-91064).
        [Test]
        public void Manifest_HasNoKeysAppleRejects()
        {
            var dict = RootDict();
            var keys = dict.Elements("key").Select(k => k.Value).ToList();
            CollectionAssert.DoesNotContain(keys, "NSPrivacyTracking");
            CollectionAssert.DoesNotContain(keys, "NSPrivacyTrackingDomains");
            Assert.IsEmpty(dict.Descendants("array").Where(a => !a.HasElements), "empty arrays");
        }

        [Test]
        public void Manifest_ListsEachDataType_FromTheStorePrivacyTable_Once()
        {
            var entries = ValueOf(RootDict(), "NSPrivacyCollectedDataTypes").Elements("dict").ToList();
            var types = entries.Select(e => ValueOf(e, "NSPrivacyCollectedDataType").Value).ToList();
            CollectionAssert.AllItemsAreUnique(types);
            CollectionAssert.AreEquivalent(new[]
            {
                "NSPrivacyCollectedDataTypeUserID", "NSPrivacyCollectedDataTypeName",
                "NSPrivacyCollectedDataTypePurchaseHistory", "NSPrivacyCollectedDataTypeProductInteraction",
                "NSPrivacyCollectedDataTypeAdvertisingData", "NSPrivacyCollectedDataTypeGameplayContent",
                "NSPrivacyCollectedDataTypeCoarseLocation", "NSPrivacyCollectedDataTypeEmailAddress",
                "NSPrivacyCollectedDataTypeDeviceID", "NSPrivacyCollectedDataTypeCrashData",
                "NSPrivacyCollectedDataTypePerformanceData", "NSPrivacyCollectedDataTypeOtherDiagnosticData",
            }, types, "keep in step with docs/runbooks/store-privacy-declarations.md");

            foreach (var e in entries)
                Assert.IsNotEmpty(ValueOf(e, "NSPrivacyCollectedDataTypePurposes").Elements("string"),
                                  ValueOf(e, "NSPrivacyCollectedDataType").Value);

            // Only the device id (IDFA after the ATT yes) is used for tracking; crash reports are not linked.
            var device = entries.Single(e => ValueOf(e, "NSPrivacyCollectedDataType").Value.EndsWith("DeviceID"));
            Assert.AreEqual("true", ValueOf(device, "NSPrivacyCollectedDataTypeTracking").Name.LocalName);
            Assert.AreEqual(1, entries.Count(e => ValueOf(e, "NSPrivacyCollectedDataTypeTracking").Name.LocalName == "true"));
            var crash = entries.Single(e => ValueOf(e, "NSPrivacyCollectedDataType").Value.EndsWith("CrashData"));
            Assert.AreEqual("false", ValueOf(crash, "NSPrivacyCollectedDataTypeLinked").Name.LocalName);
        }

        static string Plist(int skAdIds, bool usageString)
        {
            string items = string.Concat(Enumerable.Range(0, skAdIds).Select(i =>
                $"<dict><key>SKAdNetworkIdentifier</key><string>id{i}.skadnetwork</string></dict>"));
            string usage = usageString ? "<key>NSUserTrackingUsageDescription</key><string>x</string>" : "";
            return $"<plist><dict>{usage}<key>SKAdNetworkItems</key><array>{items}</array></dict></plist>";
        }

        [Test]
        public void AdPrivacyCheck_Passes_WithTheUsageString_AndLevelPlaysIds()
        {
            Assert.AreEqual(82, IOSPrivacyManifest.CountSkAdNetworkIds(Plist(82, true)));
            Assert.IsEmpty(IOSPrivacyManifest.MissingAdPrivacyEntries(Plist(82, true)));
        }

        [Test]
        public void AdPrivacyCheck_FailsTheBuild_WhenTheDownloadFailed_OrTheUsageStringIsMissing()
        {
            var noIds = IOSPrivacyManifest.MissingAdPrivacyEntries(Plist(0, true));
            Assert.AreEqual(1, noIds.Count);
            StringAssert.Contains("SKAdNetworkItems", noIds[0]);
            Assert.AreEqual(1, IOSPrivacyManifest.MissingAdPrivacyEntries(
                Plist(IOSPrivacyManifest.MinSkAdNetworkIds - 1, true)).Count, "a partial list");
            var noUsage = IOSPrivacyManifest.MissingAdPrivacyEntries(Plist(82, false));
            StringAssert.Contains("NSUserTrackingUsageDescription", noUsage.Single());
            Assert.AreEqual(2, IOSPrivacyManifest.MissingAdPrivacyEntries(null).Count);
        }
    }
}
