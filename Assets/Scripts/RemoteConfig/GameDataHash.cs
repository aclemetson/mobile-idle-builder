using System.Security.Cryptography;
using System.Text;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The hash that says which game_data.json a build was made from, so a live-ops pack (#765) only ever reaches
    /// the build it was made for. Must match <c>data_hash</c> in scripts/gamedata_pack.py: both are tested against
    /// live-ops/testdata/data_hash_cases.json.
    /// </summary>
    public static class GameDataHash
    {
        /// <summary>sha256 with a leading BOM removed and CRLF turned into LF, first 16 hex characters.</summary>
        public static string OfGameData(byte[] raw)
        {
            raw ??= System.Array.Empty<byte>();
            int start = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF ? 3 : 0;
            var clean = new byte[raw.Length - start];
            int n = 0;
            for (int i = start; i < raw.Length; i++)
            {
                if (raw[i] == (byte)'\r' && i + 1 < raw.Length && raw[i + 1] == (byte)'\n') continue;
                clean[n++] = raw[i];
            }
            return Sha256(clean, n).Substring(0, 16);
        }

        /// <summary>Full sha256 of the bytes as they are, lower-case hex.</summary>
        public static string Sha256(byte[] bytes) => Sha256(bytes, bytes.Length);

        static string Sha256(byte[] bytes, int count)
        {
            using var sha = SHA256.Create();
            var sb = new StringBuilder(64);
            foreach (byte b in sha.ComputeHash(bytes, 0, count)) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }
    }
}
