using System.Collections.Generic;
using System.IO;
using System.Linq;
using MobileIdleBuilder;
using MobileIdleBuilder.PveModule;
using Xunit;

// Module-only checks; the rules themselves are tested in Unity (Assets/Scripts/Tests/PveRulesTests.cs).
public class ModuleTests
{
    [Fact]
    public void EmbeddedGameData_HasTheLeagueLadderAndNameFilter()
    {
        var cfg = PveGameConfig.Embedded;
        Assert.NotNull(cfg.Pve);
        Assert.Equal(new[] { "bronze", "silver", "gold", "platinum", "diamond", "champion" }, cfg.Pve.leagues.Select(l => l.id));
        Assert.All(cfg.Pve.leagues, l => Assert.NotEmpty(l.rewards));
        Assert.True(cfg.NamePatterns.Count > 20);
        Assert.Equal(NameCheck.Blocked, PlayerNameRules.Validate("F_U_C_K", cfg.NamePatterns));
        Assert.Equal(NameCheck.Ok, PlayerNameRules.Validate("Therapist", cfg.NamePatterns));
    }

    [Fact]
    public void Serialize_WritesPublicFields_AndRoundTrips()
    {
        var p = new PveProfile { league = "gold", lastWeek = "2026-11-27", bracketId = "pve_2026-11-27_gold_1" };
        p.pendingRewards.Add(new PveReward { week = "2026-11-27", crystals = 300, stars = 10, rank = 1, size = 5 });
        string json = PveStore.Serialize(p);
        Assert.Contains("\"league\":\"gold\"", json);
        Assert.Contains("\"crystals\":300", json);
        var back = PveStore.Deserialize<PveProfile>(json);
        Assert.Equal("gold", back.league);
        Assert.Equal(10, back.pendingRewards[0].stars);
    }

    [Fact]
    public void EmbeddedRewards_PayStrings_InEveryBand_MoreInHigherLeagues()
    {
        var leagues = PveGameConfig.Embedded.Pve.leagues;
        Assert.All(leagues, l => Assert.All(l.rewards, b => Assert.True(b.strings > 0, l.id)));
        for (int i = 1; i < leagues.Length; i++)
            Assert.True(leagues[i].rewards[0].strings > leagues[i - 1].rewards[0].strings, leagues[i].id);
        Assert.Equal(60, PveRules.RewardFor(leagues[0], 1, 100).strings);
        Assert.Equal(5, PveRules.RewardFor(leagues[0], 90, 100).strings);   // finished, outside every band

        var back = PveStore.Deserialize<PveReward>(PveStore.Serialize(new PveReward { week = "w", strings = 35 }));
        Assert.Equal(35, back.strings);
    }

    [Fact]
    public void Cosmetics_OnlyKnownIdsOfTheRightKindAreValid_AndTheLookRoundTrips()
    {
        Assert.True(PveCosmetics.IsValid("", CosmeticKind.NameColor));
        Assert.True(PveCosmetics.IsValid("color_gold", CosmeticKind.NameColor));
        Assert.False(PveCosmetics.IsValid("color_gold", CosmeticKind.Title), "a colour id is not a title");
        Assert.False(PveCosmetics.IsValid("<b>hi</b>", CosmeticKind.Title), "no free text");
        Assert.Equal("String Theorist", PveCosmetics.TitleText("title_string_theorist"));

        var m = PveStore.Deserialize<PveMember>(PveStore.Serialize(new PveMember { nameColor = "color_rose", title = "title_idle_physicist" }));
        Assert.Equal("color_rose", m.nameColor);
        Assert.Equal("title_idle_physicist", m.title);
        var row = PveStore.Deserialize<PveBoardRow>(PveStore.Serialize(new PveBoardRow { nameColor = "color_lime" }));
        Assert.Equal("color_lime", row.nameColor);
    }

