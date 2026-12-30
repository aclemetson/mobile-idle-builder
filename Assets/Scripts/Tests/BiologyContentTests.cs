using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Biology track content (Chem/Bio Biology track), B1 slice: the new Biology research branch,
    /// the biology_lab world gate, the organic fields + site_bio_lab, the Organic Harvester /
    /// Biosynthesizer buildings, and the B1 Biomolecule items. Loads generated assets, so it also
    /// exercises the Biology enum additions end-to-end. Run MobileIdleBuilder > Import Game Data first.
    /// </summary>
    [TestFixture]
    public class BiologyContentTests
    {
        // ── Enum additions ─────────────────────────────────────────────────────

        [Test]
        public void BiologyEnums_Exist()
        {
            Assert.IsTrue(System.Enum.IsDefined(typeof(ResearchBranch), "Biology"), "ResearchBranch.Biology");
            Assert.IsTrue(System.Enum.IsDefined(typeof(ItemCategory), "Biomolecule"), "ItemCategory.Biomolecule");
            Assert.IsTrue(System.Enum.IsDefined(typeof(ItemCategory), "CellPart"), "ItemCategory.CellPart");
            Assert.IsTrue(System.Enum.IsDefined(typeof(ItemCategory), "Organism"), "ItemCategory.Organism");
        }

        // ── Chemistry's delivery stages open Biology; biology_lab is its first research ──

        [Test]
        public void BiologyWorld_UnlocksFromTasksDeliveredInChemistry()
        {
            // 2026-12-07: like Chemistry (Physics stages) and Engineering (Biology stages), Biology opens from the
            // Path to Biology delivered to the Calorimeter in Chemistry.
            var wdb = Resources.Load<WorldDatabaseSO>("WorldDatabase");
            var bio = System.Array.Find(wdb.allWorlds, w => w != null && w.id == "world_biology");
            Assert.IsNotNull(bio, "world_biology missing");
            Assert.IsTrue(bio.unlockByTasks, "world_biology opens from delivery stages");
            Assert.IsEmpty(bio.prereqUnlockIds, "no research opens Biology any more");
            Assert.AreEqual(0, bio.unlockCost);
            CollectionAssert.Contains(bio.siteIds, "site_bio_lab", "world_biology owns site_bio_lab");

            WorldTasks.All = null;   // the imported sets
            var tasks = WorldTasks.For("world_biology");
            Assert.IsNotNull(tasks, "Resources/WorldTaskSets has Biology's tasks: run Import Game Data");
            Assert.AreEqual(WorldGate.Chemistry, tasks.deliverIn);
            Assert.GreaterOrEqual(tasks.stages.Length, 3);
            var save = new SaveData();
            Assert.IsFalse(WorldService.PrereqsMet(save, bio, tasks));
            WorldTasks.SetStage(save, tasks, tasks.stages.Length);
            Assert.IsTrue(WorldService.PrereqsMet(save, bio, tasks));
        }

        [Test]
        public void BiologyLab_IsTheFirstBiologyResearch()
        {
            var rdb = Resources.Load<ResearchDatabaseSO>("ResearchDatabase");
            Assert.IsNotNull(rdb, "ResearchDatabase missing — run Import Game Data");
            var lab = System.Array.Find(rdb.allResearch, r => r != null && r.id == "biology_lab");
            Assert.IsNotNull(lab, "biology_lab research missing");
            Assert.AreEqual(ResearchBranch.Biology, lab.branch, "biology_lab is on the Biology branch");
            Assert.AreEqual("world_biology", lab.world, "sits in the Biology research tab");
            Assert.AreEqual("world_biology", lab.requiredWorld, "researchable once Biology is open");
            Assert.IsEmpty(lab.prerequisites, "nothing in Chemistry leads to it: the tasks open Biology");
            var atp = System.Array.Find(rdb.allResearch, r => r != null && r.id == "energy_currency");
            Assert.IsNull(System.Array.Find(atp.unlocksResearch, r => r != null && r.id == "biology_lab"));
            Assert.Less(lab.costBaseCurrency, atp.costBaseCurrency, "woven worlds (2026-12-17): once Biology is open, a run starts it before ATP");
        }

        // ── site_bio_lab introduces the organic fields, zeroes the physics fields ─

        [Test]
        public void BiologySite_IntroducesOrganicFields()
        {
            var siteDb = Resources.Load<SiteDatabaseSO>("SiteDatabase");
            Assert.IsNotNull(siteDb, "Resources/SiteDatabase.asset missing — run Import Game Data");
            var bio = System.Array.Find(siteDb.allSites, s => s != null && s.id == "site_bio_lab");
            Assert.IsNotNull(bio, "site_bio_lab missing from SiteDatabase");

            var byField = new Dictionary<string, SiteFieldOverride>();
            foreach (var ov in bio.fieldOverrides)
                if (ov?.field != null) byField[ov.field.id] = ov;

            // Physics fields removed.
            foreach (var removed in new[] { "quark_field", "electron_field" })
            {
                Assert.IsTrue(byField.ContainsKey(removed), $"expected {removed} override present");
                Assert.AreEqual(0f, byField[removed].densityMultiplier, $"{removed} should be removed (0)");
            }

            // Organic fields introduced with type "Organic", each dropping one of the molecules of life
            // (2026-11-23: dipeptides, glucose, phospholipids, AMP and ATP replaced the generic precursors).
            var expectedDrop = new Dictionary<string, string>
            {
                { "sugar_field",      "glucose" },
                { "amino_acid_field", "dipeptide" },
                { "lipid_field",      "phospholipid" },
                { "nucleotide_field", "amp" },
                { "atp_field",        "atp" },
            };
            foreach (var kvp in expectedDrop)
            {
                string fid = kvp.Key;
                Assert.IsTrue(byField.ContainsKey(fid), $"organic field '{fid}' not introduced on site_bio_lab");
                var field = byField[fid].field;
                Assert.AreEqual(0f, byField[fid].densityMultiplier, $"{fid} is bought and placed by the player");
                Assert.IsTrue(FieldPurchaseService.IsForSale(field), $"{fid} is for sale");
                Assert.AreEqual("Organic", field.fieldType, $"{fid}.fieldType should be 'Organic'");
                Assert.IsNotEmpty(field.drops, $"{fid} should drop items");
                bool dropsExpected = false;
                foreach (var d in field.drops)
                {
                    Assert.IsNotNull(d.item, $"{fid} has an unresolved drop");
                    Assert.IsTrue(d.item.category == ItemCategory.OrganicCompound || d.item.category == ItemCategory.Molecule,
                        $"{fid} should drop a molecule of life (got {d.item.id})");
                    Assert.IsTrue(string.IsNullOrEmpty(d.item.world), $"{d.item.id} is shared by Chemistry and Biology");
                    if (d.item.id == kvp.Value) dropsExpected = true;
                }
                Assert.IsTrue(dropsExpected, $"{fid} should drop {kvp.Value}");
            }
        }

        // ── Buildings gated by biology_lab, harvester on Organic fields ────────

        [Test]
        public void BiologyBuildings_ExistAndAreGated()
        {
            var bdb = Resources.Load<BuildingDatabaseSO>("BuildingDatabase");
            Assert.IsNotNull(bdb, "BuildingDatabase missing");

            var harvester = System.Array.Find(bdb.allBuildings, b => b != null && b.id == "organic_harvester");
            Assert.IsNotNull(harvester, "organic_harvester missing");
            CollectionAssert.Contains(harvester.compatibleFields, "Organic",
                "organic_harvester places on Organic fields");
            Assert.AreEqual("biology_lab", harvester.requiredResearch?.id, "organic_harvester gated by biology_lab");
            Assert.IsNotEmpty(harvester.supportedRecipes, "organic_harvester has harvest recipes");

            var synth = System.Array.Find(bdb.allBuildings, b => b != null && b.id == "biosynthesizer");
            Assert.IsNotNull(synth, "biosynthesizer missing");
            Assert.AreEqual("biology_lab", synth.requiredResearch?.id, "biosynthesizer gated by biology_lab");
            var outputs = System.Array.ConvertAll(synth.supportedRecipes,
                r => r != null && r.outputItem != null ? r.outputItem.id : null);
            foreach (var b in new[] { "protein", "carbohydrate", "lipid_membrane", "nucleic_acid" })
                CollectionAssert.Contains(outputs, b, $"biosynthesizer makes {b}");
        }

        // ── B1 items are Biomolecules ──────────────────────────────────────────

        [Test]
        public void B1BiomoleculeItems_ExistWithCategory()
        {
            var items = Resources.LoadAll<ItemSO>("Items");
            foreach (var id in new[] { "protein", "carbohydrate", "lipid_membrane", "nucleic_acid" })
            {
                var item = System.Array.Find(items, i => i.id == id);
                Assert.IsNotNull(item, $"B1 biomolecule '{id}' missing");
                Assert.AreEqual(ItemCategory.Biomolecule, item.category, $"{id} is a Biomolecule");
            }
        }

        // ── B2-B4: research chain / buildings / item categories ────────────────

        [Test]
        public void BiologyB2B4Research_IsChainedAfterLab()
        {
            var rdb = Resources.Load<ResearchDatabaseSO>("ResearchDatabase");
            Assert.IsNotNull(rdb, "ResearchDatabase missing");
            ResearchSO Find(string id) => System.Array.Find(rdb.allResearch, r => r != null && r.id == id);

            // biology_lab -> ... -> cell_biology -> ... -> bio_early_humans
            var expected = new (string id, string prereq, long cost)[]
            {
                ("cell_biology",       "bio_nucleic_acids",  0L),
                ("bio_endosymbiosis",  "cell_biology",       0L),
                ("multicellular_life", "bio_endosymbiosis",  0L),
                ("bio_animals",        "multicellular_life", 0L),
                ("bio_land_animals",   "bio_animals",        0L),
                ("bio_mammals",        "bio_land_animals",   0L),
                ("ecosystems",         "bio_mammals",        0L),
                ("bio_early_humans",   "ecosystems",         0L),
            };
            foreach (var (id, prereq, cost) in expected)
            {
                var node = Find(id);
                Assert.IsNotNull(node, $"{id} research missing");
                Assert.AreEqual(ResearchBranch.Biology, node.branch, $"{id} is on the Biology branch");
                Assert.GreaterOrEqual(node.costBaseCurrency, Find(prereq).costBaseCurrency, $"{id} never costs less than {prereq}");
                Assert.IsNotNull(System.Array.Find(node.prerequisites, p => p != null && p.id == prereq),
                    $"{id} must require {prereq}");
            }

            var lab = Find("biology_lab");
            Assert.IsNotNull(System.Array.Find(lab.unlocksResearch, r => r != null && r.id == "bio_proteins"),
                "biology_lab must unlock bio_proteins");
        }

        [Test]
        public void BiologyB2B4Buildings_ExistAndAreGated()
        {
            var bdb = Resources.Load<BuildingDatabaseSO>("BuildingDatabase");
            Assert.IsNotNull(bdb, "BuildingDatabase missing");
            BuildingSO Find(string id) => System.Array.Find(bdb.allBuildings, b => b != null && b.id == id);

            var gates = new (string building, string research)[]
            {
                ("cell_assembler",  "bio_glycoproteins"),
                ("tissue_culture",  "bio_endosymbiosis"),
                ("bioreactor",      "bio_animals"),
            };
            foreach (var (building, research) in gates)
            {
                var b = Find(building);
                Assert.IsNotNull(b, $"{building} missing");
                Assert.AreEqual(research, b.requiredResearch?.id, $"{building} gated by {research}");
                Assert.IsNotEmpty(b.supportedRecipes, $"{building} has recipes");
            }
        }

        // Every step of the climb is made from things the player can already make when its research opens.
        [Test]
        public void TheClimb_NeedsOnlyWhatEarlierResearchOpened()
        {
            var rdb     = Resources.Load<ResearchDatabaseSO>("ResearchDatabase");
            var recipes = Resources.Load<RecipeDatabaseSO>("RecipeDatabase").allRecipes;
            var made    = new HashSet<string>();
            var node    = System.Array.Find(rdb.allResearch, r => r != null && r.id == "biology_lab");
            while (node != null)
            {
                foreach (var r in recipes)
                    if (r != null && r.outputItem != null && r.requiredResearch == node) made.Add(r.outputItem.id);
                foreach (var r in recipes)
                    if (r != null && r.requiredResearch == node && r.outputItem != null)
                        foreach (var i in r.inputs)
                            Assert.IsTrue(made.Contains(i.item.id), $"{r.outputItem.id} needs {i.item.id}");
                node = System.Array.Find(rdb.allResearch, r => r != null && r.world == "world_biology"
                    && r.track == ResearchTrack.Main && System.Array.Exists(r.prerequisites, p => p == node));
            }
            Assert.Contains("early_humans", new List<string>(made), "the chain ends with Early Humans");
        }

        [Test]
        public void B2B4Items_HaveExpectedCategories()
        {
            var items = Resources.LoadAll<ItemSO>("Items");
            ItemSO Find(string id) => System.Array.Find(items, i => i.id == id);

            var expected = new (string id, ItemCategory cat)[]
            {
                ("ribosome",         ItemCategory.CellPart),
                ("mitochondria",     ItemCategory.CellPart),
                ("cell_membrane",    ItemCategory.CellPart),
                ("prokaryotic_cell", ItemCategory.CellPart),
                ("eukaryotic_cell",  ItemCategory.CellPart),
                ("tissue",           ItemCategory.Organism),
                ("organ",            ItemCategory.Organism),
                ("organism",         ItemCategory.Organism),
                ("fish",             ItemCategory.Organism),
                ("amphibian",        ItemCategory.Organism),
                ("reptile",          ItemCategory.Organism),
                ("mammal",           ItemCategory.Organism),
                ("ecosystem",        ItemCategory.Organism),
                ("early_humans",     ItemCategory.Organism),
            };
            foreach (var (id, cat) in expected)
            {
                var item = Find(id);
                Assert.IsNotNull(item, $"B2-B4 item '{id}' missing");
                Assert.AreEqual(cat, item.category, $"{id} category");
            }
        }
    }
}
