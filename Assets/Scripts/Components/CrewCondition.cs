using Unity.Entities;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The wear of a built crew-world building (C6c; docs/agents/tasks/archive/crew-c6c-wear-maintenance.md): 100 = as new, 0 = broken. Added by
    /// <see cref="CrewService"/> to the buildings that wear (<see cref="CrewWear.Wears"/>) once they are built, so a site, a vein, a pole, a pile,
    /// the quarters and the lab never carry it. ProductionSystem and CollectorSystem read it beside <see cref="CrewStaff"/> and
    /// <see cref="CrewPowered"/> (<see cref="CrewWear.Factor"/>); a plant's supply and the dock's load rate are multiplied by it too. Saved as
    /// <c>BuildingSaveData.crewWear</c> (100 - Value; 0 or absent = new, so every older save loads at 100%).
    /// </summary>
    public struct CrewCondition : IComponentData
    {
        public float Value;
    }
}