    [Fact]
    public void Deserialize_AcceptsAStoredStringOrAJsonObjectValue()
    {
        string json = PveStore.Serialize(new PveSettings { smallBrackets = true });
        Assert.True(PveStore.Deserialize<PveSettings>(json).smallBrackets);
        // Cloud Save may hand the value back as a JSON token object; ToString() yields its JSON.
        Assert.True(PveStore.Deserialize<PveSettings>(new Wrapper(json)).smallBrackets);
        Assert.Null(PveStore.Deserialize<PveSettings>(null));
    }

    [Fact]
    public void DeleteMyData_RemovesOnlyTheCallerFromTheBracketMeta_AndTheResponseRoundTrips()
    {
        var meta = new PveBracketMeta { id = "pve_2026-11-27_bronze_1", playerIds = new List<string> { "a", "me", "b" } };
        var stored = PveStore.Deserialize<PveBracketMeta>(PveStore.Serialize(meta));
        var written = PveRules.WithoutPlayer(stored, "me");
        Assert.Equal(new[] { "a", "b" }, written.playerIds);
        Assert.Null(PveRules.WithoutPlayer(written, "me"));   // already gone: nothing to write

        var back = PveStore.Deserialize<PveDeleteResponse>(PveStore.Serialize(new PveDeleteResponse { deleted = true }));
        Assert.True(back.deleted);
    }

    [Fact]
    public void Crystals_MigrationIsCapped_AndTheLedgerAndWalletRoundTrip()
    {
        Assert.Equal(0, CrystalRules.MigrationAmount(-5));
        Assert.Equal(1234, CrystalRules.MigrationAmount(1234));
        Assert.Equal(CrystalRules.MigrationCap, CrystalRules.MigrationAmount(long.MaxValue));

        var ledger = PveStore.Deserialize<CrystalLedger>(PveStore.Serialize(
            new CrystalLedger { migrated = true, migratedAmount = 600, migratedUtc = "2026-11-28T00:00:00Z" }));
        Assert.True(ledger.migrated);
        Assert.Equal(600, ledger.migratedAmount);

        string json = PveStore.Serialize(new CrystalWalletResponse { balance = 3200, migrated = true });
        Assert.Contains("\"balance\":3200", json);
    }

