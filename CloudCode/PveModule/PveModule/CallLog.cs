using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Unity.Services.CloudCode.Core;

namespace MobileIdleBuilder.PveModule
{
    /// <summary>
    /// One log line per Cloud Code call, for Player Management > Logs and Cloud Code > Logs (7-day retention). Every
    /// function returns through <see cref="Done{T}"/>: it logs the function, the player, the outcome ("ok" or the
    /// response's error code) and a short summary, then serializes the response. Named placeholders become log
    /// attributes, so the dashboard can filter on Function, PlayerId and Outcome.
    /// </summary>
    public static class CallLog
    {
        const int MaxSummary = 300;

        public static string Done<T>(ILogger logger, IExecutionContext ctx, T response, [CallerMemberName] string function = "")
        {
            string json = PveStore.Serialize(response);
            if (logger == null) return json;
            string error = typeof(T).GetField("error")?.GetValue(response) as string;
            string outcome = string.IsNullOrEmpty(error) ? "ok" : error;
            string summary = Summary(response, json);
            // Refusals are part of normal play (entry closed, already claimed, ...): information, not warnings.
            logger.LogInformation("{Function} {PlayerId} {Outcome} {Summary}", function, PlayerId(ctx), outcome, summary);
            return json;
        }

        /// <summary>The caller, or "service" for a scheduled / service-token call (SettleWeek).</summary>
        static string PlayerId(IExecutionContext ctx) => string.IsNullOrEmpty(ctx?.PlayerId) ? "service" : ctx.PlayerId;

        static string Summary<T>(T response, string json)
        {
            if (response is PveBoardResponse board) return $"rows={board.rows?.Count ?? 0} week={board.week} league={board.league}";
            if (response is PveStatusResponse s)
                return $"week={s.week} phase={s.phase} league={s.profile?.league} joined={s.joinedThisWeek} " +
                       $"pending={s.profile?.pendingRewards?.Count ?? 0}";
            return json.Length <= MaxSummary ? json : json.Substring(0, MaxSummary) + "...";
        }
    }
}
