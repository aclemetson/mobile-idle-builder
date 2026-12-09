using System;
using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>One belt split as saved: its cell, output mask and the weight of each direction (N, E, S, W).</summary>
    [Serializable]
    public struct BeltSplitData
    {
        public int  X, Y;
        public int  Mask;
        public int  W0, W1, W2, W3;
        public int  F0, F1, F2, F3;   // item filter per direction, 0 = anything (saved in GridSaveData.splitFilters)

        public int Weight(int dir) => dir switch { 0 => W0, 1 => W1, 2 => W2, 3 => W3, _ => 0 };
        public int Filter(int dir) => dir switch { 0 => F0, 1 => F1, 2 => F2, 3 => F3, _ => 0 };
        public bool HasFilters => F0 != 0 || F1 != 0 || F2 != 0 || F3 != 0;
    }

    /// <summary>
    /// Pure rules for belt splits (<see cref="BeltSplit"/>), so they are tested without ECS: the weighted turn that
    /// picks each item's exit, which sides may be outputs, and the flattened save format.
    /// </summary>
    public static class BeltSplitRules
    {
        public const int MinWeight  = 1;
        public const int MaxWeight  = 5;
        public const int MinOutputs = 2;   // fewer than two outputs is just a belt
        public const int MaxOutputs = 3;   // a tile has four sides and at least one is the way in

        /// <summary>Values per split in <see cref="GridSaveData.splits"/>: x, y, mask, w0..w3.</summary>
        public const int Stride = 7;

        public static bool Has(int mask, int dir) => dir >= 0 && dir < 4 && (mask & (1 << dir)) != 0;

        public static int Count(int mask)
        {
            int n = 0;
            for (int d = 0; d < 4; d++) if (Has(mask, d)) n++;
            return n;
        }

        public static int ClampWeight(int w) => w < MinWeight ? MinWeight : w > MaxWeight ? MaxWeight : w;

        /// <summary>
        /// Smooth weighted round robin (the same one nginx uses): every eligible side gains its weight, the
        /// richest wins and pays back the total. Over any window the picks match the weights as closely as
        /// whole items allow (2:1 gives A, B, A, A, B, A...), and a side that can't take an item right now
        /// neither gains nor pays, so a backed-up branch doesn't hoard turns. <paramref name="eligible"/> has a bit
        /// per side that can take an item. Updates the split's credits and returns the direction, or -1 when no
        /// output is eligible.
        /// </summary>
        public static int Pick(ref BeltSplit split, int eligible = 0b1111)
        {
            int best = -1, bestCredit = int.MinValue, total = 0;
            for (int d = 0; d < 4; d++)
            {
                if (!Has(split.Mask & eligible, d)) continue;
                int w = ClampWeight(split.Weight(d));
                int c = split.Credit(d) + w;
                split.SetCredit(d, c);
                total += w;
                if (c > bestCredit) { bestCredit = c; best = d; }
            }
            if (best >= 0) split.SetCredit(best, split.Credit(best) - total);
            return best;
        }

        /// <summary>
        /// The output sides <paramref name="itemId"/> may leave a split by (Belt Filters): the sides whose box names
        /// it, else the sides whose box is empty (anything). 0 when every side names some other item: it waits.
        /// <paramref name="filter"/> gives each direction's item (0 = anything). A sorter, not a preference: a named
        /// item never spills onto an empty side when its own side is backed up.
        /// </summary>
        public static int Sides(int mask, int f0, int f1, int f2, int f3, int itemId)
        {
            int named = 0, open = 0;
            for (int d = 0; d < 4; d++)
            {
                if (!Has(mask, d)) continue;
                int f = d switch { 0 => f0, 1 => f1, 2 => f2, _ => f3 };
                if (f == 0)           open  |= 1 << d;
                else if (f == itemId) named |= 1 << d;
            }
            return named != 0 ? named : open;
        }

        /// <summary><see cref="Sides(int,int,int,int,int,int)"/> for a live split (Burst).</summary>
        public static int Sides(in BeltSplit s, int itemId) => Sides(s.Mask, s.F0, s.F1, s.F2, s.F3, itemId);

        /// <summary><see cref="Sides(int,int,int,int,int,int)"/> for a saved split.</summary>
        public static int Sides(in BeltSplitData s, int itemId) => Sides(s.Mask, s.F0, s.F1, s.F2, s.F3, itemId);

        /// <summary>Values per entry in <see cref="GridSaveData.splitFilters"/>: x, y, f0..f3.</summary>
        public const int FilterStride = 6;

        /// <summary>Flattens the filters of splits that have any (null when none do).</summary>
        public static int[] FlattenFilters(IReadOnlyList<BeltSplitData> splits)
        {
            if (splits == null) return null;
            var a = new List<int>();
            foreach (var s in splits)
                if (s.HasFilters) a.AddRange(new[] { s.X, s.Y, s.F0, s.F1, s.F2, s.F3 });
            return a.Count == 0 ? null : a.ToArray();
        }

        /// <summary>Copies saved filters onto the splits at the same cells (older saves have none).</summary>
        public static void ApplyFilters(List<BeltSplitData> splits, int[] flat)
        {
            if (splits == null || flat == null) return;
            for (int o = 0; o + FilterStride <= flat.Length; o += FilterStride)
                for (int i = 0; i < splits.Count; i++)
                {
                    var s = splits[i];
                    if (s.X != flat[o] || s.Y != flat[o + 1]) continue;
                    s.F0 = Has(s.Mask, 0) ? Math.Max(0, flat[o + 2]) : 0;
                    s.F1 = Has(s.Mask, 1) ? Math.Max(0, flat[o + 3]) : 0;
                    s.F2 = Has(s.Mask, 2) ? Math.Max(0, flat[o + 4]) : 0;
                    s.F3 = Has(s.Mask, 3) ? Math.Max(0, flat[o + 5]) : 0;
                    splits[i] = s;
                }
        }

        /// <summary>Reads a grid's splits with their filters.</summary>
        public static List<BeltSplitData> Parse(int[] flat, int[] filters)
        {
            var list = Parse(flat);
            ApplyFilters(list, filters);
            return list;
        }

        /// <summary>
        /// The sides a split on this tile may send items to: every side that isn't a way in. <paramref name="inboundMask"/>
        /// has a bit per side some belt (or a building output) feeds this tile from.
        /// </summary>
        public static int AllowedOutputs(int inboundMask) => 0b1111 & ~inboundMask;

        /// <summary>
        /// A valid output mask for a split: only allowed sides, 2 to 3 of them. Returns false (and 0) when the
        /// sides chosen don't make a split; the caller then removes it.
        /// </summary>
        public static bool Normalize(int requestedMask, int inboundMask, out int mask)
        {
            mask = requestedMask & AllowedOutputs(inboundMask);
            int n = Count(mask);
            if (n < MinOutputs || n > MaxOutputs) { mask = 0; return false; }
            return true;
        }

        /// <summary>Flattens splits for <see cref="GridSaveData.splits"/> (null when there are none).</summary>
        public static int[] Flatten(IReadOnlyList<BeltSplitData> splits)
        {
            if (splits == null || splits.Count == 0) return null;
            var a = new int[splits.Count * Stride];
            for (int i = 0; i < splits.Count; i++)
            {
                var s = splits[i];
                int o = i * Stride;
                a[o] = s.X; a[o + 1] = s.Y; a[o + 2] = s.Mask;
                a[o + 3] = s.W0; a[o + 4] = s.W1; a[o + 5] = s.W2; a[o + 6] = s.W3;
            }
            return a;
        }

        /// <summary>Reads <see cref="GridSaveData.splits"/>; a truncated tail is ignored.</summary>
        public static List<BeltSplitData> Parse(int[] flat)
        {
            var list = new List<BeltSplitData>();
            if (flat == null) return list;
            for (int o = 0; o + Stride <= flat.Length; o += Stride)
                list.Add(new BeltSplitData
                {
                    X = flat[o], Y = flat[o + 1], Mask = flat[o + 2] & 0b1111,
                    W0 = flat[o + 3], W1 = flat[o + 4], W2 = flat[o + 5], W3 = flat[o + 6],
                });
            return list;
        }

        /// <summary>"2 : 1" style label for the weights of the outputs in N, E, S, W order.</summary>
        public static string RatioText(int mask, Func<int, int> weight)
        {
            var parts = new List<string>(4);
            for (int d = 0; d < 4; d++) if (Has(mask, d)) parts.Add(ClampWeight(weight(d)).ToString());
            return string.Join(" : ", parts);
        }
    }
}
