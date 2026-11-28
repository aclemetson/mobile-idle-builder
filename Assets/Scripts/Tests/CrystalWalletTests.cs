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

        [Test]
        public void MigrationAmount_IsCapped()
        {
            Assert.AreEqual(0, CrystalRules.MigrationAmount(-1));
            Assert.AreEqual(600, CrystalRules.MigrationAmount(600));
            Assert.AreEqual(CrystalRules.MigrationCap, CrystalRules.MigrationAmount(CrystalRules.MigrationCap + 1));
        }
    }
}
