"""When each world's research lands inside one Engineering run (woven worlds, owner 2026-12-17).

The run simulator plays entropy first and the crew world after it. In the game they run side by side: Engineering is paid
in money, Physics, Chemistry and Biology share entropy, and an Engineering stage waits for an item from one of them
(wall_gates.WORLD_ITEMS). This script puts the two clocks next to each other for one run of the plan and reports when each
WOVEN research is affordable, which Engineering stages had to wait for one, and when Iron lands against Dyson Engineering.

Approximations: WOVEN research is bought in the order Engineering asks for it; making and delivering the items, optional
research and building costs (beyond the model's overhead) are not counted; Engineering starts when the plan's run does.

    uv run --with openpyxl python scripts/world_overlap.py            # the last run
    uv run --with openpyxl python scripts/world_overlap.py 25 40      # these runs
"""
import json
import sys

import retier_sim as rs

pp, wg = rs.pp, rs.wall_gates


def overlap(data, run):
    """(events, wait hours, end hour): events are (research id, world code, hour) for one run dict of the planner."""
    g = json.load(open(rs.GAME_DATA, encoding="utf-8"))
    price = {r["id"]: float(r.get("cost_base_currency") or 0) for r in g["research"]}
    I = data["inputs"]
    L = dict(zip([u["id"] for u in data["upgrades"]], run["levels"]))
    wf = {1: (1 + .15 * L["fission_yield"]) * (1 + .1 * L["neutron_economy"]),
          2: (1 + I["SpringEff"] * .2 * L["spring_pressure"]) * (1 + .15 * L["catalysis"]), 3: 1 + .15 * L["growth_media"]}
    step = data["shopStep"]
    f = ((1 - .05 * L["memory_resonance"]) * (1 + I["Overhead"])
         / (I["Buildings"] * (1 + step * L["assembly_line"]) * (1 + step * L["quantum_yield"])))
    entry = data["entryIdx"]
    rows = {r["id"]: r for r in data["research"][:entry + 1]}
    order = [r["id"] for r in data["research"][:entry] if r["id"] not in wg.WOVEN] + wg.WOVEN
    t, ev = 0.0, []
    for rid in order:
        r = rows[rid]
        wr = r["wr"]
        rate = sum(wr[w] * wf[w] * ((1 + .25 * L["ignition_drive"]) if w == 1 and r["wopen"] else 1) for w in (1, 2, 3))
        t += price[rid] * f / rate / 3600
        ev.append((rid, r["rworld"], t))
    at = {rid: h for rid, _, h in ev}
    start = max(h for rid, _, h in ev if rid not in wg.WOVEN)
    crew = [r["id"] for r in data["research"][entry + 1:run["k"]]]
    done, shift, prev = run["crew"]["research_h"], 0.0, 0.0
    for rid in crew:
        if done.get(rid) is None:
            break
        need = wg.WORLD_ITEMS.get(rid)
        if need:
            shift += max(0.0, at[need[2]] - (start + prev + shift))
        prev = done[rid]
        ev.append((rid, 4, start + prev + shift))
    end = start + run["crew"]["h"] + shift
    return sorted((e for e in ev if e[2] <= end), key=lambda e: e[2]), shift, end, start


def main():
    data = rs.build_data()
    runs = rs.run_jobs(data, [{"levers": {}}])[0]["runs"]
    for n in [int(a) for a in sys.argv[1:]] or [len(runs)]:
        run = runs[n - 1]
        if not run["crew"]:
            print(f"run {n}: no Engineering")
            continue
        ev, wait, end, start = overlap(data, run)
        print(f"run {n}: Engineering opens {start:.1f} h, run ends {end:.1f} h, waited {wait:.1f} h for other worlds' items, "
              f"{sum(1 for _, w, h in ev if w < 4 and h > start)} unlocks beside Engineering")
        for rid, w, h in ev:
            if h > start:
                print(f"  {h:5.1f} h  {pp.WORLD_NAMES[w] if hasattr(pp, 'WORLD_NAMES') else rs.WORLD_NAMES[w]:12} {rid}")


if __name__ == "__main__":
    main()
