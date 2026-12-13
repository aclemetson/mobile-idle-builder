"""Crew economy simulator for the Engineering world (plan: docs/agents/tasks/feature-metallurgy-workers.md, branch
docs/crew-plan; the file name is historical: Metallurgy and Engineering are one crew world since 2026-12-08).

One run on the proposed crew system (money, payroll, workers, trucks, transporters, builders, a coal power plant),
from entering the world (Metal Foundry / ore_prospecting done) through metalworking and the Engineering assemblies to
the prestige point, and on to the megastructure (target "megastructure": the Dyson Sphere's 5 stages), in 1 s steps.
Compared against today's timing from scripts/prestige_plan.py (entropy, belts, 5 buildings + managers).

    python scripts/crew_sim/crew_sim.py              # baseline run, sensitivity, baseline.json + crew_sim.html
    python scripts/crew_sim/crew_sim.py --no-html    # skip the page

Plain Python 3, stdlib only (prestige_plan.py is imported for today's baseline; it needs openpyxl, which is
optional here: without it the baseline section is skipped). The same model runs in JS in crew_sim_engine.js;
check_parity.js compares the two.

Every value the plan or game data does not fix is marked "assumed" in PARAMS and exposed as a slider on the page.
"""
import json
import math
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
GAME_DATA = os.path.join(ROOT, "Assets", "Data", "game_data.json")
W = "world_metallurgy"

# ── Parameters: key, label, default, min, max, step, unit, group, source ("plan", "game", "assumed", "derived", "anim" = from the worker walk animation)
PARAMS = [
    # Money
    ("moneyScale", "Entropy per $ (item values and research convert at this rate)", 1e5, 1e4, 1e6, 1e4, "e/$", "Money", "assumed"),
    ("seedGrant", "Seed grant at run start", 2000, 0, 10000, 100, "$", "Money", "assumed"),
    ("payday", "Payday interval", 60, 20, 300, 10, "s", "Money", "plan"),
    ("incomeWindow", "Net income: rolling window", 5, 1, 15, 1, "paydays", "Money", "assumed"),
    ("hireMargin", "Hire gate margin over the new salary", 0.10, 0, 1, 0.05, "x", "Money", "assumed"),
    ("reservePaydays", "Cash kept back before buying (policy)", 2, 0, 10, 0.5, "paydays", "Money", "assumed"),
    # Salaries (L1, $ per payday)
    ("sal_miner", "Miner salary (L1)", 15, 1, 60, 1, "$/payday", "Salaries", "assumed"),
    ("sal_smelter", "Smelter salary (L1)", 25, 1, 60, 1, "$/payday", "Salaries", "assumed"),
    ("sal_forger", "Forger salary (L1)", 30, 1, 80, 1, "$/payday", "Salaries", "assumed"),
    ("sal_operator", "Operator salary (L1)", 15, 1, 60, 1, "$/payday", "Salaries", "assumed"),
    ("sal_transporter", "Transporter salary (L1)", 10, 1, 60, 1, "$/payday", "Salaries", "assumed"),
    ("sal_loader", "Loader salary (L1)", 10, 1, 60, 1, "$/payday", "Salaries", "assumed"),
    ("sal_builder", "Builder salary (L1)", 12, 1, 60, 1, "$/payday", "Salaries", "assumed"),
    ("salaryGrowth", "Salary x per promotion level", 1.25, 1.0, 2.0, 0.05, "x/level", "Salaries", "assumed"),
    # Promotions
    ("promoCost", "Promotion fee (paydays of the new salary)", 10, 0, 50, 1, "paydays", "Promotions", "assumed"),
    ("promoEffect", "Work rate added per promotion level", 1.0, 0, 2.0, 0.05, "+x/level", "Promotions", "assumed"),
    ("maxLevel", "Top promotion level", 5, 1, 5, 1, "level", "Promotions", "plan"),
    # Crew size and planning (2026-12-07: owner wants ~100 workers; research needs delivered goods)
    ("crewCap", "Crew limit (beds in crew quarters; 0 = none)", 100, 0, 400, 10, "workers", "Crew", "plan"),
    ("workRate", "Site work per worker (x one craft at a time)", 2.0, 0.5, 5, 0.25, "x", "Crew", "plan"),
    ("planner", "Player plans whole chains (1) or hires greedily (0)", 1, 0, 1, 1, "flag", "Crew", "policy"),
    ("goodsShare", "Research needs goods worth this share of its $ cost (0 = money only)", 0.1, 0, 3, 0.05, "x", "Research", "plan"),
    ("goodsStartAt", "Start making a research's goods once cash reaches this share of its $ cost (policy)", 0.2, 0, 1, 0.05, "x", "Research", "policy"),
    ("depthBonus", "Item value bonus per chain step", 0.3, 0, 1.5, 0.05, "+x/step", "Money", "plan"),
    # Trucks
    ("orderPremium", "Order premium per chain step above raw ore", 0.10, 0, 0.5, 0.01, "+x/step", "Trucks", "assumed"),
    ("orderSize", "Items per truck order", 20, 1, 100, 1, "items", "Trucks", "assumed"),
    ("orderSpan", "Orders want items within this many chain steps of the newest", 2, 0, 5, 1, "steps", "Trucks", "assumed"),
    ("truckTurnaround", "Truck away time after it leaves", 60, 10, 600, 10, "s", "Trucks", "assumed"),
    ("loadRate", "Loader speed (L1)", 0.5, 0.05, 3, 0.05, "items/s", "Trucks", "assumed"),
    ("loadersPerBay", "Loaders per extra truck bay (1 bay to start)", 2, 1, 6, 1, "loaders", "Trucks", "assumed"),
    # Transport
    ("tSpeed", "Transporter walk speed (L1)", 0.2, 0.05, 1.0, 0.05, "tiles/s", "Transport", "anim"),
    ("tCapacity", "Transporter capacity (L1)", 8, 1, 12, 1, "items/trip", "Transport", "plan"),
    ("baseDistance", "Average one-way trip", 5, 2, 30, 1, "tiles", "Transport", "assumed"),
    ("distPerBuilding", "Trip length added per building", 0.1, 0, 0.5, 0.01, "tiles", "Transport", "assumed"),
    ("bufferUnits", "Stock kept at a consumer before selling the rest", 5, 0, 30, 1, "items", "Transport", "assumed"),
    # Wear and builders
    ("wearRate", "Building wear", 15, 0, 60, 1, "%/h", "Wear", "assumed"),
    ("maintainRate", "Builder repair speed (L1)", 2, 0.2, 10, 0.1, "%/builder-min", "Wear", "assumed"),
    ("buildWork", "Construction work per building", 30, 0, 300, 5, "builder-s", "Wear", "assumed"),
    # Power
    ("evPerOperator", "Power plant eV per operator (L1)", 200, 50, 1000, 10, "eV", "Power", "assumed"),
    ("drawEV", "Furnace draw", 100, 0, 400, 10, "eV", "Power", "game"),
    ("drawEVElectro", "Electrolysis cell draw", 300, 0, 1000, 10, "eV", "Power", "assumed"),
    ("drawEVAntimatter", "Antimatter Lab draw", 500, 0, 2000, 10, "eV", "Power", "assumed"),
    ("coalUse", "Coal burned per 100 eV supplied", 0.3, 0, 3, 0.05, "coal/min", "Power", "assumed"),
    ("plantSlots", "Operator slots per power plant", 3, 1, 8, 1, "slots", "Power", "assumed"),
    ("plantCost", "Extra power plant cost", 5000, 0, 50000, 500, "$", "Power", "assumed"),
    # Buildings
    ("slotsPerBuilding", "Job slots per building", 2, 1, 6, 1, "slots", "Buildings", "assumed"),
    ("cost_assembly_line", "Assembly Line cost (2x the alloy forge)", 30000, 1000, 200000, 1000, "$", "Buildings", "assumed"),
    ("cost_clean_room", "Clean Room cost (2.5x the fab)", 50000, 1000, 300000, 1000, "$", "Buildings", "assumed"),
    ("cost_antimatter_lab", "Antimatter Lab cost (4x the fab)", 80000, 1000, 500000, 1000, "$", "Buildings", "assumed"),
    ("buildingCostScale", "Building cost scale (x the cost table)", 1.0, 0.1, 5, 0.1, "x", "Buildings", "assumed"),
    ("buildingGrowth", "Cost x per building of a type", 1.3, 1.0, 2.0, 0.05, "x", "Buildings", "game"),
    ("growthPerRecipe", "Cost growth counted per recipe (1) or per building type (0, today's rule)", 1, 0, 1, 1, "flag", "Buildings", "assumed"),
    ("paybackMax", "Buy a building only if it pays back within (policy)", 30, 5, 240, 5, "min", "Buildings", "assumed"),
    ("spareFactor", "Payback limit x this while cash sits idle waiting on research (policy)", 2, 1, 10, 0.5, "x", "Buildings", "assumed"),
    # Research
    ("researchCostScale", "Research cost scale (x entropy cost / moneyScale)", 1.0, 0.1, 5, 0.05, "x", "Research", "assumed"),
    ("researchTimerScale", "Research timer scale", 1.0, 0, 3, 0.1, "x", "Research", "game"),
    # Megastructure (Dyson Sphere) and the Biology supply truck
    ("supplyPrice", "Ecosystem price at the supply truck (x its value at moneyScale)", 1.0, 0, 5, 0.1, "x", "Megastructure", "assumed"),
    ("supplyBatch", "Ecosystems per supply truck trip", 10, 1, 100, 1, "items", "Megastructure", "assumed"),
    ("supplyTrip", "Supply truck round trip", 300, 30, 3600, 30, "s", "Megastructure", "assumed"),
    ("stageBuildWork", "Builder work to put up one megastructure stage", 1800, 0, 36000, 300, "builder-s", "Megastructure", "assumed"),
    ("outCap", "Output stock a building stops at while the megastructure goes up (+ the parts still needed)", 20, 1, 200, 1, "items", "Megastructure", "assumed"),
    ("sphereShare", "Share of the free crew put on megastructure parts (policy)", 1.0, 0, 1, 0.05, "x", "Megastructure", "policy"),
    # Veins
    ("tapRate", "Vein taps per minute when short of cash", 6, 0, 30, 1, "ores/min", "Veins", "assumed"),
    ("veinPrice", "Spot sale price: vein taps and goods no order wants (x list)", 0.8, 0, 2, 0.05, "x", "Veins", "assumed"),
    ("tapBelowPaydays", "Tap when cash is below", 3, 0, 20, 0.5, "paydays", "Veins", "assumed"),
    # Prestige
    ("prestigeConv", "Net worth (e) per $ of lifetime money", 3000, 500, 1e5, 500, "e/$", "Prestige", "plan"),
    ("workMult", "Prestige-shop speed on site work (Assembly x Quantum Y x Furnace Heat)", 1.82, 1, 4, 0.01, "x", "Prestige", "derived"),
    ("horizon", "Policy horizon for hire-vs-promote", 60, 5, 300, 5, "paydays", "Policy", "assumed"),
    ("decisionInterval", "Policy acts every", 5, 1, 60, 1, "s", "Policy", "assumed"),
    ("maxHours", "Stop the run after", 48, 4, 200, 1, "h", "Policy", "assumed"),
]
DEFAULTS = {p[0]: p[2] for p in PARAMS}
ROLES = ["miner", "smelter", "forger", "operator", "transporter", "loader", "builder"]
SUPPORT = ["operator", "transporter", "loader", "builder"]

