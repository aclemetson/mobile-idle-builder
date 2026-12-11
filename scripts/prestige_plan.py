"""Build docs/balance/prestige-pacing.xlsx: a prestige pacing plan for Physics and Chemistry (to ATP).

The .xlsx is local output (not in the repo); the .html page is the shared copy.

Reads the research curve the game is balanced on (scripts/progression_curve.py: unlock order,
cost, best earning rate before each node) plus timers from
Assets/Data/game_data.json, then writes a workbook whose plan is driven by live formulas:
edit the yellow input cells in Excel and every run recalculates.

    python scripts/prestige_plan.py            # writes docs/balance/prestige-pacing.xlsx and .html
    python scripts/prestige_plan.py --snapshots  # only the dev console's prestige snapshot data (also written above)

The .html is the same model as an interactive page (scripts/prestige_plan_template.html) that opens from
disk or publishes as a Claude artifact; edits there stay in the viewer's browser.

Re-run after a rebalance (research costs or rates changed). It overwrites the workbook, so copy
any plan edits you want to keep into PLAN below first.
"""
import datetime
from pathlib import Path
import json
import os
import subprocess
import sys

from openpyxl import Workbook
from openpyxl.comments import Comment
from openpyxl.utils import get_column_letter
from openpyxl.styles import Alignment, Border, Font, PatternFill, Side
from openpyxl.workbook.defined_name import DefinedName
from openpyxl.worksheet.datavalidation import DataValidation

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "docs", "balance", "prestige-pacing.xlsx")
OUT_HTML = os.path.join(ROOT, "docs", "balance", "prestige-pacing.html")
TEMPLATE = os.path.join(ROOT, "scripts", "prestige_plan_template.html")
SHORT = {"memory_resonance": "Mem Res", "research_overdrive": "Overdrive", "assembly_line": "Assembly",
         "quantum_yield": "Quantum Y", "entropy_echo": "Echo", "entropy_headstart": "Headstart",
         "idle_time_cap": "Idle cap", "idle_collection_rate": "Idle rate", "ignition_drive": "Ignition",
         "fission_yield": "Fission Y", "neutron_economy": "Neutron E", "spring_pressure": "Spring P",
         "catalysis": "Catalysis", "growth_media": "Growth M", "furnace_heat": "Furnace H",
         "precision": "Precision"}
# Research blocks the plan covers (P6, 2026-12-02): every world from Ignition to Dyson Engineering (the Megastructure's
# research). Ascension is not modelled.
PHYSICS_BLOCKS = ("ignition", "foundations", "first_fusion", "stellar_forge", "deep_burning", "actinide_descent",
                  "metal_descent", "iron_age")
CHEMISTRY_BLOCKS = ("chemistry_entry", "chem_small_molecules", "chem_organics", "chem_sulfur_phosphorus",
                    "chem_building_blocks", "chem_molecules_of_life")
LATER_BLOCKS = ("bio_biomolecules", "bio_cells", "deep_physics", "bio_multicellular", "bio_ecosystems",
                "metallurgy_ores", "metallurgy_alloys", "metallurgy_advanced",
                "engineering_components", "engineering_systems", "engineering_megastructure")
PLAN_BLOCKS = PHYSICS_BLOCKS + CHEMISTRY_BLOCKS + LATER_BLOCKS
# Deep Physics (fission_i .. island_of_stability) is an optional side branch: no later research needs it and none of
# its elements feed a later recipe. Left out by default (a straight block-order run would force its ~105 h Island of
# Stability grind into every Biology-era run); `--deep` puts it back to see what its oganesson income does.
DEEP_PHYSICS = "--deep" in sys.argv

