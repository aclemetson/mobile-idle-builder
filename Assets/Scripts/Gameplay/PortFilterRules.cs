using System.Collections.Generic;
using Unity.Entities;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Where a Filter sends an item (#321). Pure, shared by the live systems, the inspector, save/load and the
    /// offline graph so they never disagree.
    ///
    /// <list type="bullet">
    /// <item>A rule naming the item wins: it leaves by that side.</item>
    /// <item>Otherwise it leaves by the "everything else" side, if one is set.</item>
    /// <item>Otherwise it has nowhere to go and waits (the Filter never deletes items).</item>
    /// </list>
    /// An item is named by at most one rule; <see cref="Assign"/> keeps it that way.
    /// </summary>
    public static class PortFilterRules
    {
        /// <summary>ItemID marking the "everything else" side.</summary>
        public const int Everything = -1;

        /// <summary>No side takes the item.</summary>
        public const int NoRoute = -1;

        /// <summary>The facing (OutputDirection) the item leaves by, or <see cref="NoRoute"/>.</summary>
        public static int Route(IReadOnlyList<(int facing, int itemId)> rules, int itemId)
        {
            if (rules == null) return NoRoute;
            int fallback = NoRoute;
            foreach (var (facing, id) in rules)
            {
                if (id == itemId && itemId != Everything) return facing;
                if (id == Everything) fallback = facing;
            }
            return fallback;
        }

        /// <summary>The same, read straight from a placed Filter (Burst).</summary>
        public static int Route(DynamicBuffer<OutputPortFilter> rules, int itemId)
        {
            int fallback = NoRoute;
            for (int i = 0; i < rules.Length; i++)
            {
                if (rules[i].ItemID == itemId && itemId != Everything) return rules[i].Facing;
                if (rules[i].ItemID == Everything) fallback = rules[i].Facing;
            }
            return fallback;
        }

        /// <summary>
        /// Every side <paramref name="itemId"/> may leave by, as a facing bitmask (2026-12-08, side boxes): the sides
        /// naming it, else the "everything else" sides (an empty box). Several sides may share an item or
        /// everything else; the belts on them take turns. 0 = no side takes it and it waits.
        /// </summary>
        public static int Sides(IReadOnlyList<(int facing, int itemId)> rules, int itemId)
        {
            if (rules == null) return 0;
            int named = 0, open = 0;
            foreach (var (facing, id) in rules)
            {
                if (facing < 0 || facing > 3) continue;
                if (id == Everything)                         open  |= 1 << facing;
                else if (id == itemId && itemId != Everything) named |= 1 << facing;
            }
            return named != 0 ? named : open;
        }

        /// <summary>The same, read straight from a placed building (Burst).</summary>
        public static int Sides(DynamicBuffer<OutputPortFilter> rules, int itemId)
        {
            int named = 0, open = 0;
            for (int i = 0; i < rules.Length; i++)
            {
                int facing = rules[i].Facing;
                if (facing < 0 || facing > 3) continue;
                if (rules[i].ItemID == Everything)                         open  |= 1 << facing;
                else if (rules[i].ItemID == itemId && itemId != Everything) named |= 1 << facing;
            }
            return named != 0 ? named : open;
        }

        /// <summary>
        /// The side box (one item per side): side <paramref name="facing"/> now takes only <paramref name="itemId"/>,
        /// or everything else when it is <see cref="Everything"/> (an empty box). Other sides keep their items.
        /// </summary>
        public static void SetSide(List<(int facing, int itemId)> rules, int facing, int itemId)
        {
            rules.RemoveAll(r => r.facing == facing);
            rules.Add((facing, itemId));
        }

        /// <summary>
        /// What side <paramref name="facing"/>'s box shows: its first named item, else <see cref="Everything"/>
        /// (empty). <paramref name="more"/> counts further items an older save named on the same side.
        /// </summary>
        public static int BoxItem(IReadOnlyList<(int facing, int itemId)> rules, int facing, out int more)
        {
            int first = Everything; more = 0;
            if (rules == null) return first;
            foreach (var (f, id) in rules)
            {
                if (f != facing || id == Everything) continue;
                if (first == Everything) first = id; else more++;
            }
            return first;
        }

        /// <summary>
        /// Gives every output side without a rule an empty box (everything else), so a side's box always means
        /// what it shows. Older saves left unnamed sides taking nothing; placement and load call this.
        /// </summary>
        public static void FillEmptySides(List<(int facing, int itemId)> rules, IEnumerable<int> outputFacings)
        {
            foreach (int f in outputFacings)
            {
                bool any = false;
                foreach (var r in rules) if (r.facing == f) { any = true; break; }
                if (!any) rules.Add((f, Everything));
            }
        }

        /// <summary>The rules a freshly placed Filter starts with: everything goes straight through.</summary>
        public static List<(int facing, int itemId)> Default(int straightThroughFacing) =>
            new() { (straightThroughFacing, Everything) };

        /// <summary>
        /// Sends <paramref name="itemId"/> (or <see cref="Everything"/>) out of <paramref name="facing"/>, removing
        /// any rule that sent it elsewhere. <paramref name="facing"/> = <see cref="NoRoute"/> just clears it.
        /// </summary>
        public static void Assign(List<(int facing, int itemId)> rules, int itemId, int facing)
        {
            rules.RemoveAll(r => r.itemId == itemId);
            if (facing != NoRoute) rules.Add((facing, itemId));
        }

        /// <summary>Items named on <paramref name="facing"/> (excluding the everything-else marker).</summary>
        public static List<int> ItemsOn(IReadOnlyList<(int facing, int itemId)> rules, int facing)
        {
            var list = new List<int>();
            foreach (var (f, id) in rules)
                if (f == facing && id != Everything) list.Add(id);
            return list;
        }

        /// <summary>Flattens rules to [facing, itemId, facing, itemId…] for <see cref="BuildingSaveData.portFilters"/>.</summary>
        public static int[] Flatten(IReadOnlyList<(int facing, int itemId)> rules)
        {
            if (rules == null || rules.Count == 0) return null;
            var a = new int[rules.Count * 2];
            for (int i = 0; i < rules.Count; i++) { a[2 * i] = rules[i].facing; a[2 * i + 1] = rules[i].itemId; }
            return a;
        }

        /// <summary>Inverse of <see cref="Flatten"/>; null/empty gives an empty list.</summary>
        public static List<(int facing, int itemId)> Parse(int[] flat)
        {
            var list = new List<(int, int)>();
            if (flat == null) return list;
            for (int i = 0; i + 1 < flat.Length; i += 2) list.Add((flat[i], flat[i + 1]));
            return list;
        }
    }
}
