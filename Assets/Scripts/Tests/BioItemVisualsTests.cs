using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>Biology's 19 products as soft living things (BioItemVisuals, baked by scripts/bio_buildings/build_meshes.py).</summary>
    public class BioItemVisualsTests
    {
        static bool IsBiologyProduct(ItemSO so) =>
            so != null && (so.category == ItemCategory.Biomolecule || so.category == ItemCategory.CellPart || so.category == ItemCategory.Organism);

        [Test]
        public void EveryBiologyProduct_HasASoftBodyLook_NotItsIconTile()
        {
            int products = 0;
            foreach (var so in Resources.LoadAll<ItemSO>("Items"))
            {
                if (!IsBiologyProduct(so)) continue;
                products++;
                Assert.IsTrue(BioItemVisuals.Has(so.id), $"{so.id} has no entry in BioItems.json");
                Assert.IsTrue(BeltItemVisuals.Has(so), $"{so.id} is not routed through BeltItemVisuals");
                Assert.IsNotNull(BioBodies.Get("item_" + so.id), $"{so.id}: mesh item_{so.id} missing from BioBodies.bytes");
            }
            Assert.AreEqual(19, products);
        }

        [Test]
        public void EveryItem_Builds_WithinTheBudget_AndItsSkinIfItHasOne()
        {
            var parent = new GameObject("BioItemTest");
            try
            {
                foreach (var id in BioItemVisuals.Ids)
                {
                    var visual = BioItemVisuals.TryCreate(id, parent.transform);
                    Assert.IsNotNull(visual, id);
                    long triangles = 0;
                    foreach (var f in visual.GetComponentsInChildren<MeshFilter>())
                    {
                        Assert.IsNotNull(f.sharedMesh, $"{id}/{f.name}");
                        triangles += f.sharedMesh.GetIndexCount(0) / 3;
                    }
                    // Up to 64 copies of an item can be pooled: keep each about the size of an energy molecule.
                    Assert.Less(triangles, 6000, id);
                    Assert.AreEqual(BioItemVisuals.HasSkin(id), visual.transform.Find("Skin") != null, $"{id} skin");
                }
            }
            finally { Object.DestroyImmediate(parent); }
        }

        [Test]
        public void Items_FitInATile()
        {
            foreach (var id in BioItemVisuals.Ids)
            {
                var b = BioBodies.Get("item_" + id).bounds;
                b.Expand(-0.2f);   // BioBodies grows every mesh's bounds by 0.2 for the shader's motion
                Assert.Less(Mathf.Max(b.extents.x, b.extents.y, b.extents.z), 0.3f, id);
                Assert.Greater(Mathf.Max(b.extents.x, b.extents.y, b.extents.z), 0.1f, id);
            }
        }

        [TestCase("fish")]
        [TestCase("organism")]
        [TestCase("prokaryotic_cell")]
        [TestCase("amphibian")]
        [TestCase("reptile")]
        [TestCase("mammal")]
        public void Swimmers_FaceTheWayTheyTravel(string id)
        {
            Assert.AreEqual(BeltItemVisuals.Facing.AlongBelt, BioItemVisuals.FacingOf(id));
        }

        [TestCase("protein")]
        [TestCase("nucleic_acid")]
        [TestCase("eukaryotic_cell")]
        [TestCase("organ")]
        [TestCase("early_humans")]
        public void TheRest_FaceTheCamera(string id)
        {
            Assert.AreEqual(BeltItemVisuals.Facing.Camera, BioItemVisuals.FacingOf(id));
        }

        [Test]
        public void Copies_KeepTheirOwnClock_SoTheyNeverMoveInStep()
        {
            var parent = new GameObject("BioItemTest");
            try
            {
                var a = BioItemVisuals.TryCreate("fish", parent.transform).GetComponentInChildren<MeshRenderer>();
                var b = BioItemVisuals.TryCreate("fish", parent.transform).GetComponentInChildren<MeshRenderer>();
                Assert.AreSame(a.sharedMaterial, b.sharedMaterial, "copies share one material");
                Assert.AreEqual(1f, a.sharedMaterial.GetFloat("_Roam"), "items keep their own clock, not the tile's");
                var pa = new MaterialPropertyBlock();
                var pb = new MaterialPropertyBlock();
                a.GetPropertyBlock(pa);
                b.GetPropertyBlock(pb);
                Assert.AreNotEqual(pa.GetFloat("_Seed"), pb.GetFloat("_Seed"));
            }
            finally { Object.DestroyImmediate(parent); }
        }

        [Test]
        public void Organ_Beats_AndTheHelixTurns()
        {
            var parent = new GameObject("BioItemTest");
            try
            {
                var heart = BioItemVisuals.TryCreate("organ", parent.transform).GetComponentInChildren<MeshRenderer>().sharedMaterial;
                Assert.Greater(heart.GetFloat("_Beat"), 0f);
                var dna = BioItemVisuals.TryCreate("nucleic_acid", parent.transform).GetComponentInChildren<MeshRenderer>().sharedMaterial;
                Assert.Greater(dna.GetFloat("_Spin"), 0f);
            }
            finally { Object.DestroyImmediate(parent); }
        }
    }
}
