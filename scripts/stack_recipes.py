"""Stacked recipes (Physics lattice L3, docs/agents/tasks/feature-physics-lattice.md "Design rules").

    python scripts/stack_recipes.py            # write the stacked recipes into game_data.json
    python scripts/stack_recipes.py --check    # exit 1 if game_data.json differs from what this would write

A stack of n is one building with n layers. Its recipes are ordinary recipes (`stack_of: <base recipe>`,
`min_stack: n`), generated here by folding: every input that the same building makes with one plain recipe (not in
KEEP) is replaced by that recipe's inputs, one layer deeper each time, up to n layers deep. Parts, Hydrogen,
Plasma and Helium stay inputs (a full stack is "Helium and parts in, element out"). A stack recipe is written only
at the height where it first differs (the fold reaches exactly n layers), so a stack of 5 also offers the stacks of
2 to 4 it already had.

Time: 80% of the layers' total craft time, counting each folded step as often as one craft of the stack needs it
(STACK_TIME). Power and the stack-efficiency upgrade (80% to 50%) are applied at runtime (StackRules), not here.
Byproducts add up over the folded steps.

Runs after research_tracks.py adds the stacking lines; stack recipes are not in the progression curve (they need
an improvement line, like Transportation), so progression_curve.py skips `stack_of` recipes.
"""
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from gamedata_edit import GameData  # noqa: E402

STACK_TIME = 0.8
# building -> (cap, items never folded). An item with two recipes in the building (Helium) is never folded either.
STACKABLE = {
    "fusion_reactor": (5, {"helium_4"}),
}
# building -> what it writes on the building: the research effect that raises its stack height, and the stack
# efficiency upgrade (time and power factor; level 1 is the 80% every stack starts at, owner: upgrades reach 50%).
EFFICIENCY = [{"level": 1, "factor": 0.8, "cost_base_currency": 0},
              {"level": 2, "factor": 0.7, "cost_base_currency": 20_000},
              {"level": 3, "factor": 0.6, "cost_base_currency": 80_000},
              {"level": 4, "factor": 0.5, "cost_base_currency": 320_000}]
BUILDING_FIELDS = {
    "fusion_reactor": {"stack_cap": 5, "stack_effect": "FusionStack", "stack_efficiency_levels": EFFICIENCY},
}


def fold_plan(d):
    """[(stack recipe dict)] for every stackable building, in the building's recipe order."""
    recipes = {r["id"]: r for r in d["recipes"]}
    out = []
    for b in d["buildings"]:
        if b["id"] not in STACKABLE:
            continue
        cap, keep = STACKABLE[b["id"]]
        base = [recipes[rid] for rid in b["supported_recipes"] if rid in recipes and not recipes[rid].get("stack_of")]
        makers = {}
        for r in base:
            makers.setdefault(r["output_item"], []).append(r)

        def maker(item):
            ms = makers.get(item) or []
            return ms[0] if len(ms) == 1 and item not in keep else None

        def flat(r, budget):
            """(inputs {item: q per craft}, byproducts {item: q}, layers, total seconds) of r folded budget deep."""
            ins, byp = {}, {}
            for x in r.get("byproducts") or []:
                byp[x["item"]] = byp.get(x["item"], 0) + x["quantity"]
            layers, secs = 1, float(r["base_craft_time"])
            for i in r["inputs"]:
                m = maker(i["item"]) if budget > 0 else None
                if m is not None and (m.get("output_quantity") or 1) == 1:
                    s_ins, s_byp, s_layers, s_secs = flat(m, budget - 1)
                    layers = max(layers, s_layers + 1)
                    secs += i["quantity"] * s_secs
                    for k, q in s_ins.items():
                        ins[k] = ins.get(k, 0) + q * i["quantity"]
                    for k, q in s_byp.items():
                        byp[k] = byp.get(k, 0) + q * i["quantity"]
                else:
                    ins[i["item"]] = ins.get(i["item"], 0) + i["quantity"]
            return ins, byp, layers, secs

        for r in base:
            for h in range(2, cap + 1):
                ins, byp, layers, secs = flat(r, h - 1)
                if layers != h:
                    continue
                t = round(secs * STACK_TIME, 1)
                out.append({
                    "id": f"{r['id']}_stack{h}", "display_name": r["display_name"],
                    "method_label": f"Stack of {h}", "recipe_id": None,
                    "tier": r.get("tier"), "category": r.get("category"),
                    "inputs": [{"item": k, "quantity": q} for k, q in ins.items()],
                    "neutron_adjustment": [], "output_item": r["output_item"],
                    "output_quantity": r.get("output_quantity") or 1,
                    "byproducts": [{"item": k, "quantity": q} for k, q in byp.items()],
                    "base_craft_time": t, "manual_craft_time": t,
                    "power_cost_is_dynamic": False, "fixed_power_cost_ev": r.get("fixed_power_cost_ev", 0.0),
                    "valid_buildings": [b["id"]], "can_craft_manually": False, "known_from_start": False,
                    "required_research": r.get("required_research"), "unlocks_research": None,
                    "is_simplified": True,
                    "simplification_note": f"A stack of {h} folds {h} layers into one building.",
                    "planned": True, "stack_of": r["id"], "min_stack": h,
                })
    return out


def main():
    g = GameData()
    d = json.loads(g.text)
    want = fold_plan(d)
    have = {r["id"]: r for r in d["recipes"] if r.get("stack_of")}
    by_b = {}
    for s in want:
        by_b.setdefault(s["valid_buildings"][0], []).append(s["id"])
    for s in want:
        ins = " + ".join(f"{q} {k}" for k, q in ((i["item"], i["quantity"]) for i in s["inputs"]))
        print(f"  {s['id']:32s} x{s['min_stack']}  {s['base_craft_time']:7.1f} s  {ins}")
    print(f"{len(want)} stacked recipes")

    def same(a, b):
        return {k: v for k, v in a.items() if k != "recipe_id"} == {k: v for k, v in b.items() if k != "recipe_id"}

    diffs = [s["id"] for s in want if s["id"] not in have or not same(s, have[s["id"]])]
    diffs += [rid for rid in have if rid not in {s["id"] for s in want}]
    blds = {b["id"]: b for b in d["buildings"]}
    diffs += [f"building {bid}" for bid, f in BUILDING_FIELDS.items()
              if any(blds[bid].get(k) != v for k, v in f.items())]
    if "--check" in sys.argv:
        for x in diffs:
            print("differs:", x)
        sys.exit(1 if diffs else 0)

    next_id = max(r["recipe_id"] for r in d["recipes"]) + 1
    gone = {rid for rid in have if rid not in {s["id"] for s in want}}
    last = max((r for r in d["recipes"] if r["id"] not in gone), key=lambda r: r["recipe_id"])["id"]
    for rid in gone:
        g.delete("recipes", rid)
    for s in want:
        if s["id"] in have:
            s["recipe_id"] = have[s["id"]]["recipe_id"]
            g.put("recipes", s)
        else:
            s["recipe_id"] = next_id
            next_id += 1
            g.insert_after("recipes", last, s)
            last = s["id"]
    for bid, ids in by_b.items():
        b = next(x for x in d["buildings"] if x["id"] == bid)
        sup = [r for r in b["supported_recipes"] if r not in have] + ids
        if sup != b["supported_recipes"]:
            g.update("buildings", bid, supported_recipes=sup)
    for bid, f in BUILDING_FIELDS.items():
        g.update("buildings", bid, **f)
    g.save()
    print(f"{len(diffs)} written")


if __name__ == "__main__":
    main()
