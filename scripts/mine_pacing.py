"""Pace field mines by their worth (P6, owner 2026-12-02: Chemistry extraction was too fast).

A field collector makes one item per `collector_seconds` at level 1, or one a second when the recipe leaves it unset
(BuildingSO.CollectorSeconds). The Item Timeline model (scripts/economy_plan.py) prices a mined source as
wage x craft time, where craft time is the seconds one building takes per unit, so a mine running at 1 s paid its
craft time over in entropy per second (a Hydrogen Seep's Extractor made 130 e/s, the model 32.5). This sets
collector_seconds = base_craft_time on the mines of the listed worlds, so each mine earns what its price assumes.

Physics' opening particles already carry their own 2.5 s (scripts/nucleon_pacing.py). Uranium, the Metallurgy ores
and the Biology organics have the same gap and are left for the P6 re-tier (PR C).

    python scripts/mine_pacing.py           # apply to game_data.json
    python scripts/mine_pacing.py --check   # exit 1 unless every listed mine runs at its craft time
"""
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from gamedata_edit import GameData  # noqa: E402

WORLDS = {"world_chemistry"}


def mines(d):
    """Recipes a field collector (MustBeOnField building) runs whose output belongs to one of WORLDS."""
    on_field = {b["id"] for b in d["buildings"] if b.get("placement_rule") == "MustBeOnField"}
    world = {i["id"]: i.get("world") for i in d["items"]}
    return [r for r in d["recipes"]
            if any(b in on_field for b in r.get("valid_buildings") or []) and world.get(r["output_item"]) in WORLDS]


def main():
    g = GameData()
    d = json.loads(g.text)
    off = []
    for r in mines(d):
        want = float(r["base_craft_time"])
        have = r.get("collector_seconds")
        print(f"  {r['id']:24} craft {want:>5.1f} s  collector {have if have else '1 (unset)'}")
        if have != want:
            off.append((r["id"], want))
    if "--check" in sys.argv:
        for rid, _ in off:
            print("differs:", rid)
        sys.exit(1 if off else 0)
    for rid, want in off:
        g.update("recipes", rid, collector_seconds=want)
    g.save()
    print(f"{len(off)} mines paced")


if __name__ == "__main__":
    main()
