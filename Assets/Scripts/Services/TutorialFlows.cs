using System.Collections.Generic;
using Unity.Entities;

namespace MobileIdleBuilder
{
    /// <summary>
    /// One tutorial per world. Physics runs the main tutorial (<see cref="TutorialFlowSO.Default"/>, saved in
    /// <c>SaveData.tutorial</c>); a world with its own <see cref="WorldSO.tutorialFlow"/> (Chemistry) runs
    /// that one while it is live, saved per world in <c>SaveData.worldTutorials</c>. Both share the one
    /// <see cref="TutorialStateData"/> singleton, so the Physics tutorial never runs in Chemistry.
    /// <para>
    /// Order on a world switch: <c>SiteService.SwitchTo</c> saves first (FlushToSave calls <see cref="Store"/>
    /// while the old flow is still current), then <c>GridSaveService.LoadGrid</c> calls <see cref="Activate"/>
    /// for the new world. On scene load <c>ECSLoadBridge</c> resets to the default flow before applying the
    /// Physics state, and LoadGrid then switches to the live world's flow.
    /// </para>
    /// </summary>
    public static class TutorialFlows
    {
        /// <summary>True when the running flow is a world's own tutorial rather than the main one.</summary>
        public static bool WorldFlowActive => IsWorldFlow(TutorialFlowSO.Current);

        static bool IsWorldFlow(TutorialFlowSO f) => f != null && !string.IsNullOrEmpty(f.worldId);

        /// <summary>Switches the running flow to <paramref name="world"/>'s (or the main one) and loads its saved state.</summary>
        public static void Activate(EntityManager em, SaveData save, WorldSO world)
        {
            var target = world != null ? world.tutorialFlow : null;
            var resolved = target != null ? target : TutorialFlowSO.Default;
            if (resolved == TutorialFlowSO.Current) return;

            TutorialFlowSO.Activate(target);
            using var q = em.CreateEntityQuery(ComponentType.ReadWrite<TutorialStateData>());
            if (q.IsEmpty || save == null) return;
            var ts = q.GetSingleton<TutorialStateData>();
            Load(ref ts, save, TutorialFlowSO.Current);
            q.SetSingleton(ts);
            GameLogger.Info($"[Tutorial] Flow → '{TutorialFlowSO.Current?.name}' step {ts.CurrentStepIndex} active={ts.IsActive}");
        }

        /// <summary>Fills <paramref name="ts"/> from the save slot of <paramref name="flow"/> (pure; tested).</summary>
        public static void Load(ref TutorialStateData ts, SaveData save, TutorialFlowSO flow)
        {
            int count = flow?.steps?.Length ?? 0;
            if (IsWorldFlow(flow))
            {
                var slot = Slot(save, flow.worldId, create: false);
                bool done = slot != null && slot.done;
                ts.IsActive         = !done && count > 0;
                ts.CurrentStepIndex = done ? count : IndexOf(flow, slot?.currentStepId);
                // A chapter added after this player passed that point (or finished): go back and run it.
                int catchUp = CatchUpStep(flow, slot, ts.CurrentStepIndex, id => ActiveGridHas(save, id));
                if (catchUp >= 0)
                {
                    ts.IsActive         = true;
                    ts.CurrentStepIndex = catchUp;
                }
                return;
            }
            // Main tutorial: the same rules ECSLoadBridge applies on load.
            if (save.tutorial.hasCompletedFirstRun)
            {
                ts.IsActive = false;
                ts.FirstRunComplete = true;
                return;
            }
            ts.IsActive         = save.tutorial.isActive;
            ts.CurrentStepIndex = IndexOf(flow, save.tutorial.currentStepId);
        }

        /// <summary>
        /// Writes the running world flow's state into its save slot. Returns false when the main tutorial is
        /// running, so the caller saves <c>SaveData.tutorial</c> as before.
        /// </summary>
        public static bool Store(SaveData save, TutorialStateData ts)
        {
            var flow = TutorialFlowSO.Current;
            if (!IsWorldFlow(flow) || save == null) return false;
            var slot = Slot(save, flow.worldId, create: true);
            int count = flow.steps?.Length ?? 0;
            slot.done = !ts.IsActive || ts.CurrentStepIndex >= count;
            if (ts.CurrentStepIndex < count) slot.currentStepId = flow.steps[ts.CurrentStepIndex].id;
            // Record every chapter the player has reached, so a catch-up runs once.
            if (flow.chapters != null)
                foreach (var ch in flow.chapters)
                {
                    int first = ExactIndexOf(flow, ch?.firstStepId);
                    if (first < 0 || (ts.CurrentStepIndex < first && !slot.done)) continue;
                    slot.chapters ??= new List<string>();
                    if (!slot.chapters.Contains(ch.id)) slot.chapters.Add(ch.id);
                }
            return true;
        }

