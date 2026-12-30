"""Money ($) prices for the crew world (Engineering), C2b.

Source: the C11a crew simulator's defaults (docs/crew-plan branch, scripts/crew_sim/crew_sim.py): seed grant $2,000,
net worth 3,000 e per $, harvester $300, assembly line $30,000. The money scale (100,000 e per $) and the depth
bonus (+30% per chain step) come from the owner decisions in tasks/feature-metallurgy-workers.md ("Research goods").

What it writes into Assets/Data/game_data.json (all derived, so never edit them by hand):

    game_config.crew_money_scale / crew_depth_bonus / crew_seed_grant / crew_prestige_conv   the five constants
    items[].crew_depth       the same chain depth as an integer (C5a: the truck order premium reads it)
    items[].money_value      for every item a crew recipe makes or takes:
                             base_sell_value / crew_money_scale x (1 + crew_depth_bonus) ^ depth
                             depth = 0 for an item no crew recipe with inputs makes (ores, silica, coal, ecosystem),
                             else 1 + the deepest input
    research[].money_cost    for every research of the crew world (tab or required world): cost_base_currency / scale
                             (FREE_RESEARCH below: $0)
    research[].deliveries    (C5b) the goods hauled to the lab: RESEARCH_GOODS item, qty = ceil(crew_goods_share x money_cost /
                             (item base_sell_value / crew_money_scale)); none for Ore Prospecting and the grid expansions
    recipes[].crew_power     (C6a) the power class of every crew recipe, from CREW_POWER below (the sim's CHAIN): 0 none,
                             1 = crew_draw_ev, 2 = crew_draw_ev_electro, 3 = crew_draw_ev_antimatter
    research[] (C6c)         the three Preventive Maintenance improvements (MAINTENANCE below): wear -20% / -40% / -60%, each priced at
                             0.5 x the money cost of the research it follows (Base Metals, Electrolysis, Semiconductors), no goods
    items[].crew_hot / recipes[].crew_hot_input   (C7) the hot items (pig iron, copper cathode) and the Rolling Mill recipes that need them hot
    buildings[].money_cost   the crew buildings, from BUILDING_COSTS below (the sim's $ table)
    game_config.crew_supply_* (C11c) the Ecosystem supply truck's trip time, batch and price
    game_config.crew_stage_build_work / crew_out_cap (C11d) the Dyson Sphere stage work and the sphere-part output limit

    python scripts/crew_money.py           # print the plan
    python scripts/crew_money.py --apply   # write it into game_data.json
    python scripts/crew_money.py --check   # print what drifts, exit 1 if game_data.json differs
"""
import json
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from gamedata_edit import GameData  # noqa: E402

CREW_WORLD = "world_engineering"
CREW_BUILDINGS = {"metal_harvester", "roaster", "blast_furnace", "rolling_mill", "electrolysis_cell", "alloy_forge", "fab",
                  "assembly_line", "clean_room", "antimatter_lab"}

