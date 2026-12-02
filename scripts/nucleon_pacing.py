"""5 s nucleons (#645, r1 option B, decided 2026-12-01): slow the opening chain x2.5 and raise its prices x2.5.

The opening chain (quarks and electrons -> protons and neutrons -> hydrogen, deuterium, helium-4 -> carbon) was timed
to fit together at 2 s nucleons. Every step slows by the same x2.5, so no step starves or floods the next, and every
price in it rises x2.5, so entropy per second, the tutorial's 45-60 min and every research and building cost keep
their timing. Fewer, more valuable items ride the belts.

Later items made from the opening items (the fusion ladder, neutron capture, the Spallation descent, the Atom
Generator's heavy atoms) keep their craft times and their value added: each one's price rises by what its inputs
rose, the way the Item Timeline model prices them (value = inputs + wage x craft, scripts/economy_plan.py). Items
that are mined (a field drops them) keep their price.

    python scripts/nucleon_pacing.py           # apply to game_data.json (once: refuses if already applied)
    python scripts/nucleon_pacing.py --check   # exit 1 unless game_data.json has the 5 s chain and no recipe lost value
"""
import json
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from gamedata_edit import GameData  # noqa: E402

SCALE = 2.5

# Item -> price before (x2.5 after).
OPENING_ITEMS = {
    "up_quark": 1, "down_quark": 1, "electron": 1, "proton": 3, "neutron": 3,
    "hydrogen": 5, "deuterium": 4, "helium_4": 15, "carbon": 160,
}
# Recipes that make the opening items: base and manual craft time x2.5.
OPENING_RECIPES = [
    "collect_up_quark", "collect_down_quark", "collect_electron", "collect_neutron",
    "harvest_proton", "harvest_neutron", "proton", "neutron",
    "hydrogen", "assemble_deuterium", "helium_4", "fuse_helium", "fuse_deuterium", "fuse_carbon",
]
# Field collectors on these recipes take 2.5 s per item at level 1 (collector_seconds; every other mine stays at
# 1 s). Collectors run at the building's rate, not the recipe's craft time, so this is what slows the Harvesters.
COLLECTOR_RECIPES = ["collect_up_quark", "collect_down_quark", "collect_electron", "collect_neutron",
                     "harvest_proton", "harvest_neutron"]
# Fields whose taps drop opening items: tap cooldown x2.5, or early tapping earns 2.5x as much.
OPENING_FIELDS = {"quark_field": 1.5, "electron_field": 1.5, "neutron_field": 2.0}

# Hand-tuned after the x2.5 pass (owner, 2026-12-01/02): quark and lepton taps every 2 s. Hydrogen and deuterium
# take the same 5 s, and two deuterium plus one D+D fusion (5 + 5 + 10 s) take as long as assembling a helium from
# nucleons, 20 s. The D+D route then pays more: its escaping gamma adds 5 entropy a helium. Helium's price follows its
# longer craft (inputs 35 + 0.25 e/s x 20 s = 40). Hand crafting runs at base_craft_time.
TUNED_FIELDS = {"quark_field": 2.0, "electron_field": 2.0}
TUNED_RECIPES = {"hydrogen": 5.0, "assemble_deuterium": 5.0, "fuse_deuterium": 10.0, "helium_4": 20.0}
TUNED_ITEMS = {"helium_4": 40.0}
TUNED_BYPRODUCTS = {("fuse_helium", "gamma_photon"): 2}


def nice(v):
    """Round up to 3 significant figures (rebalance_curve.nice / economy_plan.nice)."""
    if v < 100:
        return float(math.ceil(v - 1e-9))
    p = 10 ** (int(math.log10(v)) - 2)
    return float(math.ceil(v / p - 1e-9) * p)


def mined(d):
    return {drop["item"] for f in d["fields"] for drop in f["drops"]}


def pricing_recipes(d):
    """Item -> the recipe that prices it: its first recipe in the file, skipping the opening chain's own."""
    first = {}
    for r in d["recipes"]:
        if r["id"] in OPENING_RECIPES or not r.get("inputs"):
            continue
        first.setdefault(r["output_item"], r)
    return first


def deltas(d):
    """Price rise per later item: what its pricing recipe's inputs rose, per unit, carried down the chain."""
    delta = {i: v * (SCALE - 1) for i, v in OPENING_ITEMS.items()}
    skip = mined(d) | set(OPENING_ITEMS)
    first = pricing_recipes(d)
    for _ in range(200):
        changed = False
        for item, r in first.items():
            if item in skip:
                continue
            rise = sum(delta.get(i["item"], 0) * i["quantity"] for i in r["inputs"]) / (r.get("output_quantity") or 1)
            if rise > 0 and abs(rise - delta.get(item, 0)) > 1e-9:
                delta[item] = rise
                changed = True
        if not changed:
            return {k: v for k, v in delta.items() if k not in OPENING_ITEMS}
    raise RuntimeError("price rises never settled: a recipe cycle runs through the opening items")


def losers(d):
    """Recipes that consume opening items and now sell for less than their inputs (they did not before)."""
    items = {i["id"]: i for i in d["items"]}
    out = []
    for r in d["recipes"]:
        ins = r.get("inputs") or []
        if not any(i["item"] in OPENING_ITEMS for i in ins) or r["id"] in OPENING_RECIPES:
            continue
        cost = sum(items[i["item"]]["base_sell_value"] * i["quantity"] for i in ins)
        worth = items[r["output_item"]]["base_sell_value"] * (r.get("output_quantity") or 1)
        if worth < cost - 1e-9:
            out.append((r["id"], cost, worth))
    return out


