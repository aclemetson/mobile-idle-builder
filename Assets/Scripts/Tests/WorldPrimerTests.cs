using System.Collections.Generic;
using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    /// <summary>A world comes back running (2026-12-07): how many crafts' worth of inputs each fed building starts with.</summary>
    [TestFixture]
    public class WorldPrimerTests
    {
        static WorldPrimer.Node Make(float rate, float seconds, int inItem, int outItem, int qty = 1, int cap = 0) => new()
        {
            Rate = rate, Seconds = seconds, InItems = new[] { inItem }, InQty = new[] { qty }, OutItem = outItem, InputCapacity = cap,
        };

        [Test]
        public void FedStraightFromTheField_GetsOneCraft()
        {
            // Its input comes from a harvester (no fed maker), so the flow is back at once.
            var k = WorldPrimer.CraftsToPrime(new List<WorldPrimer.Node> { Make(0.5f, 2f, 1, 2) });
            Assert.AreEqual(1, k[0]);
        }

        [Test]
        public void DownstreamOfASlowCraft_HoldsWhatItUsesWhileThatOneRefills()
        {
            // A makes item 2 in 600 s; B eats item 2 at 0.01 crafts/s, so it needs 6 crafts' worth to keep going.
            var k = WorldPrimer.CraftsToPrime(new List<WorldPrimer.Node>
            {
                Make(1f / 600f, 600f, 1, 2),
                Make(0.01f, 60f, 2, 3),
            });
            Assert.AreEqual(1, k[0]);
            Assert.AreEqual(6, k[1]);
        }

        [Test]
        public void LeadTimeAddsUpAlongTheChain()
        {
            // 1 -> A (100 s) -> 2 -> B (200 s) -> 3 -> C: C waits 300 s for the steady flow.
            var k = WorldPrimer.CraftsToPrime(new List<WorldPrimer.Node>
            {
                Make(0.01f, 100f, 1, 2),
                Make(0.005f, 200f, 2, 3),
                Make(0.02f, 10f, 3, 4),
            });
            Assert.AreEqual(1, k[0]);
            Assert.AreEqual(1, k[1], "0.005 x 100 s rounds up to one craft");
            Assert.AreEqual(6, k[2], "0.02 x 300 s");
        }

        [Test]
        public void InputCapacity_CapsIt_ButNeverBelowOneCraft()
        {
            var k = WorldPrimer.CraftsToPrime(new List<WorldPrimer.Node>
            {
                Make(1f / 600f, 600f, 1, 2),
                Make(1f, 1f, 2, 3, qty: 4, cap: 20),     // wants 600 crafts, holds 20 / 4 = 5
                Make(1f, 1f, 2, 5, qty: 30, cap: 20),    // one craft does not even fit: still one
            });
            Assert.AreEqual(5, k[1]);
            Assert.AreEqual(1, k[2]);
        }

        [Test]
        public void ClosedLoop_DoesNotRecurseForever()
        {
            // Chemistry cycles: A makes what B eats and B makes what A eats.
            var k = WorldPrimer.CraftsToPrime(new List<WorldPrimer.Node>
            {
                Make(0.1f, 10f, 1, 2),
                Make(0.1f, 10f, 2, 1),
            });
            Assert.AreEqual(2, k.Length);
            Assert.GreaterOrEqual(k[0], 1);
            Assert.GreaterOrEqual(k[1], 1);
        }

        [Test]
        public void Phase_IsSpreadAndNeverFinishesOnTheFirstFrame()
        {
            var seen = new HashSet<int>();
            for (int x = 0; x < 22; x++)
                for (int y = 0; y < 22; y++)
                {
                    float p = WorldPrimer.Phase(x, y);
                    Assert.That(p, Is.GreaterThanOrEqualTo(0f).And.LessThan(0.9f));
                    seen.Add((int)(p * 10));
                }
            Assert.GreaterOrEqual(seen.Count, 8, "phases cover most of the craft");
            Assert.AreNotEqual(WorldPrimer.Phase(5, 5), WorldPrimer.Phase(6, 5), "neighbours differ");
        }

        [Test]
        public void OversuppliedItems_AreTheSpareOutputs_NotByproducts()
        {
            var snap = new IdleCollectionSnapshot();
            snap.chains.Add(new IdleChainEntry { itemId = 5, itemsPerSecond = 0.01f, endsAtEntropySink = true });
            snap.chains.Add(new IdleChainEntry { itemId = 6, itemsPerSecond = 0.2f, endsAtEntropySink = false });   // kept
            snap.chains.Add(new IdleChainEntry { itemId = 7, itemsPerSecond = 1f, endsAtEntropySink = true, notDelivered = true });
            var items = WorldPrimer.OversuppliedItems(snap);
            CollectionAssert.AreEquivalent(new[] { 5, 6 }, items);
        }

        [Test]
        public void ByCell_KeysTheAnalyzerRatesByAnchor_DropsIdleOnes()
        {
            var a = new BuildingSaveData { position = new[] { 3, 4 } };
            var b = new BuildingSaveData { position = new[] { 7, 1 } };
            var byCell = WorldPrimer.ByCell(new Dictionary<BuildingSaveData, float> { { a, 0.5f }, { b, 0f } });
            Assert.AreEqual(1, byCell.Count);
            Assert.AreEqual(0.5f, byCell[new UnityEngine.Vector2Int(3, 4)]);
        }
    }
}
