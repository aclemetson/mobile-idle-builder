#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace MobileIdleBuilder.Dev
{
    /// <summary>
    /// One row of the pacing model (scripts/prestige_plan.py PLAN + simulate()): the state after
    /// <see cref="PrestigesDone"/> prestiges, at the start of the next run. Generated into
    /// <see cref="PrestigeSnapshotData.Snapshots"/>.
    /// </summary>
    public sealed class PrestigeSnapshot
    {
        public readonly int      PrestigesDone;
        /// <summary>Lifetime prestige currency the earlier runs earned.</summary>
        public readonly long     Earned;
        /// <summary>How far the earlier runs got: the first <c>Reached</c> ids of <see cref="PrestigeSnapshotData.Curve"/>.</summary>
        public readonly int      Reached;
        /// <summary>Worlds past Physics that are open: the ones the next run works in (by the model).</summary>
        public readonly string[] Worlds;
        /// <summary>Sites unlocked for good by research the earlier runs reached.</summary>
        public readonly string[] Sites;
        /// <summary>The research the next run prestiges after.</summary>
        public readonly string   NextTarget;
        /// <summary>The plan's permanent-upgrade levels for the next run ("id:level").</summary>
        public readonly string[] PlanLevels;
        public readonly double   ExpectedActiveHours;
        public readonly double   ExpectedDays;
        /// <summary>Prestige currency the next run earns, by the model.</summary>
        public readonly int      ExpectedEarned;

        public PrestigeSnapshot(int prestigesDone, long earned, int reached, string[] worlds, string[] sites,
                                string nextTarget, string[] planLevels, double expectedActiveHours,
                                double expectedDays, int expectedEarned)
        {
            PrestigesDone       = prestigesDone;
            Earned              = earned;
            Reached             = reached;
            Worlds              = worlds;
            Sites               = sites;
            NextTarget          = nextTarget;
            PlanLevels          = planLevels;
            ExpectedActiveHours = expectedActiveHours;
            ExpectedDays        = expectedDays;
            ExpectedEarned      = expectedEarned;
        }

        /// <summary>The research ids the earlier runs reached (recipe knowledge survives prestige).</summary>
        public IEnumerable<string> ResearchedEver => PrestigeSnapshotData.Curve.Take(Reached);
    }

    /// <summary>
    /// Builds the save for the dev console's <c>prestige snapshot &lt;N&gt; [plan]</c>: a run that starts as if the
    /// player had just done their Nth prestige, holding the prestige currency the pacing model says they would
    /// have earned. Default: nothing bought, so the tester spends it in the shop. With <c>plan</c>: the model's
    /// levels for the next run are owned and paid for.
    /// The run is what a prestige leaves (<see cref="PrestigeRunReset"/>): no research, an empty Physics grid,
    /// starting entropy plus Entropy Headstart. Worlds, sites and delivery tasks match how far the earlier runs got;
    /// a world the next run enters for the first time plays its tutorial. Achievements, crystals, managers and
    /// settings are kept, like <see cref="BlockStartPresets"/>.
    /// </summary>
    public static class PrestigeSnapshotPresets
    {
        public static PrestigeSnapshot Find(int prestigesDone)
        {
            var all = PrestigeSnapshotData.Snapshots;
            return prestigesDone >= 0 && prestigesDone < all.Length ? all[prestigesDone] : null;
        }

        /// <summary>The save for <paramref name="snap"/>, built from <paramref name="current"/> (not modified).</summary>
        public static SaveData Build(SaveData current, PrestigeSnapshot snap, ResearchDatabaseSO db,
                                     WorldDatabaseSO worlds, long startingEntropy, bool buyPlan)
        {
            if (snap == null) return null;
            if (snap.PrestigesDone == 0)
                return new SaveData { playerId = current?.playerId, devConsoleUsed = true };

            var save = current != null ? JsonUtility.FromJson<SaveData>(JsonUtility.ToJson(current)) : new SaveData();

            // The run, as a prestige leaves it.
            var levels = buyPlan ? BlockStartPresets.ParseLevels(snap.PlanLevels) : new Dictionary<string, int>();
            PrestigeRunReset.ResetRun(save, startingEntropy + BlockStartPresets.HeadstartEntropy(levels));
            save.speedBoostExpiryUtc = null;
            save.tutorial            = new TutorialSaveData { currentStepId = "", isActive = false, hasCompletedFirstRun = true };

            // Meta.
            save.prestigeCount = snap.PrestigesDone;
            BlockStartPresets.ApplyUpgrades(save, levels, snap.Earned);

            // Worlds: the tutorial is done in a world the earlier runs worked in; a world first entered next run plays it.
            var worked = new HashSet<string>();
            var researchWorld = new Dictionary<string, string>();
            foreach (var r in db?.allResearch ?? System.Array.Empty<ResearchSO>())
                if (r != null && !string.IsNullOrEmpty(r.id)) researchWorld[r.id] = r.world;
            foreach (var rid in snap.ResearchedEver)
                if (researchWorld.TryGetValue(rid, out var w) && !string.IsNullOrEmpty(w)) worked.Add(w);
            save.worldTutorials = new List<WorldTutorialSaveData>();
            BlockStartPresets.OpenWorlds(save, snap.Worlds.ToList(), snap.Sites, worlds, worked.Contains);
            BlockStartPresets.ResetDeliveryTasks(save);
            BlockStartPresets.MarkResearchedEarlier(save, snap.ResearchedEver);   // packs and intros of earlier runs

            // The shop tiers the earlier runs opened (they stay open after a prestige), so the upgrades can be bought.
            var oxygen = System.Array.Find(db?.allResearch ?? System.Array.Empty<ResearchSO>(),
                                           r => r != null && r.id == ShopTiers.OxygenWallResearch);
            save.prestigeShopTier = ShopTiers.Derived(
                new SaveData { unlockedResearch = snap.ResearchedEver.ToList(), unlockedWorlds = save.unlockedWorlds },
                oxygen?.prerequisites?.Where(p => p != null).Select(p => p.id));

            save.devConsoleUsed = true;
            return save;
        }

        /// <summary>One line per snapshot for <c>prestige snapshot list</c>.</summary>
        public static string List()
        {
            var sb = new System.Text.StringBuilder(
                "Prestige snapshots (from scripts/prestige_plan.py; 'prestige snapshot <N> [plan]'):\n" +
                "    N  prestige ✦  next run prestiges after     active h  days  ✦ it earns  worlds\n");
            foreach (var s in PrestigeSnapshotData.Snapshots)
                sb.AppendLine($"  {s.PrestigesDone,3}  {s.Earned,10:N0}  {s.NextTarget,-26}  {s.ExpectedActiveHours,8:0.0}  " +
                              $"{s.ExpectedDays,4:0.0}  {s.ExpectedEarned,10}  {(s.Worlds.Length == 0 ? "-" : string.Join(",", s.Worlds.Select(Short)))}");
            return sb.ToString().TrimEnd();
        }

        /// <summary>"world_chemistry" -> "chemistry".</summary>
        public static string Short(string worldId) =>
            worldId != null && worldId.StartsWith("world_") ? worldId.Substring(6) : worldId;

        /// <summary>The plan's levels in short form, e.g. "assembly_line 4, quantum_yield 2".</summary>
        public static string DescribeLevels(string[] planLevels) =>
            planLevels == null || planLevels.Length == 0 ? "nothing"
                : string.Join(", ", planLevels.Select(l => l.Replace(':', ' ')));
    }
}
#endif
