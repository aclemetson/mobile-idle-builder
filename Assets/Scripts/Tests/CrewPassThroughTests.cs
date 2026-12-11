using NUnit.Framework;
using MobileIdleBuilder.Crew;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Owner 2026-12-10: workers pass through each other (the separation push knocked them off their paths). Movement has no neighbour rule;
    /// only the drawing fans out the workers standing in one cell, so two at one post do not look like one.
    /// </summary>
    public class CrewPassThroughTests
    {
        [Test]
        public void StandOffset_OneWorkerStandsCentred()
        {
            Assert.AreEqual(0f, CrewAgentRenderer.StandOffset(0, 1));
        }

        [Test]
        public void StandOffset_TwoOrThreeStandSideBySide_AroundTheCentre()
        {
            Assert.AreEqual(-CrewAgentRenderer.StandGap / 2f, CrewAgentRenderer.StandOffset(0, 2), 1e-5f);
            Assert.AreEqual(CrewAgentRenderer.StandGap / 2f, CrewAgentRenderer.StandOffset(1, 2), 1e-5f);
            Assert.AreEqual(-CrewAgentRenderer.StandGap, CrewAgentRenderer.StandOffset(0, 3), 1e-5f);
            Assert.AreEqual(0f, CrewAgentRenderer.StandOffset(1, 3), 1e-5f);
        }

        [Test]
        public void StandOffset_ACrowdSqueezesInsideTheCell()
        {
            for (int k = 0; k < 10; k++)
                Assert.LessOrEqual(System.Math.Abs(CrewAgentRenderer.StandOffset(k, 10)), 0.4f + 1e-5f);
        }
    }
}
