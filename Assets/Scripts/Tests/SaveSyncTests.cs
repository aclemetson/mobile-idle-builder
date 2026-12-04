using System;
using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Cross-device saves (docs/agents/save-system.md): the local-vs-cloud decision, the sync marker,
    /// the save summaries shown in the "Two saves found" choice and the Settings account text.
    /// </summary>
    [TestFixture]
    public class SaveSyncTests
    {
        const string P = "player-1";
        const string T9  = "2026-11-14T09:00:00.0000000Z";
        const string T10 = "2026-11-14T10:00:00.0000000Z";
        const string T11 = "2026-11-14T11:00:00.0000000Z";

        static SaveData Save(string stamp) => new SaveData { lastSaved = stamp };
        static SaveSync.Marker Marker(string player, string stamp, ulong hash) =>
            SaveSync.ParseMarker(SaveSync.FormatMarker(player, stamp, hash));

        static SaveSyncAction Decide(SaveData local, ulong hash, SaveData cloud, SaveSync.Marker marker,
                                     bool isNew = false, bool switched = false) =>
            SaveSync.Decide(local, hash, isNew, cloud, marker, P, switched);

        [Test]
        public void NoCloudSave_KeepsLocal() =>
            Assert.AreEqual(SaveSyncAction.KeepLocal, Decide(Save(T10), 1, null, default));

        [Test]
        public void NewGame_TakesCloud() =>
            Assert.AreEqual(SaveSyncAction.TakeCloud, Decide(Save(null), 1, Save(T9), default, isNew: true));

        [Test]
        public void NoMarker_NewerStampWins()
        {
            Assert.AreEqual(SaveSyncAction.TakeCloud, Decide(Save(T9), 1, Save(T10), default));
            Assert.AreEqual(SaveSyncAction.KeepLocal, Decide(Save(T11), 1, Save(T10), default));
        }

        [Test]
        public void OnlyCloudChanged_TakesCloud() =>
            Assert.AreEqual(SaveSyncAction.TakeCloud, Decide(Save(T11), 5, Save(T10), Marker(P, T9, 5)));

        [Test]
        public void OnlyLocalChanged_KeepsLocal() =>
            Assert.AreEqual(SaveSyncAction.KeepLocal, Decide(Save(T11), 6, Save(T9), Marker(P, T9, 5)));

        [Test]
        public void NeitherChanged_KeepsLocal_EvenThoughTheLocalStampMoved() =>
            Assert.AreEqual(SaveSyncAction.KeepLocal, Decide(Save(T11), 5, Save(T9), Marker(P, T9, 5)),
                "every autosave re-stamps the file; only content counts on the local side");

        [Test]
        public void BothChanged_Asks() =>
            Assert.AreEqual(SaveSyncAction.AskPlayer, Decide(Save(T11), 6, Save(T10), Marker(P, T9, 5)));

        // The marker is written before a push. If the app dies before the push lands, the cloud still holds
        // an older save than the marker names: our lost push, not another device. Seen on device 2026-11-17:
        // every launch took the older cloud save, and with an unpushed autosave it asked during the load.

        [Test]
        public void CloudOlderThanMarker_LostPush_KeepsLocal() =>
            Assert.AreEqual(SaveSyncAction.KeepLocal, Decide(Save(T11), 5, Save(T9), Marker(P, T10, 5)),
                "the device log case: cloud 16:09:12, marker = local 16:09:33");

        [Test]
        public void CloudOlderThanMarker_WithLocalAutosaveOnTop_KeepsLocalWithoutAsking() =>
            Assert.AreEqual(SaveSyncAction.KeepLocal, Decide(Save(T11), 6, Save(T9), Marker(P, T10, 5)),
                "the stuck-at-99% case: used to ask 'which save?' during the load");

        [Test]
        public void CloudNewerThanMarker_StillTakesCloud() =>
            Assert.AreEqual(SaveSyncAction.TakeCloud, Decide(Save(T11), 5, Save(T11), Marker(P, T10, 5)),
                "another device's push carries a newer stamp");

        [Test]
        public void CloudChangedSince_UnreadableStampsCountAsChanged()
        {
            Assert.IsFalse(SaveSync.CloudChangedSince(T10, T10));
            Assert.IsFalse(SaveSync.CloudChangedSince(T9, T10));
            Assert.IsTrue(SaveSync.CloudChangedSince(T11, T10));
            Assert.IsTrue(SaveSync.CloudChangedSince("garbage", T10));
            Assert.IsTrue(SaveSync.CloudChangedSince(T9, "garbage"));
            Assert.IsTrue(SaveSync.CloudChangedSince(null, T10));
        }

        [Test]
        public void SigningBackInAsTheSamePlayer_IsNotAnAccountSwitch()
        {
            Assert.IsFalse(UGSCloudSaveService.IsAccountSwitch("player-1", "player-1"),
                "Google was already linked: same player, same save, nothing to ask");
            Assert.IsTrue(UGSCloudSaveService.IsAccountSwitch("guest-7", "player-1"));
            Assert.IsFalse(UGSCloudSaveService.IsAccountSwitch("guest-7", null));
        }

        [Test]
        public void AccountSwitched_Asks() =>
            Assert.AreEqual(SaveSyncAction.AskPlayer, Decide(Save(T11), 6, Save(T10), default, switched: true));

        [Test]
        public void MarkerFromAnotherPlayer_Asks() =>
            Assert.AreEqual(SaveSyncAction.AskPlayer, Decide(Save(T11), 5, Save(T10), Marker("guest-7", T9, 5)));

        [Test]
        public void AccountSwitched_ButFreshInstall_TakesCloudWithoutAsking() =>
            Assert.AreEqual(SaveSyncAction.TakeCloud, Decide(Save(null), 1, Save(T10), default, isNew: true, switched: true));

        [Test]
        public void Marker_RoundTrips_AndRejectsGarbage()
        {
            var m = Marker(P, T10, 18446744073709551615UL);
            Assert.IsTrue(m.IsSet);
            Assert.AreEqual(P, m.PlayerId);
            Assert.AreEqual(T10, m.CloudStamp);
            Assert.AreEqual(ulong.MaxValue, m.LocalHash);
            Assert.IsFalse(SaveSync.ParseMarker("").IsSet);
            Assert.IsFalse(SaveSync.ParseMarker("a|b").IsSet);
            Assert.IsFalse(SaveSync.ParseMarker("a|b|notanumber").IsSet);
        }

        // ── Another account's save (#646) ─────────────────────────────────────

        static SaveData Owned(string stamp, string owner, CloudAccountKind kind) =>
            new SaveData { lastSaved = stamp, ownerPlayerId = owner, ownerAccountKind = kind };

        [Test]
        public void Marker_CarriesTheOwnerKind_AndReadsOldThreePartMarkers()
        {
            var m = SaveSync.ParseMarker(SaveSync.FormatMarker(P, T10, 5, CloudAccountKind.Apple));
            Assert.IsTrue(m.IsSet);
            Assert.AreEqual(CloudAccountKind.Apple, m.OwnerKind);
            Assert.AreEqual(5UL, m.LocalHash);
            Assert.AreEqual(CloudAccountKind.None, Marker(P, T10, 5).OwnerKind);
            Assert.AreEqual($"{P}|{T10}|5", SaveSync.FormatMarker(P, T10, 5), "no kind: the old format");
            Assert.IsFalse(SaveSync.ParseMarker($"{P}|{T10}|5|99").IsSet, "an unknown kind is garbage");
        }

        [Test]
        public void AnotherSignedInAccountsSave_TakesThisPlayersCloudSave_WithoutAsking()
        {
            var local = Owned(T11, "friend", CloudAccountKind.Google);
            Assert.AreEqual(SaveSyncAction.TakeCloud, Decide(local, 5, Save(T9), Marker("friend", T9, 5)));
            Assert.AreEqual(SaveSyncAction.TakeCloud, Decide(local, 5, Save(T9), default, switched: true));
            Assert.AreEqual(SaveSyncAction.TakeCloud,
                            Decide(Owned(T11, "friend", CloudAccountKind.Apple), 5, Save(T9), default));
        }

        [Test]
        public void AnotherSignedInAccountsSave_NoCloudSave_StartsFresh_UnlessTheCloudWasUnreadable()
        {
            var local = Owned(T11, "friend", CloudAccountKind.Google);
            Assert.AreEqual(SaveSyncAction.StartFresh, Decide(local, 5, null, default));
            Assert.AreEqual(SaveSyncAction.KeepLocal,
                            SaveSync.Decide(local, 5, false, null, default, P, false, cloudFetchFailed: true));
        }

        [Test]
        public void GuestSave_StillAsks_AndThisPlayersOwnSave_FollowsTheNormalRules()
        {
            Assert.AreEqual(SaveSyncAction.AskPlayer,
                            Decide(Owned(T11, "guest-7", CloudAccountKind.Guest), 5, Save(T10), default, switched: true));
            Assert.AreEqual(SaveSyncAction.KeepLocal,
                            Decide(Owned(T11, "guest-7", CloudAccountKind.Guest), 5, null, default));
            Assert.AreEqual(SaveSyncAction.KeepLocal,
                            Decide(Owned(T10, P, CloudAccountKind.Google), 5, Save(T10), Marker(P, T10, 5)));
        }

        [Test]
        public void Owner_FromTheSave_ElseFromTheMarker()
        {
            Assert.IsTrue(SaveSync.BelongsToOtherAccount(Save(T10),
                SaveSync.ParseMarker(SaveSync.FormatMarker("friend", T9, 1, CloudAccountKind.Google)), P),
                "a save from before #646 uses the marker's owner");
            Assert.IsFalse(SaveSync.BelongsToOtherAccount(Save(T10), Marker("friend", T9, 1), P),
                "an old marker without a kind: unknown owner, the old behaviour");
            Assert.IsFalse(SaveSync.BelongsToOtherAccount(Owned(T10, P, CloudAccountKind.Google),
                SaveSync.ParseMarker(SaveSync.FormatMarker("friend", T9, 1, CloudAccountKind.Google)), P),
                "the save's own owner wins over the marker");
            Assert.IsFalse(SaveSync.BelongsToOtherAccount(Owned(T10, "friend", CloudAccountKind.Google), default, null),
                "not signed in: nothing to protect");
        }

        // ── Account-swap guard (f3) ───────────────────────────────────────────

        [Test]
        public void OwnerStamp_NeverTurnsASignedInAccountBackIntoAGuest()
        {
            Assert.AreEqual(CloudAccountKind.Google,
                SaveSync.OwnerKindToStamp("friend", CloudAccountKind.Google, "friend", CloudAccountKind.Guest),
                "identities unreadable this launch: the friend's account save stays an account save");
            Assert.AreEqual(CloudAccountKind.Apple,
                SaveSync.OwnerKindToStamp("friend", CloudAccountKind.Apple, "friend", CloudAccountKind.Guest));
            Assert.AreEqual(CloudAccountKind.Google,
                SaveSync.OwnerKindToStamp("guest-7", CloudAccountKind.Guest, "guest-7", CloudAccountKind.Google),
                "a guest that links Google upgrades");
            Assert.AreEqual(CloudAccountKind.Guest,
                SaveSync.OwnerKindToStamp("friend", CloudAccountKind.Google, "guest-7", CloudAccountKind.Guest),
                "another player's stamp is replaced (the push guard runs before this)");
            Assert.AreEqual(CloudAccountKind.Guest,
                SaveSync.OwnerKindToStamp(null, CloudAccountKind.None, P, CloudAccountKind.Guest));
        }

        [Test]
        public void FriendsSave_ReadAsGuestOnce_StillCannotMoveIntoYourAccount()
        {
            // Signed in as the friend; one launch misreads the friend as a guest and re-stamps the save.
            var local = Owned(T11, "friend", CloudAccountKind.Google);
            local.ownerAccountKind = SaveSync.OwnerKindToStamp(local.ownerPlayerId, local.ownerAccountKind,
                                                               "friend", CloudAccountKind.Guest);
            // Then you sign in as yourself: your cloud save wins without asking, never "keep this device's save".
            Assert.AreEqual(SaveSyncAction.TakeCloud, Decide(local, 5, Save(T9), default, switched: true));
            Assert.AreEqual(SaveSyncAction.StartFresh, Decide(local, 5, null, default));
        }

        [Test]
        public void ContentHash_IgnoresTheStamp_AndLeavesItAlone()
        {
            var a = new SaveData { prestigeCount = 2, lastSaved = T9 };
            var b = new SaveData { prestigeCount = 2, lastSaved = T10 };
            Assert.AreEqual(LocalSaveService.ContentHash(a), LocalSaveService.ContentHash(b));
            Assert.AreEqual(T9, a.lastSaved);
            b.prestigeCount = 3;
            Assert.AreNotEqual(LocalSaveService.ContentHash(a), LocalSaveService.ContentHash(b));
        }

        [Test]
        public void Summary_ShowsPrestigeResearchNetWorthAndAge()
        {
            var save = new SaveData { prestigeCount = 3, lastKnownNetWorth = 1500f, lastSaved = T9 };
            save.unlockedResearch.Add("a");
            save.unlockedResearch.Add("b");
            string s = SaveSync.Summary(save, new DateTime(2026, 11, 14, 12, 0, 0, DateTimeKind.Utc));
            StringAssert.Contains("Prestige 3, 2 research", s);
            StringAssert.Contains("Net worth", s);
            StringAssert.Contains("Last played 3 h ago", s);
        }

        [TestCase(30,      "just now")]
        [TestCase(300,     "5 min ago")]
        [TestCase(7200,    "2 h ago")]
        [TestCase(86400,   "1 day ago")]
        [TestCase(259200,  "3 days ago")]
        public void Ago_Buckets(int secondsAgo, string expected)
        {
            var now = new DateTime(2026, 11, 14, 12, 0, 0, DateTimeKind.Utc);
            Assert.AreEqual(expected, SaveSync.Ago(now.AddSeconds(-secondsAgo).ToString("o"), now));
            Assert.AreEqual("unknown", SaveSync.Ago(null, now));
        }

        // ── Settings account row ──────────────────────────────────────────

        [Test]
        public void AccountText_Google_ShowsEmailAndShortId()
        {
            string s = HUDSettingsSubController.AccountText(CloudAccountKind.Google, "me@example.com",
                                                             "abcdefghijklmnop", null, null);
            StringAssert.Contains("Google: me@example.com", s);
            StringAssert.Contains("Player ID abcdefgh", s);
            StringAssert.DoesNotContain("ijkl", s);
        }

        [Test]
        public void AccountText_Guest_SaysDeviceOnly_AndShowsTheLastError()
        {
            string s = HUDSettingsSubController.AccountText(CloudAccountKind.Guest, null, "guest123", "audience mismatch", null);
            StringAssert.Contains("this device only", s);
            StringAssert.Contains("Last sign-in failed: audience mismatch", s);
        }

        [Test]
        public void AccountText_Apple_ShowsTheRelayEmail_OrJustApple()
        {
            StringAssert.Contains("Apple: abc@privaterelay.appleid.com",
                HUDSettingsSubController.AccountText(CloudAccountKind.Apple, "abc@privaterelay.appleid.com", "p1", null, null));
            StringAssert.Contains("Signed in with Apple",
                HUDSettingsSubController.AccountText(CloudAccountKind.Apple, null, "p1", null, null));
        }

        [Test]
        public void AccountText_Guest_OffersApple_OnlyWhereItIsAvailable()
        {
            StringAssert.Contains("Sign in with Apple or Google",
                HUDSettingsSubController.AccountText(CloudAccountKind.Guest, null, "g", null, null, appleAvailable: true));
            StringAssert.DoesNotContain("Apple",
                HUDSettingsSubController.AccountText(CloudAccountKind.Guest, null, "g", null, null, appleAvailable: false));
        }

        [Test]
        public void Settings_HasTheAppleButton_HiddenUntilRefresh()
        {
            var uxml = System.IO.File.ReadAllText("Assets/UI/GameHUD.uxml");
            StringAssert.Contains("name=\"btn-apple-sign-in\"", uxml);
            StringAssert.Contains("apple-sign-in-btn hidden", uxml);
        }

        [Test]
        public void AccountText_Offline_HasNoPlayerId() =>
            StringAssert.DoesNotContain("Player ID",
                HUDSettingsSubController.AccountText(CloudAccountKind.None, null, "x", null, null));

        // ── UXML ──────────────────────────────────────────────────────────

        [TestCase("save-choice-modal")]
        [TestCase("save-choice__local")]
        [TestCase("save-choice__cloud")]
        [TestCase("save-choice__local-summary")]
        [TestCase("save-choice__cloud-summary")]
        [TestCase("save-choice__confirm")]
        [TestCase("save-choice__back")]
        [TestCase("settings-account")]
        [TestCase("btn-google-sign-in")]
        public void GameHudUxml_HasElement(string name)
        {
            var doc = System.Xml.Linq.XDocument.Load("Assets/UI/GameHUD.uxml");
            bool found = false;
            foreach (var e in doc.Descendants())
                if ((string)e.Attribute("name") == name) { found = true; break; }
            Assert.IsTrue(found, $"{name} missing from GameHUD.uxml");
        }
    }
}
