using System.Collections.Generic;
using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Research prestige tracks (#641, 2026-12-01): improvements reset on prestige, so the shop offsets the wait with
    /// Parallel Labs (more research at once), a longer Research Overdrive and Free Research the player spends by choice.
    /// </summary>
    [TestFixture]
    public class ResearchPrestigeTracksTests
    {
        // ── Catalogue ─────────────────────────────────────────────────────────

        [Test]
        public void ParallelLabs_ThreeLevels_OneLabEach_AfterOverdrive()
        {
            var d = PersistentUpgradeService.FindDef("parallel_labs");
            Assert.IsNotNull(d);
            Assert.AreEqual(UpgradeEffectType.ResearchLabSlots, d.effectType);
            Assert.AreEqual(1f, d.effectPerLevel);
            Assert.AreEqual(3, d.maxLevel);
            CollectionAssert.Contains(d.prereqs, ("research_overdrive", 2));
            Assert.AreEqual(new[] { 300, 2000, 8000 }, d.levelCosts);
        }

        [Test]
        public void ResearchOverdrive_FifteenLevels_ReachesTheSeventyFivePercentCap()
        {
            var d = PersistentUpgradeService.FindDef("research_overdrive");
            Assert.AreEqual(15, d.maxLevel);
            Assert.AreEqual(ResearchService.MaxTimerCut, d.effectPerLevel * d.maxLevel, 1e-5f,
                "the last level lands exactly on the cap, so none is wasted");
            Assert.AreEqual(2800, d.levelCosts[9], "levels 1-10 keep their pre-#641 prices");
            Assert.AreEqual(10000, d.levelCosts[14]);
        }

        // ── Labs in the save ──────────────────────────────────────────────────

        [TestCase(0f, 1)]
        [TestCase(1f, 2)]
        [TestCase(3f, 4)]
        [TestCase(-2f, 1)]
        public void LabCount_IsOnePlusTheUpgrade(float effect, int expected) =>
            Assert.AreEqual(expected, ActiveResearchSlots.LabCount(effect));

        static List<ActiveResearchEntry> Labs(params string[] ids)
        {
            var list = new List<ActiveResearchEntry>();
            foreach (var id in ids) list.Add(new ActiveResearchEntry { id = id, completeUtc = "2026-12-01T12:00:00.0000000Z" });
            return list;
        }

        [Test]
        public void Slots_LabOneIsTheOldField_TheRestRideOnTheRun()
        {
            var save = new SaveData();
            ActiveResearchSlots.Write(save, Labs("a", "b", "c"));
            Assert.AreEqual("a", save.activeResearchId, "an older client still sees lab 1");
            Assert.AreEqual(2, save.currentRun.moreActiveResearch.Count);

            var round = UnityEngine.JsonUtility.FromJson<SaveData>(UnityEngine.JsonUtility.ToJson(save));
            CollectionAssert.AreEqual(new[] { "a", "b", "c" }, ActiveResearchSlots.Read(round).ConvertAll(e => e.id));

            ActiveResearchSlots.Write(save, Labs());
            Assert.IsNull(save.activeResearchId);
            Assert.IsNull(save.activeResearchCompleteUtc);
            Assert.AreEqual(0, save.currentRun.moreActiveResearch.Count);
        }

        [Test]
        public void Slots_PrestigeClearsEveryLab()
        {
            var save = new SaveData();
            ActiveResearchSlots.Write(save, Labs("a", "b"));
            PrestigeRunReset.ResetRun(save, 0);
            Assert.AreEqual(0, ActiveResearchSlots.Read(save).Count);
        }

        [Test]
        public void Slots_RemoveWhere_MovesTheRestUp()
        {
            var save = new SaveData();
            ActiveResearchSlots.Write(save, Labs("chem_a", "phys_b", "chem_c"));
            ActiveResearchSlots.RemoveWhere(save, id => id.StartsWith("chem"));
            Assert.AreEqual("phys_b", save.activeResearchId);
            Assert.AreEqual(0, save.currentRun.moreActiveResearch.Count);
        }

        [Test]
        public void Migration_RewritesMergedResearch_InEveryLab()
        {
            var save = new SaveData();
            ActiveResearchSlots.Write(save, Labs("hydrocarbons", "organic_chemistry", "rapid_extraction_ii"));
            long refund = ResearchService.MigrateMergedResearch(save);

            Assert.AreEqual(48000, refund, "a retired research running in any lab is refunded");
            CollectionAssert.AreEqual(new[] { "hydrocarbons" }, ActiveResearchSlots.Read(save).ConvertAll(e => e.id),
                "organic_chemistry merged into the research lab 1 already runs, so it is dropped, not run twice");
        }
    }
}
