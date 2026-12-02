"""Upgrade-gated walls (P6, owner 2026-12-02): a wall's research needs prestige shop levels.

The run simulation (scripts/prestige_plan.py) showed that past Silicon a player gains nothing by prestiging: one run
from Silicon to ATP (~60 active h) beats the planned prestiges (~174 h), because a prestige replays the run and the
shop adds a few percent. So each wall's research now needs the shop levels the Item Timeline lists as what "breaks"
it (docs/balance/item-timeline-plan.json walls); the player prestiges at the wall until they can buy them
(ResearchService.CanPurchase, WallGate). Shop levels survive prestige, so a gate stays open once passed.

Only the walls the simulation covers (Physics past Silicon and Chemistry, Titanium to ATP) are gated. Oxygen,
Sodium and Silicon keep r1's tuned economic walls; Biology, Metallurgy and Engineering wait for their full test.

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
GATES = {
    "explosive_burning":    ("titanium",        [("research_overdrive", 2), ("entropy_echo", 1)]),   # RO 3, Echo 1
    "prebiotic_nitrogen":   ("hydrogen_cyanide", [("spring_pressure", 2)]),                         # 2
    "radioactive_isotopes": ("lead",            [("fission_yield", 2)]),                            # 2
    "phosphorus_chemistry": ("phosphoric_acid", [("catalysis", 2)]),                                # 3
    "spallation_11":        ("copper",          [("neutron_economy", 2), ("quantum_yield", 3)]),    # NE 3, QY 5
    "fatty_acids":          ("palmitic_acid",   [("catalysis", 3), ("spring_pressure", 3)]),        # Cat 5, SP 4
    "iron_convergence":     ("iron",            [("fission_yield", 3), ("neutron_economy", 3)]),    # FY 5, NE 5
    "energy_currency":      ("atp",             [("catalysis", 5)]),                                # 7
}


# With the gate doing the walling, a wall's research no longer has to be the barrier: these were single grinds far
# over the 60 min gap target in the gated run plan (prestige_plan.py --report). Each is priced for a ~45-50 min gap
# at the run that first reaches it, still above its prerequisites and in the same place in its block.
REPRICE = {
    "energy_currency": 74_500_000,    # was 884M: a 534 min grind (ATP)
    "spallation_11":   25_500_000,    # was 70.8M: 125 min (Copper)
    "decay_branches":   4_540_000,    # was 6.27M: 69 min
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
