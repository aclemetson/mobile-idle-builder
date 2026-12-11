using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// c13: Engineering (the one crew world since C2a) is hidden unless <c>engineering.enabled</c> is on.
    /// The pure rules are tested with the flag passed in; WorldTasks reads it through the test override.
    /// </summary>
    [TestFixture]
    public class CrewWorldsHiddenTests
    {
        readonly List<Object> _made = new();
        WorldTaskSO[] _savedAll;
        WorldTaskSO _savedData;

        [SetUp]
        public void SetUp()
        {
            _savedData = WorldTasks.Data;
            _savedAll  = WorldTasks.All;
        }

        [TearDown]
        public void TearDown()
        {
            FeatureFlags.EngineeringEnabledOverride = null;
            WorldTasks.Data = _savedData;
            WorldTasks.All  = _savedAll;
            foreach (var o in _made) Object.DestroyImmediate(o);
            _made.Clear();
        }

        WorldTaskSO Tasks(string world, string deliverIn)
        {
            var t = ScriptableObject.CreateInstance<WorldTaskSO>(); _made.Add(t);
            t.worldId = world; t.deliverIn = deliverIn;
            t.stages = new[] { new WorldTaskStage { id = world + "_0", items = new ItemSO[0], quantities = new int[0] } };
            return t;
        }

        [TestCase(WorldGate.Engineering, false, true)]
        [TestCase(WorldGate.Engineering, true,  false)]
        [TestCase(WorldGate.Physics,     false, false)]
        [TestCase(WorldGate.Chemistry,   false, false)]
        [TestCase(WorldGate.Biology,     false, false)]
        [TestCase("",                    false, false)]
        [TestCase(null,                  false, false)]
        public void IsHidden_TruthTable(string world, bool crewEnabled, bool hidden) =>
            Assert.AreEqual(hidden, WorldGate.IsHidden(world, crewEnabled));

        [TestCase(WorldGate.Engineering, true)]
        [TestCase(WorldGate.Physics,     false)]
        [TestCase(WorldGate.Chemistry,   false)]
        [TestCase(WorldGate.Biology,     false)]
        [TestCase("",                    false)]
        [TestCase(null,                  false)]
        public void IsCrewWorld_OnlyEngineering(string world, bool crew) =>
            Assert.AreEqual(crew, WorldGate.IsCrewWorld(world));

        [Test]
        public void IsHidden_ReadsTheFlag()
        {
            FeatureFlags.EngineeringEnabledOverride = false;
            Assert.IsTrue(WorldGate.IsHidden(WorldGate.Engineering));
            FeatureFlags.EngineeringEnabledOverride = true;
            Assert.IsFalse(WorldGate.IsHidden(WorldGate.Engineering));
        }

        [Test]
        public void Editor_SeesTheCrewWorlds_WithoutAnOverride()
        {
            FeatureFlags.EngineeringEnabledOverride = null;
            Assert.IsTrue(FeatureFlags.EngineeringEnabled, "the Editor always shows the crew world");
            Assert.IsFalse(WorldGate.IsHidden(WorldGate.Engineering));
        }

        [Test]
        public void FlagDefaultsOff_AndIsRegistered()
        {
            Assert.IsFalse(FeatureFlags.EngineeringEnabledDefault);
            Assert.IsTrue(FeatureFlags.All.Any(f => f.Key == FeatureFlags.EngineeringEnabledKey && f.Type == FlagType.Bool));
        }

        [Test]
        public void WorldTasksAll_DropsHiddenWorlds_WhenOff_AndKeepsThemWhenOn()
        {
            var chem = Tasks(WorldGate.Chemistry, WorldGate.Physics);
            var eng = Tasks(WorldGate.Engineering, WorldGate.Biology);
            WorldTasks.All = new[] { chem, eng };

            FeatureFlags.EngineeringEnabledOverride = false;
            CollectionAssert.AreEqual(new[] { chem }, WorldTasks.All);
            Assert.IsNull(WorldTasks.For(WorldGate.Engineering));
            Assert.AreSame(chem, WorldTasks.For(WorldGate.Chemistry));

            FeatureFlags.EngineeringEnabledOverride = true;
            CollectionAssert.AreEqual(new[] { chem, eng }, WorldTasks.All);
            Assert.AreSame(eng, WorldTasks.For(WorldGate.Engineering));
        }

        [Test]
        public void WorldTasksAll_IsTheSameArrayOnRepeatReads()
        {
            WorldTasks.All = new[] { Tasks(WorldGate.Chemistry, WorldGate.Physics), Tasks(WorldGate.Engineering, WorldGate.Biology) };
            FeatureFlags.EngineeringEnabledOverride = false;
            var first = WorldTasks.All;
            Assert.AreSame(first, WorldTasks.All, "filtered copy is cached");
            FeatureFlags.EngineeringEnabledOverride = true;
            var on = WorldTasks.All;
            Assert.AreSame(on, WorldTasks.All);
            FeatureFlags.EngineeringEnabledOverride = false;
            Assert.AreSame(first, WorldTasks.All, "toggling back reuses the filtered copy");
        }

        [Test]
        public void Focus_NeverReturnsAHiddenWorldsTasks()
        {
            var chem = Tasks(WorldGate.Chemistry, WorldGate.Physics);
            var eng = Tasks(WorldGate.Engineering, WorldGate.Biology);
            WorldTasks.Data = chem;
            WorldTasks.All = new[] { chem, eng };
            FeatureFlags.EngineeringEnabledOverride = false;
            Assert.AreSame(chem, WorldTasks.Focus(new SaveData(), WorldGate.Biology), "no Path to Engineering strip in Biology");
            FeatureFlags.EngineeringEnabledOverride = true;
            Assert.AreSame(eng, WorldTasks.Focus(new SaveData(), WorldGate.Biology));
        }

        [Test]
        public void IsUnlockedAndPrereqsMet_AreUnchanged()
        {
            var crewWorld = ScriptableObject.CreateInstance<WorldSO>(); _made.Add(crewWorld);
            crewWorld.id = WorldGate.Engineering;
            var worlds = new[] { ScriptableObject.CreateInstance<WorldSO>(), crewWorld };
            _made.Add(worlds[0]);
            worlds[0].id = WorldGate.Physics;
            var save = new SaveData { unlockedWorlds = new List<string> { WorldGate.Engineering } };

            foreach (bool crew in new[] { false, true })
            {
                FeatureFlags.EngineeringEnabledOverride = crew;
                Assert.IsTrue(WorldService.IsUnlocked(save, worlds, 0));
                Assert.IsTrue(WorldService.IsUnlocked(save, worlds, 1), "the pure rule ignores hiding");
                Assert.IsTrue(WorldService.PrereqsMet(save, crewWorld), "no gate, no prereqs: unchanged");
            }
        }

        [Test]
        public void ResearchHidden_ByTabOrRequiredWorld()
        {
            var inCrew = ScriptableObject.CreateInstance<ResearchSO>(); _made.Add(inCrew);
            inCrew.id = "a"; inCrew.world = WorldGate.Engineering; inCrew.requiredWorld = WorldGate.Engineering;
            var needsEng = ScriptableObject.CreateInstance<ResearchSO>(); _made.Add(needsEng);
            needsEng.id = "b"; needsEng.requiredWorld = WorldGate.Engineering;
            var physics = ScriptableObject.CreateInstance<ResearchSO>(); _made.Add(physics);
            physics.id = "c";

            Assert.IsTrue(WorldGate.ResearchHidden(inCrew, false));
            Assert.IsTrue(WorldGate.ResearchHidden(needsEng, false));
            Assert.IsFalse(WorldGate.ResearchHidden(physics, false));
            Assert.IsFalse(WorldGate.ResearchHidden(inCrew, true));
            Assert.IsFalse(WorldGate.ResearchHidden(null, false));
        }

        [Test]
        public void ResearchPanel_DoesNotShowHiddenResearch()
        {
            var r = ScriptableObject.CreateInstance<ResearchSO>(); _made.Add(r);
            r.id = "forge"; r.world = WorldGate.Engineering; r.requiredWorld = WorldGate.Engineering;
            FeatureFlags.EngineeringEnabledOverride = false;
            Assert.IsFalse(ResearchPanelSubController.Shows(r, WorldGate.Engineering, ResearchTrack.Main, false, null));
            FeatureFlags.EngineeringEnabledOverride = true;
            Assert.IsTrue(ResearchPanelSubController.Shows(r, WorldGate.Engineering, ResearchTrack.Main, false, null));
        }

        [Test]
        public void ShopTracks_OfHiddenWorldsAreNotListed()
        {
            var furnace  = PersistentUpgradeService.FindDef("furnace_heat");
            var precision = PersistentUpgradeService.FindDef("precision");
            var catalysis = PersistentUpgradeService.FindDef("catalysis");
            Assert.IsFalse(ShopTiers.Listed(furnace, false));
            Assert.IsFalse(ShopTiers.Listed(precision, false));
            Assert.IsTrue(ShopTiers.Listed(catalysis, false), "Chemistry's track is untouched");
            Assert.IsTrue(ShopTiers.Listed(furnace, true));
            Assert.IsTrue(ShopTiers.Listed(precision, true));
        }
    }
}
