using System.Linq;
using NUnit.Framework;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Metallurgy's "Forge glow" look (owner pick 2026-12-07): the 16 items, Forge A (crucible pour), Harvester A (screw
    /// drill) and the ore seams, baked by scripts/metal_items/bake_meshes.py into MetalBodies.bytes and drawn by the
    /// MetalForge shader.
    /// </summary>
    public class MetallurgyLookTests
    {
        static readonly string[] MetalItems =
        {
            "hematite", "coal", "silica", "bauxite", "chalcopyrite", "rutile", "iron_oxide", "steel", "aluminium_ingot",
            "copper_wire", "carbon_fiber", "titanium_alloy", "semiconductor_wafer", "aerogel", "superconductor", "metamaterial",
            "pig_iron", "alumina",   // crew-world intermediates, owner ask 2026-12-09 (carried by transporters)
        };

        [Test]
        public void EveryMetallurgyItem_HasItsBakedLook_AndIsRouted()
        {
            foreach (var id in MetalItems)
            {
                Assert.IsTrue(MetalItemVisuals.Has(id), $"{id}: item_{id} missing from MetalBodies.bytes");
                var so = Resources.Load<ItemSO>($"Items/{id}");
                Assert.IsNotNull(so, id);
                Assert.IsTrue(BeltItemVisuals.Has(so), $"{id} is not routed through BeltItemVisuals");
                Assert.AreEqual(BeltItemVisuals.Facing.Camera, BeltItemVisuals.FacingOf(so), $"{id} is baked in the camera's frame");
            }
            Assert.AreEqual(MetalItems.Length, MetalItemVisuals.Ids.Count());
        }

        [TestCase("silica")]
        [TestCase("iron_oxide")]
        public void FormerMoleculeItems_NowUseTheMetalLook(string id)
        {
            var parent = new GameObject("MetalItemTest");
            try
            {
                var visual = BeltItemVisuals.TryCreate(Resources.Load<ItemSO>($"Items/{id}"), parent.transform);
                Assert.IsNotNull(visual, id);
                Assert.AreEqual($"MetalItem_{id}", visual.name);
            }
            finally { Object.DestroyImmediate(parent); }
        }

        [Test]
        public void EveryItem_Builds_WithinTheBudget_AndFitsATile()
        {
            var parent = new GameObject("MetalItemTest");
            try
            {
                foreach (var id in MetalItems)
                {
                    var visual = MetalItemVisuals.TryCreate(id, parent.transform);
                    Assert.IsNotNull(visual, id);
                    var f = visual.GetComponentInChildren<MeshFilter>();
                    Assert.AreEqual(MetalLook.ShaderName, f.GetComponent<MeshRenderer>().sharedMaterial.shader.name, id);
                    // Up to 64 copies can be pooled: the wire coil is the largest.
                    Assert.Less(f.sharedMesh.GetIndexCount(0) / 3, 9000, id);
                    var b = f.sharedMesh.bounds;
                    b.Expand(-0.1f);   // MetalBodies grows bounds by 0.05 a side
                    Assert.Less(Mathf.Max(b.extents.x, b.extents.y, b.extents.z), 0.3f, id);
                }
            }
            finally { Object.DestroyImmediate(parent); }
        }

        [TestCase("steel", true)]
        [TestCase("titanium_alloy", true)]
        [TestCase("hematite", false)]
        [TestCase("silica", false)]
        public void OnlyForgeProducts_LeaveHot(string id, bool hot) => Assert.AreEqual(hot, MetalItemVisuals.IsHot(id));

        [Test]
        public void ForgeDrillAndSeamPieces_AreBaked()
        {
            foreach (var name in new[] { "forge_body", "forge_crucible", "forge_pour", "forge_ingot0", "forge_ingot1", "forge_ingot2",
                                         "drill_body", "drill_auger", "drill_hole", "drill_chunks",
                                         "seam_rock_0", "seam_rock_1", "seam_rock_2" })
                Assert.IsNotNull(MetalBodies.Get(name), name);
        }

        [Test]
        public void Forge_BuildsItsMovingParts_AndJoinsTheCoolingField()
        {
            var host = new GameObject("ForgeTest", typeof(MeshFilter), typeof(MeshRenderer));
            int before = MetalLook.ForgeCount;
            try
            {
                host.AddComponent<MaterialsForgeStructure>().Initialize(Entity.Null);
                Assert.AreEqual(MetalBodies.Get("forge_body"), host.GetComponent<MeshFilter>().sharedMesh);
                foreach (var part in new[] { "Crucible", "Pour", "Ingot0", "Ingot1", "Ingot2" })
                    Assert.IsNotNull(host.transform.Find(part), part);
                Assert.IsFalse(host.transform.Find("Pour").gameObject.activeSelf, "no stream until the crucible tips");
                Assert.AreEqual(before + 1, MetalLook.ForgeCount);
            }
            finally { Object.DestroyImmediate(host); }
            Assert.AreEqual(before, MetalLook.ForgeCount, "a removed forge leaves the cooling field");
        }

        [Test]
        public void Drill_BuildsItsAuger_InTheSeamColour()
        {
            var host = new GameObject("DrillTest", typeof(MeshFilter), typeof(MeshRenderer));
            var field = ScriptableObject.CreateInstance<FieldSO>();
            try
            {
                field.id = "hematite_field";
                field.fieldType = "Ore";
                host.AddComponent<MetalDrillStructure>().Initialize(Entity.Null, field);
                Assert.IsNotNull(host.transform.Find("Auger"));
                var want = MetalLook.SeamGlow(field);
                var got = host.GetComponent<MeshRenderer>().sharedMaterial.GetColor("_Tint");
                Assert.Less(Mathf.Abs(want.r - got.r) + Mathf.Abs(want.g - got.g) + Mathf.Abs(want.b - got.b), 0.01f, $"{got}");
            }
            finally { Object.DestroyImmediate(host); Object.DestroyImmediate(field); }
        }

        [Test]
        public void OreFields_AreSeams_WithAGroundAndARock()
        {
            var field = ScriptableObject.CreateInstance<FieldSO>();
            var go = new GameObject("SeamTest");
            try
            {
                field.id = "coal_field";
                field.fieldType = "Ore";
                Assert.IsTrue(OreSeam.Handles(field));
                go.AddComponent<OreSeam>().Initialize(field, 1f, 4, 9);
                Assert.IsNotNull(go.transform.Find("SeamGround"));
                Assert.IsNotNull(go.transform.Find("SeamRock"));
                field.fieldType = "Quark";
                Assert.IsFalse(OreSeam.Handles(field), "other fields keep the wire grid");
            }
            finally { Object.DestroyImmediate(go); Object.DestroyImmediate(field); }
        }

        [Test]
        public void MetalHarvester_IsTheScrewDrill()
        {
            var so = UnityEditor.AssetDatabase.LoadAssetAtPath<BuildingSO>("Assets/Data/buildings/metal_harvester.asset");
            Assert.IsNotNull(so);
            Assert.AreEqual(BuildingStructureKind.ScrewDrill, so.structureKind);
        }

        [Test]
        public void CraftWatchPreview_ReportsAWrapAsOneFinish()
        {
            var watch = new CraftWatch(Entity.Null);
            watch.Set(0.9f, true);
            Assert.IsFalse(watch.Poll());
            watch.Set(0.05f, true);
            Assert.IsTrue(watch.Poll(), "progress went back to the start: a craft finished");
            Assert.IsFalse(watch.Poll(), "reported once");
        }

        [TestCase(0, 180f)]   // North
        [TestCase(1, 270f)]   // East
        [TestCase(2, 0f)]     // South: the model's own front
        [TestCase(3, 90f)]    // West
        public void FrontYaw_TurnsTheMouldsToTheOutput(int dir, float yaw) =>
            Assert.AreEqual(yaw, MaterialsForgeStructure.YawFor(dir));

        [Test]
        public void MetalForgeShader_IsAlwaysIncluded()
        {
            var settings = UnityEditor.AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset")[0];
            var list = new UnityEditor.SerializedObject(settings).FindProperty("m_AlwaysIncludedShaders");
            bool found = false;
            for (int i = 0; i < list.arraySize; i++)
                found |= list.GetArrayElementAtIndex(i).objectReferenceValue == Shader.Find(MetalLook.ShaderName);
            Assert.IsTrue(found, "only found by name in code: stripped from a build otherwise");
        }
    }
}
