using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Per-world Grid Expansion (P6, 2026-12-02, scripts/research_tracks.py): every world has its own four-level line,
    /// so every world starts on the 14x14, and the Chemistry tutorial layout (scripts/chemistry_layout_shift.py) fits
    /// inside that start area. Reads the generated ResearchDatabase / WorldDatabase / SiteDatabase.
    /// </summary>
    [TestFixture]
    public class WorldGridExpansionTests
    {
        static readonly string[] Worlds =
        {
            WorldGate.Physics, WorldGate.Chemistry, WorldGate.Biology, WorldGate.Metallurgy, WorldGate.Engineering,
        };

        static ResearchSO[] AllResearch()
        {
            var db = Resources.Load<ResearchDatabaseSO>("ResearchDatabase");
            Assert.IsNotNull(db, "ResearchDatabase missing: run Import Game Data");
            return db.allResearch.Where(r => r != null).ToArray();
        }

        [Test]
        public void EveryWorld_HasItsOwnFourLevelLine()
        {
            var all = AllResearch();
            foreach (var w in Worlds)
            {
                Assert.IsTrue(BuildAreaRules.HasLine(all, w), $"{w} has no Grid Expansion line");
                Assert.AreEqual(BuildAreaRules.MaxRings, BuildAreaRules.RingsIn(all, w),
                    $"{w}: owning its whole line opens the whole map");
            }
        }

        [Test]
        public void WorldLines_AreImprovements_ThatResetOnPrestige()
        {
            foreach (var r in AllResearch().Where(r => r.id.StartsWith("grid_expansion")))
            {
                Assert.AreEqual(ResearchTrack.Improvement, r.track, r.id);
                Assert.IsTrue(r.resetsOnPrestige, r.id);
                Assert.Greater(r.costBaseCurrency, 0, r.id);
            }
        }

        [Test]
        public void ChemistryTutorial_AndCalorimeter_FitTheStartArea()
        {
            var area = BuildAreaRules.Area(0, 22, 22);
            var site = Resources.Load<SiteDatabaseSO>("SiteDatabase").allSites.Single(s => s != null && s.id == "site_chem_lab");
            var cal  = site.startingBuildings.Single(b => b.buildingId == "calorimeter");
            foreach (var c in new[] { new Vector2Int(cal.x, cal.y), new Vector2Int(cal.x + 1, cal.y + 1) })   // 2x2
                Assert.IsTrue(area.Contains(c), $"Calorimeter tile {c} outside the start area {area}");

            var steps = Resources.Load<WorldDatabaseSO>("WorldDatabase").allWorlds
                .Single(w => w != null && w.id == WorldGate.Chemistry).tutorialFlow.steps;
            int checkedCells = 0;
            foreach (var s in steps)
            {
                string target = s.onEnter?.highlightTarget;
                if (!TutorialRouteGuide.TryParseCells(target, out var a, out var b)) continue;
                Assert.IsTrue(area.Contains(a), $"{s.id}: {a} outside the start area {area}");
                if (b.HasValue) Assert.IsTrue(area.Contains(b.Value), $"{s.id}: {b.Value} outside the start area {area}");
                checkedCells++;
            }
            Assert.GreaterOrEqual(checkedCells, 9, "the Chemistry tutorial glows its fixed tiles");
        }
    }
}
