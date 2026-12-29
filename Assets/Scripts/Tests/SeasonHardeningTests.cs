using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// The season fixes from the nightly audits #1047 and #1058: the reward budget, recording tiers a version 1 save
    /// already paid, the first server sync, the payout, and the entropy floor.
    /// </summary>
    public class SeasonHardeningTests
    {
        static readonly DateTime Now = new DateTime(2027, 1, 6, 12, 0, 0, DateTimeKind.Utc);

        static SeasonDefinition Def() => new SeasonDefinition
        {
            id = "s_test", startUtc = "2027-01-04", days = 14, tierPoints = 100, dailyCount = 1,
            tiers = new[]
            {
                new SeasonTier { tier = 1, free = new SeasonReward { crystals = 25 } },
                new SeasonTier { tier = 2, free = new SeasonReward { entropyMinutes = 30, entropy = 500 } },
                new SeasonTier { tier = 3, free = new SeasonReward { prestigeCurrency = 10 } },
            },
            tasks = new[] { new SeasonTask { id = "w1_craft", trigger = "CraftItem", week = 1, stages = new long[] { 10, 50 }, points = new[] { 100, 100 } } },
            daily = new[] { new SeasonTask { id = "a", trigger = "DeliverItem", stages = new long[] { 5 }, points = new[] { 25 } } },
        };

        sealed class ScriptedTransport : IPveTransport
        {
            public readonly List<string> Calls = new();
            public readonly List<Dictionary<string, object>> Args = new();
            public Func<string, Dictionary<string, object>, string> Reply;
            public Task<string> Call(string function, Dictionary<string, object> args)
            {
                Calls.Add(function); Args.Add(args);
                return Task.FromResult(Reply(function, args));
            }
        }

        IPveTransport _prev;

        [SetUp]
        public void SetUp()
        {
            _prev = PveApi.Transport;
            CrystalWallet.ResetForTests();
        }

        [TearDown]
        public void TearDown()
        {
            PveApi.Transport = _prev;
            CrystalWallet.ResetForTests();
        }

        // ── Budget (#1058 finding 2) ──────────────────────────────────────────

        [Test]
        public void Validate_TheShippedDefinitionIsInsideTheBudget()
        {
            Assert.IsEmpty(SeasonServerRules.Validate(Def()));
        }

        [Test]
        public void Validate_RefusesATierPayingTooManyCrystals()
        {
            var def = Def();
            def.tiers[0].free.crystals = 15000;   // the typo the audit described
            var errors = SeasonServerRules.Validate(def);
            Assert.IsTrue(errors.Exists(e => e.Contains("crystals")), string.Join("; ", errors));
        }

        [Test]
        public void Validate_RefusesAFreeTrackOverTheSeasonCap()
        {
            var def = Def();
            var tiers = new List<SeasonTier>();
            for (int i = 1; i <= 10; i++) tiers.Add(new SeasonTier { tier = i, free = new SeasonReward { crystals = 100 } });   // 1000 in all
            def.tiers = tiers.ToArray();
            var errors = SeasonServerRules.Validate(def);
            Assert.IsTrue(errors.Exists(e => e.StartsWith("free track pays 1000 crystals")), string.Join("; ", errors));
        }

        [Test]
        public void Validate_RefusesNegativeAndHugeEntropy()
        {
            var def = Def();
            def.tiers[1].free.entropyMinutes = 10_000;
            def.tiers[2].free.prestigeCurrency = -1;
            var errors = SeasonServerRules.Validate(def);
            Assert.IsTrue(errors.Exists(e => e.Contains("entropy minutes")), string.Join("; ", errors));
            Assert.IsTrue(errors.Exists(e => e.Contains("negative")), string.Join("; ", errors));
        }

        [Test]
        public void TheBuildsSeasonFile_PassesTheBudget()
        {
            var asset = UnityEngine.Resources.Load<UnityEngine.TextAsset>("Seasons/" + SeasonService.DefaultSeasonId);
            Assert.IsNotNull(asset);
            var def = UnityEngine.JsonUtility.FromJson<SeasonDefinition>(asset.text);
            var errors = SeasonServerRules.Validate(def);
            Assert.IsEmpty(errors, string.Join("; ", errors));
            foreach (var t in def.tiers)
                if (t.free.entropyMinutes > 0) Assert.Greater(t.free.entropy, 0, $"tier {t.tier} has no entropy floor");
        }

        // ── Record (#1058 finding 1, server side) ─────────────────────────────

        [Test]
        public void Record_MarksAPaidTierWithoutThePointsCheck()
        {
            var def = Def();
            var s = new SeasonServerState { id = def.id, points = 0 };
            Assert.IsNull(SeasonServerRules.Claim(def, s, Now, 2, out var claimError));
            Assert.AreEqual(SeasonErrors.NotReached, claimError, "a normal claim still needs the points");

            Assert.IsNotNull(SeasonServerRules.Record(def, s, 2, out var error));
            Assert.IsNull(error);
            CollectionAssert.Contains(s.claimed, 2);

            Assert.IsNull(SeasonServerRules.Record(def, s, 2, out error));
            Assert.AreEqual(SeasonErrors.Claimed, error);
            Assert.IsNull(SeasonServerRules.Record(def, s, 9, out error));
            Assert.AreEqual(SeasonErrors.BadTier, error);
        }

        // ── First sync (#1058 finding 1, client side) ─────────────────────────

        [Test]
        public void FirstSync_RecordRefused_KeepsTheTierPaid()
        {
            var def = Def();
            var state = new SeasonSaveData { id = def.id, points = 300, serverSeeded = false };
            state.claimed.AddRange(new[] { 1, 2 });
            var t = new ScriptedTransport
            {
                Reply = (fn, args) => fn == "SeasonClaim"
                    ? "{\"error\":\"not_reached\",\"seasonId\":\"s_test\",\"points\":100,\"claimed\":[]}"
                    : "{\"seasonId\":\"s_test\",\"points\":100,\"claimed\":[]}",
            };
            PveApi.Transport = t;

            var outcome = SeasonService.SyncState(state, def, Now).GetAwaiter().GetResult();

            Assert.IsTrue(outcome.ok, outcome.error);
            Assert.IsTrue(state.serverSeeded);
            CollectionAssert.IsSubsetOf(new[] { 1, 2 }, state.claimed, "paid tiers stay claimed");
            Assert.IsFalse(SeasonRules.CanClaim(def, state, 1));
            Assert.AreEqual(2, t.Calls.FindAll(c => c == "SeasonClaim").Count, "each paid tier is recorded once");
            foreach (var a in t.Args) if (a.ContainsKey("record")) Assert.AreEqual(true, a["record"]);

            // A later sync with the same server answer keeps them too.
            SeasonService.SyncState(state, def, Now).GetAwaiter().GetResult();
            CollectionAssert.IsSubsetOf(new[] { 1, 2 }, state.claimed);
        }

        [Test]
        public void FirstSync_NetworkFailure_SendsNothingTwiceAndStaysUnseeded()
        {
            var def = Def();
            var state = new SeasonSaveData { id = def.id };
            state.stagesDone.Add(new SeasonCount { id = "w1_craft", count = 1 });
            state.claimed.Add(1);
            PveApi.Transport = new ScriptedTransport { Reply = (fn, args) => null };

            var outcome = SeasonService.SyncState(state, def, Now).GetAwaiter().GetResult();

            Assert.IsFalse(outcome.ok);
            Assert.IsFalse(state.serverSeeded);
            CollectionAssert.Contains(state.paidBeforeServer, 1);
            CollectionAssert.Contains(state.claimed, 1);
        }

        [Test]
        public void Seed_ReportsChapterStagesAndTodaysDailies()
        {
            var state = new SeasonSaveData { id = "s_test" };
            state.stagesDone.Add(new SeasonCount { id = "w1_craft", count = 2 });
            state.stagesDone.Add(new SeasonCount { id = SeasonRules.DailyPrefix + "a", count = 1 });

            SeasonService.Seed(state, Now);

            Assert.AreEqual(2, state.pendingReports.Count);
            var chapter = state.pendingReports.Find(r => r.task == "w1_craft");
            var daily = state.pendingReports.Find(r => r.task == "a");
            Assert.AreEqual(2, chapter.stage);
            Assert.AreEqual("", chapter.day);
            Assert.AreEqual(SeasonRules.DayKey(Now), daily.day);
        }

        [Test]
        public void Apply_TakesTheServerState_ButKeepsTiersPaidBeforeTheServer()
        {
            var state = new SeasonSaveData { id = "s_test", points = 300 };
            state.claimed.AddRange(new[] { 1, 2 });
            state.paidBeforeServer.Add(2);
            SeasonService.Apply(state, new SeasonServerResponse { points = 150, band = 1, claimed = new List<int> { 1 } });
            Assert.AreEqual(150, state.points);
            Assert.AreEqual(1, state.band);
            CollectionAssert.AreEquivalent(new[] { 1, 2 }, state.claimed);
        }

        [Test]
        public void PrepareForANewSeason_ForgetsTheOldPaidTiers()
        {
            var def = Def();
            var state = new SeasonSaveData { id = "an_old_season" };
            state.paidBeforeServer.Add(3);
            SeasonRules.Prepare(state, def, Now);
            Assert.IsEmpty(state.paidBeforeServer);
        }

        // ── Payout (#1058 finding 1) ──────────────────────────────────────────

        [Test]
        public void Pay_CrystalsPaidByTheServer_AreNotCreditedLocally()
        {
            CrystalWallet.EnabledOverrideForTests = false;
            var save = new SaveData { paidCurrency = 10 };
            CrystalWallet.SaveOverrideForTests = save;
            SeasonService.Pay(save, new SeasonReward { crystals = 50 }, "s_test:1", crystalsPaid: true);
            Assert.AreEqual(10, save.paidCurrency);
        }

        [Test]
        public void Pay_LocalClaim_CreditsTheCrystals()
        {
            CrystalWallet.EnabledOverrideForTests = false;
            var save = new SaveData { paidCurrency = 10 };
            CrystalWallet.SaveOverrideForTests = save;
            SeasonService.Pay(save, new SeasonReward { crystals = 50 }, "s_test:1", crystalsPaid: false);
            Assert.AreEqual(60, save.paidCurrency);
        }

        // ── Entropy floor (#1047 finding 1) ───────────────────────────────────

        [Test]
        public void EntropyFor_NoProduction_PaysTheFloor()
        {
            var save = new SaveData();   // a fresh run: no snapshot chains
            Assert.AreEqual(500, SeasonService.EntropyFor(new SeasonReward { entropyMinutes = 30, entropy = 500 }, save));
            Assert.AreEqual(0, SeasonService.EntropyFor(new SeasonReward { crystals = 5 }, save));
            Assert.AreEqual(0, SeasonService.EntropyFor(null, save));
        }

        [Test]
        public void SeasonAndCalendar_PriceEntropyTheSameWay()
        {
            var save = new SaveData();
            var season = new SeasonReward { entropyMinutes = 60, entropy = 1000 };
            var login = new DailyRewardEntry { entropyMinutes = 60, entropy = 1000 };
            Assert.AreEqual(DailyEventService.EntropyFor(login, save), SeasonService.EntropyFor(season, save));
        }
    }
}
