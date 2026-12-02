"""Content edit (P6, 2026-12-02): fit the Chemistry tutorial layout into the 14x14 start area.

Chemistry has its own Grid Expansion line since P6 (scripts/research_tracks.py), so it starts on the buildable
14x14 at x/y 3..16 (BuildAreaRules) like Physics. The old layout ran from x=0 to x=8 west of the Calorimeter at
(9,9). The Calorimeter stays in the centre of the start area and the layout is compacted to x 3..8 (owner,
2026-12-02): the Storage takes the last stream tile, right beside the Calorimeter (it passes the stream on east and
feeds the loop south), so the gap column and the stream's tail are gone. Same shape as before:

    y=11  Spring
    y=10  stream x3..7 -> Storage (8,10) -> Calorimeter (9,9)-(10,10)
    y=9   H2 seep (3,9), O2 vent (4,9), Synthesizer (5,9); loop (8,9) -> (6,9) -> back onto the stream at (6,10)
    y=8   loop Synthesizer (7,8), Electrolyzer (8,8)

The owner checks it in a hand playtest. Idempotent: it writes the tiles below whatever is there.
Run from scripts/:  python chemistry_layout_shift.py   then Import Game Data in Unity.
"""
from gamedata_edit import GameData

CALORIMETER = (9, 9)
LAYOUT = {
    "chem_place_spring": "cells:3,11",
    "chem_draw_channel": "cells:3,10>8,10",
    "chem_place_h2_field": "cells:3,9",
    "chem_place_o2_field": "cells:4,9",
    "chem_place_synth": "cells:5,9",
    "chem_place_storage": "cells:8,10",
    "chem_draw_loop": "cells:8,9>6,10",
    "chem_loop_synth": "cells:7,8",
    "chem_place_electrolyzer": "cells:8,8",
}


def main():
    g = GameData()
    site = g.get("sites", "site_chem_lab")
    cal = site["starting_buildings"][0]
    assert cal["building"] == "calorimeter"
    cal["x"], cal["y"] = CALORIMETER
    g.put("sites", site)

    tut = g.get("world_tutorials", "tutorial_chemistry")
    seen = set()
    for step in tut["steps"]:
        if step["id"] in LAYOUT:
            oe = step.setdefault("on_enter", {})
            print(f"  {step['id']:24} {oe.get('highlight_target')!s:>16} -> {LAYOUT[step['id']]}")
            oe["highlight_target"] = LAYOUT[step["id"]]
            seen.add(step["id"])
    missing = set(LAYOUT) - seen
    if missing:
        raise SystemExit(f"tutorial steps not found: {sorted(missing)}")
    g.put("world_tutorials", tut)
    g.save()
    print(f"Calorimeter at {CALORIMETER}; {len(seen)} tutorial highlights written")


if __name__ == "__main__":
    main()
