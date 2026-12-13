"""Uses for the mined salts (docs/agents/tasks/feature-chem-acids-bases.md, 2026-12-08): the Lime Cycle and
acid + base recipes.

    python scripts/chemistry_salts.py           # edits Assets/Data/game_data.json in place (idempotent)
    python scripts/chemistry_salts.py --check   # exit 1 if game_data.json differs from what this script writes

Then run MobileIdleBuilder > Import Game Data in the Editor.

Adds, all in Chemistry, after `mineral_salts` (Halite, Sylvite and Limestone beds):
  * research `lime_cycle` (off the curve) and `acids_and_bases` after it, each with an intro dialogue;
  * items quicklime, slaked lime, hydrochloric acid, sodium sulfate, calcium chloride, gypsum, bone mineral,
    saltpeter, sal ammoniac;
  * the Lime Cycle: calcination (Combustor, the kiln), slaking (Molecular Synthesizer), carbonation (Sabatier
    Reactor), a closed loop in `cycles`;
  * six Compound Synthesizer recipes, one acid meeting one base or salt each;
  * bone mineral in the Path to Biology's third stage.

Pricing: the Item Timeline plan's formula (economy_plan.py) at limestone's day, without adding rows to the plan
(new rows would move every later row of phase c5 and reprice the game): a new product is worth its inputs, less its
byproducts, plus wage x craft time, so one building on the recipe earns about one wage. Salt cake makes two new
items, so HCl and sodium sulfate share its value per unit. The three cycle steps get `loop_entropy` (wage x craft x
1.5, like chemistry_cycles.py) and `heat` (whatever the step's value gain leaves short of one wage).
"""
import json
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import economy_plan  # noqa: E402
from gamedata_edit import GameData, fmt_obj  # noqa: E402

LOOP_MULT = 1.5

g = GameData()
before = g.text
data = json.loads(g.text)
ITEMS = {i["id"]: i for i in data["items"]}
RECIPES = {r["id"]: r for r in data["recipes"]}
RESEARCH = {r["id"]: r for r in data["research"]}

plan = economy_plan.build(economy_plan.load())
WAGE = next(r for r in plan["proposal"] if r["id"] == "limestone")["wage"]


def nice(v):
    return economy_plan.nice(v)


def q(item, n=1):
    return {"item": item, "quantity": n}


def value(entries):
    return sum(ITEMS[e["item"]]["base_sell_value"] * e["quantity"] for e in entries)


# ── Items ─────────────────────────────────────────────────────────────────
NEW_ITEM_IDS = ("quicklime", "slaked_lime", "hydrochloric_acid", "sodium_sulfate", "calcium_chloride", "gypsum",
                "bone_mineral", "potassium_nitrate", "ammonium_chloride")
FIRST_ITEM = max(i["item_id"] for i in data["items"] if i["id"] not in NEW_ITEM_IDS) + 1
item_template = dict(ITEMS["phosphoric_acid"])

ITEM_TEXT = {   # id: (name, symbol, codex)
    "quicklime": ("Quicklime", "CaO", "Calcium oxide: limestone burned in a kiln. It hisses and heats up when it meets water."),
    "slaked_lime": ("Slaked Lime", "Ca(OH)₂",
                    "Calcium hydroxide, the first strong base. Lime mortar sets as it takes carbon dioxide back from the air."),
    "hydrochloric_acid": ("Hydrochloric Acid", "HCl", "Hydrogen chloride. Your stomach makes it to digest food."),
    "sodium_sulfate": ("Sodium Sulfate", "Na₂SO₄", "Salt cake, left over when salt meets sulfuric acid. Glass and paper are made with it."),
    "calcium_chloride": ("Calcium Chloride", "CaCl₂", "What limestone becomes in acid, with a fizz of carbon dioxide. It melts ice on roads."),
    "gypsum": ("Gypsum", "CaSO₄", "Calcium sulfate: plaster, chalk and the crystals of desert caves."),
    "bone_mineral": ("Bone Mineral", "Ca₃(PO₄)₂", "Calcium phosphate. The hard part of bones and teeth."),
    "potassium_nitrate": ("Saltpeter", "KNO₃", "Potassium nitrate: a fertiliser, and the oxidiser in gunpowder."),
    "ammonium_chloride": ("Sal Ammoniac", "NH₄Cl", "Ammonium chloride: the white smoke where ammonia meets hydrochloric acid."),
}

