using Unity.Entities;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Running count of items a placed entropy sink has burned (EntropySinkSystem adds to it as it drains the
    /// input slots, which it clears the same frame, so a structure can't see the items themselves). Visual only:
    /// not saved; <see cref="CalorimeterStructure"/> reacts to the change between frames.
    /// </summary>
    public struct SinkActivity : IComponentData
    {
        public int Burned;
    }
}
