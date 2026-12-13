using UnityEngine;

namespace MobileIdleBuilder.Crew
{
    /// <summary>
    /// The trucks' road out of the crew world (2026-12-10, owner): from the dock's bays straight south down their own lanes,
    /// onto a turning pad on the island's shore, over an arched bridge across the water ring and into a tunnel in the near
    /// hills, where they go dark and disappear. A truck coming back drives out of the same tunnel, over the bridge, swings
    /// round on the pad and backs up its lane into its bay.
    /// <para>
    /// Pure: positions are grid-local world units (cell (x, y)'s centre is at (x, y) x cellSize), worked out from the dock's
    /// footprint and the quarry sky's rings (<see cref="SpaceBackdrop.PitMargin"/>, the water ring <see cref="Moat"/> and the
    /// near hills <see cref="HillRing"/>, which mirror QuarrySky.shader). The timings match <see cref="CrewTrucks.LeaveDrive"/>
    /// and <see cref="CrewTrucks.ArriveDrive"/>, and the pad windows <see cref="CrewTrucks.PadInFrom"/> and the rest.
    /// </para>
    /// </summary>
    public sealed class CrewTruckRoute
    {
        /// <summary>QuarrySky.shader's <c>_Moat</c>: the water ring starts this far inside the pit floor's edge.</summary>
        public const float Moat = 2.5f;
        /// <summary>QuarrySky.shader's <c>ringDist(0)</c>: the near hills stand this far past the pit floor's edge.</summary>
        public const float HillRing = 7f;

        public const float RoadY      = 0.02f;   // top of the road, pad and tunnel floor
        public const float BridgeRise = 0.32f;   // the bridge's arch at its middle
        const float LaneSplit = 0.48f;           // the bridge lanes either side of the road's middle
        const float PadDepth  = 3.3f;            // the turning pad, from the shore out over the water
        const float PadHalf   = 2.5f;
        const float LaneIntoPad = 0.4f;          // the bay lanes run this far onto the pad
        const float TunnelDepth = 1.2f;          // a truck is gone this far into the tunnel
        const float SwingOut   = 1.9f;           // a returning truck swings at least this far past its bay's lane ...
        const float SwingClear = 1.1f;           // ... and this far clear of the inbound lane

        public readonly float CellSize;
        public readonly float MiddleX;           // the road's middle (the dock's centre)
        public readonly float DockFrontZ, GridEdgeZ, ShoreZ, PadEndZ, HillZ, LaneEndZ;
        public readonly float OutX, InX;
        public readonly float PadMinX, PadMaxX;
        public readonly float RoadMinX, RoadMaxX;

        readonly int _dockX, _dockY, _dockW, _dockH;

        public CrewTruckRoute(int dockX, int dockY, int dockW, int dockH, float cellSize)
        {
            _dockX = dockX; _dockY = dockY; _dockW = dockW; _dockH = dockH;
            CellSize = cellSize;
            MiddleX    = (dockX + (dockW - 1) * 0.5f) * cellSize;
            DockFrontZ = (dockY - 0.5f) * cellSize;
            GridEdgeZ  = -0.5f * cellSize;
            ShoreZ     = GridEdgeZ - (SpaceBackdrop.PitMargin - Moat);
            PadEndZ    = ShoreZ - PadDepth;
            HillZ      = GridEdgeZ - (SpaceBackdrop.PitMargin + HillRing);
            LaneEndZ   = ShoreZ - LaneIntoPad;
            OutX = MiddleX - LaneSplit;
            InX  = MiddleX + LaneSplit;
            PadMinX = MiddleX - PadHalf;
            PadMaxX = MiddleX + PadHalf;
            RoadMinX = (dockX - 0.5f) * cellSize;
            RoadMaxX = (dockX + dockW - 0.5f) * cellSize;
        }

        /// <summary>True when this route was laid out for the dock rectangle and cell size given.</summary>
        public bool Matches(RectInt dock, float cellSize) =>
            dock.x == _dockX && dock.y == _dockY && dock.width == _dockW && dock.height == _dockH && Mathf.Approximately(cellSize, CellSize);

