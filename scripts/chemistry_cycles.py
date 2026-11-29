"""Chemistry cycles, phase 3 (docs/agents/tasks/feature-chem-cycles.md): the Water and Methane cycles.

    python scripts/chemistry_cycles.py      # edits Assets/Data/game_data.json in place (idempotent)

Then run MobileIdleBuilder > Import Game Data in the Editor.

Adds:
  * buildings Electrolyzer (32), Combustor (33), Sabatier Reactor (34): Chemistry bank buildings like the
    Molecular Synthesizer;
  * recipes electrolysis (2 H2O -> 2 H2 + O2), methane_burn (CH4 + 2 O2 -> CO2 + 2 H2O) and
    sabatier (CO2 + 4 H2 -> CH4 + 2 H2O);
  * research water_cycle (after chemistry_lab; also opens the shared Storage in Chemistry) and carbon_cycle
    (after molecular_synthesis and water_cycle), both off the wage curve;
  * the top-level `cycles` list;
  * the Storage's final port layout and the Chemistry tutorial's Water cycle chapter.

Pricing (the plan's "Pricing model"). A node's wage is the best value one building on one of its recipes adds a
second: (outputs - inputs) / craft time, for the recipes the cycle's research follows. Then, per recipe:
  loop_entropy = cycle wage x craft time x LOOP_MULT        every recipe named in a cycle (the best cycle's wage)
  heat         = max(0, wage x craft time - (outputs - inputs))   new cycle-step recipes only, so a step used
                                                             on its own (burn, then sink) earns about one wage
Products keep their prices: these recipes make items that are already priced. Recipe names follow the house
rule (named after their product, #336a); the picker method line tells Electrolysis from the Water recipe.
"""
import json
import math

from gamedata_edit import GameData, fmt_obj

LOOP_MULT = 1.5

g = GameData()
data = json.loads(g.text)
ITEMS = {i["id"]: i for i in data["items"]}
RECIPES = {r["id"]: r for r in data["recipes"]}
RESEARCH = {r["id"]: r for r in data["research"]}


def value(entries):
    return sum(ITEMS[e["item"]]["base_sell_value"] * e["quantity"] for e in entries)


def outputs_value(r):
    return ITEMS[r["output_item"]]["base_sell_value"] * r["output_quantity"] + value(r.get("byproducts") or [])


def gain(r):
    return outputs_value(r) - value(r["inputs"])


def wage_of(node):
    best = 0.0
    for rid in RESEARCH[node]["unlocks_recipes"]:
        r = RECIPES.get(rid)
        if r and r["inputs"] and r["base_craft_time"] > 0:
            best = max(best, gain(r) / r["base_craft_time"])
    return best


def nice(v):
    if v <= 0: return 0.0
    if v < 100: return float(math.ceil(v))
    p = 10 ** (int(math.log10(v)) - 1)
    return float(math.ceil(v / p) * p)


# ── Buildings ─────────────────────────────────────────────────────────────
template = g.get("buildings", "molecular_synthesizer")


def bank(**kw):
    o = dict(template)
    o.pop("_comment", None)
    # Cycle step buildings draw 2 L/s (not the synthesizer's 3) so one 10 L/s Spring runs a four-step cycle.
    o.update(structure_kind="None", world="world_chemistry", available_from_start=False, flow_draw=2.0)
    o.update(kw)
    return o


