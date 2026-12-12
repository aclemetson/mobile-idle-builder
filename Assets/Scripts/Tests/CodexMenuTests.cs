using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    /// <summary>#910: Codex tabs and sub-tabs reuse the Recipes panel's, and sorting never loses or doubles an entry.</summary>
    public class CodexMenuTests
    {
        [Test]
        public void EveryCategoryHasARecipesTab()
        {
            foreach (ItemCategory c in Enum.GetValues(typeof(ItemCategory)))
                Assert.Contains(CodexMenu.Slot(c, 1).tab, RecipeMenu.Tabs, c.ToString());
            Assert.Contains(CodexMenu.Slot(null, 0).tab, RecipeMenu.Tabs);
        }

        [Test]
        public void ElementsGetASubTab_OtherTabsDoNot()
        {
            Assert.AreEqual(("elements", "light"),   CodexMenu.Slot(ItemCategory.Element, 6));
            Assert.AreEqual(("elements", "stellar"), CodexMenu.Slot(ItemCategory.Element, 26));
            Assert.AreEqual(("elements", "heavy"),   CodexMenu.Slot(ItemCategory.Element, 92));
            Assert.IsNull(CodexMenu.Slot(ItemCategory.Isotope, 92).sub);
            Assert.IsNull(CodexMenu.Slot(ItemCategory.Organism, 0).sub);
        }

        [Test]
        public void Partition_PutsEveryEntryInExactlyOneSlot_InOrder()
        {
            var entries = new List<(string id, ItemCategory cat, int z)>
            {
                ("up_quark", ItemCategory.Particle, 0),
                ("hydrogen", ItemCategory.Element, 1),
                ("deuterium", ItemCategory.Isotope, 1),
                ("iron", ItemCategory.Element, 26),
                ("helium", ItemCategory.Element, 2),
                ("water", ItemCategory.Molecule, 0),
                ("cell", ItemCategory.CellPart, 0),
            };
            var slots = CodexMenu.Partition(entries, e => CodexMenu.Slot(e.cat, e.z));

            Assert.AreEqual(entries.Count, slots.Values.Sum(l => l.Count), "the total must equal the codex count");
            CollectionAssert.AreEquivalent(entries.Select(e => e.id), slots.Values.SelectMany(l => l).Select(e => e.id));
            CollectionAssert.AreEqual(new[] { "hydrogen", "helium" }, slots["elements/light"].Select(e => e.id), "run order kept");
            CollectionAssert.AreEqual(new[] { "iron" }, slots["elements/stellar"].Select(e => e.id));
            Assert.IsFalse(slots.ContainsKey("elements"), "elements live only in their sub-tabs");
        }

        [Test]
        public void TabsWithEntries_CountsAnElementSubTabAsElements()
        {
            var slots = CodexMenu.Partition(new[] { (ItemCategory.Element, 1), (ItemCategory.Isotope, 1) },
                                            e => CodexMenu.Slot(e.Item1, e.Item2));
            CollectionAssert.AreEquivalent(new[] { "elements", "isotopes" }, CodexMenu.TabsWithEntries(slots));
            CollectionAssert.AreEquivalent(new[] { "light" }, CodexMenu.ElementGroupsWithEntries(slots));
        }

        [Test]
        public void EmptyCodex_HasNoTabs_AndOpensOnTheFirst()
        {
            var slots = CodexMenu.Partition(new List<int>(), _ => ("particles", (string)null));
            Assert.IsEmpty(CodexMenu.TabsWithEntries(slots));
            Assert.AreEqual(RecipeMenu.Tabs[0], MenuTabs.PickTab(null, CodexMenu.TabsWithEntries(slots), RecipeMenu.Tabs));
        }

        [Test]
        public void RememberedTab_WithEntries_IsKept_ElseTheFirstFilledOne()
        {
            var filled = new HashSet<string> { "isotopes", "molecules" };
            Assert.AreEqual("molecules", MenuTabs.PickTab("molecules", filled, RecipeMenu.Tabs));
            Assert.AreEqual("isotopes",  MenuTabs.PickTab("life",      filled, RecipeMenu.Tabs), "never a blank page");
        }
    }
}
