"""Upgrade-gated walls (P6, owner 2026-12-02): a wall's research needs prestige shop levels.

The run simulation (scripts/prestige_plan.py) showed that past Silicon a player gains nothing by prestiging: one run
from Silicon to ATP (~60 active h) beats the planned prestiges (~174 h), because a prestige replays the run and the
shop adds a few percent. So each wall's research now needs the shop levels the Item Timeline lists as what "breaks"
it (docs/balance/item-timeline-plan.json walls); the player prestiges at the wall until they can buy them
(ResearchService.CanPurchase, WallGate). Shop levels survive prestige, so a gate stays open once passed.

Gated: every wall from Hydrogen Cyanide to the Dyson Node (Titanium until 2026-12-05) (Physics past Silicon, Chemistry, then Biology and
Engineering since P6 F). Oxygen, Sodium and Silicon keep r1's tuned economic walls. The later worlds' levels
come from the run simulation, not a hand playtest yet (the owner's later-stage test).

    python scripts/wall_gates.py           # write required_upgrades into game_data.json
    python scripts/wall_gates.py --check   # exit 1 unless game_data.json has exactly these gates
"""
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from gamedata_edit import GameData  # noqa: E402

# Wall research id -> (wall item, [(upgrade id, level)]). The Item Timeline walls table ("breaks") at 0.6x its
# levels, rounded up: the full levels took 42 runs and ~48 days to ATP at today's prestige currency (~156-282 a run),
# 0.6x takes ~24 runs and ~29 days, near the timeline's day 30, without raising prestige_currency_scale (which would
# shift r1's tuned Physics runs). Item Timeline levels in comments.
# P6 round 2 (2026-12-11, scripts/retier_sim.py scenario S3): gate depth moved between worlds to follow the item
# timeline (whole game on the crew sim): Chemistry levels x0.5, Biology x1.5, Engineering x1.4, rounded up; Physics as
# before. Deeper gates add days through repeat runs without longer grinds. Levels before round 2 in the comments.
GATES = {
    # Titanium (explosive_burning, RO 2 + Echo 1) dropped 2026-12-05 (owner): since the Physics lattice it comes after
    # the descent, in the same run as Iron, and its levels are owned from run 11, so it no longer walled anything.
    "prebiotic_nitrogen":   ("hydrogen_cyanide", [("spring_pressure", 1)]),                         # 2
    "radioactive_isotopes": ("lead",            [("fission_yield", 2)]),                            # 2
    "phosphorus_chemistry": ("phosphoric_acid", [("catalysis", 1)]),                                # 3
    "spallation_11":        ("copper",          [("neutron_economy", 2), ("quantum_yield", 3)]),    # NE 3, QY 5
    "fatty_acids":          ("palmitic_acid",   [("catalysis", 2), ("spring_pressure", 2)]),        # Cat 5, SP 4
    "iron_convergence":     ("iron",            [("fission_yield", 3), ("neutron_economy", 3)]),    # FY 5, NE 5
    "energy_currency":      ("atp",             [("catalysis", 3)]),                                # 7
    # P6 F (2026-12-02): the later worlds, at 0.6x too. Ecosystem's Echo 3 (2,600 cumulative) held the plan at the
    # wall for 10 runs, so it needs Echo 2. Dyson Node's "every track near max" became Precision 5. Furnace Heat and
    # Precision are shop tier 5, which opens at Ecosystems: every wall that needs them comes after it.
    # Biology spread (g20, owner 2026-12-17): one small gate a node instead of Growth Media 3 at the first cell and
    # Growth Media 6 + Echo 3 at Ecosystems, which held the plan for 8.6 and 23.8 days (scripts/content_runway.py).
    "cell_biology":         ("prokaryotic_cell", [("growth_media", 1)]),
    "bio_endosymbiosis":    ("eukaryotic_cell", [("growth_media", 2)]),
    "multicellular_life":   ("tissue",          [("growth_media", 3)]),
    "bio_animals":          ("animals",         [("assembly_line", 5)]),
    "bio_land_animals":     ("land animals",    [("quantum_yield", 4)]),
    "bio_mammals":          ("mammals",         [("memory_resonance", 6)]),
    "ecosystems":           ("ecosystem",       [("growth_media", 4), ("entropy_echo", 1)]),
    "bio_early_humans":     ("early_humans",    [("growth_media", 5)]),
    # Engineering spread (owner 2026-12-17): one level a stage. Metamaterials held the plan for 22.5 days when it was the
    # only gate between Light Alloys and Gravitics; the levels asked for in total barely change.
    "light_alloys":         ("titanium_alloy",  [("furnace_heat", 3)]),
    "semiconductors":       ("semiconductor_wafer", [("furnace_heat", 4)]),
    "superconductors":      ("superconductor",  [("furnace_heat", 5), ("precision", 1)]),
    "metamaterials":        ("metamaterial",    [("furnace_heat", 6), ("precision", 2)]),
    "containment":          ("plasma_containment_ring", [("precision", 3)]),
    "structures":           ("orbital_frame",   [("precision", 4)]),
    "antimatter":           ("antimatter_cell", [("precision", 5)]),
    "gravitics":            ("graviton_lens",   [("precision", 6)]),
    "dyson_engineering":    ("dyson_node",      [("precision", 7)]),                                # "near max"
}


