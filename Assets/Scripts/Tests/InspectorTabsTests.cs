using NUnit.Framework;
using Tab = MobileIdleBuilder.InspectorTabs.Tab;

namespace MobileIdleBuilder.Tests
{
    /// <summary>The building card's tabs (owner 2026-12-10): which show, in what order, and which opens.</summary>
    [TestFixture]
    public class InspectorTabsTests
    {
        [Test]
        public void OnlyTabsWithContentShow_InTheFixedOrder()
        {
            CollectionAssert.AreEqual(new[] { Tab.Status, Tab.Recipe, Tab.Upgrades, Tab.Info },
                InspectorTabs.Visible(status: true, recipe: true, loop: false, crew: false, upgrades: true, info: true));
            CollectionAssert.AreEqual(new[] { Tab.Status, Tab.Loop, Tab.Info },
                InspectorTabs.Visible(status: true, recipe: false, loop: true, crew: false, upgrades: false, info: true), "a Storage");
        }

        [Test]
        public void ACrewWorldBuilding_HasItsCrewTabBeforeUpgrades()
        {
            CollectionAssert.AreEqual(new[] { Tab.Status, Tab.Recipe, Tab.Crew, Tab.Upgrades, Tab.Info },
                InspectorTabs.Visible(status: true, recipe: true, loop: false, crew: true, upgrades: true, info: true));
            Assert.AreEqual("Crew", InspectorTabs.Label(Tab.Crew, storage: false));
        }

        [Test]
        public void AnEmptyCard_StillHasItsStatusTab()
        {
            CollectionAssert.AreEqual(new[] { Tab.Status }, InspectorTabs.Visible(false, false, false, false, false, false));
        }

        [Test]
        public void AHiddenTab_FallsBackToTheFirstShown()
        {
            var storage = InspectorTabs.Visible(true, false, true, false, false, true);
            Assert.AreEqual(Tab.Loop, InspectorTabs.Resolve(Tab.Loop, storage));
            Assert.AreEqual(Tab.Status, InspectorTabs.Resolve(Tab.Recipe, storage), "a Storage has no Recipe tab");
            Assert.AreEqual(Tab.Upgrades, InspectorTabs.Resolve(Tab.Status, new[] { Tab.Upgrades, Tab.Info }));
        }

        [Test]
        public void TheLoopTab_IsNamedForWhatItHolds()
        {
            Assert.AreEqual("Loop", InspectorTabs.Label(Tab.Loop, storage: true));
            Assert.AreEqual("Filter", InspectorTabs.Label(Tab.Loop, storage: false));
            Assert.AreEqual("Status", InspectorTabs.Label(Tab.Status, storage: false));
        }

        [Test]
        public void TheCardRemembersTheLastTab_PerBuildingType()
        {
            var memory = new InspectorTabs.Memory();
            Assert.AreEqual(Tab.Status, memory.Get("roaster"), "first open");
            memory.Set("roaster", Tab.Upgrades);
            Assert.AreEqual(Tab.Upgrades, memory.Get("roaster"));
            Assert.AreEqual(Tab.Status, memory.Get("combustor"), "another type keeps its own");
            memory.Set(null, Tab.Info);
            Assert.AreEqual(Tab.Status, memory.Get(null));
        }
    }
}