# ── Default plan (one row per run). Levels are TOTAL owned at the start of the run. ─────────
# target, MR, RO, AL, QY, Echo, Headstart, IdleCap, IdleRate, Ignition, Fission Y, Neutron E, Spring P, Catalysis,
# extra income mult (1.0 everywhere: managers retired in C1, 2026-12; the column stays as a spare lever)
# The first three Physics walls of the Item Timeline (docs r1 proposal, "Prestige by tier"): a run prestiges after
# the last research it can afford before the wall item's research. Oxygen (cno_cycle) runs 1-3, Sodium (fusion_ii)
# runs 4-6, Silicon (mid_elements, Chemistry opens) runs 7-9. Shop tier 2 (Quantum Yield, Overdrive) opens at the
# Oxygen wall, so nothing from it is owned before run 2. Levels fit each run's ✦ (Plan col Z all OK).
# Runs 10-24 (P6 C, 2026-12-02): upgrade-gated walls (scripts/wall_gates.py). A wall's research needs prestige shop
# levels, so a run prestiges just before the wall until the levels are bought, then runs on to the next wall:
# Titanium (explosive_burning: Overdrive 2, Echo 1), HCN (prebiotic_nitrogen: Spring 2), Lead (radioactive_isotopes:
# Fission 2), Phosphoric Acid (phosphorus_chemistry: Catalysis 2), Copper (spallation_11: Neutron 2, Quantum Y 3),
# Palmitic Acid (fatty_acids: Catalysis 3, Spring 3), Iron (iron_convergence: Fission 3, Neutron 3), ATP
# (energy_currency: Catalysis 5). Gate levels first, the rest on the best active-hour cut per ✦ (idle tracks held),
# no manager boost (retired in C1: the pre-C1 plan assumed 1.2-2.0x). Planned by a gate-aware greedy pass; every run's Gate column is OK.
# Runs 25-42 (P6 F, 2026-12-02): past ATP the walls are upgrade-gated too (scripts/wall_gates.py) and their long
# grinds repriced; same gate-aware greedy pass, plus the delivery stages capping how far a run may go (Engineering
# needs 4 runs that reached Biology). Furnace Heat / Precision (tier 5) once a run reached Ecosystems. Deep
# Physics, an optional branch, is left out (DEEP_PHYSICS).
PLAN = [
    ("light_elements",               0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1.0),   # tutorial + first wall (Oxygen): ~103 ✦
    ("light_elements",               0, 0, 0, 0, 0, 1, 2, 0, 4, 0, 0, 0, 0, 0, 0, 0, 1.0),   # the hook: Ignition Drive maxed (75 ✦)
    ("light_elements",               1, 0, 1, 0, 0, 2, 3, 0, 4, 0, 0, 0, 0, 0, 0, 0, 1.0),
    ("cno_cycle",                    2, 1, 2, 0, 0, 2, 4, 0, 4, 0, 0, 0, 0, 0, 0, 0, 1.0),   # Oxygen broken; Sodium wall
    ("cno_cycle",                    2, 1, 2, 1, 0, 3, 5, 0, 4, 0, 0, 0, 0, 0, 0, 0, 1.0),
    ("cno_cycle",                    3, 2, 3, 1, 0, 3, 6, 0, 4, 0, 0, 0, 0, 0, 0, 0, 1.0),
    ("fusion_ii",                    3, 2, 3, 2, 0, 3, 7, 0, 4, 0, 0, 0, 0, 0, 0, 0, 1.0),   # Sodium broken; Silicon wall
    ("fusion_ii",                    3, 2, 4, 2, 0, 3, 7, 0, 4, 0, 0, 0, 0, 0, 0, 0, 1.0),
    ("fusion_ii",                    4, 2, 4, 2, 0, 3, 7, 0, 4, 0, 0, 0, 0, 0, 0, 0, 1.0),   # then Chemistry opens
    ("fusion_iii",                   4, 2, 4, 2, 0, 3, 7, 0, 4, 0, 0, 0, 0, 0, 0, 0, 1.0),   # Silicon broken; Chemistry opens
    ("methanol_cycle",               4, 2, 4, 2, 1, 3, 7, 0, 4, 1, 0, 0, 0, 0, 0, 0, 1.0),   # no wall; Echo 1 bought; HCN wall
                                                                                                 # (Titanium's gate dropped 2026-12-05:
                                                                                                 # it falls in run 21, with Iron)
    ("heavy_elements",               4, 2, 4, 2, 1, 3, 7, 0, 4, 1, 0, 2, 0, 0, 0, 0, 1.0),   # HCN through; Lead wall
    ("sulfur_chemistry",             4, 2, 4, 2, 1, 3, 7, 0, 4, 2, 0, 2, 0, 0, 0, 0, 1.0),   # Lead through; Phosphoric wall
    ("sulfur_chemistry",             4, 2, 4, 2, 1, 3, 7, 0, 4, 2, 0, 2, 1, 0, 0, 0, 1.0),
    ("spallation_10",                4, 2, 4, 2, 1, 3, 7, 0, 4, 2, 0, 2, 2, 0, 0, 0, 1.0),   # Phosphoric through; Copper wall
                                                                                                 # (QY 3 waits a run since the lattice, 2026-12-05)
    ("spallation_10",                4, 2, 4, 3, 1, 3, 7, 0, 4, 2, 1, 2, 2, 0, 0, 0, 1.0),
    ("photosynthesis",               4, 2, 4, 3, 1, 3, 7, 0, 4, 2, 2, 2, 2, 0, 0, 0, 1.0),   # Copper through; Palmitic wall
                                                                                                 # (Mem Res 5 waits a run since the lattice)
    ("photosynthesis",               5, 2, 4, 3, 1, 3, 7, 0, 4, 2, 2, 3, 2, 0, 0, 0, 1.0),
    ("fatty_acids",                  5, 2, 4, 3, 1, 3, 7, 0, 4, 2, 2, 3, 3, 0, 0, 0, 1.0),   # Palmitic through; Iron wall
    ("fatty_acids",                  5, 2, 4, 3, 1, 3, 7, 0, 4, 3, 2, 3, 3, 0, 0, 0, 1.0),
    ("membranes",                    5, 2, 4, 3, 1, 3, 7, 0, 4, 3, 3, 3, 3, 0, 0, 0, 1.0),   # Iron through; ATP wall
    ("membranes",                    5, 2, 4, 3, 1, 3, 7, 0, 4, 3, 3, 3, 4, 0, 0, 0, 1.0),
    ("membranes",                    5, 2, 4, 3, 1, 3, 7, 0, 4, 3, 3, 3, 4, 0, 0, 0, 1.0),
    ("energy_currency",              5, 2, 4, 3, 1, 3, 7, 0, 4, 3, 3, 3, 5, 0, 0, 0, 1.0),   # ATP: Chemistry done
    ("bio_nucleic_acids",            5, 2, 4, 3, 1, 3, 7, 0, 4, 3, 3, 3, 5, 1, 0, 0, 1.0),   # Bacterium wall (GM 2)
    ("bio_mammals",                  5, 2, 4, 3, 1, 3, 7, 0, 4, 3, 3, 3, 5, 2, 0, 0, 1.0),   # Ecosystem wall (GM 4, Echo 2);
    ("bio_mammals",                  5, 2, 4, 3, 1, 3, 7, 0, 4, 3, 3, 3, 5, 3, 0, 0, 1.0),   # Engineering stages 1-4
    ("bio_mammals",                  5, 2, 4, 3, 1, 3, 7, 0, 4, 3, 3, 3, 5, 3, 0, 0, 1.0),
    ("bio_mammals",                  5, 2, 4, 3, 1, 3, 7, 0, 4, 3, 3, 3, 5, 4, 0, 0, 1.0),
    ("bio_mammals",                  5, 2, 4, 3, 1, 3, 7, 0, 4, 3, 3, 3, 5, 4, 0, 0, 1.0),
    ("electrolysis",                 5, 2, 4, 3, 2, 3, 7, 0, 4, 3, 3, 3, 5, 4, 0, 0, 1.0),   # Titanium Alloy wall (FH 2)
    ("superconductors",              5, 2, 4, 3, 2, 3, 7, 0, 4, 3, 3, 3, 5, 4, 2, 0, 1.0),   # Metamaterial wall (FH 4, Pr 1)
    ("superconductors",              5, 2, 4, 3, 2, 3, 7, 0, 4, 3, 3, 3, 5, 4, 2, 1, 1.0),
    ("superconductors",              5, 2, 4, 3, 2, 3, 7, 0, 4, 3, 3, 3, 5, 4, 3, 1, 1.0),
    ("superconductors",              5, 2, 4, 3, 2, 3, 7, 0, 4, 3, 3, 3, 5, 4, 3, 1, 1.0),
    ("antimatter",                   6, 2, 4, 3, 2, 3, 7, 0, 4, 3, 3, 3, 5, 4, 4, 1, 1.0),   # Graviton Lens wall (Pr 3)
    ("antimatter",                   6, 2, 4, 3, 2, 3, 7, 0, 4, 3, 3, 3, 5, 4, 4, 2, 1.0),
    ("gravitics",                    6, 2, 4, 3, 2, 3, 7, 0, 4, 3, 3, 3, 5, 4, 4, 3, 1.0),   # Dyson Node wall (Pr 5)
    ("gravitics",                    6, 2, 4, 3, 2, 3, 7, 0, 4, 3, 3, 3, 5, 4, 4, 3, 1.0),
    ("gravitics",                    6, 2, 4, 3, 2, 3, 7, 0, 4, 3, 3, 3, 5, 4, 4, 4, 1.0),
    ("gravitics",                    6, 2, 4, 3, 2, 3, 7, 0, 4, 3, 3, 3, 5, 4, 4, 4, 1.0),
    ("dyson_engineering",            6, 2, 5, 3, 2, 3, 7, 0, 4, 3, 3, 3, 5, 4, 4, 5, 1.0),   # the Megastructure's research
]
# Assembly Line / Quantum Yield effect per level (PersistentUpgradeService: 0.125 since C1's re-tune, 2026-12-08;
# managers were retired and the first clear went 54 -> 105 days, design target 91: 12.5% brings it to about 93).
SHOP_STEP = 0.125
# Upgrades the plan tracks (column order in Plan). Per-level ✦ costs are read from
# PersistentUpgradeService.All so the plan can't drift from the game (#501).
_UPGRADE_LABELS = [
    ("memory_resonance", "Memory Resonance (-5% research cost)"),
    ("research_overdrive", "Research Overdrive (-5% timer)"),
    ("assembly_line", "Assembly Line (+12.5% craft speed)"),
    ("quantum_yield", "Quantum Yield (+12.5% output)"),
    ("entropy_echo", "Entropy Echo (+5% prestige currency)"),
    ("entropy_headstart", "Entropy Headstart (+250e start)"),
    ("idle_time_cap", "Dormant Resonance (+30 min idle cap)"),
    ("idle_collection_rate", "Idle Efficiency (+5% idle rate)"),
    ("ignition_drive", "Ignition Drive (+25% opening chain speed)"),
    # World tracks (Item Timeline): they speed up only the research a building of that world earns (Research col M).
    ("fission_yield", "Fission Yield (+15% Physics output)"),
    ("neutron_economy", "Neutron Economy (+10% Physics craft speed)"),
    ("spring_pressure", "Spring Pressure (+20% Spring flow, x SpringEff as Chemistry speed)"),
    ("catalysis", "Catalysis (+15% Chemistry craft speed)"),
    ("growth_media", "Growth Media (+15% Biology output)"),
    ("furnace_heat", "Furnace Heat (+15% Engineering craft speed)"),
    ("precision", "Precision (+10% Engineering output)"),
]
# Stage-gated research (required_world past Physics) needs the five "Path to Chemistry" delivery stages, one a run.
# One crew world since C2a (2026-12-08): ore to the Dyson Sphere is world 4, and its two shop tracks stack (Furnace
# Heat x Precision). Code 5 is unused (its columns stay, always 0, so the sheet layout does not move).
WORLD_CODE = {"world_physics": 1, "world_chemistry": 2, "world_biology": 3, "world_engineering": 4}


def _upgrade_costs():
    import re as _re
    src = (Path(__file__).resolve().parent.parent / "Assets" / "Scripts" / "Services"
           / "PersistentUpgradeService.cs").read_text(encoding="utf-8")
    found = {}
    for m in _re.finditer(r'new UpgradeDef\(\s*"(\w+)".*?new\[\]\{([^}]*)\}', src, _re.S):
        found[m.group(1)] = [int(x) for x in m.group(2).split(",") if x.strip()]
    return found


_COSTS = _upgrade_costs()
UPGRADES = [(uid, label, _COSTS[uid]) for uid, label in _UPGRADE_LABELS]

# ── Styles ───────────────────────────────────────────────────────────────────────────────
F = "Arial"
BLUE = Font(name=F, color="0000FF")
GREEN = Font(name=F, color="008000")
BLACK = Font(name=F)
BOLD = Font(name=F, bold=True)
TITLE = Font(name=F, bold=True, size=14)
HDR = Font(name=F, bold=True, color="FFFFFF")
HDR_FILL = PatternFill("solid", fgColor="1F3864")
YELLOW = PatternFill("solid", fgColor="FFFF00")
GREY = PatternFill("solid", fgColor="F2F2F2")
WRAP = Alignment(wrap_text=True, vertical="top")
CENTER = Alignment(horizontal="center", vertical="center", wrap_text=True)
THIN = Border(bottom=Side(style="thin", color="BFBFBF"))


# Research id -> ([best rate per world code 1-5, index 0 unused], Physics best is the opening chain). Filled by
# load_curve. Every world the player reached keeps earning in full while they play another (2026-12-07, 0.6.337),
# so with AllWorlds = 1 a node is paid by the best layout of every world so far, each at its own world track.
WORLD_RATES = {}
CURVE_ROWS = {}   # research id -> its curve row, for speedup()


def speedup(rid):
    """How much faster the all-worlds income earns this node than the one-world model (world tracks at 0, Ignition
    Drive maxed as from run 2): the Reprice lever raises its cost by speedup ** Reprice."""
    row = CURVE_ROWS.get(rid)
    if not row:
        return 1.0
    _, _, cost, rate, _, _, opening, world, _ = row
    wf = {w: 1.0 for w in range(1, 6)}
    one = node_seconds(rid, cost, rate, opening, world, wf, 4, 0)
    allw = node_seconds(rid, cost, rate, opening, world, wf, 4, 1)
    return one / allw if allw > 0 else 1.0


def cost_factor(rid, I):
    """The model-only cost levers on a node: LateCost (flat, 2+ worlds running) x speedup ** Reprice."""
    return (1 + late_node(rid) * (I.get("LateCost", 1.0) - 1)) * speedup(rid) ** I.get("Reprice", 0.0)


def late_node(rid):
    """1 when two or more worlds are earning by this node: the research the all-worlds income speeds up."""
    rates = WORLD_RATES.get(rid, ([0.0] * 6, 0))[0]
    return 1 if sum(1 for r in rates[1:6] if r > 0) >= 2 else 0


