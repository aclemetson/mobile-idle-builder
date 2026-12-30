"""Content runway (g20): does an engaged player get a new goal every day, and where are the walls?

Reads the prestige plan (prestige_plan.py: 90 active minutes a day in 5 sessions, half the Entropy Surge ads) and
lays it on a calendar. A new goal is something the player has never done before:

    content   main-track research finished for the first time (new items, recipes or a world), or a delivery stage
    shop      a prestige shop level bought at the start of a run (counts as a side goal, not as content)

A wall is a stretch longer than --wall days without new content. Runs 1 on follow the plan; --saver replays the plan
to the Biology wall (run 16) and then spends only on the next wall gate, which is the fastest way through the gates.

    uv run --with openpyxl python scripts/content_runway.py            # the plan, days 1-30
    uv run --with openpyxl python scripts/content_runway.py --saver    # a player who saves for the gates
    uv run --with openpyxl python scripts/content_runway.py --days 60

Not modelled: improvement research, Crystals, login and daily rewards, the weekly tournament, building layouts.
Read only: writes nothing.
"""
import argparse
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import prestige_plan as pp   # noqa: E402

SAVER_FROM = 16   # runs kept from the plan before the saver takes over (run 16 is the first in Biology)
UIDS = [u for u, _, _ in pp.UPGRADES]
COSTS = [c for _, _, c in pp.UPGRADES]


def node_fractions(curve, k, levels):
    """Share of the run's active time gone when each of its first k nodes is paid for (simulate()'s weights)."""
    lv = dict(zip(UIDS, levels))
    world_f = {1: (1 + 0.15 * lv["fission_yield"]) * (1 + 0.1 * lv["neutron_economy"]),
               2: (1 + SPRING_EFF * 0.2 * lv["spring_pressure"]) * (1 + 0.15 * lv["catalysis"]),
               3: 1 + 0.15 * lv["growth_media"],
               4: (1 + 0.15 * lv["furnace_heat"]) * (1 + 0.1 * lv["precision"]), 5: 1.0}
    total, out = 0.0, []
    for rid, _, cost, rate, _, _, opening, world, _ in curve[:k]:
        total += pp.node_seconds(rid, cost, rate, opening, world, world_f, lv["ignition_drive"], 1)
        out.append(total)
    return [x / total for x in out]


def saver_plan(curve, inputs, gates):
    """The plan to run SAVER_FROM, then every ✦ goes to the next wall gate until the curve ends or Engineering opens."""
    ids = [row[0] for row in curve]
    entry = ids.index("ore_prospecting")   # Engineering runs on the crew sim, which this model has not got
    plan = list(pp.PLAN[:SAVER_FROM])
    while len(plan) < 90:
        rows = pp.simulate(curve, inputs, plan=plan, model_only=True)
        bank, levels = rows[-1]["bank"], list(plan[-1][1:-1])
        for rid in ids[:entry]:
            missing = [(UIDS.index(u), need) for u, need in gates.get(rid, []) if levels[UIDS.index(u)] < need]
            if not missing:
                continue
            for j, need in missing:
                while levels[j] < need and COSTS[j][levels[j]] <= bank:
                    bank -= COSTS[j][levels[j]]
                    levels[j] += 1
            if any(levels[j] < need for j, need in missing):
                break   # still short: save the rest
        k = next((n for n in range(entry) if any(levels[UIDS.index(u)] < need for u, need in gates.get(ids[n], []))),
                 entry)
        plan.append(tuple([ids[k - 1]] + levels + [1.0]))
        if k == entry:
            break
    return plan


def stage_list(g, curve):
    """Delivery stages in order: (name, first curve # of the delivering world, curve # that unlocks its last item)."""
    pos = {row[0]: n + 1 for n, row in enumerate(curve)}
    world_of = {r["id"]: r.get("world") or "world_physics" for r in g["research"]}
    unlocked = {}
    for r in g["research"]:
        for item in r.get("unlocks_items") or []:
            if r["id"] in pos:
                unlocked[item] = min(unlocked.get(item, 10 ** 6), pos[r["id"]])
    groups = []
    for t in [g["world_tasks"]] + g["more_world_tasks"]:
        first = min(n for rid, n in pos.items() if world_of[rid] == t["deliver_in"])
        groups.append([(f"{t['display_name']}: {s['display_name']}", first,
                        max(unlocked.get(i["item"], 1) for i in s["items"])) for s in t["stages"]])
    return groups


