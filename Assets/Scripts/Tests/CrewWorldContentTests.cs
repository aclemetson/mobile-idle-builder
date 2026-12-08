using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// C2a (2026-12-08): one crew world, Engineering, from ore to the Dyson Sphere. Ores are mined on its own site
    /// (site_foundry), the metalworking buildings smelt them, and its research is one chain from Ore Prospecting to
    /// Metamaterials, then Circuitry onwards. Run Import Game Data first.
    /// </summary>
    [TestFixture]
    public class CrewWorldContentTests
    {
        ResearchSO[] _research;
        BuildingSO[] _buildings;
        static readonly string[] CrewBuildingIds = { "roaster", "blast_furnace", "rolling_mill", "electrolysis_cell", "alloy_forge", "fab" };

        [OneTimeSetUp]
        public void Load()
        {
            _research  = Resources.Load<ResearchDatabaseSO>("ResearchDatabase").allResearch.Where(r => r != null).ToArray();
            _buildings = Resources.Load<BuildingDatabaseSO>("BuildingDatabase").allBuildings.Where(b => b != null).ToArray();
        }

        [Test]
        public void ResearchIsOneChain_InsideEngineering_NeverCheaperThanTheNodeBefore()
        {
            var chain = new[] { "ore_prospecting", "base_metals", "roasting", "steelmaking", "electrolysis",
                                "light_alloys", "semiconductors", "superconductors", "metamaterials", "circuitry" };
            ResearchSO prev = null;
            foreach (var id in chain)
            {
                var r = _research.Single(x => x.id == id);
                Assert.AreEqual(WorldGate.Engineering, r.requiredWorld, id);
                Assert.AreEqual(WorldGate.Engineering, r.world, id);
                if (prev != null)
                {
                    Assert.IsTrue(r.prerequisites.Any(p => p != null && p.id == prev.id), $"{id} needs {prev.id}");
                    Assert.GreaterOrEqual(r.costBaseCurrency, prev.costBaseCurrency, id);
                }
                prev = r;
            }
        }

        [Test]
        public void Circuitry_NeedsMetamaterials()
        {
            var circuitry = _research.Single(r => r.id == "circuitry");
            CollectionAssert.AreEqual(new[] { "metamaterials" }, circuitry.prerequisites.Where(p => p != null).Select(p => p.id).ToArray());
            var meta = _research.Single(r => r.id == "metamaterials");
            Assert.IsTrue(meta.unlocksResearch.Any(r => r != null && r.id == "circuitry"), "Metamaterials points on to Circuitry");
        }

        [Test]
        public void EveryEngineeringResearch_NeedsTheEngineeringWorld()
        {
            foreach (var id in new[] { "ore_prospecting", "base_metals", "roasting", "steelmaking", "electrolysis",
                                       "light_alloys", "semiconductors", "superconductors", "metamaterials", "circuitry",
                                       "containment", "structures", "antimatter", "gravitics", "dyson_engineering" })
                Assert.AreEqual(WorldGate.Engineering, _research.Single(r => r.id == id).requiredWorld, id);
        }

        [Test]
        public void BiologysPath_UnlocksTheEngineeringWorld()
        {
            var sets = Resources.LoadAll<WorldTaskSO>("WorldTaskSets");
            var tasks = sets.Single(t => t.worldId == WorldGate.Engineering);
            Assert.AreEqual(WorldGate.Biology, tasks.deliverIn);
            CollectionAssert.AreEqual(new[] { "metal_task_1", "metal_task_2", "metal_task_3", "metal_task_4" },
                                      tasks.stages.Select(s => s.id).ToArray(), "stage ids keep their old names (saves keep counts by id)");
            Assert.IsFalse(sets.Any(t => t.deliverIn == WorldGate.Engineering), "nothing is delivered in Engineering to open another world");
            var world = Resources.Load<WorldDatabaseSO>("WorldDatabase").allWorlds.Single(w => w != null && w.id == WorldGate.Engineering);
            Assert.IsTrue(world.unlockByTasks);
            CollectionAssert.AreEqual(new[] { "site_foundry" }, world.siteIds);
            Assert.IsNotNull(world.tutorialFlow, "the one crew world has the old Metallurgy tutorial");
            Assert.AreEqual("tutorial_metallurgy", world.tutorialFlow.name);
        }

        [Test]
        public void Engineering_HasOneGridExpansionLine_OnTheOreCosts()
        {
            var lines = _research.Where(r => r.id.StartsWith("grid_expansion_") && r.world == WorldGate.Engineering).OrderBy(r => r.id).ToArray();
            CollectionAssert.AreEqual(Enumerable.Range(1, 4).Select(n => "grid_expansion_engineering_" + n).ToArray(),
                                      lines.Select(r => r.id).ToArray());
            CollectionAssert.AreEqual(new long[] { 6_000_000_000L, 12_000_000_000L, 24_000_000_000L, 48_000_000_000L },
                                      lines.Select(r => r.costBaseCurrency).ToArray(), "the Metallurgy line's costs: the world starts at ores");
            CollectionAssert.AreEqual(new[] { 900f, 1170f, 1521f, 1977f }, lines.Select(r => (float)r.durationSeconds).ToArray());
            Assert.AreEqual("ore_prospecting", lines[0].prerequisites.Single().id);
        }

        [Test]
        public void CrewBuildings_MineAndSmelt_WithoutPower()
        {
            var harvester = _buildings.Single(b => b.id == "metal_harvester");
            foreach (var b in new[] { harvester }.Concat(_buildings.Where(x => CrewBuildingIds.Contains(x.id))))
            {
                Assert.AreEqual(WorldGate.Engineering, b.world, b.id);
                Assert.IsFalse(b.requiresPower, $"{b.id}: generators are Physics-only");
            }
            Assert.AreEqual(WorldGate.Engineering, _buildings.Single(b => b.id == "component_fabricator").world);
            CollectionAssert.Contains(harvester.compatibleFields, "Ore");
            var made = _buildings.Where(x => CrewBuildingIds.Contains(x.id))
                .SelectMany(x => x.supportedRecipes).Select(r => r.outputItem.id).ToList();
            foreach (var id in new[] { "iron_oxide", "pig_iron", "steel", "alumina", "aluminium_ingot", "copper_cathode", "copper_wire",
                                       "titanium_alloy", "carbon_fiber", "metallurgical_silicon", "semiconductor_wafer", "aerogel",
                                       "superconductor", "metamaterial" })
                CollectionAssert.Contains(made, id, $"the six metalworking buildings make {id}");
        }

        [Test]
        public void BiologyBuildings_RunWithoutPower()
        {
            foreach (var id in new[] { "organic_harvester", "biosynthesizer", "cell_assembler", "tissue_culture", "bioreactor" })
                Assert.IsFalse(_buildings.Single(b => b.id == id).requiresPower, $"{id}: generators are Physics-only");
        }

        [Test]
        public void FoundrySite_ListsEveryOre_BoughtAfterItsResearch()
        {
            var site = Resources.Load<SiteDatabaseSO>("SiteDatabase").allSites.Single(s => s != null && s.id == "site_foundry");
            var ores = site.fieldOverrides.Where(o => o?.field != null && o.field.fieldType == "Ore").ToList();
            Assert.AreEqual(6, ores.Count);
            foreach (var o in ores)
            {
                Assert.AreEqual(0f, o.densityMultiplier, $"{o.field.id} is bought, not placed up front");
                Assert.AreEqual(WorldGate.Engineering, o.field.world);
                Assert.IsNotEmpty(o.field.purchaseResearchId, o.field.id);
            }
            Assert.IsFalse(Resources.Load<SiteDatabaseSO>("SiteDatabase").allSites.Any(s => s != null && s.id == "site_assembly"),
                           "the Assembly Bay is gone");
        }

        [Test]
        public void ShopTracks_FurnaceHeatAndPrecision_BothBelongToEngineering()
        {
            Assert.AreEqual(WorldGate.Engineering, PersistentUpgradeService.FindDef("furnace_heat").world);
            Assert.AreEqual(WorldGate.Engineering, PersistentUpgradeService.FindDef("precision").world);
        }

        [Test]
        public void OneCrewWorld_IsCrewWorld_OnlyForEngineering()
        {
            Assert.IsTrue(WorldGate.IsCrewWorld(WorldGate.Engineering));
            Assert.IsFalse(WorldGate.IsCrewWorld(WorldGate.Biology));
        }

        [Test]
        public void NoDataOrCodeNamesTheRetiredWorld()
        {
            // Built in two pieces so this file does not name it either.
            string retired = "world_" + "metallurgy";
            var roots = new[]
            {
                (Path.Combine(Application.dataPath, "Scripts"), "*.cs"),
                (Path.Combine(Application.dataPath, "Data"), "*.json"),
                (Path.Combine(Application.dataPath, "Data"), "*.asset"),
                (Path.Combine(Application.dataPath, "Resources"), "*.json"),
                (Path.Combine(Application.dataPath, "Resources"), "*.asset"),
            };
            var hits = roots.Where(r => Directory.Exists(r.Item1))
                            .SelectMany(r => Directory.EnumerateFiles(r.Item1, r.Item2, SearchOption.AllDirectories))
                            .Where(f => File.ReadAllText(f).Contains(retired))
                            .Select(f => f.Replace(Application.dataPath, "Assets").Replace('\\', '/'))
                            // the one-time save reset has to name the old world to clear it from tester saves
                            .Where(f => !f.EndsWith("/CrewWorldReset.cs") && !f.EndsWith("/CrewWorldResetTests.cs"))
                            .ToList();
            Assert.IsEmpty(hits, "these still name the retired world: " + string.Join(", ", hits));
        }
    }
}
