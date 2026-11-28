using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MobileIdleBuilder.PveModule
{
    /// <summary>
    /// Checks a Google Play in-app purchase receipt without calling Google: the purchase data (INAPP_PURCHASE_DATA) is
    /// signed with the app's license key (RSA, SHA1withRSA), so a valid signature proves Google issued it. Then the
    /// package, product and purchase state must match. Replaying a valid receipt is stopped by the order record
    /// (Crystals.CrystalRedeem), not here.
    /// </summary>
    public static class GooglePlayReceipt
    {
        public enum Result { Valid, Unreadable, BadSignature, WrongPackage, WrongProduct, NotPurchased }

        /// <param name="publicKeyBase64">Play Console > Monetize > Monetization setup > Licensing: the base64 RSA public key.</param>
        /// <param name="expectedPackage">The app id; null or blank skips that check.</param>
        /// <param name="token">The purchase token (the order's unique id) when valid.</param>
        public static Result Check(string purchaseData, string signature, string publicKeyBase64, string expectedPackage,
                                   string expectedProduct, out string token)
        {
            token = null;
            if (string.IsNullOrEmpty(purchaseData) || string.IsNullOrEmpty(signature) || string.IsNullOrEmpty(publicKeyBase64))
                return Result.Unreadable;

            try
            {
                using var rsa = RSA.Create();
                rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKeyBase64.Trim()), out _);
                if (!rsa.VerifyData(Encoding.UTF8.GetBytes(purchaseData), Convert.FromBase64String(signature.Trim()),
                                    HashAlgorithmName.SHA1, RSASignaturePadding.Pkcs1))
                    return Result.BadSignature;
            }
            catch (FormatException) { return Result.Unreadable; }
            catch (CryptographicException) { return Result.BadSignature; }

            JsonElement root;
            try { root = JsonDocument.Parse(purchaseData).RootElement; }
            catch (JsonException) { return Result.Unreadable; }

            string Str(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            if (!string.IsNullOrWhiteSpace(expectedPackage) && Str("packageName") != expectedPackage) return Result.WrongPackage;
            if (Str("productId") != expectedProduct) return Result.WrongProduct;
            // purchaseState: 0 purchased, 1 cancelled, 2 pending (absent on old receipts = purchased).
            if (root.TryGetProperty("purchaseState", out var st) && st.ValueKind == JsonValueKind.Number && st.GetInt32() != 0)
                return Result.NotPurchased;

            token = Str("purchaseToken") ?? Str("orderId");
            return string.IsNullOrEmpty(token) ? Result.Unreadable : Result.Valid;
        }
    }
}