NEW_BUILDINGS = [
    bank(id="electrolyzer", display_name="Electrolyzer", building_id=32, supported_recipes=["electrolysis"],
         required_research="water_cycle", structure_kind="Electrolyzer",
         description="Splits water back into hydrogen and oxygen. On its own it undoes a reaction; on a closed "
                     "loop it is what keeps a cycle turning.",
         tutorial_note="Chemistry cycles: the step that returns water to gas in the Water and Methane cycles.",
         codex_entry="An electric current through water drives it apart: hydrogen at one electrode, oxygen at the other."),
    bank(id="combustor", display_name="Combustor", building_id=33,
         supported_recipes=["methane_burn", "ammonia_burn", "methanol_burn", "respiration"],
         required_research="carbon_cycle", structure_kind="Combustor",
         description="Burns fuel in oxygen. The heat pays entropy every burn, and the exhaust is worth more than the "
                     "fuel was.",
         tutorial_note="Chemistry cycles: the burn step of the Methane, Nitrogen and Methanol cycles, and respiration "
                       "in Photosynthesis.",
         codex_entry="Combustion is fast oxidation: carbon ends as carbon dioxide, hydrogen as water, and the bonds "
                     "broken on the way give up their energy as heat."),
    bank(id="sabatier_reactor", display_name="Sabatier Reactor", building_id=34,
         supported_recipes=["sabatier", "reverse_water_gas_shift"],
         required_research="carbon_cycle", structure_kind="SabatierReactor",
         description="Turns carbon dioxide and hydrogen back into fuel over a catalyst: methane (Sabatier), and later "
                     "carbon monoxide for methanol (reverse water-gas shift).",
         tutorial_note="Chemistry cycles: the methane-return step.",
         codex_entry="The Sabatier reaction, CO2 + 4 H2 -> CH4 + 2 H2O, is how a crewed station could make fuel "
                     "from its own breath."),
    bank(id="photobioreactor", display_name="Photobioreactor", building_id=35, supported_recipes=["photosynthesis"],
         required_research="photosynthesis", entropy_cost=250000, structure_kind="Photobioreactor",
         description="Algae in lit glass tubes turn carbon dioxide and water back into glucose and oxygen. It closes "
                     "the Photosynthesis cycle.",
         tutorial_note="Chemistry cycles: the photosynthesis step.",
         codex_entry="6 CO2 + 6 H2O + light -> C6H12O6 + 6 O2. Every breath you take runs the reaction backwards."),
]
prev = "molecular_synthesizer"
for b in NEW_BUILDINGS:
    if g.has("buildings", b["id"]): g.put("buildings", b)
    else: g.insert_after("buildings", prev, b)
    prev = b["id"]

# Storage: final port layout (rotation 0). Inputs first (Loop in, then Feed in), then outputs (Loop out, then
# Overflow): StorageSystem tells them apart by order.
#   Loop in   top-left cell, from above        - the loop's mouth (U-shaped stream above the Storage)
#   Feed in   bottom-left cell, from below     - takes what the loop and reserve need from a stream passing below
#   Loop out  top-right cell, upward           - beside the loop's head
#   Overflow  bottom-right cell, downward      - onto the stream below, downstream of Feed in, to the Calorimeter
g.update("buildings", "storage", ports=[
    {"port_type": "Input",  "local_cell": [0, 1], "local_facing": "South"},
    {"port_type": "Input",  "local_cell": [0, 0], "local_facing": "North"},
    {"port_type": "Output", "local_cell": [1, 1], "local_facing": "North"},
    {"port_type": "Output", "local_cell": [1, 0], "local_facing": "South"},
], structure_kind="Storage", description="Keeps a closed loop on its list. Fresh material comes in at Feed in and joins the loop only to "
               "replace what it loses; the loop comes back at Loop in and goes round again from Loop out; what the "
               "loop does not need leaves by Overflow.")

# ── Recipes ───────────────────────────────────────────────────────────────
recipe_template = g.get("recipes", "water")
NEW_RECIPE_IDS = ("electrolysis", "methane_burn", "sabatier", "ammonia_burn", "methanol_burn",
                  "reverse_water_gas_shift", "respiration", "photosynthesis")
# Each new recipe's id is fixed by its place in NEW_RECIPE_IDS (append only), so reruns never move or share one.
FIRST_ID = max(r["recipe_id"] for r in data["recipes"] if r["id"] not in NEW_RECIPE_IDS) + 1


