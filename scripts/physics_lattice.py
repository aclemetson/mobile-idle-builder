"""Physics lattice, phase L1 (scenario D, owner 2026-12-05): docs/agents/tasks/feature-physics-lattice.md.

    python scripts/physics_lattice.py            # preview: print what would change
    python scripts/physics_lattice.py --apply    # write game_data.json and docs/balance/item-timeline-plan.json

Afterwards run `python scripts/wall_gates.py` (re-applies the wall gates and gap prices), then
`python scripts/prestige_plan.py` and the CI checks (`economy_plan.py --check`, `wall_gates.py --check`).

What it does (L1 is data only):
- Burning lattice: even rungs fuse two built nuclei (Mg = C + C, Si = O + C, S = O + O, Ar = Ne + O, Ca = Ne + Ne,
  Ti = Mg + Ne, Cr = Mg + Mg); Li/Be/B by spallation of C/O (no Helium back, see LATTICE). Ca, Ti, Cr and Iron also
  take a Tungsten wall. Plasma (Mg..Ar) needs the Photon field and comes with it in L2.
- Parts, made in the Isotopic Manipulator: Neutron flux (2 n + Be, makes 4), Tungsten wall (W + Mo), Control rod
  (B + Ag).
- Fission returns as the descent's entry points: U-235 + flux -> Ba + Kr (opens with Spallation V, so Barium and
  Krypton no longer come from the line above them). D's Pu + flux -> Xe + Zr is left out: bred Plutonium is a Deep
  Physics item worth ~30x Xenon + Zirconium, so the split would only destroy value. Spallation and breeding use flux.
- The neutron field is retired: density 0 at the Actinide Vein (neutrons come from the Nucleon Harvester). Saved
  fields keep working until the next prestige clears the map.
- Research reorder: Be/B move into cno_cycle (they need Oxygen); the descent (heavy_elements .. spallation_11) moves
  before explosive_burning, because Calcium to Chromium need the Tungsten wall.
- Item Timeline: the plan's rows get the new recipes; K..Mn move to a new phase after the metal descent. Prices come
  from scripts/economy_plan.py; research that moved in time is rescaled by its plan share (tuned walls keep theirs).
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

WALL = "tungsten_wall"
FLUX = "neutron_flux"
ROD = "control_rod"

# recipe id -> (inputs, byproducts or None to keep, craft seconds or None to keep, new note or None)
# Li/Be/B give no Helium back (D's "^He"): the Item Timeline prices a recipe from its inputs only, so a returned Helium
# would be paid twice (scripts/progression_curve.py counts byproducts as value: Lithium became the best earner before
# the Oxygen wall and cut r1's tuned first-wall runs by ~20%). Revisit once the model credits byproducts.
LATTICE = {
    "capture_lithium": ([("carbon", 1), ("proton", 1)], [("gamma_photon", 1)], None,
                        "Cosmic-ray spallation: a fast proton chips Carbon down to Lithium."),
    "capture_beryllium": ([("oxygen", 1), ("proton", 1)], [("gamma_photon", 1)], None,
                          "Cosmic-ray spallation: a fast proton chips Oxygen down to Beryllium."),
    "capture_boron": ([("oxygen", 1), ("neutron", 1)], [("gamma_photon", 1)], None,
                      "Cosmic-ray spallation: a fast neutron chips Oxygen down to Boron."),
    "fuse_magnesium": ([("carbon", 2)], None, None, "Carbon burning: two Carbon nuclei fuse."),
    "fuse_silicon": ([("oxygen", 1), ("carbon", 1)], None, None, "Oxygen and Carbon fuse in a burning shell."),
    "fuse_sulfur": ([("oxygen", 2)], None, None, "Oxygen burning: two Oxygen nuclei fuse."),
    "fuse_argon": ([("neon", 1), ("oxygen", 1)], None, None, "Neon and Oxygen fuse in a burning shell."),
    "fuse_calcium": ([("neon", 2), (WALL, 1)], None, None,
                     "Two Neon nuclei fuse; only a Tungsten wall holds plasma this hot."),
    "fuse_titanium": ([("magnesium", 1), ("neon", 1), (WALL, 1)], None, None,
                      "Magnesium and Neon fuse behind a Tungsten wall."),
    "fuse_chromium": ([("magnesium", 2), (WALL, 1)], None, None,
                      "Two Magnesium nuclei fuse behind a Tungsten wall."),
    "iron_convergence": ([("manganese", 1), ("cobalt", 1), (WALL, 1)], None, None,
                         "The two ends meet: Manganese from fusion, Cobalt from the descent, behind a Tungsten wall."),
    "breed_neptunium": ([("uranium", 1), (FLUX, 1), (ROD, 1)], None, None,
                        "U-238 captures a neutron from the flux, held steady by a control rod, and beta-decays to Np-239."),
    "breed_plutonium": ([("neptunium", 1), (FLUX, 1)], None, None,
                        "Np-239 takes one more neutron step and beta-decays to Pu-239."),
}
REGATE = {"capture_beryllium": "cno_cycle", "capture_boron": "cno_cycle"}
REMOVED_RECIPES = {"spall_barium": "split_uranium_235", "spall_krypton": "split_uranium_235"}

NEW_ITEMS = [
    {"id": FLUX, "display_name": "Neutron Flux", "symbol": "n*", "after": "uranium_235",
     "codex_entry": "A beam of free neutrons, knocked out of Beryllium. One charge drives four spallation or breeding "
                    "steps. Real spallation sources fire protons at heavy targets to make exactly this."},
    {"id": WALL, "display_name": "Tungsten Wall", "symbol": "W|", "after": FLUX,
     "codex_entry": "A plasma-facing tile of Tungsten armoured with Molybdenum. Real fusion reactors line their "
                    "hottest walls with Tungsten, the metal with the highest melting point."},
    {"id": ROD, "display_name": "Control Rod", "symbol": "CR", "after": WALL,
     "codex_entry": "Boron soaks up neutrons; Silver alloys hold it in shape. Rods slide in and out of a reactor core "
                    "to keep the chain reaction steady."},
]
# recipe id, display, inputs, output, out qty, byproducts, craft s, power eV, building, research, category, note
NEW_RECIPES = [
    (FLUX, "Neutron Flux", [("neutron", 2), ("beryllium", 1)], FLUX, 4, [], 6.0, 30.0, "isotopic_manipulator",
     "isotope_chemistry", "Component", "Beryllium releases neutrons when struck: two neutrons in, four flux charges out."),
    (WALL, "Tungsten Wall", [("tungsten", 1), ("molybdenum", 1)], WALL, 1, [], 20.0, 30.0, "isotopic_manipulator",
     "spallation_8", "Component", "Tungsten tiles on a Molybdenum backing, as in real reactor walls."),
    (ROD, "Control Rod", [("boron", 1), ("silver", 1)], ROD, 1, [], 20.0, 30.0, "isotopic_manipulator",
     "fission_i", "Component", "Boron for neutron capture in a Silver alloy."),
    ("split_uranium_235", "Barium", [("uranium_235", 1), (FLUX, 1)], "barium", 1, [("krypton", 1)], 20.0, 200.0,
     "fission_reactor", "spallation_5", "Fission",
     "U-235 takes a neutron and splits into Barium and Krypton, the classic fission pair."),
]
# research id -> (unlocks_items, description or None)
RESEARCH_ITEMS = {
    "light_elements": (["lithium"], "Spallation of Carbon: a fast proton chips it into Lithium and a Helium."),
    "cno_cycle": (["nitrogen", "oxygen", "beryllium", "boron"],
                  "Capture a proton on Carbon for Nitrogen; fuse Carbon with Helium for Oxygen, then chip Oxygen into "
                  "Beryllium and Boron."),
    "fusion_iii": (None, "Oxygen burning: Sulfur from two Oxygen, Argon from Neon and Oxygen, Phosphorus and Chlorine "
                         "by capture."),
    "isotope_chemistry": (["uranium_235", "thorium_233", "protactinium", "radium_227", "actinium", FLUX],
                          "The Isotopic Manipulator: Uranium-235, the branch isotopes for Protactinium and Actinium, "
                          "and Neutron flux from Beryllium."),
    "spallation_5": (["neodymium", "praseodymium", "cerium", "lanthanum", "barium", "krypton"],
                     "Spallation down to Lanthanum, and the Fission Reactor: Uranium-235 splits into Barium and "
                     "Krypton, the heads of the two lower lines."),
    "spallation_8": (["rhodium", "ruthenium", "technetium", "molybdenum", "niobium", WALL],
                     "Spallation: Rhodium to Niobium, and the Tungsten wall (Tungsten + Molybdenum)."),
    "spallation_9": (["zirconium", "yttrium", "strontium", "rubidium"], None),
    "explosive_burning": (None, "Behind a Tungsten wall: Calcium from two Neon, Titanium from Magnesium and Neon, "
                                "Potassium and Scandium by capture."),
    "silicon_burning": (None, "Chromium from two Magnesium behind a Tungsten wall, Vanadium and Manganese by "
                              "capture: one step short of Iron."),
    "iron_convergence": (None, "Manganese from fusion and Cobalt from the descent meet behind a Tungsten wall: Iron, "
                               "the most tightly bound nucleus."),
    "fission_i": (["neptunium", "plutonium", ROD],
                  "The Fission Reactor breeds Uranium into Neptunium and Plutonium, held steady by Control rods."),
}
RESEARCH_BUILDINGS = {"spallation_5": ["fission_reactor"], "fission_i": []}
PREREQS = {"heavy_elements": ["fusion_iii"], "explosive_burning": ["spallation_11"],
           "iron_convergence": ["silicon_burning"]}
MAIN_CHAIN = (["fusion_i", "light_elements", "cno_cycle", "fusion_ii", "mid_elements", "fusion_iii", "heavy_elements",
               "radioactive_isotopes", "isotope_chemistry", "decay_branches"]
              + [f"spallation_{k}" for k in range(1, 12)]
              + ["explosive_burning", "silicon_burning", "iron_convergence", "fission_i", "transuranic_elements",
                 "superheavy_synthesis", "island_of_stability"])
BLOCK_OF = {"explosive_burning": "iron_age", "silicon_burning": "iron_age"}
# Research rescaled by its plan share: the nodes whose rows moved in time. Tuned walls keep their prices
# (light_elements .. fusion_iii from r1; iron_convergence and the REPRICE list in wall_gates.py from P6).
RESCALE = (["heavy_elements", "radioactive_isotopes", "isotope_chemistry", "decay_branches"]
           + [f"spallation_{k}" for k in range(1, 12)] + ["explosive_burning", "silicon_burning"])

# Item Timeline: phase days (start, end) and the new phase for K..Mn.
PHASE_DAYS = {"p_light3": (4.0, 5.2, "Deep Burning: P to Ar"), "p_descent": (5.2, 9.7, None),
              "p_metals": (9.7, 19.7, None)}
NEW_PHASE = {"id": "p_explosive", "world": "world_physics", "name": "Explosive Burning: K to Mn", "start": 19.7,
             "end": 22.0, "burst": 1, "burstGapH": 1.0, "growth": 1.12, "finale": 1.6}
EXPLOSIVE = ["potassium", "calcium", "scandium", "titanium", "vanadium", "chromium", "manganese"]
BLOCK_HOURS = {"deep_burning": (4.0, 5.2, "Phosphorus to Argon: Oxygen burning."),
               "actinide_descent": (5.2, 9.7, None), "metal_descent": (9.7, 19.7, None),
               "iron_age": (19.7, 23.0, "Behind the Tungsten wall: Potassium to Manganese, then Iron where both "
                                        "ends meet.")}


def edit_plan(plan):
    """The Item Timeline plan with D's recipes (returns a new plan; the input is untouched)."""
    plan = copy.deepcopy(plan)
    rows = plan["proposal"]
    by = {r["id"]: r for r in rows}
    if FLUX in by:
        raise SystemExit("the plan already has neutron_flux: physics_lattice.py was applied")
    phases = {p["id"]: p for p in plan["phases"]}
    for pid, (a, b, name) in PHASE_DAYS.items():
        phases[pid]["start"], phases[pid]["end"] = a, b
        if name:
            phases[pid]["name"] = name
    ix = next(i for i, p in enumerate(plan["phases"]) if p["id"] == "p_metals")
    plan["phases"].insert(ix + 1, dict(NEW_PHASE))

    def ins(iid, pairs):
        by[iid]["inputs"] = [{"item": i, "q": q} for i, q in pairs]

    for rid, (pairs, _, craft, _) in LATTICE.items():
        out = {"iron_convergence": "iron", "breed_neptunium": "neptunium", "breed_plutonium": "plutonium"}.get(
            rid, rid.split("_", 1)[1])
        ins(out, pairs)
        if craft:
            by[out]["craft"] = craft
    by["beryllium"]["node"] = by["boron"]["node"] = "cno_cycle"
    # Beryllium and Boron are chipped off Oxygen now: their rows follow Oxygen's (the model prices in row order)
    for iid in ("boron", "beryllium"):
        rows.remove(by[iid])
        rows.insert(rows.index(by["oxygen"]) + 1, by[iid])
    for iid in EXPLOSIVE:
        by[iid]["phase"] = "p_explosive"
    for r in rows:
        if r["phase"] == "p_metals" and (r.get("how") or "").startswith("spallation of"):
            r["inputs"] = [r["inputs"][0], {"item": FLUX, "q": 1}]
    for iid in ("barium", "krypton"):
        r = by[iid]
        r["inputs"] = [{"item": "uranium_235", "q": 1}, {"item": FLUX, "q": 1}]
        r["craft"], r["outQ"], r["how"], r["node"] = 20.0, 2, "fission of Uranium-235", "spallation_5"
    # Krypton now arrives with Barium: move its row next to Barium's so the timeline unlocks them together.
    rows.remove(by["krypton"])
    rows.insert(rows.index(by["barium"]) + 1, by["krypton"])

    def new_row(iid, name, phase, node, pairs, craft, outq, after):
        r = {"id": iid, "name": name, "world": "world_physics", "phase": phase, "status": "new", "builtDays": None,
             "pinDay": None, "z": 0, "how": "part", "node": node, "builtValue": None,
             "inputs": [{"item": i, "q": q} for i, q in pairs], "craft": craft, "outQ": outq}
        rows.insert(rows.index(by[after]) + 1, r)
        by[iid] = r

    new_row(FLUX, "Neutron Flux", "p_descent", "isotope_chemistry", [("neutron", 2), ("beryllium", 1)], 6.0, 4,
            "uranium_235")
    new_row(WALL, "Tungsten Wall", "p_metals", "spallation_8", [("tungsten", 1), ("molybdenum", 1)], 20.0, 1,
            "molybdenum")
    # The Control rod is priced in the metal descent, right after Silver: a row in Deep Physics would respace (and
    # reprice) every transuranic. It still unlocks with fission_i.
    new_row(ROD, "Control Rod", "p_metals", "fission_i", [("boron", 1), ("silver", 1)], 20.0, 1, "silver")
    plan["generated"] = "2026-12-05"
    return plan


