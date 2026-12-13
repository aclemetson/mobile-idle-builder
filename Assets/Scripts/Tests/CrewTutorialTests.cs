using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>C10a: the short crew tutorial (up to the first finished Roaster), the first-time hints and the walk bonus.</summary>
    [TestFixture]
    public class CrewTutorialTests
    {
        static TutorialFlowSO Flow() => Resources.Load<WorldDatabaseSO>("WorldDatabase").allWorlds
                                                  .Single(w => w != null && w.id == WorldGate.Engineering).tutorialFlow;

        static CrewWorkerSaveData Worker(string role) => new CrewWorkerSaveData { id = 1, role = role, level = 1 };

        // ── The step list ────────────────────────────────────────────────────

        [Test]
        public void TheStepList_IsTheShortCrewTutorial()
        {
            var flow = Flow();
            CollectionAssert.AreEqual(new[] { "met_welcome", "met_research_prospecting", "met_place_harvester", "met_hire_miner", "met_hire_transporter", "met_first_sale",
                                              "met_research_roasting", "met_build_roaster", "met_next" },
                                      flow.steps.Select(s => s.id).ToArray());
            var c = flow.steps.Where(s => s.id != "met_research_prospecting" && s.id != "met_place_harvester").Select(s => s.advanceCondition).ToArray();
            var pro = flow.steps.Single(s => s.id == "met_research_prospecting").advanceCondition;
            Assert.AreEqual(ConditionType.ResearchUnlocked, pro.type);
            Assert.AreEqual("ore_prospecting", pro.researchId);
            var har = flow.steps.Single(s => s.id == "met_place_harvester").advanceCondition;
            Assert.AreEqual(ConditionType.BuildingMin, har.type);
            Assert.AreEqual(1, har.minCount);
            Assert.GreaterOrEqual(har.buildingType, 0, "the Metal Harvester's building id resolved");
            Assert.AreEqual("dialogue_complete", c[0].uiEventId);
            Assert.AreEqual("crew_miner_hired", c[1].uiEventId);
            Assert.AreEqual("crew_transporter_hired", c[2].uiEventId);
            Assert.AreEqual("crew_first_sale", c[3].uiEventId);
            Assert.AreEqual(ConditionType.ResearchUnlocked, c[4].type);
            Assert.AreEqual("roasting", c[4].researchId);
            Assert.AreEqual(ConditionType.BuildingBuilt, c[5].type, "a Roaster that is finished, not just placed");
            Assert.GreaterOrEqual(c[5].buildingType, 0, "the Roaster's building id resolved");
            Assert.AreEqual("dialogue_complete", c[6].uiEventId);
            Assert.IsFalse(flow.steps.Any(s => s.rewardEntropy > 0), "no entropy grant: money is the currency");
        }

        [Test]
        public void EveryStepDialogue_Exists_AndNoStepSpeaksOfTheDemonsOldJob()
        {
            var db = Resources.Load<DialogueDatabaseSO>("DialogueDatabase");
            foreach (var s in Flow().steps)
            {
                if (s.onEnter?.dialogue == null) continue;
                Assert.IsNotNull(db.Get(s.onEnter.dialogue.name), $"{s.id}: dialogue is in the database");
                foreach (var line in s.onEnter.dialogue.lines)
                    StringAssert.DoesNotContain("entropy", line.text.ToLowerInvariant(), s.id);
            }
            Assert.IsNull(db.Get("met_tut_ore"));
            Assert.IsNull(db.Get("met_tut_harvester"));
            Assert.LessOrEqual(db.Get("met_tut_welcome").lines.Length, 3, "the intro is at most three lines");
        }

        [Test]
        public void EveryUiEventAStepWaitsOn_IsFiredSomewhere()
        {
            foreach (var s in Flow().steps)
            {
                var c = s.advanceCondition;
                if (c == null || c.type != ConditionType.UiEvent) continue;
                Assert.IsTrue(c.uiEventId == "dialogue_complete" || CrewTutorial.IsCrewEvent(c.uiEventId),
                              $"{s.id}: nothing fires '{c.uiEventId}'");
            }
        }

        // ── Crew events ──────────────────────────────────────────────────────

        [Test]
        public void RoleHired_ForMinerAndTransporter_AndAdvancesAtOnceWhenAlreadyHired()
        {
            Assert.IsTrue(CrewTutorial.TryRoleOf("crew_miner_hired", out var role));
            Assert.AreEqual("miner", role);
            Assert.IsTrue(CrewTutorial.TryRoleOf("crew_transporter_hired", out role));
            Assert.AreEqual("transporter", role);
            Assert.IsFalse(CrewTutorial.TryRoleOf("crew_first_sale", out _));
            Assert.IsFalse(CrewTutorial.TryRoleOf("crew__hired", out _));
            Assert.IsFalse(CrewTutorial.TryRoleOf(null, out _));

            var roster = new List<CrewWorkerSaveData>();
            Assert.IsFalse(CrewTutorial.IsMet("crew_miner_hired", roster, 0d));
            roster.Add(Worker("miner"));
            Assert.IsTrue(CrewTutorial.IsMet("crew_miner_hired", roster, 0d), "already hired when the step starts: true at once");
            Assert.IsFalse(CrewTutorial.IsMet("crew_transporter_hired", roster, 0d));
            roster.Add(Worker("transporter"));
            Assert.IsTrue(CrewTutorial.IsMet("crew_transporter_hired", roster, 0d));
            Assert.IsFalse(CrewTutorial.IsMet("crew_transporter_hired", null, 0d));
        }

        [Test]
        public void FirstSale_IsMetOnceTheRunHasEarned_AndAtOnceIfItAlreadyHas()
        {
            Assert.IsFalse(CrewTutorial.IsMet(CrewTutorial.FirstSale, null, 0d), "the seed grant is not income");
            Assert.IsTrue(CrewTutorial.IsMet(CrewTutorial.FirstSale, null, 0.5d));
            Assert.IsTrue(CrewTutorial.IsMet(CrewTutorial.FirstSale, null, 1234d), "sales that happened before the step started count");
            Assert.IsFalse(CrewTutorial.IsMet("dialogue_complete", new List<CrewWorkerSaveData> { Worker("miner") }, 9d));
        }

        // ── Construction gate ────────────────────────────────────────────────

        [Test]
        public void Construction_IsInstantBeforeTheRoasterStep_AndASiteFromIt()
        {
            var flow = Flow();
            var cfg = CrewConfig.Default;
            for (int i = 0; i < flow.steps.Length; i++)
            {
                bool sites = flow.steps[i].id == "met_build_roaster" || flow.steps[i].id == "met_next";
                Assert.AreEqual(sites, CrewBuild.SitesAllowed(flow.steps[i]), flow.steps[i].id);
                float work = CrewBuild.WorkForPlacement(cfg, crewWorldLive: true, crewBuilding: true, baseBuilding: false,
                                                        tutorialActive: !CrewBuild.SitesAllowed(flow.steps[i]));
                if (sites) Assert.Greater(work, 0f, $"{flow.steps[i].id}: a Roaster placed now is a site the builders put up");
                else Assert.AreEqual(0f, work, $"{flow.steps[i].id}: placements stay instant, nobody could build yet");
            }
            Assert.IsFalse(CrewBuild.SitesAllowed(null));
        }

        // ── Old saves ────────────────────────────────────────────────────────

        [TestCase("met_grant")]
        [TestCase("met_place_ore")]
        [TestCase("met_research")]
        [TestCase("met_to_demon")]
        public void AnOldSaveOnARemovedStep_RestartsTheTutorialFromStepOne(string oldStepId)
        {
            var flow = Flow();
            var save = new SaveData();
            TutorialFlows.Slot(save, WorldGate.Engineering, create: true).currentStepId = oldStepId;
            var ts = new TutorialStateData { CurrentStepIndex = 5, IsActive = false };
            Assert.DoesNotThrow(() => TutorialFlows.Load(ref ts, save, flow));
            Assert.IsTrue(ts.IsActive);
            Assert.AreEqual(0, ts.CurrentStepIndex, "an unknown step id starts the crew tutorial again; steps 2-4 then advance at once on what is already true");
        }

        [Test]
        public void ASaveThatFinishedTheOldTutorial_StaysDone()
        {
            var flow = Flow();
            var save = new SaveData();
            TutorialFlows.Slot(save, WorldGate.Engineering, create: true).done = true;
            var ts = new TutorialStateData();
            TutorialFlows.Load(ref ts, save, flow);
            Assert.IsFalse(ts.IsActive);
        }

        // ── First-time hints ─────────────────────────────────────────────────

        [Test]
        public void EveryHint_HasADialogue_OneLine_NotPausing()
        {
            var db = Resources.Load<DialogueDatabaseSO>("DialogueDatabase");
            foreach (var id in CrewHints.All)
            {
                var d = db.Get(id);
                Assert.IsNotNull(d, id);
                Assert.AreEqual(1, d.lines.Length, id);
                Assert.IsFalse(d.lines[0].pauseGame, $"{id}: a hint never pauses the game");
                Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch(d.lines[0].text, @"\d"), $"{id}: no balance numbers");
            }
        }

        [Test]
        public void EachHint_ShowsOnce_WhenItsConditionFirstHolds()
        {
            var save = new SaveData();
            var none = default(CrewHints.Signals);
            Assert.IsNull(CrewHints.Next(save, none, tutorialRunning: false, crewLive: true), "nothing due");

            var cases = new (string id, CrewHints.Signals s)[]
            {
                (CrewHints.Power,        new CrewHints.Signals { PowerShort = true }),
                (CrewHints.Wear,         new CrewHints.Signals { WornBuilding = true }),
                (CrewHints.Lab,          new CrewHints.Signals { LabAsksGoods = true }),
                (CrewHints.Heat,         new CrewHints.Signals { HeatTrouble = true }),
                (CrewHints.Megastructure, new CrewHints.Signals { DysonResearched = true }),
            };
            foreach (var (id, s) in cases)
            {
                Assert.AreEqual(id, CrewHints.Next(save, s, false, true), id);
                CrewHints.MarkSeen(save, id);
                CrewHints.MarkSeen(save, id);
                Assert.IsNull(CrewHints.Next(save, s, false, true), $"{id}: never a second time");
            }
            CollectionAssert.AreEquivalent(CrewHints.All, save.crewHintsSeen);
        }

        [Test]
        public void NoHint_DuringTheTutorial_OrOutsideTheLiveCrewWorld()
        {
            var save = new SaveData();
            var all = new CrewHints.Signals { PowerShort = true, WornBuilding = true, LabAsksGoods = true, HeatTrouble = true, DysonResearched = true };
            Assert.IsNull(CrewHints.Next(save, all, tutorialRunning: true, crewLive: true));
            Assert.IsNull(CrewHints.Next(save, all, tutorialRunning: false, crewLive: false));
            Assert.IsNull(CrewHints.Next(null, all, false, true));
            Assert.AreEqual(CrewHints.Power, CrewHints.Next(save, all, false, true), "several due: the first in order");
        }

        // ── Walk speed ───────────────────────────────────────────────────────

        [Test]
        public void WalkSpeed_L1L2L3_Is_1_125_15_TimesTheHaulSpeed_WithTheShippedConfig()
        {
            var so = UnityEditor.AssetDatabase.LoadAssetAtPath<GameConfigSO>("Assets/Data/settings/game_config.asset");
            Assert.AreEqual(0.25f, so.crewWalkBonusPerLevel, 1e-6, "crew_walk_bonus_per_level");
            var cfg = CrewConfig.From(so);
            float v = cfg.HaulSpeed;
            Assert.AreEqual(v * 1.0f,  CrewHeat.WalkSpeed(cfg, 1), 1e-6);
            Assert.AreEqual(v * 1.25f, CrewHeat.WalkSpeed(cfg, 2), 1e-6);
            Assert.AreEqual(v * 1.5f,  CrewHeat.WalkSpeed(cfg, 3), 1e-6);
            cfg.WalkBonusPerLevel = 0f;
            Assert.AreEqual(v, CrewHeat.WalkSpeed(cfg, 3), 1e-6, "tunable: 0 = no promotion bonus");
        }
    }
}
