"""Research tracks and improvement lines (#641, r1).

Main = the progression line (new items, buildings, worlds, Chemistry cycles). Improvement = an optional boost, shown
on the Research panel's Improvements tab. Improvements come in LINES of small steps (decided 2026-12-01):

    Transportation I-X     +20% belt speed each (x3 at X)              ConveyorSpeed
    Surplus Containment I-V  opens building capacity level 2..6         CapacityLevel
    Overpasses I-V         span 4, 6, 8, 10, 12 tiles                   OverpassSpan
    Appraisal I-X          +20% item value each (x3 at X)               ItemValue
    Grid Expansion I-IV    buildable area 14x14 -> 16, 18, 20, then the whole 22x22 map   BuildArea
                           (one line per world since P6: Physics, Chemistry, Biology, Metallurgy, Engineering)
    ATP Reserves I-V       +5 ATP on the Biology map each (10 to 35)     AtpCapacity

Level n costs first x growth^(n-1), so every run buys the early levels and the top of a line waits for prestige
upgrades. Timers: 15 min x 1.3 per level, capped at 4 h. Lines are "planned" + "advances_curve": false, so
rebalance_curve.py never reprices them. Level 1 keeps the old node's id (saves, tree positions).

    python scripts/research_tracks.py           # write the lines into game_data.json
    python scripts/research_tracks.py --check   # print the plan, exit 1 if game_data.json differs
"""
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from gamedata_edit import GameData  # noqa: E402

ROMAN = ["I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X"]
FLOOR_SECONDS = 15 * 60
TIMER_GROWTH = 1.3
TIMER_CAP = 4 * 3600

# id(level) -> research id. Level 1 is the existing node.
LINES = [
    dict(key="transportation", name="Transportation", levels=10, first=81_600, growth=1.6,
         ids=lambda n: f"transportation_{n}", prereq="automation_i", effect="ConveyorSpeed",
         value=lambda n: 0.2,
         desc=lambda n: f"Belts run {100 + 20 * n}% as fast as at the start of the run "
                        f"({2 * (1 + 0.2 * n):.1f} items/s per belt)."),
    dict(key="containment", name="Surplus Containment", levels=5, first=139_000, growth=2.0,
         ids=lambda n: "surplus_containment" if n == 1 else f"surplus_containment_{ROMAN[n - 1].lower()}",
         prereq="automation_i", effect="CapacityLevel", value=lambda n: 1,
         desc=lambda n: (f"Buildings can raise their output and input capacity to level {n + 1}: automated "
                         "production keeps stockpiling instead of stalling when buffers fill.") if n == 1
         else f"Buildings can raise their output and input capacity to level {n + 1}."),
    dict(key="overpasses", name="Overpasses", levels=5, first=600_000, growth=2.0,
         ids=lambda n: "overpasses" if n == 1 else f"overpasses_{ROMAN[n - 1].lower()}",
         prereq="transportation_2", effect="OverpassSpan", value=lambda n: 4 if n == 1 else 2,
         desc=lambda n: ("Raise a belt over others. While drawing a belt, tap Up to lay the next straight stretch "
                         "as an overpass that crosses up to 4 tiles of belts.") if n == 1
         else f"Overpasses cross up to {2 + 2 * n} tiles."),
    dict(key="appraisal", name="Appraisal", levels=10, first=81_600, growth=1.6,
         ids=lambda n: f"appraisal_{n}", prereq="fusion_i", effect="ItemValue", value=lambda n: 0.2,
         desc=lambda n: f"Every item is worth {100 + 20 * n}% of its base price: the Demon, surplus sales and "
                        "net worth all pay more."),
    dict(key="expansion", name="Grid Expansion", levels=4, first=1_500, growth=4.0,
         ids=lambda n: f"grid_expansion_{n}", prereq="automation_i", effect="BuildArea", value=lambda n: 1,
         desc=lambda n: _expansion_desc(n)),
]


def _expansion_desc(n):
    return (f"Build on a {14 + 2 * n}x{14 + 2 * n} area of this world's map (one more tile on each side)."
            if n < 4 else "Build on the whole 22x22 map of this world.")


