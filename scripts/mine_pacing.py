"""Pace field mines by their worth (P6, owner 2026-12-02: Chemistry extraction was too fast, then every world's).

A field collector makes one item per `collector_seconds` at level 1, or one a second when the recipe leaves it unset
(BuildingSO.CollectorSeconds). The Item Timeline model (scripts/economy_plan.py) prices a mined source as
wage x craft time, where craft time is the seconds one building takes per unit, so a mine running at 1 s paid its
craft time over in entropy per second (a Hydrogen Seep's Extractor made 130 e/s, the model 32.5; a Hematite mine
3.48M e/s instead of 58K). This sets collector_seconds = base_craft_time on every field mine in every world:
Uranium, Chemistry's gases/minerals, the Biology organics and the Metallurgy ores. Physics' opening particles
already ran at their craft time (2.5 s, scripts/nucleon_pacing.py) and are unchanged.

Delivery stages (more_world_tasks): their quantities were sized when Biology and Metallurgy mines ran at 1 s, so at
the model pace they took 2 to 33 hours of five mines. Each stage is resized to about 3 hours of five mines (about a
quarter of a ~12 active-hour run, the Chemistry gate's rule). The last Metallurgy stage is one Early Humans: the
Biology capstone is worth ~20 h of five mines on its own, and stage progress survives prestige.

    python scripts/mine_pacing.py           # apply to game_data.json
    python scripts/mine_pacing.py --check   # exit 1 unless every mine runs at its craft time and stages match
"""
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from gamedata_edit import GameData  # noqa: E402

# Stage id -> {item: quantity} at ~3 h of five model-paced mines (was: 200/200/150, 40, 20/10, 1, 300, 120/120, 30/5).
STAGES = {
    "metal_task_1": {"protein": 55, "carbohydrate": 55, "lipid_membrane": 40},
    "metal_task_2": {"prokaryotic_cell": 10},
    "metal_task_3": {"tissue": 2, "organ": 1},
    "metal_task_4": {"early_humans": 1},
    "eng_task_1": {"steel": 130},
    "eng_task_2": {"titanium_alloy": 85, "carbon_fiber": 85},
    "eng_task_3": {"superconductor": 30, "metamaterial": 5},
}


def mines(d):
    """Every recipe a field collector (a MustBeOnField building) runs."""
    on_field = {b["id"] for b in d["buildings"] if b.get("placement_rule") == "MustBeOnField"}
    return [r for r in d["recipes"] if any(b in on_field for b in r.get("valid_buildings") or [])]


def stage_diffs(d):
    out = []
    for wt in d.get("more_world_tasks") or []:
        for st in wt["stages"]:
            want = STAGES.get(st["id"])
            have = {i["item"]: i["quantity"] for i in st["items"]}
            if want is not None and have != want:
                out.append((wt["world"], st["id"], have, want))
    return out


def main():
    g = GameData()
    d = json.loads(g.text)
    off = []
    for r in mines(d):
        want = float(r["base_craft_time"])
        have = r.get("collector_seconds")
        print(f"  {r['id']:24} craft {want:>6.1f} s  collector {have if have else '1 (unset)'}")
        if have != want:
            off.append((r["id"], want))
    stages = stage_diffs(d)
    for world, sid, have, want in stages:
        print(f"  stage {sid:14} {have} -> {want}")
    if "--check" in sys.argv:
        for rid, _ in off:
            print("differs:", rid)
        for _, sid, _, _ in stages:
            print("differs: stage", sid)
        sys.exit(1 if off or stages else 0)
    for rid, want in off:
        g.update("recipes", rid, collector_seconds=want)
    if stages:
        tasks = json.loads(g.text)["more_world_tasks"]
        for wt in tasks:
            for st in wt["stages"]:
                if st["id"] in STAGES:
                    for it in st["items"]:
                        it["quantity"] = STAGES[st["id"]][it["item"]]
        _replace_more_world_tasks(g, tasks)
    g.save()
    print(f"{len(off)} mines paced, {len(stages)} stages resized")


def _replace_more_world_tasks(g, tasks):
    """more_world_tasks is a list of objects without ids, so swap the quantities in place in the text."""
    text = g.text
    start = text.index('"more_world_tasks"')
    for wt in tasks:
        for st in wt["stages"]:
            at = text.index(f'"id": "{st["id"]}"', start)
            for it in st["items"]:
                key = f'{{"item": "{it["item"]}", "quantity": '
                i = text.index(key, at) + len(key)
                j = i
                while text[j].isdigit():
                    j += 1
                text = text[:i] + str(it["quantity"]) + text[j:]
    g.text = text


if __name__ == "__main__":
    main()
