using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MobileIdleBuilder.PveModule;
using Xunit;

// Sign in with Apple (#564): the client secret Apple's token endpoints take.
public class AppleTokensTests
{
    static byte[] FromB64Url(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }

    [Fact]
    public void ClientSecret_IsAnES256Jwt_WithApplesClaims_AndAValidSignature()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var config = new AppleTokens.Config { TeamId = "TEAM123456", KeyId = "KEY9876543", PrivateKeyPem = key.ExportPkcs8PrivateKeyPem() };
        var now = new DateTimeOffset(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);

        string jwt = AppleTokens.ClientSecret(config, now);
        string[] parts = jwt.Split('.');
        Assert.Equal(3, parts.Length);

        using var header = JsonDocument.Parse(FromB64Url(parts[0]));
        Assert.Equal("ES256", header.RootElement.GetProperty("alg").GetString());
        Assert.Equal("KEY9876543", header.RootElement.GetProperty("kid").GetString());

        using var claims = JsonDocument.Parse(FromB64Url(parts[1]));
        var c = claims.RootElement;
        Assert.Equal("TEAM123456", c.GetProperty("iss").GetString());
        Assert.Equal("https://appleid.apple.com", c.GetProperty("aud").GetString());
        Assert.Equal(AppleTokens.ClientId, c.GetProperty("sub").GetString());
        Assert.Equal(now.ToUnixTimeSeconds(), c.GetProperty("iat").GetInt64());
        Assert.True(c.GetProperty("exp").GetInt64() > c.GetProperty("iat").GetInt64());

        byte[] sig = FromB64Url(parts[2]);
        Assert.Equal(64, sig.Length);   // raw r||s, not DER
        Assert.True(key.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), sig, HashAlgorithmName.SHA256,
                                   DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
        Assert.DoesNotContain("=", jwt);
    }

    [Fact]
    public void ClientId_IsTheIosBundleId() =>
        Assert.Equal("com.clemtek.mobileidlebuilder", AppleTokens.ClientId);
}