def node_sums(plan, research):
    by = {r["id"]: r for r in plan["proposal"]}
    return {res["id"]: sum((by.get(i, {}).get("research") or 0) for i in res.get("unlocks_items") or [])
            for res in research}


def recipe_obj(rid, display, pairs, out, outq, byp, craft, power, building, research, category, note, recipe_id):
    return {"id": rid, "display_name": display, "recipe_id": recipe_id, "tier": 3, "category": category,
            "inputs": [{"item": i, "quantity": q} for i, q in pairs], "neutron_adjustment": [], "output_item": out,
            "output_quantity": outq, "byproducts": [{"item": i, "quantity": q} for i, q in byp],
            "base_craft_time": craft, "manual_craft_time": craft, "power_cost_is_dynamic": False,
            "fixed_power_cost_ev": power, "valid_buildings": [building], "can_craft_manually": False,
            "known_from_start": False, "required_research": research, "unlocks_research": None,
            "is_simplified": True, "simplification_note": note, "planned": True}


def item_obj(spec, item_id, value):
    return {"id": spec["id"], "display_name": spec["display_name"], "symbol": spec["symbol"], "icon_path": "TODO",
            "item_id": item_id, "tier": 3, "tier_ref": "tier_3", "category": "Component", "atomic_number": 0,
            "atomic_mass": 0, "charge": "0", "is_radioactive": False, "decay_type": "None", "half_life_note": "",
            "is_fissile": False, "is_harvested": False, "field_type": "None", "is_secondary_particle": False,
            "particle_uses": 0, "codex_entry": spec["codex_entry"], "base_sell_value": value,
            "isotope_sell_multiplier": 1.0, "world": "world_physics", "planned": True}