# Per-world Grid Expansion (P6, 2026-12-02): a world's build area grows only with research tagged with that world
# (BuildAreaRules.RingsIn), and a world with a line starts on the 14x14. Level 1 costs just over the world's entry
# research (research never costs less than its prerequisite, ProgressionBalanceTests); Chemistry grows x4 a level
# like Physics (its research spans 192K to 884M), the later worlds x2 so level IV stays within the world's own
# research range. Prerequisite = the research that opens the world (or its first one).
WORLD_EXPANSIONS = [
    ("chemistry", "world_chemistry", "chemistry_lab", "chemistry_entry", "Chemistry", 200_000, 4.0),
    # Re-derived in P6 F after the later worlds' entry research was repriced (scripts/wall_gates.py REPRICE).
    ("biology", "world_biology", "biology_lab", "bio_cells", "Biology", 170_000_000, 2.0),
    ("metallurgy", "world_metallurgy", "ore_prospecting", "metallurgy_ores", "Materials", 6_000_000_000, 2.0),
    ("engineering", "world_engineering", "circuitry", "engineering_components", "Engineering",
     100_000_000_000, 2.0),
]
for _key, _world, _prereq, _block, _branch, _first, _growth in WORLD_EXPANSIONS:
    LINES.append(dict(key=f"expansion_{_key}", name="Grid Expansion", levels=4, first=_first, growth=_growth,
                      ids=lambda n, k=_key: f"grid_expansion_{k}_{n}", prereq=_prereq, effect="BuildArea",
                      value=lambda n: 1, desc=_expansion_desc, world=_world, block=_block, branch=_branch))
LINES.append(dict(key="atp_reserves", name="ATP Reserves", levels=5, first=150_000_000, growth=1.6,
                  ids=lambda n: f"atp_reserves_{n}", prereq="biology_lab", effect="AtpCapacity", value=lambda n: 5,
                  desc=lambda n: f"Up to {10 + 5 * n} ATP can float on the Biology map.",
                  world="world_biology", block="bio_cells", branch="Biology"))
# Physics lattice L3 (owner 2026-12-05): each level lets a Fusion Reactor stack one layer higher (2 to 5); reset on
# prestige with the buildings, so a stack never outlives its research. After the CNO cycle, the first rung pair a
# stack can fold (Beryllium from Oxygen from Carbon). Stacked recipes: scripts/stack_recipes.py.
LINES.append(dict(key="fusion_stacking", name="Fusion Stacking", levels=4, first=400_000, growth=3.0,
                  ids=lambda n: f"fusion_stacking_{n}", prereq="cno_cycle", effect="FusionStack", value=lambda n: 1,
                  desc=lambda n: (f"Build a Fusion Reactor on top of another: a stack of up to {n + 1} works the "
                                  f"rungs below as one building, in 80% of their time.") if n == 1
                  else f"Fusion Reactor stacks up to {n + 1} high.",
                  block="first_fusion", branch="Astrophysics"))
# Lattice L4: the Spallation Chamber (cap 5) after the first spallation node, and the Decay Chamber after Heavy
# Elements. The owner's Decay cap is 6, but U -> Th -> Ra -> Rn -> Po -> Pb is five steps, so its line stops at 5 high.
LINES.append(dict(key="spallation_stacking", name="Spallation Stacking", levels=4, first=5_000_000, growth=3.0,
                  ids=lambda n: f"spallation_stacking_{n}", prereq="spallation_1", effect="SpallationStack",
                  value=lambda n: 1,
                  desc=lambda n: (f"Build a Spallation Chamber on top of another: a stack of up to {n + 1} chips "
                                  f"{n + 1} protons off in one go, in 80% of the steps' time.") if n == 1
                  else f"Spallation Chamber stacks up to {n + 1} high.",
                  block="metal_descent", branch="Nuclear"))
LINES.append(dict(key="decay_stacking", name="Decay Stacking", levels=4, first=2_000_000, growth=3.0,
                  ids=lambda n: f"decay_stacking_{n}", prereq="heavy_elements", effect="DecayStack",
                  value=lambda n: 1,
                  desc=lambda n: (f"Build a Decay Chamber on top of another: a stack of up to {n + 1} lets "
                                  f"{n + 1} decays happen inside, in 80% of their time.") if n == 1
                  else f"Decay Chamber stacks up to {n + 1} high.",
                  block="actinide_descent", branch="Nuclear"))
SINGLE_IMPROVEMENTS = {"gas_compression"}   # Chemistry; one node, the 15 min floor


def timer(level):
    return int(min(TIMER_CAP, round(FLOOR_SECONDS * TIMER_GROWTH ** (level - 1))))


def cost(line, level):
    c = line["first"] * line["growth"] ** (level - 1)
    digits = len(str(int(c))) - 3          # keep 3 significant figures, like the curve scripts
    return int(round(c, -digits)) if digits > 0 else int(round(c))


