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
