"""Research tracks (#641, r1): tag each research Main or Improvement and set the improvement timers.

Main = the progression line (new items, buildings, worlds, Chemistry cycles). Improvement = an optional boost
(belt speed, overpasses, capacity, stream stacks). The Research panel shows them on two tabs.

Improvement timers follow a ladder decided 2026-11-30: a 15 min floor, x2 per step, where a node's step is
the number of improvements before it in its own prerequisite chain (Transportation I 15 min, II 30 min;
Overpasses 1 h, II 2 h). Main timers are left as they are.

    python scripts/research_tracks.py           # write track + improvement durations into game_data.json
    python scripts/research_tracks.py --check   # print the table, exit 1 if game_data.json differs

Re-run after adding an improvement node or after apply_research_tree.py (the tree editor writes durations).
"""
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from gamedata_edit import GameData  # noqa: E402

IMPROVEMENTS = {
    "transportation_1", "transportation_2", "overpasses", "overpasses_ii",
    "surplus_containment", "gas_compression",
}
FLOOR_SECONDS = 15 * 60
STEP_FACTOR = 2


def step(rid, by_id, seen=()):
    """Improvements before rid in its own prerequisite chain (the longest such chain)."""
    best = 0
    for p in by_id[rid].get("prerequisites") or []:
        if p in by_id and p in IMPROVEMENTS and p not in seen:
            best = max(best, 1 + step(p, by_id, seen + (rid,)))
    return best


def planned(d):
    by_id = {r["id"]: r for r in d["research"]}
    out = {}
    for r in d["research"]:
        if r["id"] in IMPROVEMENTS:
            out[r["id"]] = ("improvement", FLOOR_SECONDS * STEP_FACTOR ** step(r["id"], by_id))
        else:
            out[r["id"]] = ("main", r.get("duration_seconds", 0))
    return out


def main():
    g = GameData()
    d = json.loads(g.text)
    missing = IMPROVEMENTS - {r["id"] for r in d["research"]}
    if missing:
        sys.exit(f"unknown research in IMPROVEMENTS: {sorted(missing)}")
    plan = planned(d)
    diffs = []
    for r in d["research"]:
        track, dur = plan[r["id"]]
        have_track = r.get("track", "main")
        if have_track != track or r.get("duration_seconds", 0) != dur:
            diffs.append((r["id"], have_track, track, r.get("duration_seconds", 0), dur))

    for rid in sorted(IMPROVEMENTS, key=lambda i: plan[i][1]):
        print(f"{rid:24} improvement  {plan[rid][1] // 60:4d} min")
    if "--check" in sys.argv:
        for x in diffs: print("differs: %s track %s -> %s, %ss -> %ss" % x)
        sys.exit(1 if diffs else 0)

    for r in d["research"]:
        track, dur = plan[r["id"]]
        changes = {}
        # "main" is the default: only improvements carry the field, so main nodes stay byte-identical.
        if track == "improvement" and r.get("track") != track: changes["track"] = track
        if track == "main" and "track" in r: changes["track"] = "main"
        if r.get("duration_seconds", 0) != dur: changes["duration_seconds"] = dur
        if changes: g.update("research", r["id"], **changes)
    g.save()
    print(f"{len(diffs)} research updated")


if __name__ == "__main__":
    main()
