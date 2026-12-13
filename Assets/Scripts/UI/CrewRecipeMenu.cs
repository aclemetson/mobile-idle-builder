namespace MobileIdleBuilder
{
    /// <summary>
    /// The Recipes panel in the Engineering (crew) world (owner 2026-12-10). Nothing is made from the inventory there: buildings and their
    /// crew make everything, so the cards drop the craft buttons and the inventory counts, say where an item is made or mined, and give its
    /// worth in $ (<c>money_value</c>). The tabs follow the production chain (<c>crew_depth</c>) instead of Physics' particle families:
    /// Ores (mined), Refined (one step), Materials (further steps) and Parts (components and the Dyson Sphere's pieces). Mined ores have no
    /// craft recipe in the recipe list (it drops recipes with no inputs), so the panel adds them from their harvest recipes: a base vein's
    /// ore always, any other once its harvest research is done. Pure helpers; RecipesPanelSubController builds the cards.
    /// </summary>
    public static class CrewRecipeMenu
    {
        public const string Ores = "crew_ores", Refined = "crew_refined", Materials = "crew_materials", Parts = "crew_parts";

        public static readonly string[] Tabs = { Ores, Refined, Materials, Parts };

        public static string TabLabel(string tab) => tab switch
        {
            Ores      => Loc.Ui("Ores"),
            Refined   => Loc.Ui("Refined"),
            Materials => Loc.Ui("Materials"),
            Parts     => Loc.Ui("Parts"),
            _         => tab,
        };

        /// <summary>
        /// The tab of an item at chain depth <paramref name="depth"/>: 0 is mined (Ores), a component or megastructure part is a Part, one
        /// step from ore is Refined, anything further a Material.
        /// </summary>
        public static string TabOf(int depth, ItemCategory? category)
        {
            if (depth <= 0) return Ores;
            if (category == ItemCategory.Component || category == ItemCategory.Megastructure) return Parts;
            return depth == 1 ? Refined : Materials;
        }

        /// <summary>A mined ore shows once its harvest research is done, or always when a base vein of it lies on the site (it can be tapped).</summary>
        public static bool OreShows(bool harvestResearched, bool onABaseVein) => harvestResearched || onABaseVein;

        /// <summary>"Worth $209.30 each": the item's crew-world worth (the trucks pay more for deeper items).</summary>
        public static string WorthText(double dollars) => Loc.Ui("Worth {0} each", MoneyFormat.Cents(dollars));

        /// <summary>
        /// Where a mined ore comes from: "Mined by a Metal Harvester" once the harvester can mine it, else "Tap its vein on the map" (a base
        /// vein before its harvest research).
        /// </summary>
        public static string MinedText(bool harvesterCanMine, string harvesterName) =>
            harvesterCanMine ? Loc.Ui("Mined by {0}", RecipeGrouping.WithArticle(harvesterName)) : Loc.Ui("Tap its vein on the map");

        /// <summary>The lock line when the building that makes it is not on the map yet.</summary>
        public static string PlaceToMake(string buildingName) => Loc.Ui("Place {0} to make this", RecipeGrouping.WithArticle(buildingName));
    }
}