        /// <summary>
        /// The first step of the earliest chapter this player skipped: their progress (<paramref name="savedIndex"/>,
        /// the flow's length when done) is past its first step and the slot has not recorded it. -1 = none.
        /// A player with no slot yet starts from the beginning and meets every chapter in order. A chapter that needs a
        /// building (<see cref="TutorialChapter.requiresBuildingId"/>) is skipped while <paramref name="hasBuilding"/>
        /// says the site has none: its steps would point at things that are not there.
        /// </summary>
        public static int CatchUpStep(TutorialFlowSO flow, WorldTutorialSaveData slot, int savedIndex,
                                      System.Func<int, bool> hasBuilding = null)
        {
            if (flow?.chapters == null || slot == null) return -1;
            foreach (var ch in flow.chapters)
            {
                int first = ExactIndexOf(flow, ch?.firstStepId);
                if (first < 0) continue;
                if (slot.chapters != null && slot.chapters.Contains(ch.id)) continue;
                if (ch.requiresBuildingId >= 0 && hasBuilding != null && !hasBuilding(ch.requiresBuildingId)) continue;
                if (savedIndex > first) return first;
            }
            return -1;
        }

        /// <summary>True when the save's active site has a building of <paramref name="buildingId"/>. Reads only.</summary>
        internal static bool ActiveGridHas(SaveData save, int buildingId)
        {
            var run = save?.currentRun;
            if (run == null) return false;
            var grid = run.grids != null && run.activeSiteIndex >= 0 && run.activeSiteIndex < run.grids.Count
                ? run.grids[run.activeSiteIndex]
                : run.grid;
            if (grid?.buildings == null) return false;
            foreach (var b in grid.buildings)
                if (b != null && b.buildingId == buildingId) return true;
            return false;
        }

        static int ExactIndexOf(TutorialFlowSO flow, string stepId)
        {
            if (flow?.steps == null || string.IsNullOrEmpty(stepId)) return -1;
            for (int i = 0; i < flow.steps.Length; i++)
                if (flow.steps[i]?.id == stepId) return i;
            return -1;
        }

        /// <summary>Forgets a world's tutorial progress, so it starts from the first step next time (dev 'visit world').</summary>
        public static void ResetWorld(SaveData save, string worldId)
        {
            save?.worldTutorials?.RemoveAll(s => s == null || s.worldId == worldId);
        }

        /// <summary>
        /// Marks <paramref name="worldId"/>'s tutorial finished, as a player who played it through would have it:
        /// done, with every chapter of <paramref name="flow"/> recorded so <see cref="CatchUpStep"/> replays none.
        /// </summary>
        public static void MarkDone(SaveData save, string worldId, TutorialFlowSO flow)
        {
            var slot = Slot(save, worldId, create: true);
            slot.done = true;
            if (flow?.chapters == null) return;
            slot.chapters ??= new List<string>();
            foreach (var ch in flow.chapters)
                if (!string.IsNullOrEmpty(ch?.id) && !slot.chapters.Contains(ch.id)) slot.chapters.Add(ch.id);
        }

        public static WorldTutorialSaveData Slot(SaveData save, string worldId, bool create)
        {
            save.worldTutorials ??= new List<WorldTutorialSaveData>();
            foreach (var s in save.worldTutorials)
                if (s != null && s.worldId == worldId) return s;
            if (!create) return null;
            var n = new WorldTutorialSaveData { worldId = worldId };
            save.worldTutorials.Add(n);
            return n;
        }

        static int IndexOf(TutorialFlowSO flow, string stepId)
        {
            if (flow?.steps == null || string.IsNullOrEmpty(stepId)) return 0;
            for (int i = 0; i < flow.steps.Length; i++)
                if (flow.steps[i]?.id == stepId) return i;
            return 0;
        }
    }
}