def recipe(rid, name, inputs, out, out_q, byproducts, craft, building, research, note):
    o = dict(recipe_template)
    o.pop("_comment", None)
    o["recipe_id"] = FIRST_ID + NEW_RECIPE_IDS.index(rid)
    o.update(id=rid, display_name=name, inputs=inputs, output_item=out, output_quantity=out_q,
             byproducts=byproducts, base_craft_time=craft, valid_buildings=[building], required_research=research,
             simplification_note=note)
    return o


NEW_RECIPES = [
    recipe("electrolysis", "Hydrogen Gas", [{"item": "water", "quantity": 2}], "hydrogen_gas", 2,
           [{"item": "oxygen_gas", "quantity": 1}], 15.0, "electrolyzer", "water_cycle", "2 H2O -> 2 H2 + O2"),
    recipe("methane_burn", "Carbon Dioxide", [{"item": "methane", "quantity": 1}, {"item": "oxygen_gas", "quantity": 2}],
           "carbon_dioxide", 1, [{"item": "water", "quantity": 2}], 20.0, "combustor", "carbon_cycle",
           "CH4 + 2 O2 -> CO2 + 2 H2O"),
    recipe("sabatier", "Methane", [{"item": "carbon_dioxide", "quantity": 1}, {"item": "hydrogen_gas", "quantity": 4}],
           "methane", 1, [{"item": "water", "quantity": 2}], 30.0, "sabatier_reactor", "carbon_cycle",
           "CO2 + 4 H2 -> CH4 + 2 H2O"),
    # Phase 4: Nitrogen, Methanol and Photosynthesis cycles.
    recipe("ammonia_burn", "Nitrogen Gas", [{"item": "ammonia", "quantity": 4}, {"item": "oxygen_gas", "quantity": 3}],
           "nitrogen_gas", 2, [{"item": "water", "quantity": 6}], 30.0, "combustor", "nitrogen_cycle",
           "4 NH3 + 3 O2 -> 2 N2 + 6 H2O"),
    recipe("methanol_burn", "Carbon Dioxide", [{"item": "methanol", "quantity": 2}, {"item": "oxygen_gas", "quantity": 3}],
           "carbon_dioxide", 2, [{"item": "water", "quantity": 4}], 30.0, "combustor", "methanol_cycle",
           "2 CH3OH + 3 O2 -> 2 CO2 + 4 H2O"),
    recipe("reverse_water_gas_shift", "Carbon Monoxide",
           [{"item": "carbon_dioxide", "quantity": 1}, {"item": "hydrogen_gas", "quantity": 1}],
           "carbon_monoxide", 1, [{"item": "water", "quantity": 1}], 30.0, "sabatier_reactor", "methanol_cycle",
           "CO2 + H2 -> CO + H2O"),
    recipe("respiration", "Carbon Dioxide", [{"item": "glucose", "quantity": 1}, {"item": "oxygen_gas", "quantity": 6}],
           "carbon_dioxide", 6, [{"item": "water", "quantity": 6}], 45.0, "combustor", "photosynthesis",
           "C6H12O6 + 6 O2 -> 6 CO2 + 6 H2O"),
    recipe("photosynthesis", "Glucose", [{"item": "carbon_dioxide", "quantity": 6}, {"item": "water", "quantity": 6}],
           "glucose", 1, [{"item": "oxygen_gas", "quantity": 6}], 90.0, "photobioreactor", "photosynthesis",
           "6 CO2 + 6 H2O -> C6H12O6 + 6 O2"),
]
prev = "water"
for r in NEW_RECIPES:
    if g.has("recipes", r["id"]): g.put("recipes", r)
    else: g.insert_after("recipes", prev, r)
    prev = r["id"]
    RECIPES[r["id"]] = r

# ── Research ──────────────────────────────────────────────────────────────
research_template = g.get("research", "gas_compression")


def node(**kw):
    o = dict(research_template)
    o.update(effects=[], unlocks_items=[], unlocks_grid_expansion=False, unlocks_research=[])
    o.update(kw)
    return o


