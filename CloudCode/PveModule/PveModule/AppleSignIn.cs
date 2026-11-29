using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Unity.Services.CloudCode.Apis;
using Unity.Services.CloudCode.Core;
using Unity.Services.CloudCode.Shared;
using Unity.Services.CloudSave.Model;

namespace MobileIdleBuilder.PveModule
{
    /// <summary>
    /// Sign in with Apple token handling (issue #564, docs/agents/tasks/feature-sign-in-with-apple.md). Apple expects an
    /// app with Sign in with Apple and in-app account deletion to revoke the user's Apple tokens when the account is
    /// deleted. After each Apple sign-in the client sends Apple's one-time authorization code to
    /// <see cref="StoreAppleToken"/>, which exchanges it for a refresh token and keeps that in the player's PRIVATE Cloud
    /// Save data (server only). <see cref="AppleTokens.RevokeAsync"/> revokes it from DeleteMyData.
    /// Secrets (Cloud Code Secret Manager): APPLE_TEAM_ID, APPLE_KEY_ID, APPLE_PRIVATE_KEY (.p8 contents). Missing
    /// secrets make both steps no-ops that log "not configured"; sign-in itself never depends on them.
    /// </summary>
    public class AppleSignIn
    {
        readonly IGameApiClient _api;
        readonly ILogger<AppleSignIn> _log;

        public AppleSignIn(IGameApiClient api, ILogger<AppleSignIn> log)
        {
            _api = api;
            _log = log;
        }

        [CloudCodeFunction("StoreAppleToken")]
        public async Task<string> StoreAppleToken(IExecutionContext ctx, string authorizationCode)
        {
            if (string.IsNullOrEmpty(authorizationCode))
                return CallLog.Done(_log, ctx, new AppleTokenResponse { error = AppleTokenErrors.NoCode });

            var config = await AppleTokens.ConfigAsync(_api, ctx);
            if (config == null)
                return CallLog.Done(_log, ctx, new AppleTokenResponse { error = AppleTokenErrors.NotConfigured });

            string refreshToken;
            try
            {
                refreshToken = await AppleTokens.ExchangeAsync(config, authorizationCode, DateTimeOffset.UtcNow);
            }
            catch (Exception e)
            {
                _log.LogWarning("StoreAppleToken {PlayerId} exchange failed: {Message}", ctx.PlayerId, e.Message);
                return CallLog.Done(_log, ctx, new AppleTokenResponse { error = AppleTokenErrors.Exchange });
            }
            if (string.IsNullOrEmpty(refreshToken))
                return CallLog.Done(_log, ctx, new AppleTokenResponse { error = AppleTokenErrors.Exchange });

            await _api.CloudSaveData.SetPrivateItemAsync(ctx, ctx.ServiceToken, ctx.ProjectId, ctx.PlayerId,
                new SetItemBody(AppleTokens.RefreshTokenKey, refreshToken));
            return CallLog.Done(_log, ctx, new AppleTokenResponse { stored = true });
        }
    }

    /// <summary>Apple's token endpoints and the client secret they take. Static so DeleteMyData can revoke too.</summary>
    public static class AppleTokens
    {
        public const string RefreshTokenKey = "apple_refresh_token";
        public const string ClientId = "com.clemtek.mobileidlebuilder";   // the iOS bundle id (Sign in with Apple's client id)
        const string Audience = "https://appleid.apple.com";
        static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };

        public sealed class Config
        {
            public string TeamId, KeyId, PrivateKeyPem;
        }

        /// <summary>The three secrets, or null when any is missing (this environment is not set up).</summary>
        public static async Task<Config> ConfigAsync(IGameApiClient api, IExecutionContext ctx)
        {
            try
            {
                var team = await api.SecretManager.GetSecret(ctx, "APPLE_TEAM_ID");
                var key  = await api.SecretManager.GetSecret(ctx, "APPLE_KEY_ID");
                var pem  = await api.SecretManager.GetSecret(ctx, "APPLE_PRIVATE_KEY");
                if (string.IsNullOrEmpty(team?.Value) || string.IsNullOrEmpty(key?.Value) || string.IsNullOrEmpty(pem?.Value))
                    return null;
                return new Config { TeamId = team.Value.Trim(), KeyId = key.Value.Trim(), PrivateKeyPem = pem.Value };
            }
            catch (Exception)
            {
                return null;   // secret not found
            }
        }

