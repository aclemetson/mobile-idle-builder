using System;
using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Overrides the spawn density of one field on a given site.
    /// density_multiplier 0 = field absent on this site; 2 = twice the default density.
    /// </summary>
    [Serializable]
    public class SiteFieldOverride
    {
        public FieldSO field;
        [Min(0f)] public float densityMultiplier = 1f;
    }

    /// <summary>
    /// A build site ("Quantum Domain"). Exactly one site is the active, live-ECS grid at a time;
    /// inactive sites keep producing via the idle-snapshot mechanism. Field overrides shape each
    /// site's field distribution. site_origin uses the default field set (no overrides).
    /// </summary>
    [CreateAssetMenu(fileName = "New Site", menuName = "MobileIdleBuilder/Site")]
    public class SiteSO : ScriptableObject
    {
        public string id;
        public string displayName;

        [Tooltip("Entropy cost to unlock this site. 0 = unlocked from start (origin).")]
        public long unlockCost;

        [Tooltip("Retired (2026-11-24): the Physics Quantum Domains, made obsolete by worlds and Field Synthesis. " +
                 "Kept in the list so saved site indices stay put; never unlockable, travelled to or paid idle.")]
        public bool retired;

        [Tooltip("Per-field density overrides for this site. Empty = default field set.")]
        public List<SiteFieldOverride> fieldOverrides = new();

        [Tooltip("Base fields (the crew world's ore veins, C2d): always present at these cells, can't be removed or moved. FieldGenerator.EnsureBaseFields adds any that are missing on every grid load.")]
        public List<SiteBaseField> baseFields = new();

        [Tooltip("Base buildings (C5a, the truck dock): added on every grid load when missing, free, never moved or demolished.")]
        public List<SiteBaseBuilding> baseBuildings = new();

        [Tooltip("Crew world (C4a): the cell workers appear at, and go home to when no crew quarters stand (a south-edge cell). Used when hasCrewSpawn.")]
        public bool hasCrewSpawn;
        public Vector2Int crewSpawn;

        [Tooltip("Buildings placed once per run the first time this site's grid loads (Chemistry's Calorimeter). The player may move or demolish them; prestige places them again.")]
        public List<SiteStartingBuilding> startingBuildings = new();
    }

    /// <summary>A base field (ore vein) a site always has, at a fixed cell (C2d).</summary>
    [System.Serializable]
    public class SiteBaseField
    {
        public FieldSO field;
        public int     x;
        public int     y;
    }

    /// <summary>A base building a site always has (C5a): the truck dock at a fixed cell.</summary>
    [System.Serializable]
    public class SiteBaseBuilding
    {
        public string buildingId;
        public int    x;
        public int    y;
    }

    /// <summary>A building a site starts with each run (by BuildingSO id).</summary>
    [System.Serializable]
    public class SiteStartingBuilding
    {
        public string buildingId;
        public int    x;
        public int    y;
        public int    rotation;
    }
}
