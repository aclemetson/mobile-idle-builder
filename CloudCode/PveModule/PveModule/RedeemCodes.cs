using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Unity.Services.CloudCode.Apis;
using Unity.Services.CloudCode.Core;
using Unity.Services.CloudCode.Shared;

namespace MobileIdleBuilder.PveModule
{
    /// <summary>
    /// Redeem codes (#569, docs/agents/tasks/feature-redeem-codes.md). A code works once per account, on every device:
    /// the code's own item (custom redeem_codes/&lt;id&gt;, made by scripts/redeem_codes.py) lists the players who
    /// redeemed it, and the check, the list and the use count change in one write under its write lock. Guests are
    /// refused: each guest install is a new player, so only a Google or Apple account is "one account".
    /// The player's protected redeem_history keeps the reward of each code (the answer to a replay) and the wrong
    /// codes for the rate limit. Rules are shared with the client (RedeemCodeRules.cs).
    /// </summary>
    public class RedeemCodes
    {
        readonly IGameApiClient _api;
        readonly ILogger<RedeemCodes> _log;

        public RedeemCodes(IGameApiClient api, ILogger<RedeemCodes> log)
        {
            _api = api;
            _log = log;
        }

        string Done(IExecutionContext ctx, RedeemCodeResponse r, [System.Runtime.CompilerServices.CallerMemberName] string function = "")
        {
            r.error = r.result == RedeemResult.Ok || r.result == RedeemResult.AlreadyUsed ? null : r.result;
            return CallLog.Done(_log, ctx, r, function);
        }

        /// <summary>
        /// Redeems <paramref name="code"/> for the caller. <paramref name="economy"/> = the client's economy.enabled:
        /// on, the crystals are paid into crystal_ledger here (once, by order key); off, the client adds them.
        /// Cosmetics are always added by the client (they live in the save). Safe to call again with the same code:
        /// the answer is AlreadyUsed with the first reward, and an unfinished payment is completed.
        /// </summary>
        [CloudCodeFunction("RedeemCode")]
        public async Task<string> RedeemCode(IExecutionContext ctx, string code, bool economy = false)
        {
            var store = new PveStore(_api, ctx);
            var now = DateTime.UtcNow;
            string player = ctx.PlayerId;
            if (string.IsNullOrEmpty(player)) return Done(ctx, new RedeemCodeResponse { result = RedeemResult.SignInRequired });

            var history = (await store.GetProtected<RedeemHistory>(player, RedeemCodeRules.HistoryKey)).Value ?? new RedeemHistory();
            if (RedeemCodeRules.IsRateLimited(history, now)) return Done(ctx, new RedeemCodeResponse { result = RedeemResult.RateLimited });

            string id = RedeemCodeRules.Normalize(code);
            if (!RedeemCodeRules.IsWellFormed(id)) return Done(ctx, await Fail(store, player, now, RedeemResult.Invalid));

            // A replay (double tap, lost response, second device): same answer, and finish an unpaid payment.
            var known = RedeemCodeRules.Find(history, id);
            if (known != null) return Done(ctx, await Replay(store, player, known));

            if (!await IsSignedInAccount(ctx)) return Done(ctx, new RedeemCodeResponse { result = RedeemResult.SignInRequired });

            // A Discord-claimed code belongs to a campaign: its reward counts once per account across all of the
            // campaign's codes (one player, several Discord accounts). Taken first, under the campaign's lock, and given
            // back below if the code itself is then refused.
            var peek = (await store.GetCustom<RedeemCodeDef>(RedeemCodeRules.CodesId, id)).Value;
            string campaignId = null;
            if (!string.IsNullOrEmpty(peek?.campaign) && RedeemCodeRules.Check(peek, now) == RedeemResult.Ok
                && !(peek.redeemedBy?.Contains(player) ?? false))
            {
                campaignId = peek.campaign;
                string held = await TakeCampaign(store, campaignId, player);
                if (held != RedeemResult.Ok) return Done(ctx, new RedeemCodeResponse { result = held });
            }

            // THE once-per-account write: check + add the player + count the use, under the code's write lock.
            string taken = RedeemResult.Invalid;
            RedeemCodeDef def = null;
            await PveStore.WithRetry(
                () => store.GetCustom<RedeemCodeDef>(RedeemCodeRules.CodesId, id),
                d =>
                {
                    def = d;
                    taken = RedeemCodeRules.Take(d, player, now);
                    return taken == RedeemResult.Ok ? d : null;
                },
                (d, lk) =>
                {
                    // A key without a write lock was not made by the script; never write it unlocked (no lock = no race guard).
                    if (string.IsNullOrEmpty(lk)) throw new InvalidOperationException($"redeem code {id} has no write lock");
                    return store.SetCustom(RedeemCodeRules.CodesId, id, d, lk);
                });

            if (taken != RedeemResult.Ok && campaignId != null)
                await ForgetCampaign(store, campaignId, player);   // the code was refused (or already held): give the campaign slot back
            if (taken != RedeemResult.Ok && taken != RedeemResult.AlreadyUsed)
                return Done(ctx, await Fail(store, player, now, taken));

            // Ok, or AlreadyUsed with no history record (a call that died after the code write): record and pay.
            var record = RedeemCodeRules.RecordFor(def, now, economy);
            await AddRecord(store, player, record);
            var response = await Pay(store, player, record);
            response.result = taken;
            return Done(ctx, response);
        }