# The four constants (game_config keys) and their defaults.
CONFIG = {
    "crew_money_scale": 100_000,     # e per $
    "crew_depth_bonus": 0.3,         # +30% per chain step
    "crew_seed_grant": 5000,         # $ once per run (OPENING below: was 2000 before C10b)
    "crew_prestige_conv": 3000,      # e of net worth per $ of lifetime money
    "crew_vein_price": 0.8,          # a base vein tap sells one ore at this share of its money_value (C2d)
    "crew_vein_cooldown": 30,        # s between taps of one base vein in the crew world: 3 veins = 6 taps a minute (the sandbox)
    # C5a: truck dock, orders and storage piles (the crew sim's defaults; docs/agents/economy-balance.md "Crew trucks").
    "crew_truck_turnaround": 60,     # s a truck is away before it comes back with a new order
    "crew_order_size": 20,           # items in one order
    "crew_order_span": 2,            # orders ask for products within this many chain steps of the newest unlocked one
    "crew_load_rate": 0.5,           # items/s one level-1 loader loads (times the level multiplier)
    "crew_order_premium": 0.1,       # order pay: qty x money_value x (1 + this x chain depth)
    "crew_loaders_per_bay": 2,       # bays = min(4, 1 + loaders / this)
    "crew_pile_capacity": 100,       # items a storage pile holds, in any mix
    # C5b: research goods hauled to the lab (the crew sim's goodsShare / goodsStartAt).
    "crew_goods_share": 0.1,         # a research's goods are worth this share of its money cost (at base value, no depth bonus)
    "crew_goods_start_at": 0.2,      # Auto: haul a research's goods once money >= this x its money cost + 2 paydays
    # C6a: crew power (the sim's evPerOperator, drawEV, drawEVElectro, drawEVAntimatter, coalUse, plantSlots, plantCost).
    "crew_ev_per_operator": 200,     # eV a level-1 operator makes at a plant that holds coal
    "crew_draw_ev": 100,             # eV a working power-class-1 building draws (furnaces, mills, forges, fabs)
    "crew_draw_ev_electro": 300,     # class 2: the electrolysis cell
    "crew_draw_ev_antimatter": 500,  # class 3: the antimatter cell recipe
    # Owner 2026-12-10: every building that works pulls a little; upgrades draw more; harvesters and the dock work by hand without power.
    "crew_draw_ev_harvester": 25,    # a harvester while it mines
    "crew_draw_ev_dock": 50,         # the truck dock while a truck is parked and loaders are posted
    "crew_draw_ev_lab": 50,          # the research lab while a crew research runs
    "crew_draw_ev_quarters": 10,     # crew quarters, always (lights)
    "crew_draw_level_share": 0.5,    # an upgraded building draws 1 + this x (its upgrade's output rate - 1)
    "crew_hand_ratio": 0.5,          # a harvester or the dock with no power works by hand at this speed
    "crew_coal_use": 0.3,            # coal burned per 100 eV used, per minute
    "crew_plant_slots": 3,           # operator slots of a coal power plant
    "crew_plant_cost": 5000,         # $ for a plant past the free first one
    # C6b: construction sites (the sim's buildWork).
    "crew_build_work": 30,           # builder-seconds a new crew building takes to put up (times the builders' level multipliers)
    # C6c: wear and maintenance (the sim's wearRate, maintainRate).
    "crew_wear_rate": 15,            # condition % a built crew building loses an hour (x (1 - the research's reduction))
    "crew_maintain_rate": 2,         # condition % a level-1 builder on Maintain repairs a minute (times its level multiplier)
    # C7: heat (first guesses, C10 settles them).
    "crew_work_rate": 2.0,           # C10b (owner 2026-12-09): site work per work unit on recipes and harvests = the sim's workRate; builders, hauling, loading, power not scaled
    "crew_heat_seconds": 40,         # (owner 2026-12-09: 120 -> 40 with haul 0.2 -> 0.6, same 24-tile hot range) s of heat a hot load picked up at a furnace starts with; counts down while carried
    # C11c: the Ecosystem supply truck (the crew sim's supplyTrip, supplyBatch, supplyPrice; docs/agents/economy-balance.md "Crew assembly and supply").
    "crew_supply_trip": 300,         # s between supply trucks
    "crew_supply_batch": 10,         # Ecosystems one truck brings (at most; it takes what Biology has in stock)
    "crew_supply_price": 1.0,        # x the Ecosystem's money_value, charged per Ecosystem on arrival
    # C11d: the Dyson Sphere is built by the crew (the sim's stageBuildWork, outCap; docs/agents/economy-balance.md "Crew megastructure").
    "crew_stage_build_work": 1800,   # builder-seconds a stage takes to put up once all its parts are at the megastructure site
    "crew_out_cap": 20,              # output stock a sphere-part maker stops at, plus the parts still needed
}

# The sim's $ table (crew_sim.py BUILDINGS): harvester, the six metalworking buildings C3 split the Materials Forge
# into, and (C11c) the three assembly buildings the Component Fabricator split into.
# crew_quarters ($1,500, C2c) is the sim's quarters price; it has no recipe, so it is not in CREW_BUILDINGS.
BUILDING_COSTS = {"metal_harvester": 300, "roaster": 1500, "blast_furnace": 3000, "rolling_mill": 4000,
                  "electrolysis_cell": 6000, "alloy_forge": 15000, "fab": 20000,
                  "assembly_line": 30000, "clean_room": 50000, "antimatter_lab": 80000, "crew_quarters": 1500,
                  "truck_dock": 0, "storage_pile": 500,   # C5a: the dock is a free base building; a pile is $500
                  "crew_lab": 0,                          # C5b: the lab is a free base building too
                  "coal_power_plant": CONFIG["crew_plant_cost"],   # C6a: the first plant is free (a base building), more cost this
                  "power_pole": 300,                      # C6a: placeholder price
                  "megastructure_site": 0}                # C11d: free, one per world, once Dyson Engineering is researched

