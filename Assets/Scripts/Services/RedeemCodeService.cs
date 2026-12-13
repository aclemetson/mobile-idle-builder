using System.Collections.Generic;
using System.Threading.Tasks;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Settings > Redeem Code (#569, docs/agents/tasks/feature-redeem-codes.md). The Cloud Code function RedeemCode
    /// decides everything (code, dates, use cap, once per account on every device); this class sends the code,
    /// applies the reward to the save exactly once and words the answer. Guests can't redeem: only a Google or Apple
    /// account is the same player on every device.
    /// </summary>
    public static class RedeemCodeService
    {
        /// <summary>Result used for telemetry when the server was not reached (no RedeemResult came back).</summary>
        public const string NetworkResult = "Network";

        /// <summary>A call is in flight; the Redeem button stays disabled (no double taps).</summary>
        public static bool Busy { get; private set; }

        /// <summary>The last attempt added a reward (the field is cleared).</summary>
        public static bool LastSucceeded { get; private set; }

        /// <summary>Only signed-in accounts redeem (one Google / Apple account = one player on every device).</summary>
        public static bool CanRedeem(CloudAccountKind kind) =>
            SaveSync.IsSignedInAccount(kind) && !AccountSuspension.IsSuspended;

        /// <summary>
        /// Sends <paramref name="input"/>, applies the reward once, saves, and returns the line to show. A code that
        /// isn't well formed never leaves the device.
        /// </summary>
        public static async Task<string> RedeemAsync(string input)
        {
            if (Busy) return null;
            LastSucceeded = false;
            string id = RedeemCodeRules.Normalize(input);
            if (!RedeemCodeRules.IsWellFormed(id))
                return Message(new RedeemCodeResponse { result = RedeemResult.Invalid });

            Busy = true;
            try
            {
                var r = await PveApi.RedeemCode(id);
                var save = SaveManager.Instance?.Current;
                bool granted = save != null && Apply(save, r);
                LastSucceeded = granted;
                if (granted)
                {
                    if (r.serverPaidCrystals) CrystalWallet.ApplyServerBalance(save, r.balance);
                    TelemetryService.Instance?.RecordCrystals(r.rewardCrystals, "redeem_code", r.codeId, save.paidCurrency);
                    SaveManager.Instance.SaveLocal();
                    if (r.rewardCrystals <= 0) Sfx.Play(SfxId.DailyReward);   // crystals play their own sound (SfxWatchers)
                    GameLogger.Info($"[Redeem] {r.result} {r.codeId}: {r.rewardCrystals} crystals, cosmetics [{string.Join(",", r.cosmetics ?? new List<string>())}]");
                }
                else if (!string.IsNullOrEmpty(r.error))
                {
                    GameLogger.Info($"[Redeem] {id}: {r.error}");
                }

                bool real = r.result == RedeemResult.Ok || r.result == RedeemResult.AlreadyUsed;
                TelemetryService.Instance?.RecordCodeRedeemed(
                    string.IsNullOrEmpty(r.result) ? NetworkResult : r.result,
                    real ? r.codeId : "", real ? r.rewardCrystals : 0,
                    real ? string.Join(",", r.cosmetics ?? new List<string>()) : "");
                return Message(r, granted);
            }
            finally { Busy = false; }
        }

        /// <summary>
        /// Puts the reward in the save, once per code per save (<see cref="SaveData.redeemedCodes"/>). Also on
        /// AlreadyUsed when this save doesn't have it yet: the first answer was lost (app closed mid-call) or the code
        /// was redeemed on a device whose save this one hasn't taken. Server-paid crystals (economy on) are already in
        /// the ledger, so only the balance cache moves (the caller applies it). False when nothing was added.
        /// </summary>
        internal static bool Apply(SaveData save, RedeemCodeResponse r)
        {
            if (save == null || r == null || string.IsNullOrEmpty(r.codeId)) return false;
            if (r.result != RedeemResult.Ok && r.result != RedeemResult.AlreadyUsed) return false;
            save.redeemedCodes ??= new List<string>();
            if (save.redeemedCodes.Contains(r.codeId)) return false;
            save.redeemedCodes.Add(r.codeId);
            if (!r.serverPaidCrystals && r.rewardCrystals > 0) save.paidCurrency += r.rewardCrystals;
            save.pveCosmetics ??= new List<string>();
            if (r.cosmetics != null)
                foreach (var id in r.cosmetics)
                    if (PveCosmetics.Find(id) != null && !save.pveCosmetics.Contains(id)) save.pveCosmetics.Add(id);
            return true;
        }

        /// <summary>The result line under the field. <paramref name="granted"/>: the reward was just added to this save.</summary>
        internal static string Message(RedeemCodeResponse r, bool granted = false)
        {
            switch (r?.result)
            {
                case RedeemResult.Ok:
                    return Loc.Ui("Code redeemed: {0}", RewardText(r));
                case RedeemResult.AlreadyUsed:
                    return granted ? Loc.Ui("Code redeemed: {0}", RewardText(r))
                                   : Loc.Ui("This account already redeemed that code.");
                case RedeemResult.Expired:        return Loc.Ui("That code has expired.");
                case RedeemResult.UsedUp:         return Loc.Ui("That code has been used up.");
                case RedeemResult.Invalid:        return Loc.Ui("That isn't a valid code. Check it and try again.");
                case RedeemResult.SignInRequired: return SignInLine;
                case RedeemResult.RateLimited:    return Loc.Ui("Too many tries. Wait a while, then try again.");
                case RedeemResult.RewardClaimed:  return Loc.Ui("This account already got this reward with another code.");
            }
            if (r?.error == PveErrors.Suspended) return Loc.Ui("Your account is suspended, so codes can't be redeemed.");
            return Loc.Ui("Couldn't reach the server. Check your connection and try again.");
        }

        /// <summary>Shown to guests instead of the code field.</summary>
        public static string SignInLine => Loc.Ui("Sign in with Google or Apple to redeem codes. A code works once per account.");

        /// <summary>"50 ◆, Gold name colour".</summary>
        internal static string RewardText(RedeemCodeResponse r)
        {
            var parts = new List<string>();
            if (r.rewardCrystals > 0) parts.Add(Loc.Ui("{0} ◆", r.rewardCrystals));
            if (r.cosmetics != null)
                foreach (var id in r.cosmetics)
                {
                    var def = PveCosmetics.Find(id);
                    if (def == null) continue;
                    parts.Add(def.kind switch
                    {
                        CosmeticKind.NameColor => Loc.Ui("{0} name colour", Loc.Data(def.label)),
                        CosmeticKind.Title     => Loc.Ui("title \"{0}\"", Loc.Data(def.label)),
                        _                      => Loc.Ui("{0} belt theme", Loc.Data(def.label)),
                    });
                }
            return string.Join(", ", parts);
        }
    }
}
