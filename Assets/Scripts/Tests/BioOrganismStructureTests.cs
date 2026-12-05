using NUnit.Framework;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    public class BioOrganismStructureTests
    {
        [Test]
        public void EveryOrganism_HasAllItsBodies_WithinThePhoneBudget()
        {
            int organisms = 0;
            foreach (BuildingStructureKind kind in System.Enum.GetValues(typeof(BuildingStructureKind)))
            {
                if (!BioOrganismStructure.Handles(kind)) continue;
                organisms++;
                var host = new GameObject(kind.ToString(), typeof(MeshFilter), typeof(MeshRenderer));
                try
                {
                    host.AddComponent<BioOrganismStructure>().Initialize(Entity.Null, kind, Color.green);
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
            Assert.AreEqual(5, organisms);
        }

        [TestCase("organic_harvester", BuildingStructureKind.Anemone)]
        [TestCase("biosynthesizer", BuildingStructureKind.Ribosome)]
        [TestCase("cell_assembler", BuildingStructureKind.LivingCell)]
        [TestCase("tissue_culture", BuildingStructureKind.TissueMound)]
        [TestCase("bioreactor", BuildingStructureKind.LifeEgg)]
        public void BiologyBuilding_IsItsOrganism(string id, BuildingStructureKind kind)
        {
            foreach (var guid in UnityEditor.AssetDatabase.FindAssets("t:BuildingSO"))
            {
                var b = UnityEditor.AssetDatabase.LoadAssetAtPath<BuildingSO>(UnityEditor.AssetDatabase.GUIDToAssetPath(guid));
                if (b.id != id) continue;
                Assert.AreEqual(kind, b.structureKind);
                return;
            }
            Assert.Fail("no such building");
        }

        [Test]
        public void SoftBodyShader_IsAlwaysIncluded()
        {
            var settings = UnityEditor.AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset")[0];
            var list = new UnityEditor.SerializedObject(settings).FindProperty("m_AlwaysIncludedShaders");
            bool found = false;
            for (int i = 0; i < list.arraySize; i++)
                found |= list.GetArrayElementAtIndex(i).objectReferenceValue == Shader.Find("MobileIdleBuilder/SoftBody");
            Assert.IsTrue(found, "only found by name in code: stripped from a build otherwise");
        }
    }
}