        static async Task<RedeemCodeResponse> Replay(PveStore store, string player, RedeemRecord known)
        {
            var paid = await Pay(store, player, known);
            paid.result = RedeemResult.AlreadyUsed;
            return paid;
        }

        /// <summary>Records a refusal; a wrong code also counts toward the rate limit.</summary>
        static async Task<RedeemCodeResponse> Fail(PveStore store, string player, DateTime now, string result)
        {
            if (RedeemCodeRules.CountsAsFailure(result))
                await PveStore.WithRetry(
                    () => store.GetProtected<RedeemHistory>(player, RedeemCodeRules.HistoryKey),
                    h => { h ??= new RedeemHistory(); RedeemCodeRules.AddFailure(h, now); return h; },
                    (h, lk) => store.SetProtected(player, RedeemCodeRules.HistoryKey, h, lk));
            return new RedeemCodeResponse { result = result };
        }

        static Task AddRecord(PveStore store, string player, RedeemRecord record) =>
            PveStore.WithRetry(
                () => store.GetProtected<RedeemHistory>(player, RedeemCodeRules.HistoryKey),
                h => { h ??= new RedeemHistory(); return RedeemCodeRules.AddRecord(h, record) ? h : null; },
                (h, lk) => store.SetProtected(player, RedeemCodeRules.HistoryKey, h, lk));

        /// <summary>
        /// A record made with economy on (serverPays): pays its crystals into crystal_ledger once (order key
        /// redeem:&lt;id&gt;, in the same write as the balance), then marks it paid. Made with economy off: the client
        /// paid into the save (which the ledger migration carries over later); never paid here, whatever the flag is now.
        /// </summary>
        static async Task<RedeemCodeResponse> Pay(PveStore store, string player, RedeemRecord record)
        {
            var r = new RedeemCodeResponse
            {
                codeId = record.codeId, rewardCrystals = record.crystals,
                cosmetics = new List<string>(record.cosmetics ?? new List<string>()),
            };
            r.serverPaidCrystals = record.serverPays;
            if (!record.serverPays || record.crystals <= 0) return r;

            var ledger = await PveStore.WithRetry(
                () => store.GetLedger(player),
                l =>
                {
                    l ??= new CrystalLedger();
                    if (!CrystalRules.RecordOrder(l, RedeemCodeRules.OrderKey(record.codeId))) return null;   // paid before
                    l.balance += record.crystals;
                    return l;
                },
                (l, lk) => store.SetLedger(player, l, lk));
            r.balance = ledger?.balance ?? 0;

            if (!record.paid)
                await PveStore.WithRetry(
                    () => store.GetProtected<RedeemHistory>(player, RedeemCodeRules.HistoryKey),
                    h =>
                    {
                        var rec = RedeemCodeRules.Find(h, record.codeId);
                        if (rec == null || rec.paid) return null;
                        rec.paid = true;
                        return h;
                    },
                    (h, lk) => store.SetProtected(player, RedeemCodeRules.HistoryKey, h, lk));
            return r;
        }

