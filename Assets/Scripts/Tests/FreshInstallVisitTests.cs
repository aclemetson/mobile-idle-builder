using MobileIdleBuilder.Dev;
using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    /// <summary>'tutorial fresh' (g10): a first-install save on the same account, main tutorial from step 0.</summary>
    [TestFixture]
    public class FreshInstallVisitTests
    {
        [Test]
        public void FreshInstall_IsAFirstLaunch_OnTheSameAccount()
        {
            var save = WorldVisit.FreshInstall("player-123", 250);

            Assert.AreEqual("player-123", save.playerId, "cloud sync stays on the same account");
            Assert.AreEqual(250, save.currentRun.baseCurrency, "starting entropy");
            Assert.AreEqual(0, save.prestigeCount);
            Assert.IsEmpty(save.unlockedResearch);
            Assert.IsTrue(save.tutorial.isActive);
            Assert.IsFalse(save.tutorial.hasCompletedFirstRun);
            Assert.AreEqual("", save.tutorial.currentStepId, "step 0");
        }
    }
}