# ── Recipes ───────────────────────────────────────────────────────────────
NEW_RECIPE_IDS = ("calcination", "slaking", "carbonation", "salt_cake", "limestone_fizz", "gypsum", "bone_mineral",
                  "saltpeter", "sal_ammoniac")
FIRST_RECIPE = max(r["recipe_id"] for r in data["recipes"] if r["id"] not in NEW_RECIPE_IDS) + 1
recipe_template = dict(RECIPES["water"])
recipe_template.pop("_comment", None)
for k in ("heat", "loop_entropy"):
    recipe_template.pop(k, None)

#   id, name, inputs, output, out_q, byproducts, craft s, building, research, equation
LIME = [
    ("calcination", "Quicklime", [q("limestone")], "quicklime", 1, [q("carbon_dioxide")], 30.0, "combustor",
     "lime_cycle", "CaCO3 -> CaO + CO2"),
    ("slaking", "Slaked Lime", [q("quicklime"), q("water")], "slaked_lime", 1, [], 20.0, "molecular_synthesizer",
     "lime_cycle", "CaO + H2O -> Ca(OH)2"),
    ("carbonation", "Limestone", [q("slaked_lime"), q("carbon_dioxide")], "limestone", 1, [q("water")], 30.0,
     "sabatier_reactor", "lime_cycle", "Ca(OH)2 + CO2 -> CaCO3 + H2O"),
]
ACID_BASE = [
    ("salt_cake", "Hydrochloric Acid", [q("halite", 2), q("sulfuric_acid")], "hydrochloric_acid", 2,
     [q("sodium_sulfate")], 60.0, "compound_synthesizer", "acids_and_bases", "2 NaCl + H2SO4 -> 2 HCl + Na2SO4"),
    ("limestone_fizz", "Calcium Chloride", [q("limestone"), q("hydrochloric_acid", 2)], "calcium_chloride", 1,
     [q("carbon_dioxide"), q("water")], 45.0, "compound_synthesizer", "acids_and_bases",
     "CaCO3 + 2 HCl -> CaCl2 + CO2 + H2O"),
    ("gypsum", "Gypsum", [q("slaked_lime"), q("sulfuric_acid")], "gypsum", 1, [q("water", 2)], 60.0,
     "compound_synthesizer", "acids_and_bases", "Ca(OH)2 + H2SO4 -> CaSO4 + 2 H2O"),
    ("bone_mineral", "Bone Mineral", [q("slaked_lime", 3), q("phosphoric_acid", 2)], "bone_mineral", 1,
     [q("water", 6)], 90.0, "compound_synthesizer", "acids_and_bases", "3 Ca(OH)2 + 2 H3PO4 -> Ca3(PO4)2 + 6 H2O"),
    ("saltpeter", "Saltpeter", [q("sylvite"), q("nitric_acid")], "potassium_nitrate", 1, [q("hydrochloric_acid")],
     60.0, "compound_synthesizer", "acids_and_bases", "KCl + HNO3 -> KNO3 + HCl"),
    ("sal_ammoniac", "Sal Ammoniac", [q("ammonia"), q("hydrochloric_acid")], "ammonium_chloride", 1, [], 45.0,
     "compound_synthesizer", "acids_and_bases", "NH3 + HCl -> NH4Cl"),
]


def recipe(rid, name, inputs, out, out_q, byproducts, craft, building, research, note):
    o = dict(recipe_template)
    o["recipe_id"] = FIRST_RECIPE + NEW_RECIPE_IDS.index(rid)
    o.update(id=rid, display_name=name, inputs=inputs, output_item=out, output_quantity=out_q,
             byproducts=byproducts, base_craft_time=craft, valid_buildings=[building], required_research=research,
             simplification_note=note, planned=True)
    return o


# ── Prices, in recipe order: each new product = inputs - byproducts + wage x craft ──
price = {}
for i, iid in enumerate(NEW_ITEM_IDS):
    ITEMS[iid] = {"base_sell_value": 0.0}   # filled below; lets value() see them


def set_price(iid, v):
    price[iid] = nice(v)
    ITEMS[iid]["base_sell_value"] = price[iid]