# C10b, owner decision 2026-12-09: a new player finishes the first Roaster about 20 minutes after entering Engineering.
# Before, the opening was timer-bound at 3 x 40 min (Ore Prospecting, Base Metals, Roasting) before a dollar was counted, and Base
# Metals and Roasting each cost $58,300 plus 168 hematite / 80 chalcopyrite from a $2,000 start. This table is the ONE place the
# opening differs from the formulas: money and goods below replace the derived values, timers replace `duration_seconds`.
# Owner decision 2026-12-09: keep that fast opening (about 15 minutes to the first Roaster) and ADD THE SAVED TIME BACK right after
# the tutorial on the Steelmaking and Electrolysis timers (2400 s -> 6300 s each, split equally: both sit on the critical path of
# every target, and the same extra on each keeps the sum right for every run). Their money and goods are unchanged. The crew sim
# gives every crew run within about 2% of what it was before C10b (docs/agents/economy-balance.md "Opening").
# Every other research keeps its price, goods and timer, and `cost_base_currency` (net worth, prestige, the Preventive
# Maintenance prices) is untouched. Chalcopyrite has no vein at the start: after
# Base Metals the player buys a Chalcopyrite Vein seam ($2,920, `fields` purchase cost) and puts a Metal Harvester on it, which is
# why Roasting's goods are only 3 and the seed grant covers that seam (docs/agents/crew-world.md "The opening").
# CrewOpeningTests (C#) pins these numbers to game_data.json.
OPENING = {
    "seed_grant": 5000,
    "research": {
        "ore_prospecting": {"duration_seconds": 90},
        "base_metals": {"money_cost": 500, "goods": 8, "duration_seconds": 150},
        "roasting": {"money_cost": 1000, "goods": 5, "duration_seconds": 150},   # 5 coal (~$212, as 3 chalcopyrite was)
        "steelmaking": {"duration_seconds": 6300},
        "electrolysis": {"duration_seconds": 6300},
    },
}

# Research the crew world starts with in the sim (its first ores are mineable from the start; the first paid research
# is Base Metals at $58,300, earned from the $2,000 seed in the sim's ~41 min opening). $0 here = free in the game.
FREE_RESEARCH = ("ore_prospecting",)

# C5b: the goods each crew research needs delivered to the lab before it starts: the newest product the research before it
# unlocked (the crew sim's RESEARCH_GOODS). Ore Prospecting and the grid expansions have none.
# Owner 2026-12-09: the tutorial's research goods come from the base veins a new run already has (hematite, coal, quartz
# sand), so Roasting asks for coal (a roaster's fuel) instead of chalcopyrite, which no starting vein gives.
RESEARCH_GOODS = {"base_metals": "hematite", "roasting": "coal", "steelmaking": "iron_oxide",
                  "electrolysis": "steel", "light_alloys": "aluminium_ingot", "semiconductors": "titanium_alloy",
                  "superconductors": "semiconductor_wafer", "metamaterials": "superconductor",
                  "circuitry": "metamaterial", "containment": "quantum_processor",
                  "structures": "plasma_containment_ring", "antimatter": "orbital_frame",
                  "gravitics": "antimatter_cell", "dyson_engineering": "graviton_lens"}


# C6a: the power class of every crew recipe, the crew sim's CHAIN "powered" column (docs/crew-plan crew_sim.py): 0 none (every
# harvester recipe), 1 = crew_draw_ev, 2 = crew_draw_ev_electro (electrolysis), 3 = crew_draw_ev_antimatter. The sim names two of the
# game's recipes differently (copper = copper_cathode, silicon = metallurgical_silicon): the game ids are used here.
CREW_POWER = {"iron_oxide": 1, "alumina": 1, "pig_iron": 1, "copper_cathode": 1, "metallurgical_silicon": 1, "steel": 1,
              "copper_wire": 1, "aluminium_ingot": 2, "titanium_alloy": 1, "carbon_fiber": 1, "superconductor": 1,
              "metamaterial": 1, "semiconductor_wafer": 1, "aerogel": 1, "circuit_board": 1,
              "plasma_containment_ring": 1, "orbital_frame": 1, "quantum_processor": 1, "antimatter_cell": 3,
              "graviton_lens": 1, "dyson_node": 1}


