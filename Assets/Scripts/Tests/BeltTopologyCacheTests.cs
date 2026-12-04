using NUnit.Framework;
using Unity.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// <see cref="ConveyorSystem"/> keeps its cell lookups between frames (#277): an unchanged factory never rebuilds
    /// them, and anything the player changes is seen on the next frame, data rewritten in place included.
    /// </summary>
    public class BeltTopologyCacheTests
    {
        const int East = 1, Item = 7;
        World         _world;
        EntityManager _em;
        SystemHandle  _system;
        double        _time;

        [SetUp]
        public void SetUp()
        {
            _world  = new World("BeltTopologyCacheTests");
            _em     = _world.EntityManager;
            _system = _world.GetOrCreateSystem<ConveyorSystem>();
            _time   = 0;
        }

        [TearDown]
        public void TearDown() => _world.Dispose();

        int Builds => _world.Unmanaged.GetUnsafeSystemRef<ConveyorSystem>(_system).TopologyBuilds;

        void Frames(int n)
        {
            for (int i = 0; i < n; i++)
            {
                _time += 0.1;
                _world.SetTime(new TimeData(_time, 0.1f));
                _system.Update(_world.Unmanaged);
            }
        }

        Entity Belt(int x, int y, bool head = true)
        {
            var e = _em.CreateEntity(typeof(ConveyorSegmentData), typeof(GridPosition), typeof(ConveyorItem));
            _em.SetComponentData(e, new GridPosition { Cell = new int2(x, y) });
            _em.SetComponentData(e, new ConveyorSegmentData
                { Cell = new int2(x, y), EntryDir = East, ExitDir = East, TransportTime = 1f, IsChainHead = head });
            return e;
        }

        // A one-tile building taking items from the west.
        Entity Building(int x, int y)
        {
            var e = _em.CreateEntity(typeof(BuildingData), typeof(GridPosition), typeof(BuildingInventoryConfig),
                                     typeof(BuildingInputSlot), typeof(PlacedPortData));
            _em.SetComponentData(e, new BuildingInventoryConfig { InputCapacity = 50, OutputCapacity = 50 });
            MoveTo(e, x, y);
            return e;
        }

        void MoveTo(Entity e, int x, int y)
        {
            _em.SetComponentData(e, new GridPosition { Cell = new int2(x, y) });
            var ports = _em.GetBuffer<PlacedPortData>(e);
            ports.Clear();
            ports.Add(new PlacedPortData { PortType = (int)PortType.Input, CellX = x, CellY = y, Facing = East });
        }

        int Held(Entity building) => SlotBufferUtils.TotalInInputBuffer(_em.GetBuffer<BuildingInputSlot>(building));

        [Test]
        public void MovingItems_NeverRebuildTheLookups()
        {
            var first = Belt(0, 0);
            var last  = Belt(1, 0, head: false);
            var s = _em.GetComponentData<ConveyorSegmentData>(first); s.NextSegment = last;  _em.SetComponentData(first, s);
            var t = _em.GetComponentData<ConveyorSegmentData>(last);  t.PrevSegment = first; _em.SetComponentData(last, t);
            var b = Building(2, 0);
            for (int i = 0; i < 5; i++)
            {
                ConveyorItems.Add(_em, first, Item, 0f);
                Frames(30);
            }
            Assert.AreEqual(5, Held(b));
            Assert.AreEqual(1, Builds);
        }

        [Test]
        public void ABuildingMovedInPlace_IsFedAtItsNewSpot()
        {
            var belt = Belt(0, 0);
            var b    = Building(5, 5);
            ConveyorItems.Add(_em, belt, Item, 1f);
            Frames(5);
            Assert.AreEqual(0, Held(b));

            MoveTo(b, 1, 0);
            Frames(10);
            Assert.AreEqual(1, Held(b));
            Assert.AreEqual(2, Builds);
        }

        [Test]
        public void BeltsRelinkedPlacedOrRemoved_AreSeen()
        {
            var first = Belt(0, 0);
            Frames(2);
            var last = Belt(1, 0, head: false);                                   // placed
            Frames(2);
            Assert.AreEqual(2, Builds);

            var s = _em.GetComponentData<ConveyorSegmentData>(first);             // relinked in place
            s.NextSegment = last;
            _em.SetComponentData(first, s);
            ConveyorItems.Add(_em, first, Item, 1f);
            Frames(2);
            Assert.AreEqual(3, Builds);
            Assert.AreEqual(1, _em.GetBuffer<ConveyorItem>(last).Length);

            s.NextSegment = Entity.Null;                                          // removed
            _em.SetComponentData(first, s);
            _em.DestroyEntity(last);
            Assert.DoesNotThrow(() => Frames(2));
            Assert.AreEqual(4, Builds);
        }
    }
}
