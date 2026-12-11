using Unity.Entities;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Selling from the inventory in the crew world (owner 2026-12-09). Tapping a base vein puts ore in the inventory;
    /// the drawer's Sell button sells all of one item at <c>crew_vein_price</c> of its money value, into Money and
    /// Lifetime (so it counts as the tutorial's first sale). Outside the crew world nothing sells this way.
    /// </summary>
    public static class CrewInventorySale
    {
        /// <summary>What <paramref name="quantity"/> items sell for. 0 for an unpriced item or none held.</summary>
        public static double Value(int quantity, double moneyValue, float veinPrice) =>
            quantity <= 0 ? 0d : quantity * BaseFieldRules.TapPayout(moneyValue, veinPrice);

        /// <summary>How many of <paramref name="itemId"/> the inventory holds.</summary>
        public static int Held(DynamicBuffer<InventorySlot> inventory, int itemId)
        {
            int n = 0;
            for (int i = 0; i < inventory.Length; i++)
                if (inventory[i].ItemID == itemId) n += inventory[i].Quantity;
            return n;
        }

        /// <summary>
        /// Sells every <paramref name="itemId"/> in the inventory while the crew world is live. Returns the $ paid
        /// (0 = nothing sold: not live, none held, or no money value; the inventory is then untouched).
        /// </summary>
        public static double SellAll(EntityManager em, EntityQuery inventoryQuery, EntityQuery moneyQuery, int itemId,
                                     double moneyValue, float veinPrice)
        {
            if (inventoryQuery.IsEmpty || !MoneyWallet.IsLive(moneyQuery)) return 0d;
            var inventory = em.GetBuffer<InventorySlot>(inventoryQuery.GetSingletonEntity());
            double pay = Value(Held(inventory, itemId), moneyValue, veinPrice);
            if (pay <= 0d || !MoneyWallet.Earn(moneyQuery, pay)) return 0d;
            for (int i = inventory.Length - 1; i >= 0; i--)
                if (inventory[i].ItemID == itemId) inventory.RemoveAt(i);
            return pay;
        }
    }
}
