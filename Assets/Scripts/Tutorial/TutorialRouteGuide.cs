using System;
using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Pure grid math behind the tutorial's world guidance (#202, #203). No scene or ECS access:
    /// <see cref="TutorialHighlighter"/> gathers port cells and occupancy, these functions choose.
    ///
    /// Port convention (matches ConveyorSystem):
    ///   an Output port's belt cell is the cell its Facing points at;
    ///   an Input port's belt cell is the cell behind its Facing (items travel along Facing into it).
    /// </summary>
    public static class TutorialRouteGuide
    {
        /// <summary>Cell a belt must start on to pull from an output port.</summary>
        public static Vector2Int OutputFront(Vector2Int portCell, OutputDirection facing)
            => PortUtils.AdjacentCell(portCell, facing);

        /// <summary>Cell a belt must end on to feed an input port.</summary>
        public static Vector2Int InputFront(Vector2Int portCell, OutputDirection facing)
            => PortUtils.AdjacentCell(portCell, Opposite(facing));

        public static OutputDirection Opposite(OutputDirection d) => (OutputDirection)(((int)d + 2) % 4);

        public static int Manhattan(Vector2Int a, Vector2Int b) => Mathf.Abs(a.x - b.x) + Mathf.Abs(a.y - b.y);

        /// <summary>
        /// Picks the closest (start, end) pair for the next belt to draw, using only cells that are
        /// still free (a start or end that already has a belt is a route the player has built).
        /// Ties break on the lower start, then end, (y, x) so the choice is stable frame to frame.
        /// </summary>
        public static bool TryPickRoute(IReadOnlyList<Vector2Int> starts, IReadOnlyList<Vector2Int> ends,
                                        Func<Vector2Int, bool> isFree,
                                        out Vector2Int start, out Vector2Int end)
        {
            start = end = default;
            int best = int.MaxValue;
            bool found = false;

            foreach (var s in starts)
            {
                if (!isFree(s)) continue;
                foreach (var e in ends)
                {
                    if (e == s || !isFree(e)) continue;
                    int d = Manhattan(s, e);
                    if (d < best || (d == best && found && IsEarlier(s, e, start, end)))
                    {
                        best  = d;
                        start = s;
                        end   = e;
                        found = true;
                    }
                }
            }
            return found;
        }

        /// <summary>
        /// Suggests where to place a building (unrotated) so belts from <paramref name="sources"/>
        /// reach its inputs and a belt from its output reaches one of <paramref name="sinks"/>, with the
        /// least total belt. Every footprint cell must be buildable and every port's belt cell free.
        /// Returns null when nothing fits.
        /// </summary>
        /// <param name="inputFronts">Belt cells for each input port, relative to the anchor.</param>
        /// <param name="outputFronts">Belt cells for each output port, relative to the anchor.</param>
        /// <param name="isBuildable">In bounds, unoccupied, not a field tile.</param>
        /// <param name="isBeltFree">In bounds and unoccupied (belts may run over field tiles).</param>
        public static Vector2Int? SuggestAnchor(int gridWidth, int gridHeight, Vector2Int footprint,
                                                IReadOnlyList<Vector2Int> inputFronts,
                                                IReadOnlyList<Vector2Int> outputFronts,
                                                IReadOnlyList<Vector2Int> sources,
                                                IReadOnlyList<Vector2Int> sinks,
                                                Func<Vector2Int, bool> isBuildable,
                                                Func<Vector2Int, bool> isBeltFree)
        {
            Vector2Int? best = null;
            int bestScore = int.MaxValue, bestImbalance = int.MaxValue;

            for (int y = 0; y < gridHeight; y++)
            for (int x = 0; x < gridWidth; x++)
            {
                var anchor = new Vector2Int(x, y);
                // A port's belt cell may be a source's or sink's own belt cell: a one-tile belt is a real
                // link, and it is how players naturally butt the Combiner against the Harvesters (#236).
                if (!Fits(anchor, footprint, inputFronts, outputFronts, isBuildable, isBeltFree)) continue;

                int fromSources = AssignedDistance(sources, anchor, inputFronts);
                int toSink = 0;
                if (sinks.Count > 0 && outputFronts.Count > 0)
                {
                    toSink = int.MaxValue;
                    foreach (var o in outputFronts)
                    foreach (var sink in sinks)
                        toSink = Mathf.Min(toSink, Manhattan(anchor + o, sink));
                }

                // Least total belt first. Spots along a straight run cost the same, so the tie goes
                // to the one balanced between the sources and the sink (#236), then scan order (y, x).
                int score     = fromSources + toSink;
                int imbalance = Mathf.Abs(fromSources / Mathf.Max(1, sources.Count) - toSink);
                if (score < bestScore || (score == bestScore && imbalance < bestImbalance))
                {
                    bestScore     = score;
                    bestImbalance = imbalance;
                    best          = anchor;
                }
            }
            return best;
        }

        /// <summary>
        /// Total belt distance with each source feeding its own input (each input takes one belt), the
        /// cheapest such assignment. With more sources than inputs, falls back to each source's nearest.
        /// </summary>
        internal static int AssignedDistance(IReadOnlyList<Vector2Int> sources, Vector2Int anchor,
                                             IReadOnlyList<Vector2Int> fronts)
        {
            if (sources.Count == 0 || fronts.Count == 0) return 0;
            if (sources.Count > fronts.Count)
            {
                int sum = 0;
                foreach (var s in sources) sum += NearestDistance(s, anchor, fronts);
                return sum;
            }
            return BestAssignment(sources, 0, anchor, fronts, new bool[fronts.Count]);
        }

        private static int BestAssignment(IReadOnlyList<Vector2Int> sources, int i, Vector2Int anchor,
                                          IReadOnlyList<Vector2Int> fronts, bool[] used)
        {
            if (i == sources.Count) return 0;
            int best = int.MaxValue;
            for (int f = 0; f < fronts.Count; f++)
            {
                if (used[f]) continue;
                used[f] = true;
                int d = Manhattan(sources[i], anchor + fronts[f]) + BestAssignment(sources, i + 1, anchor, fronts, used);
                used[f] = false;
                best = Mathf.Min(best, d);
            }
            return best;
        }

        private static bool Fits(Vector2Int anchor, Vector2Int footprint,
                                 IReadOnlyList<Vector2Int> inputFronts, IReadOnlyList<Vector2Int> outputFronts,
                                 Func<Vector2Int, bool> isBuildable, Func<Vector2Int, bool> isBeltFree)
        {
            for (int dx = 0; dx < footprint.x; dx++)
            for (int dy = 0; dy < footprint.y; dy++)
                if (!isBuildable(anchor + new Vector2Int(dx, dy))) return false;

            foreach (var f in inputFronts)  if (!isBeltFree(anchor + f)) return false;
            foreach (var f in outputFronts) if (!isBeltFree(anchor + f)) return false;
            return true;
        }

        private static int NearestDistance(Vector2Int from, Vector2Int anchor, IReadOnlyList<Vector2Int> fronts)
        {
            int best = int.MaxValue;
            foreach (var f in fronts) best = Mathf.Min(best, Manhattan(from, anchor + f));
            return best == int.MaxValue ? 0 : best;
        }

        // ── Built links (ConveyorLinked tutorial condition, #233) ────────────

        /// <summary>
        /// Counts the distinct sources with a belt that starts on one of their output fronts and whose
        /// chain ends (its tail) on one of <paramref name="inputFronts"/>, i.e. items really flow from
        /// that source into the target. Reads the belts as they are now, so a link built before the
        /// step began still counts. The front must be a chain head: ConveyorSystem only pulls building
        /// output onto a head, so a belt that merely passes in front of a second source never carries
        /// its items (#275 playtest: one belt past both quark Harvesters passed the step, then jammed).
        /// </summary>
        /// <param name="sourceFronts">(source id, output front cell) for every output port of every source.</param>
        /// <param name="belts">Every belt cell mapped to the cell it feeds, or null at a tail.</param>
        public static int CountLinkedSources(IReadOnlyList<(int source, Vector2Int front)> sourceFronts,
                                             ICollection<Vector2Int> inputFronts,
                                             IReadOnlyDictionary<Vector2Int, Vector2Int?> belts)
        {
            var fed = new HashSet<Vector2Int>();
            foreach (var next in belts.Values)
                if (next != null) fed.Add(next.Value);

            var linked = new HashSet<int>();
            foreach (var (source, front) in sourceFronts)
            {
                if (linked.Contains(source) || !belts.ContainsKey(front) || fed.Contains(front)) continue;

                var cur = front;
                for (int n = 0; n <= belts.Count; n++) // bounded: a looped belt never reaches a tail
                {
                    var next = belts[cur];
                    if (next == null || !belts.ContainsKey(next.Value))
                    {
                        if (inputFronts.Contains(cur)) linked.Add(source);
                        break;
                    }
                    cur = next.Value;
                }
            }
            return linked.Count;
        }

        private static bool IsEarlier(Vector2Int s, Vector2Int e, Vector2Int curS, Vector2Int curE)
        {
            if (s != curS) return s.y < curS.y || (s.y == curS.y && s.x < curS.x);
            return e.y < curE.y || (e.y == curE.y && e.x < curE.x);
        }

        // ── Target id parsing ───────────────────────────────────────────────

        /// <summary>
        /// True when a highlight target marks where to put a building: "suggest:", "power:", or a field
        /// id (where to put a Harvester). Placing any building clears such a glow, whether or not the
        /// player used the spot (#308). Routes and placed buildings are not placement suggestions.
        /// </summary>
        public static bool IsPlacementSuggestion(string targetId, Func<string, bool> isFieldId)
        {
            if (string.IsNullOrEmpty(targetId)) return false;
            if (TryParseSuggest(targetId, out _, out _, out _) || TryParsePower(targetId, out _)) return true;
            if (TryParseSpots(targetId, out _, out _)) return true;
            // A single fixed tile is where the next thing goes; two tiles are a belt's start and end.
            if (TryParseCells(targetId, out _, out var second)) return second == null;
            if (TryParseRoute(targetId, out _, out _)) return false;
            return isFieldId != null && isFieldId(targetId);
        }

        /// <summary>One fixed place for the next building or field: its anchor (lowest x and y) and orientation.</summary>
        public readonly struct Spot
        {
            public readonly Vector2Int Anchor;
            /// <summary>Rotation (0-3, CW) for a building with ports, output direction for a Harvester, 0 or 1 for a field pair.</summary>
            public readonly int Orientation;
            public Spot(Vector2Int anchor, int orientation) { Anchor = anchor; Orientation = orientation; }
        }

        /// <summary>
        /// Parses "spot:&lt;key&gt;@x,y,r;x,y,r" (e.g. "spot:harvester@4,9,0;5,9,0"): the fixed places for the next
        /// &lt;key&gt; (a BuildingSO id or a field id), each with its orientation (owner layout 2026-12-02: the Physics
        /// tutorial glows where the owner built). r may be left out (0).
        /// </summary>
        public static bool TryParseSpots(string targetId, out string key, out List<Spot> spots)
        {
            key = null; spots = null;
            const string prefix = "spot:";
            if (string.IsNullOrEmpty(targetId) || !targetId.StartsWith(prefix, StringComparison.Ordinal)) return false;
            var rest = targetId.Substring(prefix.Length);
            int at = rest.IndexOf('@');
            if (at <= 0) return false;
            key = rest.Substring(0, at);
            spots = new List<Spot>();
            foreach (var part in rest.Substring(at + 1).Split(';'))
            {
                var v = part.Split(',');
                if (v.Length < 2 || v.Length > 3) return false;
                if (!int.TryParse(v[0].Trim(), out int x) || !int.TryParse(v[1].Trim(), out int y)) return false;
                int r = 0;
                if (v.Length == 3 && (!int.TryParse(v[2].Trim(), out r) || r < 0 || r > 3)) return false;
                spots.Add(new Spot(new Vector2Int(x, y), r));
            }
            return spots.Count > 0;
        }

        /// <summary>
        /// The free place nearest <paramref name="spot"/> (same orientation, tiles <paramref name="footprint"/>), when the
        /// spot itself is taken: the player's own belts or buildings often sit on a fixed tutorial spot, and the step then
        /// glowed nothing while its hint said "the glowing tiles" (owner playtest 2026-12-22, Atom Generator). Searches
        /// rings out to <paramref name="maxDistance"/> tiles, closest first; null when none is free.
        /// </summary>
        public static Spot? NearestFreeSpot(Spot spot, Vector2Int footprint, Func<int, int, bool> blocked, int maxDistance)
        {
            for (int d = 1; d <= maxDistance; d++)
            {
                Spot? best = null;
                int bestSteps = int.MaxValue;
                for (int dx = -d; dx <= d; dx++)
                for (int dy = -d; dy <= d; dy++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != d) continue;
                    int steps = Math.Abs(dx) + Math.Abs(dy);
                    if (steps >= bestSteps) continue;
                    var a = spot.Anchor + new Vector2Int(dx, dy);
                    if (!Fits(a, footprint, blocked)) continue;
                    best = new Spot(a, spot.Orientation);
                    bestSteps = steps;
                }
                if (best != null) return best;
            }
            return null;
        }

        /// <summary>True when none of the tiles a footprint covers from <paramref name="anchor"/> is blocked.</summary>
        public static bool Fits(Vector2Int anchor, Vector2Int footprint, Func<int, int, bool> blocked)
        {
            for (int x = anchor.x; x < anchor.x + footprint.x; x++)
            for (int y = anchor.y; y < anchor.y + footprint.y; y++)
                if (blocked(x, y)) return false;
            return true;
        }

        /// <summary>
        /// Tiles a spot covers: <paramref name="baseFootprint"/> turned by the orientation when <paramref name="turns"/>
        /// (a building with ports, or a field pair); a Harvester's orientation is its output, so it never turns.
        /// </summary>
        public static Vector2Int SpotFootprint(Vector2Int baseFootprint, bool turns, int orientation) =>
            turns ? PortUtils.RotatedFootprint(baseFootprint, orientation) : baseFootprint;

        /// <summary>
        /// The spots the tutorial glows right now (set by TutorialHighlighter, cleared with the glow), so placement
        /// can start the ghost in the spot's orientation.
        /// </summary>
        public static string ActiveSpotKey { get; private set; }
        public static IReadOnlyList<Spot> ActiveSpots { get; private set; }

        public static void SetActiveSpots(string key, IReadOnlyList<Spot> spots)
        {
            ActiveSpotKey = key;
            ActiveSpots   = spots;
        }

        public static void ClearActiveSpots() => SetActiveSpots(null, null);

        /// <summary>
        /// Orientation to start placing <paramref name="key"/> in: the active spot at <paramref name="cell"/> if one is
        /// there, else the first active spot (null cell). False when the tutorial is not glowing a spot for it.
        /// </summary>
        public static bool TryActiveOrientation(string key, Vector2Int? cell, out int orientation)
        {
            orientation = 0;
            if (string.IsNullOrEmpty(key) || key != ActiveSpotKey || ActiveSpots == null || ActiveSpots.Count == 0) return false;
            if (cell is Vector2Int c)
            {
                foreach (var s in ActiveSpots)
                    if (s.Anchor == c) { orientation = s.Orientation; return true; }
                return false;
            }
            orientation = ActiveSpots[0].Orientation;
            return true;
        }

        /// <summary>
        /// Parses "cells:x,y" (one tile: where to place the next building or field) or "cells:x,y&gt;x2,y2"
        /// (two tiles: the start and end of the next belt or channel). Used where a world has a fixed
        /// starting layout (Chemistry's tutorial, around the pre-placed Calorimeter).
        /// </summary>
        public static bool TryParseCells(string targetId, out Vector2Int first, out Vector2Int? second)
        {
            first = default; second = null;
            const string prefix = "cells:";
            if (string.IsNullOrEmpty(targetId) || !targetId.StartsWith(prefix, StringComparison.Ordinal)) return false;
            var parts = targetId.Substring(prefix.Length).Split('>');
            if (parts.Length < 1 || parts.Length > 2 || !TryCell(parts[0], out first)) return false;
            if (parts.Length == 2)
            {
                if (!TryCell(parts[1], out var b)) return false;
                second = b;
            }
            return true;
        }

        static bool TryCell(string s, out Vector2Int cell)
        {
            cell = default;
            var xy = s.Split(',');
            if (xy.Length != 2 || !int.TryParse(xy[0].Trim(), out int x) || !int.TryParse(xy[1].Trim(), out int y)) return false;
            cell = new Vector2Int(x, y);
            return true;
        }

        /// <summary>
        /// Parses "route:&lt;from&gt;&gt;&lt;to&gt;" (e.g. "route:harvester&gt;maxwells_demon").
        /// </summary>
        public static bool TryParseRoute(string targetId, out string from, out string to)
        {
            from = to = null;
            const string prefix = "route:";
            if (targetId == null || !targetId.StartsWith(prefix, StringComparison.Ordinal)) return false;
            var parts = targetId.Substring(prefix.Length).Split('>');
            if (parts.Length != 2 || parts[0].Length == 0 || parts[1].Length == 0) return false;
            from = parts[0];
            to   = parts[1];
            return true;
        }

        /// <summary>
        /// Parses "suggest:&lt;building&gt;:&lt;from&gt;&gt;&lt;to&gt;"
        /// (e.g. "suggest:strong_force_combiner:harvester&gt;maxwells_demon"): where to place
        /// &lt;building&gt; so belts from &lt;from&gt; outputs feed it and its output reaches &lt;to&gt;.
        /// </summary>
        public static bool TryParseSuggest(string targetId, out string building, out string from, out string to)
        {
            building = from = to = null;
            const string prefix = "suggest:";
            if (targetId == null || !targetId.StartsWith(prefix, StringComparison.Ordinal)) return false;
            var rest  = targetId.Substring(prefix.Length);
            int colon = rest.IndexOf(':');
            if (colon <= 0) return false;
            building = rest.Substring(0, colon);
            return TryParseRoute("route:" + rest.Substring(colon + 1), out from, out to);
        }

        /// <summary>
        /// Parses "power:&lt;building&gt;" (e.g. "power:atomic_assembler"): where to place &lt;building&gt; so a
        /// power source reaches its footprint.
        /// </summary>
        public static bool TryParsePower(string targetId, out string building) =>
            TryParsePower(targetId, out building, out _);

        /// <summary>
        /// Parses "power:&lt;building&gt;" or "power:&lt;building&gt;@&lt;near&gt;" (e.g.
        /// "power:fusion_reactor@atomic_assembler"). With a <paramref name="near"/> building the spot is
        /// the powered one whose inputs sit closest to that building's outputs (#311), not to the generator.
        /// </summary>
        public static bool TryParsePower(string targetId, out string building, out string near)
        {
            building = near = null;
            const string prefix = "power:";
            if (targetId == null || !targetId.StartsWith(prefix, StringComparison.Ordinal)) return false;
            var rest = targetId.Substring(prefix.Length);
            int at = rest.IndexOf('@');
            if (at >= 0)
            {
                near = rest.Substring(at + 1);
                rest = rest.Substring(0, at);
                if (near.Length == 0) return false;
            }
            building = rest;
            return building.Length > 0;
        }

        /// <summary>
        /// Distance from a candidate anchor to the nearest <paramref name="targets"/> cell, measured from
        /// whichever of the building's <paramref name="inputFronts"/> (offsets from the anchor) is closest.
        /// How far a belt from one of those cells would run into the building.
        /// </summary>
        public static int InputDistance(Vector2Int anchor, IReadOnlyList<Vector2Int> inputFronts,
                                        IReadOnlyList<Vector2Int> targets)
        {
            int best = int.MaxValue;
            foreach (var f in inputFronts)
            foreach (var t in targets)
                best = Mathf.Min(best, Manhattan(anchor + f, t));
            return best;
        }

        /// <summary>
        /// Nearest buildable anchor where a footprint is powered by one of <paramref name="sources"/>, using
        /// <see cref="PowerCoverageMath.FootprintWithinRadius"/> (the rule the sim runs). Each source is its
        /// footprint (min, max cells) and its influence radius. Returns null when no spot is in range.
        /// <paramref name="distanceFor"/>, when given, replaces "distance to the nearest powering source"
        /// as the ranking (e.g. <see cref="InputDistance"/> to another building's output, #311).
        /// </summary>
        public static Vector2Int? SuggestPoweredAnchor(int gridWidth, int gridHeight, Vector2Int footprint,
                                                       IReadOnlyList<(Vector2Int min, Vector2Int max, float radius)> sources,
                                                       Func<Vector2Int, bool> isBuildable,
                                                       IReadOnlyList<Vector2Int> portFrontOffsets = null,
                                                       Func<Vector2Int, bool> isPortFrontOk = null,
                                                       Func<Vector2Int, int> distanceFor = null)
        {
            // Spots whose every port front passes isPortFrontOk (free for a belt, not beside the Demon,
            // #275) beat the plain nearest spot, which is kept as the fallback when none qualifies.
            Vector2Int? best = null, bestOpen = null;
            int bestDistance = int.MaxValue, bestOpenDistance = int.MaxValue;

            for (int y = 0; y < gridHeight; y++)
            for (int x = 0; x < gridWidth; x++)
            {
                var anchor = new Vector2Int(x, y);
                if (!FootprintBuildable(anchor, footprint, isBuildable)) continue;

                int nearest = int.MaxValue;
                foreach (var s in sources)
                {
                    if (!PowerCoverageMath.FootprintWithinRadius(s.min.x, s.min.y, s.max.x, s.max.y,
                            anchor.x, anchor.y, anchor.x + footprint.x - 1, anchor.y + footprint.y - 1, s.radius))
                        continue;
                    nearest = Mathf.Min(nearest, Manhattan(anchor, s.min));
                }
                if (nearest != int.MaxValue && distanceFor != null) nearest = distanceFor(anchor);
                // Closest powered spot to a source wins; ties keep scan order (y, x) so the glow is stable.
                if (nearest < bestDistance)
                {
                    bestDistance = nearest;
                    best         = anchor;
                }
                if (nearest < bestOpenDistance && portFrontOffsets != null && isPortFrontOk != null
                    && AllFrontsOk(anchor, portFrontOffsets, isPortFrontOk))
                {
                    bestOpenDistance = nearest;
                    bestOpen         = anchor;
                }
            }
            return bestOpen ?? best;
        }

        private static bool AllFrontsOk(Vector2Int anchor, IReadOnlyList<Vector2Int> offsets, Func<Vector2Int, bool> ok)
        {
            foreach (var o in offsets)
                if (!ok(anchor + o)) return false;
            return true;
        }

        private static bool FootprintBuildable(Vector2Int anchor, Vector2Int footprint, Func<Vector2Int, bool> isBuildable)
        {
            for (int dx = 0; dx < footprint.x; dx++)
            for (int dy = 0; dy < footprint.y; dy++)
                if (!isBuildable(anchor + new Vector2Int(dx, dy))) return false;
            return true;
        }
    }
}
