using System;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Pulls what the server's receipt check (Cloud Code CrystalRedeem) needs out of a Unity IAP unified receipt (IAP v5 Order.Info.Receipt; the same JSON v4 gave as Product.receipt):
    /// <c>{"Store":"GooglePlay","TransactionID":"...","Payload":"{\"json\":\"...\",\"signature\":\"...\"}"}</c> on Google
    /// Play (purchase data + signature) and <c>{"Store":"AppleAppStore",...,"Payload":"&lt;base64 receipt&gt;"}</c> on iOS.
    /// </summary>
    public readonly struct CrystalReceipt
    {
        public readonly string Store;
        public readonly string PurchaseData;
        public readonly string Signature;
        public readonly string AppleReceipt;
        public readonly string TransactionId;

        CrystalReceipt(string store, string purchaseData, string signature, string appleReceipt, string transactionId)
        {
            Store = store; PurchaseData = purchaseData; Signature = signature; AppleReceipt = appleReceipt;
            TransactionId = transactionId;
        }

        /// <summary>Google Play or App Store with the parts its check needs, or a simulated purchase (which the server
        /// pays in test environments only). The Editor's fake store is not.</summary>
        public bool Redeemable =>
            (Store == CrystalRules.SimulatedStoreName && !string.IsNullOrEmpty(TransactionId)) ||
            (Store == "GooglePlay" && !string.IsNullOrEmpty(PurchaseData) && !string.IsNullOrEmpty(Signature)) ||
            (Store == "AppleAppStore" && !string.IsNullOrEmpty(AppleReceipt) && !string.IsNullOrEmpty(TransactionId));

        [Serializable] class Outer { public string Store; public string TransactionID; public string Payload; }
        [Serializable] class GooglePayload { public string json; public string signature; }

        public static CrystalReceipt Parse(string unityReceipt)
        {
            if (string.IsNullOrEmpty(unityReceipt)) return default;
            Outer outer;
            try { outer = JsonUtility.FromJson<Outer>(unityReceipt); }
            catch (Exception) { return default; }
            if (outer == null) return default;

            if (outer.Store == "GooglePlay")
            {
                GooglePayload p = null;
                try { p = string.IsNullOrEmpty(outer.Payload) ? null : JsonUtility.FromJson<GooglePayload>(outer.Payload); }
                catch (Exception) { /* unreadable payload: not redeemable */ }
                return new CrystalReceipt(outer.Store, p?.json, p?.signature, null, outer.TransactionID);
            }
            if (outer.Store == "AppleAppStore")
                return new CrystalReceipt(outer.Store, null, null, outer.Payload, outer.TransactionID);
            return new CrystalReceipt(outer.Store, null, null, null, outer.TransactionID);
        }
    }
}
