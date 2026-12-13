using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// The HUD power strip in the crew world (owner 2026-12-10): it showed the coal plants' supply with 0 used, because crew buildings draw
    /// through the plants' own networks. It now reads <see cref="CrewService.TryGetPowerTotals"/>.
    /// </summary>
    public class CrewPowerStripTests
    {
        static CrewService.PowerTotals T(float demand, float supply, int unpowered = 0, int shortNets = 0) =>
            new CrewService.PowerTotals { Demand = demand, Supply = supply, Unpowered = unpowered, ShortNetworks = shortNets };

        [Test]
        public void ShowsUsedOverMade()
        {
            Assert.AreEqual("⚡ 120 / 200 kW", HUDStatusBarController.CrewPowerText(T(120f, 200f)), "the crew world reads kW (owner 2026-12-10)");
            Assert.AreEqual("⚡ No power", CrewText.PowerStrip(0f, 0f));
            Assert.IsFalse(HUDStatusBarController.CrewPowerWarns(T(120f, 200f)));
        }

        [Test]
        public void WarnsForAShortNetwork_OrABuildingWithNoNetwork()
        {
            Assert.IsTrue(HUDStatusBarController.CrewPowerWarns(T(80f, 200f, shortNets: 1)), "one network short even though the totals look fine");
            string text = HUDStatusBarController.CrewPowerText(T(80f, 200f, unpowered: 2));
            StringAssert.StartsWith("⚠", text);
            StringAssert.Contains("2 unpowered", text);
        }
    }
}
