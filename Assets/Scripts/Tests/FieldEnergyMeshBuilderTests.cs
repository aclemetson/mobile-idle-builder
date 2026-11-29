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