        /// <summary>Cells the road holds in front of the dock: the dock's columns, south of it. Nothing may be built there.</summary>
        public static bool IsRoadCell(RectInt dock, int x, int y) => x >= dock.xMin && x < dock.xMax && y < dock.yMin && y >= 0;

        // ── Poses ────────────────────────────────────────────────────────────

        /// <summary>A truck's place: grid-local position, the way its cab points (xz), its nose-up tilt and how dark it is.</summary>
        public struct Pose
        {
            public Vector3 Position;
            public Vector2 Heading;
            public float   Tilt;      // radians, nose up
            public float   Dark;      // 0 in daylight, 1 deep in the tunnel
            public bool    Visible;
        }

        /// <summary>Where bay <paramref name="bay"/>'s truck parks (cab south, tail at the bumpers).</summary>
        public Vector2 Park(int bay)
        {
            var spot = CrewAgentRenderer.TruckSpot(new CrewService.ParkedTruck { Bay = bay, DockX = _dockX, DockY = _dockY, DockW = _dockW, DockH = _dockH });
            return spot * CellSize;
        }

        public Pose Parked(int bay) => Make(Park(bay), new Vector2(0f, -1f), 0f);

        /// <summary><paramref name="seconds"/> into the drive out (0 .. <see cref="CrewTrucks.LeaveDrive"/>).</summary>
        public Pose Leaving(int bay, float seconds) => Along(LeavePath(bay), seconds);

        /// <summary><paramref name="seconds"/> into the drive in (0 .. <see cref="CrewTrucks.ArriveDrive"/>).</summary>
        public Pose Arriving(int bay, float seconds) => Along(ArrivePath(bay), seconds);

        /// <summary>Road height under (x, z): flat, but the bridge arches over the water between the pad and the tunnel.</summary>
        public float Height(float z)
        {
            if (z >= PadEndZ || z <= HillZ) return RoadY;
            float u = (PadEndZ - z) / (PadEndZ - HillZ);
            return RoadY + BridgeRise * Mathf.Sin(Mathf.PI * u);
        }

        // ── Paths ────────────────────────────────────────────────────────────

        struct Seg
        {
            public Vector2 P0, P1, P2, P3;
            public bool Reverse;
            public float Time;
            public int Ease;   // 0 steady, 1 pulls away, 2 stops, 3 both
        }

        Seg[] LeavePath(int bay)
        {
            var p = Park(bay);
            var a = new Vector2(p.x, ShoreZ + 0.8f);                // starts to merge on the island, so the outer lanes curve gently
            var b = new Vector2(OutX, PadEndZ);
            var c = new Vector2(OutX, HillZ - TunnelDepth);
            return new[]
            {
                Line(p, a, 3.1f, 1, false),
                new Seg { P0 = a, P1 = a + new Vector2(0f, -1.5f), P2 = b + new Vector2(0f, 1.3f), P3 = b, Time = 1.5f },
                Line(b, c, 2.4f, 0, false),
            };
        }

        Seg[] ArrivePath(int bay)
        {
            var p = Park(bay);
            // Swing out to the side away from the bay, cab turned out and a little back toward the bridge, then back up into
            // the bay's lane. The swing point stays well clear of the inbound lane on one side and of the bay's lane on the
            // other, so neither curve has to turn on the spot.
            float side = p.x < MiddleX ? 1f : -1f;
            var s = new Vector2(InX, HillZ - TunnelDepth);
            var e = new Vector2(InX, PadEndZ + 0.2f);
            float qx = side > 0f ? Mathf.Max(p.x + SwingOut, InX + SwingClear) : Mathf.Min(p.x - SwingOut, InX - SwingClear - 0.7f);
            var q = new Vector2(qx, (ShoreZ + PadEndZ) * 0.5f + 0.2f);
            var hq = new Vector2(side * 0.9f, -0.45f).normalized;
            var l = new Vector2(p.x, LaneEndZ + 1.4f);             // straightens into its lane on the island
            float d1 = (q - e).magnitude, d2 = (l - q).magnitude;
            return new[]
            {
                Line(s, e, 2.6f, 0, false),
                new Seg { P0 = e, P1 = e + new Vector2(0f, 0.6f * d1), P2 = q - hq * 0.6f * d1, P3 = q, Time = 2.4f, Ease = 2 },
                new Seg { P0 = q, P1 = q, P2 = q, P3 = q, Time = 0.5f },                         // stops, then backs
                new Seg { P0 = q, P1 = q - hq * 0.5f * d2, P2 = l + new Vector2(0f, -0.5f * d2), P3 = l, Time = 2.2f, Ease = 1, Reverse = true },
                Line(l, p, 2.3f, 2, true),
            };
        }