for rid, _, ins, out, out_q, byp, craft, *_ in LIME + ACID_BASE:
    if rid == "carbonation":
        continue   # makes limestone back: keeps its price, paid by heat
    work = WAGE * craft
    if rid == "salt_cake":   # two new products share the craft's value per unit
        per = (value(ins) + work) / (out_q + byp[0]["quantity"])
        set_price("hydrochloric_acid", per)
        set_price("sodium_sulfate", per)
        continue
    set_price(out, (value(ins) - value(byp) + work) / out_q)

# ── Research ──────────────────────────────────────────────────────────────
research_template = dict(RESEARCH["photosynthesis"])
SALTS = RESEARCH["mineral_salts"]


def node(**kw):
    o = dict(research_template)
    o.update(effects=[], unlocks_items=[], unlocks_grid_expansion=False, unlocks_research=[], unlocks_buildings=[])
    o.update(kw)
    return o


NEW_RESEARCH = [
    node(id="lime_cycle", display_name="Lime Cycle", prerequisites=["mineral_salts"], depth_in_tree=14,
         cost_base_currency=nice(SALTS["cost_base_currency"] * 1.1), duration_seconds=600,
         unlocks_items=["quicklime", "slaked_lime"], unlocks_recipes=["calcination", "slaking", "carbonation"],
         unlocks_buildings=["combustor", "sabatier_reactor"], unlocks_research=["acids_and_bases"],
         intro_dialogue="chem_lime_cycle",
         description="Burn limestone to quicklime in the Combustor, slake it with water, and let the slaked lime take "
                     "the carbon dioxide back into limestone. A closed loop, and your first strong base.",
         codex_entry="Lime mortar sets the same way: slaked lime slowly takes carbon dioxide from the air and turns "
                     "back into stone."),
    node(id="acids_and_bases", display_name="Acids and Bases", prerequisites=["lime_cycle"], depth_in_tree=15,
         cost_base_currency=nice(SALTS["cost_base_currency"] * 1.16), duration_seconds=900,
         unlocks_items=["hydrochloric_acid", "sodium_sulfate", "calcium_chloride", "gypsum", "bone_mineral",
                        "potassium_nitrate", "ammonium_chloride"],
         unlocks_recipes=["salt_cake", "limestone_fizz", "gypsum", "bone_mineral", "saltpeter", "sal_ammoniac"],
         intro_dialogue="chem_acids_bases",
         description="An acid and a base make a salt and water. Put your salts to work: hydrochloric acid from rock "
                     "salt, saltpeter from potash, gypsum and bone mineral from slaked lime.",
         codex_entry="Neutralisation: the hydrogen of the acid and the hydroxide of the base become water, and what "
                     "is left is a salt."),
]
for n in NEW_RESEARCH:
    n["block"] = SALTS["block"]

DIALOGUES = {
    "chem_lime_cycle": [
        "Limestone burned in the Combustor gives quicklime and carbon dioxide. Add water and it becomes slaked lime, "
        "your first strong base.",
        "Slaked lime takes the carbon dioxide back and turns into limestone again. Close the loop with a Cycle Filter "
        "set to Use Lime Cycle and it pays every turn.",
    ],
    "chem_acids_bases": [
        "An acid and a base make a salt and water. The Compound Synthesizer can now make salts from your acids.",
        "Bone mineral, from slaked lime and phosphoric acid, is part of the Path to Biology. Send it to the Calorimeter.",
    ],
}

# ── Cycle ─────────────────────────────────────────────────────────────────
CYCLE = {"id": "lime_cycle", "display_name": "Lime Cycle", "research": "lime_cycle",
         "description": "Burn CaCO3 to CaO + CO2, slake it with water, then Ca(OH)2 + CO2 -> CaCO3 + H2O.",
         "steps": [{"recipe": "calcination", "crafts_per_loop": 1}, {"recipe": "slaking", "crafts_per_loop": 1},
                   {"recipe": "carbonation", "crafts_per_loop": 1}],
         "loop_target": [q("limestone", 4), q("water", 4)]}

# ── Write ─────────────────────────────────────────────────────────────────
prev = "limestone"
for iid in NEW_ITEM_IDS:
    name, sym, codex = ITEM_TEXT[iid]
    o = dict(item_template)
    o.update(id=iid, display_name=name, symbol=sym, item_id=FIRST_ITEM + NEW_ITEM_IDS.index(iid), codex_entry=codex,
             base_sell_value=price[iid])
    if g.has("items", iid): g.put("items", o)
    else: g.insert_after("items", prev, o)
    prev = iid

