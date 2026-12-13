using System.Collections.Generic;
using NUnit.Framework;
using Unity.Entities;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// A belt running past a building's output takes its items (#206), so it is drawn with an arm reaching the
    /// building. The rule matches ConveyorSystem's merge cells.
    /// </summary>
    [TestFixture]
    public class BeltBuildingArmTests
    {
        static readonly Entity Next = new Entity { Index = 7, Version = 1 };

        static ConveyorSegmentData Seg(bool head, bool hasNext) =>
            new ConveyorSegmentData { IsChainHead = head, NextSegment = hasNext ? Next : Entity.Null };

        [Test]
        public void ABeltRunningPast_TakesFromBuildings()
        {
            Assert.IsTrue(ConveyorVisualizer.TakesFromBuildingsAlongside(Seg(head: false, hasNext: true)));
        }

        [Test]
        public void AHeadAndABeltEnd_GetNoExtraArm()
        {
            Assert.IsFalse(ConveyorVisualizer.TakesFromBuildingsAlongside(Seg(head: true,  hasNext: true)));
            Assert.IsFalse(ConveyorVisualizer.TakesFromBuildingsAlongside(Seg(head: false, hasNext: false)));
        }

        [Test]
        public void AddArms_AddsTheBuildingSides_OnceEach_AfterTheBelts()
        {
            int north = (int)OutputDirection.North, south = (int)OutputDirection.South, west = (int)OutputDirection.West;
            var inbound = new List<int> { south };
            ConveyorVisualizer.AddArms(inbound, (1 << north) | (1 << south) | (1 << west));
            CollectionAssert.AreEqual(new[] { south, north, west }, inbound);
        }
    }
}
