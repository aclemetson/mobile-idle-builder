using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// The Biology tutorial glows a fixed layout: a Harvester on the Sugar Pool the player can reach at the start, and
    /// a Biosynthesizer turned so one belt runs in from the Harvester and one runs out to Maxwell's Demon.
    /// </summary>
    public class BiologyTutorialTests
    {
        // site_bio_lab's seeded layout. The other two Sugar Pools are outside the start area.
        static readonly Vector2Int SugarPool = new(3, 3);
        static readonly RectInt    Demon     = new(9, 9, 3, 3);

        [TearDown] public void ClearSpots() => TutorialRouteGuide.ClearActiveSpots();

        static TutorialStepDef[] Steps()
        {
            var world = Resources.Load<WorldDatabaseSO>("WorldDatabase").allWorlds
                .Single(w => w != null && w.id == WorldGate.Biology);
            Assert.IsNotNull(world.tutorialFlow, "Biology has its own tutorial: run Import Game Data");
            return world.tutorialFlow.steps;
        }

        static TutorialRouteGuide.Spot SpotOf(string stepId, string building)
        {
            var step = Steps().Single(s => s.id == stepId);
            Assert.IsTrue(TutorialRouteGuide.TryParseSpots(step.onEnter.highlightTarget, out var key, out var spots), stepId);
            Assert.AreEqual(building, key);
            return spots.Single();
        }

        [Test]
        public void Layout_FitsTheStartArea_AndTheBeltsRunStraight()
        {
            var harvester = SpotOf("bio_place_harvester", "organic_harvester");
            var synth     = SpotOf("bio_place_synth", "biosynthesizer");
            var area      = BuildAreaRules.Area(0, 22, 22);
            Assert.AreEqual(SugarPool, harvester.Anchor);
            Assert.IsTrue(area.Contains(harvester.Anchor) && area.Contains(synth.Anchor));

            var start = TutorialRouteGuide.OutputFront(harvester.Anchor, (OutputDirection)harvester.Orientation);
            var so    = Resources.Load<BuildingDatabaseSO>("BuildingDatabase").allBuildings.Single(b => b != null && b.id == "biosynthesizer");
            foreach (var port in so.ports)
            {
                var (cell, facing) = PortUtils.TransformPort(port, Vector2Int.one, flipped: false, rotation: synth.Orientation);
                bool input = port.portType == PortType.Input;
                var front  = synth.Anchor + (input ? TutorialRouteGuide.InputFront(cell, facing) : TutorialRouteGuide.OutputFront(cell, facing));
                Assert.IsTrue(area.Contains(front), $"{port.portType} belt tile {front} is buildable");
                if (input) Assert.IsTrue(front.y == start.y && front.x > start.x, $"{start} runs straight to {front}");
                else       Assert.IsTrue(front.x >= Demon.xMin && front.x < Demon.xMax && front.y < Demon.yMin, $"{front} runs straight up to the Demon");
            }
        }

        // After a prestige the world is still open but its research is not: the player is sent to study it again.
        [Test]
        public void BuildingStepsComeAfterTheResearchThatOpensThem()
        {
            var ids = Steps().Select(s => s.id).ToList();
            var research = Steps().Single(s => s.advanceCondition?.type == ConditionType.ResearchUnlocked);
            Assert.AreEqual("biology_lab", research.advanceCondition.researchId);
            Assert.Less(ids.IndexOf(research.id), ids.IndexOf("bio_place_harvester"));
        }

        // Closing a step's dialogue used to clear the step's own glow and the orientation of its spot.
        [Test]
        public void ADialogueWithoutAHighlight_KeepsTheStepsSpot()
        {
            var go = new GameObject("overlay");
            try
            {
                var overlay     = go.AddComponent<TutorialOverlayController>();
                var highlighter = go.AddComponent<TutorialHighlighter>();
                const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
                typeof(TutorialOverlayController).GetField("tutorialHighlighter", Private).SetValue(overlay, highlighter);
                TutorialRouteGuide.SetActiveSpots("biosynthesizer", new[] { new TutorialRouteGuide.Spot(new Vector2Int(9, 3), 2) });

                typeof(TutorialOverlayController).GetMethod("OnHighlightRequested", Private).Invoke(overlay, new object[] { "" });

                Assert.IsTrue(TutorialRouteGuide.TryActiveOrientation("biosynthesizer", null, out int r));
                Assert.AreEqual(2, r);
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
