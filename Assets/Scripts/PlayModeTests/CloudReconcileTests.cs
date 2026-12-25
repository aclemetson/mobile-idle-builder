using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.PlayModeTests
{
    /// <summary>
    /// Edit Mode test for the cloud-vs-ECS load ordering fix. When the cloud save is newer,
    /// SaveManager must replace Current with it AND flip CloudReconcileDone — the flag
    /// ECSLoadBridge waits on before copying Current into ECS. Without that wait, ECS would
    /// be seeded from stale local data and the next flush would clobber the newer cloud save.
    ///
    /// Drives the reconcile coroutine manually (this assembly runs in edit mode, so the
    /// MonoBehaviour Start lifecycle does not fire) and uses a fake ICloudSaveService so no
    /// live UGS auth / network is required.
    /// </summary>
    public class CloudReconcileTests
    {
        string _savePath, _bakPath, _saveBackup, _bakBackup, _markerBackup;
        GameObject _go;

        [SetUp]
        public void SetUp()
        {
            _savePath   = Path.Combine(LocalSaveService.SaveDirectory, "save.json");
            _bakPath    = _savePath + ".bak";
            _saveBackup = File.Exists(_savePath) ? File.ReadAllText(_savePath) : null;
            _bakBackup  = File.Exists(_bakPath)  ? File.ReadAllText(_bakPath)  : null;
            new LocalSaveService().Delete(); // save.json + .bak + .tmp: Load() falls back to the others (#280)
            if (File.Exists(_bakPath))  File.Delete(_bakPath);
            PlayerPrefs.DeleteKey(SaveManager.k_WipePending);
            _markerBackup = PlayerPrefs.GetString(SaveSync.MarkerKey, null);
            PlayerPrefs.DeleteKey(SaveSync.MarkerKey);
            SaveManager.SaveChoiceOverrideForTests = null;
        }

        [TearDown]
        public void TearDown()
        {
            if (_go != null) { UnityEngine.Object.DestroyImmediate(_go); _go = null; }
            SaveManager.SaveChoiceOverrideForTests = null;
            if (_markerBackup != null) PlayerPrefs.SetString(SaveSync.MarkerKey, _markerBackup);
            else                       PlayerPrefs.DeleteKey(SaveSync.MarkerKey);
            foreach (var f in new[] { SaveManager.ReplacedLocalFile, SaveManager.ReplacedCloudFile })
            {
                string path = Path.Combine(LocalSaveService.SaveDirectory, f);
                if (File.Exists(path)) File.Delete(path);
            }
            new LocalSaveService().Delete(); // save.json + .bak + .tmp: Load() falls back to the others (#280)
            if (File.Exists(_bakPath))  File.Delete(_bakPath);
            if (_saveBackup != null) File.WriteAllText(_savePath, _saveBackup);
            if (_bakBackup  != null) File.WriteAllText(_bakPath,  _bakBackup);
        }

        class FakeCloud : ICloudSaveService
        {
            public SaveData ToReturn;
            public bool Available = true;
            public bool FailPushes;
            public int PushCount;
            public SaveData LastPushed;
            public bool IsAvailable => Available;
            public Task InitializeAsync()                     => Task.CompletedTask;
            public bool FailFetch;
            public bool LastFetchFailed => FailFetch;
            public Task<SaveData> FetchAsync(string playerId) => Task.FromResult(FailFetch ? null : ToReturn);
            public Task<bool> PushAsync(SaveData data)        { PushCount++; LastPushed = data; return Task.FromResult(Available && !FailPushes); }
            public Task DeleteAsync()                         => Task.CompletedTask;

            public string PlayerId = "player-google";
            public bool Switched;
            public CloudAccountKind Kind = CloudAccountKind.Google;
            public CloudAccountKind AccountKind => Kind;
            public string AccountEmail => null;
            public string AccountPlayerId => PlayerId;
            public string LastSignInError => null;
            public bool AccountSwitched => Switched;
            public AccountLinkOutcome GoogleOutcome = AccountLinkOutcome.AlreadyLinked;
            public Task<AccountLinkOutcome> SignInWithGoogleAsync(GoogleAuthMode mode) => Task.FromResult(GoogleOutcome);
            public bool AppleSignInAvailable => false;
            public Task<AccountLinkOutcome> SignInWithAppleAsync() => Task.FromResult(AccountLinkOutcome.Failed);
            public Task DeleteAccountAsync()                  => Task.CompletedTask;
            public Task<bool> StartNewGuestAsync()            => Task.FromResult(true);
            public int SignOuts;
            public Action OnSignOut;
            public void SignOut() { SignOuts++; OnSignOut?.Invoke(); }
        }

        [Test]
        public void Reconcile_CloudNewer_ReplacesCurrentAndSetsFlag()
        {
            _go = new GameObject("SaveManager");
            var sm = _go.AddComponent<SaveManager>();
            RunAwake(sm);   // fresh new-game Current (no save file); creates the real cloud service

            // Cloud copy is "newer" (local lastSaved is empty for a new game) and carries a
            // different tutorial step. Inject the fake before reconciling.
            var cloudSave = new SaveData { lastSaved = DateTime.UtcNow.ToString("o") };
            cloudSave.tutorial.currentStepId = "cloud_step";
            sm.SetCloudServiceForTesting(new FakeCloud { ToReturn = cloudSave });

            Pump(sm.InitialCloudReconcile());

            Assert.IsTrue(sm.CloudReconcileDone, "InitialCloudReconcile should set the flag");
            Assert.AreEqual("cloud_step", SaveManager.Instance.Current.tutorial.currentStepId,
                "Newer cloud save should replace local Current before ECS reads it");
        }

        [Test]
        public void Suspended_NoCloudPush_OnBackground_OrFocusLoss()
        {
            var sm    = NewSaveManager();
            var cloud = new FakeCloud();
            sm.SetCloudServiceForTesting(cloud);
            AccountSuspension.MarkSuspended();
            try
            {
                InvokePrivate(sm, "OnApplicationPause", true);
                Assert.AreEqual(0, cloud.PushCount, "a banned account must not keep pushing (every push is refused)");
            }
            finally
            {
                AccountSuspension.ResetForTests();
            }
        }

        [Test]
        public void OnApplicationPause_Backgrounded_PushesToCloud()
        {
            var sm    = NewSaveManager();
            var cloud = new FakeCloud();
            sm.SetCloudServiceForTesting(cloud);

            InvokePrivate(sm, "OnApplicationPause", true);

            Assert.AreEqual(1, cloud.PushCount, "Backgrounding should push the local save to cloud");
            Assert.AreSame(sm.Current, cloud.LastPushed, "Should push the current SaveData");
        }

        [Test]
        public void OnApplicationFocus_Lost_PushesToCloud()
        {
            var sm    = NewSaveManager();
            var cloud = new FakeCloud();
            sm.SetCloudServiceForTesting(cloud);
            Pump(sm.InitialCloudReconcile());   // focus-loss pushes only once the save is final
            int before = cloud.PushCount;

            InvokePrivate(sm, "OnApplicationFocus", false);

            Assert.AreEqual(before + 1, cloud.PushCount, "Losing focus pushes while the app can still finish the upload");
        }

        [Test]
        public void OnApplicationFocus_Gained_DoesNotPush()
        {
            var sm    = NewSaveManager();
            var cloud = new FakeCloud();
            sm.SetCloudServiceForTesting(cloud);
            Pump(sm.InitialCloudReconcile());
            int before = cloud.PushCount;

            InvokePrivate(sm, "OnApplicationFocus", true);

            Assert.AreEqual(before, cloud.PushCount);
        }

        [Test]
        public void FocusLossThenPause_SameState_PushesOnce()
        {
            var sm    = NewSaveManager();
            var cloud = new FakeCloud();
            sm.SetCloudServiceForTesting(cloud);
            sm.RealtimeNow = () => 0f;
            Pump(sm.InitialCloudReconcile());
            sm.Current.prestigeCount = 3;       // state the cloud has not seen
            int before = cloud.PushCount;

            InvokePrivate(sm, "OnApplicationFocus", false);
            InvokePrivate(sm, "OnApplicationPause", true);   // Android follows focus loss with pause

            Assert.AreEqual(before + 1, cloud.PushCount, "the pause must not upload the state focus loss just pushed");
        }

        [Test]
        public void OnApplicationFocus_LostBeforeReconcile_DoesNotPush()
        {
            var sm    = NewSaveManager();
            var cloud = new FakeCloud();
            sm.SetCloudServiceForTesting(cloud);

            InvokePrivate(sm, "OnApplicationFocus", false);

            Assert.AreEqual(0, cloud.PushCount, "nothing final to upload while still loading");
        }

        [Test]
        public void OnApplicationQuit_PushesToCloud()
        {
            var sm    = NewSaveManager();
            var cloud = new FakeCloud();
            sm.SetCloudServiceForTesting(cloud);

            InvokePrivate(sm, "OnApplicationQuit");

            Assert.AreEqual(1, cloud.PushCount, "Quitting should push the local save to cloud");
        }

        [Test]
        public void OnApplicationQuit_CloudUnavailable_DoesNotPush()
        {
            var sm    = NewSaveManager();
            var cloud = new FakeCloud { Available = false };
            sm.SetCloudServiceForTesting(cloud);

            InvokePrivate(sm, "OnApplicationQuit");

            Assert.AreEqual(0, cloud.PushCount, "Must not push when cloud is unavailable (local stays source of truth)");
        }

        // ── Cross-device saves ────────────────────────────────────────────────

        static SaveData Stamped(int prestige, string stamp) =>
            new SaveData { prestigeCount = prestige, lastSaved = stamp };

        /// <summary>A SaveManager that loaded an existing (non-new) local save with this prestige count.</summary>
        SaveManager ReturningSaveManager(int localPrestige)
        {
            new LocalSaveService().Save(new SaveData { prestigeCount = localPrestige });
            var sm = NewSaveManager();
            Assert.IsFalse(sm.IsNewGame);
            return sm;
        }

        [Test]
        public void FreshInstall_TakesTheCloudSave_AndIsNoLongerANewGame()
        {
            var sm = NewSaveManager();
            Assert.IsTrue(sm.IsNewGame);
            sm.SetCloudServiceForTesting(new FakeCloud { ToReturn = Stamped(4, "2026-11-14T10:00:00.0000000Z") });

            Pump(sm.InitialCloudReconcile());

            Assert.AreEqual(4, sm.Current.prestigeCount);
            Assert.IsFalse(sm.IsNewGame,
                "a pulled cloud save must be applied in full (currency, grid), not skipped as a new game");
            var marker = SaveSync.LoadMarker();
            Assert.AreEqual("player-google", marker.PlayerId);
            Assert.AreEqual("2026-11-14T10:00:00.0000000Z", marker.CloudStamp);
        }

        [Test]
        public void OnlyTheCloudChanged_TakesItWithoutAsking()
        {
            var sm = ReturningSaveManager(2);
            SaveSync.SaveMarker("player-google", "2026-11-14T09:00:00.0000000Z", LocalSaveService.ContentHash(sm.Current));
            bool asked = false;
            SaveManager.SaveChoiceOverrideForTests = (_, __) => { asked = true; return SaveSyncAction.KeepLocal; };
            sm.SetCloudServiceForTesting(new FakeCloud { ToReturn = Stamped(3, "2026-11-14T10:00:00.0000000Z") });

            Pump(sm.InitialCloudReconcile());

            Assert.IsFalse(asked);
            Assert.AreEqual(3, sm.Current.prestigeCount);
            Assert.IsTrue(File.Exists(Path.Combine(LocalSaveService.SaveDirectory, SaveManager.ReplacedLocalFile)),
                "a silent take still keeps this device's save, the only way back if the cloud copy is wrong");
        }

        [Test]
        public void FreshInstall_TakingTheCloudSave_KeepsNoReplacedCopy()
        {
            var sm = NewSaveManager();
            sm.SetCloudServiceForTesting(new FakeCloud { ToReturn = Stamped(4, "2026-11-14T10:00:00.0000000Z") });

            Pump(sm.InitialCloudReconcile());

            Assert.IsFalse(File.Exists(Path.Combine(LocalSaveService.SaveDirectory, SaveManager.ReplacedLocalFile)),
                "a blank new game is not worth keeping");
        }

        [Test]
        public void BothChanged_AsksThePlayer_KeepLocalPushesIt_AndKeepsTheCloudCopy()
        {
            var sm = ReturningSaveManager(5);
            SaveSync.SaveMarker("player-google", "2026-11-14T09:00:00.0000000Z", 12345UL);   // local differs
            SaveManager.SaveChoiceOverrideForTests = (_, __) => SaveSyncAction.KeepLocal;
            var cloud = new FakeCloud { ToReturn = Stamped(3, "2026-11-14T10:00:00.0000000Z") };
            sm.SetCloudServiceForTesting(cloud);

            Pump(sm.InitialCloudReconcile());

            Assert.AreEqual(5, sm.Current.prestigeCount);
            Assert.AreEqual(1, cloud.PushCount, "the kept save replaces the cloud copy right away");
            Assert.IsTrue(File.Exists(Path.Combine(LocalSaveService.SaveDirectory, SaveManager.ReplacedCloudFile)));
            Assert.AreEqual(sm.Current.lastSaved, SaveSync.LoadMarker().CloudStamp);
        }

        [Test]
        public void AccountSwitched_AsksThePlayer_UseCloudReplacesLocal_AndKeepsTheLocalCopy()
        {
            var sm = ReturningSaveManager(1);
            SaveData shownLocal = null, shownCloud = null;
            SaveManager.SaveChoiceOverrideForTests = (l, c) => { shownLocal = l; shownCloud = c; return SaveSyncAction.TakeCloud; };
            sm.SetCloudServiceForTesting(new FakeCloud { ToReturn = Stamped(6, "2026-11-14T10:00:00.0000000Z"), Switched = true });

            Pump(sm.InitialCloudReconcile());

            Assert.AreEqual(1, shownLocal.prestigeCount);
            Assert.AreEqual(6, shownCloud.prestigeCount);
            Assert.AreEqual(6, sm.Current.prestigeCount);
            Assert.IsTrue(File.Exists(Path.Combine(LocalSaveService.SaveDirectory, SaveManager.ReplacedLocalFile)));
            Assert.IsFalse(sm.AwaitingSaveChoice);
        }

        [Test]
        public void Push_RecordsTheSyncMarker()
        {
            var sm = NewSaveManager();
            sm.SetCloudServiceForTesting(new FakeCloud());
            sm.RealtimeNow = () => 0f;

            Pump(sm.SaveToCloud());

            var marker = SaveSync.LoadMarker();
            Assert.AreEqual("player-google", marker.PlayerId);
            Assert.AreEqual(sm.Current.lastSaved, marker.CloudStamp);
            Assert.AreEqual(LocalSaveService.ContentHash(sm.Current), marker.LocalHash);
        }

        [Test]
        public void FailedPush_PutsThePreviousMarkerBack()
        {
            var sm = NewSaveManager();
            SaveSync.SaveMarker("player-google", "old-stamp", 7UL);
            sm.SetCloudServiceForTesting(new FakeCloud { FailPushes = true });
            sm.RealtimeNow = () => 0f;

            Pump(sm.SaveToCloud());

            Assert.AreEqual("old-stamp", SaveSync.LoadMarker().CloudStamp);
        }

        // ── Another account's save (#646) ─────────────────────────────────────

        /// <summary>A returning local save last synced for <paramref name="owner"/>, with the marker to match.</summary>
        SaveManager OwnedSaveManager(int localPrestige, string owner, CloudAccountKind kind)
        {
            new LocalSaveService().Save(new SaveData
            {
                prestigeCount = localPrestige, ownerPlayerId = owner, ownerAccountKind = kind,
            });
            var sm = NewSaveManager();
            Assert.IsFalse(sm.IsNewGame);
            SaveSync.SaveMarker(owner, "2026-11-14T09:00:00.0000000Z", LocalSaveService.ContentHash(sm.Current), kind);
            return sm;
        }

        [Test]
        public void Push_RecordsTheOwner_InTheSaveAndTheMarker()
        {
            var sm = NewSaveManager();
            var cloud = new FakeCloud();
            sm.SetCloudServiceForTesting(cloud);
            sm.RealtimeNow = () => 0f;

            Pump(sm.SaveToCloud());

            Assert.AreEqual("player-google", sm.Current.ownerPlayerId);
            Assert.AreEqual(CloudAccountKind.Google, sm.Current.ownerAccountKind);
            Assert.AreEqual("player-google", cloud.LastPushed.ownerPlayerId);
            Assert.AreEqual(CloudAccountKind.Google, SaveSync.LoadMarker().OwnerKind);
            Assert.AreEqual(LocalSaveService.ContentHash(sm.Current), SaveSync.LoadMarker().LocalHash,
                "the owner is written to disk before the hash is recorded, or the next launch sees a local change");
        }

        [Test]
        public void FriendsAccountSave_ThisPlayerHasACloudSave_TakesItWithoutAsking()
        {
            var sm = OwnedSaveManager(9, "friend-google", CloudAccountKind.Google);
            bool asked = false;
            SaveManager.SaveChoiceOverrideForTests = (_, __) => { asked = true; return SaveSyncAction.KeepLocal; };
            var cloud = new FakeCloud { ToReturn = Stamped(2, "2026-11-14T08:00:00.0000000Z") };
            sm.SetCloudServiceForTesting(cloud);

            Pump(sm.InitialCloudReconcile());

            Assert.IsFalse(asked, "keeping the friend's save must not be offered");
            Assert.AreEqual(2, sm.Current.prestigeCount, "this player's own cloud save wins, even when it is older");
            Assert.AreEqual("player-google", sm.Current.ownerPlayerId);
            Assert.AreEqual(0, cloud.PushCount);
        }

        [Test]
        public void FriendsAccountSave_ThisPlayerHasNoCloudSave_StartsANewGame_AndPushesNothingOfTheFriends()
        {
            var sm = OwnedSaveManager(9, "friend-google", CloudAccountKind.Google);
            var cloud = new FakeCloud { ToReturn = null };
            sm.SetCloudServiceForTesting(cloud);
            sm.RealtimeNow = () => 0f;

            Pump(sm.InitialCloudReconcile());

            Assert.AreEqual(0, sm.Current.prestigeCount);
            Assert.IsTrue(sm.IsNewGame, "a new game, so ECS starts from the defaults");
            Assert.AreEqual("player-google", sm.Current.ownerPlayerId);
            Assert.AreEqual(0, cloud.PushCount);
            Assert.AreEqual(0, new LocalSaveService().Load().prestigeCount, "the friend's save is gone from save.json");

            Pump(sm.SaveToCloud());
            Assert.AreEqual(1, cloud.PushCount);
            Assert.AreEqual(0, cloud.LastPushed.prestigeCount, "only the new game reaches this player's cloud save");
        }

        [Test]
        public void FriendsAccountSave_CloudUnreadable_IsKeptOnTheDevice_ButNeverPushed()
        {
            var sm = OwnedSaveManager(9, "friend-google", CloudAccountKind.Google);
            var cloud = new FakeCloud { FailFetch = true };
            sm.SetCloudServiceForTesting(cloud);
            sm.RealtimeNow = () => 0f;

            Pump(sm.InitialCloudReconcile());
            Assert.AreEqual(9, sm.Current.prestigeCount, "no new game over a save we could not compare with the cloud");

            Pump(sm.SaveToCloud());
            InvokePrivate(sm, "OnApplicationPause", true);
            Assert.AreEqual(0, cloud.PushCount, "the friend's progress must never reach this player's cloud save");
        }

        [Test]
        public void FriendsAccountSave_FromALegacyMarker_IsStillRefused()
        {
            // A save written before #646 has no owner: the marker's owner is used instead.
            var sm = ReturningSaveManager(9);
            SaveSync.SaveMarker("friend-google", "2026-11-14T09:00:00.0000000Z",
                                LocalSaveService.ContentHash(sm.Current), CloudAccountKind.Google);
            var cloud = new FakeCloud { ToReturn = Stamped(2, "2026-11-14T08:00:00.0000000Z") };
            sm.SetCloudServiceForTesting(cloud);

            Pump(sm.InitialCloudReconcile());

            Assert.AreEqual(2, sm.Current.prestigeCount);
        }

        [Test]
        public void GuestSave_MovingIntoAnExistingAccount_StillAsks_AndKeepingItPushesIt()
        {
            var sm = OwnedSaveManager(5, "guest-7", CloudAccountKind.Guest);
            bool asked = false;
            SaveManager.SaveChoiceOverrideForTests = (_, __) => { asked = true; return SaveSyncAction.KeepLocal; };
            var cloud = new FakeCloud { ToReturn = Stamped(3, "2026-11-14T10:00:00.0000000Z"), Switched = true };
            sm.SetCloudServiceForTesting(cloud);

            Pump(sm.InitialCloudReconcile());

            Assert.IsTrue(asked, "a guest's progress may still move into an account");
            Assert.AreEqual(5, sm.Current.prestigeCount);
            Assert.AreEqual(1, cloud.PushCount);
            Assert.AreEqual("player-google", sm.Current.ownerPlayerId, "the kept save now belongs to the account");
            Assert.AreEqual(CloudAccountKind.Google, sm.Current.ownerAccountKind);
        }

        [Test]
        public void GuestSave_AccountWithNoCloudSave_IsKept()
        {
            var sm = OwnedSaveManager(5, "guest-7", CloudAccountKind.Guest);
            var cloud = new FakeCloud { ToReturn = null, Switched = true };
            sm.SetCloudServiceForTesting(cloud);
            sm.RealtimeNow = () => 0f;

            Pump(sm.InitialCloudReconcile());
            Pump(sm.SaveToCloud());

            Assert.AreEqual(5, sm.Current.prestigeCount);
            Assert.AreEqual(1, cloud.PushCount);
            Assert.AreEqual(5, cloud.LastPushed.prestigeCount);
        }

        [Test]
        public void SettingsSwitch_ToAnAccountWithNoCloudSave_WhileHoldingAFriendsSave_StartsANewGame()
        {
            var sm = OwnedSaveManager(9, "friend-google", CloudAccountKind.Google);
            var cloud = new FakeCloud { ToReturn = null, GoogleOutcome = AccountLinkOutcome.SwitchedAccount };
            sm.SetCloudServiceForTesting(cloud);
            string message = null;

            Pump(sm.SignInFromSettings(AccountProvider.Google, m => message = m));

            Assert.AreEqual(0, sm.Current.prestigeCount);
            Assert.AreEqual(0, cloud.PushCount);
            StringAssert.Contains("new game", message);
        }

        [Test]
        public void SettingsSwitch_CloudUnreadable_HoldsPushesUntilRelaunch()
        {
            var sm = OwnedSaveManager(5, "guest-7", CloudAccountKind.Guest);
            var cloud = new FakeCloud { FailFetch = true, GoogleOutcome = AccountLinkOutcome.SwitchedAccount };
            sm.SetCloudServiceForTesting(cloud);
            sm.RealtimeNow = () => 0f;
            string message = null;

            Pump(sm.SignInFromSettings(AccountProvider.Google, m => message = m));
            Pump(sm.SaveToCloud());

            Assert.AreEqual(0, cloud.PushCount, "the account may have a real save we could not read");
            Assert.AreEqual(5, sm.Current.prestigeCount);
            StringAssert.Contains("Restart", message);
        }

        // ── Sign out ──────────────────────────────────────────────────────────

        /// <summary>A signed-in player with 5 prestiges, ready to sign out.</summary>
        (SaveManager sm, FakeCloud cloud) SignedIn()
        {
            var sm = OwnedSaveManager(5, "player-google", CloudAccountKind.Google);
            var cloud = new FakeCloud();
            sm.SetCloudServiceForTesting(cloud);
            sm.RealtimeNow = () => 0f;
            Pump(sm.InitialCloudReconcile());
            return (sm, cloud);
        }

        [Test]
        public void SignOut_SavesFirst_ThenTheNextAccountsSaveLoads()
        {
            var (sm, cloud) = SignedIn();
            int pushedBefore = -1;
            cloud.OnSignOut = () =>
            {
                pushedBefore = cloud.LastPushed.prestigeCount;
                cloud.PlayerId = "player-apple";
                cloud.Kind     = CloudAccountKind.Apple;
                cloud.ToReturn = Stamped(2, "2026-11-14T08:00:00.0000000Z");
            };
            string error = "not called";

            Pump(sm.SignOutFromSettings(e => error = e));

            Assert.IsNull(error);
            Assert.AreEqual(5, pushedBefore, "the progress is in the cloud before the session ends");
            Assert.AreEqual(1, cloud.SignOuts);
            Assert.AreEqual(1, cloud.PushCount, "nothing of the first account reaches the second");
            Assert.AreEqual(2, sm.Current.prestigeCount);
            Assert.AreEqual("player-apple", sm.Current.ownerPlayerId);
            Assert.IsTrue(sm.CloudReconcileDone);
            Assert.IsFalse(sm.SigningOut);
            Assert.IsFalse(sm.CloudPushSuspended);
        }

        [Test]
        public void SignOut_BackIntoTheSameAccount_BringsTheProgressBack_WithoutAsking()
        {
            var (sm, cloud) = SignedIn();
            SaveManager.SaveChoiceOverrideForTests = (_, __) => { Assert.Fail("must not ask"); return SaveSyncAction.KeepLocal; };
            cloud.OnSignOut = () => cloud.ToReturn = JsonUtility.FromJson<SaveData>(JsonUtility.ToJson(cloud.LastPushed));

            Pump(sm.SignOutFromSettings(_ => { }));

            Assert.AreEqual(5, sm.Current.prestigeCount);
            Assert.AreEqual(1, cloud.PushCount, "the blank game in between is never uploaded");
        }

        [Test]
        public void SignOut_WhenTheSaveDoesNotReachTheCloud_StaysSignedIn()
        {
            var (sm, cloud) = SignedIn();
            cloud.FailPushes = true;
            string error = null;

            Pump(sm.SignOutFromSettings(e => error = e));

            StringAssert.Contains("Not signed out", error);
            Assert.AreEqual(0, cloud.SignOuts);
            Assert.AreEqual(5, sm.Current.prestigeCount);
            Assert.IsFalse(sm.CloudPushSuspended);
        }

        [Test]
        public void SignOut_Offline_StaysSignedIn()
        {
            var (sm, cloud) = SignedIn();
            cloud.Available = false;
            string error = null;

            Pump(sm.SignOutFromSettings(e => error = e));

            StringAssert.Contains("offline", error);
            Assert.AreEqual(0, cloud.SignOuts);
            Assert.AreEqual(5, sm.Current.prestigeCount);
        }

        [Test]
        public void SignOut_WhileTheWindowIsOpen_WritesNothing()
        {
            var (sm, cloud) = SignedIn();
            var routine = sm.SignOutFromSettings(_ => { });
            for (int i = 0; i < 1000 && cloud.SignOuts == 0; i++)
            {
                Assert.IsTrue(routine.MoveNext());
                if (cloud.SignOuts == 0 && routine.Current is IEnumerator wait) Pump(wait);
            }
            Assert.IsTrue(sm.SigningOut);
            int pushes = cloud.PushCount;

            InvokePrivate(sm, "OnApplicationPause", true);   // the Apple or Google sheet pauses the app
            Pump(sm.AutoSaveTick());
            InvokePrivate(sm, "OnApplicationQuit");

            Assert.AreEqual(pushes, cloud.PushCount);
            Assert.IsFalse(File.Exists(_savePath), "closing the app here still counts as a fresh install");
            Assert.IsFalse(File.Exists(_bakPath));
            Assert.IsTrue(File.Exists(Path.Combine(LocalSaveService.SaveDirectory, SaveManager.ReplacedLocalFile)));

            Pump(routine);
            Assert.IsFalse(sm.SigningOut);
        }

        [Test]
        public void NewGame_CloudUnreadableAfterSigningIn_IsNotPushed_AndTheNextLaunchAsks()
        {
            var sm = NewSaveManager();
            var cloud = new FakeCloud { FailFetch = true, Switched = true };
            sm.SetCloudServiceForTesting(cloud);
            sm.RealtimeNow = () => 0f;

            Pump(sm.InitialCloudReconcile());
            Pump(sm.SaveToCloud());

            Assert.AreEqual(0, cloud.PushCount);
            Assert.AreEqual(SaveSyncAction.AskPlayer, SaveSync.Decide(sm.Current, 1, false,
                Stamped(6, "2026-11-14T10:00:00.0000000Z"), SaveSync.LoadMarker(), "player-google", false));
        }

        // ── Autosave cloud throttling (#280) ──────────────────────────────────

        [Test]
        public void AutoSave_PushesOnlyWhenStateChangedAndIntervalElapsed()
        {
            var sm    = NewSaveManager();
            var cloud = new FakeCloud();
            sm.SetCloudServiceForTesting(cloud);
            float now = 1000f;
            sm.RealtimeNow = () => now;

            Pump(sm.AutoSaveTick());                       // t=1000
            Assert.AreEqual(1, cloud.PushCount, "First autosave pushes");

            sm.Current.prestigeCount++;
            now += 30f;                                    // t=1030: 30s after the last push started
            Pump(sm.AutoSaveTick());
            Assert.AreEqual(1, cloud.PushCount, "Changed, but within the push interval: local save only");

            now += 30f;                                    // t=1060: 60s (the interval) after the last push started
            Pump(sm.AutoSaveTick());
            Assert.AreEqual(2, cloud.PushCount, "Changed and interval elapsed: push");

            now += 1000f;                                  // long after, but nothing changed since
            Pump(sm.AutoSaveTick());
            Assert.AreEqual(2, cloud.PushCount, "Nothing changed: no push even after the interval");
        }

        [Test]
        public void AutoSave_AlwaysWritesLocally()
        {
            var sm = NewSaveManager();
            sm.SetCloudServiceForTesting(new FakeCloud());
            sm.RealtimeNow = () => 0f;

            Pump(sm.AutoSaveTick());
            sm.Current.prestigeCount = 7;
            Pump(sm.AutoSaveTick());   // throttled for the cloud...

            var onDisk = JsonUtility.FromJson<SaveData>(File.ReadAllText(_savePath));
            Assert.AreEqual(7, onDisk.prestigeCount, "...but the local file is still written every autosave");
        }

        [Test]
        public void AutoSave_FailedPush_IsRetriedEvenIfUnchanged()
        {
            var sm    = NewSaveManager();
            var cloud = new FakeCloud();
            sm.SetCloudServiceForTesting(cloud);
            float now = 0f;
            sm.RealtimeNow = () => now;

            cloud.Available = true;
            cloud.FailPushes = true;
            Pump(sm.AutoSaveTick());
            Assert.AreEqual(1, cloud.PushCount);

            cloud.FailPushes = false;
            now += 300f;
            Pump(sm.AutoSaveTick());
            Assert.AreEqual(2, cloud.PushCount, "A failed push must not mark the content as uploaded");
        }

        [Test]
        public void SaveToCloud_ExplicitSave_AlwaysPushes()
        {
            var sm    = NewSaveManager();
            var cloud = new FakeCloud();
            sm.SetCloudServiceForTesting(cloud);
            sm.RealtimeNow = () => 0f;

            Pump(sm.SaveToCloud());
            Pump(sm.SaveToCloud());

            Assert.AreEqual(2, cloud.PushCount, "Explicit saves (e.g. maintenance) are never throttled");
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        // ── Scheduled tester reset (TesterWipe) ───────────────────────────────

        sealed class FakePve : IPveTransport
        {
            public string Reply = "{\"deleted\":true}";
            public readonly List<string> Calls = new();
            public Task<string> Call(string function, Dictionary<string, object> args)
            {
                Calls.Add(function);
                return Task.FromResult(Reply);
            }
        }

        void WithWipe(Action<SaveManager, FakeCloud, FakePve> test)
        {
            var transport = PveApi.Transport;
            var pve = new FakePve();
            PveApi.Transport = pve;
            PlayerPrefs.DeleteKey(TesterWipe.ServerResetPendingKey);
            TesterWipe.EnabledOverrideForTests = true;
            TesterWipe.AtUtcOverrideForTests   = DateTime.UtcNow.AddHours(-1).ToString("o");
            try
            {
                var sm = NewSaveManager();
                var cloud = new FakeCloud();
                sm.SetCloudServiceForTesting(cloud);
                test(sm, cloud, pve);
            }
            finally
            {
                TesterWipe.EnabledOverrideForTests = null;
                TesterWipe.AtUtcOverrideForTests   = null;
                PveApi.Transport = transport;
                PlayerPrefs.DeleteKey(TesterWipe.ServerResetPendingKey);
                string copy = Path.Combine(LocalSaveService.SaveDirectory, TesterWipe.BackupFile);
                if (File.Exists(copy)) File.Delete(copy);
            }
        }

        static SaveData OldSave() => new SaveData
            { lastSaved = DateTime.UtcNow.AddMinutes(-5).ToString("o"), createdUtc = DateTime.UtcNow.AddDays(-2).ToString("o"), prestigeCount = 7 };

        [Test]
        public void TesterWipe_ResetsOldLocalAndCloudSave_Once() => WithWipe((sm, cloud, pve) =>
        {
            sm.Current.createdUtc          = null;   // a save from before the stamp
            sm.Current.prestigeCount       = 3;
            sm.Current.lastSeenBroadcastId = "20261203T1200Z";
            cloud.ToReturn = OldSave();

            Pump(sm.InitialCloudReconcile());

            Assert.AreEqual(0, sm.Current.prestigeCount, "neither the local nor the old cloud save survives");
            Assert.AreEqual("20261203T1200Z", sm.Current.lastSeenBroadcastId);
            Assert.IsFalse(TesterWipe.IsDue(sm.Current), "the new save is not wiped again");
            Assert.IsTrue(File.Exists(Path.Combine(LocalSaveService.SaveDirectory, TesterWipe.BackupFile)));
            CollectionAssert.Contains(pve.Calls, "ResetMyData");
            Assert.AreEqual(0, PlayerPrefs.GetInt(TesterWipe.ServerResetPendingKey, 0));
        });

        [Test]
        public void TesterWipe_Offline_StillResets_AndLeavesTheServerForNextLaunch() => WithWipe((sm, cloud, pve) =>
        {
            sm.Current.createdUtc    = null;
            sm.Current.prestigeCount = 3;
            cloud.Available = false;

            Pump(sm.InitialCloudReconcile());

            Assert.AreEqual(0, sm.Current.prestigeCount);
            CollectionAssert.DoesNotContain(pve.Calls, "ResetMyData");
            Assert.AreEqual(1, PlayerPrefs.GetInt(TesterWipe.ServerResetPendingKey, 0));
        });

        [Test]
        public void TesterWipe_TakesTheCloudSaveOfADeviceThatAlreadyReset() => WithWipe((sm, cloud, pve) =>
        {
            sm.Current.createdUtc = null;
            var fresh = OldSave();
            fresh.createdUtc    = DateTime.UtcNow.AddMinutes(-30).ToString("o");
            fresh.prestigeCount = 1;
            cloud.ToReturn = fresh;

            Pump(sm.InitialCloudReconcile());

            Assert.AreEqual(1, sm.Current.prestigeCount);
        });

        SaveManager NewSaveManager()
        {
            _go = new GameObject("SaveManager");
            var sm = _go.AddComponent<SaveManager>();
            RunAwake(sm);   // fresh new-game Current (no save file); creates the real cloud service
            return sm;
        }

        static void InvokePrivate(MonoBehaviour mb, string name, params object[] args)
        {
            var m = mb.GetType().GetMethod(name,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.IsNotNull(m, $"{name} not found on {mb.GetType().Name}");
            m.Invoke(mb, args);
        }


        // Synchronously drives a coroutine, recursing into nested yields. WaitUntil and other
        // CustomYieldInstructions implement IEnumerator (MoveNext returns keepWaiting), so they
        // are driven the same way. Safe here because the fake cloud's tasks complete
        // immediately, so no yield ever blocks.
        static void Pump(IEnumerator routine)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(routine);
            int guard = 0;
            while (stack.Count > 0 && guard++ < 100000)
            {
                var top = stack.Peek();
                if (!top.MoveNext()) { stack.Pop(); continue; }
                if (top.Current is IEnumerator nested) stack.Push(nested);
            }
            Assert.Less(guard, 100000, "Coroutine pump did not terminate");
        }

        static void RunAwake(MonoBehaviour mb)
        {
            var t = mb.GetType();
            while (t != null && t != typeof(MonoBehaviour))
            {
                var m = t.GetMethod("Awake",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);
                if (m != null) { m.Invoke(mb, null); return; }
                t = t.BaseType;
            }
        }
    }
}
