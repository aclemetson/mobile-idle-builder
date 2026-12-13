using System;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// The simulated ad countdown and its card (<c>ads.mode = simulated</c>), and the simulated store's monthly test
    /// budget (<c>iap.mode = simulated_budget</c>).
    /// </summary>
    [TestFixture]
    public class SimulatedModesTests
    {
        static readonly DateTime Now = new DateTime(2027, 1, 20, 12, 0, 0, DateTimeKind.Utc);

        GameObject _go;

        [TearDown]
        public void TearDown()
        {
            if (_go != null) UnityEngine.Object.DestroyImmediate(_go);
            SimulatedAdProvider.Presenter = null;
            AudioListener.pause = false;
        }

        // ── Countdown ──────────────────────────────────────────────────────────

        static void Run(Action<float> tick, float seconds)
        {
            for (float t = 0; t < seconds; t += 0.125f) tick(0.125f);
        }

        [Test]
        public void Timer_CountsDownToFinished()
        {
            var t = new SimulatedAdTimer(30);
            Assert.AreEqual(30, t.SecondsLeft);
            Run(t.Tick, 29.5f);
            Assert.IsFalse(t.Finished);
            Assert.AreEqual(1, t.SecondsLeft, "never shows 0 before the reward is ready");
            Run(t.Tick, 0.5f);
            Assert.IsTrue(t.Finished);
            Assert.AreEqual(0, t.SecondsLeft);
            Assert.AreEqual(1f, t.Progress);
        }

        [Test]
        public void Timer_WaitsWhilePaused_AndWhileTheAppWasAway()
        {
            var t = new SimulatedAdTimer(10) { Paused = true };
            Run(t.Tick, 20f);
            Assert.AreEqual(10, t.SecondsLeft);
            t.Paused = false;
            t.Tick(600f);   // the first frame back from the background
            Assert.AreEqual(10, t.SecondsLeft, "time spent in another app must not finish the ad");
        }

        [TestCase(0, 5)]
        [TestCase(30, 30)]
        [TestCase(9999, 120)]
        public void AdLength_IsClamped(int set, int expected) =>
            Assert.AreEqual(expected, FeatureFlags.ClampAdSeconds(set));

        // ── Card ───────────────────────────────────────────────────────────────

        SimulatedAdOverlayController NewCard(out VisualElement root)
        {
            root = new VisualElement();
            var card = new VisualElement { name = "simulated-ad-modal" };
            root.Add(card);
            foreach (var n in new[] { "fill", "ask" }) card.Add(new VisualElement { name = "simulated-ad__" + n });
            foreach (var n in new[] { "count", "message" }) card.Add(new Label { name = "simulated-ad__" + n });
            foreach (var n in new[] { "close", "keep", "leave" }) card.Add(new Button { name = "simulated-ad__" + n });
            _go = new GameObject("SimulatedAd");
            var c = _go.AddComponent<SimulatedAdOverlayController>();
            c.Init(root);
            return c;
        }

        [Test]
        public void Card_WatchedToTheEnd_PaysOnce()
        {
            var card = NewCard(out _);
            int calls = 0; bool earned = false;
            new SimulatedAdProvider(5).ShowRewarded(e => { calls++; earned = e; });
            Assert.IsTrue(card.IsOpen);
            Assert.IsTrue(AudioListener.pause, "game audio stops under an ad");

            Run(card.Tick, 5f);
            Assert.AreEqual(0, calls, "the reward is collected by closing the ad");
            card.RequestClose();
            card.RequestClose();

            Assert.AreEqual(1, calls);
            Assert.IsTrue(earned);
            Assert.IsFalse(card.IsOpen);
            Assert.IsFalse(AudioListener.pause);
        }

        [Test]
        public void Card_ClosingEarly_AsksFirst_AndHoldsTheCountdown()
        {
            var card = NewCard(out var root);
            bool? earned = null;
            new SimulatedAdProvider(5).ShowRewarded(e => earned = e);

            card.RequestClose();
            Assert.IsNull(earned, "closing early asks first");
            Run(card.Tick, 10f);
            Assert.AreEqual("5", root.Q<Label>("simulated-ad__count").text, "the countdown waits while it asks");

            card.KeepWatching();
            Run(card.Tick, 1f);
            Assert.AreEqual("4", root.Q<Label>("simulated-ad__count").text);

            card.RequestClose();
            card.Leave();
            Assert.AreEqual(false, earned, "leaving early costs the reward");
        }

        [Test]
        public void NoCard_IsNotReady_AndPaysNothing()
        {
            var p = new SimulatedAdProvider(5);
            Assert.IsFalse(p.IsRewardedReady);
            bool? earned = null;
            p.ShowRewarded(e => earned = e);
            Assert.AreEqual(false, earned);
        }

        // ── Test budget ────────────────────────────────────────────────────────

        [Test]
        public void EveryProductHasAPrice()
        {
            Assert.AreEqual(999, SimulatedStore.PriceCents(AdFree.ProductId));
            Assert.AreEqual(99,  SimulatedStore.PriceCents("crystals_tier1"));
            foreach (var t in PremiumShopCalculator.CrystalPackTiers)
                Assert.Greater(SimulatedStore.PriceCents(t.ProductId), 0, t.ProductId);
            Assert.AreEqual(0, SimulatedStore.PriceCents("unknown"));
        }

        [Test]
        public void Budget_RefusesWhatItCannotCover_AndUnlimitedNeverDoes()
        {
            var save = new SaveData();
            SimulatedStore.Record(save, AdFree.ProductId, 0, Now);
            SimulatedStore.Record(save, "crystals_tier3", 7500, Now);   // $19.98 of $20

            Assert.AreEqual(2, SimulatedStore.LeftThisMonth(save, 20, Now));
            Assert.IsFalse(SimulatedStore.CanAfford(save, IapMode.SimulatedBudget, 99, 20, Now));
            Assert.IsTrue (SimulatedStore.CanAfford(save, IapMode.SimulatedBudget, 2, 20, Now), "spending the last cent is fine");
            Assert.IsTrue (SimulatedStore.CanAfford(save, IapMode.Simulated, 1999, 20, Now));
            Assert.AreEqual(0, SimulatedStore.LeftThisMonth(save, 5, Now), "a lowered budget never shows a negative amount");
        }

        [Test]
        public void Budget_RefillsOnTheFirstOfTheUtcMonth()
        {
            var save = new SaveData();
            SimulatedStore.Record(save, "crystals_tier4", 20000, new DateTime(2027, 1, 31, 23, 59, 59, DateTimeKind.Utc));
            Assert.AreEqual(1,    SimulatedStore.LeftThisMonth(save, 20, new DateTime(2027, 1, 31, 23, 59, 59, DateTimeKind.Utc)));
            Assert.AreEqual(2000, SimulatedStore.LeftThisMonth(save, 20, new DateTime(2027, 2, 1, 0, 0, 0, DateTimeKind.Utc)));
            Assert.AreEqual(2000, SimulatedStore.LeftThisMonth(save, 20, new DateTime(2028, 1, 31, 0, 0, 0, DateTimeKind.Utc)));
            Assert.AreEqual(new DateTime(2028, 1, 1), SimulatedStore.ResetsOn(new DateTime(2027, 12, 5, 0, 0, 0, DateTimeKind.Utc)));
        }

        [Test]
        public void Purchases_SurviveTheSaveFile()
        {
            var save = new SaveData();
            SimulatedStore.Record(save, "crystals_tier1", 600, Now);
            var back = JsonUtility.FromJson<SaveData>(JsonUtility.ToJson(save));
            Assert.AreEqual(99, SimulatedStore.SpentThisMonth(back, Now));
        }

        // ── A beta save in a production build ──────────────────────────────────

        [Test]
        public void Strip_TakesBackSimulatedPurchases_Once()
        {
            var save = new SaveData { adFree = true, paidCurrency = 1000, crystalsPurchased = 600 };
            SimulatedStore.Record(save, AdFree.ProductId, 0, Now);
            SimulatedStore.Record(save, "crystals_tier1", 600, Now);

            Assert.IsFalse(SimulatedStore.StripForProduction(save, isTestBuild: true), "beta builds keep them");
            Assert.AreEqual(1000, save.paidCurrency);

            Assert.IsTrue(SimulatedStore.StripForProduction(save, isTestBuild: false));
            Assert.IsFalse(save.adFree);
            Assert.AreEqual(400, save.paidCurrency, "earned crystals stay");
            Assert.AreEqual(0, save.crystalsPurchased);
            Assert.IsFalse(SimulatedStore.StripForProduction(save, isTestBuild: false));
            Assert.AreEqual(400, save.paidCurrency);
        }

        [Test]
        public void Strip_StopsAtZero_AndLeavesARealAdFreeAlone()
        {
            var save = new SaveData { adFree = true, paidCurrency = 100 };   // bought 600, spent most of it
            SimulatedStore.Record(save, "crystals_tier1", 600, Now);
            SimulatedStore.StripForProduction(save, isTestBuild: false);
            Assert.AreEqual(0, save.paidCurrency);
            Assert.IsTrue(save.adFree);
        }

        [Test]
        public void ServerReceipt_SimulatedIsRedeemable_InTestEnvironmentsOnly()
        {
            var r = CrystalReceipt.Parse("{\"Store\":\"Simulated\",\"TransactionID\":\"abc\"}");
            Assert.AreEqual(CrystalRules.SimulatedStoreName, r.Store);
            Assert.IsTrue(r.Redeemable);
            Assert.IsFalse(CrystalReceipt.Parse("{\"Store\":\"Simulated\"}").Redeemable);
            Assert.IsTrue(CrystalRules.AllowsSimulated("qa"));
            Assert.IsFalse(CrystalRules.AllowsSimulated("production"));
        }
    }
}
