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
        public void BuildArea_StartsAtFourteen_AndGrowsOneTileEachSideALevel()
        {
            // 2026-12-02: the old 12x12 (4..15) plus one row and column on each side, on a 22x22 map.
            Assert.AreEqual(new RectInt(3, 3, 14, 14), BuildAreaRules.Area(0, 22, 22));
            Assert.AreEqual(new RectInt(2, 2, 16, 16), BuildAreaRules.Area(1, 22, 22));
            Assert.AreEqual(new RectInt(1, 1, 18, 18), BuildAreaRules.Area(2, 22, 22));
            Assert.AreEqual(new RectInt(0, 0, 20, 20), BuildAreaRules.Area(3, 22, 22));
            Assert.AreEqual(new RectInt(0, 0, 22, 22), BuildAreaRules.Area(4, 22, 22), "Grid Expansion IV: the whole map");
            Assert.AreEqual(new RectInt(0, 0, 22, 22), BuildAreaRules.Area(9, 22, 22), "never past the map");
        }

        [Test]
        public void BuildArea_EveryLevelAddsTiles()
        {
            for (int n = 1; n <= BuildAreaRules.MaxRings; n++)
            {
                var a = BuildAreaRules.Area(n - 1, 22, 22);
                var b = BuildAreaRules.Area(n, 22, 22);
                Assert.Greater(b.width * b.height, a.width * a.height, $"Grid Expansion {n} must grow the area");
            }
        }

        [Test]
        public void BuildArea_HoldsTheStartingDemonAndFields()
        {
            // Origin Domain: Maxwell's Demon (3x3) at (9,9), quark fields at (4,9) (5,9), electron field at (6,8).
            foreach (var c in new[] { new Vector2Int(9, 9), new Vector2Int(11, 11), new Vector2Int(4, 9),
                                      new Vector2Int(5, 9), new Vector2Int(6, 8), new Vector2Int(3, 3), new Vector2Int(16, 16) })
                Assert.IsTrue(BuildAreaRules.Contains(c.x, c.y, 0, 22, 22), c.ToString());
            Assert.IsFalse(BuildAreaRules.Contains(2, 9, 0, 22, 22));
            Assert.IsFalse(BuildAreaRules.Contains(17, 9, 0, 22, 22));
        }

        [Test]
        public void BuildArea_FallsBackToPhysicsOnly_WithoutResearchData()
        {
            Assert.IsTrue(BuildAreaRules.AppliesTo(WorldGate.Physics));
            Assert.IsTrue(BuildAreaRules.AppliesTo(null), "no save yet: the Physics map");
            Assert.IsFalse(BuildAreaRules.AppliesTo(WorldGate.Chemistry));
        }

        static ResearchSO Expansion(string world, int value = 1)
        {
            var r = ScriptableObject.CreateInstance<ResearchSO>();
            r.world   = world;
            r.effects = new[] { new ResearchEffect { type = ResearchEffectType.BuildArea, value = value } };
            return r;
        }

        [Test]
        public void BuildArea_EachWorldGrowsOnlyWithItsOwnLine()
        {
            // Owner, 2026-12-02: Grid Expansion is per world, so one world's research never opens another's map.
            var owned = new[] { Expansion(WorldGate.Physics), Expansion(""), Expansion(WorldGate.Chemistry) };
            Assert.AreEqual(2, BuildAreaRules.RingsIn(owned, WorldGate.Physics), "an empty world id is Physics");
            Assert.AreEqual(1, BuildAreaRules.RingsIn(owned, WorldGate.Chemistry));
            Assert.AreEqual(0, BuildAreaRules.RingsIn(owned, WorldGate.Biology));
        }

        [Test]
        public void BuildArea_AWorldWithoutALine_BuildsOnItsWholeMap()
        {
            var all = new[] { Expansion(WorldGate.Physics) };
            Assert.IsTrue(BuildAreaRules.HasLine(all, WorldGate.Physics));
            Assert.IsFalse(BuildAreaRules.HasLine(all, WorldGate.Chemistry));
            Assert.IsTrue(BuildAreaRules.HasLine(new[] { Expansion(WorldGate.Chemistry) }, WorldGate.Chemistry),
                "a world gets a build area as soon as it has its own Grid Expansion research");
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
