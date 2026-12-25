using System;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>Apple's answer about a person who signed in with Apple. Values match MIB_AppleAccessState in AppleSignIn.mm.</summary>
    public enum AppleAccess
    {
        Unknown     = 0,
        Authorized  = 2,
        Revoked     = 3,
        NotFound    = 4,
        Transferred = 5,
    }

    /// <summary>
    /// The one-time code that ties Apple's identity token to the sign-in that asked for it. The game keeps the raw
    /// value, Apple gets its SHA-256 and writes that into the token, and the token is refused when it carries a
    /// different one (an old or foreign token). Unity Authentication takes no nonce, so the game checks it itself.
    /// </summary>
    internal static class AppleNonce
    {
        [Serializable] class Claims { public string nonce; }

        /// <summary>A new random value (32 bytes as hex).</summary>
        public static string Create()
        {
            var bytes = new byte[32];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            return Hex(bytes);
        }

        /// <summary>What Apple is given: the SHA-256 of <paramref name="raw"/> as lower-case hex.</summary>
        public static string Hash(string raw)
        {
            using var sha = SHA256.Create();
            return Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(raw)));
        }

        /// <summary>True when <paramref name="idToken"/> (a JWT) carries the hash of <paramref name="raw"/>.</summary>
        public static bool Matches(string idToken, string raw)
        {
            if (string.IsNullOrEmpty(idToken) || string.IsNullOrEmpty(raw)) return false;
            var parts = idToken.Split('.');
            if (parts.Length != 3) return false;
            try
            {
                string b64 = parts[1].Replace('-', '+').Replace('_', '/');
                b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
                var claims = JsonUtility.FromJson<Claims>(Encoding.UTF8.GetString(Convert.FromBase64String(b64)));
                return string.Equals(claims?.nonce, Hash(raw), StringComparison.Ordinal);
            }
            catch (Exception)
            {
                return false;   // not a readable token
            }
        }

        static string Hex(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (var b in bytes) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }
    }
}