        /// <summary>Adds the player to the campaign's redeemers: Ok, or RewardClaimed when they are already on it.</summary>
        static async Task<string> TakeCampaign(PveStore store, string campaignId, string player)
        {
            string result = RedeemResult.Ok;
            await PveStore.WithRetry(
                () => store.GetCustom<RedeemCampaign>(RedeemCodeRules.CampaignsId, campaignId),
                c =>
                {
                    result = RedeemCodeRules.TakeCampaign(c, player);
                    return c != null && result == RedeemResult.Ok ? c : null;
                },
                (c, lk) => store.SetCustom(RedeemCodeRules.CampaignsId, campaignId, c, lk));
            return result;
        }

        static Task ForgetCampaign(PveStore store, string campaignId, string player) =>
            PveStore.WithRetry(
                () => store.GetCustom<RedeemCampaign>(RedeemCodeRules.CampaignsId, campaignId),
                c => RedeemCodeRules.ForgetCampaign(c, player) ? c : null,
                (c, lk) => store.SetCustom(RedeemCodeRules.CampaignsId, campaignId, c, lk));

        /// <summary>
        /// Account deletion (DeleteMyData): takes the player off every code they redeemed (the codes are listed in
        /// their redeem_history, which is deleted right after). The use counts stay. Throws on a Cloud Save failure, so
        /// the deletion stops and the player can retry.
        /// </summary>
        public static async Task ForgetPlayer(PveStore store, string playerId)
        {
            var history = (await store.GetProtected<RedeemHistory>(playerId, RedeemCodeRules.HistoryKey)).Value;
            if (history?.redeemed == null) return;
            foreach (var r in history.redeemed)
            {
                await PveStore.WithRetry(
                    () => store.GetCustom<RedeemCodeDef>(RedeemCodeRules.CodesId, r.codeId),
                    d => RedeemCodeRules.Forget(d, playerId) ? d : null,
                    (d, lk) => store.SetCustom(RedeemCodeRules.CodesId, r.codeId, d, lk));
                if (!string.IsNullOrEmpty(r.campaign)) await ForgetCampaign(store, r.campaign, playerId);
            }
        }

        /// <summary>
        /// True when the caller has a Google or Apple identity (Player Authentication, read with the caller's own
        /// token). If the lookup itself fails, the call is allowed and a warning logged: the client already refuses
        /// guests, and once-per-account still holds on the server, so an outage of this check must not block every
        /// redemption. A definite answer without Google/Apple is refused.
        /// </summary>
        async Task<bool> IsSignedInAccount(IExecutionContext ctx)
        {
            try
            {
                var res = await _api.PlayerAuth.GetPlayerAsync(ctx, ctx.AccessToken, ctx.PlayerId, ctx.ProjectId, null);
                var ids = res.Data?.ExternalIds?.Select(e => e.ProviderId) ?? Enumerable.Empty<string>();
                bool ok = RedeemCodeRules.IsAccountProvider(ids) || res.Data?.Usernamepassword != null;
                return ok;
            }
            catch (Exception e)
            {
                _log?.LogWarning("RedeemCode {PlayerId} account check failed, allowed on the client's gate: {Error}",
                                 ctx.PlayerId, e.Message);
                return true;
            }
        }
    }
}
