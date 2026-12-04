using Unity.Entities;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Living worlds (Biology): gives each building the genes of the life form it makes (<see cref="Evolution"/>), also
    /// after a recipe change or a new mutation. Craft speed goes through <see cref="RecipeSpeedTable"/> instead.
    /// </summary>
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateBefore(typeof(AtpSystem))]
    public partial class EvolutionSystem : SystemBase
    {
        int _speedRevision;
        EvolutionSaveData _speedState;

        protected override void OnCreate() => RequireForUpdate<LivingBuilding>();

        protected override void OnUpdate()
        {
            var state = SaveManager.Instance != null ? SaveManager.Instance.Current?.currentRun?.evolution : null;
            if (state != _speedState || _speedRevision != Evolution.Revision)
            {
                _speedState    = state;
                _speedRevision = Evolution.Revision;
                RecipeSpeedTable.Apply(EntityManager);
            }

            foreach (var (living, process) in SystemAPI.Query<RefRW<LivingBuilding>, RefRO<RecipeProcessData>>())
            {
                var   fx    = Evolution.EffectsFor(process.ValueRO.RecipeID);
                var   now   = living.ValueRO;
                float reach = now.BaseReach > 0f ? now.BaseReach + fx.Reach : now.Reach;
                if (now.Reach == reach && now.OutputMult == fx.Output && now.AtpSaving == fx.AtpSaving) continue;
                living.ValueRW.Reach      = reach;
                living.ValueRW.OutputMult = fx.Output;
                living.ValueRW.AtpSaving  = fx.AtpSaving;
            }
        }
    }
}
