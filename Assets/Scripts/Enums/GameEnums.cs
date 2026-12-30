using System;

namespace MobileIdleBuilder
{
    public enum ItemCategory
    {
        RawResource,
        Nucleon,
        Element,
        Isotope,
        Molecule,
        Alloy,
        Component,
        Particle,
        Megastructure,
        OrganicCompound,  // Chemistry C4 outputs (amino acids, sugars, lipids, nucleotides); Biology feedstock
        // Biology categories (Chem/Bio Biology track). Appended to preserve serialized int values.
        Biomolecule,      // B1: proteins, carbohydrates, lipid membranes, nucleic acids
        CellPart,         // B2-B3: organelles, cell membranes, whole cells
        Organism          // B3-B4: tissues, organs, organisms, populations, ecosystems
    }

    public enum RecipeCategory
    {
        Quark,
        Lepton,
        Nucleon,
        Element,
        Isotope,
        Molecule,
        Alloy,
        Component,
        Fusion,
        Fission,
        Particle      // collected light/force carriers (Gamma Photons); appended, so saved values keep their meaning
    }

    public enum BuildingCategory
    {
        Core,
        Transient,
        Power,
        Megastructure
    }

    /// <summary>
    /// Which procedural structure BuildingVisualizer builds for a building, instead of the placeholder
    /// cube. Data-driven (set from BuildingSO.structureKind) so the visualizer switches on this rather
    /// than hardcoding building ids. Collector and EntropySink are still detected via their gameplay
    /// components (CollectorData / EntropySinkTag); the entries here are the bespoke producer forms.
    /// Keep in sync with the art direction in docs/agents/visual-design.md.
    /// </summary>
    public enum BuildingStructureKind
    {
        None = 0,           // placeholder cube
        AtomGenerator,      // orbital nucleus
        StrongForceCombiner,// confinement knot
        IsotopicManipulator,// breathing nucleus
        MolecularSynthesizer,// bonding lattice
        MaterialsForge,     // crucible
        ComponentFabricator,// retired, no look; kept because game data parses kinds by name
        RadioactiveContainment, // lead shell
        BasicGenerator,     // energy spire
        PowerRelay,         // broadcast pylon
        BeltSplitter,       // retired 2026-11-24 (belt splits replaced the building); kept for serialized values
        FusionReactor,      // star in a magnetic bottle
        NucleonHarvester,   // two field wells feeding one nucleon
        Spring,             // rock pool welling up into a stream (Chemistry). Appended: serialized ints stay put.
        // Chemistry cycle buildings (ChemCycleStructure). Appended: serialized ints stay put.
        Storage,            // holding tank with a status ring
        Combustor,          // burner with a flickering flame
        Electrolyzer,       // cell with two electrodes and rising bubbles
        SabatierReactor,    // copper drum in a catalyst coil
        Photobioreactor,    // green glass algae tubes
        Calorimeter,        // iron furnace with a chimney vortex (CalorimeterStructure). Appended: serialized ints stay put.
        ReactionFlask,      // Chemistry's Molecular Synthesizer: gas flask on a ring stand (ChemEquipmentStructure)
        Extractor,          // drilling derrick on an element deposit (ChemEquipmentStructure)
        // Physics energy constructs (EnergyConstructStructure, 2026-11-29). Appended: serialized ints stay put.
        Harvester,          // the field drawn up into one particle
        SpallationChamber,  // a neutron beam chipping protons off a heavy nucleus
        FissionReactor,     // a branching neutron chain over Cherenkov blue
        // Biology's living buildings (BioOrganismStructure, 2026-12-04). Appended: serialized ints stay put.
        Anemone,            // Organic Harvester: arms drink from the pool
        Ribosome,           // Biosynthesizer: two lobes build a chain
        LivingCell,         // Cell Assembler: a see-through cell that buds
        TissueMound,        // Tissue Culture: packed cells, the top one dividing
        LifeEgg,            // Bioreactor: a young animal growing in an egg
        // Chemistry crystals without a kind of their own yet (CrystalStructure, 2026-12-04). Appended: serialized ints stay put.
        SaltCubes,          // Compound Synthesizer: salt cubes locking together
        Honeycomb,          // Catalytic Reactor: hexagonal columns round a hot core
        CarbonRing,         // Organic Synthesizer: six crystals and their shared electrons
        // Physics lattice L2 (2026-12-05). Appended: serialized ints stay put.
        DeuteriumExtractor, // quark wells and a lepton orbit drawn into one Deuterium (EnergyConstructStructure)
        // Maxwell's Demon in a living world (BioOrganismStructure.InitializeSink, 2026-12-06). Never in data: the
        // visualizer picks it for the Demon in Biology. Appended: serialized ints stay put.
        Phagocyte,          // a giant clear cell that engulfs the spare items
        // Metallurgy "Forge glow" (2026-12-07). Appended: serialized ints stay put.
        ScrewDrill,         // Metal Harvester: a lattice derrick driving an auger into a glowing seam (MetalDrillStructure)
        // Crew world (Engineering) buildings in the Forge glow look (owner picks 2026-12-09, CrewBuildingStructure).
        // Appended: serialized ints stay put.
        HearthRoaster,      // Roaster: a brick multiple-hearth tower, glowing doors, a turning rabble shaft
        BlastFurnace,       // Blast Furnace: Forge B, a banded brick furnace with tuyeres and a torpedo ladle
        RodMill,            // Rolling Mill: a rod stand throwing glowing loops onto a cooling conveyor
        HoodedCell,         // Electrolysis Cell: a ribbed cell under a hood, copper bus, a crucible of aluminium
        DiffusionFurnace,   // Fab: a bank of glowing furnace tubes and wafer boats
        Gantry,             // Assembly Line: a yellow gantry sliding a riveted frame over the work bed
        PressureDome,       // Clean Room: a ribbed dome with a band of cool light and a roof fan
        StorageRing,        // Antimatter Lab: a ring of magnets, a violet bunch circling into a trap
        TruckDock,          // Truck Dock: a brick shed with roll-up doors and a flatbed backed up
        CoalPlant,          // Coal Power Plant: boiler house, banded chimney, coal heap, turbine
        CrewLab,            // Research Lab: a brick hall under a glazed sawtooth roof
        CrewQuarters,       // Crew Quarters: two corrugated huts with lit windows
        StoragePile,        // Storage Pile: a fenced bay of ingots, a crate and ore
        PowerPole,          // Power Pole: a lattice mast with insulators and a work lamp
        MegaSite            // Megastructure Site: a Dyson Sphere stage going up round a captive star
    }

