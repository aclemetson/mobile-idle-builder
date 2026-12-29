using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Unity.Services.CloudCode.Apis;
using Unity.Services.CloudCode.Core;

namespace MobileIdleBuilder.PveModule
{
    /// <summary>
    /// Seasons on the server (#642 phase 2, docs/agents/tasks/feature-live-events.md "Server"). The client counts task
    /// progress and reports each finished stage; this module keeps the points in protected player data
    /// <c>season_&lt;id&gt;</c> (players read, only the server writes) and pays the track. Rules: the shared
    /// <see cref="SeasonServerRules"/>. A season's definition is the custom item <c>season_&lt;id&gt;</c> / <c>def</c> when the
    /// environment has one (a season published without a build), else the build's copy embedded from
    /// Assets/Resources/Seasons. <c>season_settings</c> / <c>settings</c> can switch seasons off or limit them per environment.
    /// </summary>
    public class Seasons
    {
        public const string SettingsId = "season_settings";
        public const string SettingsKey = "settings";
        public const string DefKey = "def";

        readonly IGameApiClient _api;
        readonly ILogger<Seasons> _log;

        public Seasons(IGameApiClient api, ILogger<Seasons> log)
        {
            _api = api;
            _log = log;
        }

        string Done<T>(IExecutionContext ctx, T response, [System.Runtime.CompilerServices.CallerMemberName] string function = "") =>
            CallLog.Done(_log, ctx, response, function);

        public static string StateKey(string seasonId) => "season_" + seasonId;

        /// <summary>The caller's points and claimed tiers in <paramref name="seasonId"/>, and the server's clock.</summary>
        /// <param name="band">The client's band; kept the first time the server hears one for this season.</param>
        [CloudCodeFunction("SeasonStatus")]
        public async Task<string> SeasonStatus(IExecutionContext ctx, string seasonId, int band = -1)
        {
            var store = new PveStore(_api, ctx);
            var (def, error) = await Load(store, seasonId);
            if (def == null) return Done(ctx, Fail(error, seasonId));
            var state = await PveStore.WithRetry(
                () => store.GetProtected<SeasonServerState>(ctx.PlayerId, StateKey(def.id)),
                s =>
                {
                    s ??= new SeasonServerState { id = def.id };
                    return SeasonServerRules.FixBand(s, band) ? s : null;
                },
                (s, lk) => store.SetProtected(ctx.PlayerId, StateKey(def.id), s, lk));
            return Done(ctx, Response(def.id, state));
        }

        /// <summary>
        /// Records the stages the client finished (<paramref name="reports"/>: a <see cref="SeasonReportRequest"/> as JSON)
        /// and adds their points once. Refused reports are listed and add nothing; the rest still count.
        /// </summary>
        [CloudCodeFunction("SeasonReport")]
        public async Task<string> SeasonReport(IExecutionContext ctx, string seasonId, string reports, int band = -1)
        {
            var store = new PveStore(_api, ctx);
            var (def, error) = await Load(store, seasonId);
            if (def == null) return Done(ctx, Fail(error, seasonId));
            SeasonReportRequest request;
            try { request = PveStore.Deserialize<SeasonReportRequest>(reports); }
            catch (Exception) { request = null; }
            if (request?.reports == null) return Done(ctx, Fail(SeasonErrors.BadReport, def.id));
            if (request.reports.Count > 200) request.reports = request.reports.GetRange(0, 200);   // a sane batch

            var now = DateTime.UtcNow;
            int added = 0;
            var refused = new List<string>();
            var state = await PveStore.WithRetry(
                () => store.GetProtected<SeasonServerState>(ctx.PlayerId, StateKey(def.id)),
                s =>
                {
                    added = 0;
                    refused.Clear();
                    s ??= new SeasonServerState { id = def.id };
                    bool banded = SeasonServerRules.FixBand(s, band);   // before the reports: they use its targets
                    foreach (var r in request.reports)
                    {
                        added += SeasonServerRules.Report(def, s, now, r, out var err);
                        if (err != null) refused.Add(SeasonServerRules.Key(r) + ": " + err);
                    }
                    return added > 0 || banded ? s : null;   // nothing new: write nothing
                },
                (s, lk) => store.SetProtected(ctx.PlayerId, StateKey(def.id), s, lk));
            if (state == null) state = (await store.GetProtected<SeasonServerState>(ctx.PlayerId, StateKey(def.id))).Value;
            var res = Response(def.id, state);
            res.added = added;
            res.refused = refused;
            return Done(ctx, res);
        }