def timeline(g, curve, rows, plan):
    """[(day, kind, name)] for every first-time goal."""
    names = {r["id"]: r.get("display_name") or r["id"] for r in g["research"]}
    stages, events, reached, prev = stage_list(g, curve), [], 0, [0] * len(UIDS)
    for row, (_, *lv) in zip(rows, plan):
        start, days, k, levels = row["cum_days"] - row["days_ads"], row["days_ads"], row["k"], lv[:-1]
        for uid, a, b in zip(UIDS, prev, levels):
            if b > a:
                events.append((start, "shop", f"{pp.SHORT[uid]} {b}"))
        frac = node_fractions(curve, k, levels)
        for n in range(reached, k):
            events.append((start + days * frac[n], "content", names[curve[n][0]]))
        for group in stages:   # one stage a run in each world
            if group and k >= max(group[0][1], group[0][2]):
                name, first, need = group.pop(0)
                events.append((start + days * frac[max(first, need) - 1], "content", name))
        reached, prev = max(reached, k), levels
    return sorted(events)


def report(events, rows, days, wall, show_days):
    content = [e for e in events if e[1] == "content"]
    if show_days:
        print(f"{'day':>3}  {'new content':<78} shop levels")
        for d in range(days):
            here = [n for t, k, n in content if d <= t < d + 1]
            shop = [n for t, k, n in events if k == "shop" and d <= t < d + 1]
            text = ", ".join(here[:3]) + (f" +{len(here) - 3}" if len(here) > 3 else "")
            print(f"{d + 1:>3}  {text or '-':<78} {', '.join(shop) or '-'}")
    none = [d + 1 for d in range(days) if not any(d <= t < d + 1 for t, _, _ in content)]
    bare = [d + 1 for d in range(days) if not any(d <= t < d + 1 for t, _, _ in events)]
    no_prestige = [d + 1 for d in range(days) if not any(d <= r["cum_days"] < d + 1 for r in rows)]
    print(f"\ndays 1-{days} without new content: {len(none)} {none}")
    print(f"days with no content and no shop level: {len(bare)} {bare}")
    print(f"days with no prestige: {len(no_prestige)} {no_prestige}")
    print("prestiges per week: " + ", ".join(
        str(sum(1 for r in rows if w * 7 <= r["cum_days"] < w * 7 + 7)) for w in range(days // 7)))
    print(f"\nwalls (over {wall:g} days without new content) starting by day {days}:")
    for (t0, _, a), (t1, _, b) in zip(content, content[1:]):
        if t1 - t0 > wall and t0 < days:
            inside = [(t, n) for t, k, n in events if k == "shop" and t0 < t < t1]
            marks = [t0] + [t for t, _ in inside] + [t1]
            quiet = max(y - x for x, y in zip(marks, marks[1:]))
            runs = sum(1 for r in rows if t0 < r["cum_days"] < t1)
            print(f"  day {t0:.1f} to {t1:.1f}: {t1 - t0:.1f} days, {runs} prestiges, {a} -> {b}; "
                  f"{len(inside)} shop levels, longest time with nothing new {quiet:.1f} days")


def main():
    cli = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    cli.add_argument("--days", type=int, default=30)
    cli.add_argument("--wall", type=float, default=2.0, help="days without new content that make a wall")
    cli.add_argument("--saver", action="store_true", help="from the Biology wall on, spend only on wall gates")
    cli.add_argument("--summary", action="store_true", help="leave out the day table")
    a = cli.parse_args()
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    g = json.load(open(os.path.join(pp.ROOT, "Assets", "Data", "game_data.json"), encoding="utf-8"))
    curve, cfg = pp.load_curve()
    inputs = pp.input_rows(cfg)
    global SPRING_EFF
    SPRING_EFF = next(it[2] for it in inputs if it[0] == "SpringEff")
    plan = saver_plan(curve, inputs, pp.load_gates()) if a.saver else pp.PLAN
    rows = pp.simulate(curve, inputs, plan=plan if a.saver else None)
    assert all(r["affordable"] and r["gate"] == "OK" for r in rows), "a run breaks a gate or overspends"
    report(timeline(g, curve, rows, plan), rows, a.days, a.wall, not a.summary)


if __name__ == "__main__":
    main()
