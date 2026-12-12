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
    "cno_cycle": "Oxygen", "fusion_ii": "Sodium", "mid_elements": "Silicon",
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
    items = {i["id"]: i["display_name"] for i in data["items"]}
    fastest = {}
    for rec in data["recipes"]:
        if not rec.get("stack_of") and (rec["output_item"] not in fastest or
                                        rec["base_craft_time"] < fastest[rec["output_item"]]["base_craft_time"]):
            fastest[rec["output_item"]] = rec
    buildings = {b["id"]: b["display_name"] for b in data["buildings"]}

    def pack(rid):
        """A research delivery pack (lattice L5): items, and minutes with one base-speed building per item."""
        dl = research[rid].get("deliveries") or []
        if not dl:
            return None
        mins = max(d["quantity"] * fastest[d["item"]]["base_craft_time"] / 60 for d in dl)
        makers = sorted({buildings[fastest[d["item"]]["valid_buildings"][0]] for d in dl})
        return {"research": research[rid]["display_name"], "minutes": round(mins),
                "items": ", ".join(f"{items[d['item']]} x{d['quantity']}" for d in dl), "makers": ", ".join(makers)}

    def opens(new):
        """Lattice features the run meets first: research with an intro, and improvement lines it opens."""
        out = [research[r]["display_name"] for r in new if research[r].get("intro_dialogue")]
        for r in data["research"]:
            if r.get("track") == "improvement" and r.get("intro_dialogue") and                     any(p in new for p in r.get("prerequisites") or []):
                out.append(r["display_name"] + " (improvement, optional)")
        return out

    out, earned, reached = [], 0, 0
    for run, (_, *levels) in zip(plan.simulate(curve, plan.input_rows(cfg)), plan.PLAN):
        if run["k"] > reached and run["run"] > 1:
            new = [row[0] for row in curve[reached:run["k"]]]
            # The card is keyed by the wall it breaks (notes are saved under that id); a run that breaks none is
            # keyed by its first new research.
            key = next((r for r in new if r in WALLS), new[0])
            wall = research[key]
            needs = {u: max(lv for r in new for uid, lv in gates.get(r, []) if uid == u)
                     for u in {uid for r in new for uid, _ in gates.get(r, [])}}
            buy = [{"name": upgrade[uid], "level": lv, "cost": sum(costs[:lv]), "need": needs.get(uid, 0)}
                   for (uid, _, costs), lv in zip(plan.UPGRADES, levels[:-1]) if lv]
            buy.sort(key=lambda b: not b["need"])
            nxt = curve[run["k"]][0] if run["k"] < len(curve) else None
            stop = None
            if nxt:
                owned = {uid: lv for (uid, _, _), lv in zip(plan.UPGRADES, levels[:-1])}
                gate = [(u, lv) for u, lv in gates.get(nxt, []) if owned.get(u, 0) < lv]   # still missing
                stop = {"research": research[nxt]["display_name"], "wall": WALLS.get(nxt, ""),
                        "needs": ", ".join(f"{upgrade[u]} {lv}" for u, lv in gate)}
            out.append({
                "id": key, "run": run["run"], "wall": " + ".join(WALLS[r] for r in new if r in WALLS) or research[key]["display_name"] + " (no wall)",
                "world": world[wall["world"]], "stop": stop,
                "packs": [p for p in (pack(r) for r in new) if p], "opens": opens(new),
                "goalWorld": world[max((research[r]["world"] for r in new), key=list(world).index)],
                "target": research[run["target"]]["display_name"], "worth": run["nw"],
                "research": [research[r]["display_name"] for r in new],
                "currency": earned, "earns": run["stars"], "buy": buy, "hours": round(run["active_h"], 1),
            })
        earned += run["stars"]
        reached = max(reached, run["k"])
    return out


