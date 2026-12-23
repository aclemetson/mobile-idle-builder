"""Season pacing (#642): how many items the "make items" tasks see in a season, from the whole-game sim.

The season's "deliver items" tasks count items that reach a sink (the Demon, the Calorimeter) or ship on a truck,
never the steps on the way: live in the world on screen, from each world's idle snapshot (its sink chains' items a
second) at 100% for the other worlds while you play (OtherWorldsIncome), and at the idle collection rate on an idle
return (OfflineCollectionService), the Higgs Boson upgrades raising it. On the sim's daily model
(prestige_plan.py / retier_engine.js):

    items a day = active h x delivery rate(world on screen)
                + active h x delivery rate(other running worlds)
                + Sessions x min(gap, idle cap) x idle rate x delivery rate(every running world)
    gap = (24 - ActiveMin/60) / Sessions, idle cap = min(12, IdleBaseH + 0.5 x cap levels), rate = min(1, 0.2 + 0.05 x rate levels)

with the Idle cap / Idle rate levels the sim's planner buys, run by run (retier_sim.py --report). Items = hours x the
craft rate, which the sim does not model: CRAFT_RATE below is an assumption by world (Lv1 buildings craft one item
every 5 s; a run's factory has tens of them, levelled). Deliveries are END_SHARE of the crafts (an assumption: a chain of
about three crafts per delivered item). Replace both with the players' real item_rate (sent on season_opened: the
snapshots' deliveries a second). A prestige clears every world's factory, so the worlds unlocked before the run's own
run in the background only once rebuilt: BACKGROUND_SHARE is the average share of their rate that runs. season.def in
Remote Config retunes a season without a build.

    uv run --with openpyxl python scripts/season_pacing.py            # per-day table + a 14-day season by start day
"""
import os
import re
import subprocess
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ACTIVE_MIN, SESSIONS, IDLE_BASE_H = 90, 5, 0.5          # prestige_plan.py inputs (IdleBaseH from game_config.asset)
# Items a second while playing (every recipe output), by world. Assumption, see the docstring.
CRAFT_RATE = {"Physics": 2.0, "Chemistry": 4.0, "Biology": 6.0, "Engineering": 8.0}
WORLDS = ["Physics", "Chemistry", "Biology", "Engineering"]
BACKGROUND_SHARE = 0.5   # assumption: other unlocked worlds run at half their rate on average (rebuilt in some runs)
END_SHARE = 1 / 3        # assumption: a snapshot's items a second / every craft on screen


def sim_runs():
    """(world, cumulative day at the run's end, idle cap levels, idle rate levels) per run, from retier_sim --report."""
    out = subprocess.run([sys.executable, os.path.join(ROOT, "scripts", "retier_sim.py"), "--report"],
                         capture_output=True, text=True, check=True).stdout
    runs, cap, rate = [], 0, 0
    for line in out.splitlines():
        m = re.match(r"\s*(\d+)\s+(Physics|Chemistry|Biology|Engineering)\s+\S+\s+[\d.]+\s+\d+\s+\S+\s+\d+\s+\d+\s+[\d.]+\s+([\d.]+)\s+\S+\s*(.*)$", line)
        if not m:
            continue
        bought = m.group(4)
        # Bought at the prestige that ends the run: they count from the next run on.
        runs.append((m.group(2), float(m.group(3)), cap, rate))
        for name, n in re.findall(r"Idle (cap|rate)\+(\d+)", bought):
            if name == "cap": cap += int(n)
            else: rate += int(n)
    return runs


def day_model(runs, day):
    """Sim day `day`: world on screen, idle h, idle cap, idle rate, background rate, items (active, background, idle)."""
    for world, end, cap, rate in runs:
        if day < end:
            break
    gap = (24 - ACTIVE_MIN / 60) / SESSIONS
    idle_cap = min(12, IDLE_BASE_H + 0.5 * cap)
    idle_rate = min(1.0, 0.2 + 0.05 * rate)
    idle_h = SESSIONS * min(gap, idle_cap)
    active_h = ACTIVE_MIN / 60
    background = sum(CRAFT_RATE[w] for w in WORLDS[:WORLDS.index(world)]) * BACKGROUND_SHARE * END_SHARE
    active_items = active_h * 3600 * CRAFT_RATE[world] * END_SHARE
    background_items = active_h * 3600 * background
    idle_items = idle_h * 3600 * idle_rate * (CRAFT_RATE[world] * END_SHARE + background)
    return world, idle_h * idle_rate, idle_cap, idle_rate, background, (active_items, background_items, idle_items)


def main():
    runs = sim_runs()
    print("day world        idle h  cap h  rate  bg/s   on screen  background     idle   items/day")
    for d in [0, 1, 2, 3, 4, 5, 7, 10, 14, 21, 28, 42, 56, 70]:
        w, idle, cap, rate, bg, (a, b, i) = day_model(runs, d + 0.5)
        print(f"{d:3d} {w:<12} {idle:6.1f} {cap:6.1f} {rate:5.2f} {bg:4.1f} {a:11,.0f} {b:11,.0f} {i:8,.0f} {a + b + i:11,.0f}")

    print("\n14-day season by the player's sim day at its start: items counted per week and day (median day)")
    print("start  week 1 items  week 2 items  season items  median day items")
    for start in [0, 7, 14, 28, 56]:
        days = []
        for d in range(start, start + 14):
            *_, parts = day_model(runs, d + 0.5)
            days.append(sum(parts))
        med = sorted(days)[7]
        print(f"{start:5d} {sum(days[:7]):13,.0f} {sum(days[7:]):13,.0f} {sum(days):13,.0f} {med:16,.0f}")


if __name__ == "__main__":
    main()
