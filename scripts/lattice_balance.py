"""Physics lattice balance report (L3-L5, 2026-12-05): the parts progression_curve.py does not model.

    python scripts/lattice_balance.py

Prints, against the curve's income at each point (best recipe rate x progression_curve.BUILDINGS):
  1. Research packs (L5): minutes to make each pack with one building per element at base speed, next to the
     minutes the curve spends reaching that node anyway.
  2. Stacking lines and Stack Efficiency (L3/L4): each price in minutes of income where it opens.
  3. Stacks vs the same steps side by side: value per building and power, at every efficiency level.
Report only; prices live in research_tracks.py (lines) and stack_recipes.py (efficiency).
"""
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import progression_curve as pc  # noqa: E402

SPEED_LEVELS = 4   # assume the stacked buildings already have their speed upgrades when comparing (x8 at L4)


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    gd = pc.load()
    order, _, value, _ = pc.analyse(gd)
    at = {o["id"]: o for o in order}
    research = {r["id"]: r for r in gd["research"]}
    plain = {}
    for r in gd["recipes"]:
        if not r.get("stack_of"):
            plain.setdefault(r["output_item"], []).append(r)

    def per_min(node_id):
        o = at[node_id]
        return max(o["best_rate_before"], 1e-9) * pc.BUILDINGS * 60, o

    print("1. Research packs: minutes with one building per element (base speed), vs the curve's minutes to reach")
    for r in gd["research"]:
        if not r.get("deliveries"):
            continue
        income, o = per_min(r["id"])
        step = o["payback_min"] / pc.BUILDINGS
        rows, longest, total, worth = [], 0.0, 0.0, 0.0
        for dl in r["deliveries"]:
            rec = min(plain[dl["item"]], key=lambda x: x["base_craft_time"])
            m = dl["quantity"] * float(rec["base_craft_time"]) / 60
            longest, total = max(longest, m), total + m
            worth += dl["quantity"] * value.get(dl["item"], 0)
            rows.append(f"{dl['item']} {dl['quantity']} x {rec['base_craft_time']}s ({rec['valid_buildings'][0]}) = {m:.1f}m")
        print(f"  {r['id']:18} at {o['elapsed_h']:6.1f} h; node wait {step:6.1f} m; pack parallel {longest:5.1f} m,"
              f" serial {total:6.1f} m; pack sells for {worth / income:5.2f} m of income")
        for x in rows:
            print("      " + x)

    print("\n2. Stacking lines and Stack Efficiency: price in minutes of income where they open")
    lines = {}
    for r in gd["research"]:
        for e in r.get("effects") or []:
            if e.get("type") in ("FusionStack", "SpallationStack", "DecayStack"):
                lines.setdefault(e["type"], []).append(r)
    for b in gd["buildings"]:
        if not b.get("stack_effect"):
            continue
        line = sorted(lines[b["stack_effect"]], key=lambda r: r["cost_base_currency"])
        opener = line[0]["prerequisites"][0]
        income, o = per_min(opener)
        print(f"  {b['id']} (after {opener}, {o['elapsed_h']:.1f} h, income {income:,.0f}/min;"
              f" building {b['entropy_cost']:,} = {b['entropy_cost'] / income:.1f} m)")
        print("    line:       " + ", ".join(f"{r['cost_base_currency'] / income:.1f}m" for r in line))
        print("    efficiency: " + ", ".join(f"L{lv['level']} {lv['factor']:.0%} {lv['cost_base_currency'] / income:.1f}m"
                                         for lv in b["stack_efficiency_levels"]))
        speed = b.get("upgrade_levels") or []
        print("    speed ups:  " + ", ".join(f"L{u['level']} x{u['output_rate']:g} {u['cost_base_currency'] / income:.1f}m"
                                         for u in speed))

    print("\n3. Stack vs the same steps on separate buildings: value per building (space) and energy per item made")
    recipes = {r["id"]: r for r in gd["recipes"]}
    for b in gd["buildings"]:
        if not b.get("stack_effect"):
            continue
        stacks = [r for r in gd["recipes"] if r.get("stack_of") and r["valid_buildings"][0] == b["id"]]
        tallest = {}
        for s in stacks:
            if s["min_stack"] > tallest.get(s["stack_of"], {"min_stack": 0})["min_stack"]:
                tallest[s["stack_of"]] = s
        for base_id, s in list(tallest.items())[:3]:
            h = s["min_stack"]
            layer_time = s["base_craft_time"] / 0.8
            added = value.get(s["output_item"], 0) * (s.get("output_quantity") or 1) \
                + sum(value.get(x["item"], 0) * x["quantity"] for x in s.get("byproducts") or []) \
                - sum(value.get(x["item"], 0) * x["quantity"] for x in s["inputs"])
            apart = added / layer_time            # the same steps on h separate buildings: value per building per s
            line = ", ".join(f"{lv['factor']:.0%}: value/bldg x{1 / lv['factor']:.2f}, energy/item x{h * lv['factor'] ** 2:.2f}"
                             for lv in b["stack_efficiency_levels"])
            print(f"  {s['id']:28} h={h} ({layer_time:.0f}s of steps, apart {apart:,.1f}/s per building): {line}")


if __name__ == "__main__":
    main()