def main():
    raw_plan = ep.load(PLAN)
    old = ep.build(copy.deepcopy(raw_plan))
    new_raw = edit_plan(raw_plan)
    new = ep.build(copy.deepcopy(new_raw))
    gd_json = json.loads(ep.GAME_DATA.read_text(encoding="utf-8"))
    if any(i["id"] == FLUX for i in gd_json["items"]):
        raise SystemExit("game_data.json already has neutron_flux: physics_lattice.py was applied")
    nb = {r["id"]: r for r in new["proposal"]}
    out = []

    # ── Research costs ───────────────────────────────────────────────────────────────────────────────
    research = {r["id"]: r for r in gd_json["research"]}
    after_items = []
    for r in gd_json["research"]:
        r2 = dict(r)
        if r["id"] in RESEARCH_ITEMS and RESEARCH_ITEMS[r["id"]][0] is not None:
            r2["unlocks_items"] = RESEARCH_ITEMS[r["id"]][0]
        after_items.append(r2)
    s_old, s_new = node_sums(old, gd_json["research"]), node_sums(new, after_items)
    cost = {rid: research[rid]["cost_base_currency"] for rid in MAIN_CHAIN}
    for rid in RESCALE:
        if s_old[rid] > 0:
            cost[rid] = int(ep.nice(cost[rid] * s_new[rid] / s_old[rid]))
    for prev, rid in zip(MAIN_CHAIN, MAIN_CHAIN[1:]):          # never cheaper than the prerequisite
        if cost[rid] < cost[prev]:
            cost[rid] = int(ep.nice(cost[prev] * 1.05))
    for rid in MAIN_CHAIN:
        if cost[rid] != research[rid]["cost_base_currency"]:
            out.append(f"research {rid:22s} {research[rid]['cost_base_currency']:>16,} -> {cost[rid]:>16,}")

    # ── Item values (everything the plan prices differently now) ────────────────────────────────────────
    gd_items = {i["id"]: i for i in gd_json["items"]}
    values = {}
    for r in new["proposal"]:
        m = r.get("value")
        if m is None:
            continue
        if r["id"] not in gd_items:
            values[r["id"]] = m
            continue
        g = gd_items[r["id"]].get("base_sell_value") or 0
        if abs(g - m) > max(1.0, ep.TOLERANCE * max(abs(g), abs(m))):
            values[r["id"]] = m
            out.append(f"value    {r['id']:22s} {g:>16,.1f} -> {m:>16,.1f}")
    out.append("plan days: " + ", ".join(f"{i} {nb[i]['d']:.2f}" for i in
                                         ("phosphorus", "argon", "uranium", "mercury", "barium", "molybdenum",
                                          WALL, "cobalt", "potassium", "manganese", "iron") if nb[i].get("d")))
    print("\n".join(out))
    if not APPLY:
        return

    # ── Write ─────────────────────────────────────────────────────────────────────────────────────────
    gd = GameData()
    next_item = max(i["item_id"] for i in gd_json["items"]) + 1
    for spec in NEW_ITEMS:
        gd.insert_after("items", spec["after"], item_obj(spec, next_item, float(values[spec["id"]])))
        next_item += 1
    for iid, v in values.items():
        if iid in gd_items:
            gd.update("items", iid, base_sell_value=float(v))

    recipes = {r["id"]: r for r in gd_json["recipes"]}
    for rid, (pairs, byp, craft, note) in LATTICE.items():
        ch = {"inputs": [{"item": i, "quantity": q} for i, q in pairs]}
        if byp is not None:
            ch["byproducts"] = [{"item": i, "quantity": q} for i, q in byp]
        if craft:
            ch["base_craft_time"] = ch["manual_craft_time"] = craft
        if note:
            ch["simplification_note"] = note
        gd.update("recipes", rid, **ch)
    for rid, node in REGATE.items():
        gd.update("recipes", rid, required_research=node)
    for rid, rec in recipes.items():
        if rid.startswith("spall_") and rid not in REMOVED_RECIPES:
            gd.update("recipes", rid, inputs=[rec["inputs"][0], {"item": FLUX, "quantity": 1}],
                      simplification_note=f"Spallation: a charge of Neutron flux knocks a proton out of "
                                          f"{rec['inputs'][0]['item'].capitalize()}, one element down.")
    for rid in REMOVED_RECIPES:
        gd.delete("recipes", rid)
    next_recipe = max(r["recipe_id"] for r in gd_json["recipes"]) + 1
    last = max(gd_json["recipes"], key=lambda r: r["recipe_id"])["id"]
    for spec in NEW_RECIPES:
        o = recipe_obj(*spec, next_recipe)
        gd.insert_after("recipes", last, o)
        last, next_recipe = o["id"], next_recipe + 1

    # buildings
    gd.update("buildings", "fusion_reactor", input_slot_count=3, input_slot_labels=["Nucleus A", "Nucleus B", "Part"])
    fr = next(b for b in gd_json["buildings"] if b["id"] == "fission_reactor")
    ports = fr["ports"] + [{"port_type": "Input", "local_cell": [0, 0], "local_facing": "West"},
                           {"port_type": "Input", "local_cell": [0, 0], "local_facing": "North"}]
    gd.update("buildings", "fission_reactor", input_slot_count=3,
              input_slot_labels=["Fuel", "Neutron Flux", "Control Rod"], ports=ports, required_research="spallation_5",
              supported_recipes=["split_uranium_235", "breed_neptunium", "breed_plutonium"],
              description="Splits Uranium-235 into Barium and Krypton, and breeds Uranium into Neptunium and "
                          "Plutonium with Neutron flux and Control rods.")
    im = next(b for b in gd_json["buildings"] if b["id"] == "isotopic_manipulator")
    gd.update("buildings", "isotopic_manipulator", supported_recipes=im["supported_recipes"] + [FLUX, WALL, ROD])
    sc = next(b for b in gd_json["buildings"] if b["id"] == "neutron_capture")
    gd.update("buildings", "neutron_capture", input_slot_labels=["Element", "Neutron Flux"],
              supported_recipes=[r for r in sc["supported_recipes"] if r not in REMOVED_RECIPES])

    # the neutron field is retired: none spawn at the Actinide Vein any more
    site = next(s for s in gd_json["sites"] if s["id"] == "site_actinide_vein")
    fo = [dict(f, density_multiplier=0.0) if (f.get("field_id") or f.get("field")) == "neutron_field" else f
          for f in site["field_overrides"]]
    gd.update("sites", "site_actinide_vein", field_overrides=fo)

    # research: unlocks, prerequisites, chain order, blocks, costs
    gd.save()
    gd = GameData()
    data = json.loads(gd.text)
    rec_by_node = {}
    for r in data["recipes"]:
        rec_by_node.setdefault(r.get("required_research"), []).append(r["id"])
    for rid, (items, desc) in RESEARCH_ITEMS.items():
        ch = {}
        if items is not None:
            ch["unlocks_items"] = items
        if desc:
            ch["description"] = desc
        gd.update("research", rid, **ch)
    for rid, b in RESEARCH_BUILDINGS.items():
        gd.update("research", rid, unlocks_buildings=b)
    for r in data["research"]:
        if r.get("world") == "world_physics" and r["id"] in rec_by_node or r["id"] in RESEARCH_ITEMS:
            want = rec_by_node.get(r["id"], [])
            if sorted(r.get("unlocks_recipes") or []) != sorted(want):
                gd.update("research", r["id"], unlocks_recipes=want)
    for rid, pre in PREREQS.items():
        gd.update("research", rid, prerequisites=pre)
    for rid, blk in BLOCK_OF.items():
        gd.update("research", rid, block=blk)
    depth = {r["id"]: r.get("depth_in_tree") for r in data["research"]}
    d0 = depth["fusion_i"]
    for n, rid in enumerate(MAIN_CHAIN):
        gd.update("research", rid, depth_in_tree=d0 + n, cost_base_currency=cost[rid])
    # file order follows the chain: explosive and silicon burning now sit after spallation_11
    for rid, after in (("explosive_burning", "spallation_11"), ("silicon_burning", "explosive_burning")):
        o = gd.get("research", rid)
        gd.delete("research", rid)
        gd.insert_after("research", after, o)
    gd.save()
    gd = GameData()
    data = json.loads(gd.text)
    # unlocks_research: move only the links the reorder changes (improvement tracks keep their empty lists)
    old_pre = {r["id"]: r.get("prerequisites") or [] for r in gd_json["research"]}
    for r in data["research"]:
        have = list(r.get("unlocks_research") or [])
        want = [c for c in have if not (c in PREREQS and r["id"] in old_pre[c] and r["id"] not in PREREQS[c])]
        want += [c for c, pre in PREREQS.items() if r["id"] in pre and c not in want]
        if want != have:
            gd.update("research", r["id"], unlocks_research=want)
    ahpd = new["activeHoursPerDay"]
    for bid, (a, b, desc) in BLOCK_HOURS.items():
        ch = {"target_hours": round((b - a) * ahpd, 2)}
        if desc:
            ch["description"] = desc
        gd.update("research_blocks", bid, **ch)
    gd.save()

    PLAN.write_text(json.dumps(new_raw, indent=1, ensure_ascii=False) + "\n", encoding="utf-8")
    print("written: game_data.json, item-timeline-plan.json")


if __name__ == "__main__":
    main()
