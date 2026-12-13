using Unity.Entities;

namespace MobileIdleBuilder
{
    /// <summary>
    /// A crew-world building's power (C6a). Written by <see cref="CrewService"/> on crew-world buildings that run a recipe or
    /// harvest, a few times a second, from <see cref="CrewPower.Solve"/>: <see cref="Ratio"/> is the share of full speed its power
    /// network gives it: 1 for a building with power class 0 (it needs none), min(1, supply / demand) on a network, 0 when it needs
    /// power and sits on no network (or on one with no supply). ProductionSystem and CollectorSystem multiply their speed by it, next
    /// to <see cref="CrewStaff.WorkMult"/>. A building without this component runs as before (every other world).
    /// </summary>
    public struct CrewPowered : IComponentData
    {
        public float Ratio;
    }
}
