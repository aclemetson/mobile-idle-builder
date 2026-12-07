"""Physics lattice, phase L2 (scenario D, owner 2026-12-05): docs/agents/tasks/feature-physics-lattice.md.

    python scripts/physics_lattice_l2.py            # preview: print what would change
    python scripts/physics_lattice_l2.py --apply    # write game_data.json and docs/balance/item-timeline-plan.json

Run after physics_lattice.py (L1). Afterwards: `python scripts/wall_gates.py`, `python scripts/prestige_plan.py` and the
CI checks (`economy_plan.py --check`, `wall_gates.py --check`, `nucleon_pacing.py --check`, `mine_pacing.py --check`).

What it does:
- Photon field (field type Photon), bought from the Build menu after Mid Elements. It yields the Gamma Photon the
  Fusion Reactor already gives off, so fusion byproducts and the field feed the same part.
- Plasma (Hydrogen + Gamma Photon) in the Atom Generator; Magnesium, Silicon, Sulfur and Argon each take one.
- Deuterium Extractor: a 2x3 field building over two rows of quark fields and a row of lepton fields
  (`field_layout`, owner 2026-12-05) that makes Deuterium straight from them, one a second. Research
  `deuterium_extraction` right after the tutorial (First Fusion; priced low, 25K, so early runs keep their pace).
  Since moved by hand (2026-12-06, owner): after CNO Cycle at 370K / 5 min, and the Extractor draws 40 eV.
"""
import copy
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import economy_plan as ep                 # noqa: E402
from gamedata_edit import GameData        # noqa: E402

PLAN = ep.PLAN
APPLY = "--apply" in sys.argv

PLASMA = "plasma"
PHOTON = "gamma_photon"
EXTRACTOR = "deuterium_extractor"
EXTRACT = "extract_deuterium"
RESEARCH = "deuterium_extraction"
PLASMA_RECIPES = ["fuse_magnesium", "fuse_silicon", "fuse_sulfur", "fuse_argon"]
PLASMA_ROWS = ["magnesium", "silicon", "sulfur", "argon"]

PHOTON_FIELD = {
    "id": "photon_field", "display_name": "Photon Field", "field_type": "Photon",
    "drops": [{"item": PHOTON, "weight": 1.0}], "tap_cooldown_seconds": 2.0, "field_color": "#FFE98A",
    "field_icon_path": "TODO", "purchase_research": "mid_elements", "purchase_cost_base": 100000,
    "purchase_cost_multiplier": 2.0, "purchase_group_size": 1,
    "codex_entry": "A region bright with free light. Tap to catch a Gamma Photon, the same light a Fusion Reactor "
                   "gives off. Photons heat Hydrogen into Plasma.",
    "world": "world_physics"}

PLASMA_ITEM_CODEX = ("Hydrogen heated by gamma light until its electrons fly off: a glowing gas of bare nuclei. "
                     "Burning shells of Carbon, Oxygen and Neon only light up inside it.")


def edit_plan(plan):
    plan = copy.deepcopy(plan)
    rows = plan["proposal"]
    by = {r["id"]: r for r in rows}
    if PLASMA in by:
        raise SystemExit("the plan already has plasma: physics_lattice_l2.py was applied")
    for iid in PLASMA_ROWS:
        by[iid]["inputs"] = by[iid]["inputs"] + [{"item": PLASMA, "q": 1}]
    r = {"id": PLASMA, "name": "Plasma", "world": "world_physics", "phase": by["magnesium"]["phase"],
         "status": "new", "builtDays": None, "pinDay": None, "z": 0, "how": "part", "node": "mid_elements",
         "builtValue": None, "inputs": [{"item": "hydrogen", "q": 1}, {"item": PHOTON, "q": 1}], "craft": 5.0,
         "outQ": 1}
    rows.insert(rows.index(by["magnesium"]), r)
    plan["generated"] = "2026-12-05"
    return plan


