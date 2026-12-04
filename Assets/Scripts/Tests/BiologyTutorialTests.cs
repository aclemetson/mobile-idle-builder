using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// The Biology tutorial glows a tile for the first Biosynthesizer, close enough to eat from the Sugar Pool.
    /// </summary>
    public class BiologyTutorialTests
    {
        // site_bio_lab's seeded layout. The other two Sugar Pools are outside the start area.
        static readonly Vector2Int SugarPool = new(3, 3);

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
        public void TheBiosynthesizersSpot_IsInTheStartArea_AndReachesTheSugarPool()
        {
            var synth = SpotOf("bio_place_synth", "biosynthesizer").Anchor;
            var so    = Resources.Load<BuildingDatabaseSO>("BuildingDatabase").allBuildings.Single(b => b != null && b.id == "biosynthesizer");
            Assert.IsTrue(BuildAreaRules.Area(0, 22, 22).Contains(synth));
            Assert.AreNotEqual(SugarPool, synth);
            Assert.IsTrue(PowerCoverageMath.FootprintWithinRadius(synth.x, synth.y, synth.x, synth.y,
                SugarPool.x, SugarPool.y, SugarPool.x, SugarPool.y, so.reachTiles));
        }

        // After a prestige the world is still open but its research is not: the player is sent to study it again.
        [Test]
        public void BuildingStepsComeAfterTheResearchThatOpensThem()
        {
            var ids = Steps().Select(s => s.id).ToList();
            var research = Steps().Single(s => s.advanceCondition?.type == ConditionType.ResearchUnlocked);
            Assert.AreEqual("biology_lab", research.advanceCondition.researchId);
            Assert.Less(ids.IndexOf(research.id), ids.IndexOf("bio_place_synth"));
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