def node_seconds(rid, cost, rate, opening, world, wf, ign, all_worlds):
    """Building-seconds to earn one node, before the shared multipliers: cost / (rate x world track x Ignition)."""
    if all_worlds:
        rates, phys_open = WORLD_RATES.get(rid, (None, 0))
        if rates:
            total = sum(rates[w] * wf.get(w, 1.0) * ((1 + 0.25 * ign) if w == 1 and phys_open else 1)
                        for w in range(1, 6))
            if total > 0:
                return cost / total
    return cost / rate / (1 + 0.25 * ign * opening) / wf.get(world, 1.0)


def load_curve():
    """Physics main-track nodes in unlock order: (id, block, cost, best rate before, timer s, memory discount, opening).

    The per-node prestige memory discount was removed from the game on 2026-11-15 (research discounts
    come from upgrades only), so that field is always 0; the columns stay so old plans compare.
    Improvement-track research (#641: optional boosts, reset on prestige) is left out: a run never needs it.
    opening = 1 when the best earner before the node is an opening_chain recipe, so Ignition Drive speeds it up.
    """
    sys.path.insert(0, os.path.join(ROOT, "scripts"))
    import progression_curve
    data = progression_curve.load()
    research = {r["id"]: r for r in data["research"]}
    if not DEEP_PHYSICS:
        # Leave the optional branch out of the curve itself, so its recipes (oganesson) don't set later best rates.
        data = dict(data, research=[r for r in data["research"] if r.get("block") != "deep_physics"])
    order, _, _, _ = progression_curve.analyse(data)
    opening = {r["id"] for r in data["recipes"] if r.get("opening_chain")}
    building_world = {b["id"]: b.get("world") for b in data["buildings"]}
    recipe_world = {r["id"]: building_world.get((r.get("valid_buildings") or [None])[0]) for r in data["recipes"]}
    rows = []
    WORLD_RATES.clear()
    for o in order:
        r = research[o["id"]]
        if r.get("block") not in PLAN_BLOCKS or r.get("track") == "improvement":
            continue
        best = o["best_recipe_before"]
        by_world = o.get("best_by_world_before") or {}
        rates = [0.0] * 6
        for wid, (w_rate, _) in by_world.items():
            code = WORLD_CODE.get(wid, 0)
            if code: rates[code] = float(w_rate)
        phys_best = by_world.get("world_physics", (0, None))[1]
        WORLD_RATES[o["id"]] = (rates, 1 if phys_best in opening else 0)
        rows.append((o["id"], r["block"], float(o["cost"]), float(o["best_rate_before"]),
                     r["duration_seconds"], 0.0, 1 if best in opening else 0,
                     WORLD_CODE.get(recipe_world.get(best), 0),
                     1 if (r.get("world") or "world_physics") != "world_physics" else 0))
    CURVE_ROWS.clear()
    CURVE_ROWS.update({row[0]: row for row in rows})
    return rows, data["game_config"]


def load_gates():
    """Wall gates (P6, scripts/wall_gates.py): research id -> [(upgrade id, level)] the shop must hold to research it."""
    data = json.load(open(os.path.join(ROOT, "Assets", "Data", "game_data.json"), encoding="utf-8"))
    return {r["id"]: [(q["upgrade"], q["level"]) for q in r["required_upgrades"]]
            for r in data["research"] if r.get("required_upgrades")}


def load_stage_gates(curve):
    """Delivery-stage gates past Chemistry (more_world_tasks): [(first # of the world's research, first # of the
    world its stages are delivered in, stages)]. A stage is delivered once a run, so a run can't reach the world's
    research until that many runs (this one included) have reached the delivering world."""
    data = json.load(open(os.path.join(ROOT, "Assets", "Data", "game_data.json"), encoding="utf-8"))
    world_of = {r["id"]: r.get("world") or "world_physics" for r in data["research"]}
    first = {}
    for k, row in enumerate(curve):
        first.setdefault(world_of.get(row[0]), k + 1)
    out = []
    for wt in data.get("more_world_tasks") or []:
        if wt["world"] in first and wt["deliver_in"] in first:
            out.append((first[wt["world"]], first[wt["deliver_in"]], len(wt["stages"])))
    return out


def gate_status(curve, k, levels, gates=None):
    """'LOCKED' when the run's research up to node k crosses a wall whose shop levels it doesn't own, else ''."""
    gates = load_gates() if gates is None else gates
    ids = [u for u, _, _ in UPGRADES]
    for j in range(k):
        for uid, need in gates.get(curve[j][0], []):
            if levels[ids.index(uid)] < need:
                return "LOCKED"
    return ""


def idle_base_hours():
    """GameConfigSO.idleBaseMaxSeconds from the shipped asset, in hours (the model's idle cap base)."""
    import re
    text = open(os.path.join(ROOT, "Assets", "Data", "settings", "game_config.asset"), encoding="utf-8").read()
    return float(re.search(r"^\s*idleBaseMaxSeconds:\s*([0-9.]+)", text, re.M).group(1)) / 3600


def write_html(curve, inputs):
    """Interactive page with the same model as the Plan sheet (see compute() in the template)."""
    data = json.load(open(os.path.join(ROOT, "Assets", "Data", "game_data.json"), encoding="utf-8"))
    names = {r["id"]: r.get("display_name") or r["id"] for r in data["research"]}
    research = []
    gates = load_gates()
    uix = {u: j for j, (u, _, _) in enumerate(UPGRADES)}
    for k, (rid, block, cost, rate, timer, mem, opening, world, gated) in enumerate(curve):
        research.append({"n": k + 1, "id": rid, "name": names.get(rid, rid), "block": block, "cost": cost,
                         "rate": rate, "timer": timer, "prevTimer": curve[k - 1][4] if k else 0, "mem": mem,
                         "open": opening, "world": world, "gated": gated,
                         "wr": WORLD_RATES.get(rid, ([0.0] * 6, 0))[0], "wopen": WORLD_RATES.get(rid, ([0.0] * 6, 0))[1],
                         "late": late_node(rid), "speedup": round(speedup(rid), 4),
                         "needs": [[uix[u], lv] for u, lv in gates.get(rid, [])]})
    page = {
        "generated": datetime.date.today().isoformat(),
        "research": research,
        "upgrades": [{"id": uid, "label": label, "short": SHORT[uid], "costs": costs} for uid, label, costs in UPGRADES],
        "plan": [{"target": t, "levels": list(lv[:-1]), "mgr": lv[-1]} for t, *lv in PLAN],
        "stageGates": [list(g) for g in load_stage_gates(curve)],
        "inputs": [{"label": it[0]} if it[1] is None else
                   {"key": it[0], "label": it[1], "value": it[2], "unit": it[3], "note": it[4]} for it in inputs],
    }
    html = open(TEMPLATE, encoding="utf-8").read().replace("/*DATA*/null", json.dumps(page, ensure_ascii=False))
    with open(OUT_HTML, "w", encoding="utf-8", newline="\n") as f:
        f.write(html)
    print(OUT_HTML)


SNAPSHOTS_CS = os.path.join(ROOT, "Assets", "Scripts", "DevConsole", "PrestigeSnapshotData.g.cs")
# Research that opens a site for good (same table as scripts/block_starts.py SITE_GATES).
SNAPSHOT_SITE_GATES = {"fissile_extraction": "site_actinide_vein"}


def write_snapshots(curve, inputs):
    """Dev console `prestige snapshot <N>` data: the state after N prestiges, at the start of run N+1.

    One entry per run in PLAN: ✦ earned by runs 1..N, how far those runs got (recipes known, sites), the worlds run
    N+1 works in, and the plan's levels and expected hours for run N+1. Written as dev-only C#
    (Assets/Scripts/DevConsole/PrestigeSnapshotData.g.cs) so release builds never carry it.
    """
    rows = simulate(curve, inputs)
    data = json.load(open(os.path.join(ROOT, "Assets", "Data", "game_data.json"), encoding="utf-8"))
    world_of = {r["id"]: r.get("world") or "world_physics" for r in data["research"]}
    ids = [row[0] for row in curve]
    idx = {rid: k + 1 for k, rid in enumerate(ids)}

    def q(x):
        return '"' + x + '"'

    def arr(xs):
        return "new string[] { " + ", ".join(q(x) for x in xs) + " }" if xs else "new string[0]"

    lines = []
    earned, reached = 0, 0
    for n, (target, *lv) in enumerate(PLAN):
        levels = [f"{uid}:{lvl}" for (uid, _, _), lvl in zip(UPGRADES, lv[:-1]) if lvl > 0]
        nxt = rows[n]
        horizon = max(reached, idx[target])
        worlds = []
        for rid in ids[:horizon]:
            w = world_of.get(rid, "world_physics")
            if w != "world_physics" and w not in worlds:
                worlds.append(w)
        sites = sorted({s for gate, s in SNAPSHOT_SITE_GATES.items() if gate in ids[:reached]})
        lines.append(f"            new PrestigeSnapshot({n}, {earned}L, {reached}, {arr(worlds)}, {arr(sites)}, "
                     f"{q(target)}, {arr(levels)}, {nxt['active_h']:.2f}, {nxt['days_ads']:.2f}, {nxt['stars']}),")
        earned += nxt["stars"]
        reached = max(reached, idx[target])
    curve_lines = []
    for i in range(0, len(ids), 6):
        curve_lines.append("            " + ", ".join(q(x) for x in ids[i:i + 6]) + ",")
    cs = "\n".join([
        "#if UNITY_EDITOR || DEVELOPMENT_BUILD",
        "// <auto-generated>",
        "// Written by scripts/prestige_plan.py (write_snapshots) from its PLAN and simulate(). Do not edit by hand:",
        "// change PLAN or the economy and re-run `python scripts/prestige_plan.py` (or `--snapshots`).",
        "// </auto-generated>",
        "namespace MobileIdleBuilder.Dev",
        "{",
        "    public static partial class PrestigeSnapshotData",
        "    {",
        "        /// <summary>The pacing model's research order (Physics main track to Dyson Engineering).</summary>",
        "        public static readonly string[] Curve =",
        "        {",
        *curve_lines,
        "        };",
        "",
        "        /// <summary>Entry N: the state after N prestiges, at the start of run N+1.</summary>",
        "        public static readonly PrestigeSnapshot[] Snapshots =",
        "        {",
        *lines,
        "        };",
        "    }",
        "}",
        "#endif",
        "",
    ])
    with open(SNAPSHOTS_CS, "w", encoding="utf-8", newline="\n") as f:
        f.write(cs)
    print(SNAPSHOTS_CS)