        /// <summary>
        /// Claims a reached tier's free reward. <paramref name="economy"/>: the client runs server-held Crystals, so the
        /// reward's crystals go into the crystal_ledger here and the client adds none (crystalsPaid). Entropy and
        /// prestige currency come back for the client to apply. <paramref name="record"/>: the tier was paid by the client
        /// before the server kept claims (version 1 saves): mark it claimed and pay nothing.
        /// </summary>
        [CloudCodeFunction("SeasonClaim")]
        public async Task<string> SeasonClaim(IExecutionContext ctx, string seasonId, int tier, bool economy = false, bool record = false)
        {
            var store = new PveStore(_api, ctx);
            var (def, error) = await Load(store, seasonId);
            if (def == null) return Done(ctx, Fail(error, seasonId));
            var now = DateTime.UtcNow;
            SeasonReward reward = null;
            string claimError = null;
            var state = await PveStore.WithRetry(
                () => store.GetProtected<SeasonServerState>(ctx.PlayerId, StateKey(def.id)),
                s =>
                {
                    s ??= new SeasonServerState { id = def.id };
                    reward = record
                        ? SeasonServerRules.Record(def, s, tier, out claimError)   // paid by the client already: no points check
                        : SeasonServerRules.Claim(def, s, now, tier, out claimError);
                    return reward != null ? s : null;
                },
                (s, lk) => store.SetProtected(ctx.PlayerId, StateKey(def.id), s, lk));
            if (reward == null)
            {
                state ??= (await store.GetProtected<SeasonServerState>(ctx.PlayerId, StateKey(def.id))).Value;
                var refusedRes = Response(def.id, state);
                refusedRes.error = claimError;
                refusedRes.tier = tier;
                return Done(ctx, refusedRes);
            }

            if (record)
            {
                var recorded = Response(def.id, state);
                recorded.tier = tier;
                return Done(ctx, recorded);   // no reward: the client paid it already
            }

            bool paid = false;
            if (economy && reward.crystals > 0)
            {
                try
                {
                    await store.AddCrystals(ctx.PlayerId, reward.crystals);
                    paid = true;
                }
                catch
                {
                    // Put the tier back so the next claim pays it.
                    await PveStore.WithRetry(
                        () => store.GetProtected<SeasonServerState>(ctx.PlayerId, StateKey(def.id)),
                        s => { if (s == null) return null; SeasonServerRules.Unclaim(s, tier); return s; },
                        (s, lk) => store.SetProtected(ctx.PlayerId, StateKey(def.id), s, lk));
                    throw;
                }
            }
            var res = Response(def.id, state);
            res.tier = tier;
            res.reward = reward;
            res.crystalsPaid = paid;
            return Done(ctx, res);
        }

        // ── Definitions and settings ────────────────────────────────────────

        async Task<(SeasonDefinition def, string error)> Load(PveStore store, string seasonId)
        {
            if (string.IsNullOrEmpty(seasonId)) return (null, SeasonErrors.NoSeason);
            var settings = await store.GetCustomAnyClass<SeasonSettings>(SettingsId, SettingsKey);
            if (settings != null)
            {
                if (!settings.enabled) return (null, SeasonErrors.Disabled);
                if (settings.seasons != null && settings.seasons.Count > 0 && !settings.seasons.Contains(seasonId))
                    return (null, SeasonErrors.Disabled);
            }
            var def = await store.GetCustomAnyClass<SeasonDefinition>(StateKey(seasonId), DefKey) ?? Embedded(seasonId);
            if (def == null || def.id != seasonId) return (null, SeasonErrors.NoSeason);
            return (def, null);
        }

        /// <summary>The build's copy of a season (Assets/Resources/Seasons/&lt;id&gt;.json), or null.</summary>
        public static SeasonDefinition Embedded(string seasonId)
        {
            if (string.IsNullOrEmpty(seasonId) || seasonId.IndexOfAny(new[] { '/', '\\', '.' }) >= 0) return null;
            var asm = typeof(Seasons).GetTypeInfo().Assembly;
            using var stream = asm.GetManifestResourceStream("Seasons." + seasonId + ".json");
            if (stream == null) return null;
            using var reader = new StreamReader(stream);
            return PveStore.Deserialize<SeasonDefinition>(reader.ReadToEnd());
        }

        static SeasonServerResponse Response(string seasonId, SeasonServerState state) => new SeasonServerResponse
        {
            serverNowUtc = PveRules.Iso(DateTime.UtcNow),
            seasonId = seasonId,
            points = state?.points ?? 0,
            band = state?.band ?? -1,
            claimed = state?.claimed ?? new List<int>(),
        };

        static SeasonServerResponse Fail(string error, string seasonId) => new SeasonServerResponse
        {
            error = error, seasonId = seasonId, serverNowUtc = PveRules.Iso(DateTime.UtcNow),
        };
    }
}
