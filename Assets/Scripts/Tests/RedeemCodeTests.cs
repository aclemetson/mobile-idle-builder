using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Redeem codes (#569): the client applies a reward once per save, words every answer, keeps guests out and never
    /// sends a malformed code. The server rules (once per account, caps, dates, rate limit) are tested in
    /// CloudCode/PveModule/PveModule.Tests/RedeemCodesTests.cs.
    /// </summary>
    public class RedeemCodeTests
    {
        IPveTransport _prevTransport;

        [SetUp] public void SetUp() { AccountSuspension.ResetForTests(); _prevTransport = PveApi.Transport; }
        [TearDown] public void TearDown() { AccountSuspension.ResetForTests(); PveApi.Transport = _prevTransport; }

        static RedeemCodeResponse Ok(long crystals = 50, bool serverPaid = false, params string[] cosmetics) => new RedeemCodeResponse
        {
            result = RedeemResult.Ok, codeId = "DISCORD2026", rewardCrystals = crystals, serverPaidCrystals = serverPaid,
            cosmetics = new List<string>(cosmetics),
        };

        [Test]
        public void Apply_AddsTheRewardOnce()
        {
            var save = new SaveData { paidCurrency = 10 };
            Assert.IsTrue(RedeemCodeService.Apply(save, Ok(50, false, "color_gold")));
            Assert.AreEqual(60, save.paidCurrency);
            CollectionAssert.Contains(save.pveCosmetics, "color_gold");
            CollectionAssert.Contains(save.redeemedCodes, "DISCORD2026");

            // A replayed answer (double tap, lost response) grants nothing more.
            var replay = Ok(50, false, "color_gold");
            replay.result = RedeemResult.AlreadyUsed;
            Assert.IsFalse(RedeemCodeService.Apply(save, replay));
            Assert.AreEqual(60, save.paidCurrency);
            Assert.AreEqual(1, save.pveCosmetics.FindAll(c => c == "color_gold").Count);
        }

        [Test]
        public void Apply_AlreadyUsed_StillGrants_WhenThisSaveNeverGotIt()
        {
            // The first answer was lost (app closed mid-call): the server says AlreadyUsed, this save has nothing yet.
            var save = new SaveData();
            var r = Ok(25);
            r.result = RedeemResult.AlreadyUsed;
            Assert.IsTrue(RedeemCodeService.Apply(save, r));
            Assert.AreEqual(25, save.paidCurrency);
        }

        [Test]
        public void Apply_ServerPaidCrystals_AreNotAddedToTheSave()
        {
            var save = new SaveData { paidCurrency = 10 };
            Assert.IsTrue(RedeemCodeService.Apply(save, Ok(50, serverPaid: true)));
            Assert.AreEqual(10, save.paidCurrency, "economy on: the ledger holds them; the cache moves via ApplyServerBalance");
        }

        [Test]
        public void Apply_Refusals_AndUnknownCosmetics_ChangeNothing()
        {
            var save = new SaveData();
            foreach (var res in new[] { RedeemResult.Expired, RedeemResult.UsedUp, RedeemResult.Invalid,
                                        RedeemResult.SignInRequired, RedeemResult.RateLimited, RedeemResult.RewardClaimed, null })
            {
                var r = Ok();
                r.result = res;
                Assert.IsFalse(RedeemCodeService.Apply(save, r), res ?? "network");
            }
            Assert.AreEqual(0, save.paidCurrency);
            Assert.AreEqual(0, save.redeemedCodes.Count);

            Assert.IsTrue(RedeemCodeService.Apply(save, Ok(0, false, "not_a_cosmetic", "title_idle_physicist")));
            CollectionAssert.AreEqual(new[] { "title_idle_physicist" }, save.pveCosmetics);
        }

        [Test]
        public void Message_HasALineForEveryAnswer()
        {
            StringAssert.Contains("50", RedeemCodeService.Message(Ok(50)));
            StringAssert.Contains("Gold", RedeemCodeService.Message(Ok(0, false, "color_gold")));
            var used = Ok();
            used.result = RedeemResult.AlreadyUsed;
            StringAssert.Contains("already", RedeemCodeService.Message(used));
            StringAssert.Contains("50", RedeemCodeService.Message(used, granted: true));

            var seen = new HashSet<string>();
            foreach (var res in new[] { RedeemResult.Expired, RedeemResult.UsedUp, RedeemResult.Invalid,
                                        RedeemResult.SignInRequired, RedeemResult.RateLimited, RedeemResult.RewardClaimed })
                Assert.IsTrue(seen.Add(RedeemCodeService.Message(new RedeemCodeResponse { result = res })), res);
            StringAssert.Contains("server", RedeemCodeService.Message(new RedeemCodeResponse { error = "network:offline" }));
            StringAssert.Contains("suspended", RedeemCodeService.Message(new RedeemCodeResponse { error = PveErrors.Suspended }));
        }

        [Test]
        public void OnlySignedInAccounts_CanRedeem()
        {
            Assert.IsFalse(RedeemCodeService.CanRedeem(CloudAccountKind.Guest));
            Assert.IsFalse(RedeemCodeService.CanRedeem(CloudAccountKind.None));
            Assert.IsTrue(RedeemCodeService.CanRedeem(CloudAccountKind.Google));
            Assert.IsTrue(RedeemCodeService.CanRedeem(CloudAccountKind.Apple));
        }

        [Test]
        public void MalformedCode_NeverLeavesTheDevice()
        {
            var fake = new FakeTransport();
            PveApi.Transport = fake;
            string line = RedeemCodeService.RedeemAsync("a!").GetAwaiter().GetResult();
            Assert.AreEqual(0, fake.Calls.Count);
            Assert.AreEqual(RedeemCodeService.Message(new RedeemCodeResponse { result = RedeemResult.Invalid }), line);
        }

        [Test]
        public void Redeem_SendsTheNormalizedCode_AndTheEconomyFlag()
        {
            var fake = new FakeTransport { Reply = "{\"result\":\"Expired\",\"error\":\"Expired\"}" };
            PveApi.Transport = fake;
            string line = RedeemCodeService.RedeemAsync(" discord-2026 ").GetAwaiter().GetResult();
            Assert.AreEqual(1, fake.Calls.Count);
            Assert.AreEqual("RedeemCode", fake.Calls[0].function);
            Assert.AreEqual("DISCORD2026", fake.Calls[0].args["code"]);
            Assert.IsTrue(fake.Calls[0].args.ContainsKey("economy"));
            Assert.AreEqual(RedeemCodeService.Message(new RedeemCodeResponse { result = RedeemResult.Expired }), line);
            Assert.IsFalse(RedeemCodeService.Busy);
            Assert.IsFalse(RedeemCodeService.LastSucceeded);
        }

        sealed class FakeTransport : IPveTransport
        {
            public string Reply = "{}";
            public readonly List<(string function, Dictionary<string, object> args)> Calls = new();
            public Task<string> Call(string function, Dictionary<string, object> args)
            {
                Calls.Add((function, args));
                return Task.FromResult(Reply);
            }
        }
    }
}
