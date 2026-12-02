"""One-shot content edit (P6, 2026-12-02): move the Chemistry tutorial layout into the 14x14 start area.

Chemistry has its own Grid Expansion line since P6 (scripts/research_tracks.py), so it starts on the buildable
14x14 at x/y 3..16 (BuildAreaRules) like Physics. The tutorial's fixed tiles ran from x=0 to x=8 west of a
Calorimeter at (9,9), which leaves too few columns inside the area, so the whole layout moves 3 tiles east: every
`cells:` highlight shifts x+3 and site_chem_lab's starting Calorimeter moves from (9,9) to (12,9). The layout then
spans x 3..13. The owner places the suggested spots by hand afterwards (decided 2026-12-02).

Run from scripts/:  python chemistry_layout_shift.py   then Import Game Data in Unity. Not idempotent: it refuses
to run again once the Calorimeter is at (12,9).
"""
import re

from gamedata_edit import GameData

SHIFT = 3
OLD_CAL, NEW_CAL = (9, 9), (9 + SHIFT, 9)


def shift_cells(target):
    """cells:x,y or cells:x,y>x,y with every x moved SHIFT tiles east; anything else unchanged."""
    if not target or not target.startswith("cells:"):
        return target
    return "cells:" + re.sub(r"(\d+),(\d+)", lambda m: f"{int(m.group(1)) + SHIFT},{m.group(2)}", target[6:])


def main():
    g = GameData()
    site = g.get("sites", "site_chem_lab")
    cal = site["starting_buildings"][0]
    if (cal["x"], cal["y"]) != OLD_CAL:
        raise SystemExit(f"Calorimeter is at ({cal['x']},{cal['y']}), expected {OLD_CAL}: already shifted?")
    cal["x"], cal["y"] = NEW_CAL
    g.put("sites", site)

    tut = g.get("world_tutorials", "tutorial_chemistry")
    moved = 0
    for step in tut["steps"]:
        oe = step.get("on_enter") or {}
        new = shift_cells(oe.get("highlight_target"))
        if new != oe.get("highlight_target"):
            print(f"  {step['id']:24} {oe['highlight_target']:>16} -> {new}")
            oe["highlight_target"] = new
            moved += 1
    g.put("world_tutorials", tut)
    g.save()
    print(f"Calorimeter {OLD_CAL} -> {NEW_CAL}; {moved} tutorial highlights moved")


if __name__ == "__main__":
    main()
