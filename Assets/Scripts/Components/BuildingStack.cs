using Unity.Entities;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Physics lattice L3: a stackable building (BuildingSO.stackCap above 1) is one entity however many layers it has.
    /// Height = layers (1 = a single building); Level = its stack efficiency upgrade (1 = 80% of the layers' time and
    /// power, up to 50%). See <see cref="StackRules"/>. Saved as BuildingSaveData.stackHeight / stackLevel.
    /// </summary>
    public struct BuildingStack : IComponentData
    {
        public int Height;
        public int Level;
    }
}