    [Theory]
    [InlineData("development", true)]
    [InlineData("qa", true)]
    [InlineData("production", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Crystals_SimulatedPacksArePaidInTestEnvironmentsOnly(string env, bool allowed) =>
        Assert.Equal(allowed, CrystalRules.AllowsSimulated(env));

    [Fact]
    public void Crystals_ServerPricesMatchTheShopTables()
    {
        Assert.Equal(75, CrystalRules.Price(CrystalSku.SpeedUp, 0));
        Assert.Equal(2000, CrystalRules.Price(CrystalSku.Entropy, 3));
        Assert.Equal(15000, CrystalRules.Price(CrystalSku.PrestigeCurrency, 3));
        Assert.Equal(350, CrystalRules.Price(CrystalSku.TimeWarp, 0));
        Assert.Equal(-1, CrystalRules.Price(CrystalSku.TimeWarp, 3));   // only three Time Warp tiers
        Assert.Equal(-1, CrystalRules.Price("free_stuff", 0));
        Assert.Equal(150, CrystalRules.Price(CrystalSku.ResearchSkip, 0, 3600));
        Assert.Equal(-1, CrystalRules.Price(CrystalSku.ResearchSkip, 0, 0));
        Assert.Equal(PremiumShopCalculator.CalcResearchSkipCost(CrystalRules.MaxSkipSeconds),
                     CrystalRules.Price(CrystalSku.ResearchSkip, 0, 1e12));
    }

    [Fact]
    public void CrystalGrantTables_ReadTheShippedAchievementsAndCalendar()
    {
        var t = CrystalGrantTables.Embedded;
        Assert.True(t.Achievements.Count > 30);
        Assert.Equal("Daily", t.Achievements["daily_login"].Category);
        Assert.Equal(3, t.Achievements["daily_login"].Reward);
        Assert.Equal(28, t.LoginRewards.Count);
        Assert.Equal(10, t.LoginRewards[0]);
    }

    [Fact]
    public void CrystalGrant_Decisions_ArePerPeriod_Capped_AndSeedTheCalendarOnce()
    {
        var day1 = new System.DateTime(2026, 11, 27, 10, 0, 0, System.DateTimeKind.Utc);   // a Friday
        var l = new CrystalLedger();
        long Grant(string src, string id, System.DateTime now, long reward = 0, string cat = null, int idx = -1) =>
            CrystalRules.DecideGrant(l, src, id, now, reward, cat, new long[] { 10, 20, 30 }, idx, out _, out _);

        Assert.Equal(2, Grant(CrystalSource.Achievement, "daily_login", day1, 2, "Daily"));
        Assert.Equal(0, Grant(CrystalSource.Achievement, "daily_login", day1, 2, "Daily"));            // same day
        Assert.Equal(2, Grant(CrystalSource.Achievement, "daily_login", day1.AddDays(1), 2, "Daily"));
        Assert.Equal(50, Grant(CrystalSource.Achievement, "week_x", day1, 50, "Weekly"));
        Assert.Equal(0, Grant(CrystalSource.Achievement, "week_x", day1.AddDays(2), 50, "Weekly"));     // Sunday, same ISO week
        Assert.Equal(50, Grant(CrystalSource.Achievement, "week_x", day1.AddDays(3), 50, "Weekly"));    // Monday
        Assert.Equal(200, Grant(CrystalSource.Achievement, "prog", day1, 200, "Progression"));
        Assert.Equal(0, Grant(CrystalSource.Achievement, "prog", day1.AddDays(100), 200, "Progression"));

        Assert.Equal(30, Grant(CrystalSource.Login, "", day1, idx: 2));                     // seeded from the client
        Assert.Equal(0, Grant(CrystalSource.Login, "", day1, idx: 0));                      // once a day
        Assert.Equal(10, Grant(CrystalSource.Login, "", day1.AddDays(1), idx: 2));          // the server's position, looped

        for (int i = 0; i < CrystalRules.AdDropDailyCap; i++) Assert.Equal(CrystalRules.AdDropAmount, Grant(CrystalSource.AdDrop, "", day1));
        Assert.Equal(0, Grant(CrystalSource.AdDrop, "", day1));
        Assert.Equal(0, CrystalRules.DecideGrant(l, "free", "", day1, 0, null, null, -1, out _, out string err));
        Assert.Equal(CrystalErrors.BadGrant, err);

        CrystalRules.PruneClaims(l, day1.AddDays(200));
        Assert.Contains(l.claims, c => c.key == "a:prog:once");
        Assert.DoesNotContain(l.claims, c => c.key.StartsWith("a:daily_login"));
    }

    [Fact]
    public void Crystals_LedgerSpendsOnlyWhatItHas_AndOrdersArePaidOnce()
    {
        var l = new CrystalLedger { balance = 100 };
        Assert.False(CrystalRules.TrySpend(l, 101));
        Assert.Equal(100, l.balance);
        Assert.True(CrystalRules.TrySpend(l, 75));
        Assert.Equal(25, l.balance);
        Assert.False(CrystalRules.TrySpend(l, 0));

        string k = CrystalRules.OrderKey("gp", "token-abc");
        Assert.Equal(43, k.Length);
        Assert.Matches("^gp_[0-9a-f]{40}$", k);
        Assert.Equal(k, CrystalRules.OrderKey("gp", "token-abc"));
        Assert.NotEqual(k, CrystalRules.OrderKey("as", "token-abc"));
        Assert.True(CrystalRules.RecordOrder(l, k));
        Assert.False(CrystalRules.RecordOrder(l, k));
        Assert.Equal(20000, CrystalRules.PackAmount("crystals_tier4"));
        Assert.Equal(0, CrystalRules.PackAmount("ad_free"));

        var back = PveStore.Deserialize<CrystalLedger>(PveStore.Serialize(l));
        Assert.Equal(25, back.balance);
        Assert.Single(back.orders);
    }

    [Fact]
    public void GooglePlayReceipt_AcceptsOnlyASignedMatchingPurchase()
    {
        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        string publicKey = System.Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo());
        string Sign(string data) => System.Convert.ToBase64String(rsa.SignData(System.Text.Encoding.UTF8.GetBytes(data),
            System.Security.Cryptography.HashAlgorithmName.SHA1, System.Security.Cryptography.RSASignaturePadding.Pkcs1));
        string data = "{\"orderId\":\"GPA.1\",\"packageName\":\"com.clemtek.mobileidlebuilder\",\"productId\":\"crystals_tier1\",\"purchaseState\":0,\"purchaseToken\":\"tok\"}";

        Assert.Equal(GooglePlayReceipt.Result.Valid,
            GooglePlayReceipt.Check(data, Sign(data), publicKey, "com.clemtek.mobileidlebuilder", "crystals_tier1", out string token));
        Assert.Equal("tok", token);
        Assert.Equal(GooglePlayReceipt.Result.BadSignature,
            GooglePlayReceipt.Check(data.Replace("GPA.1", "GPA.2"), Sign(data), publicKey, null, "crystals_tier1", out _));
        Assert.Equal(GooglePlayReceipt.Result.WrongProduct,
            GooglePlayReceipt.Check(data, Sign(data), publicKey, null, "crystals_tier4", out _));
        Assert.Equal(GooglePlayReceipt.Result.WrongPackage,
            GooglePlayReceipt.Check(data, Sign(data), publicKey, "com.other.app", "crystals_tier1", out _));
        string pending = data.Replace("\"purchaseState\":0", "\"purchaseState\":1");
        Assert.Equal(GooglePlayReceipt.Result.NotPurchased,
            GooglePlayReceipt.Check(pending, Sign(pending), publicKey, null, "crystals_tier1", out _));
        Assert.Equal(GooglePlayReceipt.Result.Unreadable,
            GooglePlayReceipt.Check("", "", publicKey, null, "crystals_tier1", out _));
    }

    sealed class CapturingLogger : Microsoft.Extensions.Logging.ILogger
    {
        public readonly List<string> Lines = new List<string>();
        public readonly List<IReadOnlyList<KeyValuePair<string, object>>> State = new List<IReadOnlyList<KeyValuePair<string, object>>>();
        public System.IDisposable BeginScope<TState>(TState state) => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel level) => true;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel level, Microsoft.Extensions.Logging.EventId id, TState state,
                                System.Exception ex, System.Func<TState, System.Exception, string> format)
        {
            Lines.Add(format(state, ex));
            if (state is IReadOnlyList<KeyValuePair<string, object>> kv) State.Add(kv);
        }
    }

    [Fact]
    public void CallLog_LogsFunctionPlayerOutcomeAndSummary_AndReturnsTheJson()
    {
        var log = new CapturingLogger();
        string json = CallLog.Done(log, null, new CrystalSpendResponse { error = CrystalErrors.Insufficient, balance = 40, price = 75 }, "CrystalSpend");
        Assert.Contains("\"price\":75", json);
        Assert.Single(log.Lines);
        Assert.StartsWith("CrystalSpend service insufficient", log.Lines[0]);
        Assert.Contains(log.State[0], kv => kv.Key == "Outcome" && (string)kv.Value == "insufficient");
        Assert.Contains(log.State[0], kv => kv.Key == "Function" && (string)kv.Value == "CrystalSpend");

        CallLog.Done(log, null, new PveBoardResponse { week = "2026-11-27", league = "bronze" }, "Board");
        Assert.Equal("Board service ok rows=0 week=2026-11-27 league=bronze", log.Lines[1]);

        Assert.Contains("\"deleted\":true", CallLog.Done(null, null, new PveDeleteResponse { deleted = true }, "DeleteMyData"));   // no logger: still serializes
    }

    sealed class Wrapper { readonly string _j; public Wrapper(string j) => _j = j; public override string ToString() => _j; }

    [Fact]
    public void Parse_ToleratesMissingSections()
    {
        var cfg = PveGameConfig.Parse("{\"game_config\":{}}");
        Assert.Null(cfg.Pve);
        Assert.Empty(cfg.NamePatterns);
    }

    [Fact]
    public void Seasons_EmbedTheBuildsSeasonFiles_AndStateRoundTrips()
    {
        var def = Seasons.Embedded("season_0");
        Assert.NotNull(def);
        Assert.Equal("season_0", def.id);
        Assert.Equal(20, def.tiers.Length);
        Assert.NotEmpty(def.daily);
        Assert.Null(Seasons.Embedded("../season_0"));
        Assert.Null(Seasons.Embedded("nope"));

        var state = new SeasonServerState { id = "season_0", points = 150 };
        state.stages.Add(new SeasonCount { id = "w1_craft", count = 2 });
        state.claimed.Add(1);
        var back = PveStore.Deserialize<SeasonServerState>(PveStore.Serialize(state));
        Assert.Equal(150, back.points);
        Assert.Equal(2, back.stages[0].count);
        Assert.Equal(new[] { 1 }, back.claimed);

        var req = PveStore.Deserialize<SeasonReportRequest>("{\"reports\":[{\"task\":\"w1_craft\",\"day\":\"\",\"stage\":2}]}");
        Assert.Equal("w1_craft", req.reports[0].task);
        Assert.Equal(2, req.reports[0].stage);
    }
    /// <summary>
    /// Every season the Publish Season workflow can write (live-ops/seasons) and every one the build carries passes the
    /// game's own checks, and its id matches the file name (the server stores it as custom item season_&lt;id&gt;).
    /// The workflow runs this test before it writes anything.
    /// </summary>
    [Fact]
    public void LiveOpsSeasons_AllFilesPassTheGamesChecks()
    {
        var dir = new DirectoryInfo(System.AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "live-ops"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var files = new List<string>();
        foreach (var folder in new[] { Path.Combine("live-ops", "seasons"), Path.Combine("Assets", "Resources", "Seasons") })
        {
            var full = Path.Combine(dir.FullName, folder);
            if (Directory.Exists(full)) files.AddRange(Directory.GetFiles(full, "*.json"));
        }
        Assert.NotEmpty(files);
        foreach (var file in files)
        {
            var def = PveStore.Deserialize<SeasonDefinition>(File.ReadAllText(file));
            var errors = SeasonServerRules.Validate(def);
            Assert.True(errors.Count == 0, $"{Path.GetFileName(file)}: {string.Join("; ", errors)}");
            Assert.Equal(Path.GetFileNameWithoutExtension(file), def.id);
            Assert.Matches("^[A-Za-z0-9_-]{1,40}$", def.id);
        }
    }

    /// <summary>The server records a tier a version 1 save paid with no points check, and the budget refuses a typo (#1058).</summary>
    [Fact]
    public void Seasons_RecordSkipsThePointsCheck_AndTheBudgetRefusesATypo()
    {
        var def = Seasons.Embedded("season_0");
        var state = new SeasonServerState { id = def.id, points = 0 };
        Assert.NotNull(SeasonServerRules.Record(def, state, 2, out var error));
        Assert.Null(error);
        Assert.Contains(2, state.claimed);
        Assert.Null(SeasonServerRules.Record(def, state, 2, out error));
        Assert.Equal(SeasonErrors.Claimed, error);

        def.tiers[0].free.crystals = 15000;
        Assert.Contains(SeasonServerRules.Validate(def), e => e.Contains("crystals"));
    }
}
