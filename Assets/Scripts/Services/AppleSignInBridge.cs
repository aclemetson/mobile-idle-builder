#if UNITY_IOS && !UNITY_EDITOR
using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Sign in with Apple on iOS devices (issue #564): registers <see cref="UGSCloudSaveService.AppleAuthProvider"/>,
    /// shows Apple's sheet through Assets/Plugins/iOS/AppleSignIn.mm and polls for the result.
    /// </summary>
    static class AppleSignInBridge
    {
        const int Waiting = 1, SignedIn = 2, Cancelled = 4;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            UGSCloudSaveService.AppleAuthProvider = SignInAsync;
            UGSCloudSaveService.AppleAuthorizationCodeSink = StoreTokenAsync;
            Debug.Log("[AppleSignInBridge] Registered.");
        }

        /// <summary>Cloud Code StoreAppleToken: keeps a refresh token server-side so account deletion can revoke it.</summary>
        static async Task StoreTokenAsync(string authorizationCode)
        {
            var res = await PveApi.StoreAppleToken(authorizationCode);
            if (!string.IsNullOrEmpty(res?.error)) throw new Exception(res.error);
        }

        static async Task<AppleCredential> SignInAsync()
        {
            MIB_AppleSignInStart();
            int state;
            while ((state = MIB_AppleSignInState()) == Waiting)
                await Task.Delay(100);

            if (state == SignedIn)
                return new AppleCredential
                {
                    IdToken           = MIB_AppleSignInValue(0),
                    AuthorizationCode = MIB_AppleSignInValue(1),
                    Email             = MIB_AppleSignInValue(2),
                };
            throw new Exception(state == Cancelled ? "Cancelled." : MIB_AppleSignInValue(3) ?? "Sign in with Apple failed.");
        }

        [DllImport("__Internal")] static extern void MIB_AppleSignInStart();
        [DllImport("__Internal")] static extern int MIB_AppleSignInState();
        [DllImport("__Internal")] static extern string MIB_AppleSignInValue(int field);
    }
}
#endif
