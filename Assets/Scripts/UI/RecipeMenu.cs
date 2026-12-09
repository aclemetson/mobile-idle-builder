using System;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Recipes menu layout (#488): item-type tabs over a horizontally scrolling row of cards, one per item. An
    /// item with several ways to make it gets a drop-up on its card to pick the method. Pure helpers live here;
    /// RecipesPanelSubController builds the cards.
    /// </summary>
    public static class RecipeMenu
    {
        public const string Prefix = "recipes";

        public static readonly string[] Tabs = { "particles", "elements", "isotopes", "molecules", "materials", "life" };

        public static string TabLabel(string tab) => tab switch
        {
            "particles" => Loc.Ui("Particles"),
            "elements"  => Loc.Ui("Elements"),
            "isotopes"  => Loc.Ui("Isotopes"),
            "molecules" => Loc.Ui("Molecules"),
            "materials" => Loc.Ui("Materials"),
            "life"      => Loc.Ui("Life"),
            _           => tab,
        };

        /// <summary>The tab for an item of <paramref name="category"/> (null: the item is unknown).</summary>
        public static string TabOf(ItemCategory? category) => category switch
        {
            null                          => "particles",
            ItemCategory.RawResource      => "particles",
            ItemCategory.Nucleon          => "particles",
            ItemCategory.Particle         => "particles",
            ItemCategory.Element          => "elements",
            ItemCategory.Isotope          => "isotopes",
            ItemCategory.Molecule         => "molecules",
            ItemCategory.OrganicCompound  => "molecules",
            ItemCategory.Alloy            => "materials",
            ItemCategory.Component        => "materials",
            ItemCategory.Megastructure    => "materials",
            _                             => "life",   // Biomolecule, CellPart, Organism
        };

        /// <summary>Prefix of the Elements tab's sub-tabs ("recipes-el-tab-light", pages "recipes-el-page-light").</summary>
        public const string ElementPrefix = "recipes-el";

        /// <summary>
        /// The Elements tab's sub-tabs (2026-12-06), in the order the run reaches them, grouped by how the elements
        /// are made: light nuclei (H-Ne: p-p chain, triple alpha, CNO), stellar burning (Na-Fe, the shells up to
        /// Iron), spallation (Co-Hg, chipped down from heavier nuclei), heavy (Tl-Pu: decay chains, Uranium,
        /// fission) and synthetic (Am-Og, made in the lab).
        /// </summary>
        public static readonly string[] ElementGroups = { "light", "stellar", "spallation", "heavy", "synthetic" };

        public static string ElementGroupLabel(string group) => group switch
        {
            "light"      => Loc.Ui("Light"),
            "stellar"    => Loc.Ui("Stellar"),
            "spallation" => Loc.Ui("Spallation"),
            "heavy"      => Loc.Ui("Heavy"),
            "synthetic"  => Loc.Ui("Synthetic"),
            _            => group,
        };

        /// <summary>The Elements sub-tab for atomic number <paramref name="z"/>.</summary>
        public static string ElementGroupOf(int z) =>
            z <= 10 ? "light" : z <= 26 ? "stellar" : z <= 80 ? "spallation" : z <= 94 ? "heavy" : "synthetic";

        /// <summary>
        /// True when a card stays in the list: with "Hide locked" on, an item none of whose methods this run's
        /// research has unlocked (known from an earlier run) is left out.
        /// </summary>
        public static bool ShowCard(bool anyMethodUnlocked, bool hideLocked) => anyMethodUnlocked || !hideLocked;

        /// <summary>
        /// The formula shown under a card's name ("C₂H₄" for Ethylene), or "" when the item has none. Chemistry
        /// items show their symbol only when it reads as a formula; elements and isotopes show their symbol. Other
        /// symbols are short tags ("Prot", "DNA", "CR", "Fe·C"), not formulas, so they are left out.
        /// </summary>
        public static string FormulaText(string symbol, ItemCategory category, string displayName)
        {
            if (string.IsNullOrWhiteSpace(symbol) || symbol == "TODO" || symbol == displayName) return "";
            switch (category)
            {
                case ItemCategory.Element:
                case ItemCategory.Isotope:
                    return symbol;
                case ItemCategory.RawResource:
                case ItemCategory.Molecule:
                case ItemCategory.OrganicCompound:
                    return ChemFormula.Atoms(symbol) != null ? symbol : "";
                default:
                    return "";
            }
        }

        /// <summary>
        /// How a method reads in the drop-up and on the card: "Made in a Fusion Reactor · Fast", the method label,
        /// or "Craft from the menu".
        /// </summary>
        public static string MethodTitle(RecipeJson method, Func<string, string> buildingName)
        {
            if (method == null) return "";
            string where = RecipeGrouping.MadeInText(method, buildingName);
            if (string.IsNullOrEmpty(where))
                return string.IsNullOrEmpty(method.method_label) ? Loc.Ui("Craft from the menu") : method.MethodLabel;
            return string.IsNullOrEmpty(method.method_label) ? where : where + " · " + method.MethodLabel;
        }

        /// <summary>
        /// A method's short name in the drop-up: its label ("p-p chain"), else where it is made ("Fusion Reactor"),
        /// else "From the menu".
        /// </summary>
        public static string ShortMethodTitle(RecipeJson method, Func<string, string> buildingName)
        {
            if (method == null) return "";
            if (!string.IsNullOrEmpty(method.method_label)) return method.MethodLabel;
            if (method.requiresBuilding && method.crafted_in != null)
            {
                var names = new System.Collections.Generic.List<string>();
                foreach (var id in method.crafted_in)
                {
                    if (string.IsNullOrEmpty(id) || id == RecipeDatabase.InventoryMenuSource) continue;
                    string n = buildingName?.Invoke(id);
                    names.Add(string.IsNullOrEmpty(n) ? id : n);
                }
                if (names.Count > 0) return string.Join(" / ", names);
            }
            return Loc.Ui("From the menu");
        }

        /// <summary>The drop-up toggle's text: "3 ways to make" while closed, "Close" while open (plain text: the
        /// UI font has no arrow glyphs).</summary>
        /// <summary>Natural width of a Recipes card in the 3-wide grid (#812); BuilderGrid shrinks it on a narrow screen.</summary>
        public const float CardWidth = 176f;

        /// <summary>Below this card width the picture shrinks (56px to 44px) to leave room for the text.</summary>
        public const float NarrowCardWidth = 110f;

        /// <summary>
        /// Which way the method drop-up opens (#812): up over the card when it fits above the toggle, else down
        /// when it fits below, else toward whichever side has more room (the list then scrolls it fully on screen).
        /// Space is measured inside the list's visible area.
        /// </summary>
        public static bool DropUpOpensUp(float spaceAbove, float spaceBelow, float menuHeight)
        {
            if (menuHeight <= spaceAbove) return true;
            if (menuHeight <= spaceBelow) return false;
            return spaceAbove >= spaceBelow;
        }

        public static string WaysText(int count, bool open) => open ? Loc.Ui("Close") : Loc.Ui("{0} ways to make", count);
    }
}
