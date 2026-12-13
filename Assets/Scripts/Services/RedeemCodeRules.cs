using System;
using System.Collections.Generic;

// Shared by the Unity client and the Cloud Code module (CloudCode/PveModule links this file), like CrystalRules.
// Plain C# 9 only: no UnityEngine. Spec: docs/agents/tasks/feature-redeem-codes.md (#569).
namespace MobileIdleBuilder
{
    /// <summary>What a redemption came to. Sent as a string so old clients can read new values.</summary>
    public static class RedeemResult
    {
        public const string Ok             = "Ok";
        public const string AlreadyUsed    = "AlreadyUsed";      // this account redeemed it before (any device)
        public const string Expired        = "Expired";          // not started yet, past its end, or disabled
        public const string UsedUp         = "UsedUp";           // the code's total-use cap is reached
        public const string Invalid        = "Invalid";          // no such code
        public const string SignInRequired = "SignInRequired";   // guests cannot redeem
        public const string RateLimited    = "RateLimited";      // too many wrong codes lately
        public const string RewardClaimed  = "RewardClaimed";    // this account already got this campaign's reward (another code)
        public const string Error          = "Error";            // server trouble; try again
    }

    /// <summary>
    /// One code, stored by scripts/redeem_codes.py in the private custom item <see cref="RedeemCodeRules.CodesId"/>
    /// under its normalized id. <see cref="redeemedBy"/> is THE once-per-account record: the server adds the player
    /// and counts the use in one write under the item's write lock, so a double tap, a second device on the same
    /// account, or two players racing for the last use can never both get it. The key always exists before anyone
    /// redeems (the script makes it), which is what gives that first write a lock.
    /// </summary>
    [Serializable]
    public class RedeemCodeDef
    {
        public string id;
        public long rewardCrystals;
        public List<string> cosmetics = new List<string>();   // PveCosmetics ids
        public string startsUtc;      // ISO; empty = open now
        public string expiresUtc;     // ISO; empty = never
        public int maxUses;           // 0 = unlimited; 1 = single-use (tester codes)
        public int uses;
        public bool disabled;
        public string note;           // who it is for (admin only)
        public List<string> redeemedBy = new List<string>();   // UGS player ids (one per account, every device)
        public string campaign;       // set on codes a Discord /claim made: the reward counts once per account per campaign
    }

    /// <summary>
    /// A Discord claim campaign (private custom item <see cref="RedeemCodeRules.CampaignsId"/>, key = id), opened with
    /// /code campaign-open. The Discord Worker writes <see cref="claims"/> (once per Discord user); the RedeemCode
    /// function writes <see cref="redeemedBy"/> (once per game account), each under the key's write lock. Every field
    /// is listed here because the server writes the whole key back: a field missing from this class would be lost.
    /// </summary>
    [Serializable]
    public class RedeemCampaign
    {
        public string id;
        public string label;              // shown to members: which reward, which build
        public long rewardCrystals;
        public List<string> cosmetics = new List<string>();
        public string roleId;             // Discord role needed to claim; empty = any member past rules screening
        public string claimEndsUtc;       // ISO; empty = open until closed
        public string codeExpiresUtc;     // ISO; expiry of each claimed code; empty = never
        public int maxClaims;             // 0 = no cap
        public bool disabled;
        public string note;
        public string createdBy;
        public string createdUtc;
        public Dictionary<string, string> claims = new Dictionary<string, string>();   // Discord user id -> code
        public List<string> redeemedBy = new List<string>();                          // UGS player ids
    }

    /// <summary>One code this account redeemed.</summary>
    [Serializable]
    public class RedeemRecord
    {
        public string codeId;
        public string atUtc;
        public long crystals;
        public List<string> cosmetics = new List<string>();
        public bool serverPays;       // economy was on when redeemed: the server pays the crystals, the client never does
        public bool paid;             // serverPays: the crystals reached crystal_ledger
        public string campaign;       // the code's campaign, if any (account deletion clears it there too)
    }

    /// <summary>Protected player item <see cref="RedeemCodeRules.HistoryKey"/>: the client may read it, only the server writes.</summary>
    [Serializable]
    public class RedeemHistory
    {
        public List<RedeemRecord> redeemed = new List<RedeemRecord>();
        public List<string> failuresUtc = new List<string>();   // wrong codes, for the rate limit
    }

