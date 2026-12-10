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

        // ── Workers (A+, owner pick 2026-12-07) and trucks ─────────────────────

        [Test]
        public void EveryRole_HasItsBakedWorker_WalkWorkAndConfused_WithinTheBudget()
        {
            Assert.IsTrue(Crew.CrewBodies.Available, "Resources/CrewBodies.bytes (scripts/crew_workers/bake_workers.py)");
            Assert.AreEqual(CrewSpots.RoleIds.Length, Crew.CrewBodies.Roles.Length);
            for (int r = 0; r < Crew.CrewBodies.Roles.Length; r++)
            {
                StringAssert.AreEqualIgnoringCase(CrewSpots.RoleIds[r], Crew.CrewBodies.Roles[r], "the bake's role order is the game's");
                foreach (var loop in new[] { Crew.CrewBodies.Loop.Walk, Crew.CrewBodies.Loop.Work, Crew.CrewBodies.Loop.Confused })
                {
                    var frames = Crew.CrewBodies.Frames(r, loop);
                    Assert.IsNotNull(frames, $"{Crew.CrewBodies.Roles[r]} {loop}");
                    Assert.GreaterOrEqual(frames.Length, 6, $"{Crew.CrewBodies.Roles[r]} {loop}");
                    var m = frames[0];
                    Assert.LessOrEqual(m.triangles.Length / 3, 2600, "A+ is about 2.1-2.3k triangles");
                    Assert.That(m.bounds.size.y, Is.InRange(0.4f, loop == Crew.CrewBodies.Loop.Confused ? 0.75f : 0.6f), "about half a cell tall (the \"?\" floats above a confused one)");
                    Assert.That(m.bounds.min.y, Is.InRange(-0.06f, 0.02f), "feet on the ground (soles and tools dip a touch below it on contact)");
                }
            }
            int transporter = System.Array.IndexOf(Crew.CrewBodies.Roles, "transporter");
            Assert.IsNotNull(Crew.CrewBodies.Frames(transporter, Crew.CrewBodies.Loop.Carry), "a loaded transporter carries");
            Assert.IsNull(Crew.CrewBodies.Frames(0, Crew.CrewBodies.Loop.Carry), "only transporters carry");
        }

        [Test]
        public void AWorkerAtItsPost_FacesTheBuilding()
        {
            // a 1x1 building at (5, 5): spots south, east, north and west of it face back at it
            var box = new CrewBox(5, 5, 1, 1);
            Assert.AreEqual(new Unity.Mathematics.float2(0, 1), CrewAgentSync.FaceFrom(new Vector2Int(5, 4), box));
            Assert.AreEqual(new Unity.Mathematics.float2(-1, 0), CrewAgentSync.FaceFrom(new Vector2Int(6, 5), box));
            Assert.AreEqual(new Unity.Mathematics.float2(0, -1), CrewAgentSync.FaceFrom(new Vector2Int(5, 6), box));
            Assert.AreEqual(new Unity.Mathematics.float2(1, 0), CrewAgentSync.FaceFrom(new Vector2Int(4, 5), box));
            // a 2x2 at (5, 5) from its first south spot (5, 4): towards the footprint's centre (6, 6)
            var f = CrewAgentSync.FaceFrom(new Vector2Int(5, 4), new CrewBox(5, 5, 2, 2));
            Assert.Greater(f.y, 0.9f);
            Assert.Greater(f.x, 0.2f);
        }

        [Test]
        public void TheMiner_ShovelsAtTheDrill_NotThePickaxe()
        {
            // owner 2026-12-09: a miner tends the screw drill; its work loop is the shovel loop (bake_workers.py WORK/PROP)
            var work = Crew.CrewBodies.Frames(0, Crew.CrewBodies.Loop.Work);
            Assert.IsNotNull(work);
            Assert.AreEqual(12, work.Length);
            Assert.AreEqual(0.75f, Crew.CrewBodies.WorkLoopsPerSecond(0), 1e-6f, "12 frames at 9 fps");
        }

        [Test]
        public void ParkedTrucks_StandInTheDocksFrontHalf_InFourSlots_MiddleFirst()
        {
            Assert.IsNotNull(MetalBodies.Get("crew_truck"), "the dock concept's flatbed");
            var spots = new Vector2[4];
            for (int bay = 0; bay < 4; bay++)
            {
                var t = new CrewService.ParkedTruck { Bay = bay, DockX = 10, DockY = 5, DockW = 3, DockH = 2 };
                spots[bay] = Crew.CrewAgentRenderer.TruckSpot(t);
                Assert.That(spots[bay].x, Is.InRange(10f - 0.5f + 0.25f, 12f + 0.5f - 0.25f), "inside the dock's width (cells 10-12, a cell's centre at its index)");
                Assert.Less(spots[bay].y, 5.5f, "the front half (the shed is at the back)");
            }
            Assert.Less(Mathf.Abs(spots[0].x - 11f), 0.5f, "the first truck takes a middle slot");
            Assert.AreEqual(4, spots.Select(s => s.x).Distinct().Count(), "no two bays share a slot");
        }

        [Test]
        public void NoItemColour_IsMissingShaderMagenta()
        {
            // 2026-12-09: hematite's golden-ratio hue (296 degrees) drew its carried box magenta, read as a missing texture
            for (int id = 0; id < 2000; id++)
            {
                float deg = ItemColors.Hue(id) * 360f;
                Assert.IsFalse(deg >= 275f && deg < 335f, $"item {id}: hue {deg:0}");
            }
            Assert.AreEqual((223 * 0.618034f % 1f + 85f / 360f) % 1f, ItemColors.Hue(223), 1e-5f, "hematite turns into the reds");
        }

        [TestCase("hematite")]
        [TestCase("aluminium_ingot")]
        [TestCase("iron_oxide")]
        [TestCase("pig_iron")]
        [TestCase("alumina")]
        public void TheMagentaHuedCrewItems_HaveABakedModel_ToCarry(string id)
        {
            // carried loads draw the item's own model where it has one (CrewAgentRenderer.LoadModel)
            Assert.IsTrue(MetalItemVisuals.Has(id), id);
            Assert.IsNotNull(MetalBodies.Get("item_" + id), id);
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