# C6c: Preventive Maintenance I-III, a 3-step Improvement line for the crew world. Step n follows step n-1 and its gate research; it costs
# MAINTENANCE_PRICE x the gate's money cost (money, no goods) and cuts wear by n x 0.2 (values add up, not compounded). Like every crew
# research it resets with the run. The research tree places each next to its gate (same block, Materials branch).
MAINTENANCE_PRICE = 0.5   # superseded by MAINTENANCE_PRICES below; kept as the old rule's value
# C10b, owner decision 2026-12-09: Preventive Maintenance costs $5,000 / $8,000 / $20,000. The old half-of-the-gate prices ($29,150 /
# $30,850 / $130,000) never paid back inside a run (the only saving is Maintain builders' wages).
MAINTENANCE_PRICES = (5000, 8000, 20000)
MAINTENANCE = [("preventive_maintenance_1", "Preventive Maintenance I", "base_metals", None),
               ("preventive_maintenance_2", "Preventive Maintenance II", "electrolysis", "preventive_maintenance_1"),
               ("preventive_maintenance_3", "Preventive Maintenance III", "semiconductors", "preventive_maintenance_2")]
MAINTENANCE_VALUE = 0.2
MAINTENANCE_TIMERS = (900, 1170, 1521)   # 15 min x 1.3 per level, as research_tracks.py's improvement lines


# C7: heat. Items the Blast Furnace makes leave it hot; the Rolling Mill's two recipes only work them while they are hot.
CREW_HOT_ITEMS = ("pig_iron", "copper_cathode")
CREW_HOT_INPUT_RECIPES = ("steel", "copper_wire")


def maintenance_nodes(d):
    """research id -> the full node each Preventive Maintenance step should be."""
    by_id = {r["id"]: r for r in d["research"]}
    scale = d["game_config"].get("crew_money_scale", CONFIG["crew_money_scale"])
    template = by_id["grid_expansion_engineering_1"]
    out = {}
    for n, (rid, name, gate, prev) in enumerate(MAINTENANCE, start=1):
        g = by_id[gate]
        gate_money = money_cost(g["cost_base_currency"], scale)
        node = {k: v for k, v in template.items() if k not in ("money_cost", "deliveries")}
        node.update({
            "id": rid,
            "display_name": name,
            "branch": g.get("branch"),
            "cost_base_currency": MAINTENANCE_PRICES[n - 1] * scale,
            "duration_seconds": MAINTENANCE_TIMERS[n - 1],
            "description": f"Buildings in the crew world wear {20 * n}% slower (all steps together, not compounded): "
                           "less upkeep for your builders on Maintain.",
            "effects": [{"type": "CrewWearReduction", "value": MAINTENANCE_VALUE}],
            "prerequisites": [gate] + ([prev] if prev else []),
            "depth_in_tree": (g.get("depth_in_tree") or 0) + 1,
            "block": g.get("block"),
            "world": CREW_WORLD,
            "track": "improvement",
            "icon": "preventive_maintenance",  # research tree picture (p15)
        })
        out[rid] = node
    return out


def crew_power(r):
    """The power class of a crew recipe: harvester recipes (collect_*) are 0, the rest come from CREW_POWER (KeyError = a new
    recipe nobody classified)."""
    return 0 if r["id"].startswith("collect_") else CREW_POWER[r["id"]]


def crew_recipes(d):
    return [r for r in d["recipes"] if CREW_BUILDINGS.intersection(r.get("valid_buildings") or [])]


def depths(d):
    """item id -> chain depth in the crew world."""
    made = {}
    for r in crew_recipes(d):
        if r.get("inputs"):
            made.setdefault(r["output_item"], r)
    cache = {}

    def depth(item, seen=()):
        if item in cache:
            return cache[item]
        r = made.get(item)
        if r is None or item in seen:
            return 0
        cache[item] = 1 + max(depth(i["item"], seen + (item,)) for i in r["inputs"])
        return cache[item]

    out = {}
    for r in crew_recipes(d):
        for i in [r["output_item"]] + [x["item"] for x in r.get("inputs", [])]:
            out[i] = depth(i)
    return out


def money_value(base, scale, bonus, depth):
    return round(base / scale * (1 + bonus) ** depth, 4)


def money_cost(cost_e, scale):
    return int(round(cost_e / scale))


def goods_qty(share, cost, base_sell_value, scale):
    """The sim's goods_qty: ceil(share x money cost / (item base value / scale)). Base value, no depth bonus."""
    return int(math.ceil(round(share * cost / (base_sell_value / scale), 9)))


