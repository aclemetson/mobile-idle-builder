using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Placement ghosts (owner 2026-12-28): a building shows its own model see-through before ✓, and a traced
    /// belt shows as real belt pieces that turn at its corners.
    /// </summary>
    [TestFixture]
    public class PlacementGhostTests
    {
        const int N = (int)OutputDirection.North, E = (int)OutputDirection.East,
                  S = (int)OutputDirection.South, W = (int)OutputDirection.West;

        static List<(Vector2Int cell, int entry, int exit)> Pieces(params (int x, int y)[] cells)
        {
            var path = new List<Vector2Int>();
            foreach (var (x, y) in cells) path.Add(new Vector2Int(x, y));
            return ConveyorVisualizer.PreviewPieces(path);
        }

        [Test]
        public void StraightRoute_EveryPieceRunsTheSameWay()
        {
            var p = Pieces((0, 0), (1, 0), (2, 0));
            Assert.AreEqual(3, p.Count);
            foreach (var piece in p)
            {
                Assert.AreEqual(E, piece.entry);
                Assert.AreEqual(E, piece.exit);
            }
        }

        [Test]
        public void Corner_TurnsOnTheCornerCell()
        {
            // East two cells, then north.
            var p = Pieces((0, 0), (1, 0), (1, 1));
            Assert.AreEqual((new Vector2Int(0, 0), E, E), p[0]);
            Assert.AreEqual((new Vector2Int(1, 0), E, N), p[1]);
            Assert.AreEqual((new Vector2Int(1, 1), N, N), p[2]);
        }

        [Test]
        public void RouteGoingSouthWest_UsesThoseDirections()
        {
            var p = Pieces((3, 3), (3, 2), (2, 2));
            Assert.AreEqual(S, p[0].exit);
            Assert.AreEqual(S, p[1].entry);
            Assert.AreEqual(W, p[1].exit);
            Assert.AreEqual(W, p[2].entry);
        }

        [Test]
        public void OneCellOrEmpty_HasNoPieces()
        {
            Assert.AreEqual(0, Pieces().Count);
            Assert.AreEqual(0, Pieces((4, 4)).Count);
            Assert.AreEqual(0, ConveyorVisualizer.PreviewPieces(null).Count);
        }

        [Test]
        public void RepeatedCell_IsDrawnOnce()
        {
            var p = Pieces((0, 0), (1, 0), (1, 0), (2, 0));
            Assert.AreEqual(3, p.Count);
            Assert.AreEqual(E, p[1].exit);
        }

        [Test]
        public void GhostColour_FollowsThePlacementState()
        {
            Assert.AreEqual(PlacementGhostTint.ValidColor,     PlacementGhostTint.ColorFor(valid: true,  powered: true));
            Assert.AreEqual(PlacementGhostTint.UnpoweredColor, PlacementGhostTint.ColorFor(valid: true,  powered: false));
            Assert.AreEqual(PlacementGhostTint.BlockedColor,   PlacementGhostTint.ColorFor(valid: false, powered: true));
            Assert.AreEqual(PlacementGhostTint.BlockedColor,   PlacementGhostTint.ColorFor(valid: false, powered: false));
        }

        [Test]
        public void GhostPulse_StaysSeeThrough()
        {
            for (float t = 0f; t < 3f; t += 0.05f)
            {
                float a = PlacementGhostTint.PulseAlpha(0.45f, t);
                Assert.GreaterOrEqual(a, 0.45f * 0.7f - 1e-4f);
                Assert.LessOrEqual(a, 0.45f + 1e-4f);
            }
        }
    }
}
