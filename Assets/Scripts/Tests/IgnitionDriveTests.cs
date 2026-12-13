using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Unity.Core;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Ignition Drive (#645): the prestige hook track that speeds up the opening chain only, through the per-recipe
    /// <see cref="RecipeSpeedBonus"/> table, plus the data flag that marks the chain.
    /// </summary>
    [TestFixture]
    public class IgnitionDriveTests
    {
        // scripts/nucleon_pacing.py OPENING_RECIPES: the quarks-to-Carbon chain slowed x2.5 by the 5 s nucleons.
        private static readonly string[] OpeningRecipes =
        {
            "collect_up_quark", "collect_down_quark", "collect_electron", "collect_neutron",
            "harvest_proton", "harvest_neutron", "proton", "neutron",
            "hydrogen", "assemble_deuterium", "helium_4", "fuse_helium", "fuse_deuterium", "fuse_carbon",
        };

        private World         _world;
        private EntityManager _em;
        private readonly List<RecipeSO> _made = new();

        [SetUp]
        public void SetUp()
        {
            _world = new World("IgnitionDriveTest");
            _em    = _world.EntityManager;
        }

        [TearDown]
        public void TearDown()
        {
            if (_world.IsCreated) _world.Dispose();
            foreach (var r in _made) Object.DestroyImmediate(r);
            _made.Clear();
        }

        private RecipeSO Recipe(int id, bool opening)
        {
            var r = ScriptableObject.CreateInstance<RecipeSO>();
            r.recipeId     = id;
            r.openingChain = opening;
            _made.Add(r);
            return r;
        }

        private DynamicBuffer<RecipeSpeedBonus> Table()
        {
            using var q = _em.CreateEntityQuery(ComponentType.ReadOnly<RecipeSpeedTableTag>());
            return _em.GetBuffer<RecipeSpeedBonus>(q.GetSingletonEntity());
        }

        // ── Catalogue ────────────────────────────────────────────────────────

        [Test]
        public void Catalogue_IgnitionDrive_FourLevelsOf25Percent_75StarsInAll()
        {
            var def = PersistentUpgradeService.FindDef("ignition_drive");
            Assert.IsNotNull(def, "ignition_drive is in the shop");
            Assert.AreEqual(UpgradeEffectType.OpeningChainSpeed, def.effectType);
            Assert.AreEqual(0.25f, def.effectPerLevel, 1e-6f);
            Assert.AreEqual(4, def.maxLevel);
            CollectionAssert.AreEqual(new[] { 5, 10, 20, 40 }, def.levelCosts);
            Assert.AreEqual(1, def.tier, "the hook is open from the first prestige");
            Assert.IsEmpty(def.prereqs);
            Assert.AreEqual(2f, 1f + def.effectPerLevel * def.maxLevel, 1e-6f, "max level doubles the opening chain");
        }

        // ── Data ─────────────────────────────────────────────────────────────

        [Test]
        public void Data_ExactlyTheOpeningChainIsFlagged()
        {
            var recipes = Resources.Load<RecipeDatabaseSO>("RecipeDatabase").allRecipes.Where(r => r != null).ToArray();
            var flagged = recipes.Where(r => r.openingChain).Select(r => r.id).OrderBy(s => s).ToArray();
            CollectionAssert.AreEqual(OpeningRecipes.OrderBy(s => s).ToArray(), flagged,
                "opening_chain marks the quarks-to-Carbon recipes only (reimport game data after editing it)");
        }

        // ── Table ────────────────────────────────────────────────────────────

        [Test]
        public void Apply_SetsOpeningRecipesOnly()
        {
            var recipes = new[] { Recipe(0, true), Recipe(1, false), Recipe(3, true) };
            RecipeSpeedTable.Apply(_em, recipes, 1.5f);

            var t = Table();
            Assert.AreEqual(4, t.Length, "one entry per id up to the largest");
            Assert.AreEqual(1.5f, RecipeSpeedBonus.Lookup(t, 0), 1e-6f);
            Assert.AreEqual(1f,   RecipeSpeedBonus.Lookup(t, 1), 1e-6f);
            Assert.AreEqual(1f,   RecipeSpeedBonus.Lookup(t, 2), 1e-6f, "an unused id is 1");
            Assert.AreEqual(1.5f, RecipeSpeedBonus.Lookup(t, 3), 1e-6f);
            Assert.AreEqual(1f,   RecipeSpeedBonus.Lookup(t, 9), 1e-6f, "outside the table is 1");
            Assert.AreEqual(1f,   RecipeSpeedBonus.Lookup(t, -1), 1e-6f, "no recipe is 1");
        }

        [Test]
        public void Apply_NoLevels_LeavesTableEmpty_AndReapplyReplaces()
        {
            var recipes = new[] { Recipe(0, true), Recipe(1, false) };
            RecipeSpeedTable.Apply(_em, recipes, 2f);
            RecipeSpeedTable.Apply(_em, recipes, 1f);

            using var q = _em.CreateEntityQuery(ComponentType.ReadOnly<RecipeSpeedTableTag>());
            Assert.AreEqual(1, q.CalculateEntityCount(), "one table entity, reused");
            Assert.AreEqual(0, Table().Length, "no bonus = empty table");
        }

        // ── Live production ──────────────────────────────────────────────────

        private Entity Collector(int recipeId)
        {
            var e = _em.CreateEntity();
            _em.AddComponentData(e, new CollectorData { OutputRate = 1f, Timer = 0f });
            _em.AddComponentData(e, new BuildingData  { IsActive = true });
            _em.AddComponentData(e, new RecipeProcessData { RecipeID = recipeId, CraftTime = 1f });
            _em.AddBuffer<RecipeOutputSlot>(e).Add(new RecipeOutputSlot { ItemID = 3, Quantity = 1 });
            _em.AddBuffer<BuildingOutputSlot>(e);
            _em.AddComponentData(e, new BuildingInventoryConfig { OutputCapacity = 20 });
            return e;
        }

        [Test]
        public void CollectorSystem_OpeningRecipeHarvestsFaster_OthersDoNot()
        {
            var sim = _world.CreateSystemManaged<SimulationSystemGroup>();
            sim.AddSystemToUpdateList(_world.CreateSystem<CollectorSystem>());
            TestSystemOrder.Apply(sim, typeof(CollectorSystem));

            var opening = Collector(0);
            var later   = Collector(1);
            RecipeSpeedTable.Apply(_em, new[] { Recipe(0, true), Recipe(1, false) }, 2f);

            // 1/s collectors: at x2 half a second is a full interval for the opening recipe only.
            _world.SetTime(new TimeData(elapsedTime: 0, deltaTime: 0.5f));
            _world.Update();

            int Count(Entity e) => SlotBufferUtils.CountInOutputBuffer(_em.GetBuffer<BuildingOutputSlot>(e), 3);
            Assert.AreEqual(1, Count(opening), "Ignition Drive speeds up the opening chain's harvesters");
            Assert.AreEqual(0, Count(later),   "and nothing after it");
        }
    }
}
