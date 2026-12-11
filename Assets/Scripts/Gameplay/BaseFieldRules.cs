using System;
using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Base fields (C2d): the crew world's ore veins that every run has from the start (<see cref="SiteSO.baseFields"/>,
    /// game_data <c>base_fields</c>). They carry no harvester up front, can be tapped for ore to sell when money runs short, and
    /// can't be removed or moved. Pure rules, so the tests need no scene; FieldGenerator and ManualFieldCollector apply them.
    /// </summary>
    public static class BaseFieldRules
    {
        /// <summary>A base field that is missing from the grid and should be added.</summary>
        public struct Spot
        {
            public FieldSO    Field;
            public Vector2Int Cell;
        }

        /// <summary>
        /// The base fields still to add: skips a null field, a repeated cell, a cell that already holds a field (so a load
        /// never duplicates one) and a cell a building stands on.
        /// </summary>
        public static List<Spot> Missing(IReadOnlyList<SiteBaseField> wanted, Func<Vector2Int, bool> hasField, Func<Vector2Int, bool> isOccupied)
        {
            var result = new List<Spot>();
            if (wanted == null) return result;
            var seen = new HashSet<Vector2Int>();
            foreach (var w in wanted)
            {
                if (w?.field == null) continue;
                var cell = new Vector2Int(w.x, w.y);
                if (!seen.Add(cell)) continue;
                if (hasField != null && hasField(cell)) continue;
                if (isOccupied != null && isOccupied(cell)) continue;
                result.Add(new Spot { Field = w.field, Cell = cell });
            }
            return result;
        }

        /// <summary>A base field is never removed (or sold); every other field may be.</summary>
        public static bool CanRemove(bool isBaseField) => !isBaseField;

        /// <summary>Base fields stay where they are, so the load helper's fixed cells always match.</summary>
        public static bool CanMove(bool isBaseField) => !isBaseField;

        /// <summary>
        /// A crew vein: a base vein in the live crew world. Its tap puts one ore in the inventory and rests
        /// <c>crew_vein_cooldown</c>; the player sells it from the drawer (owner 2026-12-09; it used to pay cash at once).
        /// </summary>
        public static bool IsCrewVein(bool crewLive, bool isBaseVein) => crewLive && isBaseVein;

        /// <summary>What a resting crew vein says when tapped: "Hematite: ready in 22 s".</summary>
        public static string RestingText(string oreName, double secondsLeft) =>
            Loc.Ui("{0}: ready in {1} s", oreName, System.Math.Max(1, (int)System.Math.Ceiling(secondsLeft)));

        /// <summary>The $ one ore sells for from the inventory: <c>crew_vein_price</c> (0.8) of its money value. 0 for an unpriced ore.</summary>
        public static double TapPayout(double moneyValue, float veinPrice) =>
            moneyValue > 0d && veinPrice > 0f ? moneyValue * veinPrice : 0d;

        /// <summary>The configured share (game config), else the spec's 0.8.</summary>
        public static float VeinPrice
        {
            get
            {
                float p = GameBootstrap.Instance?.gameConfig?.crewVeinPrice ?? 0f;
                return p > 0f ? p : DefaultVeinPrice;
            }
        }

        public const float DefaultVeinPrice = 0.8f;

        /// <summary>
        /// The cooldown after a tap: a crew vein uses <c>crew_vein_cooldown</c> (30 s, so the three veins give 6 ore a
        /// minute, about $170 sold, enough to cover a short payday but never an income); every other tap keeps its own
        /// field cooldown. Tap-speed research and the shop do not shorten the vein's.
        /// </summary>
        public static float TapCooldown(bool crewVein, float fieldCooldown, float veinCooldown) =>
            crewVein ? (veinCooldown > 0f ? veinCooldown : DefaultVeinCooldown) : fieldCooldown;

        /// <summary>The configured vein cooldown (game config), else 30 s.</summary>
        public static float VeinCooldown => GameBootstrap.Instance?.gameConfig?.crewVeinCooldown ?? DefaultVeinCooldown;

        public const float DefaultVeinCooldown = 30f;

        /// <summary>The refusal shown when the player tries to remove or move a base vein.</summary>
        public static string RefusalText() => Loc.Ui("Base ore veins can't be moved or removed.");
    }
}
