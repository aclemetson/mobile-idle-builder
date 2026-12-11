using System;
using Unity.Burst;
using Unity.Entities;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Calculates PlayerProgressData.NetWorth each frame. Must run before PrestigeSystem so wall
    /// detection sees the current value.
    ///
    /// NetWorth = inventory value (baseSellValue x stars x quantity)
    ///          + stored item value (items waiting in building inputs, craft staging and outputs, at the
    ///            Demon price they would sell for; also written to PlayerProgressData.StoredItemValue for
    ///            the Statistics panel)
    ///          + entropy held (BaseCurrency)
    ///          + entropy spent (TotalEntropySpent: buildings, upgrades, research, unlocks, at the price paid)
    ///          + discounts (TotalEntropyDiscounted: list price minus price paid, so purchases count at full value)
    ///          + crew world lifetime money x crew_prestige_conv (C2b)
    ///          + BaseNetWorth (dev-skip floor).
    /// Maxwell's Demon is left out of the stored value: it sells its input the frame it arrives.
    /// Prices come from <see cref="ItemValueTable"/>, so the system is Burst-compiled (#284).
    /// </summary>
    [BurstCompile]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateBefore(typeof(PrestigeSystem))]
    public partial struct NetWorthSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<PlayerProgressData>();
            state.RequireForUpdate<PlayerInventoryTag>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var playerEntity = SystemAPI.GetSingletonEntity<PlayerInventoryTag>();
            if (!SystemAPI.HasBuffer<InventorySlot>(playerEntity)) return;
            SystemAPI.TryGetSingleton<ItemValueTable>(out var prices);   // default (not created) = unknown-item prices

            var slots = SystemAPI.GetBuffer<InventorySlot>(playerEntity);
            // double, not float: a float holds integers exactly only up to 2^24 (~16.7M) (#284).
            double inventory = 0d;
            for (int i = 0; i < slots.Length; i++)
            {
                var slot = slots[i];
                if (slot.Quantity <= 0) continue;
                inventory += (double)prices.Starred(slot.ItemID) * slot.Quantity;
            }

            double stored = 0d;
            foreach (var buf in SystemAPI.Query<DynamicBuffer<BuildingInputSlot>>().WithAll<BuildingData>().WithNone<EntropySinkTag>())
                for (int i = 0; i < buf.Length; i++) stored += Stored(prices, buf[i].ItemID, buf[i].Quantity);
            foreach (var buf in SystemAPI.Query<DynamicBuffer<CraftStagingSlot>>().WithAll<BuildingData>().WithNone<EntropySinkTag>())
                for (int i = 0; i < buf.Length; i++) stored += Stored(prices, buf[i].ItemID, buf[i].Quantity);
            foreach (var buf in SystemAPI.Query<DynamicBuffer<BuildingOutputSlot>>().WithAll<BuildingData>().WithNone<EntropySinkTag>())
                for (int i = 0; i < buf.Length; i++) stored += Stored(prices, buf[i].ItemID, buf[i].Quantity);

            var progress = SystemAPI.GetSingleton<PlayerProgressData>();
            // Crew world: lifetime money x e per $ (C2b). Money held and spent are not added again.
            double crew = SystemAPI.TryGetSingleton<CrewMoney>(out var cm) ? CrewValue(cm.Lifetime, cm.NetWorthPerDollar) : 0d;
            double desired = Compute(inventory, stored, progress.BaseCurrency, progress.TotalEntropySpent,
                                     progress.TotalEntropyDiscounted, progress.BaseNetWorth, crew);
            if (progress.NetWorth == desired && progress.StoredItemValue == stored) return;
            progress.NetWorth        = desired;
            progress.StoredItemValue = stored;
            SystemAPI.SetSingleton(progress);
        }

        static double Stored(in ItemValueTable prices, int itemId, int quantity) =>
            quantity <= 0 ? 0d : (double)Math.Max(0f, prices.Demon(itemId)) * quantity;

        /// <summary>What <paramref name="quantity"/> stored items are worth at <paramref name="priceOf"/> each; 0 for none.</summary>
        internal static double StoredValue(int itemId, int quantity, Func<int, float> priceOf) =>
            quantity <= 0 ? 0d : (double)Math.Max(0f, priceOf(itemId)) * quantity;

        /// <summary>
        /// Net worth from its parts: inventory value + stored item value + entropy held + entropy spent +
        /// discounts on what was bought + dev-skip floor.
        /// </summary>
        internal static double Compute(double inventoryValue, double storedItemValue, long baseCurrency,
                                       long totalEntropySpent, long totalEntropyDiscounted, double baseNetWorth,
                                       double crewMoneyValue = 0d)
            => inventoryValue + storedItemValue
             + (double)baseCurrency + (double)totalEntropySpent + (double)totalEntropyDiscounted
             + baseNetWorth + crewMoneyValue;

        /// <summary>
        /// What the crew world's lifetime money adds to net worth: <c>lifetime x perDollar</c> (0 perDollar = the 3,000
        /// default, game_config crew_prestige_conv). Lifetime already counts the money held and spent.
        /// </summary>
        internal static double CrewValue(double lifetimeMoney, float perDollar) =>
            lifetimeMoney <= 0d ? 0d : lifetimeMoney * (perDollar > 0f ? perDollar : 3000f);
    }
}