NEW_RESEARCH = [
    node(id="water_cycle", display_name="Water Cycle", prerequisites=["chemistry_lab"], depth_in_tree=4,
         cost_base_currency=210000, duration_seconds=60,
         unlocks_recipes=["electrolysis"], unlocks_buildings=["storage", "electrolyzer"],
         description="Close your first loop: burn hydrogen into water, split the water back with the Electrolyzer, "
                     "and let a Storage keep the loop full. A closed cycle pays every turn with nothing used up.",
         codex_entry="Water never runs out on Earth: it evaporates, rains and flows back. Close a loop the same way "
                     "and the same atoms work for you again and again."),
    node(id="carbon_cycle", display_name="Methane Cycle", prerequisites=["molecular_synthesis", "water_cycle"],
         depth_in_tree=5, cost_base_currency=420000, duration_seconds=300,
         unlocks_recipes=["methane_burn", "sabatier"], unlocks_buildings=["combustor", "sabatier_reactor"],
         description="Burn methane for heat, split the water it leaves, and turn its carbon dioxide back into "
                     "methane with the hydrogen. Four steps, one loop, no fuel bought.",
         codex_entry="Burning fuel and making it again from the exhaust: the dream of every closed habitat."),
    node(id="nitrogen_cycle", display_name="Nitrogen Cycle", prerequisites=["nitrogen_fixation", "carbon_cycle"],
         depth_in_tree=6, cost_base_currency=480000, duration_seconds=300,
         unlocks_recipes=["ammonia_burn"], unlocks_buildings=[],
         description="Ammonia burns clean: nitrogen and water, no carbon. Split the water, fix the nitrogen back into "
                     "ammonia, and burn it again.",
         codex_entry="Ammonia is a carbon-free fuel: 4 NH3 + 3 O2 -> 2 N2 + 6 H2O. The Haber process makes it again "
                     "from the nitrogen and hydrogen."),
    node(id="methanol_cycle", display_name="Methanol Cycle", prerequisites=["carbonyl_chemistry", "carbon_cycle"],
         depth_in_tree=8, cost_base_currency=1600000, duration_seconds=600, block="chem_small_molecules",
         unlocks_recipes=["methanol_burn", "reverse_water_gas_shift"], unlocks_buildings=[],
         description="An e-fuel loop: burn methanol, turn its carbon dioxide into carbon monoxide with hydrogen from "
                     "split water, and make methanol again in the Catalytic Reactor.",
         codex_entry="Methanol made from captured CO2 and green hydrogen is one of the fuels a carbon-neutral "
                     "industry could run on."),
    node(id="photosynthesis", display_name="Photosynthesis", prerequisites=["sugars"],
         depth_in_tree=16, cost_base_currency=10000000, duration_seconds=1500, block="chem_building_blocks",
         unlocks_recipes=["respiration", "photosynthesis"], unlocks_buildings=["photobioreactor"],
         description="Life's own cycle: respire glucose to carbon dioxide and water for heat, and let a "
                     "Photobioreactor turn them back into glucose and oxygen.",
         codex_entry="Respiration and photosynthesis are the same reaction run both ways. Together they have kept "
                     "Earth's air in balance for two billion years."),
]
prev = "gas_compression"
for r in NEW_RESEARCH:
    if g.has("research", r["id"]): g.put("research", r)
    else: g.insert_after("research", prev, r)
    prev = r["id"]
    RESEARCH[r["id"]] = r
for parent, child in (("chemistry_lab", "water_cycle"), ("molecular_synthesis", "carbon_cycle"),
                      ("nitrogen_fixation", "nitrogen_cycle"), ("carbonyl_chemistry", "methanol_cycle"),
                      ("sugars", "photosynthesis")):
    p = g.get("research", parent)
    if child not in p["unlocks_research"]:
        g.update("research", parent, unlocks_research=p["unlocks_research"] + [child])