# With the gate doing the walling, a wall's research no longer has to be the barrier: these were single grinds far
# over the 60 min gap target in the gated run plan (prestige_plan.py --report). Each is priced for a ~45-50 min gap
# at the run that first reaches it, still above its prerequisites and in the same place in its block.
REPRICE = {
    # P6 round 2 (2026-12-11): the research that set a run's longest grind past 60 min in the whole-game sim
    # (scripts/retier_sim.py fit_gaps, scenario S3), priced toward ~50 min and kept >= every prerequisite.
    "deuterium_extraction":      324_000,    # was 370K (66 min); cno_cycle x1.05 (PhysicsLatticeL2Tests)
    "fusion_ii":                 331_000,    # was 1.01M (105 min, Sodium)
    "mid_elements":              386_000,    # was 1.48M (112 min, Silicon)
    "fusion_iii":              1_210_000,    # was 1.48M
    "spallation_9":            75_000_000,    # woven: beside the first Biology research (was 9.3M)
    "spallation_10":           200_000_000,    # woven: beside the first cells (was 9.35M)
    "fatty_acids":            20_000_000,    # was 35.6M, then 23.3M
    "iron_convergence":       17_000_000_000,    # WOVEN, the last one (was 56.2M)
    "energy_currency": 46_000_000,    # was 53.1M (66 min once the late salts and Photosynthesis moved after it)
    "spallation_11":   2_000_000_000,  # WOVEN from here on (was 16.5M)
    "decay_branches":   2_180_000,  # round 2 (S3 gap fit)    # was 6.27M: 69 min; 4.54M until the Physics lattice (2026-12-05) moved the
                                      # descent before Explosive Burning (scripts/physics_lattice.py rescaled it)
    # P6 F: past ATP every node whose grind in the first run that reaches it passed 55 min, priced for ~50 min and
    # iterated with the gated run plan until it settled (prices move net worth, so prestige currency). Never below a
    # prerequisite (base_metals stays at ore_prospecting's price, a 68 min gap). Deep Physics is left alone: optional.
    "biology_lab":           10_050_000,  # woven: opens while Chemistry still has research left (was 95.4M)
    "cell_biology":          195_000_000,    # was 1.09B
    "bio_endosymbiosis":     195_000_000,    # these two were multicellular_life, 500M (c4)
    "multicellular_life":    305_000_000,
    "bio_animals":           1_100_000_000,    # WOVEN (was 305M)
    "bio_land_animals":      1_400_000_000,
    "bio_mammals":           1_600_000_000,
    "ecosystems":            2_600_000_000,
    "bio_early_humans":      9_000_000_000,
    "explosive_burning":   2_200_000_000,    # WOVEN (was 40.7M)
    "silicon_burning":     2_400_000_000,    # WOVEN (was 42.8M)
    "lime_cycle":            700_000_000,    # WOVEN (was 4.48M)
    "acids_and_bases":       750_000_000,    # WOVEN (was 4.73M)
    "photosynthesis":      1_500_000_000,    # WOVEN (was 10M)
    "bio_proteins":           36_000_000,    # these four were 1M and 14M under a 95.4M lab
    "bio_glycoproteins":      36_000_000,
    "bio_membranes":          37_000_000,
    "bio_nucleic_acids":      37_000_000,
    "fission_i":          17_500_000_000,    # Deep Physics, after Iron: never below its prerequisite (was 3.77B)
    "transuranic_elements": 18_000_000_000,  # (was 5.76B)
    "ore_prospecting":     5_830_000_000,    # was 12.9B
    "base_metals":         5_830_000_000,    # was 14.6B
    "roasting":            5_830_000_000,    # was 14.6B
    "steelmaking":         6_170_000_000,    # was 14.6B
    "electrolysis":        6_170_000_000,    # was 31.2B
    "light_alloys":       10_400_000_000,    # was 70.7B
    "semiconductors":     26_000_000_000,    # was 70.7B
    "superconductors":    28_100_000_000,    # was 70.7B
    "metamaterials":      36_600_000_000,    # was 709B
    "circuitry":          97_300_000_000,    # was 637B
    "containment":        97_300_000_000,    # was 637B
    "structures":        133_000_000_000,    # was 637B
    "antimatter":        137_000_000_000,    # was 637B
    "gravitics":         183_000_000_000,    # was 4.74T
    "dyson_engineering": 418_000_000_000,    # was 4.74T
}


