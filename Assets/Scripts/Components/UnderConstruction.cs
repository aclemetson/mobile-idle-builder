using Unity.Entities;

namespace MobileIdleBuilder
{
    /// <summary>
    /// A crew-world building that is still a construction site (C6b). Added when the player places a building in the crew world,
    /// removed by the builders (<see cref="CrewHauler"/>) when <see cref="WorkLeft"/> reaches 0. While it is on the entity the building
    /// does nothing: ProductionSystem and CollectorSystem skip it, it is not staffed, draws or supplies no power, is not on the job
    /// board, gives no beds. <see cref="Total"/> is the work it started with (for the progress bar). Saved as
    /// <c>BuildingSaveData.buildWork</c> (the work left; 0 or absent = built).
    /// </summary>
    public struct UnderConstruction : IComponentData
    {
        public float WorkLeft;
        public float Total;
    }
}
