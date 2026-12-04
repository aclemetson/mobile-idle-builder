using Unity.Burst;
using Unity.Entities;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Living worlds (Biology): adds up the energy its ATP harvesters give and its buildings use into
    /// <see cref="LivingEnergy"/>, which ProductionSystem slows crafting by.
    /// </summary>
    [BurstCompile]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateBefore(typeof(ProductionSystem))]
    public partial struct LivingEnergySystem : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state) => state.EntityManager.CreateSingleton<LivingEnergy>();

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var energy = new LivingEnergy();
            foreach (var (source, collector) in SystemAPI.Query<RefRO<EnergySource>, RefRO<CollectorData>>())
                energy.Supply += source.ValueRO.PerRate * collector.ValueRO.OutputRate;
            foreach (var (living, process) in SystemAPI.Query<RefRO<LivingBuilding>, RefRO<RecipeProcessData>>())
                if (process.ValueRO.RecipeID >= 0) energy.Draw += living.ValueRO.EnergyUse;
            SystemAPI.SetSingleton(energy);
        }
    }
}