def main():
    raw = ep.load(PLAN)
    new_raw = edit_plan(raw)
    new = ep.build(copy.deepcopy(new_raw))
    gd_json = json.loads(ep.GAME_DATA.read_text(encoding="utf-8"))
    if any(i["id"] == PLASMA for i in gd_json["items"]):
        raise SystemExit("game_data.json already has plasma: physics_lattice_l2.py was applied")
    gd_items = {i["id"]: i for i in gd_json["items"]}
    values, out = {}, []
    for r in new["proposal"]:
        m = r.get("value")
        if m is None:
            continue
        if r["id"] not in gd_items:
            values[r["id"]] = m
            out.append(f"value    {r['id']:22s} {'new':>16s} -> {m:>16,.1f}")
            continue
        g = gd_items[r["id"]].get("base_sell_value") or 0
        if abs(g - m) > max(1.0, ep.TOLERANCE * max(abs(g), abs(m))):
            values[r["id"]] = m
            out.append(f"value    {r['id']:22s} {g:>16,.1f} -> {m:>16,.1f}")
    print("\n".join(out) or "no value changes")
    if not APPLY:
        return

    gd = GameData()
    recipes = {r["id"]: r for r in gd_json["recipes"]}
    buildings = {b["id"]: b for b in gd_json["buildings"]}
    research = {r["id"]: r for r in gd_json["research"]}

    # items
    item = copy.deepcopy(gd_items["deuterium"])
    item.pop("_comment", None)
    item.update({"id": PLASMA, "display_name": "Plasma", "symbol": "H+", "item_id":
                 max(i["item_id"] for i in gd_json["items"]) + 1, "tier": 3, "tier_ref": "tier_3",
                 "category": "Component", "atomic_number": 0, "atomic_mass": 0, "charge": "+",
                 "codex_entry": PLASMA_ITEM_CODEX, "base_sell_value": float(values[PLASMA]),
                 "isotope_sell_multiplier": 1.0, "world": "world_physics", "planned": True})
    gd.insert_after("items", PHOTON, item)
    for iid, v in values.items():
        if iid in gd_items:
            gd.update("items", iid, base_sell_value=float(v))

    # recipes
    rid = max(r["recipe_id"] for r in gd_json["recipes"]) + 1
    last = max(gd_json["recipes"], key=lambda r: r["recipe_id"])["id"]
    collect = copy.deepcopy(recipes["collect_electron"])
    collect.update({"id": "collect_photon", "display_name": "Gamma Photon", "recipe_id": rid, "category": "Particle",
                    "output_item": PHOTON, "known_from_start": False, "can_craft_manually": True,
                    "required_research": "mid_elements", "opening_chain": False})
    plasma = copy.deepcopy(recipes["hydrogen"])
    plasma.update({"id": PLASMA, "display_name": "Plasma", "recipe_id": rid + 1, "tier": 3, "category": "Component",
                   "inputs": [{"item": "hydrogen", "quantity": 1}, {"item": PHOTON, "quantity": 1}],
                   "output_item": PLASMA, "output_quantity": 1, "byproducts": [], "base_craft_time": 5.0,
                   "manual_craft_time": 5.0, "fixed_power_cost_ev": 20.0, "required_research": "mid_elements",
                   "opening_chain": False, "is_simplified": True, "planned": True,
                   "simplification_note": "A Gamma Photon strips Hydrogen's electron: bare nuclei, glowing hot."})
    extract = copy.deepcopy(recipes["harvest_proton"])
    extract.update({"id": EXTRACT, "display_name": "Deuterium", "recipe_id": rid + 2, "tier": 2, "category": "Isotope",
                    "output_item": "deuterium", "output_quantity": 1, "base_craft_time": 1.0,
                    "manual_craft_time": 1.0, "collector_seconds": 1.0, "valid_buildings": [EXTRACTOR],
                    "required_research": RESEARCH, "can_craft_manually": False, "opening_chain": False,
                    "is_simplified": True,
                    "simplification_note": "Quarks bind into a proton and a neutron, a lepton field adds the "
                                           "electron: Deuterium in one step."})
    for o in (collect, plasma, extract):
        o.pop("_comment", None)
        gd.insert_after("recipes", last, o)
        last = o["id"]
    for r in PLASMA_RECIPES:
        gd.update("recipes", r, inputs=recipes[r]["inputs"] + [{"item": PLASMA, "quantity": 1}])

    # buildings
    hv = buildings["harvester"]
    gd.update("buildings", "harvester", compatible_fields=hv["compatible_fields"] + ["Photon"],
              supported_recipes=hv["supported_recipes"] + ["collect_photon"])
    aa = buildings["atomic_assembler"]
    gd.update("buildings", "atomic_assembler", supported_recipes=aa["supported_recipes"] + [PLASMA])
    ex = copy.deepcopy(buildings["nucleon_harvester"])
    ex.pop("_comment", None)
    ex.update({"id": EXTRACTOR, "display_name": "Deuterium Extractor",
               "description": "Stands over two rows of quark fields and a row of lepton fields and pulls whole "
                              "Deuterium out of them, one a second. Turn it until its lepton end covers the lepton "
                              "fields.",
               "building_id": max(b["building_id"] for b in gd_json["buildings"]) + 1, "footprint": [2, 3],
               "structure_kind": "DeuteriumExtractor", "supported_recipes": [EXTRACT],
               "ports": [{"port_type": "Output", "local_cell": [0, 0], "local_facing": "South"}],
               "compatible_fields": ["Quark", "Lepton"],
               "field_layout": ["Lepton,Lepton", "Quark,Quark", "Quark,Quark"],
               "entropy_cost": 2000, "required_research": RESEARCH,
               "tutorial_note": "Not taught in the tutorial. Replaces a Nucleon Harvester, a Harvester and an Atom "
                                "Generator on the Deuterium line.",
               "codex_entry": "Six fields under one roof: the quarks bind into a proton and a neutron while the "
                              "lepton fields supply the electron, so Deuterium leaves ready-made."})
    gd.insert_after("buildings", "nucleon_harvester", ex)

    # fields: the Photon field, known to the Origin site (absent until bought)
    gd.insert_after("fields", "electron_field", dict(PHOTON_FIELD))
    origin = next(s for s in gd_json["sites"] if s["id"] == "site_origin")
    gd.update("sites", "site_origin", field_overrides=(origin.get("field_overrides") or [])
              + [{"field": "photon_field", "density_multiplier": 0.0}])

    # research
    mid = research["mid_elements"]
    gd.update("research", "mid_elements",
              unlocks_recipes=mid["unlocks_recipes"] + ["collect_photon", PLASMA],
              unlocks_items=(mid.get("unlocks_items") or []) + [PLASMA],
              description="The Photon field, and Plasma from Hydrogen and its light: Magnesium from two Carbon and "
                          "Silicon from Oxygen and Carbon burn inside it.")
    node = copy.deepcopy(research["light_elements"])
    node.pop("_comment", None)
    node.update({"id": RESEARCH, "display_name": "Deuterium Extraction",
                 "description": "The Deuterium Extractor: over two rows of quark fields and a row of lepton fields it "
                                "makes Deuterium in one step.",
                 "branch": research["nucleon_harvesting"].get("branch", node.get("branch")),
                 "prerequisites": ["fusion_i"], "cost_base_currency": 25000,
                 "unlocks_items": [], "unlocks_recipes": [EXTRACT], "unlocks_buildings": [EXTRACTOR],
                 "unlocks_research": [],
                 "codex_entry": "Heavy water is pulled from seawater, one molecule in six thousand. Here the fields "
                                "hand it over whole."})
    gd.insert_after("research", "light_elements", node)
    for pre in ("fusion_i",):
        gd.update("research", pre, unlocks_research=(research[pre].get("unlocks_research") or []) + [RESEARCH])
    gd.save()

    PLAN.write_text(json.dumps(new_raw, indent=1, ensure_ascii=False) + "\n", encoding="utf-8")
    print("written: game_data.json, item-timeline-plan.json")


if __name__ == "__main__":
    main()
