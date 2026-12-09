using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Applies the rules of the world whose site is live (WorldSO flags such as streamTransport) to the
    /// ECS world. <see cref="GridSaveService.LoadGrid"/> calls it before restoring anything, which covers
    /// scene load and every site or world switch (SiteService.SwitchTo reloads the grid).
    /// <para>
    /// Stream worlds (Chemistry): <see cref="ActiveWorldRules.StreamTransport"/> = 1, so ConveyorPlacer
    /// tags new belts as <see cref="StreamSegment"/>s, and Maxwell's Demon is disabled: it is a baked
    /// fixture present on every site, but Chemistry's sink is the placed Calorimeter. The Demon gets the
    /// <see cref="Disabled"/> tag (every system and query skips it), its cells are freed and its visual
    /// removed. Leaving the stream world re-enables it. The crew world (Engineering) turns the Demon off the same way (C5a):
    /// its money comes from the truck dock.
    /// </para>
    /// </summary>
    public static class WorldRules
    {
        static WorldDatabaseSO _worlds;

        /// <summary>The live world from the save's activeWorldIndex (null = Physics / no database).</summary>
        public static WorldSO ActiveWorld(SaveData save)
        {
            _worlds ??= Resources.Load<WorldDatabaseSO>("WorldDatabase");
            int i = save?.currentRun?.activeWorldIndex ?? 0;
            if (_worlds?.allWorlds == null || i < 0 || i >= _worlds.allWorlds.Length) return null;
            return _worlds.allWorlds[i];
        }

        /// <summary>True when the live world's belts are streams (pure; for UI and placement checks).</summary>
        public static bool StreamTransport(SaveData save) => ActiveWorld(save)?.streamTransport == true;

        /// <summary>True when the live world has no belts and buildings feed by reach (Biology).</summary>
        public static bool LivingWorld(SaveData save) => ActiveWorld(save)?.livingWorld == true;

        /// <summary>The world whose rules were last applied (null until the first grid load = Physics).</summary>
        public static string CurrentWorldId { get; private set; }

        /// <summary>Writes <see cref="ActiveWorldRules"/> and enables or disables the Demon to match.</summary>
        public static void Apply(EntityManager em, bool streamTransport, BuildingVisualizer visualizer = null,
            string worldId = null, bool livingWorld = false)
        {
            CurrentWorldId = worldId;
            bool wasLiving = IsLivingWorld(em);
            SetRules(em, streamTransport, livingWorld);
            bool crewWorld = WorldGate.IsCrewWorld(worldId);
            SetDemonEnabled(em, DemonOn(streamTransport, crewWorld), visualizer);
            SetCrewLive(em, crewWorld);
            // The Demon is one fixture across worlds and its visual is built once: a living world draws it as a
            // Phagocyte, the others as the Demon, so redraw it when that changes.
            if (wasLiving != livingWorld && DemonOn(streamTransport, crewWorld)) RedrawDemons(em, visualizer);
        }

        /// <summary>
        /// Whether Maxwell's Demon stands in a world: not in a stream world (Chemistry's sink is the Calorimeter) and not in the crew
        /// world (C5a: money comes from truck orders and the dock's spot sale, and nothing is sold through the Demon there).
        /// </summary>
        public static bool DemonOn(bool streamTransport, bool crewWorld) => !streamTransport && !crewWorld;

        /// <summary>Drops every enabled Demon's visual so the visualizer rebuilds it for the live world's rules.</summary>
        static void RedrawDemons(EntityManager em, BuildingVisualizer visualizer)
        {
            if (visualizer == null) return;
            using var q = em.CreateEntityQuery(ComponentType.ReadOnly<DemonTag>(), ComponentType.ReadOnly<GridPosition>());
            var demons = q.ToEntityArray(Allocator.Temp);
            foreach (var e in demons)
            {
                var cell = em.GetComponentData<GridPosition>(e).Cell;
                visualizer.RemoveBuilding(cell.x, cell.y);
            }
            demons.Dispose();
            visualizer.Refresh();
        }

        /// <summary>
        /// Marks the crew world live or not on the <see cref="CrewMoney"/> singleton (so every spend and sale picks
        /// money) and, the first time it goes live in a run, gives the seed grant (once per run, not counted in
        /// lifetime money). Runs on scene load and every world switch (C2b).
        /// </summary>
        public static void SetCrewLive(EntityManager em, bool live)
        {
            MoneyWallet.EnsureSingleton(em);
            using var q = em.CreateEntityQuery(ComponentType.ReadWrite<CrewMoney>());
            var m = q.GetSingleton<CrewMoney>();
            m.Live = (byte)(live ? 1 : 0);
            m.NetWorthPerDollar = MoneyWallet.PrestigeConv;
            MoneyWallet.TrySeed(ref m, MoneyWallet.SeedGrant);
            q.SetSingleton(m);
        }

        /// <summary>Creates the <see cref="ActiveWorldRules"/> singleton on first use and sets it.</summary>
        public static void SetRules(EntityManager em, bool streamTransport, bool livingWorld = false)
        {
            using var q = em.CreateEntityQuery(ComponentType.ReadWrite<ActiveWorldRules>());
            var (speed, output) = WorldMultipliers(CurrentWorldId);
            var rules = new ActiveWorldRules
            {
                StreamTransport = (byte)(streamTransport ? 1 : 0), LivingWorld = (byte)(livingWorld ? 1 : 0),
                SpeedMult = speed, OutputMult = output, FlowMult = SpringFlowMultiplier(CurrentWorldId),
            };
            if (q.IsEmpty) em.CreateEntity(typeof(ActiveWorldRules));
            q.SetSingleton(rules);
        }

        /// <summary>
        /// The prestige shop's world tracks for <paramref name="worldId"/> (null = Physics): craft speed and output
        /// multipliers, 1 when nothing is bought or the shop is not loaded. Live production reads them from
        /// <see cref="ActiveWorldRules"/>; the idle snapshot and the inspector call this directly.
        /// </summary>
        public static (float speed, float output) WorldMultipliers(string worldId)
        {
            var ups = PersistentUpgradeService.Instance;
            if (ups == null) return (1f, 1f);
            return (1f + ups.GetWorldEffect(UpgradeEffectType.WorldCraftSpeed, worldId),
                    1f + ups.GetWorldEffect(UpgradeEffectType.WorldOutput, worldId));
        }

        /// <summary>Spring flow multiplier in <paramref name="worldId"/> (Spring Pressure); 1 without the shop.</summary>
        public static float SpringFlowMultiplier(string worldId)
        {
            var ups = PersistentUpgradeService.Instance;
            return ups == null ? 1f : 1f + ups.GetWorldEffect(UpgradeEffectType.WorldStreamFlow, worldId);
        }

        /// <summary>Rewrites the live world's multipliers after a world-track purchase (no-op before ECS is up).</summary>
        public static void RefreshWorldBonus()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated) return;
            var em = world.EntityManager;
            using var q = em.CreateEntityQuery(ComponentType.ReadOnly<ActiveWorldRules>());
            if (q.IsEmpty) return;
            var now = q.GetSingleton<ActiveWorldRules>();
            SetRules(em, now.StreamTransport != 0, now.LivingWorld != 0);
        }

        /// <summary>Reads the singleton (false when it was never written).</summary>
        public static bool IsStreamWorld(EntityManager em)
        {
            using var q = em.CreateEntityQuery(ComponentType.ReadOnly<ActiveWorldRules>());
            return !q.IsEmpty && q.GetSingleton<ActiveWorldRules>().StreamTransport != 0;
        }

        /// <summary>As <see cref="IsStreamWorld"/>, for living worlds (Biology).</summary>
        public static bool IsLivingWorld(EntityManager em)
        {
            using var q = em.CreateEntityQuery(ComponentType.ReadOnly<ActiveWorldRules>());
            return !q.IsEmpty && q.GetSingleton<ActiveWorldRules>().LivingWorld != 0;
        }

        /// <summary>Disables or re-enables every Maxwell's Demon entity (<see cref="DemonTag"/>).</summary>
        public static void SetDemonEnabled(EntityManager em, bool enabled, BuildingVisualizer visualizer = null)
        {
            using var q = em.CreateEntityQuery(new EntityQueryDesc
            {
                All     = new[] { ComponentType.ReadOnly<DemonTag>() },
                Options = EntityQueryOptions.IncludeDisabledEntities,
            });
            var demons = q.ToEntityArray(Allocator.Temp);
            bool changed = false;
            foreach (var e in demons)
            {
                bool isDisabled = em.HasComponent<Disabled>(e);
                if (enabled == !isDisabled) continue;
                changed = true;

                int fw = 1, fh = 1;
                if (em.HasComponent<BuildingFootprint>(e))
                {
                    var fp = em.GetComponentData<BuildingFootprint>(e);
                    fw = fp.Width; fh = fp.Height;
                }
                var cell = em.HasComponent<GridPosition>(e) ? em.GetComponentData<GridPosition>(e).Cell : default;

                if (enabled)
                {
                    em.RemoveComponent<Disabled>(e);
                    GridOccupancy.Instance?.RegisterRect(cell.x, cell.y, fw, fh);
                }
                else
                {
                    if (em.HasBuffer<BuildingInputSlot>(e))  em.GetBuffer<BuildingInputSlot>(e).Clear();
                    if (em.HasBuffer<BuildingOutputSlot>(e)) em.GetBuffer<BuildingOutputSlot>(e).Clear();
                    em.AddComponent<Disabled>(e);
                    GridOccupancy.Instance?.ReleaseRect(cell.x, cell.y, fw, fh);
                    if (visualizer != null) visualizer.RemoveBuilding(cell.x, cell.y);
                }
            }
            demons.Dispose();
            if (changed) Crew.CrewNavHost.Resync(em);   // the Demon's footprint is an obstacle while it is on (C4a)
            if (changed && enabled && visualizer != null) visualizer.Refresh();
        }
    }
}
