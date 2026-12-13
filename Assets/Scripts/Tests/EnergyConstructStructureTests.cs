using NUnit.Framework;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    public class EnergyConstructStructureTests
    {
        private static readonly (BuildingStructureKind kind, int fw, int fh)[] Kinds =
        {
            (BuildingStructureKind.Harvester, 1, 1), (BuildingStructureKind.NucleonHarvester, 2, 1),
            (BuildingStructureKind.StrongForceCombiner, 2, 1), (BuildingStructureKind.BasicGenerator, 1, 1),
            (BuildingStructureKind.PowerRelay, 1, 2), (BuildingStructureKind.AtomGenerator, 2, 1),
            (BuildingStructureKind.IsotopicManipulator, 1, 1), (BuildingStructureKind.FusionReactor, 1, 1),
            (BuildingStructureKind.SpallationChamber, 1, 1), (BuildingStructureKind.RadioactiveContainment, 2, 2),
            (BuildingStructureKind.FissionReactor, 1, 1),
        };

        [Test]
        public void EveryPhysicsBuilding_IsAnEnergyConstruct()
        {
            int physics = 0;
            foreach (var guid in UnityEditor.AssetDatabase.FindAssets("t:BuildingSO"))
            {
                var b = UnityEditor.AssetDatabase.LoadAssetAtPath<BuildingSO>(UnityEditor.AssetDatabase.GUIDToAssetPath(guid));
                if (b == null || b.id == "maxwells_demon" || b.id == "filter" || b.id == "storage") continue;
                if (b.world != "world_physics") continue;
                physics++;
                Assert.IsTrue(EnergyConstructStructure.Handles(b.structureKind), $"{b.id} ({b.structureKind})");
            }
            Assert.AreEqual(12, physics, "the eleven Physics buildings (2026-11-29) and the Deuterium Extractor (lattice L2)");
        }

        [Test]
        public void EveryKind_BuildsAGlowingConstruct()
        {
            foreach (var (kind, fw, fh) in Kinds)
            {
                Assert.IsTrue(EnergyConstructStructure.Handles(kind), kind.ToString());
                var host = new GameObject(kind.ToString(), typeof(MeshFilter), typeof(MeshRenderer));
                try
                {
                    var s = host.AddComponent<EnergyConstructStructure>();
                    s.Initialize(Entity.Null, kind, fw, fh, BeltItemVisuals.UpQuark);
                    Assert.IsNotNull(host.GetComponent<MeshFilter>().sharedMesh, $"{kind}: footprint outline");
                    var construct = host.transform.Find("Construct");
                    Assert.IsNotNull(construct, kind.ToString());
                    var renderers = construct.GetComponentsInChildren<MeshRenderer>();
                    Assert.Greater(renderers.Length, 0, $"{kind}: no parts");
                    foreach (var r in renderers)
                    {
                        Assert.IsNotNull(r.sharedMaterial, $"{kind}/{r.name}");
                        Assert.AreEqual("MobileIdleBuilder/EnergyGlow", r.sharedMaterial.shader.name, $"{kind}/{r.name}");
                    }
                    // 2-long builds are authored along X and turned for a footprint along Z.
                    bool turned = Quaternion.Angle(construct.localRotation, Quaternion.identity) > 1f;
                    Assert.AreEqual(fh > fw, turned, $"{kind} orientation");
                }
                finally { Object.DestroyImmediate(host); }
            }
        }

        [Test]
        public void OnlyPhysicsKindsAreEnergyConstructs()
        {
            foreach (var k in new[] { BuildingStructureKind.None, BuildingStructureKind.MolecularSynthesizer,
                                      BuildingStructureKind.Calorimeter, BuildingStructureKind.Extractor,
                                      BuildingStructureKind.MaterialsForge, BuildingStructureKind.Spring })
                Assert.IsFalse(EnergyConstructStructure.Handles(k), k.ToString());
        }
    }
}
