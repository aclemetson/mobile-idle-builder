"""Content edit (P6, 2026-12-02): fit the Chemistry tutorial layout into the 14x14 start area.

Chemistry has its own Grid Expansion line since P6 (scripts/research_tracks.py), so it starts on the buildable
14x14 at x/y 3..16 (BuildAreaRules) like Physics. The old layout ran from x=0 to x=8 west of a Calorimeter at (9,9).
The whole layout moves 3 tiles east, Calorimeter included, so it keeps its shape and spacing (owner, 2026-12-02,
after trying a compacted layout around a centred Calorimeter):

    y=11  Spring (3,11)
    y=10  stream (3,10) -> (11,10), Storage on it at (10,10), into the Calorimeter (12,9)-(13,10)
    y=9   H2 seep (4,9), O2 vent (5,9), Synthesizer (6,9); loop (10,9) -> back onto the stream at (7,10)
    y=8   Electrolyzer (8,8), Synthesizer moved here (9,8)

Owner play-through, 2026-12-02: vents, Synthesizer and Storage one tile east of the first shift; the stream's
Synthesizer is moved into the loop (chem_loop_synth checks its "cell"), with the Electrolyzer to its west.

Idempotent: it writes the tiles below whatever is there.
Run from scripts/:  python chemistry_layout_shift.py   then Import Game Data in Unity.
"""
from gamedata_edit import GameData

CALORIMETER = (12, 9)
LAYOUT = {
    "chem_place_spring": "cells:3,11",
    "chem_draw_channel": "cells:3,10>11,10",
    "chem_place_h2_field": "cells:4,9",
    "chem_place_o2_field": "cells:5,9",
    "chem_place_synth": "cells:6,9",
    "chem_place_storage": "cells:10,10",
    "chem_draw_loop": "cells:10,9>7,10",
    "chem_loop_synth": "cells:9,8",          # the advance condition's "cell" must match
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
