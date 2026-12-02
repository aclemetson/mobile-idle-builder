using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// HUD rules during the tutorial (owner, 2026-12-01): Free Rewards wait for the first prestige, and the belt-tool
    /// button lifts above the tutorial hint instead of covering it.
    /// </summary>
    [TestFixture]
    public class TutorialHudGatesTests
    {
        [TestCase(true,  false, false, TestName = "Rewards_HiddenDuringTheTutorialRun")]
        [TestCase(true,  true,  true,  TestName = "Rewards_ShownAfterTheFirstPrestige")]
        [TestCase(false, true,  false, TestName = "Rewards_HiddenWhenAdsAreOff")]
        public void RewardsVisible(bool adsEnabled, bool firstRunDone, bool expected) =>
            Assert.AreEqual(expected, HUDController.RewardsVisible(adsEnabled, firstRunDone));

        [Test]
        public void BeltButton_RestsWhenNoHintShows()
        {
            Assert.AreEqual(ConveyorToggle.RestingBottom, ConveyorToggle.BottomAbove(0f));
            Assert.AreEqual(ConveyorToggle.RestingBottom, ConveyorToggle.BottomAbove(-5f));
        }

        [Test]
        public void BeltButton_LiftsAboveTheHint()
        {
            // A two-line hint banner whose top sits 70 px up from the bottom: the button clears it by the gap.
            Assert.AreEqual(70f + ConveyorToggle.HintGap, ConveyorToggle.BottomAbove(70f));
        }

        [Test]
        public void BeltButton_NeverDropsBelowItsRestingSpot()
        {
            Assert.AreEqual(ConveyorToggle.RestingBottom, ConveyorToggle.BottomAbove(1f));
        }
    }
}