def starts():
    """What the feature checks start with, keyed "snap:<n>" (`prestige snapshot <n>`) and "block:<id>" (`block fresh`).

    Both own the plan's levels for run n+1, bought out of the currency runs 1..n earned. A block starts at the snapshot
    of the first run that reaches any of its research (BlockStartPresets.PlanSnapshot mirrors this); one off the curve
    takes the nearest earlier block's, and a block the first run reaches is a fresh game with nothing bought.
    """
    curve, cfg = plan.load_curve()
    rows_ = plan.simulate(curve, plan.input_rows(cfg))
    data = json.load(open(plan.ROOT + "/Assets/Data/game_data.json", encoding="utf-8"))
    src = (ROOT / "Assets/Scripts/Services/PersistentUpgradeService.cs").read_text(encoding="utf-8")
    upgrade = dict(re.findall(r'new UpgradeDef\(\s*"(\w+)",\s*"([^"]+)"', src))
    ids = [row[0] for row in curve]
    idx = {rid: k + 1 for k, rid in enumerate(ids)}
    out, spans, earned, reached = {}, [], 0, 0
    for n, (target, *lv) in enumerate(plan.PLAN):
        buy = [{"name": upgrade[uid], "level": lvl, "cost": sum(costs[:lvl])}
               for (uid, _, costs), lvl in zip(plan.UPGRADES, lv[:-1]) if lvl]
        out[f"snap:{n}"] = {"snapshot": n, "earned": earned, "buy": buy}
        nxt = max(reached, idx[target])
        spans.append(set(ids[reached:nxt]))     # what run n+1 researches first
        earned += rows_[n]["stars"]
        reached = nxt
    prev = None
    for b in sorted(data["research_blocks"], key=lambda b: b["order"]):
        mine = {r["id"] for r in data["research"] if r.get("block") == b["id"]}
        n = next((n for n, span in enumerate(spans) if span & mine), None)
        n = prev if n is None else n
        prev = n
        out[f"block:{b['id']}"] = out[f"snap:{n}"] if n else {"snapshot": 0, "earned": 0, "buy": []}
    return out


def snaps():
    """Snapshot numbers the checks use, from the plan (they move when the plan does): each world's first run (the
    snapshot before it, whose next run plays that world's tutorial), Engineering's second run, the first run that
    researches past Superconductors (Engineering mid-game) and the run that researches Dyson Engineering."""
    curve, cfg = plan.load_curve()
    rows_ = plan.simulate(curve, plan.input_rows(cfg))
    data = json.load(open(plan.ROOT + "/Assets/Data/game_data.json", encoding="utf-8"))
    world = {r["id"]: r.get("world") or "world_physics" for r in data["research"]}
    ids = [row[0] for row in curve]
    idx = {rid: k + 1 for k, rid in enumerate(ids)}
    out, reached = {"physics": 0}, 0
    names = {"world_chemistry": "chemistry", "world_biology": "biology", "world_engineering": "engineering"}
    for n, (target, *_) in enumerate(plan.PLAN):
        nxt = max(reached, idx[target])
        for rid in ids[reached:nxt]:
            w = names.get(world.get(rid))
            if w and w not in out:
                out[w] = n
        if "engMid" not in out and idx[target] > idx["superconductors"]:
            out["engMid"] = n
        if "engLast" not in out and target == "dyson_engineering":
            out["engLast"] = n
        reached = nxt
    out["engNext"] = out["engineering"] + 1
    out["hours"] = {k: round(rows_[out[k]]["active_h"], 1) for k in ("physics", "chemistry", "biology", "engineering")}
    return out


if __name__ == "__main__":
    page = {"generated": datetime.date.today().isoformat(), "runs": rows(), "starts": starts(), "snaps": snaps()}
    text = json.dumps(page, ensure_ascii=False).replace("<", "\\u003c")
    OUT.write_text(TEMPLATE.read_text(encoding="utf-8").replace("/*DATA*/null", text), encoding="utf-8", newline="\n")
    for r in page["runs"]:
        print(f"{r['run']:>3} {r['wall']:<17} {r['world']:<16} {r['target']:<26} {r['worth']:>9.3g} "
              f"{r['currency']:>6} {sum(b['cost'] for b in r['buy']):>6} {r['hours']:>5}")
    print(OUT)