# ── Cycles ────────────────────────────────────────────────────────────────
CYCLES = [
    {"id": "water_cycle", "display_name": "Water Cycle", "research": "water_cycle", "follows": "chemistry_lab",
     "description": "2 H2 + O2 -> 2 H2O, then 2 H2O -> 2 H2 + O2.",
     "steps": [{"recipe": "water", "crafts_per_loop": 1}, {"recipe": "electrolysis", "crafts_per_loop": 1}],
     "loop_target": [{"item": "hydrogen_gas", "quantity": 8}, {"item": "oxygen_gas", "quantity": 4}]},
    {"id": "methane_cycle", "display_name": "Methane Cycle", "research": "carbon_cycle", "follows": "molecular_synthesis",
     "description": "Burn CH4 in O2, split the water, and return CO2 + H2 to CH4 (Sabatier).",
     "steps": [{"recipe": "methane_burn", "crafts_per_loop": 1}, {"recipe": "electrolysis", "crafts_per_loop": 2},
               {"recipe": "sabatier", "crafts_per_loop": 1}],
     "loop_target": [{"item": "methane", "quantity": 4}, {"item": "oxygen_gas", "quantity": 8}]},
    {"id": "nitrogen_cycle", "display_name": "Nitrogen Cycle", "research": "nitrogen_cycle", "follows": "nitrogen_fixation",
     "description": "Burn NH3 to N2 + H2O, split the water, and fix N2 + 3 H2 back into ammonia.",
     "steps": [{"recipe": "ammonia_burn", "crafts_per_loop": 1}, {"recipe": "electrolysis", "crafts_per_loop": 3},
               {"recipe": "ammonia", "crafts_per_loop": 2}],
     "loop_target": [{"item": "ammonia", "quantity": 8}, {"item": "oxygen_gas", "quantity": 6}]},
    {"id": "methanol_cycle", "display_name": "Methanol Cycle", "research": "methanol_cycle", "follows": "carbonyl_chemistry",
     "description": "Burn CH3OH, shift CO2 + H2 to CO, split the water, and make methanol from CO + 2 H2.",
     "steps": [{"recipe": "methanol_burn", "crafts_per_loop": 1}, {"recipe": "reverse_water_gas_shift", "crafts_per_loop": 2},
               {"recipe": "electrolysis", "crafts_per_loop": 3}, {"recipe": "methanol", "crafts_per_loop": 2}],
     "loop_target": [{"item": "methanol", "quantity": 4}, {"item": "oxygen_gas", "quantity": 6}]},
    {"id": "photosynthesis", "display_name": "Photosynthesis", "research": "photosynthesis", "follows": "sugars",
     "description": "Respire glucose to CO2 + H2O, then photosynthesise them back into glucose and O2.",
     "steps": [{"recipe": "respiration", "crafts_per_loop": 1}, {"recipe": "photosynthesis", "crafts_per_loop": 1}],
     "loop_target": [{"item": "glucose", "quantity": 2}, {"item": "oxygen_gas", "quantity": 12}]},
]

# Every cycle closes: the atoms each loop makes equal what it uses (checked by ChemistryCycleTests too).
for c in CYCLES:
    net = {}
    for s in c["steps"]:
        r = RECIPES[s["recipe"]]
        n = s["crafts_per_loop"]
        for e in r["inputs"]: net[e["item"]] = net.get(e["item"], 0) - e["quantity"] * n
        net[r["output_item"]] = net.get(r["output_item"], 0) + r["output_quantity"] * n
        for e in r.get("byproducts") or []: net[e["item"]] = net.get(e["item"], 0) + e["quantity"] * n
    assert all(v == 0 for v in net.values()), (c["id"], net)

