using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>C2a: Metallurgy folded into Engineering; testers' crew-world progress resets once on load.</summary>
    [TestFixture]
    public class CrewWorldResetTests
    {
        const int Foundry = 6, Sites = 7;
        static readonly HashSet<string> CrewResearch = new() { "ore_prospecting", "base_metals", "circuitry", "grid_expansion_engineering_1" };

        static SaveData Tester()
        {
            var s = new SaveData();
            s.unlockedWorlds.AddRange(new[] { "world_chemistry", "world_biology", "world_metallurgy", "world_engineering" });
            s.unlockedSites.AddRange(new[] { "site_chem_lab", "site_bio_lab", "site_foundry", "site_assembly" });
            s.worldTaskSets.Add(new WorldTaskProgressData { worldId = "world_biology", stage = 5 });
            s.worldTaskSets.Add(new WorldTaskProgressData { worldId = "world_metallurgy", stage = 4 });
            s.worldTaskSets.Add(new WorldTaskProgressData { worldId = "world_engineering", stage = 2 });
            s.worldTutorials.Add(new WorldTutorialSaveData { worldId = "world_chemistry", done = true });
            s.worldTutorials.Add(new WorldTutorialSaveData { worldId = "world_metallurgy", done = true });
            s.worldsIntroSeen.AddRange(new[] { "world_chemistry", "world_metallurgy", "world_engineering" });
            s.megastructureStage = 2;
            s.megastructureContribKeys.Add("5001"); s.megastructureContribValues.Add(3);
            s.megastructureMaterial = 40; s.megastructureExpansion = 1;
            var run = s.currentRun;
            s.unlockedResearch.AddRange(new[] { "fusion_ii", "ore_prospecting", "base_metals", "grid_expansion_metallurgy_2", "circuitry" });
            s.activeResearchId = "base_metals"; s.activeResearchCompleteUtc = "2026-12-08T00:00:00Z";
            run.moreActiveResearch.Add(new ActiveResearchEntry { id = "circuitry" });
            run.moreActiveResearch.Add(new ActiveResearchEntry { id = "photosynthesis" });
            for (int i = 0; i < 8; i++) run.grids.Add(new GridSaveData());
            for (int i = 0; i < 8; i++) s.siteSnapshots.Add(new IdleCollectionSnapshot());
            run.activeWorldIndex = 4; run.activeSiteIndex = 7;
            return s;
        }

        [Test]
        public void Tester_KeepsTheWorldOpen_AsEngineering()
        {
            var s = Tester();
            Assert.IsTrue(CrewWorldReset.Migrate(s, CrewResearch, Foundry, Sites));
            CollectionAssert.AreEquivalent(new[] { "world_chemistry", "world_biology", "world_engineering" }, s.unlockedWorlds);
            CollectionAssert.DoesNotContain(s.unlockedSites, "site_assembly");
            Assert.AreEqual(2, s.worldTaskSets.Count, "the old Path to Engineering is gone");
            var path = s.worldTaskSets.Find(t => t.worldId == "world_engineering");
            Assert.AreEqual(4, path.stage, "Biology's path keeps its progress under the new id");
        }

        [Test]
        public void CrewProgress_IsReset_OtherWorldsUntouched()
        {
            var s = Tester();
            CrewWorldReset.Migrate(s, CrewResearch, Foundry, Sites);
            var run = s.currentRun;
            CollectionAssert.AreEqual(new[] { "fusion_ii" }, s.unlockedResearch);
            Assert.IsNull(s.activeResearchId);
            Assert.AreEqual(1, run.moreActiveResearch.Count);
            Assert.AreEqual("photosynthesis", run.moreActiveResearch[0].id);
            Assert.AreEqual(1, s.worldTutorials.Count);
            CollectionAssert.AreEqual(new[] { "world_chemistry" }, s.worldsIntroSeen);
            Assert.AreEqual(0, s.megastructureStage);
            Assert.IsEmpty(s.megastructureContribKeys);
            Assert.AreEqual(40, s.megastructureMaterial, "Ascension material is kept");
            Assert.AreEqual(1, s.megastructureExpansion);
        }

        [Test]
        public void Indices_AreRepaired()
        {
            var s = Tester();
            CrewWorldReset.Migrate(s, CrewResearch, Foundry, Sites);
            Assert.AreEqual(Sites, s.currentRun.grids.Count, "site_assembly's grid is cut");
            Assert.AreEqual(Sites, s.siteSnapshots.Count);
            Assert.AreEqual(0, s.currentRun.activeWorldIndex, "a player in a crew world goes back to Physics");
            Assert.AreEqual(0, s.currentRun.activeSiteIndex);
        }

        [TestCase(3, 6)]   // standing in old Metallurgy (now Engineering's slot) on the Foundry
        [TestCase(2, 5)]   // standing in Biology
        public void ActiveWorld_MovesOnlyFromACrewWorld(int world, int site)
        {
            var s = Tester();
            s.currentRun.activeWorldIndex = world; s.currentRun.activeSiteIndex = site;
            CrewWorldReset.Migrate(s, CrewResearch, Foundry, Sites);
            bool crew = world >= 3;
            Assert.AreEqual(crew ? 0 : world, s.currentRun.activeWorldIndex);
            Assert.AreEqual(crew ? 0 : site, s.currentRun.activeSiteIndex);
        }

        [Test]
        public void RunsOnce()
        {
            var s = Tester();
            Assert.IsTrue(CrewWorldReset.Migrate(s, CrewResearch, Foundry, Sites));
            s.unlockedResearch.Add("ore_prospecting");
            Assert.IsFalse(CrewWorldReset.Migrate(s, CrewResearch, Foundry, Sites));
            CollectionAssert.Contains(s.unlockedResearch, "ore_prospecting", "new progress is kept");
            Assert.AreEqual(CrewWorldReset.Version, s.crewWorldVersion);
        }

        [Test]
        public void PlayerWhoNeverReachedIt_IsUntouched()
        {
            var s = new SaveData();
            s.unlockedWorlds.Add("world_chemistry");
            s.unlockedResearch.Add("fusion_ii");
            for (int i = 0; i < 2; i++) s.currentRun.grids.Add(new GridSaveData());
            Assert.IsFalse(CrewWorldReset.Migrate(s, CrewResearch, Foundry, Sites));
            CollectionAssert.AreEqual(new[] { "world_chemistry" }, s.unlockedWorlds);
            Assert.AreEqual(2, s.currentRun.grids.Count);
            Assert.AreEqual(CrewWorldReset.Version, s.crewWorldVersion, "marked done even with nothing to do");
        }

        [Test]
        public void LegacyJson_RoundTrips()
        {
            var json = JsonUtility.ToJson(Tester());
            var s = JsonUtility.FromJson<SaveData>(json);
            Assert.AreEqual(0, s.crewWorldVersion);
            CrewWorldReset.Migrate(s, CrewResearch, Foundry, Sites);
            var back = JsonUtility.FromJson<SaveData>(JsonUtility.ToJson(s));
            Assert.AreEqual(CrewWorldReset.Version, back.crewWorldVersion);
            CollectionAssert.DoesNotContain(back.unlockedWorlds, "world_metallurgy");
        }
    }
}
