using System;
using System.Threading.Tasks;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>Which kind of account the cloud save is stored under.</summary>
    public enum CloudAccountKind
    {
        /// <summary>Not signed in (offline, or UGS failed to start).</summary>
        None,
        /// <summary>Anonymous UGS player: the save lives on this device's account only.</summary>
        Guest,
        /// <summary>Player linked to a Google account: the same save on every device signed in with it.</summary>
        Google,
        /// <summary>Editor username/password test account.</summary>
        Other,
        /// <summary>Player linked to an Apple ID (Sign in with Apple, iOS): the same save on every device signed in with it.</summary>
        Apple,
    }

    /// <summary>The identity providers a guest can link from Settings.</summary>
    public enum AccountProvider
    {
        Google,
        Apple,
    }

    /// <summary>What the player picked on the first-launch sign-in window (<see cref="IFirstSignInChooser"/>).</summary>
    public enum FirstSignInChoice
    {
        Guest,
        Google,
        Apple,
    }

    /// <summary>
    /// The first-launch sign-in window (SignInChooserPrompt on the loading screen). A fresh install with no cached
    /// session asks the player here instead of opening the Google account picker by itself, so iOS offers Sign in
    /// with Apple next to Google, and both platforms offer to play as a guest.
    /// </summary>
    public interface IFirstSignInChooser
    {
        /// <summary>The window can be shown right now (its host is on screen).</summary>
        bool CanShow { get; }

        /// <summary>Shows the choice (Apple only when <paramref name="appleAvailable"/>), with <paramref name="error"/> under it when not null.</summary>
        Task<FirstSignInChoice> ChooseAsync(bool appleAvailable, string error);

        /// <summary>Keeps the window up with a status line while the provider's sign-in runs.</summary>
        void ShowBusy(string status);

        /// <summary>Hides the window; the sign-in is settled.</summary>
        void Close();
    }

    /// <summary>How the Google sign-in bridge may ask for a Google credential.</summary>
    public enum GoogleAuthMode
    {
        /// <summary><see cref="AuthSessionPolicy"/> decides (account picker on first install, silent otherwise).</summary>
        Policy,
        /// <summary>No account picker; fail if no earlier Google sign-in. iOS shows nothing; Android may show Google's
        /// sheet, within <see cref="AuthSessionPolicy.MayTryQuietGoogle"/>.</summary>
        Silent,
        /// <summary>Always show the account picker (Settings "Sign in with Google").</summary>
        Interactive,
    }

    /// <summary>Result of attaching Google or Apple to the signed-in player.</summary>
    public enum AccountLinkOutcome
    {
        Failed,
        /// <summary>The player already had this account; nothing changed.</summary>
        AlreadyLinked,
        /// <summary>The account was attached to this (guest) player; same save, now reachable from other devices.</summary>
        Linked,
        /// <summary>The account already belonged to another player (another device's save); now signed in as that player.</summary>
        SwitchedAccount,
    }

    /// <summary>A Google ID token and the account's email (for display).</summary>
    public struct GoogleCredential
    {
        public string IdToken;
        public string Email;
    }

    /// <summary>
    /// What Sign in with Apple returns: the identity token UGS signs in with, the one-time authorization code
    /// Cloud Code exchanges for a revocable refresh token, and the email (Apple sends it only the first time,
    /// often a private relay address; kept on the device for display only).
    /// </summary>
    public struct AppleCredential
    {
        /// <summary>Apple's stable id for this person in our apps; what the launch check asks Apple about.</summary>
        public string UserId;
        public string IdToken;
        public string AuthorizationCode;
        public string Email;
    }

    /// <summary>What to do with the local save and the cloud save at startup or after an account switch.</summary>
    public enum SaveSyncAction
    {
        KeepLocal,
        TakeCloud,
        AskPlayer,
        /// <summary>
        /// The local save belongs to another signed-in account and this player has no cloud save: replace it with
        /// a new game (#646). Keeping it would copy that account's progress into this one.
        /// </summary>
        StartFresh,
    }

    /// <summary>
    /// Pure rules for reconciling this device's save with the cloud save (docs/agents/save-system.md,
    /// "Cross-device saves").
    ///
    /// Each device remembers, in PlayerPrefs, the last save it exchanged with the cloud (the sync marker):
    /// the UGS player id, that save's <c>lastSaved</c> stamp as stored in the cloud, and the content hash
    /// of the local save at that moment. Comparing both saves to the marker tells who changed since then:
    ///  - only the cloud changed (another device played): take the cloud save silently;
    ///  - only this device changed: keep it (the autosave pushes it);
    ///  - both changed, or the device just moved to another account: the saves have forked, ask the player.
    /// Without a marker (saves from before this existed) the newer stamp wins, as before.
    /// The local side compares content hashes, not stamps, because every autosave re-stamps the file.
    ///
    /// Owner rule (#646): a save records the player it was last synced for and whether that player was a guest
    /// or a signed-in (Google / Apple) account. A save owned by another signed-in account is never kept for this
    /// player and never pushed: this player's cloud save wins, or a new game when there is none. Without this,
    /// signing in with a friend's account and then your own copied the friend's progress. A guest save may still
    /// move into an account (that is how a new player keeps their progress), so that choice stays.
    /// </summary>
    public static class SaveSync
    {
        /// <summary>PlayerPrefs key: "playerId|cloudStamp|localContentHash" of the last cloud exchange.</summary>
        public const string MarkerKey = "cloud_sync_marker";

        /// <summary>Marker player written when an account's cloud save could not be read: matches nobody, so the next launch asks.</summary>
        internal const string UnreadPlayer = "unread";

        public struct Marker
        {
            public string PlayerId;
            public string CloudStamp;
            public ulong  LocalHash;
            /// <summary>The account kind of <see cref="PlayerId"/>; None in markers written before #646.</summary>
            public CloudAccountKind OwnerKind;
            public bool   IsSet => !string.IsNullOrEmpty(PlayerId) && !string.IsNullOrEmpty(CloudStamp);
        }

        /// <summary>Google, Apple and the Editor test account: the same player on every device.</summary>
        public static bool IsSignedInAccount(CloudAccountKind kind) =>
            kind == CloudAccountKind.Google || kind == CloudAccountKind.Apple || kind == CloudAccountKind.Other;

        /// <summary>
        /// True when <paramref name="save"/> belongs to a signed-in account other than <paramref name="playerId"/>.
        /// The owner comes from the save itself; a save from before #646 falls back to the marker's owner. An
        /// unknown owner or a guest owner is not another account's save.
        /// </summary>
        public static bool BelongsToOtherAccount(SaveData save, Marker marker, string playerId)
        {
            if (save == null || string.IsNullOrEmpty(playerId)) return false;
            string owner = save.ownerPlayerId;
            var kind = save.ownerAccountKind;
            if (string.IsNullOrEmpty(owner) && marker.IsSet)
            {
                owner = marker.PlayerId;
                kind  = marker.OwnerKind;
            }
            return !string.IsNullOrEmpty(owner) && owner != playerId && IsSignedInAccount(kind);
        }

        /// <summary>
        /// The owner kind to stamp on a save for <paramref name="playerId"/>, now signed in as <paramref name="kindNow"/>
        /// (f3). A player once seen as a signed-in account is never stamped back to guest: the game never unlinks
        /// Google or Apple, so "guest" for that player only means its identities could not be read this launch
        /// (UGSCloudSaveService treats a failed GetPlayerInfoAsync as guest). Stamping it would turn a friend's
        /// account save into a guest save, which may move into your own account when you sign in next.
        /// </summary>
        public static CloudAccountKind OwnerKindToStamp(string currentOwner, CloudAccountKind currentKind,
                                                        string playerId, CloudAccountKind kindNow)
        {
            if (kindNow == CloudAccountKind.Guest && currentOwner == playerId && IsSignedInAccount(currentKind))
                return currentKind;
            return kindNow;
        }

        /// <param name="localHash">Content hash of the local save (<see cref="LocalSaveService.ContentHash"/>).</param>
        /// <param name="accountSwitched">The device just moved from a guest player to an existing Google player.</param>
        /// <param name="cloudFetchFailed">
        /// The cloud save could not be read: <paramref name="cloud"/> is null because of an error, not because there
        /// is none. A save owned by another account is then kept on the device but not pushed; the next launch retries.
        /// </param>
        public static SaveSyncAction Decide(SaveData local, ulong localHash, bool localIsNew, SaveData cloud,
                                            Marker marker, string playerId, bool accountSwitched,
                                            bool cloudFetchFailed = false)
        {
            if (local == null || localIsNew) return cloud == null ? SaveSyncAction.KeepLocal : SaveSyncAction.TakeCloud;

            // Another signed-in account's save: this player's cloud save wins, with no choice offered (#646).
            if (BelongsToOtherAccount(local, marker, playerId))
            {
                if (cloud != null) return SaveSyncAction.TakeCloud;
                return cloudFetchFailed ? SaveSyncAction.KeepLocal : SaveSyncAction.StartFresh;
            }

            if (cloud == null) return SaveSyncAction.KeepLocal;

            bool otherAccount = marker.IsSet && marker.PlayerId != playerId;
            if (accountSwitched || otherAccount) return SaveSyncAction.AskPlayer;

            if (!marker.IsSet)
                return SaveManager.IsNewerStamp(cloud.lastSaved, local.lastSaved)
                    ? SaveSyncAction.TakeCloud : SaveSyncAction.KeepLocal;

            bool cloudChanged = CloudChangedSince(cloud.lastSaved, marker.CloudStamp);
            bool localChanged = localHash == 0 || localHash != marker.LocalHash;
            if (cloudChanged && localChanged) return SaveSyncAction.AskPlayer;
            return cloudChanged ? SaveSyncAction.TakeCloud : SaveSyncAction.KeepLocal;
        }

        /// <summary>
        /// Whether another device wrote the cloud save since the marker. The marker is written
        /// optimistically before a push (a push on backgrounding often finishes after the OS suspends the
        /// app), so when the app dies before that push lands the cloud still holds an OLDER save than the
        /// marker names. That is our own lost push, not another device's change: treating it as a change
        /// took the older cloud save over this device's progress on every launch, and with an unpushed
        /// autosave on top it asked "which save?" behind the loading screen (stuck at 99%). Another device
        /// stamps its save when it writes, so its save is newer than the marker.
        /// </summary>
        internal static bool CloudChangedSince(string cloudStamp, string markerStamp)
        {
            if (cloudStamp == markerStamp) return false;
            // Only when both stamps read as times; anything unreadable still counts as a change.
            if (SaveManager.TryParseStamp(cloudStamp, out var cloud) &&
                SaveManager.TryParseStamp(markerStamp, out var marker) &&
                cloud < marker)
                return false; // our push never landed
            return true;
        }

        /// <summary>"playerId|cloudStamp|hash", plus "|kind" when the owner kind is known (#646).</summary>
        public static string FormatMarker(string playerId, string cloudStamp, ulong localHash,
                                          CloudAccountKind ownerKind = CloudAccountKind.None) =>
            ownerKind == CloudAccountKind.None
                ? $"{playerId}|{cloudStamp}|{localHash}"
                : $"{playerId}|{cloudStamp}|{localHash}|{(int)ownerKind}";

        public static Marker ParseMarker(string text)
        {
            var m = new Marker();
            if (string.IsNullOrEmpty(text)) return m;
            var parts = text.Split('|');
            if (parts.Length != 3 && parts.Length != 4) return m;
            if (!ulong.TryParse(parts[2], out ulong hash)) return m;
            var kind = CloudAccountKind.None;
            if (parts.Length == 4)
            {
                if (!int.TryParse(parts[3], out int k) || !Enum.IsDefined(typeof(CloudAccountKind), k)) return m;
                kind = (CloudAccountKind)k;
            }
            m.PlayerId   = parts[0];
            m.CloudStamp = parts[1];
            m.LocalHash  = hash;
            m.OwnerKind  = kind;
            return m;
        }

        public static Marker LoadMarker() => ParseMarker(PlayerPrefs.GetString(MarkerKey, ""));

        public static void SaveMarker(string playerId, string cloudStamp, ulong localHash,
                                      CloudAccountKind ownerKind = CloudAccountKind.None)
        {
            if (string.IsNullOrEmpty(playerId) || string.IsNullOrEmpty(cloudStamp)) return;
            PlayerPrefs.SetString(MarkerKey, FormatMarker(playerId, cloudStamp, localHash, ownerKind));
            PlayerPrefs.Save();
        }

        /// <summary>Restores a marker read earlier (a push that set it optimistically failed).</summary>
        public static void RestoreMarker(Marker m)
        {
            if (m.IsSet) PlayerPrefs.SetString(MarkerKey, FormatMarker(m.PlayerId, m.CloudStamp, m.LocalHash, m.OwnerKind));
            else         PlayerPrefs.DeleteKey(MarkerKey);
            PlayerPrefs.Save();
        }

        /// <summary>Three short lines describing a save for the "which save?" choice.</summary>
        public static string Summary(SaveData save, DateTime nowUtc)
        {
            if (save == null) return Loc.Ui("No save");
            int research = save.unlockedResearch?.Count ?? 0;
            string line1 = Loc.Ui("Prestige {0}, {1} research", save.prestigeCount, research);
            string line2 = Loc.Ui("Net worth {0}", NumberFormat.Entropy(save.lastKnownNetWorth));
            return $"{line1}\n{line2}\n" + Loc.Ui("Last played {0}", Ago(save.lastSaved, nowUtc));
        }

        /// <summary>"just now", "5 min ago", "3 h ago", "2 days ago", or "unknown".</summary>
        public static string Ago(string stamp, DateTime nowUtc)
        {
            if (string.IsNullOrEmpty(stamp) ||
                !DateTime.TryParse(stamp, System.Globalization.CultureInfo.InvariantCulture,
                                   System.Globalization.DateTimeStyles.RoundtripKind, out var t))
                return "unknown";
            if (t.Kind == DateTimeKind.Local) t = t.ToUniversalTime();
            var span = nowUtc - t;
            if (span.TotalMinutes < 1) return Loc.Ui("just now");
            if (span.TotalHours   < 1) return Loc.Ui("{0} min ago", (int)span.TotalMinutes);
            if (span.TotalDays    < 1) return Loc.Ui("{0} h ago", (int)span.TotalHours);
            int days = (int)span.TotalDays;
            return Loc.Ui("{0|# day ago|# days ago}", days);
        }
    }
}
