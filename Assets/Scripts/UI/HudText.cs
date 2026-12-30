using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Pure text and small-element helpers shared by the HUD and its panel sub-controllers (#286: moved out of
    /// HUDController so it is only the composition root). No state; unit-tested through HUDControllerTests and
    /// the panels' tests.
    /// </summary>
    public static class HudText
    {
        /// <summary>Formats the power readout for the top bar label.</summary>
        internal static string FormatPowerLabel(float current, float max) =>
            max > 0f ? Loc.Ui("⚡ {0:0.#} / {1:0.#} eV", current, max) : Loc.Ui("⚡ No power");

        /// <summary>
        /// Builds a background-image VisualElement for an item's tile sprite, or null when the
        /// item has no icon yet (callers skip adding it so nothing breaks). Shared by the recipe
        /// list, ingredient chips, codex, and the building inspector's recipe picker.
        /// </summary>
        internal static VisualElement MakeItemIcon(Sprite icon, string ussClass)
        {
            if (icon == null) return null;
            var el = new VisualElement();
            el.AddToClassList(ussClass);
            el.style.backgroundImage = new StyleBackground(icon);
            return el;
        }

        public static string FormatResearchTimer(double seconds)
        {
            if (seconds < 0) seconds = 0;
            var ts = System.TimeSpan.FromSeconds(System.Math.Ceiling(seconds));
            if (ts.TotalHours >= 1) return $"{(int)ts.TotalHours}h {ts.Minutes:D2}m {ts.Seconds:D2}s";
            if (ts.TotalMinutes >= 1) return $"{ts.Minutes}m {ts.Seconds:D2}s";
            return $"{ts.Seconds}s";
        }

        internal static string ShortNumber(long v)
        {
            if (v >= 1_000_000_000_000) return (v / 1e12).ToString(v >= 100_000_000_000_000 ? "0" : "0.#") + "T";
            if (v >= 1_000_000_000)     return (v / 1e9).ToString(v >= 100_000_000_000 ? "0" : "0.#") + "B";
            if (v >= 1_000_000)         return (v / 1e6).ToString(v >= 100_000_000 ? "0" : "0.#") + "M";
            if (v >= 10_000)            return (v / 1e3).ToString(v >= 100_000 ? "0" : "0.#") + "k";
            return v.ToString("N0");
        }

        /// <summary>A research card's time: "Instant", "⏳ 1:30", or "⏳ 1:30 · 2 free left" while the run has Free
        /// Research to finish a running one with (#491, chosen since #641).</summary>
        internal static string ResearchTimeText(int effectiveSeconds, int freeLeft) =>
            effectiveSeconds <= 0 ? Loc.Ui("Instant")
            : freeLeft > 0 ? Loc.Ui("⏳ {0} · {1} free left", FormatResearchTimer(effectiveSeconds), freeLeft)
            : $"⏳ {FormatResearchTimer(effectiveSeconds)}";

        /// <summary>The lock line on a recipe known from an earlier run but gated by research now (#490).</summary>
        internal static string ResearchLockText(string researchName) => Loc.Ui("Research {0} to unlock", researchName);

        /// <summary>Recipe-row / inspector line for what one item sells for, e.g. "Worth ◈ 2.5 each".</summary>
        internal static string WorthEachText(float price, int stars = 0) =>
            stars > 0
                ? Loc.Ui("Worth {0} each · {1}", NumberFormat.Entropy(price), StarBadge(stars))
                : Loc.Ui("Worth {0} each", NumberFormat.Entropy(price));

        /// <summary>Tournament stars on an item, e.g. "★3 +60%" (PvE phase 2, <see cref="ItemStars"/>).</summary>
        internal static string StarBadge(int stars) =>
            stars <= 0 ? "" : $"★{stars} +{Mathf.RoundToInt(stars * ItemStars.BonusPerStar * 100f)}%";

        /// <summary>Recipe-row / inspector line for fusion byproducts that escape as entropy.</summary>
        internal static string EscapeBonusText(float entropyPerCraft) =>
            Loc.Ui("Releases particles: +{0:0.#} entropy per craft", entropyPerCraft);

        internal static string FormatBuildCost(long cost) => cost > 0 ? $"◈ {cost:N0}" : Loc.Ui("Free");

        /// <summary>Clamps a popup's top-left so the whole popup stays inside the panel with a margin.</summary>
        public static Vector2 ClampPopup(Vector2 desired, Vector2 size, Vector2 panelSize, float margin)
        {
            float maxX = Mathf.Max(margin, panelSize.x - size.x - margin);
            float maxY = Mathf.Max(margin, panelSize.y - size.y - margin);
            return new Vector2(Mathf.Clamp(desired.x, margin, maxX), Mathf.Clamp(desired.y, margin, maxY));
        }

        /// <summary>True if the pointer moved no more than threshold between down and up (a tap, not a pan).</summary>
        public static bool IsTap(Vector2 down, Vector2 up, float threshold)
            => (up - down).sqrMagnitude <= threshold * threshold;

        /// <summary>The conveyor bar's instruction while Up is on.</summary>
        internal static string ConveyorRaiseLabel => Loc.Ui("Tap where the overpass lands");

        /// <summary>The conveyor bar's instruction for a trace state. Pure (unit-tested); short so it fits the bar.</summary>
        internal static string ConveyorBarLabel(bool destroy, bool hasStart, bool canPlace, bool ended)
        {
            if (destroy)   return Loc.Ui("Tap a belt to remove");
            if (!hasStart) return Loc.Ui("Tap a start");
            if (ended)     return Loc.Ui("Joins a belt: place it");
            return canPlace ? Loc.Ui("Tap the next point, or place") : Loc.Ui("Tap the next point");
        }

        /// <summary>True when the HUD is wider than it is tall (the phone is held sideways).</summary>
        internal static bool IsLandscape(float width, float height) => width > height && height > 0f;

        /// <summary>How much prestige currency a prestige would award: the formula <see cref="PrestigeSystem"/> pays with.</summary>
        internal static long CalculatePrestigePreview(double netWorth) => PrestigeMath.EarnedNow(netWorth);

        internal static string BuildInputsText(RecipeJson recipe)
        {
            if (recipe.inputs == null || recipe.inputs.Count == 0) return "";
            var parts = recipe.inputs.Select(i =>
            {
                var item = ItemDatabase.Instance?.Get(i.id);
                string sym = item?.symbol ?? item?.DisplayName ?? i.id;
                return $"{i.quantity}× {sym}";
            });
            return string.Join("  +  ", parts);
        }

        /// <summary>One line of a recipe card's ingredient table: picture, symbol, how many there are, how many one craft takes.</summary>
        internal readonly struct IngredientRow
        {
            public readonly Sprite Icon;
            public readonly string Symbol;
            public readonly long   Have;   // below 0: not known here (shows a dash)
            public readonly int    Need;

            public IngredientRow(Sprite icon, string symbol, long have, int need)
            {
                Icon = icon; Symbol = symbol; Have = have; Need = need;
            }
        }

        /// <summary>The Have cell: a short count ("1.2k"), or a dash when the count is not known.</summary>
        internal static string HaveText(long have) => have < 0 ? "–" : ShortNumber(have);

        /// <summary>
        /// Fills <paramref name="table"/> with a header row and one row per ingredient (owner 2026-12-29: the chip line
        /// wrapped and cut counts off). With <paramref name="haveHeader"/> null there is no Have column (the crew world).
        /// Built through <paramref name="ui"/> so the building inspector's timed redraw reuses the rows. Nothing in it takes
        /// a tap, so a table inside a picker button leaves the tap to the button.
        /// </summary>
        internal static void FillIngredientTable(ElementReuse ui, VisualElement table, IReadOnlyList<IngredientRow> rows, string haveHeader)
        {
            ui.Own(table);
            ui.Class(table, "ing-table");
            table.pickingMode = PickingMode.Ignore;
            if (rows == null || rows.Count == 0) return;

            var head = ui.Take<VisualElement>(table, "head");
            ui.Class(head, "ing-row");
            ui.Class(head, "ing-row--head");
            head.pickingMode = PickingMode.Ignore;
            Cell(ui.Take<VisualElement>(head, "icon"), ui, "ing-icon");
            Cell(ui.Label(head, "name", Loc.Ui("Item")), ui, "ing-name");
            if (haveHeader != null) Cell(ui.Label(head, "have", haveHeader), ui, "ing-num");
            Cell(ui.Label(head, "need", Loc.Ui("Need")), ui, "ing-num");

            foreach (var r in rows)
            {
                var row = ui.Take<VisualElement>(table, "row");
                ui.Class(row, "ing-row");
                row.pickingMode = PickingMode.Ignore;
                var icon = Cell(ui.Take<VisualElement>(row, "icon"), ui, "ing-icon");
                var bg = r.Icon != null ? new StyleBackground(r.Icon) : new StyleBackground(StyleKeyword.None);
                if (icon.style.backgroundImage != bg) icon.style.backgroundImage = bg;
                Cell(ui.Label(row, "name", r.Symbol ?? ""), ui, "ing-name");
                if (haveHeader != null)
                {
                    var have = Cell(ui.Label(row, "have", HaveText(r.Have)), ui, "ing-num");
                    ui.Class(have, "ing-have--met",     r.Have >= 0 && r.Have >= r.Need);
                    ui.Class(have, "ing-have--missing", r.Have >= 0 && r.Have <  r.Need);
                }
                Cell(ui.Label(row, "need", r.Need.ToString()), ui, "ing-num");
            }
        }

        static T Cell<T>(T e, ElementReuse ui, string ussClass) where T : VisualElement
        {
            ui.Class(e, ussClass);
            e.pickingMode = PickingMode.Ignore;
            return e;
        }

        /// <summary>
        /// The Recipes panel's ingredient table: each input with how many the inventory holds. Null
        /// <paramref name="inventoryCounts"/> (the crew world makes nothing from the inventory) leaves out the Have column.
        /// </summary>
        internal static VisualElement BuildIngredientsUI(
            RecipeJson recipe,
            Dictionary<int, int> inventoryCounts)
        {
            var rows = new List<IngredientRow>();
            if (recipe?.inputs != null)
                foreach (var input in recipe.inputs)
                {
                    var item   = ItemDatabase.Instance?.Get(input.id);
                    string sym = !string.IsNullOrEmpty(item?.symbol) ? item.symbol : item?.DisplayName ?? input.id;
                    long have  = 0;
                    if (inventoryCounts != null)
                    {
                        int itemId = ItemDatabase.Instance?.GetItemId(input.id) ?? -1;
                        if (itemId >= 0 && inventoryCounts.TryGetValue(itemId, out int c)) have = c;
                    }
                    rows.Add(new IngredientRow(item?.icon, sym, have, input.quantity));
                }

            var table = new VisualElement();
            var ui = new ElementReuse();
            ui.Begin(table);
            FillIngredientTable(ui, table, rows, inventoryCounts == null ? null : Loc.Ui("Have"));
            ui.End();
            return table;
        }
    }
}
