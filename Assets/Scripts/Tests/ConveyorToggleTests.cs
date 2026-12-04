using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// #649: the round belt-tool button on the HUD replaces the Builder's Conveyor Belt card. Its name, when it
    /// shows, the tutorial that points at it, and the HUD markup.
    /// </summary>
    public class ConveyorToggleTests
    {
        static TutorialStepDef Step(string pulse = null, ConditionType? advance = null) => new TutorialStepDef
        {
            onEnter          = new TutorialOnEnter { pulseButtonId = pulse },
            advanceCondition = advance.HasValue ? new TutorialConditionDef { type = advance.Value } : null,
        };

        [Test]
        public void ButtonName_IsTheOldBuilderCardName_SoTutorialDataStillPointsAtIt()
            => Assert.AreEqual("btn-place-conveyor", ConveyorToggle.ButtonName);

        [Test]
        public void FirstBeltStep_IsTheFirstStepThatPulsesTheButton()
        {
            var steps = new[] { Step("btn-buildings"), Step(), Step("btn-place-conveyor"), Step("btn-place-conveyor") };
            Assert.AreEqual(2, ConveyorToggle.FirstBeltStep(steps));
        }

        [Test]
        public void FirstBeltStep_AlsoCountsAStepThatWaitsForABelt()
        {
            var steps = new[] { Step(), Step(null, ConditionType.ConveyorLinked), Step("btn-place-conveyor") };
            Assert.AreEqual(1, ConveyorToggle.FirstBeltStep(steps));
        }

        [Test]
        public void FirstBeltStep_NoneOrNoSteps()
        {
            Assert.AreEqual(-1, ConveyorToggle.FirstBeltStep(null));
            Assert.AreEqual(-1, ConveyorToggle.FirstBeltStep(new[] { Step("btn-research"), null }));
        }

        [TestCase(true,  true,  5,  10, false, TestName = "MainTutorial_BeforeTheFirstBeltStep_Hidden")]
        [TestCase(true,  true,  10, 10, true,  TestName = "MainTutorial_AtTheFirstBeltStep_Shown")]
        [TestCase(true,  true,  -1, 10, false, TestName = "MainTutorial_NotStarted_Hidden")]
        [TestCase(true,  true,  3,  -1, true,  TestName = "MainTutorial_WithoutABeltStep_Shown")]
        [TestCase(false, true,  0,  10, true,  TestName = "TutorialDoneOrSkipped_Shown")]
        [TestCase(true,  false, 0,  10, true,  TestName = "WorldTutorial_NeverHides")]
        public void BeltsUnlocked(bool active, bool mainFlow, int step, int firstBelt, bool expected)
            => Assert.AreEqual(expected, ConveyorToggle.BeltsUnlocked(active, mainFlow, step, firstBelt));

        [TestCase(true,  false, false, true)]
        [TestCase(false, false, false, false)]
        [TestCase(true,  true,  false, false)]
        [TestCase(true,  false, true,  false)]
        public void Visible_HidesDuringOtherWorldModes(bool unlocked, bool placing, bool deconstructing, bool expected)
            => Assert.AreEqual(expected, ConveyorToggle.Visible(unlocked, placing, deconstructing));

        [Test]
        public void Tooltip_FollowsTheWorld()
        {
            Assert.AreEqual("Conveyor Belt", ConveyorToggle.Tooltip(false));
            Assert.AreEqual("Channel", ConveyorToggle.Tooltip(true));
        }

        [Test]
        public void Hud_HasTheRoundButton_WithTheBeltIcon_OutsideTheDrawerAndPanels()
        {
            var root = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/GameHUD.uxml").CloneTree();
            var btn = root.Q<Button>(ConveyorToggle.ButtonName);
            Assert.IsNotNull(btn, "the belt-tool button must be in the HUD");
            Assert.IsTrue(btn.ClassListContains("conveyor-toggle"));
            Assert.IsTrue(btn.ClassListContains(UIInputBlocker.MarkerClass), "a tap on it must not reach the map");
            Assert.IsTrue(btn.ClassListContains("hidden"), "hidden until the HUD knows belts are open");
            Assert.IsNotNull(btn.Q<GlyphIcon>());
            Assert.AreEqual(GlyphIcon.Kind.Belt, btn.Q<GlyphIcon>().Icon);
            Assert.IsNull(root.Q("left-drawer").Q(ConveyorToggle.ButtonName));
            for (var e = btn.parent; e != null; e = e.parent)
                Assert.IsFalse(e.ClassListContains("slide-panel"), "it must not sit in a closable panel");
            // The tutorial pulse now lands on the button itself, not on the drawer or the Builder.
            Assert.AreSame(btn, TutorialPulseResolver.Resolve(root, ConveyorToggle.ButtonName));
        }

        [Test]
        public void OpenMenu_CoversTheButton_AndTheTutorialPointsAtItsCloseButton()
        {
            var root = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/GameHUD.uxml").CloneTree();
            var btn = root.Q<Button>(ConveyorToggle.ButtonName);
            root.Query(className: "slide-panel").ForEach(panel =>
                Assert.Less(btn.parent.IndexOf(btn), btn.parent.IndexOf(panel), $"{panel.name} must draw over the belt button"));

            root.Q("research-panel").RemoveFromClassList("hidden");
            Assert.AreSame(root.Q("btn-close-research"), TutorialPulseResolver.Resolve(root, ConveyorToggle.ButtonName));
        }

        [Test]
        public void MainTutorial_HasABeltStep_AndItsHintNamesTheButton()
        {
            var flow = AssetDatabase.LoadAssetAtPath<TutorialFlowSO>("Assets/Data/tutorial/tutorial_flow.asset");
            Assert.IsNotNull(flow);
            int first = ConveyorToggle.FirstBeltStep(flow.steps);
            Assert.GreaterOrEqual(first, 0, "the main tutorial teaches belts");
            StringAssert.Contains("belt button", flow.steps[first].hintText);
        }

        [Test]
        public void TutorialText_NoLongerSendsPlayersToTheBuilderForBelts()
        {
            string json = File.ReadAllText(Path.Combine(Application.dataPath, "Data/game_data.json"));
            Assert.IsFalse(json.Contains("Place on Conveyor Belt"));
            Assert.IsFalse(json.Contains("Conveyor Belt card"));
        }
    }
}
