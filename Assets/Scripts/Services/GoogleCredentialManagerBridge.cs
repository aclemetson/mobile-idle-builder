#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Threading.Tasks;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Google sign-in on Android: registers <see cref="UGSCloudSaveService.GoogleAuthProvider"/>, asks Credential
    /// Manager through Assets/Plugins/Android/GoogleCredentialSignIn.java and polls for the result (iOS:
    /// GoogleSignInBridge). Credential Manager has no guaranteed-silent mode: when it can't pick the account by
    /// itself it shows a bottom sheet, so the launch retry is held back by
    /// <see cref="AuthSessionPolicy.MayTryQuietGoogle"/>.
    /// </summary>
    static class GoogleCredentialManagerBridge
    {
        const string JavaClass = "com.clemtek.signin.GoogleCredentialSignIn";
        const int Waiting = 1, SignedIn = 2;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            UGSCloudSaveService.GoogleAuthProvider = GetCredentialAsync;
            UGSCloudSaveService.GoogleClearState   = ClearState;
            UGSCloudSaveService.QuietGoogleMayShowUi = true;
            GameLogger.Info("[GoogleCredentialManagerBridge] Registered.");
        }

        static async Task<GoogleCredential> GetCredentialAsync(GoogleAuthMode mode)
        {
            bool interactive = mode == GoogleAuthMode.Interactive ||
                               (mode == GoogleAuthMode.Policy && AuthSessionPolicy.RequiresInteractiveSignIn());

            using var java = new AndroidJavaClass(JavaClass);
            using (var activity = CurrentActivity())
                java.CallStatic("start", activity, GoogleClient.WebClientId, interactive);

            int state;
            while ((state = java.CallStatic<int>("state")) == Waiting)
                await Task.Delay(100);

            if (state == SignedIn)
            {
                var cred = new GoogleCredential
                {
                    IdToken = java.CallStatic<string>("idToken"),
                    Email   = java.CallStatic<string>("email"),
                };
                if (interactive) AuthSessionPolicy.RecordFullAuth();
                return cred;
            }

            string kind = java.CallStatic<string>("errorKind");
            string detail = java.CallStatic<string>("errorMessage");
            if (!interactive && kind == GoogleSignInErrors.Canceled) AuthSessionPolicy.RecordQuietGoogleDeclined();
            string text = GoogleSignInErrors.DescribeAndroid(kind, detail);
            GameLogger.Warning($"[GoogleCredentialManagerBridge] Sign-in failed: {text}");
            throw new Exception(text);
        }

        static void ClearState()
        {
            using var java = new AndroidJavaClass(JavaClass);
            using var activity = CurrentActivity();
            java.CallStatic("clear", activity);
        }

        static AndroidJavaObject CurrentActivity()
        {
            using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            return player.GetStatic<AndroidJavaObject>("currentActivity");
        }
    }
}
#endif
