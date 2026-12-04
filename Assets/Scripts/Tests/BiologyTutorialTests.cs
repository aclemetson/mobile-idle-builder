using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// The Biology tutorial's glowing tiles: free, inside the start area, and close enough for everything to feed.
    /// </summary>
    public class BiologyTutorialTests
    {
        [TearDown] public void ClearSpots() => TutorialRouteGuide.ClearActiveSpots();

        static TutorialStepDef[] Steps()
        {
            var world = Resources.Load<WorldDatabaseSO>("WorldDatabase").allWorlds
                .Single(w => w != null && w.id == WorldGate.Biology);
            Assert.IsNotNull(world.tutorialFlow, "Biology has its own tutorial: run Import Game Data");
            return world.tutorialFlow.steps;
        }

        static Vector2Int SpotOf(string stepId)
        {
            string target = Steps().Single(s => s.id == stepId).onEnter.highlightTarget;
            if (TutorialRouteGuide.TryParseSpots(target, out _, out var spots)) return spots.Single().Anchor;
            var xy = target.Substring("cells:".Length).Split(',');
            return new Vector2Int(int.Parse(xy[0]), int.Parse(xy[1]));
        }

        [Test]
        public void EverySpot_IsFree_AndEveryBuildingReachesItsFood()
        {
            var demon = new RectInt(9, 9, 3, 3);
            var ids   = new[] { "bio_place_sugar", "bio_place_atp", "bio_place_synth", "bio_place_peptides", "bio_place_synth_2", "bio_place_assembler" };
            var spots = ids.Select(SpotOf).ToList();
            CollectionAssert.AllItemsAreUnique(spots);
            foreach (var s in spots)
            {
                Assert.IsTrue(BuildAreaRules.Area(0, 22, 22).Contains(s), $"{s}");
                Assert.IsFalse(demon.Contains(s), $"{s}");
            }

            void Feeds(string food, string eater, string building)
            {
                var so = Resources.Load<BuildingDatabaseSO>("BuildingDatabase").allBuildings.Single(b => b != null && b.id == building);
                Vector2Int f = SpotOf(food), e = SpotOf(eater);
                Assert.IsTrue(PowerCoverageMath.FootprintWithinRadius(e.x, e.y, e.x, e.y, f.x, f.y, f.x, f.y, so.reachTiles), $"{food} -> {eater}");
            }
            Feeds("bio_place_sugar",    "bio_place_synth",     "biosynthesizer");
            Feeds("bio_place_peptides", "bio_place_synth_2",   "biosynthesizer");
            Feeds("bio_place_synth",    "bio_place_assembler", "cell_assembler");
            Feeds("bio_place_synth_2",  "bio_place_assembler", "cell_assembler");
        }

        // After a prestige the world is still open but its research is not: the player is sent to study it again.
        [Test]
        public void BuildingStepsComeAfterTheResearchThatOpensThem()
        {
            var ids = Steps().Select(s => s.id).ToList();
            int Research(string id) => ids.IndexOf(Steps().Single(s => s.advanceCondition?.researchId == id).id);
            Assert.Less(Research("biology_lab"),       ids.IndexOf("bio_place_sugar"));
            Assert.Less(Research("bio_proteins"),      ids.IndexOf("bio_place_peptides"));
            Assert.Less(Research("bio_glycoproteins"), ids.IndexOf("bio_place_assembler"));
        }

        // The grants must cover what each part of the tutorial asks the player to buy.
        [Test]
        public void TheGrants_CoverEverythingTheTutorialAsksFor()
        {
            var buildings = Resources.Load<BuildingDatabaseSO>("BuildingDatabase").allBuildings.Where(b => b != null).ToDictionary(b => b.id);
            var research  = Resources.Load<ResearchDatabaseSO>("ResearchDatabase").allResearch.Where(r => r != null).ToDictionary(r => r.id);
            var site      = Resources.Load<SiteDatabaseSO>("SiteDatabase").allSites.Single(s => s != null && s.id == "site_bio_lab");
            long money = 0;
            foreach (var s in Steps())
            {
                var c = s.advanceCondition;
                string pulse = s.onEnter?.pulseButtonId ?? "";
                if (c.type == ConditionType.FieldPurchasedMin) money -= site.fieldOverrides.Single(o => o.field.id == c.fieldId).field.purchaseCostBase;
                if (c.type == ConditionType.BuildingMin)       money -= buildings[pulse.Substring("btn-place-".Length)].entropyCost;
                if (c.type == ConditionType.ResearchUnlocked && c.researchId != "biology_lab") money -= research[c.researchId].costBaseCurrency;
                Assert.GreaterOrEqual(money, 0, s.id);
                money += s.rewardEntropy;
            }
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
