"""Write the Engineering sandbox's data (Assets/Resources/Engineering/engineering_sandbox.json) from the crew sim.

The sandbox scene (Assets/Scenes/Dev/EngineeringSandbox.unity) plays the crew economy by hand; this keeps its
items, prices, recipes, research and tuning in step with crew_sim.py, the model the numbers were tuned in.

    python scripts/crew_sim/export_sandbox.py [--out <path>]
"""
import argparse
import json
import math
import os

import crew_sim as cs

OUT = os.path.join(cs.ROOT, "Assets", "Resources", "Engineering", "engineering_sandbox.json")

# Footprint (w, h) and colour of each building in the sandbox; harvesters sit on a vein tile.
LOOK = {
    "harvester": (1, 1, "#c9a227"), "roaster": (2, 2, "#b5651d"), "blast_furnace": (2, 2, "#8b2e16"),
    "rolling_mill": (2, 2, "#6d7b8d"), "electrolysis_cell": (2, 2, "#4f8fd6"), "alloy_forge": (2, 2, "#7a5fa8"),
    "fab": (3, 2, "#2fa58c"),
    "assembly_line": (3, 2, "#e08a2e"), "clean_room": (2, 2, "#8fd3e8"), "antimatter_lab": (2, 2, "#b04fd0"),
    "megasite": (4, 4, "#d9c36a"),
    "generator": (2, 2, "#3a3a3a"), "dock": (3, 2, "#2e6b3a"), "lab": (2, 2, "#e0e0f0"), "quarters": (2, 2, "#9c7a54"),
}
# megasite: the sim has no cost for the site (builders only spend work on it), so it is free to place.
EXTRA = {"generator": 2500, "dock": 0, "lab": 0, "quarters": 1500, "megasite": 0}
MEGASITE_UNLOCK = "dyson_engineering"


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", default=OUT, help="where to write the JSON (default: the repo's Resources path)")
    args = ap.parse_args()
    out = args.out
    P = dict(cs.DEFAULTS)
    D = cs.load_data()
    K = P["moneyScale"]
    items = []
    for k, it in D["items"].items():
        items.append({"id": k, "name": it["name"], "depth": it["depth"],
                      "price": round(it["e"] / K * (1 + P["depthBonus"]) ** it["depth"], 4)})
    recipes = []
    for r in D["recipes"]:
        recipes.append({"id": r["id"], "output": r["out"], "inputs": [{"item": i, "qty": q} for i, q in r["ins"]],
                        "craft": r["craft"], "role": r["role"], "building": r["bld"], "unlock": r["unlock"],
                        "power": r["power"]})
    research = []
    for r in D["research"]:
        cost = r["cost_e"] / K * P["researchCostScale"]
        g = r["goods"]
        qty = math.ceil(P["goodsShare"] * cost / (D["items"][g]["e"] / K)) if g and P["goodsShare"] > 0 else 0
        research.append({"id": r["id"], "name": r["name"], "cost": round(cost, 2), "timer": r["timer"],
                         "goods": g or "", "goodsQty": qty})
    buildings = []
    for b, cost in list(D["buildings"].items()) + list(EXTRA.items()):
        w, h, col = LOOK[b]
        unlock = "start"
        for r in D["recipes"]:
            if r["bld"] == b:
                unlock = r["unlock"]
                break
        if b == "megasite":
            unlock = MEGASITE_UNLOCK
        buildings.append({"id": b, "name": b.replace("_", " ").title(), "cost": cost * P["buildingCostScale"],
                          "w": w, "h": h, "color": col, "unlock": unlock})
    roles = [{"id": r, "salary": P["sal_" + r]} for r in cs.ROLES]
    tune = {k: P[k] for k in ("seedGrant", "payday", "salaryGrowth", "promoCost", "promoEffect", "maxLevel",
                              "crewCap", "workRate", "orderPremium", "orderSize", "orderSpan", "truckTurnaround",
                              "loadRate", "loadersPerBay", "tSpeed", "tCapacity", "bufferUnits", "buildWork",
                              "evPerOperator", "drawEV", "drawEVElectro", "coalUse", "plantSlots", "slotsPerBuilding",
                              "buildingGrowth", "veinPrice", "hireMargin", "goodsStartAt", "drawEVAntimatter",
                              "stageBuildWork", "outCap")}
    tune["bedsPerQuarters"] = 20
    ms = D["megastructure"]
    megastructure = {"id": ms["id"], "name": ms["name"],
                     "stages": [{"id": st["id"], "name": st["name"],
                                 "costs": [{"item": i, "qty": q} for i, q in st["costs"]],
                                 "reward": st["reward"], "value": st["value"]} for st in ms["stages"]]}
    supply_item = sorted(cs.SUPPLY)[0]
    supply = {"item": supply_item, "supplyPrice": P["supplyPrice"], "supplyBatch": P["supplyBatch"],
              "supplyTrip": P["supplyTrip"]}
    data = {"source": "scripts/crew_sim/export_sandbox.py (crew_sim.py defaults)", "items": items,
            "recipes": recipes, "research": research, "buildings": buildings, "roles": roles, "tune": tune,
            "megastructure": megastructure, "supply": supply}
    os.makedirs(os.path.dirname(os.path.abspath(out)), exist_ok=True)
    with open(out, "w", encoding="utf-8", newline="\n") as f:
        json.dump(data, f, indent=1)
        f.write("\n")
    print("wrote", out, len(items), "items", len(recipes), "recipes", len(research), "research")


if __name__ == "__main__":
    main()