def planned_nodes(d):
    """research id -> the full node each line level should be."""
    by_id = {r["id"]: r for r in d["research"]}
    out = {}
    for line in LINES:
        template = by_id.get(line["ids"](1)) or by_id["transportation_1"]
        for n in range(1, line["levels"] + 1):
            rid = line["ids"](n)
            node = dict(by_id.get(rid) or {k: v for k, v in template.items()})
            node.update({
                "id": rid,
                "display_name": f"{line['name']} {ROMAN[n - 1]}",
                "description": line["desc"](n),
                "prerequisites": [line["prereq"]] if n == 1 else [line["ids"](n - 1)],
                "depth_in_tree": ((out.get(line["prereq"]) or by_id.get(line["prereq"], {})).get("depth_in_tree", 0) or 0) + n,
                "cost_base_currency": cost(line, n),
                "cost_prestige_currency": 0,
                "duration_seconds": timer(n),
                "effects": [{"type": line["effect"], "value": line["value"](n)}],
                "unlocks_items": [], "unlocks_recipes": [], "unlocks_buildings": [],
                "unlocks_grid_expansion": False, "unlocks_research": [],
                "resets_on_prestige": True,
                "block": line.get("block") or template.get("block", "foundations"),
                "branch": line.get("branch") or template.get("branch"),
                "world": line.get("world", "world_physics"),
                "advances_curve": False,
                "planned": True,
                "track": "improvement",
            })
            node.pop("cost_multiplier", None)
            node.pop("_comment", None)
            out[rid] = node
    return out


# Surplus Containment IV and V open capacity levels 5 and 6. Buildings that reach level 4 get two more levels on the
# pattern of the first four: output buffer x5, input buffer x4, price x4 a level. Buildings that stop at 3 keep 3.
CAPACITY_TOP = 6
INT_MAX = 2**31 - 1


def extend_capacity(b):
    """A copy of building b's capacity tracks extended to CAPACITY_TOP; None when b needs nothing."""
    changes = {}
    for key, cap, mult in (("storage_upgrade_levels", "max_output_items", 5), ("input_upgrade_levels", "max_input_items", 4)):
        levels = [dict(x) for x in (b.get(key) or [])]
        if not levels or levels[-1]["level"] < 4:
            continue
        while levels[-1]["level"] < CAPACITY_TOP:
            last = levels[-1]
            if last["cost_base_currency"] * 4 > INT_MAX:   # BuildingSO upgrade prices are C# int
                break
            levels.append({"level": last["level"] + 1, cap: last[cap] * mult,
                           "cost_base_currency": last["cost_base_currency"] * 4, "cost_prestige_currency": 0})
        if levels != b.get(key):
            changes[key] = levels
    return changes or None


def main():
    g = GameData()
    d = json.loads(g.text)
    plan = planned_nodes(d)

    for line in LINES:
        print(f"{line['name']}:")
        for n in range(1, line["levels"] + 1):
            node = plan[line["ids"](n)]
            print(f"  {node['display_name']:26} {node['cost_base_currency']:>14,}e  {node['duration_seconds'] // 60:4d} min")

    have = {r["id"]: r for r in d["research"]}
    diffs = [rid for rid, node in plan.items() if have.get(rid) != node]
    for r in d["research"]:
        want = "improvement" if r["id"] in SINGLE_IMPROVEMENTS else None
        if want and (r.get("track") != want or r.get("duration_seconds") != FLOOR_SECONDS):
            diffs.append(r["id"])
    capacity = {b["id"]: c for b in d["buildings"] if (c := extend_capacity(b))}
    diffs += [f"building {bid}" for bid in capacity]
    if "--check" in sys.argv:
        for x in diffs: print("differs:", x)
        sys.exit(1 if diffs else 0)

    prev = "overpasses_ii"   # new nodes go after the last one written, starting with the existing lines
    for line in LINES:
        for n in range(1, line["levels"] + 1):
            rid = line["ids"](n)
            if g.has("research", rid):
                g.put("research", plan[rid])
            else:
                g.insert_after("research", prev, plan[rid])
            prev = rid
    for rid in SINGLE_IMPROVEMENTS:
        g.update("research", rid, track="improvement", duration_seconds=FLOOR_SECONDS)
    for bid, changes in capacity.items():
        g.update("buildings", bid, **changes)
    g.save()
    print(f"{len(diffs)} research and buildings written")


if __name__ == "__main__":
    main()