    /// <summary>The RedeemCode function's answer (JSON; the client parses it with JsonUtility).</summary>
    [Serializable]
    public class RedeemCodeResponse
    {
        public string result;
        public string codeId;
        public long rewardCrystals;
        public List<string> cosmetics = new List<string>();
        public bool serverPaidCrystals;   // economy on: already in crystal_ledger, the client adds none
        public long balance;              // the ledger balance after paying (economy on)
        public string error;              // = result when nothing was granted (CallLog's outcome column); null otherwise
    }

    public static class RedeemCodeRules
    {
        /// <summary>Private custom item with one key per code (normalized id). Clients can neither read nor write it.</summary>
        public const string CodesId = "redeem_codes";

        /// <summary>Private custom item with one key per Discord claim campaign (<see cref="RedeemCampaign"/>).</summary>
        public const string CampaignsId = "redeem_campaigns";

        /// <summary>Protected player item with the codes this account redeemed.</summary>
        public const string HistoryKey = "redeem_history";

        /// <summary>Ledger order key prefix (CrystalRules.RecordOrder), so a code's crystals are paid once.</summary>
        public const string OrderPrefix = "redeem:";

        public const int MinLength = 4;
        public const int MaxLength = 24;

        /// <summary>Wrong codes allowed per <see cref="FailureWindow"/> before <see cref="RedeemResult.RateLimited"/>.</summary>
        public const int MaxFailures = 10;
        public static readonly TimeSpan FailureWindow = TimeSpan.FromHours(1);

        /// <summary>Characters for generated codes: no 0/O or 1/I, which read alike.</summary>
        public const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

        /// <summary>Identity providers that make a player a signed-in account (UGS externalIds providerId).</summary>
        public static readonly string[] AccountProviders = { "google.com", "apple.com" };

        /// <summary>Upper case, without spaces, dashes or underscores: "discord-2026 " -> "DISCORD2026".</summary>
        public static string Normalize(string code)
        {
            if (string.IsNullOrEmpty(code)) return "";
            var chars = new System.Text.StringBuilder(code.Length);
            foreach (char c in code)
            {
                if (char.IsWhiteSpace(c) || c == '-' || c == '_') continue;
                chars.Append(char.ToUpperInvariant(c));
            }
            return chars.ToString();
        }

        /// <summary>True when a normalized code has a sane length and only A-Z / 0-9 (also a safe Cloud Save key).</summary>
        public static bool IsWellFormed(string normalized)
        {
            if (string.IsNullOrEmpty(normalized) || normalized.Length < MinLength || normalized.Length > MaxLength) return false;
            foreach (char c in normalized)
                if (!((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))) return false;
            return true;
        }

        /// <summary>
        /// Whether <paramref name="def"/> may be redeemed at <paramref name="now"/>: <see cref="RedeemResult.Ok"/>,
        /// Invalid (missing, or a reward that grants nothing / an unknown cosmetic), Expired or UsedUp.
        /// </summary>
        public static string Check(RedeemCodeDef def, DateTime now)
        {
            if (def == null || !HasValidReward(def)) return RedeemResult.Invalid;
            if (def.disabled) return RedeemResult.Expired;
            if (!string.IsNullOrEmpty(def.startsUtc) && now < PveRules.ParseIso(def.startsUtc)) return RedeemResult.Expired;
            if (!string.IsNullOrEmpty(def.expiresUtc) && now >= PveRules.ParseIso(def.expiresUtc)) return RedeemResult.Expired;
            if (def.maxUses > 0 && def.uses >= def.maxUses) return RedeemResult.UsedUp;
            return RedeemResult.Ok;
        }

        /// <summary>At least one reward, no negative crystals, and every cosmetic id is in PveCosmetics (a typo can't grant nothing).</summary>
        public static bool HasValidReward(RedeemCodeDef def)
        {
            if (def == null || def.rewardCrystals < 0) return false;
            int cosmetics = 0;
            if (def.cosmetics != null)
                foreach (var id in def.cosmetics)
                {
                    if (PveCosmetics.Find(id) == null) return false;
                    cosmetics++;
                }
            return def.rewardCrystals > 0 || cosmetics > 0;
        }

