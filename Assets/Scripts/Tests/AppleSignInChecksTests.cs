using System;
using System.Text;
using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    /// <summary>Sign in with Apple: the one-time code in the token, and what a revoked Apple account does at launch.</summary>
    [TestFixture]
    public class AppleSignInChecksTests
    {
        [TestCase(CloudAccountKind.Google, false, true)]
        [TestCase(CloudAccountKind.Apple,  false, true)]
        [TestCase(CloudAccountKind.Guest,  false, false)]
        [TestCase(CloudAccountKind.None,   false, false)]
        [TestCase(CloudAccountKind.Apple,  true,  false)]
        public void SignOut_IsOfferedOnlyWhenTheSaveCanComeBack(CloudAccountKind kind, bool suspended, bool offered) =>
            Assert.AreEqual(offered, HUDSettingsSubController.CanSignOut(kind, suspended));

        static string Token(string claimsJson)
        {
            string Part(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            return Part("{\"alg\":\"RS256\"}") + "." + Part(claimsJson) + ".c2ln";
        }

        [Test]
        public void Hash_IsLowerCaseSha256Hex() =>
            Assert.AreEqual("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", AppleNonce.Hash("abc"));

        [Test]
        public void Create_IsLong_AndNeverTheSame()
        {
            string a = AppleNonce.Create(), b = AppleNonce.Create();
            Assert.AreEqual(64, a.Length);
            Assert.AreNotEqual(a, b);
        }

        [TestCase("")]
        [TestCase("a")]
        [TestCase("ab")]
        [TestCase("\u00f1\u00ff\u2603")]   // base64url characters and every padding length
        public void Matches_ReadsTheTokensNonce(string extra)
        {
            string raw = AppleNonce.Create();
            Assert.IsTrue(AppleNonce.Matches(Token($"{{\"sub\":\"1.{extra}\",\"nonce\":\"{AppleNonce.Hash(raw)}\",\"nonce_supported\":true}}"), raw));
        }

        [Test]
        public void Matches_RefusesAnotherSignInsToken_OrNoNonce()
        {
            string raw = AppleNonce.Create();
            Assert.IsFalse(AppleNonce.Matches(Token($"{{\"nonce\":\"{AppleNonce.Hash(AppleNonce.Create())}\"}}"), raw));
            Assert.IsFalse(AppleNonce.Matches(Token($"{{\"nonce\":\"{raw}\"}}"), raw), "the raw value is not what Apple was given");
            Assert.IsFalse(AppleNonce.Matches(Token("{\"sub\":\"1\"}"), raw));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("not a token")]
        [TestCase("a.%%%.c")]
        public void Matches_RefusesWhatItCannotRead(string token) =>
            Assert.IsFalse(AppleNonce.Matches(token, AppleNonce.Create()));

        [TestCase(AppleAccess.Revoked,     true,  false, true)]
        [TestCase(AppleAccess.Revoked,     true,  true,  false)]   // still signed in through Google
        [TestCase(AppleAccess.Revoked,     false, false, false)]   // a guest
        [TestCase(AppleAccess.NotFound,    true,  false, false)]   // Apple also says this by mistake
        [TestCase(AppleAccess.Unknown,     true,  false, false)]   // no answer in time, or an error
        [TestCase(AppleAccess.Transferred, true,  false, false)]
        [TestCase(AppleAccess.Authorized,  true,  false, false)]
        public void OnlyAClearRevoke_SignsThePlayerOut(AppleAccess access, bool hasApple, bool hasGoogle, bool expected) =>
            Assert.AreEqual(expected, UGSCloudSaveService.MustSignInAgain(access, hasApple, hasGoogle));
    }
}
