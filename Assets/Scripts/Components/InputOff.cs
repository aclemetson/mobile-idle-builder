using Unity.Entities;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The player switched this building off (the inspector's On checkbox): it takes no new input from belts,
    /// streams or living-world feeding, so the items flow on to other buildings (or the Demon). It still finishes
    /// what is already in its buffers. Saved per building (BuildingSaveData.inputOff).
    /// </summary>
    public struct InputOff : IComponentData { }
}