# Woven worlds (owner 2026-12-17): inside one run every world keeps unlocking things, and Iron, the last Physics research,
# lands about when Engineering finishes (before, Physics, Chemistry, Biology and Engineering ran one after another).
# Physics, Chemistry and Biology share entropy, so price alone weaves them. Engineering is paid in money, so each stage
# below also needs an item one of the other worlds makes, delivered there, every run (research[].world_deliveries,
# ResearchDeliveries.WorldDone). stage -> (item, quantity, the research that unlocks the item).
WORLD_ITEMS = {
    "electrolysis":      ("copper", 10, "spallation_11"),
    "light_alloys":      ("titanium", 10, "explosive_burning"),
    "semiconductors":    ("hydrochloric_acid", 10, "acids_and_bases"),
    "superconductors":   ("reptile", 1, "bio_land_animals"),
    "metamaterials":     ("chromium", 10, "silicon_burning"),
    "circuitry":         ("mammal", 1, "bio_mammals"),
    "containment":       ("ecosystem", 1, "ecosystems"),
    "antimatter":        ("early_humans", 1, "bio_early_humans"),
    "dyson_engineering": ("iron", 10, "iron_convergence"),
}
# The research bought with entropy while Engineering runs, in the order its stages ask for it. OPENING is
# what a player buys before Engineering opens the first time: the Path to Engineering ends on Mammals.
WOVEN = ["spallation_11", "bio_animals", "explosive_burning", "lime_cycle", "acids_and_bases", "bio_land_animals",
         "silicon_burning", "bio_mammals", "photosynthesis", "ecosystems", "bio_early_humans", "iron_convergence"]
OPENING = ["lime_cycle", "acids_and_bases", "bio_animals", "bio_land_animals", "photosynthesis", "bio_mammals"]
# Curve position of research woven into an earlier world's stretch (progression_curve.analyse orders by block).
ORDER_BLOCK = {"spallation_9": "bio_cells", "spallation_10": "bio_multicellular"}


def curve_key(rid, block, cost, block_order):
    """Sort key of the pacing curve: block, then price; WOVEN research sits between Biology and Engineering."""
    if rid in WOVEN:
        order = OPENING + [w for w in WOVEN if w not in OPENING]
        return block_order.get("bio_ecosystems", 0) + 0.5, order.index(rid)
    return block_order.get(ORDER_BLOCK.get(rid, block), 0), cost


def wanted_items(rid):
    it = WORLD_ITEMS.get(rid)
    return [{"item": it[0], "quantity": it[1]}] if it else []


def wanted(rid):
    gate = GATES.get(rid)
    return [{"upgrade": u, "level": lv} for u, lv in gate[1]] if gate else []


def main():
    g = GameData()
    d = json.loads(g.text)
    research = {r["id"]: r for r in d["research"]}
    missing = [rid for rid in GATES if rid not in research]
    if missing:
        raise SystemExit(f"wall research not found: {missing}")
    diffs = [r["id"] for r in d["research"] if (r.get("required_upgrades") or []) != wanted(r["id"])]
    for rid in diffs:
        print(f"  {rid:22} {research[rid].get('required_upgrades') or []} -> {wanted(rid)}")
    prices = [rid for rid, c in REPRICE.items() if research[rid]["cost_base_currency"] != c]
    for rid in prices:
        print(f"  {rid:22} cost {research[rid]['cost_base_currency']:,} -> {REPRICE[rid]:,}")
    items = [r["id"] for r in d["research"] if (r.get("world_deliveries") or []) != wanted_items(r["id"])]
    for rid in items:
        print(f"  {rid:22} world items {research[rid].get('world_deliveries') or []} -> {wanted_items(rid)}")
    for rid, (item, _, source) in WORLD_ITEMS.items():
        if item not in research[source]["unlocks_items"] or source not in WOVEN:
            raise SystemExit(f"{rid}: {item} is not unlocked by {source}, or {source} is not WOVEN")
    if "--check" in sys.argv:
        sys.exit(1 if diffs or prices or items else 0)
    for rid in diffs:
        g.update("research", rid, required_upgrades=wanted(rid))
    for rid in prices:
        g.update("research", rid, cost_base_currency=REPRICE[rid])
    for rid in items:
        g.update("research", rid, world_deliveries=wanted_items(rid))
    g.save()
    print(f"{len(diffs)} wall gates written, {len(prices)} research repriced, {len(items)} world items")


if __name__ == "__main__":
    main()
