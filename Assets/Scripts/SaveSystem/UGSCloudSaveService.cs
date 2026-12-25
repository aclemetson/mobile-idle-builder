using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Services.Authentication;
using Unity.Services.CloudSave;
using Unity.Services.Core;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// ICloudSaveService backed by Unity Gaming Services Cloud Save.
    /// Signs in with Google on Android and iOS devices (GoogleSignInBridge); anonymous (guest) in the
    /// Editor and on unsupported platforms, or when Google sign-in fails. On iOS a guest can also link an
    /// Apple ID from Settings (Sign in with Apple, AppleSignInBridge); Apple has no silent sign-in.
    ///
    /// Cross-device saves (docs/agents/save-system.md): a device that ends up as a guest keeps trying a
    /// silent Google sign-in on later launches. Google is linked to the guest player when the Google
    /// account is new to the game, or the device switches to the player that already owns that Google
    /// account (<see cref="AccountSwitched"/>; SaveManager then asks which save to keep).
    /// Call InitializeAsync() once before FetchAsync / PushAsync.
    /// </summary>
    public class UGSCloudSaveService : ICloudSaveService
    {
        const string k_SaveKey = "save_v1";
        const string k_GoogleProvider = "google.com";
        const string k_AppleProvider  = "apple.com";

        /// <summary>PlayerPrefs: email of the Apple ID last linked on this device (display only; Apple sends it once).</summary>
        public const string k_AppleEmailKey = "auth_apple_email";

        /// <summary>PlayerPrefs: Apple's id of the person last signed in with Apple on this device.</summary>
        public const string k_AppleUserKey = "auth_apple_user";

        /// <summary>PlayerPrefs: email of the Google account last signed in on this device (display only).</summary>
        public const string k_GoogleEmailKey = "auth_google_email";

        /// <summary>
        /// PlayerPrefs: set after the player deleted their account. A guest normally links Google silently on
        /// launch, which would quietly attach the deleted player's Google account to the new guest. While set,
        /// Google is linked only from Settings "Sign in with Google" (which clears it).
        /// </summary>
        public const string k_GoogleAutoLinkOffKey = "auth_google_autolink_off";

        internal static bool GoogleAutoLinkOff => PlayerPrefs.GetInt(k_GoogleAutoLinkOffKey, 0) == 1;

        bool _initialized;
        bool _initFailed;
        bool _hasGoogle;
        bool _hasApple;
        string _env;

        // Set by GoogleCredentialManagerBridge (Android) / GoogleSignInBridge (iOS) before InitializeAsync is called.
        // Null = fall back to anonymous sign-in (Editor, unsupported platforms).
        public static Func<GoogleAuthMode, Task<GoogleCredential>> GoogleAuthProvider;

        /// <summary>Makes Google forget which account this game used, so it asks again (set by both bridges).</summary>
        public static Action GoogleClearState;

        /// <summary>Android: the launch retry can show Google's sheet, so it waits for <see cref="AuthSessionPolicy.MayTryQuietGoogle"/>.</summary>
        public static bool QuietGoogleMayShowUi;

        // Set by AppleSignInBridge on iOS devices. Null = Sign in with Apple is not offered.
        public static Func<Task<AppleCredential>> AppleAuthProvider;

        /// <summary>
        /// Asks Apple whether the person (by Apple id) still lets this game use their Apple account. Set by
        /// AppleSignInBridge on iOS devices; null elsewhere. Answered on the device, so it needs no connection.
        /// </summary>
        public static Func<string, Task<AppleAccess>> AppleAccessProvider;

        /// <summary>
        /// Called with Apple's one-time authorization code after every successful Apple sign-in, so the server can
        /// keep a refresh token to revoke when the account is deleted (AppleTokens, Cloud Code StoreAppleToken).
        /// Best effort: a failure is logged and the next sign-in tries again.
        /// </summary>
        public static Func<string, Task> AppleAuthorizationCodeSink;

#if UNITY_EDITOR
        // Set by UGSEditorAuth before scene load. Calls SignInWithUsernamePasswordAsync internally.
        public static Func<Task> EditorAuthProvider;
        bool _editorAccount;
#endif

        public bool IsAvailable =>
            _initialized &&
            !_initFailed &&
            Application.internetReachability != NetworkReachability.NotReachable;

        public CloudAccountKind AccountKind
        {
            get
            {
                if (!_initialized || _initFailed || !AuthenticationService.Instance.IsSignedIn) return CloudAccountKind.None;
                if (_hasGoogle) return CloudAccountKind.Google;
                if (_hasApple)  return CloudAccountKind.Apple;
#if UNITY_EDITOR
                if (_editorAccount) return CloudAccountKind.Other;
#endif
                return CloudAccountKind.Guest;
            }
        }

        public string AccountEmail =>
            _hasGoogle ? PlayerPrefs.GetString(k_GoogleEmailKey, null)
            : _hasApple ? PlayerPrefs.GetString(k_AppleEmailKey, null)
            : null;

        public bool AppleSignInAvailable => AppleAuthProvider != null;

        public string AccountPlayerId =>
            _initialized && !_initFailed ? AuthenticationService.Instance.PlayerId : null;

        public string LastSignInError { get; private set; }
        public bool   AccountSwitched { get; private set; }
        public bool   LastFetchFailed { get; private set; }

        // Idempotent. On any failure IsAvailable stays false and SaveManager falls back to local-only.
        public async Task InitializeAsync()
        {
            if (_initialized || _initFailed) return;

            try
            {
                _env = UgsEnvironment.Name;
                // "com.unity.services.core.environment-name" is the internal key used by
                // Unity.Services.Core.Environments.EnvironmentsOptionsExtensions.SetEnvironmentName.
                var initOptions = new InitializationOptions().SetOption("com.unity.services.core.environment-name", _env);
                await UnityServices.InitializeAsync(initOptions);

                var auth = AuthenticationService.Instance;
                bool sessionExists = auth.SessionTokenExists;
                // The splash's MaintenanceGate signs in from the cached session before this runs, so an
                // already-signed-in session is a restored one too.
                bool signedInBefore = auth.IsSignedIn;
                GameLogger.Info($"[UGSCloudSave] SessionTokenExists={sessionExists}  AlreadySignedIn={signedInBefore}");

                // Restore a cached UGS session first, which avoids Google Sign-In on every cold start.
                // SignInAnonymouslyAsync re-signs the existing player (Google-linked or not) when a
                // session token is present, per UGS Auth docs.
                bool restored = false;
                if (!auth.IsSignedIn && sessionExists)
                {
                    try
                    {
                        await auth.SignInAnonymouslyAsync();
                        restored = true;
                        GameLogger.Info("[UGSCloudSave] Restored cached UGS session.");
                    }
                    catch (Exception sessionEx)
                    {
                        GameLogger.Info($"[UGSCloudSave] Cached session restore failed ({sessionEx.Message}); proceeding to Google Sign-In.");
                    }
                }

                if (!auth.IsSignedIn)
                {
#if UNITY_EDITOR
                    if (EditorAuthProvider != null)
                    {
                        await EditorAuthProvider();
                        _editorAccount = true;
                    }
                    else
#endif
                    if (GoogleAuthProvider != null)
                        await SignInFreshAsync();
                    else
                        await auth.SignInAnonymouslyAsync();
                }

                _initialized = true;

                // Either way the session was resumed from the cached token, which may belong to a
                // Google-linked player. Checking only when this method resumed it left the splash-resumed
                // session marked Guest on every launch, so a Google sign-in never seemed to stick.
                if (restored || signedInBefore)
                {
                    var info = await PlayerInfoAsync();
                    _hasGoogle = HasIdentity(info, k_GoogleProvider);
                    _hasApple  = HasIdentity(info, k_AppleProvider);
                    if (await AppleAccessRevokedAsync(info) && await SignInAgainAfterRevokeAsync()) return;
                    // A device that fell back to guest once used to stay a guest forever, with its own
                    // save. Keep trying a silent Google sign-in (no UI) so it rejoins the Google account.
                    // A player signed in with Apple already has a cross-device account: leave it alone.
                    if (!_hasGoogle && !_hasApple && GoogleAuthProvider != null
                        && (!QuietGoogleMayShowUi || AuthSessionPolicy.MayTryQuietGoogle()))
                    {
                        var outcome = await SignInWithGoogleAsync(GoogleAuthMode.Silent);
                        GameLogger.Info($"[UGSCloudSave] Guest session; silent Google sign-in: {outcome}" +
                                        (LastSignInError != null ? $" ({LastSignInError})" : ""));
                    }
                }

                GameLogger.Info($"[UGSCloudSave] Initialized. Env: {_env}  PlayerId: {auth.PlayerId}  " +
                                $"Account: {AccountKind}{(AccountSwitched ? " (switched from guest)" : "")}");
            }
            catch (Exception ex)
            {
                _initialized = false;
                _initFailed = true;
                GameLogger.Warning($"[UGSCloudSave] Init failed — falling back to local-only. Reason: {ex.Message}");
            }
        }

        /// <summary>
        /// The first-launch sign-in window (SignInChooserPrompt registers the loading screen's). Null, or not
        /// showable, falls back to the Google account picker on its own.
        /// </summary>
        public static IFirstSignInChooser FirstSignInChooser;

        /// <summary>How long a fresh install waits for the sign-in window's host before falling back.</summary>
        const int ChooserWaitMs = 3000;

        /// <summary>The player-facing line under the sign-in buttons after a failed or cancelled sign-in.</summary>
        internal static string ChooserErrorText(FirstSignInChoice choice) =>
            Loc.Ui("Couldn't sign in with {0}. Try again, or play as a guest.", choice == FirstSignInChoice.Apple ? "Apple" : "Google");

        /// <summary>A fresh install asks with the window when it can be shown and the sign-in policy wants UI.</summary>
        internal static bool UseChooser(bool chooserCanShow, bool requiresInteractive) => chooserCanShow && requiresInteractive;

        // No cached session: let the player pick Apple (iOS), Google or guest on the sign-in window; without the
        // window, sign in with Google (account picker when AuthSessionPolicy asks for it), or as a guest if Google
        // is unavailable. A guest is retried silently on every later launch and from Settings, so the fallback is
        // not permanent.
        async Task SignInFreshAsync()
        {
            var auth = AuthenticationService.Instance;
            if (GoogleAutoLinkOff)
            {
                await auth.SignInAnonymouslyAsync();
                return;
            }

            var chooser = await WaitForChooserAsync();
            if (UseChooser(chooser != null, AuthSessionPolicy.RequiresInteractiveSignIn()))
            {
                await SignInWithChooserAsync(chooser);
                return;
            }

            GoogleCredential cred;
            try
            {
                cred = await GoogleAuthProvider(GoogleAuthMode.Policy);
            }
            catch (Exception silentEx)
            {
                LastSignInError = silentEx.Message;
                GameLogger.Info($"[UGSCloudSave] Google sign-in unavailable ({silentEx.Message}); using a guest session.");
                await auth.SignInAnonymouslyAsync();
                return;
            }

            try
            {
                await auth.SignInWithGoogleAsync(cred.IdToken);
                _hasGoogle = true;
                RememberEmail(cred.Email);
            }
            catch (Exception googleEx)
            {
                // Usually the UGS Google identity provider rejecting the token (e.g. the iOS client id
                // is not in its allowed list). Guest keeps the save on this device until it's fixed.
                LastSignInError = googleEx.Message;
                GameLogger.Warning($"[UGSCloudSave] SignInWithGoogleAsync failed ({googleEx.Message}); using a guest session.");
                await auth.SignInAnonymouslyAsync();
            }
        }

        /// <summary>The line on the sign-in window when Apple says the player stopped the game using their Apple account.</summary>
        internal static string AppleRevokedText =>
            Loc.Ui("This game can no longer use your Apple account. Sign in with Apple again to get your progress back.");

        /// <summary>
        /// Only a clear "revoked" signs the player out. "Not found" is also what Apple answers for a moment after a
        /// start or a restore, so acting on it would sign people out by mistake. A player who also has Google stays
        /// signed in through Google.
        /// </summary>
        internal static bool MustSignInAgain(AppleAccess access, bool hasApple, bool hasGoogle) =>
            hasApple && !hasGoogle && access == AppleAccess.Revoked;

        async Task<bool> AppleAccessRevokedAsync(PlayerInfo info)
        {
            if (!_hasApple || _hasGoogle || AppleAccessProvider == null) return false;
            string user = PlayerPrefs.GetString(k_AppleUserKey, "");
            if (string.IsNullOrEmpty(user)) user = info?.GetAppleId();   // signed in before the id was kept
            if (string.IsNullOrEmpty(user)) return false;
            try
            {
                var access = await AppleAccessProvider(user);
                GameLogger.Info($"[UGSCloudSave] Apple account access: {access}");
                return MustSignInAgain(access, _hasApple, _hasGoogle);
            }
            catch (Exception ex)
            {
                GameLogger.Warning($"[UGSCloudSave] Apple account check failed ({ex.Message}); keeping the session.");
                return false;
            }
        }

        /// <summary>
        /// Ends the session and asks with the first sign-in window. The save stays with the old player: signing in
        /// with the same Apple account again brings it back. Returns false, still signed in, when the window can't
        /// be shown; the next launch asks then.
        /// </summary>
        async Task<bool> SignInAgainAfterRevokeAsync()
        {
            var chooser = await WaitForChooserAsync();
            if (chooser == null) return false;

            GameLogger.Info("[UGSCloudSave] The player revoked Apple access; signing out and asking again.");
            AuthenticationService.Instance.SignOut(true);
            _hasApple = false;
            PlayerPrefs.DeleteKey(k_AppleEmailKey);
            PlayerPrefs.DeleteKey(k_AppleUserKey);
            PlayerPrefs.Save();
            await SignInWithChooserAsync(chooser, AppleRevokedText);
            GameLogger.Info($"[UGSCloudSave] Signed in again after the revoke. PlayerId: {AuthenticationService.Instance.PlayerId}  Account: {AccountKind}");
            return true;
        }

        static void RememberApple(AppleCredential cred)
        {
            if (!string.IsNullOrEmpty(cred.Email))  PlayerPrefs.SetString(k_AppleEmailKey, cred.Email);
            if (!string.IsNullOrEmpty(cred.UserId)) PlayerPrefs.SetString(k_AppleUserKey, cred.UserId);
            PlayerPrefs.Save();
        }

        static async Task<IFirstSignInChooser> WaitForChooserAsync()
        {
            for (int waited = 0; ; waited += 100)
            {
                var chooser = FirstSignInChooser;
                if (chooser != null && chooser.CanShow) return chooser;
                if (waited >= ChooserWaitMs) return null;
                await Task.Delay(100);
            }
        }

        /// <summary>
        /// Shows the sign-in window until the player is signed in: Apple or Google sign in as that account's player
        /// (a new player when the account is new to the game; nothing to link, the device has no player yet), and
        /// guest signs in anonymously. A failed or cancelled provider sign-in shows the window again with a line
        /// saying so. The window always closes, even when the host goes away (its pending choice becomes guest).
        /// </summary>
        async Task SignInWithChooserAsync(IFirstSignInChooser chooser, string error = null)
        {
            var auth = AuthenticationService.Instance;
            try
            {
                while (true)
                {
                    var choice = await chooser.ChooseAsync(AppleAuthProvider != null, error);
                    if (choice == FirstSignInChoice.Guest || (choice == FirstSignInChoice.Apple && AppleAuthProvider == null))
                    {
                        GameLogger.Info("[UGSCloudSave] First sign-in: playing as a guest.");
                        await auth.SignInAnonymouslyAsync();
                        return;
                    }

                    chooser.ShowBusy(Loc.Ui("Signing in..."));
                    try
                    {
                        if (choice == FirstSignInChoice.Google)
                        {
                            var cred = await GoogleAuthProvider(GoogleAuthMode.Interactive);
                            await auth.SignInWithGoogleAsync(cred.IdToken);
                            RememberEmail(cred.Email);
                        }
                        else
                        {
                            var cred = await AppleAuthProvider();
                            await auth.SignInWithAppleAsync(cred.IdToken);
                            RememberApple(cred);
                            await SendAppleAuthorizationCodeAsync(cred.AuthorizationCode);
                        }

                        // The account's player may have the other provider linked too.
                        var info = await PlayerInfoAsync();
                        _hasGoogle = choice == FirstSignInChoice.Google || HasIdentity(info, k_GoogleProvider);
                        _hasApple  = choice == FirstSignInChoice.Apple  || HasIdentity(info, k_AppleProvider);
                        LastSignInError = null;
                        // A save on this device that was never synced (played offline before signing in) is not this
                        // account's: the player is asked, instead of the newer stamp winning over the real save.
                        AccountSwitched = !SaveSync.LoadMarker().IsSet;
                        GameLogger.Info($"[UGSCloudSave] First sign-in with {choice}: player {auth.PlayerId}.");
                        return;
                    }
                    catch (Exception ex)
                    {
                        LastSignInError = ex.Message;
                        error = ChooserErrorText(choice);
                        GameLogger.Info($"[UGSCloudSave] First sign-in with {choice} failed ({ex.Message}); asking again.");
                        if (auth.IsSignedIn) auth.SignOut();
                    }
                }
            }
            finally
            {
                chooser.Close();
            }
        }

        public async Task<AccountLinkOutcome> SignInWithGoogleAsync(GoogleAuthMode mode)
        {
            if (!_initialized || _initFailed || GoogleAuthProvider == null)
            {
                LastSignInError = GoogleAuthProvider == null ? Loc.Ui("Google sign-in is not available on this platform.") : Loc.Ui("Not connected.");
                return AccountLinkOutcome.Failed;
            }
            if (_hasGoogle) return AccountLinkOutcome.AlreadyLinked;
            // After an account deletion only the player's own tap in Settings links Google again, and a player
            // signed in with Apple is never silently given Google as well.
            if (mode != GoogleAuthMode.Interactive && (GoogleAutoLinkOff || _hasApple))
            {
                LastSignInError = null;
                return AccountLinkOutcome.Failed;
            }

            var auth = AuthenticationService.Instance;
            GoogleCredential cred;
            try
            {
                cred = await GoogleAuthProvider(mode);
            }
            catch (Exception ex)
            {
                LastSignInError = ex.Message;
                return AccountLinkOutcome.Failed;
            }

            var outcome = await LinkOrSwitchAsync("Google",
                () => auth.LinkWithGoogleAsync(cred.IdToken),
                () => auth.SignInWithGoogleAsync(cred.IdToken));
            if (outcome != AccountLinkOutcome.Failed)
            {
                _hasGoogle = true;
                RememberEmail(cred.Email);
            }
            return outcome;
        }

        public async Task<AccountLinkOutcome> SignInWithAppleAsync()
        {
            if (!_initialized || _initFailed || AppleAuthProvider == null)
            {
                LastSignInError = AppleAuthProvider == null ? Loc.Ui("Sign in with Apple is not available on this platform.") : Loc.Ui("Not connected.");
                return AccountLinkOutcome.Failed;
            }
            if (_hasApple) return AccountLinkOutcome.AlreadyLinked;

            var auth = AuthenticationService.Instance;
            AppleCredential cred;
            try
            {
                cred = await AppleAuthProvider();
            }
            catch (Exception ex)
            {
                LastSignInError = ex.Message;
                return AccountLinkOutcome.Failed;
            }

            var outcome = await LinkOrSwitchAsync("Apple",
                () => auth.LinkWithAppleAsync(cred.IdToken),
                () => auth.SignInWithAppleAsync(cred.IdToken));
            if (outcome == AccountLinkOutcome.Failed) return outcome;

            _hasApple = true;
            // The player chose Apple in Settings: the same opt-back-in as the Google button.
            PlayerPrefs.DeleteKey(k_GoogleAutoLinkOffKey);
            RememberApple(cred);
            await SendAppleAuthorizationCodeAsync(cred.AuthorizationCode);
            return outcome;
        }

        static async Task SendAppleAuthorizationCodeAsync(string code)
        {
            if (string.IsNullOrEmpty(code) || AppleAuthorizationCodeSink == null) return;
            try { await AppleAuthorizationCodeSink(code); }
            catch (Exception ex) { GameLogger.Warning($"[UGSCloudSave] Storing the Apple token failed ({ex.Message}); retried on the next sign-in."); }
        }

        /// <summary>
        /// Links a Google or Apple account to the signed-in player; when the account already has a player (another
        /// device's progress), switches to that player instead. Not forceLink: that would take the account away from
        /// the player that owns it. SignOut keeps the guest's session token, so a failed switch restores the guest.
        /// </summary>
        async Task<AccountLinkOutcome> LinkOrSwitchAsync(string provider, Func<Task> link, Func<Task> signIn)
        {
            var auth = AuthenticationService.Instance;
            try
            {
                await link();
                LastSignInError = null;
                GameLogger.Info($"[UGSCloudSave] Linked {provider} to guest player {auth.PlayerId}.");
                return AccountLinkOutcome.Linked;
            }
            catch (AuthenticationException ex) when (ex.ErrorCode == AuthenticationErrorCodes.AccountAlreadyLinked)
            {
                string guestId = auth.PlayerId;
                auth.SignOut();
                try
                {
                    await signIn();
                    LastSignInError = null;

                    // The account was already linked to THIS player (the session just wasn't known to have it).
                    // Same player, same cloud save: not a switch, so nothing to choose between.
                    if (!IsAccountSwitch(guestId, auth.PlayerId))
                    {
                        GameLogger.Info($"[UGSCloudSave] {provider} was already linked to this player ({auth.PlayerId}).");
                        return AccountLinkOutcome.AlreadyLinked;
                    }

                    AccountSwitched = true;
                    // The player we switched to may have the other provider linked too.
                    var info = await PlayerInfoAsync();
                    _hasGoogle = HasIdentity(info, k_GoogleProvider);
                    _hasApple  = HasIdentity(info, k_AppleProvider);
                    GameLogger.Info($"[UGSCloudSave] {provider} account already used by {auth.PlayerId}; switched from guest {guestId}.");
                    return AccountLinkOutcome.SwitchedAccount;
                }
                catch (Exception switchEx)
                {
                    LastSignInError = switchEx.Message;
                    GameLogger.Warning($"[UGSCloudSave] Switching to the {provider} player failed ({switchEx.Message}); restoring guest.");
                    if (!auth.IsSignedIn) await auth.SignInAnonymouslyAsync();
                    return AccountLinkOutcome.Failed;
                }
            }
            catch (Exception ex)
            {
                LastSignInError = ex.Message;
                GameLogger.Warning($"[UGSCloudSave] Linking {provider} failed: {ex.Message}");
                return AccountLinkOutcome.Failed;
            }
        }

        /// <summary>
        /// True when signing in with Google moved the device to a different player. Signing back in as the
        /// same player (Google was already linked to it) is not a switch.
        /// </summary>
        internal static bool IsAccountSwitch(string previousPlayerId, string newPlayerId) =>
            !string.IsNullOrEmpty(newPlayerId) && newPlayerId != previousPlayerId;

        /// <summary>The signed-in player's identities (cached, else fetched); null when they can't be read (treated as guest).</summary>
        static async Task<PlayerInfo> PlayerInfoAsync()
        {
            var auth = AuthenticationService.Instance;
            if (auth.PlayerInfo?.Identities != null && auth.PlayerInfo.Identities.Count > 0) return auth.PlayerInfo;
            try
            {
                return await auth.GetPlayerInfoAsync();
            }
            catch (Exception ex)
            {
                GameLogger.Warning($"[UGSCloudSave] GetPlayerInfoAsync failed ({ex.Message}); treating as guest.");
                return null;
            }
        }

        internal static bool HasIdentity(PlayerInfo info, string providerTypeId)
        {
            if (info?.Identities == null) return false;
            foreach (var id in info.Identities)
                if (id?.TypeId == providerTypeId) return true;
            return false;
        }

        static void RememberEmail(string email)
        {
            // Google is attached again (only the Settings button gets here while the flag is set).
            PlayerPrefs.DeleteKey(k_GoogleAutoLinkOffKey);
            if (string.IsNullOrEmpty(email)) { PlayerPrefs.Save(); return; }
            PlayerPrefs.SetString(k_GoogleEmailKey, email);
            PlayerPrefs.Save();
        }

        public async Task DeleteAccountAsync()
        {
            if (!_initialized || _initFailed) throw new InvalidOperationException("Not connected.");
            var auth = AuthenticationService.Instance;
            if (!auth.IsSignedIn) throw new InvalidOperationException("Not signed in.");

            string deletedId = auth.PlayerId;
            await auth.DeleteAccountAsync();   // throws on failure: the account and its Google link are untouched
            GameLogger.Info($"[UGSCloudSave] Deleted account {deletedId}.");

            _hasGoogle = false;
            _hasApple = false;
            AccountSwitched = false;
            LastSignInError = null;
            PlayerPrefs.DeleteKey(k_GoogleEmailKey);
            PlayerPrefs.DeleteKey(k_AppleEmailKey);
            PlayerPrefs.DeleteKey(k_AppleUserKey);
            PlayerPrefs.SetInt(k_GoogleAutoLinkOffKey, 1);
            PlayerPrefs.Save();
            if (auth.IsSignedIn) auth.SignOut(true);
            if (auth.SessionTokenExists) auth.ClearSessionToken();   // never resume the deleted player
            try { GoogleClearState?.Invoke(); }
            catch (Exception ex) { GameLogger.Warning($"[UGSCloudSave] Clearing the Google choice failed: {ex.Message}"); }
        }

        public async Task<bool> StartNewGuestAsync()
        {
            // Set again here: the local wipe between the two steps clears every PlayerPrefs key.
            PlayerPrefs.SetInt(k_GoogleAutoLinkOffKey, 1);
            PlayerPrefs.Save();
            try
            {
                var auth = AuthenticationService.Instance;
                if (auth.IsSignedIn) auth.SignOut(true);
                await auth.SignInAnonymouslyAsync();
                _initialized = true;
                _initFailed = false;
                GameLogger.Info($"[UGSCloudSave] New guest player {auth.PlayerId} after account deletion.");
                return true;
            }
            catch (Exception ex)
            {
                // Offline for the rest of the session; the next launch signs in a fresh guest.
                _initialized = false;
                _initFailed = true;
                GameLogger.Warning($"[UGSCloudSave] Guest sign-in after account deletion failed: {ex.Message}");
                return false;
            }
        }

        public void SignOut()
        {
            var auth = AuthenticationService.Instance;
            GameLogger.Info($"[UGSCloudSave] Signing out player {auth.PlayerId} ({AccountKind}).");
            if (auth.IsSignedIn) auth.SignOut(true);
            if (auth.SessionTokenExists) auth.ClearSessionToken();   // the next launch must not resume this player

            _initialized = false;   // InitializeAsync runs again and asks with the sign-in window
            _initFailed  = false;
            _hasGoogle = false;
            _hasApple  = false;
#if UNITY_EDITOR
            _editorAccount = false;
#endif
            AccountSwitched = false;
            LastFetchFailed = false;
            LastSignInError = null;
            PlayerPrefs.DeleteKey(k_GoogleEmailKey);
            PlayerPrefs.DeleteKey(k_AppleEmailKey);
            PlayerPrefs.DeleteKey(k_AppleUserKey);
            // Both would skip the sign-in window: the first goes straight to guest, the second signs in silently.
            PlayerPrefs.DeleteKey(k_GoogleAutoLinkOffKey);
            PlayerPrefs.DeleteKey(AuthSessionPolicy.k_LastFullAuthKey);
            PlayerPrefs.Save();
            // Without this a player who picks guest next would be signed back in to Google on the next launch.
            try { GoogleClearState?.Invoke(); }
            catch (Exception ex) { GameLogger.Warning($"[UGSCloudSave] Clearing the Google choice failed: {ex.Message}"); }
        }

        /// <summary>
        /// Fetches the remote save. Returns null if key does not exist or on any error.
        /// playerId param is ignored — UGS scopes data to the signed-in player automatically.
        /// </summary>
        public async Task<SaveData> FetchAsync(string playerId)
        {
            LastFetchFailed = true;
            if (!IsAvailable) return null;

            try
            {
                var keys   = new HashSet<string> { k_SaveKey };
                var result = await Unity.Services.CloudSave.CloudSaveService.Instance.Data.Player.LoadAsync(keys);
                LastFetchFailed = false;

                if (!result.TryGetValue(k_SaveKey, out var item))
                {
                    GameLogger.Info("[UGSCloudSave] No cloud save found (first run on this account).");
                    return null;
                }

                string json = item.Value.GetAsString();
                var data = JsonUtility.FromJson<SaveData>(json);
                GameLogger.Info($"[UGSCloudSave] Fetched. lastSaved: {data?.lastSaved}");
                return data;
            }
            catch (Exception ex)
            {
                // A ban refuses the load (403, error 57). It is not "no cloud save": SaveManager stops syncing instead.
                AccountSuspension.Report(ex);
                LastFetchFailed = true;   // also a save that loaded but would not parse
                GameLogger.Warning($"[UGSCloudSave] FetchAsync failed: {ex.Message}");
                return null;
            }
        }

        /// <summary>Deletes the cloud save key for the signed-in player.</summary>
        public async Task DeleteAsync()
        {
            if (!IsAvailable) return;

            try
            {
                await Unity.Services.CloudSave.CloudSaveService.Instance.Data.Player.DeleteAsync(
                    k_SaveKey, new Unity.Services.CloudSave.Models.Data.Player.DeleteOptions());
                GameLogger.Info("[UGSCloudSave] Cloud save deleted.");
            }
            catch (Unity.Services.CloudSave.CloudSaveException ex) when (IsNotFound(ex))
            {
                // Nothing stored under the key (never pushed, or already wiped) — the goal state.
                GameLogger.Info("[UGSCloudSave] No cloud save to delete.");
            }
            catch (Exception ex)
            {
                GameLogger.Warning($"[UGSCloudSave] DeleteAsync failed: {ex.Message}");
                throw;
            }
        }

        private static bool IsNotFound(Unity.Services.CloudSave.CloudSaveException ex) =>
            ex.Reason == Unity.Services.CloudSave.CloudSaveExceptionReason.NotFound
            || ex.ErrorCode == 404
            || (ex.Message?.Contains("404") ?? false);

        /// <summary>Pushes SaveData to UGS under key "save_v1".</summary>
        public async Task<bool> PushAsync(SaveData data)
        {
            if (!IsAvailable || AccountSuspension.IsSuspended) return false;

            try
            {
                string json    = JsonUtility.ToJson(data);
                var    payload = new Dictionary<string, object> { { k_SaveKey, json } };
                await Unity.Services.CloudSave.CloudSaveService.Instance.Data.Player.SaveAsync(payload);
                GameLogger.Info($"[UGSCloudSave] Pushed. lastSaved: {data.lastSaved}");
                return true;
            }
            catch (Exception ex)
            {
                AccountSuspension.Report(ex);
                GameLogger.Warning($"[UGSCloudSave] PushAsync failed: {ex.Message}");
                return false;
            }
        }
    }
}
