using System.Linq;
using NUnit.Framework;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// The crew world's buildings in the Forge glow look (owner picks 2026-12-09: option B for every production building,
    /// Forge B for the Blast Furnace, one design for each base building). Concepts: scripts/metal_items/mockup_crew_buildings.py;
    /// baked by bake_meshes.py into MetalBodies.bytes as crew_&lt;key&gt;_&lt;piece&gt;; drawn by CrewBuildingStructure.
    /// Run Import Game Data first.
    /// </summary>
    public class CrewLookTests
    {
        const int TriBudget = 12000;   // mobile building budget (blender-skills polycount-budgets: 8-25k)

        static BuildingSO[] Engineering() =>
            Resources.Load<BuildingDatabaseSO>("BuildingDatabase").allBuildings
                .Where(b => b != null && b.world == WorldGate.Engineering).ToArray();

        [Test]
        public void EveryEngineeringBuilding_HasABakedLook_NoPlaceholderCube()
        {
            var buildings = Engineering();
            Assert.Greater(buildings.Length, 10);
            foreach (var b in buildings)
            {
                var k = b.structureKind;
                Assert.AreNotEqual(BuildingStructureKind.None, k, $"{b.id} still uses the placeholder cube");
                bool crew = CrewBuildingStructure.Handles(k);
                Assert.IsTrue(crew || k == BuildingStructureKind.MaterialsForge || k == BuildingStructureKind.ScrewDrill,
                    $"{b.id}: {k} is not a Forge glow look");
                if (crew)
                    Assert.IsNotNull(MetalBodies.Get($"crew_{CrewBuildingStructure.Key(k)}_body"), $"{b.id}: crew_{CrewBuildingStructure.Key(k)}_body not baked");
            }
        }

        [Test]
        public void EveryCrewKind_HasAKey_AndABody_WithinTheBudget()
        {
            for (var k = BuildingStructureKind.HearthRoaster; k <= BuildingStructureKind.MegaSite; k++)
            {
                Assert.IsTrue(CrewBuildingStructure.Handles(k), k.ToString());
                string key = CrewBuildingStructure.Key(k);
                Assert.IsNotNull(key, k.ToString());
                var body = MetalBodies.Get($"crew_{key}_body");
                Assert.IsNotNull(body, key);
                Assert.LessOrEqual(body.triangles.Length / 3, TriBudget, $"{key} body over budget");
            }
            Assert.IsFalse(CrewBuildingStructure.Handles(BuildingStructureKind.ScrewDrill));
            Assert.IsFalse(CrewBuildingStructure.Handles(BuildingStructureKind.None));
        }

        [TestCase("roaster", "spin")]
        [TestCase("dome", "spin")]
        [TestCase("ring", "spin")]
        [TestCase("gantry", "slide")]
        public void MovingPieces_AreBaked_WithTheirPivot(string key, string piece)
        {
            Assert.IsNotNull(MetalBodies.Get($"crew_{key}_{piece}"), $"crew_{key}_{piece}");
            Assert.AreNotEqual(Vector3.zero, MetalBodies.Pivot($"crew_{key}_{piece}"), "the piece moves about its own point");
        }

        [Test]
        public void TheDock_HasNoBakedTruck_TheGameDrawsTheRealOnes()
        {
            // the dock's concept shows a flatbed; the bake leaves it out (CrewAgentRenderer draws the parked trucks)
            var dock = MetalBodies.Get("crew_dock_body");
            Assert.IsNotNull(dock);
            Assert.Less(dock.bounds.min.z, 0f);
            Assert.Greater(dock.bounds.min.z, -1.05f, "nothing reaches past the dock's own 3x2 footprint");
        }

        [Test]
        public void Structure_DrawsTheBody_AndItsMovingPiece_WithTheMetalShader()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                var s = go.AddComponent<CrewBuildingStructure>();
                Assert.IsTrue(s.Initialize(Entity.Null, BuildingStructureKind.HearthRoaster));
                Assert.AreEqual(MetalBodies.Get("crew_roaster_body"), go.GetComponent<MeshFilter>().sharedMesh);
                Assert.AreEqual(MetalLook.ShaderName, go.GetComponent<MeshRenderer>().sharedMaterial.shader.name);
                var spin = go.transform.Find("Spin");
                Assert.IsNotNull(spin, "the rabble shaft");
                Assert.AreEqual(MetalBodies.Pivot("crew_roaster_spin"), spin.localPosition);
                Assert.AreEqual(1f, s.Built, "no entity = built");
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void AKindWithNoMesh_KeepsThePlaceholder()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                var cube = go.GetComponent<MeshFilter>().sharedMesh;
                UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
                Assert.IsFalse(go.AddComponent<CrewBuildingStructure>().Initialize(Entity.Null, BuildingStructureKind.None));
                Assert.AreEqual(cube, go.GetComponent<MeshFilter>().sharedMesh);
            }
            finally
            {
                UnityEngine.TestTools.LogAssert.ignoreFailingMessages = false;
                Object.DestroyImmediate(go);
            }
        }
    }
}