# Buildings of the split Materials Forge (plan C3; owner 2026-12-08: 6 grouped buildings, not one per step). Each
# grouped building costs what its first recipe's building cost before; the x1.3 growth per building of a type now
# counts every building of the group. Costs in $ are assumed.
BUILDINGS = {
    "harvester": 300,
    "roaster": 1500,            # iron oxide, alumina
    "blast_furnace": 3000,      # pig iron, copper, silicon
    "rolling_mill": 4000,       # steel, copper wire
    "electrolysis_cell": 6000,  # aluminium ingot
    "alloy_forge": 15000,       # titanium alloy, carbon fibre, superconductor, metamaterial
    "fab": 20000,               # semiconductor wafer, aerogel
    # Engineering assemblies (C11a, 2026-12-08): costs are the assumed cost_* sliders, scaled from the alloy forge / fab
    "assembly_line": 30000, "clean_room": 50000, "antimatter_lab": 80000,
}

# Crew recipe chain. game: from game_data.json; split: one game recipe split in two (craft time halved each, assumed).
# (id, output, inputs, craft s or None = from game, role, building, unlocking research, powered, source)
CHAIN = [
    ("mine_hematite", "hematite", [], None, "miner", "harvester", "start", 0, "game collect_hematite"),
    ("mine_coal", "coal", [], None, "miner", "harvester", "start", 0, "game collect_coal"),
    ("mine_silica", "silica", [], None, "miner", "harvester", "start", 0, "game collect_silica"),
    ("mine_bauxite", "bauxite", [], None, "miner", "harvester", "base_metals", 0, "game collect_bauxite"),
    ("mine_chalcopyrite", "chalcopyrite", [], None, "miner", "harvester", "base_metals", 0, "game collect_chalcopyrite"),
    ("mine_rutile", "rutile", [], None, "miner", "harvester", "base_metals", 0, "game collect_rutile"),
    ("iron_oxide", "iron_oxide", [("hematite", 2)], None, "smelter", "roaster", "roasting", 1, "game"),
    ("pig_iron", "pig_iron", [("iron_oxide", 3), ("coal", 1)], 150, "smelter", "blast_furnace", "steelmaking", 1,
     "split of game steel (300 s): new item, assumed"),
    ("steel", "steel", [("pig_iron", 1)], 150, "forger", "rolling_mill", "steelmaking", 1, "split of game steel"),
    ("alumina", "alumina", [("bauxite", 2)], 120, "smelter", "roaster", "electrolysis", 1,
     "split of game aluminium_ingot (240 s): new item, assumed"),
    ("aluminium_ingot", "aluminium_ingot", [("alumina", 1)], 120, "smelter", "electrolysis_cell", "electrolysis", 2,
     "split of game aluminium_ingot"),
    ("copper", "copper", [("chalcopyrite", 2)], 120, "smelter", "blast_furnace", "electrolysis", 1,
     "split of game copper_wire (240 s): new item, assumed"),
    ("copper_wire", "copper_wire", [("copper", 1)], 120, "forger", "rolling_mill", "electrolysis", 1,
     "split of game copper_wire (hot input: heat not modelled)"),
    ("titanium_alloy", "titanium_alloy", [("rutile", 2), ("aluminium_ingot", 1)], None, "forger", "alloy_forge",
     "light_alloys", 1, "game"),
    ("carbon_fiber", "carbon_fiber", [("coal", 4)], None, "forger", "alloy_forge", "light_alloys", 1, "game"),
    ("silicon", "silicon", [("silica", 4), ("coal", 1)], 300, "smelter", "blast_furnace", "semiconductors", 1,
     "split of game semiconductor_wafer (600 s), coal added per plan: new item, assumed"),
    ("semiconductor_wafer", "semiconductor_wafer", [("silicon", 1)], 300, "forger", "fab", "semiconductors", 1,
     "split of game semiconductor_wafer"),
    ("aerogel", "aerogel", [("silica", 3)], None, "forger", "fab", "semiconductors", 1, "game"),
    ("superconductor", "superconductor", [("copper_wire", 2), ("titanium_alloy", 1)], None, "forger", "alloy_forge",
     "superconductors", 1, "game"),
    ("metamaterial", "metamaterial", [("superconductor", 2), ("semiconductor_wafer", 2)], None, "forger",
     "alloy_forge", "metamaterials", 1, "game"),
    # Engineering (world_engineering): unlock None = the game recipe's required_research; power 3 = Antimatter Lab draw.
    # Forgers run every assembly line (7 roles stay). Inputs and craft times are read from game data (assert below).
    ("circuit_board", "circuit_board", [("semiconductor_wafer", 1), ("copper_wire", 2)], None, "forger",
     "assembly_line", None, 1, "game"),
    ("plasma_containment_ring", "plasma_containment_ring", [("superconductor", 2), ("titanium_alloy", 2)], None,
     "forger", "assembly_line", None, 1, "game"),
    ("orbital_frame", "orbital_frame", [("titanium_alloy", 3), ("carbon_fiber", 2), ("steel", 2)], None, "forger",
     "assembly_line", None, 1, "game"),
    ("quantum_processor", "quantum_processor", [("circuit_board", 2), ("superconductor", 1)], None, "forger",
     "clean_room", None, 1, "game"),
    ("antimatter_cell", "antimatter_cell", [("plasma_containment_ring", 1), ("aerogel", 2)], None, "forger",
     "antimatter_lab", None, 3, "game"),
    ("graviton_lens", "graviton_lens", [("metamaterial", 2), ("quantum_processor", 1)], None, "forger",
     "clean_room", None, 1, "game"),
    ("dyson_node", "dyson_node", [("graviton_lens", 1), ("orbital_frame", 1), ("antimatter_cell", 1),
                                  ("ecosystem", 1)], None, "forger", "assembly_line", None, 1,
     "game (ecosystem comes by the Biology supply truck)"),
]
ENG_RECIPES = {"circuit_board", "plasma_containment_ring", "orbital_frame", "quantum_processor", "antimatter_cell",
               "graviton_lens", "dyson_node"}
# Items nobody in the crew makes: bought from another world's stock (Biology) by supply truck.
SUPPLY = {"ecosystem"}
# Goods each research needs delivered to the lab before its timer starts: the newest product of the step before.
RESEARCH_GOODS = {"base_metals": "hematite", "roasting": "chalcopyrite", "steelmaking": "iron_oxide",
                  "electrolysis": "steel", "light_alloys": "aluminium_ingot", "semiconductors": "titanium_alloy",
                  "superconductors": "semiconductor_wafer", "metamaterials": "superconductor",
                  # Engineering: the newest product of the research before (circuitry unlocks two: the later one)
                  "circuitry": "metamaterial", "containment": "quantum_processor",
                  "structures": "plasma_containment_ring", "antimatter": "orbital_frame",
                  "gravitics": "antimatter_cell", "dyson_engineering": "graviton_lens"}
RESEARCH_ORDER = ["base_metals", "roasting", "steelmaking", "electrolysis", "light_alloys", "semiconductors",
                  "superconductors", "metamaterials", "circuitry", "containment", "structures", "antimatter", "gravitics",
                  "dyson_engineering"]
