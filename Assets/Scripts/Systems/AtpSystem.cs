using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Living worlds (Biology): harvesters on an ATP Spring let ATP out onto the map, up to <see cref="AtpPool.Cap"/>.
    /// Buildings with their ingredients ready ask for the ATP their next craft needs (ProductionSystem sets
    /// <see cref="LivingBuilding.Wants"/>), and the oldest ask is served in full before the next.
    /// The offline counterpart is in <see cref="LivingIdleAnalyzer"/>; FeedingVisualizer draws it.
    /// </summary>
    [BurstCompile]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateBefore(typeof(ProductionSystem))]
    public partial struct AtpSystem : ISystem
    {
        const int MaxLoggedEvents = 256;   // dropped when nothing draws them (tests, batch mode)

        [BurstCompile]
        public void OnCreate(ref SystemState state) => state.EntityManager.CreateSingleton<AtpPool>();

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var pool = SystemAPI.GetSingleton<AtpPool>();
            SystemAPI.TryGetSingleton<ResearchEffects>(out var fx);   // zeros when absent
            pool.Cap       = AtpPool.BaseCap + fx.ExtraAtp;
            pool.PerMinute = 0f;
            bool logging = SystemAPI.TryGetSingletonBuffer<FeedEvent>(out var log);
            if (logging && log.Length > MaxLoggedEvents) log.Clear();

            // The same speed bonuses as the crafting it feeds (ProductionSystem).
            float speed = 1f + fx.AtpSpeedBonus;
            if (SystemAPI.TryGetSingleton<GlobalProductionBonus>(out var gb) && gb.SpeedMult > 0f) speed *= gb.SpeedMult;
            if (SystemAPI.TryGetSingleton<PrestigeData>(out var pd) && pd.SpeedMultiplier > 0f) speed *= pd.SpeedMultiplier;
            if (SystemAPI.TryGetSingleton<ActiveWorldRules>(out var wr) && wr.SpeedMult > 0f) speed *= wr.SpeedMult;
            float clock = FactoryClock.Sanitize(SystemAPI.TryGetSingleton<FactoryClock>(out var fc) ? fc.Rate : 1f);
            float minutes = SystemAPI.Time.DeltaTime * clock / 60f;

            foreach (var (source, collector, e) in SystemAPI.Query<RefRW<AtpSource>, RefRO<CollectorData>>().WithEntityAccess())
            {
                ref var s = ref source.ValueRW;
                // Switched off in the inspector: makes no ATP; its progress waits for it to come back on (#827).
                if (SystemAPI.HasComponent<InputOff>(e)) { s.PerMinute = 0f; continue; }
                s.PerMinute     = s.PerRate * collector.ValueRO.OutputRate * speed;
                pool.PerMinute += s.PerMinute;
                s.Progress     += s.PerMinute * minutes;
                while (s.Progress >= 1f && pool.Floating < pool.Cap)
                {
                    s.Progress -= 1f;
                    pool.Floating++;
                    if (logging) log.Add(new FeedEvent { From = e });
                }
                s.Progress = math.min(s.Progress, 1f);   // the map is full: the next one waits inside
            }

            foreach (var living in SystemAPI.Query<RefRW<LivingBuilding>>())
            {
                if (living.ValueRO.Wants == 0) living.ValueRW.Ticket = 0;
                else if (living.ValueRO.Ticket == 0) living.ValueRW.Ticket = ++pool.LastTicket;
            }

            while (true)
            {
                Entity next = Entity.Null;
                uint   best = uint.MaxValue;
                pool.Waiting = 0;
                foreach (var (living, e) in SystemAPI.Query<RefRO<LivingBuilding>>().WithEntityAccess())
                {
                    uint ticket = living.ValueRO.Ticket;
                    if (ticket == 0) continue;
                    pool.Waiting++;
                    if (ticket < best) { best = ticket; next = e; }
                }
                if (next == Entity.Null || pool.Floating <= 0) break;

                var asker = SystemAPI.GetComponent<LivingBuilding>(next);
                pool.Floating--;
                asker.Atp++;
                if (asker.Atp >= asker.AtpPerCraft) { asker.Wants = 0; asker.Ticket = 0; }
                SystemAPI.SetComponent(next, asker);
                if (logging) log.Add(new FeedEvent { To = next });
            }
            SystemAPI.SetSingleton(pool);
        }
    }
}
