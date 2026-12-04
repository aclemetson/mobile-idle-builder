using NUnit.Framework;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    public class CrystalStructureTests
    {
        [Test]
        public void EveryCrystal_HasItsMeshes_WithinThePhoneBudget()
        {
            int buildings = 0;
            foreach (BuildingStructureKind kind in System.Enum.GetValues(typeof(BuildingStructureKind)))
            {
                if (!CrystalStructure.Handles(kind)) continue;
                buildings++;
                var host = new GameObject(kind.ToString(), typeof(MeshFilter), typeof(MeshRenderer));
                try
                {
                    host.AddComponent<CrystalStructure>().Initialize(Entity.Null, kind, Color.green);
                    Assert.AreEqual("MobileIdleBuilder/Crystal", host.GetComponent<MeshRenderer>().sharedMaterial.shader.name, kind.ToString());
                    long triangles = 0;
                    foreach (var f in host.GetComponentsInChildren<MeshFilter>())
                    {
                        Assert.IsNotNull(f.sharedMesh, $"{kind}/{f.name}");
                        triangles += f.sharedMesh.GetIndexCount(0) / 3;
                    }
                    Assert.Less(triangles, 13000, kind.ToString());
                }
                finally { Object.DestroyImmediate(host); }
            }
            Assert.AreEqual(12, buildings);
        }

        [TestCase("spring")]
        [TestCase("element_harvester")]
        [TestCase("molecular_synthesizer")]
        [TestCase("electrolyzer")]
        [TestCase("combustor")]
        [TestCase("sabatier_reactor")]
        [TestCase("photobioreactor")]
        [TestCase("compound_synthesizer")]
        [TestCase("catalytic_reactor")]
        [TestCase("organic_synthesizer")]
        [TestCase("storage")]
        [TestCase("calorimeter")]
        public void ChemistryBuilding_IsACrystal(string id)
        {
            foreach (var guid in UnityEditor.AssetDatabase.FindAssets("t:BuildingSO"))
            {
                var b = UnityEditor.AssetDatabase.LoadAssetAtPath<BuildingSO>(UnityEditor.AssetDatabase.GUIDToAssetPath(guid));
                if (b.id != id) continue;
                Assert.IsTrue(CrystalStructure.Handles(b.structureKind), b.structureKind.ToString());
                return;
            }
            Assert.Fail("no such building");
        }

        [TestCase(0, 0, 0f)]
        [TestCase(3, 12, 0.25f)]
        [TestCase(20, 12, 1f)]
        public void StorageLight_FollowsHowFullItsLoopIs(int have, int want, float light) =>
            Assert.AreEqual(light, CrystalStructure.LoopFill(have, want), 1e-5f);

        [Test]
        public void CrystalShader_IsAlwaysIncluded()
        {
            var settings = UnityEditor.AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset")[0];
            var list = new UnityEditor.SerializedObject(settings).FindProperty("m_AlwaysIncludedShaders");
            bool found = false;
            for (int i = 0; i < list.arraySize; i++)
                found |= list.GetArrayElementAtIndex(i).objectReferenceValue == Shader.Find("MobileIdleBuilder/Crystal");
            Assert.IsTrue(found, "only found by name in code: stripped from a build otherwise");
        }
    }
}
