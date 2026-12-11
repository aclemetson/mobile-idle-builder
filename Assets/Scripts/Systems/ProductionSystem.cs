using Unity.Burst;
using Unity.Entities;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Each frame:
    ///  1. Tops up the building's creation buffer (CraftStagingSlot) from its local input buffer
    ///     (BuildingInputSlot), up to each recipe quantity (<see cref="CraftStaging"/>). A craft is ready
    ///     once the creation buffer holds the whole recipe, so a recipe needing more than the input's
    ///     per-item cap still crafts, and the input queues the next craft meanwhile. With both buffers
    ///     empty (or no creation buffer), falls back to the global InventorySlot singleton.
    ///  2. Advances production progress while inputs are satisfied.
    ///  3. On completion: consumes inputs, deposits output into BuildingOutputSlot (local output
    ///     buffer), pausing production if the output buffer is at capacity.
    ///
    /// This replaces the old behaviour where all outputs went directly to the global inventory.
    /// Conveyors pull from BuildingOutputSlot and push to BuildingInputSlot.
    /// </summary>
    [BurstCompile]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    public partial struct ProductionSystem : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<PlayerInventoryTag>();
            state.RequireForUpdate<BuildingData>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            // Speed burst: the whole factory runs on a faster clock (FactoryClock, 1 when absent).
            float clockRate = FactoryClock.Sanitize(SystemAPI.TryGetSingleton<FactoryClock>(out var fc) ? fc.Rate : 1f);
            float deltaTime = SystemAPI.Time.DeltaTime * clockRate;
            var inventory   = SystemAPI.GetSingletonBuffer<InventorySlot>();
            long escapedEntropy = 0;
            // Cyclotron Kick boost (1 when none is running) multiplies the byproduct entropy paid below.
            float entropyBoost = SystemAPI.TryGetSingleton<EntropyIncomeBoost>(out var eb) && eb.Mult > 0f ? eb.Mult : 1f;

            // Global production multipliers (1 = no bonus when a singleton is absent, e.g. in tests that
            // never bake it): megastructure stage rewards and the prestige shop (Assembly Line speed,
            // Quantum Yield output). The same factors feed the idle snapshot, so live == idle.
            float globalSpeedMult  = 1f;
            float globalOutputMult = 1f;
            if (SystemAPI.HasSingleton<GlobalProductionBonus>())
            {
                var gb = SystemAPI.GetSingleton<GlobalProductionBonus>();
                globalSpeedMult  = gb.SpeedMult;
                globalOutputMult = gb.OutputMult;
            }
            if (SystemAPI.HasSingleton<PrestigeData>())
            {
                var pd = SystemAPI.GetSingleton<PrestigeData>();
                if (pd.SpeedMultiplier  > 0f) globalSpeedMult  *= pd.SpeedMultiplier;
                if (pd.OutputMultiplier > 0f) globalOutputMult *= pd.OutputMultiplier;
            }
            // The live world's prestige-shop track (Fission Yield / Neutron Economy in Physics...).
            // Living worlds: buildings eat only what is within reach, never from the player's inventory.
            bool living = false;
            if (SystemAPI.TryGetSingleton<ActiveWorldRules>(out var wr))
            {
                living = wr.LivingWorld != 0;
                if (wr.SpeedMult  > 0f) globalSpeedMult  *= wr.SpeedMult;
                if (wr.OutputMult > 0f) globalOutputMult *= wr.OutputMult;
            }

            // Per-recipe speed (Ignition Drive on the opening chain); empty or absent = 1 for every recipe.
            bool hasRecipeSpeed = SystemAPI.TryGetSingletonBuffer<RecipeSpeedBonus>(out var recipeSpeed, true);

            foreach (var (building, process, inputs, outputs, localIn, localOut, invConfig, entity) in
                SystemAPI.Query<
                    RefRO<BuildingData>,
                    RefRW<RecipeProcessData>,
                    DynamicBuffer<RecipeInputSlot>,
                    DynamicBuffer<RecipeOutputSlot>,
                    DynamicBuffer<BuildingInputSlot>,
                    DynamicBuffer<BuildingOutputSlot>,
                    RefRO<BuildingInventoryConfig>>().WithEntityAccess())
            {
                if (!building.ValueRO.IsActive)  continue;
                if (process.ValueRO.RecipeID < 0) continue;

                // Switched off in the inspector (#827): the building stops altogether. Its craft keeps its progress and
                // its buffers stay as they are, so it carries on where it left off once it is switched back on.
                if (SystemAPI.HasComponent<InputOff>(entity))
                {
                    if (SystemAPI.HasComponent<LivingBuilding>(entity))
                    {
                        var cell = SystemAPI.GetComponent<LivingBuilding>(entity);
                        if (cell.Wants != 0) { cell.Wants = 0; SystemAPI.SetComponent(entity, cell); }   // asks for no ATP
                    }
                    continue;
                }

                // Crew world (C6b): a construction site does nothing until builders have put it up.
                if (SystemAPI.HasComponent<UnderConstruction>(entity)) { process.ValueRW.IsCrafting = false; continue; }

                // ---- Power availability (proximity grid) ----
                // Power consumers carry PowerStatus, written by PowerGridSystem earlier this frame.
                // ThrottleRatio is 0 when disconnected (no generator in range), <1 during a brownout,
                // and 1 when supply meets demand. Buildings without PowerStatus run unthrottled.
                float powerRatio = SystemAPI.HasComponent<PowerStatus>(entity)
                    ? SystemAPI.GetComponent<PowerStatus>(entity).ThrottleRatio
                    : 1f;
                // Stream worlds (Chemistry): flow replaces power. StreamFlowSystem writes the share of its
                // draw the building got from the stream beside it, upstream first.
                if (SystemAPI.HasComponent<StreamStatus>(entity))
                    powerRatio *= SystemAPI.GetComponent<StreamStatus>(entity).Ratio;
                // Crew world (C6a): the share of full speed its power network gives it (CrewService writes it from CrewPower).
                // 1 for a building that needs no power; 0 when it needs power and has no network, so it neither starts nor runs.
                if (SystemAPI.HasComponent<CrewPowered>(entity))
                    powerRatio *= SystemAPI.GetComponent<CrewPowered>(entity).Ratio;

                // ---- Input availability check (drives InputsSatisfied flag for UI) ----
                // Optional buffer (probed, not queried): entities built without it keep the old path.
                bool hasStage = SystemAPI.HasBuffer<CraftStagingSlot>(entity);
                DynamicBuffer<CraftStagingSlot> stage = hasStage ? SystemAPI.GetBuffer<CraftStagingSlot>(entity) : default;
                bool useStage      = hasStage && (stage.Length > 0 || localIn.Length > 0);
                bool useLocalInput = !useStage && (localIn.Length > 0 || living);

                bool satisfied = true;
                if (useStage)
                {
                    CraftStaging.Fill(inputs, localIn, stage);
                    satisfied = CraftStaging.IsReady(inputs, stage);
                }
                else
                {
                    for (int i = 0; i < inputs.Length; i++)
                    {
                        int have = useLocalInput
                            ? SlotBufferUtils.CountInInputBuffer(localIn, inputs[i].ItemID)
                            : SlotBufferUtils.CountInInventory(inventory, inputs[i].ItemID);

                        if (have < inputs[i].Quantity) { satisfied = false; break; }
                    }
                }
                process.ValueRW.InputsSatisfied = satisfied;

                // Living worlds: each craft also takes ATP. A building with its ingredients ready asks for it (AtpSystem).
                if (living && inputs.Length > 0 && SystemAPI.HasComponent<LivingBuilding>(entity))
                {
                    var cell   = SystemAPI.GetComponent<LivingBuilding>(entity);
                    bool ready = cell.Atp >= cell.AtpPerCraft;
                    byte wants = (byte)(satisfied && !ready ? 1 : 0);
                    if (cell.Wants != wants) { cell.Wants = wants; SystemAPI.SetComponent(entity, cell); }
                    if (!ready) { process.ValueRW.IsCrafting = false; continue; }
                }

                // Auto-start: begin a new craft cycle whenever inputs are ready.
                // Guard: collectors have no RecipeInputSlots and are driven by CollectorSystem;
                // only trigger ProductionSystem auto-start for buildings that consume inputs.
                if (inputs.Length > 0 && satisfied && powerRatio > 0f && !process.ValueRO.IsCrafting)
                    process.ValueRW.IsCrafting = true;

                if (!process.ValueRO.IsCrafting) continue;

                // ---- Output capacity check — pause if output buffer full ----
                int totalOutput = 0;
                for (int i = 0; i < localOut.Length; i++)
                    totalOutput += localOut[i].Quantity;

                if (totalOutput >= invConfig.ValueRO.OutputCapacity)
                {
                    process.ValueRW.IsCrafting = false;
                    continue;
                }

                // ---- Crew staffing (C2c): only crew-world buildings carry CrewStaff. No worker of the right role
                // (WorkMult 0) = the building does not run; otherwise its speed is scaled by the workers' work units.
                float crewMult = 1f;
                if (SystemAPI.HasComponent<CrewStaff>(entity))
                {
                    crewMult = SystemAPI.GetComponent<CrewStaff>(entity).WorkMult;
                    if (crewMult <= 0f) continue;
                }
                // Crew wear (C6c): below 50% condition the building slows (condition / 50), and at 0 it is broken and does not run.
                if (SystemAPI.HasComponent<CrewCondition>(entity))
                {
                    float wear = CrewWear.Factor(SystemAPI.GetComponent<CrewCondition>(entity).Value);
                    if (wear <= 0f) continue;
                    crewMult *= wear;
                }

                // ---- Progress (scaled by available power; 0 stalls, <1 is a brownout) ----
                float recipeMult = hasRecipeSpeed ? RecipeSpeedBonus.Lookup(recipeSpeed, process.ValueRO.RecipeID) : 1f;
                process.ValueRW.Progress += deltaTime * building.ValueRO.ProductionSpeed * powerRatio * globalSpeedMult * recipeMult * crewMult;

                if (process.ValueRO.Progress < process.ValueRO.CraftTime) continue;

                // ---- Recipe completion: re-verify inputs ----
                bool canComplete = true;
                if (useStage)
                    canComplete = CraftStaging.IsReady(inputs, stage);
                else
                    for (int i = 0; i < inputs.Length; i++)
                    {
                        int have = useLocalInput
                            ? SlotBufferUtils.CountInInputBuffer(localIn, inputs[i].ItemID)
                            : SlotBufferUtils.CountInInventory(inventory, inputs[i].ItemID);

                        if (have < inputs[i].Quantity) { canComplete = false; break; }
                    }

                if (canComplete)
                {
                    // Consume inputs
                    float geneOutput = 1f;   // Biology: the life form's genes (EvolutionSystem)
                    if (living && SystemAPI.HasComponent<LivingBuilding>(entity))
                    {
                        var cell = SystemAPI.GetComponent<LivingBuilding>(entity);
                        cell.AtpSaved += cell.AtpPerCraft * cell.AtpSaving;
                        int back = (int)cell.AtpSaved;
                        cell.AtpSaved -= back;
                        cell.Atp = Unity.Mathematics.math.max(0, cell.Atp - cell.AtpPerCraft + back);
                        if (cell.OutputMult > 0f) geneOutput = cell.OutputMult;
                        SystemAPI.SetComponent(entity, cell);
                    }
                    if (useStage)
                        CraftStaging.Consume(inputs, stage);
                    else
                        for (int i = 0; i < inputs.Length; i++)
                        {
                            if (useLocalInput)
                                SlotBufferUtils.RemoveFromInputBuffer(localIn, inputs[i].ItemID, inputs[i].Quantity);
                            else
                                SlotBufferUtils.RemoveFromInventory(ref inventory, inputs[i].ItemID, inputs[i].Quantity);
                        }

                    // Deposit outputs to local output buffer, scaled by the global output bonuses.
                    float outMult = globalOutputMult;
                    outMult *= geneOutput;
                    // Whole crafts' worth to deposit; the leftover fraction carries to the next craft so a
                    // 1.1x bonus on a 1-item recipe pays out instead of flooring to nothing.
                    // A step on a complete cycle loop makes exactly one craft's items: extra items would add atoms
                    // to a closed loop and push it over its list. Its bonus still pays, as loop entropy below.
                    int crafts;
                    if (process.ValueRO.OnLoop != 0) crafts = OutputCarry.OnLoop(outMult);
                    else
                    {
                        float carry = process.ValueRO.OutputCarry;
                        crafts = OutputCarry.Take(outMult, ref carry);
                        process.ValueRW.OutputCarry = carry;
                    }
                    // Optional buffer: only entities built with the current archetype carry it, and a
                    // missing one must never stop production — so probe rather than widen the query.
                    bool logCrafts = SystemAPI.HasBuffer<CraftedOutputEvent>(entity);
                    var crafted = logCrafts
                        ? SystemAPI.GetBuffer<CraftedOutputEvent>(entity)
                        : default;

                    for (int i = 0; i < outputs.Length; i++)
                    {
                        int qty = outputs[i].Quantity * crafts;
                        SlotBufferUtils.AddToOutputBuffer(localOut, outputs[i].ItemID, qty);

                        // Record the craft where it happens. Diffing output-buffer totals downstream
                        // loses any craft a conveyor drains before the bridge samples it.
                        if (logCrafts && qty > 0)
                            crafted.Add(new CraftedOutputEvent { ItemID = outputs[i].ItemID, Quantity = qty });
                    }

                    // Escaping byproducts (neutrinos, gamma photons) leave the building and are paid
                    // out as entropy right away, scaled like the main output.
                    // On a complete cycle loop (chem cycles) the step pays its loop entropy instead.
                    float perCraft = process.ValueRO.OnLoop != 0 && process.ValueRO.LoopEntropy > 0f
                        ? process.ValueRO.LoopEntropy
                        : process.ValueRO.ByproductEntropy;
                    if (perCraft > 0f)
                        escapedEntropy += (long)(perCraft * outMult * entropyBoost);
                }

                process.ValueRW.Progress   = 0f;
                process.ValueRW.IsCrafting = false;
            }

            if (escapedEntropy > 0 && SystemAPI.HasSingleton<PlayerProgressData>())
            {
                var progress = SystemAPI.GetSingletonRW<PlayerProgressData>();
                progress.ValueRW.BaseCurrency += escapedEntropy;
                if (SystemAPI.HasSingleton<AutomationIncome>())
                {
                    var income = SystemAPI.GetSingletonRW<AutomationIncome>();
                    income.ValueRW.Total     += escapedEntropy;
                    income.ValueRW.Unboosted += escapedEntropy / ((double)entropyBoost * clockRate);
                }
            }
        }

    }
}
