using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Client for the season functions of the Cloud Code module (CloudCode/PveModule/PveModule/Seasons.cs). Same
    /// transport and error handling as <see cref="PveApi"/>: failures come back as an error starting with "network:".
    /// </summary>
    public static class SeasonApi
    {
        /// <param name="band">This save's band; the server keeps the first one it hears for the season.</param>
        public static Task<SeasonServerResponse> Status(string seasonId, int band) =>
            PveApi.Send<SeasonServerResponse>("SeasonStatus", new Dictionary<string, object> { { "seasonId", seasonId }, { "band", band } });

        public static Task<SeasonServerResponse> Report(string seasonId, List<SeasonStageReport> reports, int band) =>
            PveApi.Send<SeasonServerResponse>("SeasonReport", new Dictionary<string, object>
            {
                { "seasonId", seasonId }, { "band", band },
                { "reports", JsonUtility.ToJson(new SeasonReportRequest { reports = reports }) },
            });

        /// <param name="economy">Server-held Crystals are on: the server pays the reward's crystals into the ledger.</param>
        /// <param name="record">Only record a tier this save already paid before the server kept claims (pays nothing).</param>
        public static Task<SeasonServerResponse> Claim(string seasonId, int tier, bool economy, bool record = false) =>
            PveApi.Send<SeasonServerResponse>("SeasonClaim", new Dictionary<string, object>
            {
                { "seasonId", seasonId }, { "tier", tier }, { "economy", economy }, { "record", record },
            });
    }
}