        /// <summary>
        /// The server's one write on the code: Ok adds <paramref name="playerId"/> and counts the use;
        /// AlreadyUsed when this account is already on the list (nothing changes); otherwise <see cref="Check"/>'s answer.
        /// </summary>
        public static string Take(RedeemCodeDef def, string playerId, DateTime now)
        {
            if (def == null) return RedeemResult.Invalid;
            def.redeemedBy ??= new List<string>();
            if (def.redeemedBy.Contains(playerId)) return RedeemResult.AlreadyUsed;
            string check = Check(def, now);
            if (check != RedeemResult.Ok) return check;
            def.redeemedBy.Add(playerId);
            def.uses = Math.Max(def.uses + 1, def.redeemedBy.Count);
            return RedeemResult.Ok;
        }

        /// <summary>
        /// Account deletion: takes the player's id off the code's list (personal data). <see cref="RedeemCodeDef.uses"/>
        /// keeps counting the use, so the cap still holds. False when the player was not on it.
        /// </summary>
        public static bool Forget(RedeemCodeDef def, string playerId) =>
            def?.redeemedBy != null && def.redeemedBy.Remove(playerId);

        /// <summary>
        /// The once-per-account rule for a campaign: Ok adds <paramref name="playerId"/> to its redeemers; RewardClaimed
        /// when this account already got the reward through another of the campaign's codes. A missing campaign is
        /// not a refusal (Ok, nothing to write): the code itself still decides.
        /// </summary>
        public static string TakeCampaign(RedeemCampaign campaign, string playerId)
        {
            if (campaign == null) return RedeemResult.Ok;
            campaign.redeemedBy ??= new List<string>();
            if (campaign.redeemedBy.Contains(playerId)) return RedeemResult.RewardClaimed;
            campaign.redeemedBy.Add(playerId);
            return RedeemResult.Ok;
        }

        /// <summary>Takes the player off the campaign again (the code itself was refused, or account deletion).</summary>
        public static bool ForgetCampaign(RedeemCampaign campaign, string playerId) =>
            campaign?.redeemedBy != null && campaign.redeemedBy.Remove(playerId);

        /// <summary>The account's record for a code it holds, built from the code (history lost or never written).</summary>
        public static RedeemRecord RecordFor(RedeemCodeDef def, DateTime now, bool serverPays) => new RedeemRecord
        {
            codeId = def.id, atUtc = PveRules.Iso(now), crystals = def.rewardCrystals, serverPays = serverPays,
            campaign = string.IsNullOrEmpty(def.campaign) ? null : def.campaign,
            cosmetics = new List<string>(def.cosmetics ?? new List<string>()),
        };

        public static RedeemRecord Find(RedeemHistory history, string codeId)
        {
            if (history?.redeemed == null) return null;
            foreach (var r in history.redeemed) if (r.codeId == codeId) return r;
            return null;
        }

        /// <summary>Adds <paramref name="record"/> to the history; false (nothing changed) when that code is already there.</summary>
        public static bool AddRecord(RedeemHistory history, RedeemRecord record)
        {
            history.redeemed ??= new List<RedeemRecord>();
            if (Find(history, record.codeId) != null) return false;
            history.redeemed.Add(record);
            return true;
        }

        /// <summary>True when the account entered <see cref="MaxFailures"/> wrong codes within the last <see cref="FailureWindow"/>.</summary>
        public static bool IsRateLimited(RedeemHistory history, DateTime now) =>
            RecentFailures(history, now) >= MaxFailures;

        public static int RecentFailures(RedeemHistory history, DateTime now)
        {
            if (history?.failuresUtc == null) return 0;
            int n = 0;
            foreach (var s in history.failuresUtc)
                if (now - PveRules.ParseIso(s) < FailureWindow) n++;
            return n;
        }

        /// <summary>Records a wrong code and forgets failures older than the window.</summary>
        public static void AddFailure(RedeemHistory history, DateTime now)
        {
            history.failuresUtc ??= new List<string>();
            history.failuresUtc.RemoveAll(s => now - PveRules.ParseIso(s) >= FailureWindow);
            history.failuresUtc.Add(PveRules.Iso(now));
        }

        /// <summary>Only a wrong code counts toward the rate limit; an expired or used-up real code does not.</summary>
        public static bool CountsAsFailure(string result) => result == RedeemResult.Invalid;

        /// <summary>True when any linked identity is Google or Apple.</summary>
        public static bool IsAccountProvider(IEnumerable<string> providerIds)
        {
            if (providerIds == null) return false;
            foreach (var p in providerIds)
                foreach (var a in AccountProviders)
                    if (string.Equals(p, a, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public static string OrderKey(string codeId) => OrderPrefix + codeId;

    }
}
