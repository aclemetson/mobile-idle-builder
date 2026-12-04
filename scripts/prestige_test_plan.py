"""Writes docs/testing/prestige-test-plan.html: the runs that break a wall, as a manual test checklist.

    python scripts/prestige_test_plan.py

One row per run of scripts/prestige_plan.py that gets further than every run before it: the dev console jump
(`prestige snapshot <n>`), what to buy, the goal and the time the model expects. Published as a Claude artifact, whose
database keeps the checklist and notes (`runs/<wall research id>`), so they survive a rebuild after a balance change.
Run `python scripts/prestige_plan.py --snapshots` too, or the jump and this page disagree.
"""
import datetime
import json
import re
from pathlib import Path

import prestige_plan as plan

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "docs" / "testing" / "prestige-test-plan.html"
TEMPLATE = ROOT / "scripts" / "prestige_test_plan_template.html"
# What players call each wall (the item its research gives).
WALLS = {
    "cno_cycle": "Oxygen", "fusion_ii": "Sodium", "mid_elements": "Silicon", "explosive_burning": "Titanium",
    "prebiotic_nitrogen": "Hydrogen Cyanide", "radioactive_isotopes": "Lead", "phosphorus_chemistry": "Phosphoric Acid",
    "spallation_11": "Copper", "fatty_acids": "Palmitic Acid", "iron_convergence": "Iron", "energy_currency": "ATP",
    "biology_lab": "Biology opens", "cell_biology": "Bacterium", "ecosystems": "Ecosystem",
    "light_alloys": "Titanium Alloy", "metamaterials": "Metamaterial", "gravitics": "Graviton Lens",
    "dyson_engineering": "Dyson Node",
}


def rows():
    curve, cfg = plan.load_curve()
    gates = plan.load_gates()
    data = plan.json.load(open(plan.ROOT + "/Assets/Data/game_data.json", encoding="utf-8"))
    research = {r["id"]: r for r in data["research"]}
    world = {w["id"]: w["display_name"] for w in data["worlds"]}
    src = (ROOT / "Assets/Scripts/Services/PersistentUpgradeService.cs").read_text(encoding="utf-8")
    upgrade = dict(re.findall(r'new UpgradeDef\(\s*"(\w+)",\s*"([^"]+)"', src))
    out, earned, reached = [], 0, 0
    for run, (_, *levels) in zip(plan.simulate(curve, plan.input_rows(cfg)), plan.PLAN):
        if run["k"] > reached and run["run"] > 1:
            new = [row[0] for row in curve[reached:run["k"]]]
            wall = research[new[0]]
            needs = {u: max(lv for r in new for uid, lv in gates.get(r, []) if uid == u)
                     for u in {uid for r in new for uid, _ in gates.get(r, [])}}
            buy = [{"name": upgrade[uid], "level": lv, "cost": sum(costs[:lv]), "need": needs.get(uid, 0)}
                   for (uid, _, costs), lv in zip(plan.UPGRADES, levels[:-1]) if lv]
            buy.sort(key=lambda b: not b["need"])
            out.append({
                "id": new[0], "run": run["run"], "wall": WALLS[new[0]], "world": world[wall["world"]],
                "goalWorld": world[max((research[r]["world"] for r in new), key=list(world).index)],
                "target": research[run["target"]]["display_name"], "worth": run["nw"],
                "research": [research[r]["display_name"] for r in new],
                "currency": earned, "earns": run["stars"], "buy": buy, "hours": round(run["active_h"], 1),
            })
        earned += run["stars"]
        reached = max(reached, run["k"])
    return out


if __name__ == "__main__":
    page = {"generated": datetime.date.today().isoformat(), "runs": rows()}
    text = json.dumps(page, ensure_ascii=False).replace("<", "\\u003c")
    OUT.write_text(TEMPLATE.read_text(encoding="utf-8").replace("/*DATA*/null", text), encoding="utf-8", newline="\n")
    for r in page["runs"]:
        print(f"{r['run']:>3} {r['wall']:<17} {r['world']:<16} {r['target']:<26} {r['worth']:>9.3g} "
              f"{r['currency']:>6} {sum(b['cost'] for b in r['buy']):>6} {r['hours']:>5}")
    print(OUT)
