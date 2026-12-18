using System.Collections.Generic;
using NUnit.Framework;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>The shared belt feeds (<see cref="SinkFeeds"/>) on the Calorimeter's 2x2 footprint (#907). The Demon's
    /// 3x3 and the which-belts-feed rule are in <see cref="DemonGateTests"/>.</summary>
    public class SinkFeedsTests
    {
        const float Fire = CrystalStructure.CalorimeterFireRadius;

        static IEnumerable<(Vector2 edge, Vector2 dir)> Inlets()
        {
            foreach (float c in new[] { -0.5f, 0.5f })
            {
                yield return (new Vector2(-1f, c), Vector2.right);
                yield return (new Vector2(1f, c), Vector2.left);
                yield return (new Vector2(c, -1f), Vector2.up);
                yield return (new Vector2(c, 1f), Vector2.down);
            }
        }

        [Test]
        public void CalorimeterFeed_RunsFromTheEdgeToTheFire_WithoutDoublingBack()
        {
            foreach (var (edge, dir) in Inlets())
            {
                var path = SinkFeeds.FeedPath(edge, dir, Fire);
                Assert.Less((path[0] - edge).magnitude, 1e-4f);
                Assert.Greater(Vector2.Dot((path[1] - path[0]).normalized, dir), 0.995f, $"feed from {edge} kinks at the edge");
                Assert.AreEqual(Fire, path[path.Count - 1].magnitude, 1e-4f);
                for (int i = 1; i < path.Count; i++)
                {
                    Assert.Less(path[i].magnitude, path[i - 1].magnitude, $"feed from {edge} turns away from the fire");
                    Assert.Greater(Vector2.Dot(path[i] - path[i - 1], dir), 0f, $"feed from {edge} runs back toward the stream");
                }
            }
        }

        [Test]
        public void FeedRibbon_MatchesTheStreamAtTheEdge()
        {
            var host = new GameObject("host");
            var mat  = new Material(Shader.Find("MobileIdleBuilder/StreamWater"));
            var parts = new StructureParts();
            try
            {
                host.transform.localScale = Vector3.one * 1.5f;   // one cell of the game's grid
                _ = new SinkFeeds(host.transform, Entity.Null, 2, 1f, Fire, mat, parts, previewFeeds: true);
                var feeds = host.transform.Find("Feeds");
                Assert.AreSame(mat, feeds.GetComponent<MeshRenderer>().sharedMaterial, "the stream's own material, so the water is one");
                var mesh = feeds.GetComponent<MeshFilter>().sharedMesh;
                var v = mesh.vertices;
                var uv = mesh.uv;
                Assert.AreEqual(ConveyorFlowMeshBuilder.WaterWidthFrac, (v[1] - v[0]).magnitude, 1e-4f, "as wide as the stream, in cells");
                Assert.AreEqual(ConveyorFlowMeshBuilder.FlowY, feeds.TransformPoint(v[0]).y, 1e-4f, "at the stream's height");
                Assert.AreEqual(0f, uv[0].y, "a whole cell at the edge, so the caustics carry on in phase");
                Assert.AreEqual((v[2] + v[3] - v[0] - v[1]).magnitude * 0.5f, uv[2].y, 1e-4f, "uv.y counts cells");
            }
            finally { Object.DestroyImmediate(mat); Object.DestroyImmediate(host); }
        }

        [Test]
        public void CalorimeterCrystals_PartOnlyWhereAStreamComesIn()
        {
            var host = new GameObject("host");
            var parts = new StructureParts();
            try
            {
                var dry = new SinkFeeds(host.transform, Entity.Null, 2, 1f, Fire, null, parts);
                Assert.AreEqual(0, CrystalStructure.PartedCrystals(dry), "no stream, no gap");
                var fed = new SinkFeeds(host.transform, Entity.Null, 2, 1f, Fire, null, parts, previewFeeds: true);
                int parted = CrystalStructure.PartedCrystals(fed), gone = 0;
                for (int i = 0; i < 30; i++) if ((parted & (1 << i)) != 0) gone++;
                Assert.Greater(gone, 2, "the water is hidden behind the crystals");
                Assert.Less(gone, 20, "three streams should leave a ring standing");
            }
            finally { Object.DestroyImmediate(host); }
        }

        [Test]
        public void NoBelts_OrNoMaterial_DrawsNoWater()
        {
            var host = new GameObject("host");
            var mat  = new Material(Shader.Find("MobileIdleBuilder/StreamWater"));
            var parts = new StructureParts();
            try
            {
                _ = new SinkFeeds(host.transform, Entity.Null, 2, 1f, Fire, null, parts, previewFeeds: true);
                Assert.IsNull(host.transform.Find("Feeds"), "icon renders pass no material");
                _ = new SinkFeeds(host.transform, Entity.Null, 2, 1f, Fire, mat, parts);
                Assert.AreEqual(0, host.transform.Find("Feeds").GetComponent<MeshFilter>().sharedMesh.vertexCount);
            }
            finally { Object.DestroyImmediate(mat); Object.DestroyImmediate(host); }
        }
    }
}