    /// <summary>
    /// Field "type" is a free-form string id (data-driven — new field types need no code, only JSON).
    /// A <see cref="FieldSO"/>'s <c>fieldType</c> categorises it; <see cref="BuildingSO"/>'s
    /// <c>compatibleFields</c> lists the field-type ids a building can be placed on; and
    /// <c>TutorialFlowSO.collectionFilter</c> restricts manual collection to one type.
    /// The sentinel <see cref="None"/> ("None"/empty/null) means "no type / no restriction".
    /// Known ids in game_data.json today: None, Quark, Lepton, Neutron, Photon, Uranium, Element, Organic, Ore.
    /// </summary>
    public static class FieldTypes
    {
        public const string None = "None";

        /// <summary>True when a field-type filter imposes no restriction (null, empty, or "None").</summary>
        public static bool IsUnrestricted(string fieldType) =>
            string.IsNullOrEmpty(fieldType) ||
            string.Equals(fieldType, None, StringComparison.OrdinalIgnoreCase);

        /// <summary>Normalises a raw field-type string: null/empty becomes the "None" sentinel.</summary>
        public static string Normalize(string fieldType) =>
            string.IsNullOrEmpty(fieldType) ? None : fieldType;
    }

    public enum DecayType
    {
        None,
        Alpha,
        Beta,
        BetaPlus   // beta-plus / electron capture: a proton becomes a neutron (Z - 1)
    }

    [Flags]
    public enum ParticleUse
    {
        None             = 0,
        SecondaryParticle = 1,
        EnergyRecovery   = 2,
        RecipeInput      = 4
    }

    public enum PlacementRule
    {
        Anywhere,
        MustBeOnField,
        AdjacentToBuilding
    }

    /// <summary>Cardinal output direction for field collector buildings.</summary>
    public enum OutputDirection
    {
        North = 0, // +Z
        East  = 1, // +X
        South = 2, // -Z
        West  = 3  // -X
    }

    public enum PortType
    {
        Input  = 0,
        Output = 1
    }

    public enum ResearchBranch
    {
        Chemistry,
        Nuclear,
        Materials,
        Engineering,
        Astrophysics,
        Biology       // Chem/Bio Biology track. Appended to preserve serialized int values.
    }

    public enum BuildEnvironment
    {
        Dev,
        Staging,
        Prod
    }

