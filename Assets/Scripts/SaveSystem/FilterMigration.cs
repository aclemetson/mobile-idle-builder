using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The Filter building was removed (2026-12-08): belt splits sort items themselves (Belt Filters). A saved grid
    /// that still holds a Filter gets, in its place, a one-tile belt split to the same three output sides, each
    /// side's box set to the item the Filter sent that way (its first, if an older save named several) or Any.
    /// The belt feeding the Filter now feeds the tile and the belts that left it become the split's branches, as
    /// <see cref="SplitterMigration"/> did for the Belt Splitter. The filter works at once, even before the Belt
    /// Filters research (that only gates editing the boxes). Items waiting inside the Filter are dropped.
    ///
    /// The Filter's ports, in its own frame: input facing East (items enter from the West), outputs North, East and
    /// South, the same layout as the old 3-way splitter. Its saved rules already name world sides.
    /// </summary>
    public static class FilterMigration
    {
        /// <summary>The removed Filter building's id (game_data building_id 25).</summary>
        public const int FilterId = 25;

        /// <summary>True for the removed Filter building.</summary>
        public static bool IsFilterBuilding(int buildingId) => buildingId == FilterId;

        /// <summary>
        /// Replaces every Filter in <paramref name="grid"/> with a filtered split belt tile. Returns how many were
        /// converted (0 leaves the grid untouched). Idempotent: converted buildings are gone.
        /// </summary>
        public static int Convert(GridSaveData grid)
        {
            if (grid?.buildings == null) return 0;
            int converted = 0;
            var splits = BeltSplitRules.Parse(grid.splits, grid.splitFilters);
            for (int i = grid.buildings.Count - 1; i >= 0; i--)
            {
                var b = grid.buildings[i];
                if (b == null || !IsFilterBuilding(b.buildingId) || b.position == null || b.position.Length < 2) continue;

                int x = b.position[0], y = b.position[1];
                int mask = SplitterMigration.OutputMask(SplitterMigration.ThreeWayId, b.rotation, b.flipped);
                var rules = PortFilterRules.Parse(b.portFilters);
                var f = new int[4];
                for (int d = 0; d < 4; d++)
                {
                    if (!BeltSplitRules.Has(mask, d)) continue;
                    int item = PortFilterRules.BoxItem(rules, d, out _);
                    f[d] = item == PortFilterRules.Everything ? 0 : item;
                }
                int primary = 0;
                for (int d = 0; d < 4; d++) if (BeltSplitRules.Has(mask, d)) { primary = d; break; }

                grid.buildings.RemoveAt(i);
                grid.conveyors ??= new List<ConveyorSaveData>();
                grid.conveyors.Add(new ConveyorSaveData { cells = new[] { x, y }, singleDir = primary });
                splits.RemoveAll(s => s.X == x && s.Y == y);
                splits.Add(new BeltSplitData
                {
                    X = x, Y = y, Mask = mask,
                    W0 = BeltSplitRules.Has(mask, 0) ? 1 : 0, W1 = BeltSplitRules.Has(mask, 1) ? 1 : 0,
                    W2 = BeltSplitRules.Has(mask, 2) ? 1 : 0, W3 = BeltSplitRules.Has(mask, 3) ? 1 : 0,
                    F0 = f[0], F1 = f[1], F2 = f[2], F3 = f[3],
                });
                converted++;
            }
            if (converted > 0)
            {
                grid.splits       = BeltSplitRules.Flatten(splits);
                grid.splitFilters = BeltSplitRules.FlattenFilters(splits);
            }
            return converted;
        }
    }
}
