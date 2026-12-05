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
    /// Physics lattice L5 (2026-12-05): research deliveries. Some research needs a pack of side elements delivered to
    /// the Demon before it can start; the pack is credited by what reaches the Demon and survives save/load and prestige.
    /// </summary>
    [TestFixture]
    public class PhysicsLatticeL5Tests
    {
        // ── Data ─────────────────────────────────────────────────────────────────────────────────────

        [Serializable] class GdIng      { public string item; public int quantity; }
        [Serializable] class GdRecipe   { public string id; public string output_item; public string required_research; public string stack_of; }
        [Serializable] class GdResearch { public string id; public string[] prerequisites; public List<GdIng> deliveries; }
        [Serializable] class GameData   { public List<GdRecipe> recipes; public List<GdResearch> research; }

        [TestCase("fusion_ii",         "lithium", "beryllium", "boron")]
        [TestCase("fusion_iii",        "nitrogen", "fluorine", "sodium", "aluminum")]
        [TestCase("explosive_burning", "gold", "neodymium", "zirconium")]
        [TestCase("iron_convergence",  "phosphorus", "chlorine", "potassium", "scandium", "vanadium")]
        public void Packs_AskForSideElementsMadeBeforeTheirResearch(string node, params string[] items)
        {
            var gd = JsonUtility.FromJson<GameData>(File.ReadAllText("Assets/Data/game_data.json"));
            var research = gd.research.ToDictionary(r => r.id);
            CollectionAssert.AreEqual(items, research[node].deliveries.Select(d => d.item));

            var before = new HashSet<string>();
            void Walk(string id) { foreach (var p in research[id].prerequisites ?? new string[0]) if (before.Add(p)) Walk(p); }
            Walk(node);
            foreach (var item in items)
                Assert.IsTrue(gd.recipes.Any(r => string.IsNullOrEmpty(r.stack_of) && r.output_item == item &&
                                                  before.Contains(r.required_research)),
                              $"{item} must be makeable before {node}");
        }

        // ── Rules ────────────────────────────────────────────────────────────────────────────────────

        readonly List<Object> _made = new();
        ResearchSO _light, _burning, _chemNode;
        ItemSO _li, _be, _na;

        [SetUp]
        public void SetUp()
        {
            _li = Item("lithium", 3);
            _be = Item("beryllium", 4);
            _na = Item("sodium", 11);
            _light    = Research("fusion_ii",  "", (_li, 20), (_be, 20));
            _burning  = Research("fusion_iii", "", (_li, 5), (_na, 10));
            _chemNode = Research("chem_node",  WorldGate.Chemistry, (_li, 10));
            ResearchDeliveries.PendingAnnouncements.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _made) Object.DestroyImmediate(o);
            _made.Clear();
            ResearchDeliveries.PendingAnnouncements.Clear();
            ResearchDeliveries.All = null;
        }

        ItemSO Item(string id, int itemId)
        {
            var i = ScriptableObject.CreateInstance<ItemSO>(); _made.Add(i);
            i.id = id; i.itemId = itemId; i.displayName = id;
            return i;
        }

        ResearchSO Research(string id, string world, params (ItemSO item, int qty)[] pack)
        {
            var r = ScriptableObject.CreateInstance<ResearchSO>(); _made.Add(r);
            r.id = id; r.displayName = id; r.world = world;
            r.deliveries = pack.Select(p => new RecipeIngredient { item = p.item, quantity = p.qty }).ToArray();
            return r;
        }

        ResearchSO[] All => new[] { _light, _burning, _chemNode };
        static Func<string, bool> None => _ => false;

        [Test]
        public void Credit_FillsTheFirstOpenPack_ThenTheNext_AndIgnoresOtherWorlds()
        {
            var save = new SaveData();
            Assert.AreEqual(25, ResearchDeliveries.Credit(save, All, None, WorldGate.Physics, _li.itemId, 100),
                            "20 to Fusion II, 5 to Fusion III, none to the Chemistry node");
            Assert.AreEqual(20, ResearchDeliveries.Delivered(save, _light, _li.itemId));
            Assert.AreEqual(5,  ResearchDeliveries.Delivered(save, _burning, _li.itemId));
            Assert.AreEqual(0,  ResearchDeliveries.Delivered(save, _chemNode, _li.itemId));
            Assert.IsFalse(ResearchDeliveries.IsDone(save, _light));
            Assert.AreEqual(0.5f, ResearchDeliveries.Fraction(save, _light), 1e-4f);
            StringAssert.Contains("beryllium 0/20", ResearchDeliveries.LockText(save, _light));

            ResearchDeliveries.Credit(save, All, None, WorldGate.Physics, _be.itemId, 20);
            Assert.IsTrue(ResearchDeliveries.IsDone(save, _light));
            Assert.IsNull(ResearchDeliveries.LockText(save, _light));
            CollectionAssert.AreEqual(new[] { _light }, ResearchDeliveries.PendingAnnouncements);
        }

        [Test]
        public void Credit_SkipsResearchAlreadyDoneThisRun()
        {
            var save = new SaveData();
            Assert.AreEqual(5, ResearchDeliveries.Credit(save, All, id => id == "fusion_ii", WorldGate.Physics, _li.itemId, 100));
            Assert.AreEqual(0, ResearchDeliveries.Delivered(save, _light, _li.itemId));
        }

        [Test]
        public void ResearchWithoutAPack_IsNeverHeldBack()
        {
            var plain = ScriptableObject.CreateInstance<ResearchSO>(); _made.Add(plain);
            plain.id = "plain";
            Assert.IsTrue(ResearchDeliveries.IsDone(new SaveData(), plain));
            Assert.IsNull(ResearchDeliveries.LockText(new SaveData(), plain));
        }

        [Test]
        public void DemonDelivery_CreditsANode_AndSurvivesSaveLoadAndPrestige()
        {
            var save = new SaveData();
            save.unlockedResearch.Add("cno_cycle");
            ResearchDeliveries.CreditAll(save, All, ResearchDeliveries.ResearchedIn(save), WorldGate.Physics,
                new Dictionary<int, long> { { _li.itemId, 20 }, { _be.itemId, 7 } });
            Assert.AreEqual(7, ResearchDeliveries.Delivered(save, _light, _be.itemId));

            var loaded = JsonUtility.FromJson<SaveData>(JsonUtility.ToJson(save));
            Assert.AreEqual(20, ResearchDeliveries.Delivered(loaded, _light, _li.itemId), "save/load");
            Assert.AreEqual(7,  ResearchDeliveries.Delivered(loaded, _light, _be.itemId), "save/load");

            PrestigeRunReset.ResetRun(loaded, 0);
            Assert.AreEqual(20, ResearchDeliveries.Delivered(loaded, _light, _li.itemId), "prestige keeps the pack");
            Assert.AreEqual(7,  ResearchDeliveries.Delivered(loaded, _light, _be.itemId), "prestige keeps the pack");

            ResearchDeliveries.Credit(loaded, All, None, WorldGate.Physics, _be.itemId, 13);
            Assert.IsTrue(ResearchDeliveries.IsDone(loaded, _light));
        }

        [Test]
        public void Ascension_StartsThePacksOver()
        {
            var save = new SaveData();
            ResearchDeliveries.Complete(save, _light);
            Assert.IsTrue(ResearchDeliveries.IsDone(save, _light));
            AscensionRules.Apply(save);
            Assert.IsFalse(ResearchDeliveries.IsDone(save, _light));
        }

        [Test]
        public void OfflineReturn_CreditsPacksInTheActiveWorld()
        {
            ResearchDeliveries.All = All;
            var save = new SaveData();
            OfflineCollectionService.CreditDemonDeliveries(save, new Dictionary<int, long> { { _li.itemId, 3 } }, "test");
            Assert.AreEqual(3, ResearchDeliveries.Delivered(save, _light, _li.itemId));
        }
    }
}
