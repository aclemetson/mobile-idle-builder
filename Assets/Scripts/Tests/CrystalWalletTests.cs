using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    /// <summary>Crystals on UGS Economy, phase 1: the wallet read, the one-time migration request, the kill-switch.</summary>
    public class CrystalWalletTests
    {
        sealed class FakeTransport : IPveTransport
        {
            public string Reply;
            public string LastFunction;
            public Dictionary<string, object> LastArgs;
            public int Calls;
            public Task<string> Call(string function, Dictionary<string, object> args)
            {
                Calls++; LastFunction = function; LastArgs = args;
                return Task.FromResult(Reply);
            }
        }

        IPveTransport _prev;
        FakeTransport _fake;

        [SetUp]
        public void SetUp()
        {
            CrystalWallet.ResetForTests();
            AccountSuspension.ResetForTests();
            _prev = PveApi.Transport;
            PveApi.Transport = _fake = new FakeTransport();
        }

        [TearDown]
        public void TearDown()
        {
            CrystalWallet.ResetForTests();
            PveApi.Transport = _prev;
        }

        static SaveData NewSave(long crystals)
        {
            var save = new SaveData { paidCurrency = crystals };
            CrystalWallet.SaveOverrideForTests = save;
            return save;
        }

        [Test]
        public void Off_DoesNothing()
        {
            CrystalWallet.EnabledOverrideForTests = false;
            Assert.IsFalse(CrystalWallet.RefreshAsync().GetAwaiter().GetResult());
            Assert.AreEqual(0, _fake.Calls);
        }

        [Test]
        public void Refresh_SendsTheSaveBalanceForMigration_AndCachesTheServerBalance()
        {
            CrystalWallet.EnabledOverrideForTests = true;
            var save = NewSave(1500);
            _fake.Reply = "{\"balance\":1700,\"migrated\":true,\"migratedAmount\":1500}";
            int changed = 0;
            void OnChanged() => changed++;
            CrystalWallet.BalanceChanged += OnChanged;
            try
            {
                Assert.IsTrue(CrystalWallet.RefreshAsync().GetAwaiter().GetResult());
            }
            finally { CrystalWallet.BalanceChanged -= OnChanged; }

            Assert.AreEqual("CrystalWallet", _fake.LastFunction);
            Assert.AreEqual(1500L, _fake.LastArgs["localBalance"]);
            Assert.AreEqual(1700, save.paidCurrency, "the server balance replaces the cached one");
            Assert.IsTrue(CrystalWallet.HasServerBalance);
            Assert.AreEqual(1, changed);
        }

        [Test]
        public void Error_KeepsTheCachedBalance()
        {
            CrystalWallet.EnabledOverrideForTests = true;
            var save = NewSave(42);
            _fake.Reply = "{\"error\":\"economy_config\"}";
            Assert.IsFalse(CrystalWallet.RefreshAsync().GetAwaiter().GetResult());
            Assert.AreEqual(42, save.paidCurrency);
            Assert.IsFalse(CrystalWallet.HasServerBalance);
        }

        [Test]
        public void Suspended_SendsNothing()
        {
            CrystalWallet.EnabledOverrideForTests = true;
            NewSave(10);
            AccountSuspension.MarkSuspended();
            try
            {
                Assert.IsFalse(CrystalWallet.RefreshAsync().GetAwaiter().GetResult());
                Assert.AreEqual(0, _fake.Calls);
            }
            finally { AccountSuspension.ResetForTests(); }
        }

        // ── Phase 2: spends ─────────────────────────────────────────────────

        [Test]
        public void Charge_AppliesLocallyAfterTheServer_AndEndsOnTheServerBalance()
        {
            CrystalWallet.EnabledOverrideForTests = true;
            var save = NewSave(1000);
            _fake.Reply = "{\"balance\":925,\"price\":75}";
            long seenPrice = 0;
            bool ok = CrystalWallet.ChargeThenApply(CrystalSku.SpeedUp, 0, 0, price =>
            {
                seenPrice = price;
                Assert.AreEqual(1000, save.paidCurrency, "the local purchase sees balance + price");
                save.paidCurrency -= price;   // what the existing local purchase does
                return true;
            }).GetAwaiter().GetResult();

            Assert.IsTrue(ok);
            Assert.AreEqual(75, seenPrice);
            Assert.AreEqual(925, save.paidCurrency);
            Assert.AreEqual("CrystalSpend", _fake.LastFunction);
            Assert.AreEqual(CrystalSku.SpeedUp, _fake.LastArgs["sku"]);
            Assert.IsFalse(CrystalWallet.Busy);
        }

        [Test]
        public void Charge_Refused_AppliesNothing_UpdatesTheCache_AndSaysWhy()
        {
            CrystalWallet.EnabledOverrideForTests = true;
            var save = NewSave(500);
            _fake.Reply = "{\"error\":\"insufficient\",\"balance\":40,\"price\":75}";
            string notice = null;
            void OnNotice(string m) => notice = m;
            CrystalWallet.Notice += OnNotice;
            bool applied = false;
            try
            {
                bool ok = CrystalWallet.ChargeThenApply(CrystalSku.SpeedUp, 0, 0, _ => applied = true).GetAwaiter().GetResult();
                Assert.IsFalse(ok);
            }
            finally { CrystalWallet.Notice -= OnNotice; }
            Assert.IsFalse(applied);
            Assert.AreEqual(40, save.paidCurrency, "the cache follows the server's real balance");
            Assert.AreEqual("Not enough crystals.", notice);
        }

        [Test]
        public void Charge_NetworkFailure_ChangesNothing()
        {
            CrystalWallet.EnabledOverrideForTests = true;
            var save = NewSave(500);
            PveApi.Transport = new ThrowingTransport();
            bool applied = false;
            Assert.IsFalse(CrystalWallet.ChargeThenApply(CrystalSku.SpeedUp, 0, 0, _ => applied = true).GetAwaiter().GetResult());
            Assert.IsFalse(applied);
            Assert.AreEqual(500, save.paidCurrency);
        }

        sealed class ThrowingTransport : IPveTransport
        {
            public Task<string> Call(string function, Dictionary<string, object> args) =>
                Task.FromException<string>(new System.Exception("offline"));
        }

        [Test]
        public void CanSpend_NeedsTheServerBalance_AConnection_AndNoBan()
        {
            CrystalWallet.EnabledOverrideForTests = true;
            NewSave(100);
            Assert.IsFalse(CrystalWallet.CanSpend, "balance not read yet");
            _fake.Reply = "{\"balance\":100,\"migrated\":true}";
            CrystalWallet.RefreshAsync().GetAwaiter().GetResult();
            Assert.IsTrue(CrystalWallet.CanSpend);
            CrystalWallet.IsOnlineCheck = () => false;
            Assert.IsFalse(CrystalWallet.CanSpend, "offline");
            CrystalWallet.IsOnlineCheck = () => true;
            AccountSuspension.MarkSuspended();
            try { Assert.IsFalse(CrystalWallet.CanSpend, "suspended"); }
            finally { AccountSuspension.ResetForTests(); }
        }

        [Test]
        public void Prices_MatchTheShopTables()
        {
            Assert.AreEqual(PremiumShopCalculator.SpeedUpTiers[1].CrystalCost, CrystalRules.Price(CrystalSku.SpeedUp, 1));
            Assert.AreEqual(PremiumShopCalculator.TimeWarpTiers[2].CrystalCost, CrystalRules.Price(CrystalSku.TimeWarp, 2));
            Assert.AreEqual(-1, CrystalRules.Price(CrystalSku.Entropy, 9));
            Assert.AreEqual(PremiumShopCalculator.CalcResearchSkipCost(90), CrystalRules.Price(CrystalSku.ResearchSkip, 0, 90));
        }

        // ── Phase 3: grants ─────────────────────────────────────────────────

        sealed class ScriptedTransport : IPveTransport
        {
            public readonly List<string> Calls = new();
            public readonly List<Dictionary<string, object>> Args = new();
            public System.Func<string, Dictionary<string, object>, string> Reply;
            public Task<string> Call(string function, Dictionary<string, object> args)
            {
                Calls.Add(function); Args.Add(args);
                return Task.FromResult(Reply(function, args));
            }
        }

        [Test]
        public void Credit_Off_AddsToTheSaveOnly()
        {
            CrystalWallet.EnabledOverrideForTests = false;
            var save = NewSave(10);
            CrystalWallet.Credit(save, CrystalSource.Achievement, "daily_login", 2);
            Assert.AreEqual(12, save.paidCurrency);
            Assert.IsEmpty(save.pendingCrystalGrants);
            Assert.AreEqual(0, _fake.Calls);
        }

        [Test]
        public void Credit_BeforeTheFirstRefresh_IsShownAndQueued_ThenMigrationExcludesIt_ThenItIsPaid()
        {
            CrystalWallet.EnabledOverrideForTests = true;
            var save = NewSave(100);
            var t = new ScriptedTransport
            {
                Reply = (fn, args) => fn == "CrystalWallet"
                    ? "{\"balance\":100,\"migrated\":true,\"migratedAmount\":100}"
                    : "{\"balance\":105,\"amount\":5}",
            };
            PveApi.Transport = t;

            CrystalWallet.Credit(save, CrystalSource.Cyclotron, "", 5);
            Assert.AreEqual(105, save.paidCurrency, "shown at once");
            Assert.AreEqual(1, save.pendingCrystalGrants.Count);
            Assert.IsEmpty(t.Calls, "nothing is sent before the migration");

            Assert.IsTrue(CrystalWallet.RefreshAsync().GetAwaiter().GetResult());
            CollectionAssert.AreEqual(new[] { "CrystalWallet", "CrystalGrant" }, t.Calls);
            Assert.AreEqual(100L, t.Args[0]["localBalance"], "the migration carries the save's own balance, not the queued grant");
            Assert.AreEqual(CrystalSource.Cyclotron, t.Args[1]["source"]);
            Assert.IsEmpty(save.pendingCrystalGrants);
            Assert.AreEqual(105, save.paidCurrency);
        }

        [Test]
        public void Credit_RefusedByTheServer_LeavesTheQueue_AndTheCacheFollowsTheServer()
        {
            CrystalWallet.EnabledOverrideForTests = true;
            var save = NewSave(50);
            PveApi.Transport = new ScriptedTransport
            {
                Reply = (fn, args) => fn == "CrystalWallet" ? "{\"balance\":50,\"migrated\":true}" : "{\"balance\":50,\"duplicate\":true}",
            };
            CrystalWallet.RefreshAsync().GetAwaiter().GetResult();

            CrystalWallet.Credit(save, CrystalSource.AdDrop, "", 25);
            CrystalWallet.FlushGrantsAsync().GetAwaiter().GetResult();
            Assert.IsEmpty(save.pendingCrystalGrants);
            Assert.AreEqual(50, save.paidCurrency, "the cap was reached: the optimistic 25 goes away");
        }

        [Test]
        public void Credit_Offline_StaysQueued_AndStaysShown()
        {
            CrystalWallet.EnabledOverrideForTests = true;
            var save = NewSave(0);
            bool online = true;
            PveApi.Transport = new ScriptedTransport
            {
                Reply = (fn, args) => fn == "CrystalWallet" ? "{\"balance\":0,\"migrated\":true}" : (online ? "{}" : null),
            };
            CrystalWallet.RefreshAsync().GetAwaiter().GetResult();
            online = false;   // an empty reply is a network error
            CrystalWallet.Credit(save, CrystalSource.Login, "", 10, loginIndex: 3);
            CrystalWallet.FlushGrantsAsync().GetAwaiter().GetResult();
            Assert.AreEqual(1, save.pendingCrystalGrants.Count);
            Assert.AreEqual(3, save.pendingCrystalGrants[0].loginIndex);
            Assert.AreEqual(10, save.paidCurrency);
        }

        [Test]
        public void ServerGrantAmounts_MatchTheGame()
        {
            Assert.AreEqual(CyclotronProgress.BonusCrystals, CrystalRules.CyclotronAmount);
            Assert.AreEqual(AdRewardCalculator.Def(AdPlacement.Crystals).CrystalAmount, CrystalRules.AdDropAmount);
            Assert.AreEqual(AdRewardCalculator.Def(AdPlacement.Crystals).DailyCap, CrystalRules.AdDropDailyCap);
            Assert.AreEqual(AdRewardCalculator.Def(AdPlacement.EntropySurge).CrystalAmount, CrystalRules.AdSurgeAmount);
        }

        // ── Phase 4: purchases ──────────────────────────────────────────────

        const string GoogleReceipt =
            "{\"Store\":\"GooglePlay\",\"TransactionID\":\"GPA.1\",\"Payload\":\"{\\\"json\\\":\\\"{\\\\\\\"orderId\\\\\\\":\\\\\\\"GPA.1\\\\\\\"}\\\",\\\"signature\\\":\\\"c2ln\\\"}\"}";
        const string AppleReceipt = "{\"Store\":\"AppleAppStore\",\"TransactionID\":\"1000\",\"Payload\":\"TUlJ\"}";
        const string FakeReceipt  = "{\"Store\":\"fake\",\"TransactionID\":\"x\",\"Payload\":\"ThisIsFakeReceiptData\"}";

        [Test]
        public void Receipt_ParsesGoogleAndApple_AndTheFakeStoreIsNotRedeemable()
        {
            var g = CrystalReceipt.Parse(GoogleReceipt);
            Assert.AreEqual("GooglePlay", g.Store);
            Assert.AreEqual("{\"orderId\":\"GPA.1\"}", g.PurchaseData);
            Assert.AreEqual("c2ln", g.Signature);
            Assert.IsTrue(g.Redeemable);

            var a = CrystalReceipt.Parse(AppleReceipt);
            Assert.AreEqual("TUlJ", a.AppleReceipt);
            Assert.IsTrue(a.Redeemable);

            Assert.IsFalse(CrystalReceipt.Parse(FakeReceipt).Redeemable);
            Assert.IsFalse(CrystalReceipt.Parse("not json").Redeemable);
            Assert.IsFalse(CrystalReceipt.Parse(null).Redeemable);
        }

        [Test]
        public void Redeem_ReadsTheBalanceFirst_ThenSendsTheReceipt_AndAppliesThePaidBalance()
        {
            CrystalWallet.EnabledOverrideForTests = true;
            var save = NewSave(100);
            var t = new ScriptedTransport
            {
                Reply = (fn, args) => fn == "CrystalWallet"
                    ? "{\"balance\":100,\"migrated\":true}"
                    : "{\"outcome\":\"paid\",\"status\":\"VALID\",\"balance\":700}",
            };
            PveApi.Transport = t;

            string outcome = CrystalWallet.RedeemAsync("crystals_tier1", GoogleReceipt, 0.99m, "USD").GetAwaiter().GetResult();

            Assert.AreEqual(CrystalRedeemOutcome.Paid, outcome);
            CollectionAssert.AreEqual(new[] { "CrystalWallet", "CrystalRedeem" }, t.Calls, "the migration runs before a pack is credited");
            Assert.AreEqual("GooglePlay", t.Args[1]["store"]);
            Assert.AreEqual("c2ln", t.Args[1]["signature"]);
            Assert.AreEqual(99, t.Args[1]["localCost"]);
            Assert.AreEqual(700, save.paidCurrency);
        }

        [Test]
        public void Redeem_AnErrorOrUnclearAnswer_KeepsThePurchasePending()
        {
            CrystalWallet.EnabledOverrideForTests = true;
            var save = NewSave(100);
            PveApi.Transport = new ScriptedTransport
            {
                Reply = (fn, args) => fn == "CrystalWallet" ? "{\"balance\":100,\"migrated\":true}" : null,   // network error
            };
            Assert.AreEqual(CrystalRedeemOutcome.Retry,
                CrystalWallet.RedeemAsync("crystals_tier1", GoogleReceipt, 0.99m, "USD").GetAwaiter().GetResult());
            Assert.AreEqual(100, save.paidCurrency);

            Assert.AreEqual(CrystalRedeemOutcome.Invalid,
                CrystalWallet.RedeemAsync("crystals_tier1", FakeReceipt, 0.99m, "USD").GetAwaiter().GetResult(),
                "a receipt the server can't check is confirmed without crystals");
        }

        [Test]
        public void Redeem_Offline_BeforeTheFirstBalanceRead_IsRetriedLater()
        {
            CrystalWallet.EnabledOverrideForTests = true;
            NewSave(100);
            PveApi.Transport = new ScriptedTransport { Reply = (fn, args) => null };
            Assert.AreEqual(CrystalRedeemOutcome.Retry,
                CrystalWallet.RedeemAsync("crystals_tier1", GoogleReceipt, 0.99m, "USD").GetAwaiter().GetResult());
        }

        [Test]
        public void MigrationAmount_IsCapped()
        {
            Assert.AreEqual(0, CrystalRules.MigrationAmount(-1));
            Assert.AreEqual(600, CrystalRules.MigrationAmount(600));
            Assert.AreEqual(CrystalRules.MigrationCap, CrystalRules.MigrationAmount(CrystalRules.MigrationCap + 1));
        }
    }
}
