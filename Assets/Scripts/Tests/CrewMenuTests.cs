using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace MobileIdleBuilder.Tests
{
    /// <summary>Owner 2026-12-10: the Crew panel's views in a left rail, sub-tabs that sort by job, Hiring as cards.</summary>
    public class CrewMenuTests
    {
        static readonly string[] Roles =
            { CrewRules.Miner, CrewRules.Smelter, CrewRules.Forger, CrewRules.Operator, CrewRules.Transporter, CrewRules.Loader, CrewRules.Builder };

        [Test]
        public void Hiring_HasAllThenEveryRole()
        {
            var tabs = CrewMenu.RoleTabs(Roles);
            Assert.AreEqual(CrewMenu.All, tabs[0]);
            Assert.AreEqual(Roles.Length + 1, tabs.Count);
        }

        [Test]
        public void Crew_OnlyTheRolesSomeoneHolds()
        {
            var tabs = CrewMenu.RoleTabs(Roles, new HashSet<string> { CrewRules.Builder, CrewRules.Miner });
            CollectionAssert.AreEqual(new[] { CrewMenu.All, CrewRules.Miner, CrewRules.Builder }, tabs, "data order, not the held order");
        }

        [Test]
        public void Filters()
        {
            Assert.IsTrue(CrewMenu.ShowsRole(CrewMenu.All, CrewRules.Miner));
            Assert.IsTrue(CrewMenu.ShowsRole(CrewRules.Miner, CrewRules.Miner));
            Assert.IsFalse(CrewMenu.ShowsRole(CrewRules.Loader, CrewRules.Miner));
            Assert.IsTrue(CrewMenu.ShowsRoute(CrewMenu.Routed, true));
            Assert.IsFalse(CrewMenu.ShowsRoute(CrewMenu.Free, true));
            Assert.IsTrue(CrewMenu.ShowsRoute(CrewMenu.All, false));
            Assert.IsFalse(CrewMenu.ShowsWaiting(CrewMenu.Moving));
            Assert.IsFalse(CrewMenu.ShowsMoving(CrewMenu.Waiting));
            Assert.IsTrue(CrewMenu.ShowsWaiting(CrewMenu.All) && CrewMenu.ShowsMoving(CrewMenu.All));
        }

        [Test]
        public void Pick_FallsBackToAll_WhenTheRoleIsGone()
        {
            var tabs = CrewMenu.RoleTabs(Roles, new HashSet<string> { CrewRules.Miner });
            Assert.AreEqual(CrewRules.Miner, CrewMenu.Pick(CrewRules.Miner, tabs));
            Assert.AreEqual(CrewMenu.All, CrewMenu.Pick(CrewRules.Loader, tabs));
            Assert.AreEqual(CrewMenu.All, CrewMenu.Pick(null, tabs));
        }

        [Test]
        public void EveryRole_HasAPluralTabAndABlurb()
        {
            foreach (var r in Roles)
            {
                StringAssert.EndsWith("s", CrewMenu.TabLabel(r), r);
                Assert.IsNotEmpty(CrewMenu.RoleBlurb(r), r);
            }
        }

        [Test]
        public void Uxml_TheTabsSitInAMenuBody_BesideTheLists()
        {
            var root = UnityEditor.AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/GameHUD.uxml").Instantiate();
            var body = root.Q("crew-body");
            Assert.IsNotNull(body);
            Assert.IsTrue(body.ClassListContains("menu-body"), "a rail on the left in landscape, like the Builder");
            Assert.AreSame(body, root.Q("crew-tabs").parent);
            var main = root.Q("crew-main");
            Assert.AreSame(body, main.parent);
            foreach (var list in new[] { "crew-list", "crew-jobs-list", "crew-routes-list" })
                Assert.AreSame(main, root.Q(list).parent, list);
        }
    }
}
