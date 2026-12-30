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
        const int AccessTimeoutMs = 2000;   // the load waits on this

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            UGSCloudSaveService.AppleAuthProvider = SignInAsync;
            UGSCloudSaveService.AppleAuthorizationCodeSink = StoreTokenAsync;
            UGSCloudSaveService.AppleAccessProvider = CheckAccessAsync;
            GameLogger.Info("[AppleSignInBridge] Registered.");
        }

        /// <summary>Cloud Code StoreAppleToken: keeps a refresh token server-side so account deletion can revoke it.</summary>
        static async Task StoreTokenAsync(string authorizationCode)
        {
            var res = await PveApi.StoreAppleToken(authorizationCode);
            if (!string.IsNullOrEmpty(res?.error)) throw new Exception(res.error);
        }

        /// <summary>Whether the person still lets this game use their Apple account (Apple answers on the device).</summary>
        static async Task<AppleAccess> CheckAccessAsync(string userId)
        {
            MIB_AppleAccessStart(userId);
            for (int waited = 0; waited < AccessTimeoutMs; waited += 50)
            {
                int state = MIB_AppleAccessState();
                if (state != Waiting) return (AppleAccess)state;
                await Task.Delay(50);
            }
            return AppleAccess.Unknown;
        }

        static async Task<AppleCredential> SignInAsync()
        {
            string nonce = AppleNonce.Create();
            MIB_AppleSignInStart(AppleNonce.Hash(nonce));
            int state;
            while ((state = MIB_AppleSignInState()) == Waiting)
                await Task.Delay(100);

            if (state == SignedIn)
            {
                string idToken = MIB_AppleSignInValue(0);
                if (!AppleNonce.Matches(idToken, nonce))
                    throw new Exception("Apple's answer did not match this sign-in. Try again.");
                return new AppleCredential
                {
                    UserId            = MIB_AppleSignInValue(4),
                    IdToken           = idToken,
                    AuthorizationCode = MIB_AppleSignInValue(1),
                    Email             = MIB_AppleSignInValue(2),
                };
            }
            throw new Exception(state == Cancelled ? "Cancelled." : MIB_AppleSignInValue(3) ?? "Sign in with Apple failed.");
        }

        [DllImport("__Internal")] static extern void MIB_AppleSignInStart(string hashedNonce);
        [DllImport("__Internal")] static extern int MIB_AppleSignInState();
        [DllImport("__Internal")] static extern string MIB_AppleSignInValue(int field);
        [DllImport("__Internal")] static extern void MIB_AppleAccessStart(string userId);
        [DllImport("__Internal")] static extern int MIB_AppleAccessState();
    }
}
#endif
