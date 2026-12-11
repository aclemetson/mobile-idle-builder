using Unity.Entities;

namespace MobileIdleBuilder
{
    /// <summary>
    /// How well a crew-world building is staffed (C2c). Written by <see cref="CrewService"/> on crew-world buildings
    /// only (never anywhere else, so nothing outside the crew world changes). <see cref="WorkMult"/> is the sum of the
    /// work units of its non-striking workers of the building's role: 0 means the building does not run (no progress,
    /// no harvest), 1 is today's speed (one level-1 worker), 2 is double. ProductionSystem and CollectorSystem read it.
    /// A building without this component runs as before.
    /// </summary>
    public struct CrewStaff : IComponentData
    {
        public float WorkMult;
    }
}
