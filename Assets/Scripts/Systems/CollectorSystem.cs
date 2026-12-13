using Unity.Burst;
using Unity.Entities;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Autonomously produces items from field-collector buildings at a fixed rate.
    ///
    /// Unlike ProductionSystem (which requires IsCrafting to be manually triggered),
    /// this system runs continuously while the building is active, depositing one item
    /// per interval into BuildingOutputSlot. ConveyorSystem then drains that buffer
    /// onto connected belt segments.
    ///
    /// Runs before ConveyorSystem so items are available to be pulled in the same frame
    /// they are produced.
    ///
    /// A collector that needs power (the Nucleon Harvester and Deuterium Extractor) runs at the
    /// throttle PowerGridSystem wrote this frame, like a crafter: 0 when out of range of a generator.
    /// </summary>
    [BurstCompile]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(PowerGridSystem))]
    [UpdateBefore(typeof(ConveyorSystem))]
    public partial struct CollectorSystem : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<CollectorData>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            // Speed burst: the whole factory runs on a faster clock (FactoryClock, 1 when absent).
            float clockRate = FactoryClock.Sanitize(SystemAPI.TryGetSingleton<FactoryClock>(out var fc) ? fc.Rate : 1f);
            float deltaTime = SystemAPI.Time.DeltaTime * clockRate;

            // Global multipliers (1 when a singleton is absent): megastructure and prestige shop. Speed now
            // applies to harvesters too, as it always has in the idle snapshot (IdleGraphAnalyzer scales
            // collector rates by the global speed); without it a speed bonus could never lift a chain that
            // starts at a harvester.
            float globalOutputMult = 1f;
            float globalSpeedMult  = 1f;
            if (SystemAPI.HasSingleton<GlobalProductionBonus>())
            {
                var gb = SystemAPI.GetSingleton<GlobalProductionBonus>();
                globalOutputMult = gb.OutputMult;
                globalSpeedMult  = gb.SpeedMult;
            }
            if (SystemAPI.HasSingleton<PrestigeData>())
            {
                var pd = SystemAPI.GetSingleton<PrestigeData>();
                if (pd.SpeedMultiplier  > 0f) globalSpeedMult  *= pd.SpeedMultiplier;
                if (pd.OutputMultiplier > 0f) globalOutputMult *= pd.OutputMultiplier;
            }
            // The live world's prestige-shop track, as ProductionSystem applies it.
            if (SystemAPI.TryGetSingleton<ActiveWorldRules>(out var wr))
            {
                if (wr.SpeedMult  > 0f) globalSpeedMult  *= wr.SpeedMult;
                if (wr.OutputMult > 0f) globalOutputMult *= wr.OutputMult;
            }
            if (globalSpeedMult <= 0f) globalSpeedMult = 1f;
            // Per-recipe speed (Ignition Drive on the opening chain), read by the collector's RecipeProcessData.
            bool hasRecipeSpeed = SystemAPI.TryGetSingletonBuffer<RecipeSpeedBonus>(out var recipeSpeed, true);

            foreach (var (collector, building, recipeOutputSlots, outputSlots, invConfig, entity) in
                SystemAPI.Query<
                    RefRW<CollectorData>,
                    RefRO<BuildingData>,
                    DynamicBuffer<RecipeOutputSlot>,
                    DynamicBuffer<BuildingOutputSlot>,
                    RefRO<BuildingInventoryConfig>>().WithEntityAccess())
            {
                if (!building.ValueRO.IsActive) continue;
                if (recipeOutputSlots.Length == 0) continue;
                // Switched off in the inspector: harvests nothing, and its timer holds until it is back on (#827).
                if (SystemAPI.HasComponent<InputOff>(entity)) continue;
                // Crew world (C6b): a construction site harvests nothing until builders have put it up.
                if (SystemAPI.HasComponent<UnderConstruction>(entity)) continue;
                // Crew world (C2c): only crew buildings carry CrewStaff. Nobody of the right role on it (WorkMult 0) = it
                // harvests nothing and its timer holds; otherwise the workers' work units scale the speed.
                float crewMult = 1f;
                if (SystemAPI.HasComponent<CrewStaff>(entity))
                {
                    crewMult = SystemAPI.GetComponent<CrewStaff>(entity).WorkMult;
                    if (crewMult <= 0f) continue;
                }
                // Crew wear (C6c): below 50% condition the harvester slows (condition / 50), and at 0 it is broken and harvests nothing.
                if (SystemAPI.HasComponent<CrewCondition>(entity))
                {
                    float wear = CrewWear.Factor(SystemAPI.GetComponent<CrewCondition>(entity).Value);
                    if (wear <= 0f) continue;
                    crewMult *= wear;
                }
                // Crew power (C6a): a harvester draws none today (class 0, ratio 1), but a recipe that does is held to its network's ratio.
                if (SystemAPI.HasComponent<CrewPowered>(entity))
                {
                    float crewPower = SystemAPI.GetComponent<CrewPowered>(entity).Ratio;
                    if (crewPower <= 0f) continue;
                    crewMult *= crewPower;
                }

                // Stream worlds: an Extractor runs at the share of flow it got from its stream (StreamFlowSystem).
                float streamRatio = SystemAPI.HasComponent<StreamStatus>(entity)
                    ? SystemAPI.GetComponent<StreamStatus>(entity).Ratio
                    : 1f;
                // Powered collectors: PowerGridSystem's throttle (0 unconnected, <1 brownout). Unpowered ones have no PowerStatus.
                if (SystemAPI.HasComponent<PowerStatus>(entity))
                    streamRatio *= SystemAPI.GetComponent<PowerStatus>(entity).ThrottleRatio;
                float recipeMult = hasRecipeSpeed && SystemAPI.HasComponent<RecipeProcessData>(entity)
                    ? RecipeSpeedBonus.Lookup(recipeSpeed, SystemAPI.GetComponent<RecipeProcessData>(entity).RecipeID)
                    : 1f;
                collector.ValueRW.Timer += deltaTime * globalSpeedMult * streamRatio * recipeMult * crewMult;

                float rate     = collector.ValueRO.OutputRate > 0f ? collector.ValueRO.OutputRate : 1f;
                float interval = 1f / rate;

                if (collector.ValueRO.Timer < interval) continue;

                int total = 0;
                for (int i = 0; i < outputSlots.Length; i++)
                    total += outputSlots[i].Quantity;

                // Global output bonuses multiply the per-interval deposit. Mirrors ProductionSystem.
                float outMult = globalOutputMult;

                if (total < invConfig.ValueRO.OutputCapacity)
                {
                    float carry = collector.ValueRO.OutputCarry;
                    int amount  = OutputCarry.Take(outMult, ref carry);
                    collector.ValueRW.OutputCarry = carry;
                    if (amount > 0)
                        SlotBufferUtils.AddToOutputBuffer(outputSlots, recipeOutputSlots[0].ItemID, amount);
                }

                // Subtract interval rather than resetting to preserve sub-interval remainder
                collector.ValueRW.Timer -= interval;
            }
        }
    }
}
