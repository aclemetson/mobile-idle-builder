using Unity.Entities;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Present on a building that requires power to operate (BuildingSO.requiresPower).
    /// DrawEV is the nameplate eV draw for the building's current upgrade level, baked at
    /// placement / re-baked on upgrade, and the live draw used by PowerGridSystem.
    /// </summary>
    public struct PowerConsumer : IComponentData
    {
        public float DrawEV;
    }
}
