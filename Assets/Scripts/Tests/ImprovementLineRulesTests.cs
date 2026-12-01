using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Rules behind the improvement lines (#641, 2026-12-01): capacity levels opened by Surplus Containment, the
    /// buildable area grown by Grid Expansion, and Appraisal's item value bonus.
    /// </summary>
    [TestFixture]
    public class ImprovementLineRulesTests
    {
        // ── Surplus Containment → capacity levels ─────────────────────────────

        [Test]
        public void Capacity_EachLineLevelOpensOneMoreCapacityLevel()
        {
            Assert.AreEqual(1, CapacityRules.OpenLevel(0f), "no research: level 1 only (no upgrade rows)");
            Assert.AreEqual(2, CapacityRules.OpenLevel(1f), "Surplus Containment I");
            Assert.AreEqual(6, CapacityRules.OpenLevel(5f), "Surplus Containment V");
        }

        [Test]
        public void Capacity_LockedText_NamesTheLevelNeeded()
        {
            Assert.IsNull(CapacityRules.LockedText(2, 1f));
            Assert.AreEqual("Needs Surplus Containment II", CapacityRules.LockedText(3, 1f));
            Assert.AreEqual("Needs Surplus Containment V", CapacityRules.LockedText(6, 2f));
        }

        // ── Grid Expansion → buildable area ───────────────────────────────────

        [Test]
        public void BuildArea_StartsAtTheCentreTwelve_AndGrowsTwoTilesALevel()
        {
            Assert.AreEqual(new RectInt(4, 4, 12, 12), BuildAreaRules.Area(0, 20, 20));
            Assert.AreEqual(new RectInt(3, 3, 14, 14), BuildAreaRules.Area(1, 20, 20));
            Assert.AreEqual(new RectInt(0, 0, 20, 20), BuildAreaRules.Area(4, 20, 20), "Grid Expansion IV: the whole map");
            Assert.AreEqual(new RectInt(0, 0, 20, 20), BuildAreaRules.Area(9, 20, 20), "never past the map");
        }

        [Test]
        public void BuildArea_HoldsTheStartingDemonAndFields()
        {
            // Origin Domain: Maxwell's Demon (3x3) at (9,9), quark fields at (4,9) (5,9), electron field at (6,8).
            foreach (var c in new[] { new Vector2Int(9, 9), new Vector2Int(11, 11), new Vector2Int(4, 9),
                                      new Vector2Int(5, 9), new Vector2Int(6, 8) })
                Assert.IsTrue(BuildAreaRules.Contains(c.x, c.y, 0, 20, 20), c.ToString());
            Assert.IsFalse(BuildAreaRules.Contains(3, 9, 0, 20, 20));
            Assert.IsFalse(BuildAreaRules.Contains(16, 9, 0, 20, 20));
        }

        [Test]
        public void BuildArea_OnlyPhysicsStartsSmall()
        {
            Assert.IsTrue(BuildAreaRules.AppliesTo(WorldGate.Physics));
            Assert.IsTrue(BuildAreaRules.AppliesTo(null), "no save yet: the Physics map");
            Assert.IsFalse(BuildAreaRules.AppliesTo(WorldGate.Chemistry));
        }

        // ── Appraisal → item value ────────────────────────────────────────────

        [Test]
        public void Appraisal_MultipliesEveryItemPrice()
        {
            try
            {
                ItemStars.SetResearchValueBonus(0f);
                Assert.AreEqual(1f, ItemStars.Multiplier(-12345), 1e-6f);
                int stamp = ItemStars.Stamp;
                ItemStars.SetResearchValueBonus(0.4f);   // Appraisal II
                Assert.AreEqual(1.4f, ItemStars.Multiplier(-12345), 1e-6f);
                Assert.AreNotEqual(stamp, ItemStars.Stamp, "the ECS price table rebuilds");
                ItemStars.SetResearchValueBonus(-1f);
                Assert.AreEqual(0f, ItemStars.ResearchValueBonus, "never below the base price");
            }
            finally { ItemStars.SetResearchValueBonus(0f); }
        }

        // ── Card text ─────────────────────────────────────────────────────────

        [Test]
        public void EffectText_DescribesEachLine()
        {
            string D(ResearchEffectType t, float v) => ResearchEffectText.Describe(new ResearchEffect { type = t, value = v });
            Assert.AreEqual("+20% belt speed", D(ResearchEffectType.ConveyorSpeed, 0.2f));
            Assert.AreEqual("+20% item value", D(ResearchEffectType.ItemValue, 0.2f));
            Assert.AreEqual("+1 building capacity level", D(ResearchEffectType.CapacityLevel, 1f));
            Assert.AreEqual("+2 overpass tiles", D(ResearchEffectType.OverpassSpan, 2f));
            Assert.AreEqual("Buildable area +2 tiles wide and tall", D(ResearchEffectType.BuildArea, 1f));
        }
    }
}