def plan(d):
    cfg = {k: d["game_config"].get(k, v) for k, v in CONFIG.items()}
    items = {x["id"]: x for x in d["items"]}
    values = {i: money_value(items[i]["base_sell_value"], cfg["crew_money_scale"], cfg["crew_depth_bonus"], dep)
              for i, dep in depths(d).items()}
    research = {r["id"]: money_cost(r["cost_base_currency"], cfg["crew_money_scale"]) for r in d["research"]
                if CREW_WORLD in (r.get("world"), r.get("required_world"))}
    for rid in FREE_RESEARCH:
        if rid in research:
            research[rid] = 0
    for rid, o in OPENING["research"].items():      # C10b: the opening's own prices
        if "money_cost" in o:
            research[rid] = o["money_cost"]
    return cfg, values, research, dict(BUILDING_COSTS)


def deliveries(d):
    """research id -> [{item, quantity}] for the crew research that needs goods at the lab."""
    cfg = {k: d["game_config"].get(k, v) for k, v in CONFIG.items()}
    items = {x["id"]: x for x in d["items"]}
    out = {}
    for r in d["research"]:
        item = RESEARCH_GOODS.get(r["id"])
        if item is None:
            continue
        cost = money_cost(r["cost_base_currency"], cfg["crew_money_scale"])
        qty = goods_qty(cfg["crew_goods_share"], cost, items[item]["base_sell_value"], cfg["crew_money_scale"])
        qty = OPENING["research"].get(r["id"], {}).get("goods", qty)     # C10b: the opening's own goods
        out[r["id"]] = [{"item": item, "quantity": qty}]
    return out


def drift(d):
    cfg, values, research, buildings = plan(d)
    out = [f"game_config.{k}" for k, v in CONFIG.items() if d["game_config"].get(k) != v]
    items = {x["id"]: x for x in d["items"]}
    deps = depths(d)
    for i, v in values.items():
        if items[i].get("money_value") != v:
            out.append(f"item {i}: money_value {items[i].get('money_value')} != {v}")
        if items[i].get("crew_depth") != deps[i]:
            out.append(f"item {i}: crew_depth {items[i].get('crew_depth')} != {deps[i]}")
    for x in d["items"]:
        if "money_value" in x and x["id"] not in values:
            out.append(f"item {x['id']}: money_value on an item no crew recipe uses")
        if "crew_depth" in x and x["id"] not in values:
            out.append(f"item {x['id']}: crew_depth on an item no crew recipe uses")
    for r in d["research"]:
        want = research.get(r["id"])
        if r.get("money_cost") != want:
            out.append(f"research {r['id']}: money_cost {r.get('money_cost')} != {want}")
    for b in d["buildings"]:
        want = buildings.get(b["id"])
        if b.get("money_cost") != want:
            out.append(f"building {b['id']}: money_cost {b.get('money_cost')} != {want}")
    for r in crew_recipes(d):
        want = crew_power(r)
        if r.get("crew_power") != want:
            out.append(f"recipe {r['id']}: crew_power {r.get('crew_power')} != {want}")
    for r in d["recipes"]:
        if "crew_power" in r and r["id"] not in {x["id"] for x in crew_recipes(d)}:
            out.append(f"recipe {r['id']}: crew_power on a recipe no crew building runs")
    have = {r["id"]: r for r in d["research"]}
    for rid, o in OPENING["research"].items():
        if "duration_seconds" in o and have[rid].get("duration_seconds") != o["duration_seconds"]:
            out.append(f"research {rid}: duration_seconds {have[rid].get('duration_seconds')} != {o['duration_seconds']} (OPENING)")
    for rid, node in maintenance_nodes(d).items():
        want = dict(node, money_cost=money_cost(node["cost_base_currency"], cfg["crew_money_scale"]))
        if have.get(rid) != want:
            out.append(f"research {rid}: differs from the Preventive Maintenance plan")
    for x in d["items"]:
        if bool(x.get("crew_hot")) != (x["id"] in CREW_HOT_ITEMS):
            out.append(f"item {x['id']}: crew_hot {x.get('crew_hot')} != {x['id'] in CREW_HOT_ITEMS}")
    for r in d["recipes"]:
        if bool(r.get("crew_hot_input")) != (r["id"] in CREW_HOT_INPUT_RECIPES):
            out.append(f"recipe {r['id']}: crew_hot_input {r.get('crew_hot_input')} != {r['id'] in CREW_HOT_INPUT_RECIPES}")
    goods = deliveries(d)
    for r in d["research"]:
        crew = CREW_WORLD in (r.get("world"), r.get("required_world"))
        want = goods.get(r["id"])
        if crew and r.get("deliveries") != want:
            out.append(f"research {r['id']}: deliveries {r.get('deliveries')} != {want}")
    return out


