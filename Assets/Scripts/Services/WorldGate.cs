using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Pure rules for content that belongs to a World (2026-11-19 Chemistry gate):
    /// <list type="bullet">
    /// <item>Research with <see cref="ResearchSO.requiredWorld"/> can't be started until that world is unlocked
    /// (Physics past silicon and the whole Chemistry tree wait for the Chemistry tasks).</item>
    /// <item>A building with <see cref="BuildingSO.world"/> is only offered in the build menu while that world is
    /// active (the Molecular Synthesizer lives in Chemistry). Empty means shared: belts, splitters, the Demon.</item>
    /// </list>
    /// world_physics (the starting world) is always open.
    /// </summary>
    public static class WorldGate
    {
        public const string Physics   = "world_physics";
        public const string Chemistry = "world_chemistry";
        public const string Biology   = "world_biology";
        public const string Engineering = "world_engineering";

        /// <summary>
        /// True when <paramref name="worldId"/> is a crew world (Engineering: one world, ore to the Dyson Sphere,
        /// since C2a 2026-12-08) and the <c>engineering.enabled</c> flag is off: the world is hidden from the
        /// player entirely (task c13).
        /// </summary>
        public static bool IsHidden(string worldId) => IsHidden(worldId, FeatureFlags.EngineeringEnabled);

        /// <summary>Pure rule behind <see cref="IsHidden(string)"/>.</summary>
        public static bool IsHidden(string worldId, bool crewEnabled) =>
            !crewEnabled && IsCrewWorld(worldId);

        /// <summary>
        /// True for a crew world, the one that runs on workers and money instead of belts and entropy. Branch on
        /// this, not on a world id, wherever code treats the crew world differently (C2 builds on it).
        /// </summary>
        public static bool IsCrewWorld(string worldId) => worldId == Engineering;

        /// <summary>True when <paramref name="research"/> belongs to (tab) or needs (requiredWorld) a hidden world.</summary>
        public static bool ResearchHidden(ResearchSO research) => ResearchHidden(research, FeatureFlags.EngineeringEnabled);

        /// <summary>Pure rule behind <see cref="ResearchHidden(ResearchSO)"/>.</summary>
        public static bool ResearchHidden(ResearchSO research, bool crewEnabled) =>
            research != null && (IsHidden(research.world, crewEnabled) || IsHidden(research.requiredWorld, crewEnabled));

        /// <summary>True if content that needs <paramref name="worldId"/> is open on this save.</summary>
        public static bool IsOpen(string worldId, IReadOnlyCollection<string> unlockedWorlds)
        {
            if (string.IsNullOrEmpty(worldId) || worldId == Physics) return true;
            if (unlockedWorlds == null) return false;
            foreach (var id in unlockedWorlds) if (id == worldId) return true;
            return false;
        }

        /// <summary>True if <paramref name="research"/> may be started on this save as far as worlds go.</summary>
        public static bool ResearchOpen(ResearchSO research, IReadOnlyCollection<string> unlockedWorlds) =>
            research != null && IsOpen(research.requiredWorld, unlockedWorlds);

        /// <summary>True if <paramref name="building"/> is placeable while <paramref name="activeWorldId"/> is active.</summary>
        public static bool BuildingInWorld(BuildingSO building, string activeWorldId)
        {
            if (building == null) return false;
            if (string.IsNullOrEmpty(building.world)) return true;
            return building.world == (string.IsNullOrEmpty(activeWorldId) ? Physics : activeWorldId);
        }

        /// <summary>True if <paramref name="field"/> belongs to <paramref name="activeWorldId"/> (empty = every world).</summary>
        /// <summary>
        /// True if <paramref name="item"/> is shown in <paramref name="activeWorldId"/>'s inventory views (the
        /// drawer list, the Demon/Calorimeter panel): shared items everywhere, a world's own items only there.
        /// </summary>
        public static bool ItemInWorld(ItemSO item, string activeWorldId)
        {
            if (item == null) return false;
            if (string.IsNullOrEmpty(item.world)) return true;
            return item.world == (string.IsNullOrEmpty(activeWorldId) ? Physics : activeWorldId);
        }

        /// <summary>The live world's id from the save (null = Physics).</summary>
        public static string ActiveWorldId() => WorldRules.ActiveWorld(SaveManager.Instance?.Current)?.id;

        public static bool FieldInWorld(FieldSO field, string activeWorldId)
        {
            if (field == null) return false;
            if (string.IsNullOrEmpty(field.world)) return true;
            return field.world == (string.IsNullOrEmpty(activeWorldId) ? Physics : activeWorldId);
        }

        /// <summary>
        /// True if a recipe made in <paramref name="craftedIn"/> (building ids; the inventory menu is ignored) can
        /// be made while <paramref name="activeWorldId"/> is active: it lists no building, or at least one of them
        /// is shared or belongs to that world. Recipe knowledge survives prestige, so without this a save that
        /// learned Water before molecules moved to Chemistry still listed it in the Physics Recipes panel.
        /// Unknown building ids count as shared.
        /// </summary>
        public static bool RecipeInWorld(IReadOnlyList<string> craftedIn, System.Func<string, BuildingSO> buildingById,
                                         string activeWorldId)
        {
            if (craftedIn == null) return true;
            bool anyBuilding = false;
            foreach (var id in craftedIn)
            {
                if (string.IsNullOrEmpty(id) || id == RecipeDatabase.InventoryMenuSource) continue;
                anyBuilding = true;
                var b = buildingById?.Invoke(id);
                if (b == null || BuildingInWorld(b, activeWorldId)) return true;
            }
            return !anyBuilding;
        }

        /// <summary>Player-facing name of a world id for "Opens with …" labels, e.g. world_chemistry → Chemistry.</summary>
        public static string DisplayName(string worldId)
        {
            if (string.IsNullOrEmpty(worldId)) return "";
            string s = worldId.StartsWith("world_") ? worldId.Substring(6) : worldId;
            return s.Length == 0 ? worldId : Loc.Data(char.ToUpperInvariant(s[0]) + s.Substring(1));
        }
    }
}