# Targets: the runs in prestige_plan.PLAN (0-based index) that prestige after these research. What "today" means for
# each (today_baseline): the plan run's Metallurgy+Engineering segment, i.e. every curve node after ore_prospecting up
# to and including the target (ore_prospecting itself is the entry research, paid before the crew run starts). The
# curve order there is base_metals ... metamaterials, circuitry ... dyson_engineering, the same as RESEARCH_ORDER, so
# the crew run and today's run walk the same nodes. Today's Engineering is entered differently from Metallurgy: its
# nodes are paid by world 5 (Precision track, +10% output per level) and its research timers are 3600 s, not 2400 s.
# "megastructure" is not a plan row: it reuses dyson_engineering's run (index 41) and goes on to build the 5 stages,
# which today's plan does not model (no today baseline for the stages; Ascension is not in the plan either).
TARGET_IDS = ("electrolysis", "superconductors", "antimatter", "gravitics", "dyson_engineering")


def plan_targets(plan):
    """Each target's first run in prestige_plan.PLAN (0-based), for targets the plan prestiges after."""
    out = {}
    for t in TARGET_IDS:
        i = next((i for i, row in enumerate(plan) if row[0] == t), None)
        if i is not None:
            out[t] = i
    return out
MEGA = "megastructure"
NEW_ITEM_FACTOR = 1.3


def load_data():
    """Items, recipes and research for the crew chain, from game_data.json."""
    g = json.load(open(GAME_DATA, encoding="utf-8"))
    val = {i["id"]: float(i.get("base_sell_value") or 0) for i in g["items"]}
    names = {i["id"]: i.get("display_name") or i["id"] for i in g["items"]}
    grec = {r["id"]: r for r in g["recipes"]}
    gres = {r["id"]: r for r in g["research"]}
    recipes, items, derived = [], {}, {}
    depth = {s: 0 for s in SUPPLY}
    for s in SUPPLY:
        assert val.get(s, 0) > 0, s
    for rid, out, ins, craft, role, bld, unlock, powered, src in CHAIN:
        if craft is None:
            gid = "collect_" + out if rid.startswith("mine_") else rid
            craft = float(grec[gid]["base_craft_time"])
            game_ins = [(x["item"], x["quantity"]) for x in grec[gid]["inputs"]]
            assert sorted(game_ins) == sorted(ins), (rid, game_ins, ins)
        if unlock is None:      # the research that unlocks the recipe, from game data
            unlock = grec[rid]["required_research"]
            assert unlock in RESEARCH_ORDER, (rid, unlock)
        v_in = sum(val[i] * q for i, q in ins)
        # new items, and game items whose id collides with a cheaper item elsewhere (Physics copper / silicon atoms)
        if out not in val or val[out] <= 0 or (ins and val[out] < v_in):
            v = v_in * NEW_ITEM_FACTOR
            val[out] = v
            derived[out] = v
            names.setdefault(out, out.replace("_", " ").title())
        d = 0 if not ins else 1 + max(depth[i] for i, _ in ins)
        depth[out] = d
        recipes.append({"id": rid, "out": out, "ins": [[i, q] for i, q in ins], "craft": craft, "role": role,
                        "bld": bld, "unlock": unlock, "power": powered, "depth": d, "src": src,
                        "eng": 1 if rid in ENG_RECIPES else 0})
    for r in recipes:
        items[r["out"]] = {"id": r["out"], "name": names.get(r["out"], r["out"]), "e": val[r["out"]],
                           "depth": depth[r["out"]], "assumed": r["out"] in derived}
    for x in sorted(SUPPLY):
        items[x] = {"id": x, "name": names.get(x, x), "e": val[x], "depth": 0, "assumed": False, "supply": 1}
    ms = g["megastructure"]
    assert ms["required_research"] == "dyson_engineering", ms["required_research"]
    stages = [{"id": st["id"], "name": st["display_name"], "costs": [[c["item"], c["quantity"]] for c in st["costs"]],
               "reward": st["reward_type"], "value": float(st["reward_value"])} for st in ms["stages"]]
    for st in stages:
        for it, _ in st["costs"]:
            assert it in items, it
    research = []
    for rid in RESEARCH_ORDER:
        r = gres[rid]
        research.append({"id": rid, "name": r.get("display_name") or rid, "goods": RESEARCH_GOODS.get(rid),
                         "cost_e": float(r["cost_base_currency"]),
                         "timer": float(r["duration_seconds"]),
                         "needs": [[q["upgrade"], q["level"]] for q in (r.get("required_upgrades") or [])]})
    cfg = g["game_config"]
    return {"items": items, "recipes": recipes, "research": research, "buildings": BUILDINGS,
            "megastructure": {"id": ms["id"], "name": ms["display_name"], "stages": stages},
            "pBase": cfg["prestige_base_value"], "pScale": cfg["prestige_currency_scale"],
            "pWall": cfg["prestige_wall_multiplier"], "buildingGrowthGame": cfg["building_purchase_multiplier_t3_plus"],
            "entryResearch": {"id": "ore_prospecting", "cost_e": float(gres["ore_prospecting"]["cost_base_currency"]),
                              "timer": float(gres["ore_prospecting"]["duration_seconds"])}}


def today_baseline():
    """Today's Metallurgy timing per target from prestige_plan.py (entropy + belts + 5 buildings + managers)."""
    sys.path.insert(0, os.path.join(ROOT, "scripts"))
    import prestige_plan as pp
    curve, cfg = pp.load_curve()
    inputs = pp.input_rows(cfg)
    I = {it[0]: it[2] for it in inputs if it[1] is not None}
    rows = pp.simulate(curve, inputs, model_only=True)
    idx = {row[0]: k for k, row in enumerate(curve)}
    out = {}
    for target, run_i in plan_targets(pp.PLAN).items():
        tgt, *lv = pp.PLAN[run_i]
        assert tgt == target, (tgt, target)
        mgr, lv = lv[-1], list(lv[:-1])
        mr, ro, al, qy, echo, head, cap, rate, ign, fy, ne, sp, cat, gm, fh, pr = lv
        N = mgr * (1 + pp.SHOP_STEP * al) * (1 + pp.SHOP_STEP * qy)
        O = 1 - 0.05 * mr
        ro_f = 1 - 0.05 * ro
        world_f = {1: (1 + 0.15 * fy) * (1 + 0.1 * ne), 2: (1 + I["SpringEff"] * 0.2 * sp) * (1 + 0.15 * cat),
                   3: 1 + 0.15 * gm, 4: 1 + 0.15 * fh, 5: 1 + 0.1 * pr}
        nodes = []
        for j in range(idx[target] + 1):
            rid, _, cost, r_rate, r_timer, _, opening, world, _ = curve[j]
            cost *= pp.cost_factor(rid, I)
            earn = (pp.node_seconds(rid, cost, r_rate, opening, world, world_f, ign, I.get("AllWorlds", 0))
                    * O * (1 + I["Overhead"]) / (I["Buildings"] * N))
            nodes.append({"id": rid, "earn_s": earn, "timer_s": r_timer * ro_f, "nw": cost * O * (1 + I["Overhead"])})
        k_op = idx["ore_prospecting"]
        seg = nodes[k_op + 1:]
        active = sum(n["earn_s"] for n in seg)
        op_timer = nodes[k_op]["timer_s"]
        wall = max(0.0, seg[0]["earn_s"] - op_timer)
        for a, b in zip(seg, seg[1:]):
            wall += max(b["earn_s"], a["timer_s"])
        wall += seg[-1]["timer_s"]
        seg_nw = sum(n["nw"] for n in seg)
        run = rows[run_i]
        nw_other = run["nw"] - seg_nw

        def stars(nw):
            return int(int(math.log10(nw / I["PBase"]) * I["PScale"]) * (1 + 0.05 * echo)) if nw >= I["PBase"] * I["PWall"] else 0

        met_stars = run["stars"] - stars(nw_other)
        out[target] = {
            "run": run_i + 1, "levels": dict(zip([u for u, _, _ in pp.UPGRADES], lv)), "managerMult": mgr,
            "workMult": round((1 + pp.SHOP_STEP * al) * (1 + pp.SHOP_STEP * qy) * (1 + 0.15 * fh), 4),
            # Precision (+10% Engineering output per level) speeds the Engineering assemblies only (recipe flag "eng")
            "engMult": round(1 + 0.1 * pr, 4),
            "researchDiscount": O, "timerMult": ro_f, "echo": echo, "fh": fh, "pr": pr,
            "nwOther": nw_other, "thresholdNW": seg_nw, "runNW": run["nw"], "runStars": run["stars"],
            "starsOther": stars(nw_other), "metStars": met_stars,
            "todayActiveH": active / 3600, "todayWallH": wall / 3600, "todayRunActiveH": run["active_h"],
            "todayStarsPerH": met_stars / (active / 3600) if active else 0,
            "nodes": [{"id": n["id"], "earn_h": n["earn_s"] / 3600, "timer_h": n["timer_s"] / 3600} for n in seg],
            "pBase": I["PBase"], "pScale": I["PScale"], "pWall": I["PWall"],
        }
    # The megastructure run: dyson_engineering's plan run, then the 5 stages (no today baseline for the stages)
    if "dyson_engineering" in out:
        out[MEGA] = dict(out["dyson_engineering"])
    return out