def header(ws, row, labels, widths=None):
    for c, label in enumerate(labels, 1):
        cell = ws.cell(row=row, column=c, value=label)
        cell.font, cell.fill, cell.alignment = HDR, HDR_FILL, CENTER
    if widths:
        for c, w in enumerate(widths, 1):
            ws.column_dimensions[ws.cell(row=1, column=c).column_letter].width = w


def name(wb, nm, ref):
    wb.defined_names[nm] = DefinedName(nm, attr_text=ref)


def simulate(curve, inputs, plan=None):
    """The Plan sheet's model in Python (same formulas as the workbook and compute() in the page template).

    Returns one dict per run: active hours, longest gap, net worth, ✦ earned/spent/bank, days with ads, gate check.
    """
    I = {it[0]: it[2] for it in inputs if it[1] is not None}
    plan = PLAN if plan is None else plan
    cum = []
    for _, _, costs in UPGRADES:
        c = [0]
        for x in costs:
            c.append(c[-1] + x)
        cum.append(c)
    gap_h = (24 - I["ActiveMin"] / 60) / I["Sessions"]
    ads = min(I["AdCap"], (I["Sessions"] + I["ActiveMin"] // I["AdCooldown"]) * I["AdWatch"])
    ad_h = ads * I["AdReward"] / 60
    idx = {row[0]: k + 1 for k, row in enumerate(curve)}
    gates = load_gates()
    stages = load_stage_gates(curve)
    reached = []   # each run's furthest research #
    out, bank, cum_days, prev = [], 0.0, 0.0, [0] * len(UPGRADES)
    for i, (target, *lv) in enumerate(plan):
        mgr, lv = lv[-1], list(lv[:-1])
        mr, ro, al, qy, echo, head, cap, rate, ign, fy, ne, sp, cat, gm, fh, pr = lv
        k = idx[target]
        spend = sum(cum[j][min(len(cum[j]) - 1, lv[j])] - cum[j][min(len(cum[j]) - 1, prev[j])]
                    for j in range(len(UPGRADES)))
        N = mgr * (1 + SHOP_STEP * al) * (1 + SHOP_STEP * qy)
        O = 1 - 0.05 * mr
        ro_f = 1 - 0.05 * ro
        phys = (1 + 0.15 * fy) * (1 + 0.1 * ne)
        chem = (1 + I["SpringEff"] * 0.2 * sp) * (1 + 0.15 * cat)
        world_f = {1: phys, 2: chem, 3: 1 + 0.15 * gm, 4: (1 + 0.15 * fh) * (1 + 0.1 * pr), 5: 1.0}
        P = gap = wait = timer = nw = 0.0
        gap_node, gated = "", False
        for j in range(k):
            rid, _, cost, r_rate, r_timer, _, opening, world, g = curve[j]
            cost *= cost_factor(rid, I)
            earn = (node_seconds(rid, cost, r_rate, opening, world, world_f, ign, I.get("AllWorlds", 0))
                    * O * (1 + I["Overhead"]) / (I["Buildings"] * N))
            P += earn
            if earn > gap:
                gap, gap_node = earn, rid
            prev_timer = curve[j - 1][4] if j else 0
            if prev_timer * ro_f - earn > 0:
                wait += prev_timer * ro_f - earn
            timer += r_timer * ro_f
            nw += cost * O * (1 + I["Overhead"])
            gated |= bool(g)
        P, gap, wait, timer = P / 3600, gap / 60, wait / 3600, timer / 3600
        nw += I["StartE"] + 250 * head
        import math
        stars = (int(int(math.log10(nw / I["PBase"]) * I["PScale"]) * (1 + 0.05 * echo))
                 if nw >= I["PBase"] * I["PWall"] else 0)
        affordable = bank - spend >= 0
        bank = bank - spend + stars
        idle_rate = min(1, 0.2 + 0.05 * rate)
        idle_cap = min(12, I["IdleBaseH"] + 0.5 * cap)
        daily = I["ActiveMin"] / 60 + I["Sessions"] * min(gap_h, idle_cap) * idle_rate
        days_ads = max(P / (daily + ad_h), timer / 24)
        cum_days += days_ads
        out.append({"run": i + 1, "target": target, "k": k, "active_h": P, "gap_min": gap, "gap_node": gap_node,
                    "wait_h": wait, "nw": nw, "stars": stars, "spend": spend, "bank": bank,
                    "affordable": affordable, "days_ads": days_ads, "cum_days": cum_days,
                    "gate": ("EARLY" if (gated and i + 1 < I["GateRuns"]) or any(
                                 k >= fw and sum(1 for x in reached + [k] if x >= fd) < n for fw, fd, n in stages)
                             else gate_status(curve, k, lv, gates) or "OK")})
        reached.append(k)
        prev = lv
    return out


def report():
    curve, cfg = load_curve()
    rows = simulate(curve, input_rows(cfg))
    print(f"{'run':>3} {'prestige after':<24} {'act h':>6} {'gap min':>8} {'longest grind':<22} {'net worth':>10} "
          f"{'pc +':>5} {'pc -':>5} {'bank':>6} {'days':>5} {'cum d':>6} gate")
    for r in rows:
        print(f"{r['run']:>3} {r['target']:<24} {r['active_h']:>6.1f} {r['gap_min']:>8.0f} {r['gap_node']:<22} "
              f"{r['nw']:>10.3g} {r['stars']:>5} {r['spend']:>5} {r['bank']:>6.0f}{'' if r['affordable'] else '!'} "
              f"{r['days_ads']:>5.1f} {r['cum_days']:>6.1f} {r['gate']}")
    print(f"total active h {sum(r['active_h'] for r in rows):.1f}, days with ads {rows[-1]['cum_days']:.1f}")
    return rows


def input_rows(cfg):
    """The Inputs sheet rows: (name, label, value, unit, note), or (section title, None, None, None)."""
    return [
        ("Scenario", None, None, None),
        ("Wired", "Research discounts applied (1 = live game, 0 = pre-fix build)", 1, "flag",
         "Live: ResearchService.EffectiveCost applies Memory Resonance "
         "(ResearchCost.Effective). 0 models the old build that charged raw cost."),
        ("LiveBonuses", "Assembly Line / Quantum Yield affect live production (1 = live game)", 1, "flag",
         "Live: PrestigeData.Speed/OutputMultiplier feed ProductionSystem and CollectorSystem. 0 models "
         "the old build where they only changed idle earnings."),
        ("Production model", None, None, None),
        ("Buildings", "Buildings earning on the newest recipe", 5, "count",
         "research_blocks target_hours assume 5 buildings (game_data.json _research_blocks_note)."),
        ("AllWorlds", "Every world reached keeps earning while you play another (1 = live game)", 1, "flag",
         "Since 0.6.337 (OtherWorldsIncome) each world's layout pays its idle snapshot in full while the player is "
         "elsewhere, so a node is paid by the best recipe of every world reached so far, each at its world track. "
         "Assumes each world runs Buildings buildings on its best recipe. 0 = the old one-world model."),
        ("LateCost", "Cost multiplier on research earned while 2+ worlds run (test lever)", 1.0, "x",
         "Model only, the game data is unchanged: tries winning back the days the all-worlds income saves by "
         "pricing those nodes higher (Research col Y flags them). Raises net worth and so ✦ too."),
        ("Reprice", "Raise each node's cost by its own all-worlds speedup, to this power (test lever)", 0.0, "power",
         "Model only, the game data is unchanged. 1 = every node takes as long as it did before every world earned "
         "(cost x speedup, Research col Z); 0.5 = halfway. Applies on top of LateCost."),
        ("Overhead", "Extra entropy beyond research (buildings, upgrades, unspent)", 0.2, "fraction",
         "Assumption. Scales both time and net worth. progression_curve.py counts research only (0)."),
        ("SpringEff", "Share of Spring Pressure's extra flow that becomes Chemistry speed", 0.5, "fraction",
         "Assumption. More water lets more stream buildings run at full speed; players also add Springs, so "
         "only part of the +20% a level is a real gain."),
        ("GateRuns", "First run that can use stage-gated research", 5, "run",
         "world_tasks: five Path to Chemistry stages, one a run (stages 4-5 need Silicon), so run 5 at the "
         "earliest. Gated = research tagged with a world past Physics (fusion_iii on, all of Chemistry)."),
        ("Prestige formula", None, None, None),
        ("PBase", "prestige_base_value", cfg["prestige_base_value"], "e", "game_data.json game_config"),
        ("PScale", "prestige_currency_scale", cfg["prestige_currency_scale"], "✦ per x10",
         "game_data.json game_config. Try 75 to see a richer prestige economy."),
        ("PWall", "prestige_wall_multiplier", cfg["prestige_wall_multiplier"], "x base",
         "Prestige unlocks at net worth >= base x wall (50,000e)."),
        ("StartE", "starting_entropy", cfg["starting_entropy"], "e", "game_data.json game_config"),
        ("IdleBaseH", "Base idle cap (idleBaseMaxSeconds)", idle_base_hours(), "h",
         "Assets/Data/settings/game_config.asset; Dormant Resonance adds 0.5 h per level, max 12 h."),
        ("Player pattern", None, None, None),
        ("ActiveMin", "Active play per day", 90, "min", "Assumption: an engaged mobile idle player."),
        ("Sessions", "Sessions per day", 5, "count",
         "Assumption. Offline time is split evenly between sessions."),
        ("GapTarget", "Longest acceptable active gap between unlocks", 60, "min",
         "Design target for 'engaged': no research should take more than this much active play."),
        ("Ads: Entropy Surge (shipped)", None, None, None),
        ("AdReward", "Reward per ad, in minutes of current automation income", 10, "min",
         "AdRewardCalculator.Placements (EntropySurge): IncomeMinutes 10, floor 500e."),
        ("AdCooldown", "Cooldown between ads", 15, "min", "AdRewardCalculator.Placements (EntropySurge)."),
        ("AdCap", "Daily cap", 8, "ads/day", "AdRewardCalculator.Placements (EntropySurge), 00:00 UTC reset."),
        ("AdWatch", "Share of available ads a player watches", 0.5, "fraction", "Assumption."),
        ("Ads: current Entropy Boost (for comparison)", None, None, None),
        ("CurBoostFrac", "Entropy Boost reward, fraction of net worth", 0.1, "fraction",
         "AdRewardCalculator.Placements (EntropyBoost)."),
        ("CurBoostCap", "Entropy Boost daily cap", 5, "ads/day", "AdRewardCalculator.Placements."),
    ]


def build():
    curve, cfg = load_curve()
    n = len(curve)
    wb = Workbook()

    # ── Inputs ───────────────────────────────────────────────────────────────────────────
    inp = wb.active
    inp.title = "Inputs"
    inp["A1"], inp["A1"].font = "Inputs and assumptions", TITLE
    inp["A2"] = ("Yellow cells are the levers. Blue text = typed value, black = formula. "
                 "Every other sheet reads these by name.")
    inp["A2"].font = Font(name=F, italic=True)
    header(inp, 4, ["Input", "Value", "Unit", "Source / note"], [44, 14, 14, 90])
    inputs = input_rows(cfg)
    r = 5
    for item in inputs:
        if item[1] is None:
            inp.cell(row=r, column=1, value=item[0]).font = BOLD
            inp.cell(row=r, column=1).fill = GREY
            for c in range(2, 5):
                inp.cell(row=r, column=c).fill = GREY
        else:
            nm, label, val, unit, note = item
            inp.cell(row=r, column=1, value=label).font = BLACK
            v = inp.cell(row=r, column=2, value=val)
            v.font, v.fill = BLUE, YELLOW
            v.number_format = "0%" if unit == "fraction" else "#,##0.##"
            inp.cell(row=r, column=3, value=unit).font = BLACK
            inp.cell(row=r, column=4, value=note).font = BLACK
            inp.cell(row=r, column=4).alignment = WRAP
            name(wb, nm, f"Inputs!$B${r}")
        r += 1
    r += 1
    inp.cell(row=r, column=1, value="Derived").font = BOLD
    r += 1
    derived = [
        ("GapH", "Offline gap between sessions", "=(24-ActiveMin/60)/Sessions", "h"),
        ("AdsPerDay", "Entropy Surge ads watched per day",
         "=MIN(AdCap,(Sessions+INT(ActiveMin/AdCooldown))*AdWatch)", "ads/day"),
        ("AdHoursPerDay", "Entropy Surge income per day", "=AdsPerDay*AdReward/60", "h of income"),
    ]
    for nm, label, f, unit in derived:
        inp.cell(row=r, column=1, value=label).font = BLACK
        c = inp.cell(row=r, column=2, value=f)
        c.font, c.number_format = BLACK, "0.00"
        inp.cell(row=r, column=3, value=unit).font = BLACK
        name(wb, nm, f"Inputs!$B${r}")
        r += 1
    inp.cell(row=r, column=4,
             value="An ad is ready at every session start (the cooldown ran out while away), plus one per "
                   "cooldown during active play.").alignment = WRAP
    inp.freeze_panes = "A5"

    # ── Research ─────────────────────────────────────────────────────────────────────────
    rs = wb.create_sheet("Research")
    rs["A1"], rs["A1"].font = "Physics and Chemistry research in unlock order", TITLE
    rs["A2"] = ("Source: scripts/progression_curve.py (unlock order, cost, best rate) and game_data.json "
                "(timer). Regenerate with python scripts/prestige_plan.py after a rebalance.")
    rs["A2"].font = Font(name=F, italic=True)
    header(rs, 4, ["#", "Research", "Block", "Cost (e)", "Best rate before (e/s per building)",
                   "Timer (s)", "Previous node's timer (s)", "Memory discount (removed 2026-11-15, always 0)",
                   "Building-seconds to earn (cost / rate)", "Discounted share (col I x col H)",
                   "Cost x discount (e)", "Opening chain earns it (1 = Ignition Drive speeds it up)",
                   "Physics building earns it (1 = Fission Yield / Neutron Economy speed it up)",
                   "Chemistry building earns it (1 = Spring Pressure / Catalysis speed it up)",
                   "Gated (1 = needs the five Path to Chemistry stages)",
                   "Biology building earns it (1 = Growth Media)",
                   "Engineering building earns it (1 = Furnace Heat x Precision)",
                   "Unused since C2a (always 0)",
                   "Best Physics rate before (e/s per building)", "Best Chemistry rate before",
                   "Best Biology rate before", "Best Engineering rate before", "Unused since C2a (always 0)",
                   "Physics best is the opening chain (1 = Ignition Drive)",
                   "Earned while 2+ worlds run (1 = LateCost applies)",
                   "All-worlds speedup (Reprice raises cost by this ^ Reprice)"],
           [5, 30, 18, 15, 18, 10, 14, 14, 18, 18, 16, 14, 14, 14, 12, 12, 12, 12, 14, 14, 14, 14, 14, 12, 12, 12])
    first, last = 5, 4 + n
    for k, (rid, block, cost, rate, timer, mem, opening, world, gated) in enumerate(curve):
        row = first + k
        vals = [k + 1, rid, block, cost, rate, timer, None, mem, None, None, None, opening,
                1 if world == 1 else 0, 1 if world == 2 else 0, gated,
                1 if world == 3 else 0, 1 if world == 4 else 0, 1 if world == 5 else 0]
        for c, v in enumerate(vals, 1):
            cell = rs.cell(row=row, column=c, value=v)
            if v is None:
                continue
            cell.font = BLUE if c in (4, 5, 6, 8, 12, 13, 14, 15, 16, 17, 18) else BLACK
        w_rates, w_open = WORLD_RATES.get(rid, ([0.0] * 6, 0))
        for c, v in enumerate(list(w_rates[1:6]) + [w_open, late_node(rid), round(speedup(rid), 4)], 19):
            cell = rs.cell(row=row, column=c, value=v)
            cell.font = BLUE
            if c < 24 or c == 26:
                cell.number_format = "#,##0.0"
        rs.cell(row=row, column=7, value=f"=F{row - 1}" if k else 0).font = BLACK
        rs.cell(row=row, column=9, value=f"=D{row}/E{row}").font = BLACK
        rs.cell(row=row, column=10, value=f"=I{row}*H{row}").font = BLACK
        rs.cell(row=row, column=11, value=f"=D{row}*H{row}").font = BLACK
        for c, fmt in ((4, "#,##0"), (5, "#,##0.0"), (6, "#,##0"), (7, "#,##0"), (8, "0%"),
                       (9, "#,##0"), (10, "#,##0"), (11, "#,##0")):
            rs.cell(row=row, column=c).number_format = fmt
    for nm, col in (("RIdx", "A"), ("RId", "B"), ("RCost", "D"), ("RTimer", "F"), ("RPrevTimer", "G"),
                    ("RBsec", "I"), ("RBsecMem", "J"), ("RCostMem", "K"), ("ROpen", "L"),
                    ("RPhys", "M"), ("RChem", "N"), ("RGated", "O"), ("RBio", "P"), ("RMet", "Q"),
                    ("REng", "R"), ("RWPhys", "S"), ("RWChem", "T"), ("RWBio", "U"), ("RWMet", "V"), ("RWEng", "W"),
                    ("RWOpen", "X"), ("RLate", "Y"), ("RSpeed", "Z")):
        name(wb, nm, f"Research!${col}${first}:${col}${last}")
    rs.freeze_panes = "C5"

    # ── Shop ─────────────────────────────────────────────────────────────────────────────
    sh = wb.create_sheet("Shop")
    sh["A1"], sh["A1"].font = "Prestige shop costs (✦)", TITLE
    sh["A2"] = "Source: PersistentUpgradeService.All. Top table = cost of each level; bottom = total to own that level."
    sh["A2"].font = Font(name=F, italic=True)
    maxlv = max(len(costs) for _, _, costs in UPGRADES)
    header(sh, 4, ["Upgrade", "id"] + [f"Lv {i}" for i in range(1, maxlv + 1)],
           [40, 22] + [8] * maxlv)
    for u, (uid, label, costs) in enumerate(UPGRADES):
        row = 5 + u
        sh.cell(row=row, column=1, value=label).font = BLACK
        sh.cell(row=row, column=2, value=uid).font = BLACK
        for i, c in enumerate(costs):
            sh.cell(row=row, column=3 + i, value=c).font = BLUE
    cum0 = 5 + len(UPGRADES) + 2
    sh.cell(row=cum0 - 1, column=1, value="Total ✦ to own level (Lv 0 = 0)").font = BOLD
    header(sh, cum0, ["Upgrade", "Lv 0"] + [f"Lv {i}" for i in range(1, maxlv + 1)])
    cum_rows = {}
    for u, (uid, label, costs) in enumerate(UPGRADES):
        row = cum0 + 1 + u
        src = 5 + u
        cum_rows[uid] = row
        sh.cell(row=row, column=1, value=label).font = BLACK
        sh.cell(row=row, column=2, value=0).font = BLACK
        for i in range(maxlv):
            col = 3 + i
            prev = sh.cell(row=row, column=col - 1).coordinate
            costc = sh.cell(row=src, column=col).coordinate
            # Levels past the upgrade's max show as blank in the cost table; carry the total over.
            sh.cell(row=row, column=col, value=f"={prev}+N({costc})").font = BLACK
    sh.freeze_panes = "C5"

    # ── Plan ─────────────────────────────────────────────────────────────────────────────
    pl = wb.create_sheet("Plan")
    pl["A1"], pl["A1"].font = "Physics and Chemistry prestige plan, one row per run", TITLE
    pl["A2"] = ("Yellow = choose per run: where the run prestiges and the upgrade levels owned at its start "
                "(bought with ✦ from earlier runs). Everything else is calculated. Hours are active-play hours "
                "with every building running; days add offline earnings between sessions.")
    pl["A2"].font = Font(name=F, italic=True)
    pl.merge_cells("A2:Q2")
    pl.row_dimensions[2].height = 30
    pl["A2"].alignment = WRAP
    cols = [
        ("Run", 5), ("Prestige after research", 28), ("Nodes unlocked", 9),
        ("Memory Res. lv", 8), ("Overdrive lv", 8), ("Assembly lv", 8), ("Quantum Y. lv", 8),
        ("Echo lv", 7), ("Headstart lv", 8), ("Idle cap lv", 7), ("Idle rate lv", 7),
        ("Extra income mult", 9),
        ("✦ spent at run start", 9), ("Production mult (live)", 9), ("Research cost factor", 9),
        ("Active hours", 9), ("Active hours, pre-fix build", 9),
        ("Longest gap between unlocks (active min)", 11), ("Avg active min per unlock", 9),
        ("Gap check", 8), ("Timer wait while active (h)", 9), ("Timer floor (h)", 8),
        ("Net worth at prestige (e)", 15), ("✦ earned", 8), ("✦ bank after run", 9),
        ("Affordable?", 9), ("Idle rate", 7), ("Idle cap (h)", 7),
        ("Daily income, no ads (active-h equiv.)", 11), ("Days, no ads", 8),
        ("Days with Entropy Surge ads", 9), ("Run time saved by ads", 9),
        ("Days, pre-fix build (no ads)", 9), ("Cumulative days (with ads)", 10),
        ("Current Entropy Boost: one ad mid-run (h of income)", 13),
        ("Ignition Drive lv", 8),
        ("Fission Yield lv", 8), ("Neutron Economy lv", 8), ("Spring Pressure lv", 8), ("Catalysis lv", 8),
        ("Gate check", 8),
        ("Growth Media lv", 8), ("Furnace Heat lv", 8), ("Precision lv", 8),
    ]
    header(pl, 4, [c[0] for c in cols], [c[1] for c in cols])
    pl.row_dimensions[4].height = 75
    dv = DataValidation(type="list", formula1=f"=Research!$B${first}:$B${last}", allow_blank=False)
    pl.add_data_validation(dv)

    # Same order as UPGRADES: Ignition Drive was added at AJ, the world tracks after it (AK-AN).
    up_cols = ["D", "E", "F", "G", "H", "I", "J", "K", "AJ", "AK", "AL", "AM", "AN", "AP", "AQ", "AR"]
    uix = {u: j for j, (u, _, _) in enumerate(UPGRADES)}
    gates = load_gates()
    gate_rows = [(k + 1, gates[row[0]]) for k, row in enumerate(curve) if row[0] in gates]   # (Research #, needs)
    stage_rows = load_stage_gates(curve)
    p0 = 5
    for i, (target, *levels) in enumerate(PLAN):
        row = p0 + i
        mgr = levels[-1]
        levels = levels[:-1]
        pl.cell(row=row, column=1, value=i + 1).font = BLACK
        c = pl.cell(row=row, column=2, value=target)
        c.font, c.fill = BLUE, YELLOW
        dv.add(c)
        for j, lv in enumerate(levels):
            cc = pl[f"{up_cols[j]}{row}"]
            cc.value = lv
            cc.font, cc.fill = BLUE, YELLOW
        cc = pl.cell(row=row, column=12, value=mgr)
        cc.font, cc.fill, cc.number_format = BLUE, YELLOW, "0.0x"

        R = row
        k = f"$C{R}"
        f = {}
        f["C"] = f"=INDEX(RIdx,MATCH(B{R},RId,0))"
        spend = []
        for uc, (uid, _, _) in zip(up_cols, UPGRADES):
            cr = cum_rows[uid]
            last = get_column_letter(2 + maxlv)   # Lv 0 in column B, Lv maxlv after it
            rng = f"Shop!$B${cr}:${last}${cr}"
            prev = f"{uc}{R - 1}" if i else "0"
            spend.append(f"INDEX({rng},{uc}{R}+1)-INDEX({rng},{prev}+1)")
        f["M"] = "=" + "+".join(spend)
        f["N"] = f"=L{R}*IF(LiveBonuses=1,(1+0.1*F{R})*(1+0.1*G{R}),1)"
        f["O"] = f"=1-IF(Wired=1,0.05*D{R},0)"
        # Per-node memory discount (removed from the game 2026-11-15; RBsecMem/RCostMem are now 0). It applied
        # only to research finished on an EARLIER run: nodes up to the furthest target a previous run reached.
        prev_max = f"MAX($C$4:C{R - 1})"
        mem = f"Wired*(RIdx<={prev_max})"
        ign = f"(1+0.25*AJ{R}*ROpen)"   # Ignition Drive: +25% a level on nodes the opening chain earns
        # World tracks: Physics nodes (RPhys) take Fission Yield x Neutron Economy, Chemistry nodes (RChem) take
        # Spring Pressure (x SpringEff) x Catalysis.
        wld = (f"(1+RPhys*((1+0.15*AK{R})*(1+0.1*AL{R})-1)"
               f"+RChem*((1+SpringEff*0.2*AM{R})*(1+0.15*AN{R})-1)"
               f"+RBio*0.15*AP{R}+RMet*((1+0.15*AQ{R})*(1+0.1*AR{R})-1))")
        # (Not RW1..RW5: those are cell addresses in Excel.)
        # AllWorlds = 1: every world reached keeps earning (0.6.337), so a node is paid by each world's best rate at
        # its own track; 0 = the one-world model (best rate overall, at its world's track).
        allw = (f"(RWPhys*(1+0.15*AK{R})*(1+0.1*AL{R})*(1+0.25*AJ{R}*RWOpen)"
                f"+RWChem*(1+SpringEff*0.2*AM{R})*(1+0.15*AN{R})"
                f"+RWBio*(1+0.15*AP{R})+RWMet*(1+0.15*AQ{R})*(1+0.1*AR{R}))")
        late = "(1+RLate*(LateCost-1))*RSpeed^Reprice"   # model-only cost levers (LateCost, Reprice)
        node = (f"{late}*(AllWorlds*RCost/{allw}"
                f"+(1-AllWorlds)*(RBsec-{mem}*RBsecMem)/{ign}/{wld})")
        earn_arr = f"{node}*O{R}*(1+Overhead)/(Buildings*N{R})"
        f["P"] = (f"=SUMPRODUCT((RIdx<={k})*{node})"
                  f"*O{R}*(1+Overhead)/(Buildings*N{R})/3600")
        f["Q"] = f"=SUMPRODUCT((RIdx<={k})*RBsec)*(1+Overhead)/(Buildings*L{R})/3600"
        f["R"] = f"=SUMPRODUCT(MAX((RIdx<={k})*{earn_arr}))/60"
        f["S"] = f"=P{R}*60/C{R}"
        f["T"] = f'=IF(R{R}<=GapTarget,"OK","LONG")'
        wait = f"(RPrevTimer*(1-0.05*E{R})-{earn_arr})"
        f["U"] = f"=SUMPRODUCT((RIdx<={k})*({wait}>0)*{wait})/3600"
        f["V"] = f"=SUMPRODUCT((RIdx<={k})*RTimer)*(1-0.05*E{R})/3600"
        f["W"] = (f"=SUMPRODUCT((RIdx<={k})*{late}*(RCost-{mem}*RCostMem))*O{R}*(1+Overhead)"
                  f"+StartE+250*I{R}")
        f["X"] = f"=IF(W{R}>=PBase*PWall,INT(INT(LOG10(W{R}/PBase)*PScale)*(1+0.05*H{R})),0)"
        f["Y"] = (f"=Y{R - 1}-M{R}+X{R}" if i else f"=-M{R}+X{R}")
        f["Z"] = (f'=IF(Y{R - 1}-M{R}>=0,"OK","SHORT")' if i else f'=IF(M{R}=0,"OK","SHORT")')
        f["AA"] = f"=MIN(1,0.2+0.05*K{R})"
        f["AB"] = f"=MIN(12,IdleBaseH+0.5*J{R})"
        f["AC"] = f"=ActiveMin/60+Sessions*MIN(GapH,AB{R})*AA{R}"
        f["AD"] = f"=MAX(P{R}/AC{R},V{R}/24)"
        f["AE"] = f"=MAX(P{R}/(AC{R}+AdHoursPerDay),V{R}/24)"
        f["AF"] = f"=1-AE{R}/AD{R}"
        f["AG"] = f"=MAX(Q{R}/(ActiveMin/60+Sessions*MIN(GapH,IdleBaseH)*0.2),V{R}/24)"
        f["AH"] = f"=AH{R - 1}+AE{R}" if i else f"=AE{R}"
        f["AI"] = f"=CurBoostFrac*P{R}/2"
        # LOCKED: the run's research reaches a wall (scripts/wall_gates.py) whose shop levels it doesn't own.
        locks = [f"AND(C{R}>={n},OR({','.join(f'{up_cols[uix[u]]}{R}<{lv}' for u, lv in needs)}))"
                 for n, needs in gate_rows]
        locked = f'IF(OR({",".join(locks)}),"LOCKED","OK")' if locks else '"OK"'
        # Delivery stages past Chemistry: COUNTIF counts this and earlier runs that reached the delivering world.
        early = [f"AND(SUMPRODUCT((RIdx<={k})*RGated)>0,A{R}<GateRuns)"] + [
            f"AND(C{R}>={fw},COUNTIF($C${p0}:C{R},\">=\"&{fd})<{n})" for fw, fd, n in stage_rows]
        f["AO"] = f'=IF(OR({",".join(early)}),"EARLY",{locked})'
        fmts = {"C": "0", "M": "#,##0", "N": "0.00x", "O": "0%", "P": "0.0", "Q": "0.0", "R": "0",
                "S": "0", "U": "0.00", "V": "0.0", "W": "#,##0", "X": "#,##0", "Y": "#,##0",
                "AA": "0%", "AB": "0.0", "AC": "0.0", "AD": "0.0", "AE": "0.0", "AF": "0%", "AG": "0.0",
                "AH": "0.0", "AI": "0.00"}
        for col, formula in f.items():
            cell = pl[f"{col}{R}"]
            cell.value = formula
            cell.font = BLACK
            if col in fmts:
                cell.number_format = fmts[col]
            cell.border = THIN
    pend = p0 + len(PLAN) - 1
    tr = pend + 1
    pl.cell(row=tr, column=1, value="Total").font = BOLD
    for col in ("M", "P", "Q", "X", "AD", "AE", "AG"):
        c = pl[f"{col}{tr}"]
        c.value = f"=SUM({col}{p0}:{col}{pend})"
        c.font = BOLD
        c.number_format = "#,##0.0" if col not in ("M", "X") else "#,##0"
    pl.freeze_panes = "C5"
    notes = [
        ("B4", "Run ends with a prestige right after this research completes. Pick from the dropdown."),
        ("L4", "Extra income multiplier. 1.0 everywhere: managers (the old source of 1.2-2.0x) were retired in C1. "
               "A spare lever for what-if runs."),
        ("P4", "Active-play hours to earn every research up to the target: sum of cost/rate, with this run's "
               "discounts and multipliers, plus Overhead."),
        ("Q4", "Same run with nothing wired (Wired=0, LiveBonuses=0): only Assembly Line and Quantum Yield change it."),
        ("R4", "The single longest research grind in the run. This is the lull the player feels."),
        ("U4", "Time an always-on player waits on a research timer with nothing left to earn for. Near 0 means "
               "timers never gate progress: the grind does."),
        ("W4", "Net worth = entropy earned this run (NetWorthSystem counts spent entropy too)."),
        ("O4", "Memory Resonance (5% per level). Research has no per-node repeat-run discount since 2026-11-15."),
        ("X4", "floor(log10(NW / base) x scale), then x(1 + 5% per Echo level). 0 below the wall."),
        ("Z4", "SHORT = the levels at this run's start cost more ✦ than earlier runs earned."),
        ("AC4", "Hours of full-speed income per day: active play plus offline earnings at the idle rate, "
                "each offline gap capped by the idle cap."),
        ("AG4", "Days per run with nothing wired, base idle stats and no ads."),
        ("AK4", "World tracks (AK-AN, AP-AR) speed up only the research a building of their world earns (Research "
                "cols M, N, P-R). Spring Pressure counts at SpringEff of its +20% flow."),
        ("AO4", "EARLY = the run reaches stage-gated research (Research col O) before run GateRuns: the five "
                "Path to Chemistry delivery stages take one run each. LOCKED = it reaches a wall's research "
                "without the prestige shop levels the wall needs (scripts/wall_gates.py, P6)."),
        ("AJ4", "Ignition Drive levels owned at run start: +25% speed a level on the opening chain, so it "
                "shortens only the nodes whose best earner is an opening_chain recipe (Research col L)."),
        ("AI4", "Today's Entropy Boost pays 10% of net worth. Net worth is everything earned this run, so the "
                "ad's value grows with run length instead of staying a fixed slice of time."),
    ]
    for ref, text in notes:
        pl[ref].comment = Comment(text, "prestige_plan.py")

    # ── Ads ──────────────────────────────────────────────────────────────────────────────
    ad = wb.create_sheet("Ads")
    ad["A1"], ad["A1"].font = "Ads for the post-prestige lull", TITLE
    ad.column_dimensions["A"].width = 34
    for col in "BCDEFG":
        ad.column_dimensions[col].width = 16
    proposal = [
        ("Shipped placement", "Entropy Surge: watch an ad for X minutes of your current automation income."),
        ("Reward", "=\"\"&AdReward&\" min of income (Statistics panel e/s x 60 x minutes)\""),
        ("Availability", "=\"Every \"&AdCooldown&\" min, up to \"&AdCap&\" per day, reset 00:00 UTC\""),
        ("Why income, not net worth",
         "Net worth includes everything spent this run, so a %-of-net-worth reward grows with run length "
         "(column F below). Income-minutes buys the same slice of time at every stage, which is what a "
         "15-minute cadence needs."),
        ("Where it shows", "HUD button with a cooldown ring; also on the idle-return modal (an ad is "
                           "always ready after being away 15 min)."),
        ("Relation to Entropy Boost", "Both ship today. Entropy Boost (10% of net worth, 5/day) still grows "
                                      "with run length; consider capping it at 1/day as a bigger treat."),
    ]
    r = 3
    for label, val in proposal:
        ad.cell(row=r, column=1, value=label).font = BOLD
        c = ad.cell(row=r, column=2, value=val)
        c.font = BLACK
        c.alignment = WRAP
        ad.merge_cells(start_row=r, start_column=2, end_row=r, end_column=7)
        ad.row_dimensions[r].height = 32
        r += 1
    r += 1
    ad.cell(row=r, column=1, value="Per run (from Plan)").font = BOLD
    r += 1
    header_row = r
    labels = ["Run", "Active hours", "Ad income per day (h)", "Days, no ads", "Days with Surge",
              "Current Boost: one ad mid-run (h)", "Current Boost: 5/day (h of income per day)"]
    for c, label in enumerate(labels, 1):
        cell = ad.cell(row=r, column=c, value=label)
        cell.font, cell.fill, cell.alignment = HDR, HDR_FILL, CENTER
    ad.row_dimensions[r].height = 45
    for i in range(len(PLAN)):
        R = p0 + i
        r += 1
        vals = [f"=Plan!A{R}", f"=Plan!P{R}", "=AdHoursPerDay", f"=Plan!AD{R}", f"=Plan!AE{R}",
                f"=Plan!AI{R}", f"=Plan!AI{R}*CurBoostCap"]
        for c, v in enumerate(vals, 1):
            cell = ad.cell(row=r, column=c, value=v)
            cell.font = GREEN if c != 3 else BLACK
            cell.number_format = "0" if c == 1 else "0.00"
    r += 2
    ad.cell(row=r, column=1,
            value="Read: compare column G with the run's daily income (Plan col AC). Once the 5 daily "
                  "Boosts pay more than a day of play, the run is bought rather than played.").alignment = WRAP
    ad.merge_cells(start_row=r, start_column=1, end_row=r, end_column=7)
    ad.row_dimensions[r].height = 32

    # ── Tests ────────────────────────────────────────────────────────────────────────────
    ts = wb.create_sheet("Tests")
    ts["A1"], ts["A1"].font = "How we test the ad and the pacing", TITLE
    header(ts, 3, ["Area", "Test", "Given", "Expect", "Kind"], [16, 34, 50, 34, 22])
    tests = [
        ("Ad reward", "Reward = income x minutes", "income 100 e/s, AdReward",
         "=\"\"&TEXT(100*60*AdReward,\"#,##0\")&\" e\"", "EditMode unit (calculator)"),
        ("Ad reward", "No income gives the floor, not 0", "income 0 e/s (nothing automated yet)",
         "floor (e.g. 500 e, same as Boost)", "EditMode unit"),
        ("Ad cooldown", "Not ready inside the cooldown", "last watch 14 min ago, cooldown 15",
         "not ready; ready at 15:00", "EditMode unit (inject now)"),
        ("Ad cooldown", "Ready after being away", "last watch 3 h ago",
         "ready on resume", "EditMode unit"),
        ("Ad cap", "Cap stops further watches", "=\"\"&AdCap&\" watched today\"",
         "not ready until 00:00 UTC", "EditMode unit (existing cap pattern)"),
        ("Ad persistence", "Cooldown survives relaunch", "save, reload",
         "same ready time (ISO-UTC field, like speedBoostExpiryUtc)", "EditMode round-trip + legacy load"),
        ("Ad grant", "Grant reaches live ECS", "watch while playing",
         "entropy rises now and after the next save (ECSLoadBridge.AddEntropy)", "EditMode, AdService test"),
        ("Pacing", "Every run's longest gap <= GapTarget", "Plan, Wired=1",
         "all Gap check = OK", "Workbook + scripts/prestige_plan.py --check"),
        ("Pacing", "Plan is affordable", "Plan", "all Affordable? = OK", "Workbook"),
        ("Pacing", "Live run time matches the model", "AI playtest: active-grinder from a run-2 save",
         "time to target within 25% of Plan col P", "Playtest brief (MCP harness)"),
        ("Ads in play", "Surge shortens a lull run", "dev console: advance time, watch ads",
         "run time down by ~Plan col AF", "Playtest brief + telemetry ad_watched"),
    ]
    for i, row in enumerate(tests):
        for c, v in enumerate(row, 1):
            cell = ts.cell(row=4 + i, column=c, value=v)
            cell.font = BLACK
            cell.alignment = WRAP

    # ── Summary (first tab) ──────────────────────────────────────────────────────────────
    sm = wb.create_sheet("Summary", 0)
    sm["A1"], sm["A1"].font = "Physics and Chemistry prestige pacing", TITLE
    sm.column_dimensions["A"].width = 6
    sm.column_dimensions["B"].width = 30
    for col in "CDEFGHIJ":
        sm.column_dimensions[col].width = 13
    findings = [
        "Why the game slowed after the first prestige (found 2026-11-11, all three fixes now live):",
        "1. Research costs never got cheaper. Fixed: ResearchService.EffectiveCost applies Memory Resonance "
        "(the per-node repeat-run discount was removed 2026-11-15: discounts come from upgrades only).",
        "2. Assembly Line and Quantum Yield only changed idle earnings. Fixed: they now multiply live "
        "production (ProductionSystem / CollectorSystem).",
        "3. Research timers almost never gate progress (Plan col U); the wait is the entropy grind between "
        "unlocks (Plan col R). Entropy Surge (10 min of income, 15 min cooldown, 8/day) shipped to soften it.",
        "4. ✦ per run grows slowly (log formula). Columns below come from Plan; flip Inputs!Wired / "
        "LiveBonuses to 0 to compare with the pre-fix build (cols 'pre-fix').",
        "5. r1 (2026-12-01): the plan follows the Item Timeline walls (Oxygen, Sodium, Silicon) and leaves out "
        "improvement research (#641, optional). With the 5 s opening chain (#645), Ignition Drive (col AJ) "
        "halves run 2's active hours (2.1 h to 1.1 h) and brings the Silicon wall from day 3.5 to day 2.6.",
        "6. P6 (2026-12-02): runs 10-32 carry the plan through the Chemistry walls to ATP: ~174 active h, ~28 days "
        "with ads (Item Timeline: Chemistry capstone at day 30). Walls barely break: ✦ a run grows only 156 to "
        "279 while world-track levels cost 95 to 1,300, so a repeat buys about one level and cuts the run ~5%. "
        "Runs reach 8-10 active h from Copper on, gaps pass 60 min from Copper (spallation_11), and ATP "
        "(energy_currency) is a single 6 h grind. Python: prestige_plan.py --report.",
        "7. P6 C (2026-12-02): past Silicon a straight run to ATP (~60 h) beat prestiging (~174 h), so walls are "
        "now upgrade-gated (scripts/wall_gates.py): a wall's research needs prestige shop levels (Plan col AO "
        "LOCKED otherwise), and ATP, Copper and decay_branches were repriced for ~45 min gaps. Runs 10-24 reach "
        "ATP in ~161 active h, ~25.7 days with ads (timeline: day 30); every Chemistry-era gap is under 55 min. "
        "Runs from Copper on are 11-12 active h each.",
        "8. Past ATP (2026-12-02, runs 25-34, Deep Physics left out as optional): the Megastructure's research "
        "lands on ~day 96 (timeline first clear ~91), ~614 active h in all, but walls are still economic: single "
        "grinds of 5-19 h (Biology Lab 306 min, Multicellular Life up to 559, Metamaterials 901, Gravitics 1,147) "
        "and runs of 23-91 active h. With Deep Physics (--deep), Island of Stability is a ~105 h grind in every "
        "run and the first clear slips to ~day 260.",
        "9. P6 F (2026-12-02): the later walls are upgrade-gated as well (Prokaryotic Cell to Dyson Node) and 19 "
        "Biology/Engineering research repriced for ~50 min gaps. Runs 25-42 reach the Megastructure's "
        "research on ~day 80 (timeline ~91), ~512 active h in all; runs past ATP are 13-24 active h and every "
        "later gap is 50-54 min except base_metals (68, held at its prerequisite's price).",
    ]
    for i, text in enumerate(findings):
        c = sm.cell(row=3 + i, column=1, value=text)
        c.font = BOLD if i == 0 else BLACK
        c.alignment = WRAP
        sm.merge_cells(start_row=3 + i, start_column=1, end_row=3 + i, end_column=10)
        sm.row_dimensions[3 + i].height = 15 if i == 0 else 30
    hr = 3 + len(findings) + 1
    labels = ["Run", "Prestige after", "Active h", "Active h pre-fix", "Longest gap (min)",
              "Gap check", "✦ earned", "Days (no ads)", "Days with ads", "Days pre-fix"]
    src = ["A", "B", "P", "Q", "R", "T", "X", "AD", "AE", "AG"]
    for c, label in enumerate(labels, 1):
        cell = sm.cell(row=hr, column=c, value=label)
        cell.font, cell.fill, cell.alignment = HDR, HDR_FILL, CENTER
    sm.row_dimensions[hr].height = 32
    fm = {"P": "0.0", "Q": "0.0", "R": "0", "X": "#,##0", "AD": "0.0", "AE": "0.0", "AG": "0.0"}
    for i in range(len(PLAN)):
        R = p0 + i
        for c, col in enumerate(src, 1):
            cell = sm.cell(row=hr + 1 + i, column=c, value=f"=Plan!{col}{R}")
            cell.font = GREEN
            if col in fm:
                cell.number_format = fm[col]
    trs = hr + 1 + len(PLAN)
    sm.cell(row=trs, column=2, value="Total").font = BOLD
    for c, col in ((3, "P"), (4, "Q"), (7, "X"), (8, "AD"), (9, "AE"), (10, "AG")):
        cell = sm.cell(row=trs, column=c, value=f"=Plan!{col}{tr}")
        cell.font = Font(name=F, bold=True, color="008000")
        cell.number_format = "#,##0" if col == "X" else "0.0"
    legend = trs + 2
    sm.cell(row=legend, column=1, value="How to use").font = BOLD
    for i, text in enumerate([
        "Edit yellow cells only: global levers on Inputs, per-run targets and upgrade levels on Plan.",
        "Blue text = typed value, black = formula, green = pulled from another sheet.",
        "Research numbers are regenerated from the game data by: python scripts/prestige_plan.py "
        "(overwrites this file).",
    ]):
        c = sm.cell(row=legend + 1 + i, column=1, value=text)
        c.font = BLACK
        sm.merge_cells(start_row=legend + 1 + i, start_column=1, end_row=legend + 1 + i, end_column=10)

    for ws in wb.worksheets:
        ws.sheet_view.showGridLines = ws.title not in ("Summary", "Ads", "Tests")
        for row in ws.iter_rows():
            for cell in row:
                if cell.font and cell.font.name != F:
                    cell.font = Font(name=F, bold=cell.font.bold, italic=cell.font.italic,
                                     color=cell.font.color, size=cell.font.sz)

    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    wb.save(OUT)
    print(OUT)
    write_html(curve, inputs)
    write_snapshots(curve, inputs)


if __name__ == "__main__":
    if "--report" in sys.argv:
        report()
    elif "--snapshots" in sys.argv:
        _curve, _cfg = load_curve()
        write_snapshots(_curve, input_rows(_cfg))
    else:
        build()
