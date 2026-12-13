using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Edit Mode tests that verify each item's baseSellValue matches the design-doc
    /// balance table. These act as a canary for game_data.json import regressions:
    /// if a value is edited in the JSON and re-imported, the affected test fails.
    ///
    /// Tier coverage: T1 (Subatomic), T2 (Atomic — elements, isotopes, particles),
    /// T3 (Molecular), T4 (Materials), T5 (Components).
    /// Base values only — prestige/research multipliers are tested separately.
    /// </summary>
    [TestFixture]
    public class ItemBalanceTests
    {
        private ItemSO[] _items;

        [OneTimeSetUp]
        public void LoadItems()
        {
            _items = Resources.LoadAll<ItemSO>("Items");
            Assert.IsNotNull(_items,           "Resources.LoadAll<ItemSO>(\"Items\") returned null");
            Assert.IsNotEmpty(_items,          "No ItemSO assets found in Resources/Items/");
        }

        // ── Item count ───────────────────────────────────────────────────────

        [Test]
        public void AllItems_TotalCount_Is239()
        {
            // 149 physics + 4 OrganicCompound (P2) + 3 C1 (P4a) + 8 C2-C3 (P4b) + 4 B1 Biomolecules
            // + 10 B2-B4 (4 CellPart B2 + 3 B3 + 3 Organism B4) + 2 fusion particles (neutrino, gamma)
            // + 6 decay-chain isotopes (#322) - Tritium and Carbon-14 (retired 2026-11-19)
            // + 32 life chemistry (Item Timeline phase 2, 2026-11-23) - 6 industrial products retired with it
            // + 4 crew-world chain items (C3: pig iron, alumina, copper, silicon metal).
            // + 9 lime and salts (2026-12-08, scripts/chemistry_salts.py).
            Assert.AreEqual(239, _items.Length,
                $"Expected 239 items in Resources/Items/, found {_items.Length}. " +
                "Did a game_data.json import add or remove an item?");
        }

        // ── Tier 1 — Subatomic ───────────────────────────────────────────────

        [Test] public void T1_UpQuark_SellValue()     => AssertSell("up_quark",   2.5f);
        [Test] public void T1_DownQuark_SellValue()   => AssertSell("down_quark", 2.5f);
        [Test] public void T1_Electron_SellValue()    => AssertSell("electron",   2.5f);
        [Test] public void T1_Proton_SellValue()      => AssertSell("proton",     7.5f);
        [Test] public void T1_Neutron_SellValue()     => AssertSell("neutron",    7.5f);

        // ── Tier 2 — Elements (convergent value model: fusion doubles up to the iron
        //    peak Z26 = 167,772,160; fission fragments (Z36-80, ~200-313) and the decay chain (U 64 -> Pb) follow
        //    the #322 rescale; everything made by neutron capture is worth more than its seed (tier value:
        //    slow x1.12, fast x1.6 per step); Np/Pu sit just below uranium (Pu is harvested);
        //    post-iron synthesis climbs from Americium (Z95) to Oganesson = the global max).
        //    See docs/agents/elements-and-isotopes.md. Values = nucYield(Z). ──────────────

        [Test] public void T2_Hydrogen_SellValue()    => AssertSell("hydrogen",   12.5f);
        // 40 since assembled helium takes 20 s (owner tuning 2026-12-02): inputs 35 + 0.25 e/s x 20 s.
        [Test] public void T2_Helium4_SellValue()     => AssertSell("helium_4",   40f);     // #270: pays more per proton than Hydrogen
        [Test] public void T2_Lithium_SellValue()     => AssertSell("lithium",    468f);
        [Test] public void T2_Beryllium_SellValue()   => AssertSell("beryllium",  705f);
        [Test] public void T2_Boron_SellValue()       => AssertSell("boron",      728f);
        [Test] public void T2_Carbon_SellValue()      => AssertSell("carbon",     400f);
        [Test] public void T2_Nitrogen_SellValue()    => AssertSell("nitrogen",   561f);
        [Test] public void T2_Oxygen_SellValue()      => AssertSell("oxygen",     614f);
        [Test] public void T2_Silicon_SellValue()     => AssertSell("silicon",    1620f);
        [Test] public void T2_Aluminum_SellValue()    => AssertSell("aluminum",   1620f);
        [Test] public void T2_Iron_SellValue()        => AssertSell("iron",       279000f);   // natural peak
        [Test] public void T2_Cobalt_SellValue()      => AssertSell("cobalt",     63500f);   // first capture step up from iron
        [Test] public void T2_Nickel_SellValue()      => AssertSell("nickel",     54600f);
        [Test] public void T2_Copper_SellValue()      => AssertSell("copper",     46300f);
        [Test] public void T2_Zinc_SellValue()        => AssertSell("zinc",       38300f);
        [Test] public void T2_Technetium_SellValue()  => AssertSell("technetium", 52800f);
        [Test] public void T2_Silver_SellValue()      => AssertSell("silver",     35800f);
        [Test] public void T2_Tungsten_SellValue()    => AssertSell("tungsten",   22700f);
        [Test] public void T2_Platinum_SellValue()    => AssertSell("platinum",   12000f);
        [Test] public void T2_Gold_SellValue()        => AssertSell("gold",       9330f);
        [Test] public void T2_Uranium_SellValue()     => AssertSell("uranium",    2310f);          // cheap fission floor
        [Test] public void T2_Plutonium_SellValue()   => AssertSell("plutonium",  2400000f);          // bred in the Fission Reactor (the Plutonium Vein is retired)
        [Test] public void T2_Americium_SellValue()   => AssertSell("americium",  1390000f);   // first post-iron synthetic
        [Test] public void T2_Oganesson_SellValue()   => AssertSell("oganesson",  181000000f); // global max

        // ── Tier 2 — Isotopes (base = round(nucYield(Z) × isotopeSellMultiplier)) ──────

        // Deuterium sits below half a Helium (0.8x) so fusing two of them is worth more than selling them.
        [Test] public void T2_Deuterium_SellValue()   => AssertSell("deuterium",    10f);
        [Test] public void T2_Uranium235_SellValue()  => AssertSell("uranium_235",  3420f);

        // ── Tier 2 — Decay particles ─────────────────────────────────────────

        [Test] public void T2_AlphaParticle_SellValue() => AssertSell("alpha_particle", 10f);   // a bare Helium nucleus
        [Test] public void T2_BetaParticle_SellValue()  => AssertSell("beta_particle",  2f);    // an electron

        // ── Tier 2 — Fusion particles (escape the reactor; paid as entropy per craft) ─────

        [Test] public void T2_Neutrino_SellValue()      => AssertSell("neutrino",     3f);
        [Test] public void T2_GammaPhoton_SellValue()   => AssertSell("gamma_photon", 5f);

        // ── Tier 3 — Molecular ───────────────────────────────────────────────

        [Test] public void T3_Water_SellValue()                 => AssertSell("water",            445f);
        [Test] public void T3_Methane_SellValue()               => AssertSell("methane",          1320f);
        [Test] public void T3_Ammonia_SellValue()               => AssertSell("ammonia",          1580f);
        [Test] public void T3_Silica_SellValue()                => AssertSell("silica",           3000000f);
        [Test] public void T3_IronOxide_SellValue()             => AssertSell("iron_oxide",       16100000f);

        // First Chemistry: CO2 and methane share a craft time, so their values differ only by their inputs
        // (CH4 = C + 2 H2 is a little dearer than CO2 = C + O2). Ammonia unlocks after both (Nitrogen Fixation)
        // and is worth more per unit, as nitrogen is worth more than carbon in Physics (2026-11-27).
        [Test]
        public void FirstChemistry_LaterMoleculeIsWorthMore()
        {
            float co2 = Sell("carbon_dioxide"), ch4 = Sell("methane"), nh3 = Sell("ammonia");
            Assert.Less(co2, ch4, "CO2 < methane (cheaper inputs, same craft time)");
            Assert.Less(ch4, nh3, "methane < ammonia (ammonia unlocks later)");
            Assert.Less(ch4 / co2, 1.25f, "CO2 and methane stay close in value");
            Assert.Less(Sell("carbon"), Sell("nitrogen"), "Physics agrees: nitrogen is worth more than carbon");
        }

        // ── Tier 3 — Chemistry compounds (C1 P4a, C2-C3 P4b). First-pass values, re-tier in Phase 6. ──

        [Test] public void T3_CarbonDioxide_SellValue()   => AssertSell("carbon_dioxide",    1180f);
        [Test] public void T3_SulfuricAcid_SellValue()    => AssertSell("sulfuric_acid",     4810f);
        [Test] public void T3_NitricAcid_SellValue()      => AssertSell("nitric_acid",       3550f);
        [Test] public void T3_Ethane_SellValue()          => AssertSell("ethane",            6970f);
        [Test] public void T3_Ethanol_SellValue()         => AssertSell("ethanol",           7810f);

        // ── Tier 3 — Biology B1 biomolecules. First-pass values, re-tier in Phase 6. ──

        [Test] public void T3_Protein_SellValue()       => AssertSell("protein",       477000f);
        [Test] public void T3_Carbohydrate_SellValue()  => AssertSell("carbohydrate",  152000f);
        [Test] public void T3_LipidMembrane_SellValue() => AssertSell("lipid_membrane", 1070000f);
        [Test] public void T3_NucleicAcid_SellValue()   => AssertSell("nucleic_acid",  678000f);

        // ── Tier 3 — Biology B2-B4 (cells -> organs -> ecosystems). First-pass, re-tier in Phase 6. ──

        [Test] public void T3_Ribosome_SellValue()        => AssertSell("ribosome",         1850000f);
        [Test] public void T3_Mitochondria_SellValue()    => AssertSell("mitochondria",     7060000f);
        [Test] public void T3_CellMembrane_SellValue()    => AssertSell("cell_membrane",    3100000f);
        [Test] public void T3_ProkaryoticCell_SellValue() => AssertSell("prokaryotic_cell", 6390000f);
        [Test] public void T3_EukaryoticCell_SellValue()  => AssertSell("eukaryotic_cell",  14900000f);
        [Test] public void T3_Tissue_SellValue()          => AssertSell("tissue",           34700000f);
        [Test] public void T3_Organ_SellValue()           => AssertSell("organ",            80900000f);
        [Test] public void T3_Organism_SellValue()        => AssertSell("organism",         180000000f);
        [Test] public void T3_Ecosystem_SellValue()       => AssertSell("ecosystem",        1030000000f);
        [Test] public void T3_Fish_SellValue() => AssertSell("fish",        199000000f);
        [Test] public void T3_Amphibian_SellValue() => AssertSell("amphibian",        221000000f);
        [Test] public void T3_Reptile_SellValue() => AssertSell("reptile",        246000000f);
        [Test] public void T3_Mammal_SellValue() => AssertSell("mammal",        276000000f);
        [Test] public void T3_EarlyHumans_SellValue() => AssertSell("early_humans",        1450000000f);

        // ── Tier 4 — Materials ───────────────────────────────────────────────

        [Test] public void T4_Steel_SellValue()             => AssertSell("steel",              82900000f);
        [Test] public void T4_CarbonFiber_SellValue()       => AssertSell("carbon_fiber",       140000000f);
        [Test] public void T4_TitaniumAlloy_SellValue()     => AssertSell("titanium_alloy",     177000000f);
        [Test] public void T4_SemiconductorWafer_SellValue() => AssertSell("semiconductor_wafer", 203000000f);
        [Test] public void T4_Aerogel_SellValue()           => AssertSell("aerogel",            241000000f);
        [Test] public void T4_Superconductor_SellValue()    => AssertSell("superconductor",     581000000f);
        [Test] public void T4_Metamaterial_SellValue()      => AssertSell("metamaterial",       2690000000f);

        // ── Tier 5 — Components ──────────────────────────────────────────────

        [Test] public void T5_QuantumProcessor_SellValue()        => AssertSell("quantum_processor",       8190000000f);
        [Test] public void T5_PlasmaContainmentRing_SellValue()   => AssertSell("plasma_containment_ring", 5970000000f);
        [Test] public void T5_AntimatterCell_SellValue()          => AssertSell("antimatter_cell",         13700000000f);
        [Test] public void T5_DysonNode_SellValue()               => AssertSell("dyson_node",              94400000000f);
        [Test] public void T5_OrbitalFrame_SellValue()            => AssertSell("orbital_frame",           7870000000f);
        [Test] public void T5_GravitonLens_SellValue()            => AssertSell("graviton_lens",           33600000000f);

        // ── Helper ───────────────────────────────────────────────────────────

        private float Sell(string id)
        {
            foreach (var so in _items)
                if (so.id == id) return so.baseSellValue;
            Assert.Fail($"ItemSO with id '{id}' not found in Resources/Items/");
            return 0f;
        }

        private void AssertSell(string id, float expected)
        {
            ItemSO item = null;
            foreach (var so in _items)
            {
                if (so.id == id) { item = so; break; }
            }

            Assert.IsNotNull(item, $"ItemSO with id '{id}' not found in Resources/Items/");

            // Use relative tolerance of 0.01% to handle float imprecision on large values
            float tolerance = Mathf.Max(0.5f, Mathf.Abs(expected) * 0.0001f);
            Assert.AreEqual(expected, item.baseSellValue, tolerance,
                $"Item '{id}' baseSellValue mismatch — expected {expected}, got {item.baseSellValue}. " +
                "Re-run 'MobileIdleBuilder > Import Game Data' if game_data.json was changed.");
        }
    }
}