def applied(d):
    return next(r for r in d["recipes"] if r["id"] == "proton")["base_craft_time"] == 2.0 * SCALE


def set_collectors(g):
    for rid in COLLECTOR_RECIPES:
        if g.get("recipes", rid).get("collector_seconds") != SCALE:
            g.update("recipes", rid, collector_seconds=SCALE)


def check(d):
    ok = applied(d)
    items = {i["id"]: i for i in d["items"]}
    recipes = {r["id"]: r for r in d["recipes"]}
    for rid in COLLECTOR_RECIPES:
        if recipes[rid].get("collector_seconds") != SCALE:
            print(f"  {rid}: collector_seconds {recipes[rid].get('collector_seconds')} (want {SCALE})"); ok = False
    for iid, before in OPENING_ITEMS.items():
        want = TUNED_ITEMS.get(iid, before * SCALE)
        if abs(items[iid]["base_sell_value"] - want) > 1e-9:
            print(f"  {iid}: {items[iid]['base_sell_value']} (want {want})"); ok = False
    for (rid, bid), q in TUNED_BYPRODUCTS.items():
        have = next((b["quantity"] for b in recipes[rid].get("byproducts") or [] if b["item"] == bid), None)
        if have != q:
            print(f"  {rid}: {bid} x{have} (want x{q})"); ok = False
    fields = {f["id"]: f for f in d["fields"]}
    for fid, cd in TUNED_FIELDS.items():
        if abs(fields[fid]["tap_cooldown_seconds"] - cd) > 1e-9:
            print(f"  {fid}: tap cooldown {fields[fid]['tap_cooldown_seconds']} (want {cd})"); ok = False
    for rid, t in TUNED_RECIPES.items():
        if abs(recipes[rid]["base_craft_time"] - t) > 1e-9:
            print(f"  {rid}: base_craft_time {recipes[rid]['base_craft_time']} (want {t})"); ok = False
    t = {k: recipes[k]["base_craft_time"] for k in ("hydrogen", "assemble_deuterium", "fuse_deuterium", "helium_4")}
    if t["hydrogen"] != t["assemble_deuterium"]:
        print(f"  hydrogen {t['hydrogen']} s and deuterium {t['assemble_deuterium']} s should match"); ok = False
    if 2 * t["assemble_deuterium"] + t["fuse_deuterium"] != t["helium_4"]:
        print(f"  2 deuterium + D+D fusion ({2 * t['assemble_deuterium'] + t['fuse_deuterium']} s) should take as long "
              f"as an assembled helium ({t['helium_4']} s)"); ok = False
    for rid, cost, worth in losers(d):
        print(f"  {rid}: inputs {cost:,.1f} > output {worth:,.1f}"); ok = False
    print("5 s chain applied" if ok else "game_data.json differs from the 5 s chain")
    return ok


def main():
    g = GameData()
    d = json.loads(g.text)
    if "--check" in sys.argv:
        sys.exit(0 if check(d) else 1)
    if applied(d):
        set_collectors(g)
        g.save()
        print("already applied (proton takes 5 s); collector pace ensured")
        sys.exit(0 if check(json.loads(g.text)) else 1)

    before = losers(d)
    rise = deltas(d)
    items = {i["id"]: i for i in d["items"]}

    for iid, v in OPENING_ITEMS.items():
        g.set_line("items", iid, "base_sell_value", v * SCALE)
    changed = []
    for iid, dv in sorted(rise.items(), key=lambda kv: -kv[1]):
        old = items[iid]["base_sell_value"]
        new = nice(old + dv)
        if new != old:
            g.set_line("items", iid, "base_sell_value", new)
            changed.append((iid, old, new))
    for rid in OPENING_RECIPES:
        r = g.get("recipes", rid)
        g.set_line("recipes", rid, "base_craft_time", r["base_craft_time"] * SCALE)
        if r.get("manual_craft_time") is not None:
            g.set_line("recipes", rid, "manual_craft_time", r["manual_craft_time"] * SCALE)
    for fid, cd in OPENING_FIELDS.items():
        f = g.get("fields", fid)
        assert abs(f["tap_cooldown_seconds"] - cd) < 1e-9, (fid, f["tap_cooldown_seconds"])
        g.set_line("fields", fid, "tap_cooldown_seconds", cd * SCALE)

    set_collectors(g)
    g.save()
    d = json.loads(g.text)
    print(f"opening chain x{SCALE}: {len(OPENING_ITEMS)} items, {len(OPENING_RECIPES)} recipes, {len(OPENING_FIELDS)} fields")
    print(f"{len(changed)} later items repriced by their inputs' rise, e.g.:")
    for iid, old, new in changed[:12]:
        print(f"  {iid:22s} {old:>16,.1f} -> {new:>16,.1f}  (+{(new / old - 1) * 100:.1f}%)")
    new_losers = [x for x in losers(d) if x[0] not in {b[0] for b in before}]
    if new_losers:
        print("recipes that now lose value:", new_losers)
        sys.exit(1)
    check(d)


if __name__ == "__main__":
    main()