# ── The model ─────────────────────────────────────────────────────────────────────────────────────────────────
def simulate(P, D, T, series=True):
    """One crew run. P = params, D = load_data(), T = today's target info (today_baseline()[target]).

    target "megastructure": research to dyson_engineering, then the crew hauls each Dyson Sphere stage's parts to the
    site and builders put the stage up; the run ends at stage 5 (or maxHours).

    Kept deliberately plain (lists, dicts, fixed iteration order) so crew_sim_engine.js mirrors it line for line.
    """
    items, recipes, research = D["items"], D["recipes"], D["research"]
    nR = len(recipes)
    K = P["moneyScale"]
    price = {k: it["e"] / K * (1 + P["depthBonus"]) ** it["depth"] for k, it in items.items()}
    prem = {}
    order_items = []
    supply_items = [k for k, it in items.items() if it.get("supply")]

    def reprice():
        """Orders follow progress: items within orderSpan steps of the newest unlocked one earn list x premium;
        anything older sells on the spot market at veinPrice x list."""
        maxd = 0
        for r in recipes:
            if r["unlock"] in unlocked and r["depth"] > maxd:
                maxd = r["depth"]
        mind = max(0, maxd - P["orderSpan"])
        for k in items:
            d = items[k]["depth"]
            prem[k] = 1 + P["orderPremium"] * d if d >= mind else P["veinPrice"]
        order_items[:] = sorted((k for k in items if not items[k].get("supply")), key=lambda k: -price[k] * prem[k])
        st["minDepth"] = mind
    producer = {r["out"]: i for i, r in enumerate(recipes)}
    proc = sorted(range(nR), key=lambda i: (-recipes[i]["depth"], i))
    lv = T["levels"]
    mega = T["target"] == MEGA
    tgt_id = "dyson_engineering" if mega else T["target"]
    tgt_k = RESEARCH_ORDER.index(tgt_id)
    stages = D["megastructure"]["stages"]
    nstage = len(stages)
    res_cost = [r["cost_e"] / K * P["researchCostScale"] * T["researchDiscount"] for r in research]
    res_timer = [r["timer"] * T["timerMult"] * P["researchTimerScale"] for r in research]
    res_ok = [all(lv.get(u, 0) >= n for u, n in r["needs"]) for r in research]
    goods_qty = [math.ceil(P["goodsShare"] * res_cost[k] / (items[r["goods"]]["e"] / K)) if r["goods"] and P["goodsShare"] > 0
                 else 0 for k, r in enumerate(research)]
    for _k, _r in enumerate(research):          # optional per-research goods quantities (C10b measurements)
        if _r['id'] in P.get('goodsOverride', {}):
            goods_qty[_k] = P['goodsOverride'][_r['id']]
    deliv = [0.0] * len(research)
    deliv_t = {}
    plan_t = {}             # planner target heads per post
    wm0 = P["workMult"] * P["workRate"]
    engm = T.get("engMult", 1.0)
    wmi = [wm0] * nR        # site work per recipe: prestige-shop speed x Precision (assemblies) x stage rewards
    ms_eff = {"out": 0.0, "speed": 0.0, "prestige": 0.0}
    sdel = {}               # parts delivered to the site for the current stage
    stage_t = []            # time each stage was put up
    sup = [0.0, 0.0]        # supply truck: [away s left, ecosystems waiting to be unloaded]
    sup_stat = [0, 0.0]     # trips, $ spent
    diag = {"haulS": 0, "powerS": 0, "ecoS": 0}

    def set_wm():
        for i2 in range(nR):
            wmi[i2] = wm0 * (engm if recipes[i2]["eng"] else 1.0) * (1.0 + ms_eff["out"]) * (1.0 + ms_eff["speed"])
    set_wm()
    slots = int(P["slotsPerBuilding"])
    maxL = int(P["maxLevel"])
    tap_value = (price["hematite"] + price["coal"] + price["silica"]) / 3

    def sal(role, lvl):
        return P["sal_" + role] * P["salaryGrowth"] ** (lvl - 1)

    def wrate(lvl):
        return 1 + P["promoEffect"] * (lvl - 1)

    unlocked = set() if P.get("opTimer", 0) > 0 else {"start"}   # opTimer > 0: Ore Prospecting is still researching at t = 0 (C10b)
    workers = []            # [post, level, seq, striking]; post = recipe index (int) or support role (str)
    seq = [0]
    B = [0] * nR            # finished buildings per recipe
    pending = [0] * nR      # buildings under construction per recipe
    nbuilt = {b: 0 for b in D["buildings"]}
    plants = [1]            # one plant pre-placed (assumed, like the starting Calorimeter)
    plants_pending = [0]
    queue = []              # [recipe index or -1 for plant, work left]
    bays = []               # [loaded units, loaded value, away s]
    stock = {k: 0.0 for k in items}
    st = {"t": 0.0, "money": float(P["seedGrant"]), "life": 0.0, "cond": 100.0, "payT": 0.0, "rev": 0.0,
          "lab": -1, "labLeft": 0.0, "nextRes": 0, "power": 1.0, "minDepth": 0, "deliver": P["planner"] < 0.5,
          "stage": 0, "sWork": float(P["stageBuildWork"]), "best": None}
    hist = []
    started = set()         # roles that have had their first (gate-exempt) hire
    res_time = {}
    res_start = {}
    strikes = []
    out_series = []
    agg = {}

    def recompute():
        a = {"rateW": [0.0] * nR, "rateA": [0.0] * nR, "cntA": [0] * nR, "cntW": [0] * nR}
        for r in SUPPORT:
            a[r + "W"] = 0.0
            a[r + "A"] = 0.0
            a[r + "N"] = 0
        payroll = 0.0
        for w in workers:
            p, l, _, s = w
            rt = wrate(l)
            role = p if isinstance(p, str) else recipes[p]["role"]
            payroll += sal(role, l)
            if isinstance(p, str):
                a[p + "A"] += rt
                a[p + "N"] += 1
                if not s:
                    a[p + "W"] += rt
            else:
                a["rateA"][p] += rt
                a["cntA"][p] += 1
                if not s:
                    a["rateW"][p] += rt
                    a["cntW"][p] += 1
        a["payroll"] = payroll
        agg.clear()
        agg.update(a)

    recompute()
    reprice()

    def total_buildings():
        return sum(B) + plants[0]

    def draw_of(power):
        return P["drawEVAntimatter"] if power == 3 else (P["drawEVElectro"] if power == 2 else P["drawEV"])

    def sphere_on():
        return "dyson_engineering" in unlocked and st["stage"] < nstage

    def stage_ready():
        for it, q in stages[st["stage"]]["costs"]:
            if sdel.get(it, 0.0) < q - 1e-9:
                return False
        return True

    def sphere_need():
        """Parts still to be made: every remaining stage's cost less what the current stage already has on site."""
        need = {}
        for s2 in range(st["stage"], nstage):
            for it, q in stages[s2]["costs"]:
                need[it] = need.get(it, 0.0) + q
        for it in list(need.keys()):
            need[it] -= sdel.get(it, 0.0)
        return need

    def bcost(i):
        if i < 0:
            return P["plantCost"] * P["buildingCostScale"] * P["buildingGrowth"] ** (plants[0] + plants_pending[0] - 1)
        b = recipes[i]["bld"]
        n = B[i] + pending[i] if P["growthPerRecipe"] >= 0.5 else nbuilt[b]
        base = P["cost_" + b] if ("cost_" + b) in P else D["buildings"][b]
        return base * P["buildingCostScale"] * P["buildingGrowth"] ** n

    def value_add(i):
        r = recipes[i]
        v = price[r["out"]] * prem[r["out"]]
        for it, q in r["ins"]:
            v -= q * price[it] * prem[it]
        return v * wmi[i] / r["craft"] - sal(r["role"], 1) / P["payday"]

    def net_income():
        avg = sum(hist) / len(hist) if hist else 0.0
        return avg - agg["payroll"]

    def labor(item, memo):
        if item in memo:
            return memo[item]
        if item in supply_items:      # bought by supply truck: its price is the whole cost
            memo[item] = P["supplyPrice"] * price[item]
            return memo[item]
        r = recipes[producer[item]]
        c = sal(r["role"], 1) / P["payday"] * r["craft"] / wmi[producer[item]]
        for it, q in r["ins"]:
            c += q * labor(it, memo)
        memo[item] = c
        return c

    def fill(post, must):
        """Hire, promote or build for one post. True if an action was taken. must = a shortage that blocks a chain
        (the building is bought whatever its own payback)."""
        site = not isinstance(post, str)
        role = recipes[post]["role"] if site else post
        reserve = P["reservePaydays"] * agg["payroll"]
        s1 = sal(role, 1)
        net = net_income()
        exempt = role not in started
        H = P["horizon"]
        if site:
            free = agg["cntA"][post] < slots * B[post]
            bc = bcost(post)
        elif post == "operator":
            free = agg["operatorN"] < P["plantSlots"] * plants[0]
            bc = bcost(-1)
        else:
            free, bc = True, 0.0
        hire_cpr = s1 * H + (0 if free else bc / slots)
        # promotion candidate: lowest level, oldest
        cand = None
        for w in workers:
            if w[0] == post and w[1] < maxL and (cand is None or w[1] < cand[1]):
                cand = w
        promo_cpr = None
        if cand is not None and P["promoEffect"] > 0:
            dsal = sal(role, cand[1] + 1) - sal(role, cand[1])
            fee = P["promoCost"] * sal(role, cand[1] + 1)
            promo_cpr = (fee + dsal * H) / P["promoEffect"]

        def try_hire():
            if P["crewCap"] > 0 and len(workers) >= P["crewCap"]:
                return False
            if net - s1 * (1 + P["hireMargin"]) < 0 and not exempt:
                return False
            if st["money"] < agg["payroll"] + s1:
                return False
            seq[0] += 1
            workers.append([post, 1, seq[0], False])
            started.add(role)
            recompute()
            return True

        def try_promote():
            if cand is None:
                return False
            dsal = sal(role, cand[1] + 1) - sal(role, cand[1])
            fee = P["promoCost"] * sal(role, cand[1] + 1)
            if net - dsal * (1 + P["hireMargin"]) < 0:
                return False
            if st["money"] - fee < reserve + agg["payroll"]:
                return False
            st["money"] -= fee
            cand[1] += 1
            recompute()
            return True

        def try_build():
            if site:
                if pending[post] > 0:
                    return False
                if not must:
                    va = value_add(post)
                    k = st["nextRes"]
                    spare = st["money"] - bc - reserve - (res_cost[k] if k <= tgt_k and res_ok[k] else 0)
                    pb = bc / (slots * va) if va > 0 else 1e18
                    if pb > P["paybackMax"] * 60 * (P["spareFactor"] if spare >= 0 else 1):
                        return False
            elif post == "operator":
                if plants_pending[0] > 0:
                    return False
            else:
                return False
            if st["money"] - bc < reserve:
                return False
            st["money"] -= bc
            if site:
                pending[post] += 1
                nbuilt[recipes[post]["bld"]] += 1
                queue.append([post, P["buildWork"]])
            else:
                plants_pending[0] += 1
                queue.append([-1, P["buildWork"]])
            return True

        if promo_cpr is not None and promo_cpr < hire_cpr:
            if try_promote():
                return True
            return try_hire() if free else False
        if free:
            return try_hire() or try_promote()
        return try_build() or try_promote()

    def plan():
        """Target heads per post for a crew of crewCap: feed the next research's goods, sell the rest of the
        capacity as the product that earns the most per head over its whole chain (site + haul + load + power)."""
        # work rate per post = the average of the workers on it (a post nobody works yet plans at level 1)
        rsum, rcnt = {}, {}
        for w in workers:
            rsum[w[0]] = rsum.get(w[0], 0.0) + wrate(w[1])
            rcnt[w[0]] = rcnt.get(w[0], 0) + 1

        def prate(q):
            return rsum[q] / rcnt[q] if q in rcnt else 1.0
        wr = prate("transporter")
        dist = P["baseDistance"] + P["distPerBuilding"] * total_buildings()
        t_per = 2 * dist / (P["tCapacity"] * P["tSpeed"] * wr)
        memo = {}

        def chain(x):
            if x in memo:
                return memo[x]
            if x in supply_items:     # one haul from the dock, and a loader unloads the truck
                memo[x] = ({"loader": 1 / (P["loadRate"] * prate("loader"))}, 0.0, 0.0)
                return memo[x]
            i = producer[x]
            r = recipes[i]
            h = r["craft"] / (prate(i) * wmi[i])
            heads = {i: h}
            moves = 0.0
            ev = h / slots * draw_of(r["power"]) if r["power"] else 0.0
            for it, q in r["ins"]:
                sh, sm, se = chain(it)
                for j, v in sh.items():
                    heads[j] = heads.get(j, 0.0) + q * v
                moves += q * (1 + sm)
                ev += q * se
            memo[x] = (heads, moves, ev)
            return memo[x]

        def full(x, sell):
            heads, moves, ev = chain(x)
            heads = dict(heads)
            moves += 1
            coal = ev * P["coalUse"] / 100 / 60
            if coal > 0:
                ch, cm, _ = chain("coal")
                for j, v in ch.items():
                    heads[j] = heads.get(j, 0.0) + coal * v
                moves += coal * (1 + cm)
            heads["transporter"] = moves * t_per
            if ev > 0:
                heads["operator"] = ev / (P["evPerOperator"] * prate("operator"))
            if sell:
                heads["loader"] = heads.get("loader", 0.0) + 1 / (P["loadRate"] * prate("loader"))
            return heads

        tgt = {}
        nb = total_buildings()
        upkeep = nb * P["wearRate"] * 60 / (3600 * P["maintainRate"] * prate("builder")) if P["maintainRate"] > 0 else 0.0
        nbuild = max(1, math.ceil(upkeep * 1.2 + (1 if queue else 0) + (1 if st["cond"] < 70 else 0)))
        if sphere_on():     # builders to put a stage up within about 10 min
            nbuild += math.ceil(P["stageBuildWork"] / (600 * prate("builder")))
        left = P["crewCap"] - nbuild
        chain_posts = set()
        k = st["nextRes"]
        st["deliver"] = k <= tgt_k and (st["lab"] >= 0 or      # the lab is busy: get the next one's goods ready
                                         st["money"] >= P["goodsStartAt"] * res_cost[k] + P["reservePaydays"] * agg["payroll"])
        if st["deliver"] and deliv[k] < goods_qty[k] - 1e-9:
            g = research[k]["goods"]
            if recipes[producer[g]]["unlock"] in unlocked:
                h = full(g, False)
                tot = sum(h.values())
                wait = st["labLeft"] if st["lab"] >= 0 else 0.0
                site = max(v for j, v in h.items() if not isinstance(j, str))
                # paced to be ready well before the lab frees up; at least one worker on it
                rate = max((goods_qty[k] - deliv[k]) / max(300.0, 0.7 * wait), 1.0 / site)
                rate = min(rate, 0.6 * left / tot)
                for j, v in h.items():
                    tgt[j] = tgt.get(j, 0.0) + v * rate
                    if not isinstance(j, str):
                        chain_posts.add(j)
                left -= rate * tot
        if sphere_on() and left > 0:
            # the megastructure: every remaining stage's parts together, so each stage's parts arrive in step
            bundle = {}
            btot = 0.0
            for x, q in sphere_need().items():
                if q <= 1e-9:
                    continue
                h = full(x, False)
                for j, v in h.items():
                    bundle[j] = bundle.get(j, 0.0) + q * v
                btot += q * sum(h.values())
            if btot > 0:
                rate = P["sphereShare"] * left / btot
                for j, v in bundle.items():
                    tgt[j] = tgt.get(j, 0.0) + v * rate
                    if not isinstance(j, str):
                        chain_posts.add(j)
                left -= rate * btot
        best, bv = None, 0.0
        for x in items:
            if x in supply_items or recipes[producer[x]]["unlock"] not in unlocked:
                continue
            h = full(x, True)
            v = price[x] * prem[x] / sum(h.values())
            if v > bv:
                best, bv = x, v
        st["bv"] = bv
        sold = 0.0
        if best is not None and left > 0:
            h = full(best, True)
            sold = left / sum(h.values())
            for j, v in h.items():
                tgt[j] = tgt.get(j, 0.0) + v * sold
        bays = sold * P["truckTurnaround"] / P["orderSize"]
        tgt["loader"] = max(tgt.get("loader", 0.0), (bays - 1) * P["loadersPerBay"])
        st["prio"] = chain_posts
        out = {}
        for j, v in tgt.items():
            n = int(round(v))
            if n == 0 and v > 1e-6:
                n = 1               # a chain needs every post it uses, however small
            if n > 0:
                out[j] = n
        out["builder"] = nbuild
        # rounding overshoot: trim the sold chain's biggest post, never builders or the goods chain
        while sum(out.values()) > P["crewCap"]:
            j = max((q for q in out if q != "builder" and q not in chain_posts and out[q] > 1),
                    key=lambda q: (out[q], str(q)), default=None)
            if j is None:
                break
            out[j] -= 1
        return out, best

    def plan_decide():
        """Planner policy: targets for every post from plan(), then build, retrain, hire and promote toward them."""
        T2, best = plan()
        plan_t.clear()
        plan_t.update({q: n for q, n in T2.items() if n > 0})
        st["best"] = best
        reserve = P["reservePaydays"] * agg["payroll"]
        # saving for the next research: a spend must leave its cost in hand, or pay back before it could be afforded
        k = st["nextRes"]
        save = res_cost[k] if k <= tgt_k and res_ok[k] and st["lab"] < 0 else 0.0
        net_s = max(net_income(), 1.0) / P["payday"]
        wait_s = max(0.0, save + reserve - st["money"]) / net_s
        bv = st.get("bv", 0.0)

        def can_spend(x, gain_s):
            if st["money"] - x < reserve + agg["payroll"]:
                return False
            if st["money"] - x >= save + reserve:
                return True
            return gain_s > 0 and x / gain_s < wait_s

        def counts():
            c = {}
            for w in workers:
                c[w[0]] = c.get(w[0], 0) + 1
            return c

        def room(q, c):
            if isinstance(q, str):
                return q != "operator" or c.get(q, 0) < P["plantSlots"] * plants[0]
            return c.get(q, 0) < slots * B[q]

        # a. buildings and plants the plan needs (one per post per decision)
        for q, n in sorted(plan_t.items(), key=lambda x: str(x[0])):
            if not isinstance(q, str):
                if n > slots * (B[q] + pending[q]) and pending[q] == 0:
                    bc = bcost(q)
                    if can_spend(bc, slots * bv):
                        st["money"] -= bc
                        pending[q] += 1
                        nbuilt[recipes[q]["bld"]] += 1
                        queue.append([q, P["buildWork"]])
            elif q == "operator" and n > P["plantSlots"] * (plants[0] + plants_pending[0]) and plants_pending[0] == 0:
                bc = bcost(-1)
                if can_spend(bc, P["plantSlots"] * bv):
                    st["money"] -= bc
                    plants_pending[0] += 1
                    queue.append([-1, P["buildWork"]])
        # b. retrain surplus onto deficits (free, keeps the level); c. hire for the rest
        for _ in range(int(P["crewCap"])):
            c = counts()
            defs = [(1 - c.get(q, 0) / n, q) for q, n in plan_t.items() if c.get(q, 0) < n and room(q, c)]
            if not defs:
                break
            defs.sort(key=lambda d: (-d[0], isinstance(d[1], str), str(d[1])))   # sites first on a tie
            q = defs[0][1]
            # C10b fix (a sim player weakness, not a game rule): never retrain one of the last two miners onto a support post. With the cheap
            # opening the plan swings with the seed, and the crew retrained its last miners into transporters and loaders, then struck with
            # nothing mined. Without the "<= 2" limit the fix slows the late runs (run 36 11.87 h), so keep it.
            sur = [w for w in workers if w[0] != q and c[w[0]] > plan_t.get(w[0], 0)
                   and not (isinstance(w[0], int) and isinstance(q, str) and sum(1 for x in workers if isinstance(x[0], int)) <= 2)]
            if sur:
                v = min(sur, key=lambda w: (w[1], w[2]))
                v[0] = q
                recompute()
                continue
            role = q if isinstance(q, str) else recipes[q]["role"]
            s1 = sal(role, 1)
            # promoting someone on this post is cheaper per unit of work than a new hire: promote instead
            cand = min((w for w in workers if w[0] == q and w[1] < maxL), key=lambda w: w[1], default=None)
            if cand is not None and P["promoEffect"] > 0:
                dsal = sal(role, cand[1] + 1) - sal(role, cand[1])
                fee = P["promoCost"] * sal(role, cand[1] + 1)
                if (fee + dsal * P["horizon"]) / P["promoEffect"] < s1 * P["horizon"] or len(workers) >= P["crewCap"]:
                    if net_income() - dsal * (1 + P["hireMargin"]) >= 0 and \
                            can_spend(fee, P["promoEffect"] * bv - dsal / P["payday"]):
                        st["money"] -= fee
                        cand[1] += 1
                        recompute()
                    return
            if len(workers) >= P["crewCap"]:
                break
            rich = st["money"] >= P["horizon"] * agg["payroll"]
            if not (rich or net_income() - s1 >= 0 or role not in started):
                break
            if st["money"] < agg["payroll"] + s1 + reserve:
                break
            seq[0] += 1
            workers.append([q, 1, seq[0], False])
            started.add(role)
            recompute()
        else:
            return
        # d. promote when the plan is staffed: the lowest level on the biggest post (it frees heads to sell more)
        c = counts()
        if any(c.get(q, 0) < n for q, n in plan_t.items()) and len(workers) < P["crewCap"]:
            return
        cand = None
        for w in workers:
            if w[1] < maxL and (cand is None or (plan_t.get(w[0], 0), -w[1]) > (plan_t.get(cand[0], 0), -cand[1])):
                cand = w
        if cand is None:
            return
        role = cand[0] if isinstance(cand[0], str) else recipes[cand[0]]["role"]
        dsal = sal(role, cand[1] + 1) - sal(role, cand[1])
        fee = P["promoCost"] * sal(role, cand[1] + 1)
        if net_income() - dsal * (1 + P["hireMargin"]) < 0 or \
                not can_spend(fee, P["promoEffect"] * bv - dsal / P["payday"]):
            return
        st["money"] -= fee
        cand[1] += 1
        recompute()

    def decide():
        # 1. research, in order, up to the target
        k = st["nextRes"]
        if st["lab"] < 0 and k <= tgt_k and res_ok[k] and deliv[k] >= goods_qty[k] - 1e-9:
            if st["money"] >= res_cost[k] + P["reservePaydays"] * agg["payroll"]:
                st["money"] -= res_cost[k]
                st["lab"] = k
                st["labLeft"] = res_timer[k]
                st["nextRes"] = k + 1
                res_start[research[k]["id"]] = st["t"]
                return
        if P["planner"] >= 0.5 and P["crewCap"] > 0:
            plan_decide()
            return
        # 2. nominal flows from the crew as hired
        prod = {k2: 0.0 for k2 in items}
        cons = {k2: 0.0 for k2 in items}
        drawN = 0.0
        for i in range(nR):
            r = recipes[i]
            if agg["rateA"][i] <= 0:
                continue
            c = agg["rateA"][i] * wmi[i] / r["craft"]
            prod[r["out"]] += c
            for it, q in r["ins"]:
                cons[it] += c * q
            if r["power"]:
                drawN += min(B[i], agg["cntA"][i] / slots) * draw_of(r["power"])
        supN = agg["operatorA"] * P["evPerOperator"]
        cons["coal"] += drawN * P["coalUse"] / 100 / 60
        sold = 0.0
        carry = 0.0
        for k2 in items:
            sold += max(0.0, prod[k2] - cons[k2])
            carry += cons[k2]
        carry += sold
        dist = P["baseDistance"] + P["distPerBuilding"] * total_buildings()
        tcap = agg["transporterA"] * P["tCapacity"] * P["tSpeed"] / (2 * dist)
        nL = agg["loaderN"]
        thr = 0.0
        if nL > 0:
            nb = 1 + int(nL // P["loadersPerBay"])
            thr = min(agg["loaderA"] * P["loadRate"], nb * P["orderSize"] / P["truckTurnaround"])
        nbld = total_buildings()
        need = []
        if drawN > supN:
            need.append("operator")
        if (agg["builderN"] == 0 and (nbld > 0 or queue)) or \
                agg["builderA"] * P["maintainRate"] / 60 < nbld * P["wearRate"] / 3600 or st["cond"] < 70:
            need.append("builder")
        if sold > 0 and thr < sold:
            need.append("loader")
        if carry > 0 and tcap < carry:
            need.append("transporter")
        worst, wr = -1, 0.95
        for i in range(nR):
            r = recipes[i]
            if r["unlock"] not in unlocked:
                continue
            o = r["out"]
            if cons[o] > 0 and prod[o] / cons[o] < wr:
                worst, wr = i, prod[o] / cons[o]
        if worst >= 0:
            need.append(worst)
        best, br = -1, 0.0
        memo = {}
        for i in range(nR):
            r = recipes[i]
            if r["unlock"] not in unlocked or r["depth"] < st["minDepth"]:
                continue
            ratio = price[r["out"]] * prem[r["out"]] / labor(r["out"], memo)
            if ratio > br:
                best, br = i, ratio
        for post in need:
            if fill(post, True):
                return
        # expand only a balanced factory: an unfilled shortage means more of the newest product would just starve
        if best >= 0 and worst < 0:
            fill(best, False)

    dt = 1.0
    max_t = P["maxHours"] * 3600
    prestige_t = None
    thresh_t = None
    target_t = None
    threshold_money = T["thresholdNW"] / P["prestigeConv"]
    next_decision = 0.0
    while st["t"] < max_t:
        if st["t"] >= next_decision - 1e-9:
            decide()
            next_decision += P["decisionInterval"]
        st["t"] += dt
        if "start" not in unlocked and st["t"] >= P.get("opTimer", 0):
            unlocked.add("start")
            reprice()
        # research timer
        if st["lab"] >= 0:
            st["labLeft"] -= dt
            if st["labLeft"] <= 0:
                rid = research[st["lab"]]["id"]
                unlocked.add(rid)
                res_time[rid] = st["t"]
                st["lab"] = -1
                reprice()
        # builders: construction first, then maintenance
        bwork = agg["builderW"] * dt
        while queue and bwork > 0:
            w = min(bwork, queue[0][1])
            queue[0][1] -= w
            bwork -= w
            if queue[0][1] <= 1e-9:
                i = queue[0][0]
                if i < 0:
                    plants[0] += 1
                    plants_pending[0] -= 1
                else:
                    B[i] += 1
                    pending[i] -= 1
                queue.pop(0)
        while queue and queue[0][1] <= 1e-9:   # zero-work construction (buildWork 0)
            i = queue[0][0]
            if i < 0:
                plants[0] += 1
                plants_pending[0] -= 1
            else:
                B[i] += 1
                pending[i] -= 1
            queue.pop(0)
        # megastructure: once a stage's parts are all on site, builders put it up (after construction, before upkeep)
        if sphere_on() and stage_ready() and (bwork > 0 or st["sWork"] <= 1e-9):
            w = min(bwork, st["sWork"])
            st["sWork"] -= w
            bwork -= w
            if st["sWork"] <= 1e-9:
                stg = stages[st["stage"]]
                if stg["reward"] == "OutputMultiplier":
                    ms_eff["out"] += stg["value"]
                elif stg["reward"] == "SpeedMultiplier":
                    ms_eff["speed"] += stg["value"]
                else:
                    ms_eff["prestige"] += stg["value"]
                stage_t.append(st["t"])
                st["stage"] += 1
                st["sWork"] = float(P["stageBuildWork"])
                sdel.clear()
                set_wm()
        nbld = total_buildings()
        if nbld > 0:
            st["cond"] += bwork * P["maintainRate"] / 60 / nbld - P["wearRate"] / 3600 * dt
            st["cond"] = min(100.0, max(0.0, st["cond"]))
        condF = 1.0 if st["cond"] >= 50 else st["cond"] / 50
        # transport budget (items carried this step)
        dist = P["baseDistance"] + P["distPerBuilding"] * nbld
        Tb = agg["transporterW"] * P["tCapacity"] * P["tSpeed"] / (2 * dist) * dt
        # power: operators burn coal for what the furnaces draw
        draw = 0.0
        for i in range(nR):
            r = recipes[i]
            if r["power"] and agg["cntW"][i] > 0:
                draw += min(B[i], agg["cntW"][i] / slots) * draw_of(r["power"])
        supply = agg["operatorW"] * P["evPerOperator"] * condF
        needp = min(draw, supply)
        coal_need = needp * P["coalUse"] / 100 / 60 * dt
        if coal_need > 0:
            got = min(coal_need, stock["coal"], Tb)
            stock["coal"] -= got
            Tb -= got
            supplied = needp * got / coal_need
        else:
            supplied = needp if P["coalUse"] <= 0 else 0.0
        pr = min(1.0, supplied / draw) if draw > 0 else 1.0
        st["power"] = pr
        if pr < 0.95:
            diag["powerS"] += 1
        # finished goods move first (job board priority): research deliveries, then the dock
        # research deliveries: haul the next research's goods to the lab
        k = st["nextRes"]
        if st["deliver"] and k < len(research) and deliv[k] < goods_qty[k] - 1e-9:
            g = research[k]["goods"]
            x = min(goods_qty[k] - deliv[k], stock[g], Tb)
            if x > 0:
                stock[g] -= x
                Tb -= x
                deliv[k] += x
                if deliv[k] >= goods_qty[k] - 1e-9:
                    deliv_t[research[k]["id"]] = st["t"]
        # megastructure: haul the current stage's parts to the site (after lab goods, before the dock)
        if sphere_on() and not stage_ready():
            for it, q in stages[st["stage"]]["costs"]:
                got = sdel.get(it, 0.0)
                x = min(q - got, stock[it], Tb)
                if x > 0:
                    stock[it] -= x
                    Tb -= x
                    sdel[it] = got + x
        # supply truck: the Biology stock's ecosystems arrive by truck and loaders unload them like any truck
        capL = agg["loaderW"] * P["loadRate"] * dt
        if sup[0] > 0:
            sup[0] -= dt
            if sup[0] <= 0:
                sup[1] += P["supplyBatch"]
        used = min(sup[1], capL)
        if used > 0:
            sup[1] -= used
            stock["ecosystem"] += used
        if sup[0] <= 0 and "dyson_engineering" in unlocked and stock["ecosystem"] + sup[1] <= P["supplyBatch"] / 2:
            cost = P["supplyBatch"] * P["supplyPrice"] * price["ecosystem"]
            if st["money"] >= cost + agg["payroll"]:
                st["money"] -= cost
                sup[0] = P["supplyTrip"]
                sup_stat[0] += 1
                sup_stat[1] += cost
        # dock: loaders fill trucks, a truck pays when it leaves
        nL = agg["loaderN"]
        nb = 1 + int(nL // P["loadersPerBay"]) if nL > 0 else 0
        while len(bays) < nb:
            bays.append([0.0, 0.0, 0.0])
        loading = sum(1 for b in bays[:nb] if b[2] <= 0)
        perb = (capL - used) / loading if loading > 0 else 0.0
        keep = {}
        for k2 in items:
            keep[k2] = 0.0
        for i in range(nR):
            if agg["cntA"][i] > 0 and recipes[i]["unlock"] in unlocked:
                for it, q in recipes[i]["ins"]:
                    keep[it] = P["bufferUnits"]
        if agg["operatorN"] > 0 and P["coalUse"] > 0:
            keep["coal"] = P["bufferUnits"]     # the generator's fuel is not for sale
        if sphere_on():                         # megastructure parts are not for sale
            for it, q in sphere_need().items():
                if q > keep[it]:
                    keep[it] = q
        # while the sphere goes up the trucks take only the product the plan sells (no spill of surplus intermediates)
        sell_only = st["best"] if sphere_on() else False
        for b in bays[:nb]:
            if b[2] > 0:
                b[2] -= dt
                continue
            room = min(perb, P["orderSize"] - b[0])
            for k2 in order_items:
                if room <= 1e-12 or Tb <= 1e-12:
                    break
                if sell_only is not False and k2 != sell_only:
                    continue
                avail = stock[k2] - keep[k2]
                if avail <= 0:
                    continue
                x = min(room, avail, Tb)
                stock[k2] -= x
                Tb -= x
                room -= x
                b[0] += x
                b[1] += x * price[k2] * prem[k2]
            if b[0] >= P["orderSize"] - 1e-9:
                st["money"] += b[1]
                st["life"] += b[1]
                st["rev"] += b[1]
                b[0], b[1], b[2] = 0.0, 0.0, P["truckTurnaround"]
        sneed = sphere_need() if sphere_on() else None
        # stations, deepest first
        pset = st.get("prio") or ()
        for i in sorted(proc, key=lambda i: i not in pset) if pset else proc:   # research goods chain first
            r = recipes[i]
            if r["unlock"] not in unlocked or agg["rateW"][i] <= 0:
                continue
            c = agg["rateW"][i] * wmi[i] / r["craft"] * condF * (pr if r["power"] else 1.0) * dt
            if sphere_on():     # demand-driven while the sphere goes up: a full output buffer stops the building
                room = P["outCap"] + (sneed.get(r["out"], 0.0) if sneed else 0.0) - stock[r["out"]]
                if room <= 0:
                    continue
                c = min(c, room)
            per = 0
            for it, q in r["ins"]:
                c = min(c, stock[it] / q)
                per += q
            if per > 0 and c * per > Tb:
                c = Tb / per
            if c <= 0:
                continue
            for it, q in r["ins"]:
                stock[it] -= c * q
            Tb -= c * per
            stock[r["out"]] += c
        if Tb <= 1e-9:
            diag["haulS"] += 1
        if "dyson_node" in unlocked and agg["rateW"][producer["dyson_node"]] > 0 and stock["ecosystem"] < 1:
            diag["ecoS"] += 1
        # vein taps when short of cash
        if agg["payroll"] > 0 and st["money"] < P["tapBelowPaydays"] * agg["payroll"]:
            v = P["tapRate"] / 60 * dt * P["veinPrice"] * tap_value
            st["money"] += v
            st["life"] += v
            st["rev"] += v
        # payday
        st["payT"] += dt
        if st["payT"] >= P["payday"] - 1e-9:
            st["payT"] -= P["payday"]
            due = agg["payroll"]
            for w in workers:
                w[3] = False
            n_strike = 0
            if st["money"] < due:
                for w in reversed(workers):
                    if due <= st["money"]:
                        break
                    role = w[0] if isinstance(w[0], str) else recipes[w[0]]["role"]
                    due -= sal(role, w[1])
                    w[3] = True
                    n_strike += 1
            st["money"] -= due
            recompute()
            hist.append(st["rev"])
            if len(hist) > P["incomeWindow"]:
                hist.pop(0)
            if n_strike:
                strikes.append([round(st["t"]), n_strike])
            if series:
                crew = {r: 0 for r in ROLES}
                for w in workers:
                    crew[w[0] if isinstance(w[0], str) else recipes[w[0]]["role"]] += 1
                lvls = sum(w[1] for w in workers)
                out_series.append([round(st["t"] / 60, 2), round(st["money"], 1), round(net_income(), 2),
                                   round(st["rev"], 2), round(agg["payroll"], 2)]
                                  + [crew[r] for r in ROLES] + [n_strike, round(st["life"], 1),
                                                                 round(st["cond"], 1), round(pr, 3),
                                                                 round(lvls / len(workers), 3) if workers else 0])
            st["rev"] = 0.0
        if target_t is None and tgt_id in res_time:
            target_t = res_time[tgt_id]
        if thresh_t is None and st["life"] >= threshold_money:
            thresh_t = st["t"]
        if prestige_t is None and target_t is not None and thresh_t is not None:
            prestige_t = st["t"]
            if not mega:
                break
        if mega and st["stage"] >= nstage:
            break

    crew = {r: 0 for r in ROLES}
    for w in workers:
        crew[w[0] if isinstance(w[0], str) else recipes[w[0]]["role"]] += 1
    nw = T["nwOther"] + st["life"] * P["prestigeConv"]

    gain = 1 + ms_eff["prestige"]       # Stellar Engine: prestige gain +1.0

    def stars(x):
        return int(int(math.log10(x / T["pBase"]) * T["pScale"]) * (1 + 0.05 * T["echo"]) * gain) if x >= T["pBase"] * T["pWall"] else 0

    hours = (prestige_t or st["t"]) / 3600
    met = stars(nw) - stars(T["nwOther"])
    return {
        "prestige_h": prestige_t / 3600 if prestige_t else None,
        "threshold_h": thresh_t / 3600 if thresh_t else None,
        "target_h": target_t / 3600 if target_t else None,
        "threshold_money": threshold_money,
        "research_h": {k2: v / 3600 for k2, v in res_time.items()},
        "research_start_h": {k2: v / 3600 for k2, v in res_start.items()},
        "stage_h": [stage_t[k2] / 3600 if k2 < len(stage_t) else None for k2 in range(nstage)],
        "mega_h": stage_t[nstage - 1] / 3600 if len(stage_t) >= nstage else None,
        "diag": {"haul_s": diag["haulS"], "power_s": diag["powerS"], "eco_s": diag["ecoS"],
                 "supply_trips": sup_stat[0], "supply_spent": sup_stat[1]},
        "ms_eff": dict(ms_eff),
        "goods": {research[k2]["id"]: [goods_qty[k2], research[k2]["goods"], round(deliv[k2], 1)]
                  for k2 in range(len(research)) if goods_qty[k2] > 0},
        "delivered_h": {k2: v / 3600 for k2, v in deliv_t.items()},
        "crew": crew, "crew_total": len(workers),
        "avg_level": sum(w[1] for w in workers) / len(workers) if workers else 0,
        "buildings": {recipes[i]["id"]: B[i] for i in range(nR) if B[i]}, "plants": plants[0],
        "payroll": agg["payroll"], "lifetime": st["life"], "money": st["money"],
        "strikes": strikes, "strike_paydays": len(strikes), "strike_worker_paydays": sum(s[1] for s in strikes),
        "stars": stars(nw), "met_stars": met, "stars_per_h": met / hours if hours else 0,
        "series": out_series,
    }


SERIES_COLS = ["min", "money", "net", "revenue", "payroll"] + ROLES + ["strikers", "lifetime", "cond", "power",
                                                                         "avgLevel"]


def sensitivity(P, D, T, keys, delta=0.25):
    """Each key -delta / +delta: time to prestige and time to the money threshold (the money-limited part)."""
    b = simulate(P, D, T, series=False)
    base, base_m = b["prestige_h"], b["threshold_h"]
    out = []
    for k in keys:
        row = {"key": k}
        for sgn, name in ((-1, "lo"), (1, "hi")):
            Q = dict(P)
            Q[k] = P[k] * (1 + sgn * delta)
            if k in ("maxLevel", "slotsPerBuilding", "plantSlots", "loadersPerBay", "incomeWindow", "orderSpan"):
                Q[k] = max(1, round(Q[k]))
            r = simulate(Q, D, T, series=False)
            row[name] = r["prestige_h"]
            row[name + "_m"] = r["threshold_h"]
        row["swing_h"] = abs((row["hi"] or P["maxHours"]) - (row["lo"] or P["maxHours"]))
        row["swing_m_h"] = abs((row["hi_m"] or P["maxHours"]) - (row["lo_m"] or P["maxHours"]))
        row["swing_pct"] = row["swing_h"] / base * 100 if base else None
        out.append(row)
    out.sort(key=lambda r: (-r["swing_h"], -r["swing_m_h"]))
    return base, base_m, out


def main():
    D = load_data()
    try:
        today = today_baseline()
    except ImportError as e:   # openpyxl missing: fall back to the last values written
        print("prestige_plan.py not importable (%s); using baseline.json's today block" % e)
        today = json.load(open(os.path.join(HERE, "baseline.json"), encoding="utf-8"))["today"]
    P = dict(DEFAULTS)
    results = {}
    for target, T in today.items():
        T = dict(T, target=target)
        Q = dict(P, workMult=T["workMult"])
        results[target] = simulate(Q, D, T)
    # Sensitivity on the default target (electrolysis): every slider +-25%
    T0 = dict(today["electrolysis"], target="electrolysis")
    P0 = dict(P, workMult=T0["workMult"])
    skip = {"maxHours", "decisionInterval", "maxLevel"}
    keys = [p[0] for p in PARAMS if p[0] not in skip]
    if "--quick" in sys.argv:
        base_h, base_m, sens = 0, 0, []
    else:
        base_h, base_m, sens = sensitivity(P0, D, T0, keys)
    doc = {
        "generated_by": "scripts/crew_sim/crew_sim.py",
        "params": [{"key": k, "label": l, "value": DEFAULTS[k], "min": lo, "max": hi, "step": s, "unit": u,
                    "group": g, "source": src} for k, l, _, lo, hi, s, u, g, src in PARAMS],
        "data": D, "today": today, "seriesCols": SERIES_COLS,
        "results": results, "megaTarget": MEGA, "sensitivity": {"target": "electrolysis", "delta": 0.25, "base_h": base_h, "base_m_h": base_m, "rows": sens},
    }
    with open(os.path.join(HERE, "baseline.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(doc, f, indent=1)
    print_summary(doc)
    if "--no-html" not in sys.argv:
        build_html(doc)


def fmt_h(h):
    if h is None:
        return "not reached"
    m = int(round(h * 60))
    return "%dh %02dm" % (m // 60, m % 60)


def print_summary(doc):
    print("Crew economy simulator (Engineering world: metalworking to the Dyson Sphere) - baseline")
    print("=" * 72)
    for target, r in doc["results"].items():
        t = doc["today"][target]
        print(f"\nTarget: {'the megastructure (research to dyson_engineering, then 5 stages)' if target == MEGA else 'prestige after ' + target}"
              f" (prestige_plan run {t['run']}, work x{t['workMult']}, assemblies x{t['engMult']})")
        print(f"  Prestige threshold: lifetime money >= ${r['threshold_money']:,.0f} "
              f"(= today's net worth of this segment {t['thresholdNW']:.3g} e at {doc['params'][[p['key'] for p in doc['params']].index('prestigeConv')]['value']:.0e} e/$)")
        print(f"  Crew:   prestige at {fmt_h(r['prestige_h'])} (threshold {fmt_h(r['threshold_h'])}, "
              f"target research {fmt_h(r['target_h'])})")
        print(f"  Today:  {fmt_h(t['todayActiveH'])} active, {fmt_h(t['todayWallH'])} with research timers "
              f"(whole run {t['todayRunActiveH']:.1f} active h)")
        if r["prestige_h"]:
            print(f"  Ratio crew / today (wall): {r['prestige_h'] / t['todayWallH']:.2f}x")
        print("  Research: " + ", ".join(f"{k} {fmt_h(v)}" for k, v in r["research_h"].items()))
        if target == MEGA:
            print("  Megastructure: " + ", ".join(f"stage {k + 1} {fmt_h(v)}" for k, v in enumerate(r["stage_h"]))
                  + f"; done {fmt_h(r['mega_h'])}; supply trips {r['diag']['supply_trips']}")
        print(f"  Crew at prestige: {r['crew_total']} workers, avg level {r['avg_level']:.2f}: "
              + ", ".join(f"{k} {v}" for k, v in r["crew"].items()))
        print(f"  Payroll ${r['payroll']:,.0f}/payday; buildings {sum(r['buildings'].values())} + {r['plants']} plant(s)")
        print(f"  Strikes: {r['strike_paydays']} paydays, {r['strike_worker_paydays']} worker-paydays"
              + (f", first at {r['strikes'][0][0] / 60:.0f} min" if r["strikes"] else ""))
        print(f"  Prestige: run total {r['stars']} (today {t['runStars']}); the world adds {r['met_stars']} "
              f"= {r['stars_per_h']:.1f}/h (today {t['metStars']} = {t['todayStarsPerH']:.1f}/h of active time)")
    print_table(doc)
    s = doc["sensitivity"]
    if not s["rows"]:
        return
    print(f"\nSensitivity (electrolysis target, each slider -25% / +25%, base {fmt_h(s['base_h'])}):")
    print(f"  {'slider':<20} {'prestige -25%':>13} {'+25%':>9} {'swing':>7}   {'money -25%':>10} {'+25%':>9} {'swing':>7}")
    for row in s["rows"][:12]:
        print(f"  {row['key']:<20} {fmt_h(row['lo']):>13} {fmt_h(row['hi']):>9} {row['swing_h']:>6.2f}h   "
              f"{fmt_h(row['lo_m']):>10} {fmt_h(row['hi_m']):>9} {row['swing_m_h']:>6.2f}h")
    print("  by money threshold: " + ", ".join(f"{r['key']} {r['swing_m_h']:.2f}h" for r in
                                               sorted(s["rows"], key=lambda r: -r["swing_m_h"])[:6]))


def print_table(doc):
    """One row per target: crew vs today (today's numbers move when the balance PR after C1 changes the plan)."""
    print("\nSummary: crew vs today (prestige_plan.PLAN as on this branch: manager column still 2.0; C1 / the balance PR will move it)")
    print(f"  {'target':<18}{'crew':>9}{'today':>9}{'ratio':>7}{'money':>9}{'crew':>5}  {'miner/smelt/forg/oper/trans/load/build':<40}{'strike':>7}{'stars':>11}")
    for target, r in doc["results"].items():
        t = doc["today"][target]
        mix = "/".join(str(r["crew"][k]) for k in ROLES)
        ratio = f"{r['prestige_h'] / t['todayWallH']:.2f}x" if r["prestige_h"] else "-"
        print(f"  {target:<18}{fmt_h(r['prestige_h']):>9}{fmt_h(t['todayWallH']):>9}{ratio:>7}{fmt_h(r['threshold_h']):>9}"
              f"{r['crew_total']:>5}  {mix:<40}{r['strike_paydays']:>7}{str(r['stars']) + '/' + str(t['runStars']):>11}")
    m = doc["results"].get(MEGA)
    if m:
        print("\nMegastructure stage timeline (hours from entering the world; no today baseline for the stages):")
        names = [st["name"] for st in doc["data"]["megastructure"]["stages"]]
        print(f"  dyson_engineering researched at {fmt_h(m['target_h'])}")
        for k, h in enumerate(m["stage_h"]):
            print(f"  stage {k + 1} {names[k]:<18}{fmt_h(h):>10}")
        print(f"  built at {fmt_h(m['mega_h'])}; prestige gain x{1 + m['ms_eff']['prestige']:.0f}, output +{m['ms_eff']['out']:.2f}, speed +{m['ms_eff']['speed']:.2f}")


def build_html(doc):
    tpl = open(os.path.join(HERE, "crew_sim_template.html"), encoding="utf-8").read()
    eng = open(os.path.join(HERE, "crew_sim_engine.js"), encoding="utf-8").read()
    slim = dict(doc)
    html = tpl.replace("/*ENGINE*/", eng).replace("/*DATA*/null", json.dumps(slim, separators=(",", ":")))
    path = os.path.join(HERE, "crew_sim.html")
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(html)
    print("\n" + path)


if __name__ == "__main__":
    main()
