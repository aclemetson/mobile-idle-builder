using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.UIElements;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// The building card's header facts (owner 2026-12-10): condition, the role needed and the work sit beside the
    /// subtitle, so the Crew tab's scroll starts at Hauling priority.
    /// </summary>
    public class CardHeaderFactsTests
    {
        [Test]
        public void Facts_JoinOnOneLine_OrNothing()
        {
            Assert.AreEqual("", HUDBuildingInspectorSubController.FactsText(new List<string>()));
            Assert.AreEqual("", HUDBuildingInspectorSubController.FactsText(null));
            Assert.AreEqual("Condition 99%  ·  Needs: Miner",
                HUDBuildingInspectorSubController.FactsText(new List<string> { "Condition 99%", "Needs: Miner" }));
        }

        [Test]
        public void Condition_IsShortInTheHeader()
        {
            Assert.AreEqual("Condition 72%", CrewText.ConditionFact(72f));
            Assert.AreEqual("Broken", CrewText.ConditionFact(0f));
        }

        [Test]
        public void TheHeader_HasTheFactsBesideTheSubtitle()
        {
            var tree = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/GameHUD.uxml");
            var root = tree.Instantiate();
            var facts = root.Q<Label>("inspector-building-facts");
            Assert.IsNotNull(facts);
            Assert.AreSame(root.Q<Label>("inspector-building-subtitle").parent, facts.parent, "same line as the subtitle");
        }
    }
}