        static Seg Line(Vector2 a, Vector2 b, float time, int ease, bool reverse) =>
            new Seg { P0 = a, P1 = Vector2.Lerp(a, b, 1f / 3f), P2 = Vector2.Lerp(a, b, 2f / 3f), P3 = b, Time = time, Ease = ease, Reverse = reverse };

        Pose Along(Seg[] path, float seconds)
        {
            float t = Mathf.Max(0f, seconds);
            Vector2 lastHeading = new Vector2(0f, -1f);
            for (int i = 0; i < path.Length; i++)
            {
                var g = path[i];
                bool still = g.P0 == g.P3;
                Vector2 heading = still ? lastHeading : HeadingOf(g, 0f);
                if (t <= g.Time || i == path.Length - 1)
                {
                    if (still) return Make(g.P0, lastHeading, 0f);
                    float u = Eased(Mathf.Clamp01(t / g.Time), g.Ease);
                    float b = ArcToBezier(g, u);
                    return Make(Bezier(g, b), HeadingOf(g, b), 0f);
                }
                t -= g.Time;
                if (!still) lastHeading = HeadingOf(g, 1f);
                else lastHeading = heading;
            }
            return Make(path[path.Length - 1].P3, lastHeading, 0f);
        }

        Pose Make(Vector2 xz, Vector2 heading, float _)
        {
            float y = Height(xz.y);
            const float dz = 0.05f;
            float slope = (Height(xz.y + dz * heading.y) - Height(xz.y - dz * heading.y)) / (2f * dz);
            float dark = Mathf.Clamp01((HillZ + 0.4f - xz.y) / 0.9f);
            return new Pose
            {
                Position = new Vector3(xz.x, y, xz.y),
                Heading  = heading.sqrMagnitude > 1e-8f ? heading.normalized : new Vector2(0f, -1f),
                Tilt     = Mathf.Atan(slope),
                Dark     = dark,
                Visible  = xz.y > HillZ - TunnelDepth + 0.05f,
            };
        }

        static float Eased(float u, int ease) => ease switch
        {
            1 => u * u,                              // pulls away from a stop
            2 => 1f - (1f - u) * (1f - u),           // comes to a stop
            3 => u * u * (3f - 2f * u),
            _ => u,
        };

        static Vector2 Bezier(in Seg g, float t)
        {
            float m = 1f - t;
            return m * m * m * g.P0 + 3f * m * m * t * g.P1 + 3f * m * t * t * g.P2 + t * t * t * g.P3;
        }

        static Vector2 Tangent(in Seg g, float t)
        {
            float m = 1f - t;
            var d = 3f * m * m * (g.P1 - g.P0) + 6f * m * t * (g.P2 - g.P1) + 3f * t * t * (g.P3 - g.P2);
            if (d.sqrMagnitude < 1e-8f) d = g.P3 - g.P0;
            return d;
        }

        static Vector2 HeadingOf(in Seg g, float t)
        {
            var d = Tangent(g, Mathf.Clamp(t, 0.001f, 0.999f)).normalized;
            return g.Reverse ? -d : d;
        }

        // Arc length fraction u -> the bezier parameter, so a truck moves at the eased speed along the curve.
        static float ArcToBezier(in Seg g, float u)
        {
            const int N = 16;
            float total = 0f;
            var prev = g.P0;
            for (int i = 1; i <= N; i++) { var p = Bezier(g, i / (float)N); total += (p - prev).magnitude; prev = p; }
            if (total < 1e-5f) return u;
            float want = u * total, acc = 0f;
            prev = g.P0;
            for (int i = 1; i <= N; i++)
            {
                var p = Bezier(g, i / (float)N);
                float len = (p - prev).magnitude;
                if (acc + len >= want) return (i - 1 + (len > 1e-6f ? (want - acc) / len : 0f)) / N;
                acc += len; prev = p;
            }
            return 1f;
        }
    }
}
