using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>The [Parity] log (2026-12-07): live vs idle-snapshot lines the owner hands back from playtests.</summary>
    [TestFixture]
    public class ParityReportTests
    {
        [Test]
        public void Report_ComparesIncomeBuildingsAndDeliveries()
        {
            var text = ParityReport.Build("world_biology", 5, 600f, 3_000_000d, 10_000f,
                new[]
                {
                    new ParityReport.Building { Cell = new Vector2Int(9, 6), RecipeId = 200, Crafts = 30, AtpWait = 60f,
                                                SnapshotCraftsPerSecond = 0.025f },
                },
                new Dictionary<int, float> { { 7, 0.01f } },
                new Dictionary<int, long> { { 7, 4 }, { 8, 2 } },
                id => id == 7 ? "organ" : "tissue", "floating 3/10, waiting 2, 40/min");

            StringAssert.Contains("live=5000/s snapshot=10000/s ratio=0.50", text);
            StringAssert.Contains("atp[floating 3/10", text);
            StringAssert.Contains("b(9,6) r200 crafts/min live=3.00 snap=1.50 ratio=2.00 n=30 atpWait=10%", text);
            StringAssert.Contains("demon organ live=4 snap=6.0", text);
            StringAssert.Contains("demon tissue live=2 snap=0.0", text, "items the snapshot doesn't expect still show");
            foreach (var line in text.Split('\n')) StringAssert.StartsWith("[Parity]", line);
        }

        [Test]
        public void Report_NoSnapshot_SaysNotApplicable()
        {
            var text = ParityReport.Build("world_physics", 0, 120f, 0d, 0f, null, null, null, null, null);
            StringAssert.Contains("ratio=n/a", text);
        }
    }
}