# Pricing
loop_pay = {}
heat = {}
cycle_step_recipes = {r["id"] for r in NEW_RECIPES}
for c in CYCLES:
    w = wage_of(c["follows"])
    for s in c["steps"]:
        r = RECIPES[s["recipe"]]
        loop_pay[r["id"]] = max(loop_pay.get(r["id"], 0.0), nice(w * r["base_craft_time"] * LOOP_MULT))
        if r["id"] in cycle_step_recipes and r["id"] not in heat:
            heat[r["id"]] = nice(max(0.0, w * r["base_craft_time"] - gain(r)))
for rid, pay in loop_pay.items():
    g.update("recipes", rid, loop_entropy=pay, heat=heat.get(rid, 0.0))

cycles_json = [{k: v for k, v in c.items() if k != "follows"} for c in CYCLES]
if '\n  "cycles": [' in g.text:
    s, e = g._section("cycles")
    g.text = g.text[:s] + "[\n" + ",\n".join(fmt_obj(c) for c in cycles_json) + "\n  ]" + g.text[e + 1:]
else:
    end = g.text.rstrip().rfind("}")
    g.text = g.text[:end].rstrip() + ',\n  "cycles": [\n' + ",\n".join(fmt_obj(c) for c in cycles_json) + "\n  ]\n}\n"

# ── Dialogues ─────────────────────────────────────────────────────────────


def dialogue(did, *texts):
    return {"id": did, "lines": [{"speaker_name": "The Architect", "text": t, "portrait_path": "TODO",
                                  "pause_game": False, "highlight_target": "", "action": ""} for t in texts]}


DIALOGUES = [
    dialogue("chem_tut_cycle",
             "Burning hydrogen makes water. Running a current through water splits it back into hydrogen and oxygen.",
             "Do both on one loop and the same atoms go round and round. Every turn pays entropy, and nothing is used up. "
             "Study the Water Cycle."),
    dialogue("chem_tut_storage",
             "A Storage keeps a loop on its list. Place it with its corner on the glowing tile, just above the first "
             "stream.",
             "Its Feed in, on the bottom edge, takes the hydrogen and oxygen the loop needs from the first stream as they "
             "pass. Whatever the loop does not need leaves by Overflow, back onto that stream and on to the Calorimeter."),
    dialogue("chem_tut_loop",
             "The loop needs its own water. Place a Spring on the glowing tile, then trace a channel from the tile below it "
             "round in a U, ending back on the tile above the Storage's left half. That stream's mouth is the Storage."),
    dialogue("chem_tut_loop_synth",
             "Now the loop's own reaction. Place a Molecular Synthesizer under the loop, on the glowing tile, and set it "
             "to Water."),
    dialogue("chem_tut_electrolyzer",
             "Then the Electrolyzer, on the glowing tile inside the U. It takes the water the Synthesizer makes and drops "
             "hydrogen and oxygen back into the stream."),
    dialogue("chem_tut_cycle_done",
             "The cycle is running. The Synthesizer and the Electrolyzer now pay loop entropy every craft, half as much "
             "again as a building on a straight line earns.",
             "The vents keep pouring gas down the first stream, but the Storage only takes what the loop loses. Raise "
             "its counts to keep more going round and both buildings busy."),
]
prev = "chem_tut_flow"
for d in DIALOGUES:
    if g.has("dialogues", d["id"]): g.put("dialogues", d)
    else: g.insert_after("dialogues", prev, d)
    prev = d["id"]

# ── Chemistry tutorial: the Water cycle chapter ───────────────────────────
WATER_RECIPE = RECIPES["water"]["recipe_id"]
ELECTROLYSIS = RECIPES["electrolysis"]["recipe_id"]


def step(sid, hint, cond, **on_enter):
    return {"id": sid, "hint": hint, "advance_condition": cond, "on_enter": on_enter}


