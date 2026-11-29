using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// EditMode tests for the "flowing energy" field concepts:
    ///   • FieldEnergyMeshBuilder — every concept builds a valid mesh with the per-vertex channels the shader reads
    ///   • FieldVisualStyleSetting.Resolve — Mixed spreads concepts by cell, bad values fall back to the wire grid
    /// </summary>
    [TestFixture]
    public class FieldEnergyMeshBuilderTests
    {
        private static readonly FieldVisualStyle[] Concepts =
        {
            FieldVisualStyle.Vortex, FieldVisualStyle.Fountain, FieldVisualStyle.Updraft,
            FieldVisualStyle.CrackleSea, FieldVisualStyle.FlowLattice,
        };

        private readonly List<Mesh> _meshes = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var m in _meshes)
                if (m != null) Object.DestroyImmediate(m);
            _meshes.Clear();
        }

        private Mesh Build(FieldVisualStyle s)
        {
            var m = FieldEnergyMeshBuilder.Build(s);
            _meshes.Add(m);
            return m;
        }

        [TestCaseSource(nameof(Concepts))]
        public void Build_Concept_HasTrianglesAndMatchingChannels(FieldVisualStyle style)
        {
            var mesh = Build(style);
            int n = mesh.vertexCount;
            Assert.Greater(n, 0);
            Assert.AreEqual(0, mesh.triangles.Length % 3);
            Assert.Greater(mesh.triangles.Length, 0);
            Assert.AreEqual(n, mesh.colors.Length, "colors");

            var uv0 = new List<Vector4>();
            var uv1 = new List<Vector4>();
            mesh.GetUVs(0, uv0);
            mesh.GetUVs(1, uv1);
            Assert.AreEqual(n, uv0.Count, "uv0");
            Assert.AreEqual(n, uv1.Count, "uv1");
            foreach (int i in mesh.triangles) Assert.Less(i, n);
        }

        [TestCaseSource(nameof(Concepts))]
        public void Build_Concept_KindsAreKnownAndAlphaInRange(FieldVisualStyle style)
        {
            var mesh = Build(style);
            var uv0 = new List<Vector4>();
            mesh.GetUVs(0, uv0);
            foreach (var u in uv0)
            {
                int kind = Mathf.RoundToInt(u.z);
                Assert.That(kind, Is.InRange(FieldEnergyMeshBuilder.KindRibbon, FieldEnergyMeshBuilder.KindBead));
                Assert.That(u.x, Is.InRange(0f, 1f), "t");
                Assert.That(u.y, Is.InRange(0f, 1f), "seed");
            }
            foreach (var c in mesh.colors)
                Assert.That(c.g, Is.InRange(0f, 1f), "alpha");
        }

        [TestCaseSource(nameof(Concepts))]
        public void Build_Concept_StaysWithinTheTile(FieldVisualStyle style)
        {
            var mesh = Build(style);
            var uv0 = new List<Vector4>();
            mesh.GetUVs(0, uv0);
            var v = mesh.vertices;
            for (int i = 0; i < v.Length; i++)
            {
                int kind = Mathf.RoundToInt(uv0[i].z);
                if (kind == FieldEnergyMeshBuilder.KindParticle || kind == FieldEnergyMeshBuilder.KindBead)
                    continue;   // card POSITION is a corner offset, not a tile position
                Assert.That(Mathf.Abs(v[i].x), Is.LessThanOrEqualTo(0.65f), $"x of vertex {i}");
                Assert.That(Mathf.Abs(v[i].z), Is.LessThanOrEqualTo(0.65f), $"z of vertex {i}");
            }
        }

        [Test]
        public void Build_IsDeterministic()
        {
            var a = Build(FieldVisualStyle.Fountain);
            var b = Build(FieldVisualStyle.Fountain);
            Assert.AreEqual(a.vertices, b.vertices);
        }

        [Test]
        public void ChimneyVortex_RisesFromTheMouth_AndFlowsOutward()
        {
            var mesh = FieldEnergyMeshBuilder.BuildChimneyVortex(0.6f, 0.45f);
            _meshes.Add(mesh);
            Assert.Greater(mesh.triangles.Length, 0);
            var uv0 = new List<Vector4>();
            mesh.GetUVs(0, uv0);
            var v = mesh.vertices;
            Assert.AreEqual(v.Length, uv0.Count);
            bool sawRibbon = false;
            for (int i = 0; i < v.Length; i++)
            {
                int kind = Mathf.RoundToInt(uv0[i].z);
                Assert.That(kind, Is.InRange(FieldEnergyMeshBuilder.KindRibbon, FieldEnergyMeshBuilder.KindBead));
                if (kind != FieldEnergyMeshBuilder.KindRibbon) continue;
                sawRibbon = true;
                Assert.That(v[i].y, Is.InRange(-0.01f, 0.62f), $"height of vertex {i}");
                Assert.That(new Vector2(v[i].x, v[i].z).magnitude, Is.LessThanOrEqualTo(0.6f), $"radius of vertex {i}");
                // The shader runs brightness toward t = 0, so t = 0 must be the high outer tip (light leaves the chimney).
                if (uv0[i].x < 0.01f) Assert.Greater(v[i].y, 0.5f, "t = 0 is the plume's tip");
                if (uv0[i].x > 0.99f) Assert.Less(v[i].y, 0.05f, "t = 1 is the chimney mouth");
            }
            Assert.IsTrue(sawRibbon);
        }

        [Test]
        public void CalorimeterHeat_RisesWithBurnRate_AndSaturates()
        {
            Assert.AreEqual(0f, CalorimeterStructure.HeatFromRate(0f));
            Assert.AreEqual(0f, CalorimeterStructure.HeatFromRate(-1f));
            Assert.Less(CalorimeterStructure.HeatFromRate(1f), CalorimeterStructure.HeatFromRate(4f));
            Assert.That(CalorimeterStructure.HeatFromRate(100f), Is.InRange(0.99f, 1f));
        }

        [Test]
        public void Electrolyzer_HydrogenFillsTwiceAsFastAsOxygen()
        {
            // 2 H2O -> 2 H2 + O2: the hydrogen column collects twice the gas.
            ChemEquipmentStructure.ElectrolysisFill(0.4f, out float h2, out float o2);
            Assert.AreEqual(0.4f, h2, 1e-5f);
            Assert.AreEqual(0.2f, o2, 1e-5f);
            ChemEquipmentStructure.ElectrolysisFill(3f, out h2, out o2);
            Assert.AreEqual(1f, h2, 1e-5f);
            Assert.AreEqual(0.5f, o2, 1e-5f);
        }

        [Test]
        public void ChemEquipment_HandlesTheFirstFiveChemistryBuildings()
        {
            foreach (var k in new[] { BuildingStructureKind.ReactionFlask, BuildingStructureKind.Extractor,
                                      BuildingStructureKind.Electrolyzer, BuildingStructureKind.Combustor,
                                      BuildingStructureKind.SabatierReactor })
            {
                Assert.IsTrue(ChemEquipmentStructure.Handles(k), k.ToString());
                Assert.IsFalse(ChemCycleStructure.Handles(k), k + " must not also be drawn as a placeholder");
            }
            Assert.IsFalse(ChemEquipmentStructure.Handles(BuildingStructureKind.MolecularSynthesizer),
                "Biology's synthesizers keep the shared molecule look");
        }

        [Test]
        public void Build_WireGrid_Throws()
        {
            Assert.Throws<System.ArgumentOutOfRangeException>(() => FieldEnergyMeshBuilder.Build(FieldVisualStyle.WireGrid));
        }

        [Test]
        public void Resolve_Mixed_CoversEveryConceptAndNeverTheWireGrid()
        {
            var seen = new HashSet<FieldVisualStyle>();
            for (int v = -7; v < 13; v++)
            {
                var s = FieldVisualStyleSetting.Resolve(FieldVisualStyleSetting.Mixed, v);
                Assert.AreNotEqual(FieldVisualStyle.WireGrid, s);
                seen.Add(s);
            }
            Assert.AreEqual(FieldVisualStyleSetting.ConceptCount, seen.Count);
        }

        [Test]
        public void Resolve_SingleStyle_IgnoresVariant()
        {
            Assert.AreEqual(FieldVisualStyle.CrackleSea, FieldVisualStyleSetting.Resolve((int)FieldVisualStyle.CrackleSea, 3));
            Assert.AreEqual(FieldVisualStyle.CrackleSea, FieldVisualStyleSetting.Resolve((int)FieldVisualStyle.CrackleSea, -9));
        }

        [Test]
        public void Resolve_OutOfRange_FallsBackToWireGrid()
        {
            Assert.AreEqual(FieldVisualStyle.WireGrid, FieldVisualStyleSetting.Resolve(42, 0));
            Assert.AreEqual(FieldVisualStyle.WireGrid, FieldVisualStyleSetting.Resolve(-5, 0));
        }
    }
}
