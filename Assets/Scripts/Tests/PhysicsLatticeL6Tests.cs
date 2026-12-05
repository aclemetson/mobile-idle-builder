using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Physics lattice L6 (2026-12-05): intro dialogues, played once per save when their research completes.
    /// </summary>
    [TestFixture]
    public class PhysicsLatticeL6Tests
    {
        [Serializable] class GdLine     { public string text; }
        [Serializable] class GdDialogue { public string id; public List<GdLine> lines; }
        [Serializable] class GdResearch { public string id; public string intro_dialogue; }
        [Serializable] class GameData   { public List<GdDialogue> dialogues; public List<GdResearch> research; }

        [TestCase("deuterium_extraction")]
        [TestCase("cno_cycle")]
        [TestCase("mid_elements")]
        [TestCase("fusion_stacking_1")]
        [TestCase("spallation_stacking_1")]
        [TestCase("decay_stacking_1")]
        public void LatticeResearch_HasAnIntroDialogueThatExists(string id)
        {
            var gd = JsonUtility.FromJson<GameData>(File.ReadAllText("Assets/Data/game_data.json"));
            string did = gd.research.Single(r => r.id == id).intro_dialogue;
            Assert.IsNotEmpty(did);
            var dialogue = gd.dialogues.SingleOrDefault(d => d.id == did);
            Assert.IsNotNull(dialogue, did);
            Assert.IsTrue(dialogue.lines.Count > 0 && dialogue.lines.All(l => !string.IsNullOrWhiteSpace(l.text)), did);
        }

        readonly List<Object> _made = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _made) Object.DestroyImmediate(o);
            _made.Clear();
        }

        ResearchSO Research(string id, string intro)
        {
            var r = ScriptableObject.CreateInstance<ResearchSO>(); _made.Add(r);
            r.id = id; r.introDialogueId = intro;
            return r;
        }

        [Test]
        public void Next_IsTheFirstResearchedNodeNotYetSeen_AndPlaysOncePerSave()
        {
            var a = Research("a", "intro_a");
            var b = Research("b", "intro_b");
            var plain = Research("plain", "");
            var all = new[] { plain, a, b };
            var save = new SaveData();
            ResearchIntros.Migrate(save, all);
            Assert.IsNull(ResearchIntros.Next(save, all), "nothing researched yet");

            save.unlockedResearch.AddRange(new[] { "plain", "b" });
            Assert.AreSame(b, ResearchIntros.Next(save, all));
            ResearchIntros.MarkSeen(save, b);
            Assert.IsNull(ResearchIntros.Next(save, all));

            PrestigeRunReset.ResetRun(save, 0);
            save.unlockedResearch.Clear();   // the run's research starts over
            save.unlockedResearch.Add("b");
            var loaded = JsonUtility.FromJson<SaveData>(JsonUtility.ToJson(save));
            Assert.IsNull(ResearchIntros.Next(loaded, all), "seen survives prestige and save/load");
            loaded.unlockedResearch.Add("a");
            Assert.AreSame(a, ResearchIntros.Next(loaded, all));
        }

        [Test]
        public void Migrate_TreatsResearchDoneBeforeIntrosExisted_AsSeen()
        {
            var a = Research("a", "intro_a");
            var save = new SaveData();
            save.unlockedResearch.Add("a");
            ResearchIntros.Migrate(save, new[] { a });
            Assert.IsNull(ResearchIntros.Next(save, new[] { a }));
            Assert.AreEqual(ResearchIntros.Version, save.researchIntroVersion);
        }
    }
}