def apply(g, d):
    cfg, values, research, buildings = plan(d)
    # game_config: insert the keys after belt_items_per_tile, or replace them where they exist.
    for k, v in CONFIG.items():
        if f'"{k}":' in g.text:
            g.text = _set_config(g.text, k, v)
    missing = [k for k in CONFIG if f'"{k}":' not in g.text]
    if missing:
        anchor = '    "belt_items_per_tile": '
        a = g.text.index(anchor)
        eol = g.text.index("\n", a)
        lines = "".join(f',\n    "{k}": {json.dumps(CONFIG[k])}' for k in missing)
        if g.text[eol - 1] == ",":      # the anchor line ends with a comma: keep it last-comma style
            lines = "".join(f'\n    "{k}": {json.dumps(CONFIG[k])},' for k in missing)
            g.text = g.text[:eol] + lines + g.text[eol:]
        else:
            g.text = g.text[:eol] + lines + g.text[eol:]
    deps = depths(d)
    for i, v in values.items():
        g.update("items", i, money_value=v, crew_depth=deps[i])
    for rid, c in research.items():
        g.update("research", rid, money_cost=c)
    for bid, c in buildings.items():
        g.update("buildings", bid, money_cost=c)
    for r in crew_recipes(d):
        g.update("recipes", r["id"], crew_power=crew_power(r))
    for i in CREW_HOT_ITEMS:
        g.update("items", i, crew_hot=True)
    for rid in CREW_HOT_INPUT_RECIPES:
        g.update("recipes", rid, crew_hot_input=True)
    # C6c: Preventive Maintenance goes in next to its gate research (written first, so the money pass below prices it).
    for rid, node in maintenance_nodes(d).items():
        if g.has("research", rid):
            g.put("research", node)
        else:
            gate = next(m[2] for m in MAINTENANCE if m[0] == rid)
            g.insert_after("research", gate, node)
    for rid, o in OPENING["research"].items():      # C10b: the opening's timers
        if "duration_seconds" in o:
            g.update("research", rid, duration_seconds=o["duration_seconds"])
    d2 = json.loads(g.text)
    for r in d2["research"]:
        if r["id"] in {m[0] for m in MAINTENANCE}:
            g.update("research", r["id"], money_cost=money_cost(r["cost_base_currency"], cfg["crew_money_scale"]))
    goods = deliveries(d)
    for r in d["research"]:
        if CREW_WORLD not in (r.get("world"), r.get("required_world")):
            continue
        want = goods.get(r["id"])
        if r.get("deliveries") == want:
            continue
        o = g.get("research", r["id"])
        if want is None:
            o.pop("deliveries", None)
        else:
            o["deliveries"] = want
        g.put("research", o)
    g.save()


def _set_config(text, key, value):
    tag = f'    "{key}": '
    a = text.index(tag) + len(tag)
    b = text.index("\n", a)
    trail = "," if text[a:b].rstrip().endswith(",") else ""
    return text[:a] + json.dumps(value) + trail + text[b:]


def main():
    g = GameData()
    d = json.loads(g.text)
    if "--check" in sys.argv:
        diffs = drift(d)
        for x in diffs:
            print("differs:", x)
        sys.exit(1 if diffs else 0)
    cfg, values, research, buildings = plan(d)
    print("config:", cfg)
    deps = depths(d)
    for i, v in values.items():
        print(f"  item {i:26} depth {deps[i]}  ${v:,.2f}")
    for r, c in research.items():
        print(f"  research {r:32} ${c:,}")
    for rid, node in maintenance_nodes(d).items():
        print(f"  research {rid:32} ${money_cost(node['cost_base_currency'], cfg['crew_money_scale']):,}  after {node['prerequisites']}")
    for b, c in buildings.items():
        print(f"  building {b:24} ${c:,}")
    for r in crew_recipes(d):
        print(f"  power    {r['id']:32} class {crew_power(r)}")
    print(f"  hot items {CREW_HOT_ITEMS}, hot-input recipes {CREW_HOT_INPUT_RECIPES}")
    for r, ds in deliveries(d).items():
        print(f"  goods    {r:32} {ds[0]['quantity']:>5} x {ds[0]['item']}")
    print("  OPENING (C10b):", OPENING)
    if "--apply" in sys.argv:
        apply(g, d)
        print("written")


if __name__ == "__main__":
    main()