# The chapter opens with its own grant, so a player who finished the tutorial before the chapter existed (and is
# taken back to it, TutorialFlows.CatchUpStep) can afford it too. New players get the same total as before:
# chem_grant 700k + this 320k.
CHAPTER_GRANT = 320000
CHAPTER = [
    {"id": "chem_cycle_grant", "hint": "", "advance_condition": {"type": "Auto"}, "on_enter": {},
     "reward_entropy": CHAPTER_GRANT},
    step("chem_cycle_intro", "", {"type": "UiEvent", "ui_event_id": "dialogue_complete"}, dialogue_id="chem_tut_cycle"),
    step("chem_research_cycle", "Open Research and study the Water Cycle (it needs the Chemistry Lab).",
         {"type": "ResearchUnlocked", "research_id": "water_cycle"}, pulse_button_id="btn-research"),
    step("chem_place_storage", "Place a Storage with its corner on the glowing tile, above the first stream.",
         {"type": "BuildingMin", "building_id": "storage", "min_count": 1},
         dialogue_id="chem_tut_storage", pulse_button_id="btn-place-storage", highlight_target="cells:7,11",
         highlight_mode="Full"),
    step("chem_place_spring_2", "Place a second Spring on the glowing tile.",
         {"type": "BuildingMin", "building_id": "spring", "min_count": 2},
         dialogue_id="chem_tut_loop", pulse_button_id="btn-place-spring", highlight_target="cells:8,14",
         highlight_mode="Full"),
    step("chem_draw_loop", "Trace a channel from below the new Spring round in a U and end it on the tile above the "
                           "Storage's left half.",
         {"type": "ConveyorLinked", "from_building_id": "spring", "building_id": "storage", "min_count": 1},
         pulse_button_id="btn-place-conveyor", highlight_target="cells:8,13>7,13", highlight_mode="Full"),
    step("chem_loop_synth", "Place a Molecular Synthesizer under the loop on the glowing tile and set it to Water.",
         {"type": "BuildingRecipeSet", "building_id": "molecular_synthesizer", "recipe_id": WATER_RECIPE, "min_count": 2},
         dialogue_id="chem_tut_loop_synth", pulse_button_id="btn-place-molecular_synthesizer",
         highlight_target="cells:9,12", highlight_mode="Full"),
    step("chem_place_electrolyzer", "Place an Electrolyzer on the glowing tile inside the U.",
         {"type": "BuildingRecipeSet", "building_id": "electrolyzer", "recipe_id": ELECTROLYSIS},
         dialogue_id="chem_tut_electrolyzer", pulse_button_id="btn-place-electrolyzer",
         highlight_target="cells:10,14", highlight_mode="Full"),
    step("chem_storage_target", "Tap the Storage and press Use Water Cycle.",
         {"type": "StorageTargetSet"}, highlight_target="storage", highlight_mode="VisualOnly"),
    step("chem_cycle_running", "Watch the Storage fill the loop from the first stream. Then the cycle runs.",
         {"type": "CycleRunning", "cycle_id": "water_cycle"}),
    step("chem_cycle_done", "", {"type": "UiEvent", "ui_event_id": "dialogue_complete"}, dialogue_id="chem_tut_cycle_done"),
]
CHAPTER_IDS = {s["id"] for s in CHAPTER} | {"chem_loop_h2", "chem_loop_o2", "chem_loop_extractors"}

tut = g.get("world_tutorials", "tutorial_chemistry")
steps = [s for s in tut["steps"] if s["id"] not in CHAPTER_IDS]
at = next(i for i, s in enumerate(steps) if s["id"] == "chem_calorimeter") + 1
steps[at:at] = CHAPTER
for s in steps:
    if s["id"] == "chem_grant": s["reward_entropy"] = 700000
tut["steps"] = steps
# Players past chem_cycle_grant who never saw the chapter (they finished the tutorial before it existed) are taken
# back to it once, on their next visit to Chemistry.
tut["chapters"] = [{"id": "water_cycle", "first_step": "chem_cycle_grant"}]
g.put("world_tutorials", tut)

g.save()
print("cycles:", {c["id"]: wage_of(c["follows"]) for c in CYCLES})
print("loop_entropy:", loop_pay)
print("heat:", heat)
