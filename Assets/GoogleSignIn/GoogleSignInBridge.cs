#if UNITY_IOS && !UNITY_EDITOR
using System;
using System.Threading.Tasks;
using Google;
using MobileIdleBuilder;
using UnityEngine;

/// <summary>Google sign-in on iOS. Android uses Credential Manager (GoogleCredentialManagerBridge): Google removed the
/// Android API this plugin is built on.</summary>
public static class GoogleSignInBridge
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Register()
    {
        GoogleSignIn.Configuration = new GoogleSignInConfiguration
        {
            WebClientId    = GoogleClient.WebClientId,
            RequestIdToken = true,
            RequestEmail   = true,   // shown in Settings so both devices can be checked against each other
            UseGameSignIn  = false
        };

        UGSCloudSaveService.GoogleAuthProvider = GetCredentialAsync;
        UGSCloudSaveService.GoogleClearState   = () => GoogleSignIn.DefaultInstance.SignOut();
        Debug.Log("[GoogleSignInBridge] Registered.");
    }

    static async Task<GoogleCredential> GetCredentialAsync(GoogleAuthMode mode)
    {
        bool interactive = mode == GoogleAuthMode.Interactive ||
                           (mode == GoogleAuthMode.Policy && AuthSessionPolicy.RequiresInteractiveSignIn());

        GoogleSignInUser user;
        if (interactive)
        {
            // Account picker: first install, the 30/90-day policy, or Settings "Sign in with Google".
            user = await Wrap(GoogleSignIn.DefaultInstance.SignIn());
            AuthSessionPolicy.RecordFullAuth();
        }
        else
        {
            // Silent only. If the credential is gone, throw so the caller stays a guest without
            // showing any UI; Settings offers the interactive sign-in.
            user = await Wrap(GoogleSignIn.DefaultInstance.SignInSilently());
        }

        if (string.IsNullOrEmpty(user?.IdToken))
            throw new Exception("[GoogleSignIn] IdToken is null — verify RequestIdToken = true in configuration.");

        return new GoogleCredential { IdToken = user.IdToken, Email = user.Email };
    }

    // GoogleSignIn Tasks use ContinueWith internally; wrap to standard awaitable Task
    static Task<GoogleSignInUser> Wrap(Task<GoogleSignInUser> task)
    {
        var tcs = new TaskCompletionSource<GoogleSignInUser>();
        task.ContinueWith(t =>
        {
            if (t.IsFaulted)        tcs.SetException(Readable(t.Exception.InnerException ?? t.Exception));
            else if (t.IsCanceled)  tcs.SetCanceled();
            else                    tcs.SetResult(t.Result);
        });
        return tcs.Task;
    }

    // SignInException carries only a status code; give it a message Settings can show, and log it
    // so the device log has it too.
    static Exception Readable(Exception ex)
    {
        if (!(ex is GoogleSignIn.SignInException sie)) return ex;
        string text = GoogleSignInErrors.DescribeIos((int)sie.Status, sie.Status.ToString());
        Debug.LogWarning($"[GoogleSignInBridge] Sign-in failed: {text}");
        return new Exception(text, ex);
    }
}
#endif