    public enum UpgradeEffectType
    {
        CraftSpeedMultiplier,
        VaultCapacity,
        ResearchSpeed,
        FieldCooldownReduction,   // additive fraction per level off the field tap cooldown (+0.05 = 5 %)
        BuildingStartPrePlaced,
        OutputQuantityMultiplier,
        BuildingCostReduction,
        PrestigeMemoryDiscount,
        StartingEntropyBonus,     // flat entropy added to BaseCurrency at run start
        GlobalResearchDiscount,   // additive % off all research costs
        PrestigeGainMultiplier,   // % bonus to PC earned per prestige
        IdleTimeCap,              // additive seconds per level (+1800 = 30 min)
        IdleCollectionRate,       // additive fraction per level (+0.05 = 5 %)
        DemolishRefund,           // additive fraction of spent entropy refunded on removal (+0.10 = 10 %)
        SurplusResale,            // additive fraction of the Demon price paid for auto-sold unused items (+0.10 = 10 %)
        WorldCraftSpeed,          // additive craft speed in one world only (UpgradeDef.world), e.g. Neutron Economy
        WorldOutput,              // additive output in one world only (UpgradeDef.world), e.g. Fission Yield
        WorldStreamFlow,          // additive Spring flow in one stream world (UpgradeDef.world), e.g. Spring Pressure
        FreeResearch,             // +1 research per level each run the player may finish at once (#491; chosen since #641)
        ResearchLabSlots,         // +1 research lab per level: one more research runs at the same time (#641)
        OpeningChainSpeed,        // additive craft + harvest speed on opening_chain recipes only (Ignition Drive, #645)
    }

    public enum AchievementTrigger
    {
        CraftItem,
        PlaceBuilding,
        CompleteResearch,
        ReachTier,
        Prestige,
        WinPVP,
        UnlockCodex,
        Login,                        // fires once per game session start
        SpendEntropy,                 // delta = entropy amount spent (additive)
        TotalPrestigeCurrencyEarned,  // delta = PC earned this prestige (additive across runs)
        DeliverItem                   // season tasks only (#642): items that reach a sink or ship on a truck; no achievement uses it
    }

    /// <summary>
    /// Determines reset cadence. Progression achievements are permanent milestones;
    /// Daily/Weekly/Monthly re-lock and reset at the start of each new period.
    /// </summary>
    public enum AchievementCategory
    {
        Progression,
        Daily,
        Weekly,
        Monthly
    }

    public enum CosmeticType
    {
        BuildingSkin,
        ParticleEffect,
        GridTheme,
        HUDAccent,
        MusicTrack,
        CodexCover,
        ProfileBadge
    }

    public enum UnlockMethod
    {
        Achievement,
        PremiumCurrency,
        IAP,
        Event
    }

    public enum ScreenTarget
    {
        MainScreen,
        ResearchScreen,
        PrestigeScreen
    }

    /// <summary>
    /// Condition types used by TutorialConditionDef to determine when a step advances.
    /// Evaluated generically in TutorialSystem — no step names in code.
    /// </summary>
    public enum ConditionType
    {
        Auto,               // Advance immediately on entry
        InventoryMin,       // All (or any, if anyOf=true) listed items meet their minimum quantity
        InventoryZero,      // All listed item IDs have quantity == 0 in inventory
        UiEvent,            // A named UI event fires (demon_opened, demon_closed, dialogue_complete, …)
        ResearchUnlocked,   // A specific research ID appears in SaveManager.unlockedResearch
        BuildingMin,        // At least minCount BuildingData entities exist
        PrestigeRunMin,     // PrestigeData.RunCount >= minCount
        PrestigeAvailable,  // PlayerProgressData.PrestigeAvailable == true
        ConveyorLinked,     // At least minCount source buildings have a belt from an output into the target's input
        BuildingUpgradeMin, // A building of the target type has a speed upgrade level >= minLevel
        FieldPurchasedMin,  // At least minCount purchases of fieldId this run (FieldPurchaseService)
        ItemCraftedMin,     // Each listed item was crafted at least quantity times this session (CraftLog), or is held
        BuildingRecipeSet,  // minCount (at least 1) buildings of the target type have recipeId as their active recipe
        StorageTargetSet,   // A Storage has at least one count on its setting (chem cycles)
        CycleRunning,       // A Storage's closed loop completes cycleId (chem cycles)
        StorageLoopClosed,  // A Storage's Loop out channel comes back to the stream that feeds it (chem cycles)
        PowerSatisfied,     // Generators make at least the grid's draw and no powered building is out of range
        BuildingBuilt       // At least minCount buildings of the target type are finished (not under construction): the crew world's Roaster step
    }

    /// <summary>How TutorialOverlayController highlights a world target when a step activates.</summary>
    public enum HighlightMode
    {
        None,        // No highlight
        Full,        // Camera pan to target + amber tile pulse
        VisualOnly   // Amber tile pulse only — camera stays on player
    }

    /// <summary>Restricts which buildings the player may tap during a tutorial step.</summary>
    public enum BuildingInteractionGate
    {
        None,                // No restriction — all buildings are tappable (default)
        BlockAll,            // Block all building taps (e.g. while collecting resources)
        EntropySinkOnly,     // Only Maxwell's Demon may be opened (e.g. while directed to sell)
        AtomicAssemblerOnly  // Only the Atom Generator (atomic_assembler) may be opened
    }
}
