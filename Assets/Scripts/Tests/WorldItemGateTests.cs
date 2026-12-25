using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Woven worlds (owner 2026-12-17, scripts/wall_gates.py WORLD_ITEMS): an Engineering stage waits for an item made and
    /// delivered in Physics, Chemistry or Biology, every run.
    /// </summary>
    [TestFixture]
    public class WorldItemGateTests
    {
        ItemSO _iron, _hematite;
        ResearchSO _stage, _ironResearch;
        SaveData _save;

        [SetUp]
        public void SetUp()
        {
            FeatureFlags.EngineeringEnabledOverride = true;
            _iron = Item("iron", 901);
            _hematite = Item("hematite", 902);
            _ironResearch = Research("iron_convergence", WorldGate.Physics);
            _ironResearch.unlocksItems = new[] { _iron };
            _stage = Research("dyson_engineering", WorldGate.Engineering);
            _stage.deliveries = new[] { new RecipeIngredient { item = _hematite, quantity = 5 } };
            _stage.worldDeliveries = new[] { new RecipeIngredient { item = _iron, quantity = 10 } };
            ResearchDeliveries.All = new[] { _ironResearch, _stage };
            _save = new SaveData { unlockedWorlds = new List<string> { WorldGate.Engineering } };
        }

        [TearDown]
        public void TearDown()
        {
            FeatureFlags.EngineeringEnabledOverride = null;
            ResearchDeliveries.All = null;
            ResearchDeliveries.PendingAnnouncements.Clear();
            ResearchDeliveries.PendingWorldAnnouncements.Clear();
            foreach (var o in new Object[] { _iron, _hematite, _stage, _ironResearch }) Object.DestroyImmediate(o);
        }

        static ItemSO Item(string id, int number)
        {
            var i = ScriptableObject.CreateInstance<ItemSO>();
            i.id = id; i.itemId = number; i.displayName = id;
            return i;
        }

        static ResearchSO Research(string id, string world)
        {
            var r = ScriptableObject.CreateInstance<ResearchSO>();
            r.id = id; r.displayName = id; r.world = world;
            return r;
        }

        long Deliver(string world, ItemSO item, long n, System.Func<string, bool> done = null) =>
            ResearchDeliveries.Credit(_save, ResearchDeliveries.All, done ?? (_ => false), world, item.itemId, n);

        [Test]
        public void CountsInTheOtherWorlds_NotInEngineering()
        {
            Assert.AreEqual(0, Deliver(WorldGate.Engineering, _iron, 10));
            Assert.AreEqual(4, Deliver(WorldGate.Physics, _iron, 4));
            StringAssert.Contains("4/10", ResearchDeliveries.WorldLockText(_save, _stage));
            Assert.IsFalse(ResearchDeliveries.WorldDone(_save, _stage));
            Assert.AreEqual(6, Deliver(WorldGate.Physics, _iron, 50), "only what is missing counts");
            Assert.IsTrue(ResearchDeliveries.WorldDone(_save, _stage));
            Assert.IsNull(ResearchDeliveries.WorldLockText(_save, _stage));
            CollectionAssert.AreEqual(new[] { _stage }, ResearchDeliveries.PendingWorldAnnouncements);
            Assert.IsFalse(ResearchDeliveries.IsDone(_save, _stage), "the lab still wants its own goods");
        }

        [Test]
        public void NothingCounts_BeforeEngineeringOpens_OrWhileItIsHidden()
        {
            _save.unlockedWorlds.Clear();
            Assert.AreEqual(0, Deliver(WorldGate.Physics, _iron, 10));
            _save.unlockedWorlds.Add(WorldGate.Engineering);
            FeatureFlags.EngineeringEnabledOverride = false;
            Assert.AreEqual(0, Deliver(WorldGate.Physics, _iron, 10));
        }

        [Test]
        public void SharedItem_FillsTheLabPackFirst()
        {
            _ironResearch.deliveries = new[] { new RecipeIngredient { item = _iron, quantity = 5 } };
            Assert.AreEqual(7, Deliver(WorldGate.Physics, _iron, 7));
            Assert.IsTrue(ResearchDeliveries.IsDone(_save, _ironResearch), "the world's own research comes first");
            Assert.AreEqual(2, ResearchDeliveries.DeliveredWorld(_save, _stage, _iron.itemId), "Engineering gets the rest");
        }

        [Test]
        public void ThePrestigeResetAsksAgain()
        {
            Deliver(WorldGate.Physics, _iron, 10);
            Assert.AreEqual(1, ResearchDeliveries.ResetCrew(_save));
            Assert.IsFalse(ResearchDeliveries.WorldDone(_save, _stage));
        }

        [Test]
        public void Complete_FillsBothPacks()
        {
            ResearchDeliveries.Complete(_save, _stage);
            Assert.IsTrue(ResearchDeliveries.WorldDone(_save, _stage) && ResearchDeliveries.IsDone(_save, _stage));
        }

        [Test]
        public void GameData_EveryGateItemComesFromAnotherWorld_AndIronClosesEngineering()
        {
            ResearchDeliveries.All = null;   // the imported research
            var gated = ResearchDeliveries.All.Where(ResearchDeliveries.NeedsWorld).ToDictionary(r => r.id);
            CollectionAssert.AreEquivalent(new[] { "electrolysis", "light_alloys", "semiconductors", "superconductors", "metamaterials",
                "circuitry", "containment", "antimatter", "dyson_engineering" }, gated.Keys);
            foreach (var r in gated.Values)
            {
                Assert.IsTrue(ResearchService.IsCrewResearch(r), r.id);
                foreach (var d in r.worldDeliveries)
                {
                    Assert.IsFalse(WorldGate.IsCrewWorld(ResearchDeliveries.HomeWorld(d.item)), $"{r.id}: {d.item.id}");
                    Assert.IsTrue(ResearchDeliveries.All.Any(x => x.unlocksItems != null && x.unlocksItems.Contains(d.item)), d.item.id);
                }
            }
            Assert.AreEqual("iron", gated["dyson_engineering"].worldDeliveries.Single().item.id);
        }
    }
}
