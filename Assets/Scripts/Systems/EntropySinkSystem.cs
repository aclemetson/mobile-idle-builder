using Unity.Burst;
using Unity.Entities;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Each frame, drains every BuildingInputSlot on Maxwell's Demon buildings,
    /// converts items to entropy at their Demon price (ItemSO.baseSellValue, 1 when it has none, times
    /// tournament stars), and adds the total to PlayerProgressData.BaseCurrency.
    ///
    /// Prices come from <see cref="ItemValueTable"/> (built by ItemValueTableSystem), so this is Burst-compiled
    /// (#284). Without the table every item pays 1.
    /// Runs after ConveyorSystem so items deposited this frame are consumed in the same frame.
    /// </summary>
    [BurstCompile]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(ConveyorSystem))]
    public partial struct EntropySinkSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<EntropySinkTag>();
            state.RequireForUpdate<PlayerProgressData>();

            // The crew world's money (C2b); created here so it exists before the first sale, read through TryGetSingleton.
            using (var q = state.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<CrewMoney>()))
                if (q.IsEmpty) state.EntityManager.CreateEntity(typeof(CrewMoney));

            // What the Demon consumed, for the world delivery tasks (WorldTaskService drains it each frame).
            var log = state.EntityManager.CreateEntity(typeof(DemonDeliveryLog));
            state.EntityManager.AddBuffer<DemonDelivery>(log);
        }

        // Fractions of entropy carried between frames: an item worth 2.5 (the 5 s opening chain, #645) or a price
        // raised by Appraisal (+20%, #641) arrives one at a time, and truncating each one dropped the fraction.
        double _carry;

        // Drops the log when nothing drains it (no WorldTaskService, e.g. tests), so it can't grow without bound.
        const int MaxLoggedDeliveries = 512;

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            SystemAPI.TryGetSingleton<ItemValueTable>(out var prices);   // default (not created) = 1 per item
            double exact = 0;
            double exactMoney = 0;   // $ for the same items while the crew world is live (C2b)
            bool crewLive = SystemAPI.TryGetSingleton<CrewMoney>(out var crew) && crew.Live != 0;
            // Cyclotron Kick boost (1 when none is running).
            float boost = SystemAPI.TryGetSingleton<EntropyIncomeBoost>(out var eb) && eb.Mult > 0f ? eb.Mult : 1f;
            // Speed burst: items arrive faster, so "unboosted" income (Entropy Surge pricing) takes the clock back out.
            float clockRate = FactoryClock.Sanitize(SystemAPI.TryGetSingleton<FactoryClock>(out var fc) ? fc.Rate : 1f);
            bool logging = SystemAPI.TryGetSingletonBuffer<DemonDelivery>(out var deliveries);
            if (logging && deliveries.Length > MaxLoggedDeliveries) deliveries.Clear();

            foreach (var (building, inputSlots, entity) in
                SystemAPI.Query<RefRO<BuildingData>, DynamicBuffer<BuildingInputSlot>>()
                    .WithAll<EntropySinkTag>().WithEntityAccess())
            {
                if (!building.ValueRO.IsActive) continue;
                if (inputSlots.Length == 0) continue;
                // Every sink logs deliveries for the world tasks: Maxwell's Demon, and Chemistry's Calorimeter (the
                // Path to Biology is delivered there). WorldTaskService credits only the sets delivered in the live
                // world, so silicon burned in Chemistry never counts toward the Physics stages.
                int burned = 0;

                for (int i = 0; i < inputSlots.Length; i++)
                {
                    int itemID   = inputSlots[i].ItemID;
                    int quantity = inputSlots[i].Quantity;
                    if (quantity <= 0) continue;

                    float sellValue = prices.Demon(itemID);   // base (1 when none) x tournament stars

                    exact += (double)sellValue * quantity * boost;
                    exactMoney += (double)prices.Money(itemID) * quantity;   // stars and Appraisal ride the table; no Cyclotron boost
                    burned += quantity;
                    if (logging) deliveries.Add(new DemonDelivery { ItemID = itemID, Quantity = quantity });
                }

                inputSlots.Clear();

                // Placed sinks count what they burn so their structure can react (CalorimeterStructure).
                if (burned > 0 && SystemAPI.HasComponent<SinkActivity>(entity))
                    SystemAPI.GetComponentRW<SinkActivity>(entity).ValueRW.Burned += burned;
            }

            // The crew world's Demon sells for money, not entropy. Delivery logging above is unchanged, so the world tasks still count.
            if (crewLive)
            {
                if (exactMoney <= 0d) return;
                var cm = SystemAPI.GetSingleton<CrewMoney>();
                cm.Money    += exactMoney;     // = MoneyWallet.Earn, inlined for Burst
                cm.Lifetime += exactMoney;
                SystemAPI.SetSingleton(cm);
                return;
            }

            if (exact <= 0) return;
            _carry += exact;
            long totalEntropy = (long)System.Math.Floor(_carry + 1e-9);
            if (totalEntropy <= 0) return;
            _carry -= totalEntropy;

            var progress = SystemAPI.GetSingleton<PlayerProgressData>();
            progress.BaseCurrency += totalEntropy;
            SystemAPI.SetSingleton(progress);

            if (SystemAPI.HasSingleton<AutomationIncome>())
            {
                var income = SystemAPI.GetSingleton<AutomationIncome>();
                income.Total     += totalEntropy;
                income.Unboosted += totalEntropy / ((double)boost * clockRate);
                SystemAPI.SetSingleton(income);
            }
        }
    }
}
