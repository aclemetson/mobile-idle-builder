using Unity.Entities;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The player switched this building off (the inspector's On checkbox). It stops altogether (#827): it takes no
    /// new input from belts, streams or living-world feeding (the items flow on to other buildings or the Demon), a
    /// harvester harvests nothing (CollectorSystem), a crafter pauses mid-craft and keeps its progress
    /// (ProductionSystem), an ATP maker makes none (AtpSystem), and the idle forecast counts it as making nothing.
    /// Switched back on, it carries on where it left off. Saved per building (BuildingSaveData.inputOff).
    /// </summary>
    public struct InputOff : IComponentData { }
}
