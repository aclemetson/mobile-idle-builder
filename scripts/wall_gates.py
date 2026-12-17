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
    "light_alloys":         ("titanium_alloy",  [("furnace_heat", 3)]),                             # FH 3
    "metamaterials":        ("metamaterial",    [("furnace_heat", 6), ("precision", 2)]),           # FH 6, Pr 1
    "gravitics":            ("graviton_lens",   [("precision", 5)]),                                # Pr 4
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
    "spallation_9":            9_300_000,    # was 16.8M; below spallation_10 (the fit's 10.0M would not be)
    "spallation_10":           9_350_000,    # was 17.7M
    "fatty_acids":            23_300_000,    # was 35.6M
    "iron_convergence":       56_200_000,    # was 70.8M
    "energy_currency": 53_100_000,  # round 2 (S3 gap fit)    # was 884M: a 534 min grind (ATP)
    "spallation_11":   16_500_000,  # round 2 (S3 gap fit)    # was 70.8M: 125 min (Copper)
    "decay_branches":   2_180_000,  # round 2 (S3 gap fit)    # was 6.27M: 69 min; 4.54M until the Physics lattice (2026-12-05) moved the
                                      # descent before Explosive Burning (scripts/physics_lattice.py rescaled it)
    # P6 F: past ATP every node whose grind in the first run that reaches it passed 55 min, priced for ~50 min and
    # iterated with the gated run plan until it settled (prices move net worth, so prestige currency). Never below a
    # prerequisite (base_metals stays at ore_prospecting's price, a 68 min gap). Deep Physics is left alone: optional.
    "biology_lab":           95_400_000,  # round 2 (S3 gap fit)    # was 167M: 30M moved to the bio_* nodes after it (c4)
    "cell_biology":          195_000_000,    # was 1.09B
    "bio_endosymbiosis":     195_000_000,    # these two were multicellular_life, 500M (c4)
    "multicellular_life":    305_000_000,
    "bio_animals":           305_000_000,    # these five were ecosystems, 1.87B (c4)
    "bio_land_animals":      330_000_000,
    "bio_mammals":           360_000_000,
    "ecosystems":            400_000_000,
    "bio_early_humans":      475_000_000,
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
    if "--check" in sys.argv:
        sys.exit(1 if diffs or prices else 0)
    for rid in diffs:
        g.update("research", rid, required_upgrades=wanted(rid))
    for rid in prices:
        g.update("research", rid, cost_base_currency=REPRICE[rid])
    g.save()
    print(f"{len(diffs)} wall gates written, {len(prices)} research repriced")


if __name__ == "__main__":
    main()
