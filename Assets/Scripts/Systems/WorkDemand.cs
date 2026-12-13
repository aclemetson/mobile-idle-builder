using Unity.Collections;
using Unity.Entities;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Whether a building is working, so it draws its power (Physics, <see cref="PowerGridSystem"/>) or water
    /// (Chemistry, <see cref="StreamFlowSystem"/>) (#828). Off, idle and blocked buildings draw nothing and leave their
    /// share to the others. Pure rule in <see cref="Wants(bool,bool,bool,bool,bool,bool,int,int)"/>, unit-tested.
    /// <para>
    /// Read before ProductionSystem runs, so a crafter's state is last frame's: one frame late, never a deadlock,
    /// because a crafter whose inputs are ready counts as working before it starts (it needs its share to start).
    /// </para>
    /// </summary>
    public struct WorkDemand
    {
        [ReadOnly] public ComponentLookup<InputOff>                Off;
        [ReadOnly] public ComponentLookup<BuildingData>            Data;
        [ReadOnly] public ComponentLookup<CollectorData>           Collectors;
        [ReadOnly] public ComponentLookup<RecipeProcessData>       Recipes;
        [ReadOnly] public ComponentLookup<BuildingInventoryConfig> Configs;
        [ReadOnly] public BufferLookup<BuildingOutputSlot>         Outputs;

        /// <summary>Call once, in OnCreate: building the lookups every update costs time each frame (Entities warns).</summary>
        public static WorkDemand Create(ref SystemState state) => new WorkDemand
        {
            Off          = state.GetComponentLookup<InputOff>(true),
            Data         = state.GetComponentLookup<BuildingData>(true),
            Collectors   = state.GetComponentLookup<CollectorData>(true),
            Recipes      = state.GetComponentLookup<RecipeProcessData>(true),
            Configs      = state.GetComponentLookup<BuildingInventoryConfig>(true),
            Outputs      = state.GetBufferLookup<BuildingOutputSlot>(true),
        };

        /// <summary>Call each OnUpdate before <see cref="Wants(Entity)"/>.</summary>
        public void Update(ref SystemState state)
        {
            Off.Update(ref state);
            Data.Update(ref state);
            Collectors.Update(ref state);
            Recipes.Update(ref state);
            Configs.Update(ref state);
            Outputs.Update(ref state);
        }

        /// <summary>True when <paramref name="e"/> is working now and takes its draw.</summary>
        public bool Wants(Entity e)
        {
            bool collector = Collectors.HasComponent(e);
            bool crafter   = !collector && Recipes.TryGetComponent(e, out var rp) && rp.RecipeID >= 0;
            // Neither a harvester nor a crafter (a building type this rule doesn't know): it keeps drawing, as before.
            if (!collector && !Recipes.HasComponent(e)) return !Off.HasComponent(e);

            Recipes.TryGetComponent(e, out var process);
            int total = 0;
            if (Outputs.TryGetBuffer(e, out var outs))
                for (int i = 0; i < outs.Length; i++) total += outs[i].Quantity;
            int cap = Configs.TryGetComponent(e, out var cfg) ? cfg.OutputCapacity : int.MaxValue;
            bool active = !Data.TryGetComponent(e, out var bd) || bd.IsActive;
            return Wants(Off.HasComponent(e), active, collector, crafter, process.IsCrafting, process.InputsSatisfied, total, cap);
        }

        /// <summary>
        /// The rule. Off or inactive: no. A harvester works while its output has room. A crafter works while it is
        /// crafting, or when its inputs are ready and its output has room (it is about to start). A building with a
        /// recipe slot but no crafting recipe set does nothing.
        /// </summary>
        public static bool Wants(bool off, bool active, bool collector, bool crafter, bool crafting, bool inputsReady,
                                 int outputTotal, int outputCap)
        {
            if (off || !active) return false;
            bool room = outputTotal < outputCap;
            if (collector) return room;
            if (!crafter) return false;
            return crafting || (inputsReady && room);
        }
    }
}
