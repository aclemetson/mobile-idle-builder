using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>Biology's life forms: generations, mutations, what survives prestige, and offline progress.</summary>
    public class EvolutionTests
    {
        SaveData _save;

        [SetUp]    public void SetUp()    { _save = new SaveData(); Evolution.Evolved.Clear(); }
        [TearDown] public void TearDown() => Evolution.Evolved.Clear();

        static LifeForm Form(string id) => Evolution.Line.Single(f => f.Id == id);
        void Make(string id, int n) => Evolution.Made(_save, Form(id).ItemId, n);

        [Test]
        public void TheLine_RunsFromBacteriaToEarlyHumans() => CollectionAssert.AreEqual(
            new[] { "prokaryotic_cell", "eukaryotic_cell", "organism", "fish", "amphibian", "reptile", "mammal", "early_humans" },
            Evolution.Line.Select(f => f.Id));

        [Test]
        public void EnoughGenerations_OpenTheNextForm_AndAnnounceItOnce()
        {
            var next = Form("eukaryotic_cell");
            Make("prokaryotic_cell", next.Needs - 1);
            Assert.IsFalse(Evolution.IsEvolved(_save, next));
            Make("prokaryotic_cell", 1);
            Make("prokaryotic_cell", 1);
            Assert.IsTrue(Evolution.IsEvolved(_save, next));
            Assert.AreSame(next, Evolution.Evolved.Single());
            Assert.IsFalse(Evolution.IsEvolved(_save, Form("organism")));
        }

        [Test]
        public void AFormAlreadyBeingMade_StaysOpen_InOlderSaves()
        {
            Make("fish", 1);
            Assert.IsTrue(Evolution.IsEvolved(_save, Form("fish")));
        }

        [Test]
        public void Mutations_AreEarnedOnTheWay_WaitForAChoice_AndPassDown()
        {
            var bacterium = Form("prokaryotic_cell");
            Make("prokaryotic_cell", 1000);
            Assert.AreEqual(Evolution.PicksPerForm, Evolution.Pending(_save, bacterium));
            for (int i = 0; i < Evolution.PicksPerForm; i++)
            {
                var options = Evolution.Options(_save, bacterium);
                Assert.AreEqual(Evolution.Choices, options.Distinct().Count());
                CollectionAssert.AreEqual(options, Evolution.Options(_save, bacterium), "reopening doesn't reroll");
                Assert.IsTrue(Evolution.Pick(_save, bacterium, options[0]));
            }
            Assert.IsFalse(Evolution.Pick(_save, bacterium, Gene.Growth), "none left");
            CollectionAssert.AreEqual(Evolution.Genes(_save, bacterium), Evolution.Genes(_save, Form("early_humans")));
        }

        [Test]
        public void Choices_SurviveSaving_AndOlderSavesLoad()
        {
            Make("prokaryotic_cell", 1000);
            var options = Evolution.Options(_save, Form("prokaryotic_cell"));
            _save = JsonUtility.FromJson<SaveData>(JsonUtility.ToJson(_save));
            CollectionAssert.AreEqual(options, Evolution.Options(_save, Form("prokaryotic_cell")));

            _save = JsonUtility.FromJson<SaveData>("{\"currentRun\":{}}");
            Assert.AreEqual(0, Evolution.Generations(_save, Form("prokaryotic_cell")));
            Make("prokaryotic_cell", 1);
            Assert.AreEqual(1, Evolution.Generations(_save, Form("prokaryotic_cell")));
        }

        [Test]
        public void Prestige_ResetsTheForms_ButReachedOnesNeedHalf()
        {
            var next = Form("eukaryotic_cell");
            Make("prokaryotic_cell", 1000);
            Make("eukaryotic_cell", 1);
            PrestigeRunReset.ResetRun(_save, 0);
            Assert.IsFalse(Evolution.IsEvolved(_save, next));
            Assert.AreEqual((next.Needs + 1) / 2, Evolution.Needed(_save, next));
            Assert.AreEqual(Form("organism").Needs, Evolution.Needed(_save, Form("organism")));
        }

        [Test]
        public void Genes_AddUp()
        {
            var fx = Evolution.Effects(new List<Gene> { Gene.Growth, Gene.Growth, Gene.Thrift, Gene.Reach, Gene.Twins });
            Assert.AreEqual(1.2f, fx.Speed, 1e-4f);
            Assert.AreEqual(0.1f, fx.AtpSaving, 1e-4f);
            Assert.AreEqual(1, fx.Reach);
            Assert.AreEqual(1.05f, fx.Output, 1e-4f);
        }

        [Test]
        public void Twins_CountsOnlyTheFormsOwnGenes_SoTheLineDoesNotMultiply()
        {
            var bacterium = Form("prokaryotic_cell");
            var complex   = Form("eukaryotic_cell");

            int Own(LifeForm f, Gene g)
            {
                int n = 0;
                foreach (var x in Evolution.Genes(_save, f)) if (x == g) n++;
                return n;
            }

            // A fixed seed, not the random one Options draws for a fresh save (that made this test flaky: some seeds
            // never offer Twins). Walk seeds in order and keep the first where both forms take Twins, so the inherited
            // case is really exercised; deterministic, and still finds one if the gene list or options change.
            int bacteriumTwins = 0, complexTwins = 0;
            for (int seed = 1; seed <= 500 && (bacteriumTwins == 0 || complexTwins == 0); seed++)
            {
                _save = new SaveData();
                _save.currentRun.evolution.seed = seed;
                Make("prokaryotic_cell", 1000);
                Make("eukaryotic_cell", 1000);
                foreach (var form in new[] { bacterium, complex })
                    while (Evolution.Pending(_save, form) > 0)
                    {
                        var options = Evolution.Options(_save, form);
                        Assert.IsTrue(Evolution.Pick(_save, form, options.Contains(Gene.Twins) ? Gene.Twins : options[0]));
                    }
                bacteriumTwins = Own(bacterium, Gene.Twins);
                complexTwins   = Own(complex, Gene.Twins) - bacteriumTwins;
            }
            Assert.Greater(bacteriumTwins, 0, "a seed where the bacterium takes Twins (inherited by the complex cell)");
            Assert.Greater(complexTwins, 0, "and the complex cell takes its own Twins");
            Assert.AreEqual(1f + Evolution.TwinsStep * complexTwins, Evolution.EffectsOf(_save, complex).Output, 1e-4f,
                "inherited Twins don't count");
            Assert.AreEqual(Evolution.Effects(Evolution.Genes(_save, complex)).Speed, Evolution.EffectsOf(_save, complex).Speed,
                1e-4f, "other genes are inherited");
        }

        [Test]
        public void TimeAway_GainsGenerations_EvenWhenEverythingIsEaten()
        {
            int item = Form("prokaryotic_cell").ItemId;
            var result = new IdleCollectionResult();
            result.LifeFormsMade[item] = 7;
            OfflineCollectionService.ApplyResultToSave(_save, result);
            Assert.AreEqual(7, Evolution.Generations(_save, Form("prokaryotic_cell")));
        }

        [Test]
        public void SavedAtp_GoesTowardTheNextCraft()
        {
            using var world = new World("EvolutionTests");
            var em = world.EntityManager;
            em.AddBuffer<InventorySlot>(em.CreateEntity(typeof(PlayerInventoryTag)));
            em.AddComponentData(em.CreateEntity(), new ActiveWorldRules { LivingWorld = 1 });
            var e = em.CreateEntity();
            em.AddComponentData(e, new BuildingData { IsActive = true, ProductionSpeed = 1f });
            em.AddComponentData(e, new RecipeProcessData { RecipeID = 1, CraftTime = 1f });
            em.AddComponentData(e, new BuildingInventoryConfig { InputCapacity = 100, OutputCapacity = 100 });
            em.AddComponentData(e, new LivingBuilding { AtpPerCraft = 1, Atp = 1, AtpSaving = 0.5f, OutputMult = 2f });
            em.AddBuffer<RecipeInputSlot>(e).Add(new RecipeInputSlot { ItemID = 1, Quantity = 1 });
            em.AddBuffer<RecipeOutputSlot>(e).Add(new RecipeOutputSlot { ItemID = 2, Quantity = 1 });
            em.AddBuffer<BuildingInputSlot>(e).Add(new BuildingInputSlot { ItemID = 1, Quantity = 10 });
            em.AddBuffer<BuildingOutputSlot>(e);
            var production = world.CreateSystem<ProductionSystem>();
            void Craft() { world.SetTime(new Unity.Core.TimeData(0, 1.1f)); production.Update(world.Unmanaged); em.CompleteAllTrackedJobs(); }

            Craft();
            Assert.AreEqual(0, em.GetComponentData<LivingBuilding>(e).Atp);
            Assert.AreEqual(2, SlotBufferUtils.CountInOutputBuffer(em.GetBuffer<BuildingOutputSlot>(e), 2), "twice the output");
            var cell = em.GetComponentData<LivingBuilding>(e);
            cell.Atp = 1;
            em.SetComponentData(e, cell);
            Craft();
            Assert.AreEqual(1, em.GetComponentData<LivingBuilding>(e).Atp, "two halves make one back");
        }
    }
}
