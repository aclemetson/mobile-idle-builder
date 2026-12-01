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