new_recipes = [recipe(*r) for r in LIME + ACID_BASE]
loop = {}
for r in new_recipes:
    gain = (price.get(r["output_item"]) or ITEMS[r["output_item"]]["base_sell_value"]) * r["output_quantity"] \
        + value(r["byproducts"]) - value(r["inputs"])
    if r["required_research"] == "lime_cycle":
        r["heat"] = nice(max(0.0, WAGE * r["base_craft_time"] - gain))
        r["loop_entropy"] = nice(WAGE * r["base_craft_time"] * LOOP_MULT)
        loop[r["id"]] = (r["heat"], r["loop_entropy"])
    RECIPES[r["id"]] = r
for anchor, group in (("photosynthesis", new_recipes[:3]), ("nitric_acid", new_recipes[3:])):
    prev = anchor
    for r in group:
        if g.has("recipes", r["id"]): g.put("recipes", r)
        else: g.insert_after("recipes", prev, r)
        prev = r["id"]

for bid, rids in (("combustor", ["calcination"]), ("molecular_synthesizer", ["slaking"]),
                  ("sabatier_reactor", ["carbonation"]),
                  ("compound_synthesizer", [r["id"] for r in new_recipes[3:]])):
    b = g.get("buildings", bid)
    have = list(b["supported_recipes"])
    want = have + [r for r in rids if r not in have]
    if want != have: g.update("buildings", bid, supported_recipes=want)

prev = "photosynthesis"
for n in NEW_RESEARCH:
    if g.has("research", n["id"]): g.put("research", n)
    else: g.insert_after("research", prev, n)
    prev = n["id"]
salts = g.get("research", "mineral_salts")
if "lime_cycle" not in salts["unlocks_research"]:
    g.update("research", "mineral_salts", unlocks_research=salts["unlocks_research"] + ["lime_cycle"])

prev = "chem_tut_cycle_done"
for did, lines in DIALOGUES.items():
    d = {"id": did, "lines": [{"speaker_name": "The Architect", "text": t, "portrait_path": "TODO", "pause_game": True,
                               "highlight_target": "", "action": ""} for t in lines]}
    if g.has("dialogues", did): g.put("dialogues", d)
    else: g.insert_after("dialogues", prev, d)
    prev = did

# The cycle closes: every atom a loop makes, it uses (ChemistryCycleTests checks this too).
net = {}
for s in CYCLE["steps"]:
    r = RECIPES[s["recipe"]]
    for e in r["inputs"]: net[e["item"]] = net.get(e["item"], 0) - e["quantity"]
    net[r["output_item"]] = net.get(r["output_item"], 0) + r["output_quantity"]
    for e in r["byproducts"]: net[e["item"]] = net.get(e["item"], 0) + e["quantity"]
assert all(v == 0 for v in net.values()), net

cycles = [c for c in json.loads(g.text)["cycles"] if c["id"] != CYCLE["id"]] + [CYCLE]
s, e = g._section("cycles")
g.text = g.text[:s] + "[\n" + ",\n".join(fmt_obj(c) for c in cycles) + "\n  ]" + g.text[e + 1:]

# Path to Biology, stage 3: bone mineral joins the building blocks.
OLD_STAGE = ('"description": "An amino acid, a sugar and a base: the first letters of life\'s alphabet.", "items": '
             '[{"item": "glycine", "quantity": 40}, {"item": "glucose", "quantity": 60}, {"item": "adenine", "quantity": 30}]')
NEW_STAGE = ('"description": "An amino acid, a sugar, a base and bone mineral: the first letters of life\'s alphabet, '
             'and its frame.", "items": [{"item": "glycine", "quantity": 40}, {"item": "glucose", "quantity": 60}, '
             '{"item": "adenine", "quantity": 30}, {"item": "bone_mineral", "quantity": 30}]')
if NEW_STAGE not in g.text:
    assert g.text.count(OLD_STAGE) == 1, "bio_task_3 changed: update OLD_STAGE"
    g.text = g.text.replace(OLD_STAGE, NEW_STAGE)

if "--check" in sys.argv:
    differs = g.text != before
    print("game_data.json differs" if differs else "game_data.json matches")
    sys.exit(1 if differs else 0)
g.save()
print(f"wage at limestone {WAGE:.1f}/s")
print("prices:", price)
print("cycle steps (heat, loop_entropy):", loop)
print("research:", {n["id"]: n["cost_base_currency"] for n in NEW_RESEARCH})
