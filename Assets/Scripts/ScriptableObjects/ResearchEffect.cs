using System;
using System.Globalization;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Kinds of research effect. Values of one type add up across unlocked research. New values go at the end: the
    /// research assets store the type as a number.
    /// </summary>
    public enum ResearchEffectType
    {
        /// <summary>Belt speed, +fraction (Transportation I-X: 0.2 each).</summary>
        ConveyorSpeed,
        /// <summary>Raises the largest stream stack (Chemistry) by this many: Gas Compression adds 4, so stacks of 1-5.</summary>
        StreamStack,
        /// <summary>Building capacity levels opened above level 1 (Surplus Containment I-V: 1 each, so level 2..6).</summary>
        CapacityLevel,
        /// <summary>Tiles an overpass may cross (Overpasses I: 4, II-V: 2 each, so 4..12).</summary>
        OverpassSpan,
        /// <summary>Item value, +fraction of the base price (Appraisal I-X: 0.2 each).</summary>
        ItemValue,
        /// <summary>Rings of 2 tiles added to the buildable area (Grid Expansion I-IV: 1 each, 12x12 to 20x20).</summary>
        BuildArea,
        /// <summary>More ATP floating on Biology's map (ATP Reserves I-V: 5 each, so 10 to 35).</summary>
        AtpCapacity,
        /// <summary>ATP harvesters in Biology, +fraction (Complex Cells: 1, so twice as fast).</summary>
        AtpSpeed,
        /// <summary>Physics lattice L3: Fusion Reactor stack height above 1 (Fusion Stacking I-IV: 1 each, so 2 to 5).</summary>
        FusionStack,
        /// <summary>Physics lattice L4: spallation stacks (cap 5).</summary>
        SpallationStack,
        /// <summary>Physics lattice L4: decay stacks (cap 6).</summary>
        DecayStack,
        /// <summary>Belt Filters (2026-12-08): the side boxes on a belt split can name an item. Any value above 0 unlocks.</summary>
        BeltFilters,
        /// <summary>Crew world (C6c): wear reduction, a fraction of the wear rate (Preventive Maintenance I-III: 0.2 each, so 20/40/60%, not compounded).</summary>
        CrewWearReduction,
    }

    /// <summary>Whether Belt Filters is researched (the side boxes on the belt split card work).</summary>
    public static class BeltFilterGate
    {
        /// <summary>True once the Belt Filters research is done (this run).</summary>
        public static bool Unlocked =>
            ResearchService.Instance != null && ResearchService.Instance.GetEffectTotal(ResearchEffectType.BeltFilters) > 0f;

        /// <summary>Tapping a box before the research.</summary>
        public static string LockedMessage =>
            Loc.Ui("Research Belt Filters (Improvements, after Neon Burning) to choose which item goes each way.");
    }

    /// <summary>One effect of a research node. Values of the same type add up across unlocked research.</summary>
    [Serializable]
    public struct ResearchEffect
    {
        public ResearchEffectType type;
        public float value;
    }

    /// <summary>Player-facing text for research effects.</summary>
    public static class ResearchEffectText
    {
        public static string Describe(ResearchEffect effect)
        {
            switch (effect.type)
            {
                case ResearchEffectType.ConveyorSpeed:
                    return Loc.Ui("+{0}% belt speed", Percent(effect.value));
                case ResearchEffectType.StreamStack:
                    return Loc.Ui("Stack stream items up to {0} high", StreamStackRules.Clamp(1 + (int)effect.value));
                case ResearchEffectType.CapacityLevel:
                    return Loc.Ui("+{0} building capacity level", (int)effect.value);
                case ResearchEffectType.OverpassSpan:
                    return Loc.Ui("+{0} overpass tiles", (int)effect.value);
                case ResearchEffectType.ItemValue:
                    return Loc.Ui("+{0}% item value", Percent(effect.value));
                case ResearchEffectType.BuildArea:
                    return Loc.Ui("Buildable area +{0} tiles wide and tall", 2 * (int)effect.value);
                case ResearchEffectType.AtpCapacity:
                    return Loc.Ui("+{0} ATP on the map", (int)effect.value);
                case ResearchEffectType.AtpSpeed:
                    return Loc.Ui("+{0}% ATP from harvesters", Percent(effect.value));
                case ResearchEffectType.FusionStack:
                case ResearchEffectType.SpallationStack:
                case ResearchEffectType.DecayStack:
                    return Loc.Ui("Stacks +{0} layer higher", (int)effect.value);
                case ResearchEffectType.BeltFilters:
                    return Loc.Ui("Belt splits sort items");
                case ResearchEffectType.CrewWearReduction:
                    return Loc.Ui("Buildings wear {0}% slower", Percent(effect.value));
                default:
                    return effect.type + " " + effect.value.ToString(CultureInfo.InvariantCulture);
            }
        }

        private static string Percent(float fraction) =>
            Math.Round(fraction * 100f, 1).ToString("0.#", CultureInfo.InvariantCulture);
    }
}
