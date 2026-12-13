using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Building upgrade costs are longs (2026-12-11): Tissue Culture's level-4 upgrades (3.2e9) and the Bioreactor's
    /// (up to 1.28e10) pass int.MaxValue, and while the fields were ints the import wrapped them to negative or
    /// tiny prices (the inspector showed "0e"). Every cost in game_data.json must reach its BuildingSO unchanged.
    /// Run Import Game Data first.
    /// </summary>
    [TestFixture]
    public class UpgradeCostRangeTests
    {
        [Serializable] class GdLevel    { public int level; public long cost_base_currency; }
        [Serializable] class GdBuilding
        {
            public string id;
            public List<GdLevel> upgrade_levels, storage_upgrade_levels, input_upgrade_levels, stack_efficiency_levels;
        }
        [Serializable] class GameData   { public List<GdBuilding> buildings; }

        List<GdBuilding> _json;
        Dictionary<string, BuildingSO> _so;

        [OneTimeSetUp]
        public void Load()
        {
            _json = JsonUtility.FromJson<GameData>(File.ReadAllText("Assets/Data/game_data.json")).buildings;
            _so   = Resources.Load<BuildingDatabaseSO>("BuildingDatabase").allBuildings
                             .Where(b => b != null).GroupBy(b => b.id).ToDictionary(g => g.Key, g => g.First());
        }

        static IEnumerable<(int level, long cost)> Costs(List<GdLevel> l) =>
            (l ?? new List<GdLevel>()).Select(x => (x.level, x.cost_base_currency));

        [Test]
        public void TheLateBiologyUpgrades_AreAboveIntMax()
        {
            // The two buildings that broke while the costs were ints.
            Assert.AreEqual(3_200_000_000L, _so["tissue_culture"].upgradeLevels.Single(u => u.level == 4).costBaseCurrency);
            Assert.AreEqual(12_800_000_000L, _so["bioreactor"].upgradeLevels.Single(u => u.level == 4).costBaseCurrency);
        }

        [Test]
        public void EveryUpgradeCost_IsPositiveAndMatchesTheJson()
        {
            var bad = new List<string>();
            foreach (var b in _json)
            {
                if (b == null || string.IsNullOrEmpty(b.id) || !_so.TryGetValue(b.id, out var so)) continue;
                void Check(string kind, IEnumerable<(int level, long cost)> json, Func<int, long?> imported)
                {
                    foreach (var (level, cost) in json)
                    {
                        long? got = imported(level);
                        if (cost < 0)       bad.Add($"{b.id} {kind} L{level}: negative in JSON ({cost})");
                        if (got != cost)    bad.Add($"{b.id} {kind} L{level}: JSON {cost:N0}, asset {got?.ToString("N0") ?? "missing"}");
                    }
                }
                Check("speed",   Costs(b.upgrade_levels),          l => so.upgradeLevels?.Where(u => u.level == l).Select(u => (long?)u.costBaseCurrency).FirstOrDefault());
                Check("storage", Costs(b.storage_upgrade_levels),  l => so.storageUpgradeLevels?.Where(u => u.level == l).Select(u => (long?)u.costBaseCurrency).FirstOrDefault());
                Check("input",   Costs(b.input_upgrade_levels),    l => so.inputUpgradeLevels?.Where(u => u.level == l).Select(u => (long?)u.costBaseCurrency).FirstOrDefault());
                Check("stack",   Costs(b.stack_efficiency_levels), l => so.stackEfficiencyLevels?.Where(u => u.level == l).Select(u => (long?)u.costBaseCurrency).FirstOrDefault());
            }
            Assert.IsEmpty(bad, string.Join("\n", bad));
        }
    }
}