        /// <summary>
        /// Apple's client secret: an ES256 JWT (header kid = key id; claims iss = team id, iat, exp, aud =
        /// https://appleid.apple.com, sub = client id) signed with the Sign in with Apple .p8 key. Five minutes is
        /// plenty for one call (Apple allows up to six months).
        /// </summary>
        public static string ClientSecret(Config config, DateTimeOffset now)
        {
            string header  = B64(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object> { ["alg"] = "ES256", ["kid"] = config.KeyId }));
            string payload = B64(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
            {
                ["iss"] = config.TeamId,
                ["iat"] = now.ToUnixTimeSeconds(),
                ["exp"] = now.AddMinutes(5).ToUnixTimeSeconds(),
                ["aud"] = Audience,
                ["sub"] = ClientId,
            }));
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportFromPem(config.PrivateKeyPem);
            // JWT ES256 wants the raw r||s signature (IEEE P1363), not DER.
            byte[] sig = ecdsa.SignData(Encoding.ASCII.GetBytes(header + "." + payload), HashAlgorithmName.SHA256,
                                        DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            return header + "." + payload + "." + B64(sig);
        }

        /// <summary>Exchanges an authorization code for a refresh token (POST /auth/token).</summary>
        public static async Task<string> ExchangeAsync(Config config, string authorizationCode, DateTimeOffset now)
        {
            var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"]     = ClientId,
                ["client_secret"] = ClientSecret(config, now),
                ["code"]          = authorizationCode,
                ["grant_type"]    = "authorization_code",
            });
            using var res = await Http.PostAsync(Audience + "/auth/token", form);
            string body = await res.Content.ReadAsStringAsync();
            if (!res.IsSuccessStatusCode) throw new Exception($"HTTP {(int)res.StatusCode}: {Trim(body)}");
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("refresh_token", out var t) ? t.GetString() : null;
        }

        /// <summary>
        /// Account deletion: revokes the player's stored Apple refresh token, if any (POST /auth/revoke). Never throws:
        /// the deletion goes ahead either way and the outcome is logged. Returns true when a token was revoked.
        /// </summary>
        public static async Task<bool> RevokeAsync(IGameApiClient api, IExecutionContext ctx, ILogger log)
        {
            try
            {
                string token = await StoredTokenAsync(api, ctx);
                if (string.IsNullOrEmpty(token)) return false;
                var config = await ConfigAsync(api, ctx);
                if (config == null)
                {
                    log?.LogWarning("[Apple] {PlayerId} has a token but Sign in with Apple secrets are not configured; not revoked.", ctx.PlayerId);
                    return false;
                }
                var form = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["client_id"]       = ClientId,
                    ["client_secret"]   = ClientSecret(config, DateTimeOffset.UtcNow),
                    ["token"]           = token,
                    ["token_type_hint"] = "refresh_token",
                });
                using var res = await Http.PostAsync(Audience + "/auth/revoke", form);
                if (!res.IsSuccessStatusCode)
                {
                    log?.LogWarning("[Apple] {PlayerId} revoke failed: HTTP {Status}", ctx.PlayerId, (int)res.StatusCode);
                    return false;
                }
                log?.LogInformation("[Apple] {PlayerId} revoked", ctx.PlayerId);
                return true;
            }
            catch (Exception e)
            {
                log?.LogWarning("[Apple] {PlayerId} revoke failed: {Message}", ctx.PlayerId, e.Message);
                return false;
            }
        }

        static async Task<string> StoredTokenAsync(IGameApiClient api, IExecutionContext ctx)
        {
            ApiResponse<GetItemsResponse> res;
            try
            {
                res = await api.CloudSaveData.GetPrivateItemsAsync(ctx, ctx.ServiceToken, ctx.ProjectId, ctx.PlayerId,
                    new List<string> { RefreshTokenKey });
            }
            catch (ApiException) { return null; }
            foreach (var item in res.Data.Results)
                if (item.Key == RefreshTokenKey) return item.Value?.ToString();
            return null;
        }

        static string B64(byte[] bytes) =>
            Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        static string Trim(string s) => string.IsNullOrEmpty(s) || s.Length <= 200 ? s : s.Substring(0, 200);
    }
}
