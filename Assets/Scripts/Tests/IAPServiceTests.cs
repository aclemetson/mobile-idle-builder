#if UNITY_PURCHASING
using System.Linq;
using NUnit.Framework;
using UnityEngine.Purchasing;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// IAP v5 migration (#536): the store-independent decisions IAPService makes for each purchase. The store glue
    /// (StoreController events) needs a device; see docs/runbooks/google-play-iap-testing.md and app-store-iap-testing.md.
    /// </summary>
    public class IAPServiceTests
    {
        [Test]
        public void TheStoreIsAskedForEveryPackAndTheAdFreeUnlock()
        {
            var defs = IAPService.ProductDefinitions();
            CollectionAssert.AreEquivalent(
                IAPService.CrystalAmounts.Keys.Append(AdFree.ProductId),
                defs.Select(d => d.id));
            foreach (var d in defs)
                Assert.AreEqual(d.id == AdFree.ProductId ? ProductType.NonConsumable : ProductType.Consumable, d.type, d.id);
        }

        [Test]
        public void AdFree_IsGranted_WhateverTheEconomyMode()
        {
            Assert.AreEqual(IapPendingAction.GrantAdFree, IAPService.DecidePending(AdFree.ProductId, serverChecked: false));
            Assert.AreEqual(IapPendingAction.GrantAdFree, IAPService.DecidePending(AdFree.ProductId, serverChecked: true));
        }

        [Test]
        public void CrystalPacks_GoToTheServer_OnlyWhenTheEconomyIsServerHeld()
        {
            foreach (string id in IAPService.CrystalAmounts.Keys)
            {
                Assert.AreEqual(IapPendingAction.RedeemOnServer, IAPService.DecidePending(id, serverChecked: true), id);
                Assert.AreEqual(IapPendingAction.GrantCrystalsLocally, IAPService.DecidePending(id, serverChecked: false), id);
            }
        }

        [Test]
        public void UnknownOrEmptyPurchases_AreConfirmed_SoTheStoreStopsRedelivering()
        {
            Assert.AreEqual(IapPendingAction.UnknownConfirm, IAPService.DecidePending("someone_elses_sku", false));
            Assert.AreEqual(IapPendingAction.UnknownConfirm, IAPService.DecidePending(null, true));
        }

        // ── The save a purchase goes to (#970) ────────────────────────────────

        [Test]
        public void PendingPurchase_WithNoSettledSave_IsHeld_NotConfirmed()
        {
            foreach (bool server in new[] { true, false })
            foreach (string id in IAPService.CrystalAmounts.Keys.Append(AdFree.ProductId))
                Assert.AreEqual(IapPendingAction.Hold, IAPService.DecidePending(id, server, null, "tx1"), id);
            Assert.AreEqual(IapPendingAction.UnknownConfirm, IAPService.DecidePending("someone_elses_sku", false, null, "tx1"));
            Assert.IsNull(IAPService.SettledSave(null));
        }

        [Test]
        public void PendingCrystalPack_DeliveredTwice_IsOnlyConfirmedTheSecondTime()
        {
            string pack = IAPService.ProductCrystals600;
            var save = new SaveData();
            Assert.AreEqual(IapPendingAction.GrantCrystalsLocally, IAPService.DecidePending(pack, false, save, "tx1"));
            save.grantedPurchases.Add("tx1");
            Assert.AreEqual(IapPendingAction.AlreadyGranted, IAPService.DecidePending(pack, false, save, "tx1"));
            Assert.AreEqual(IapPendingAction.AlreadyGranted, IAPService.DecidePending(pack, true, save, "tx1"),
                "turning the server economy on must not pay it again");
            Assert.AreEqual(IapPendingAction.GrantCrystalsLocally, IAPService.DecidePending(pack, false, save, "tx2"));
        }

        [Test]
        public void WasGranted_IsFalse_WithoutAnId_OrOnAnOldSave()
        {
            Assert.IsFalse(PremiumShopService.WasGranted(new SaveData(), null));
            Assert.IsFalse(PremiumShopService.WasGranted(new SaveData { grantedPurchases = null }, "tx1"));
            Assert.IsFalse(PremiumShopService.WasGranted(null, "tx1"));
            var old = UnityEngine.JsonUtility.FromJson<SaveData>("{\"paidCurrency\":600}");
            Assert.IsFalse(PremiumShopService.WasGranted(old, "tx1"));
        }

        [Test]
        public void OrderHelpers_AreNullSafe()
        {
            CollectionAssert.IsEmpty(IAPService.ProductIds(null));
            Assert.IsFalse(IAPService.OwnsProduct(null, AdFree.ProductId));
            Assert.IsFalse(IAPService.OwnsProduct(new Order[0], AdFree.ProductId));
        }
    }
}
#endif
