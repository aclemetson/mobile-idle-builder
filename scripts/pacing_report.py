#!/usr/bin/env python3
"""Pacing report (#767): turns a SQL Data Explorer export of the pacing events into an interactive page.

UGS Analytics has no free automated export, so the pull is one manual step: run docs/analytics/pacing.sql in
Unity Dashboard > Analytics > SQL Data Explorer, export the results as CSV and save it under local/analytics/.
Then:

    python scripts/pacing_report.py                      # newest CSV in local/analytics/
    python scripts/pacing_report.py path/to/export.csv   # a given file
    python scripts/pacing_report.py --out report.html

It writes local/analytics/pacing-report.html (git ignores local/: player data never reaches the repo). The page
needs no server or network: open it from disk. It shows, per run number, how long runs take; for each wall, how
many players reach it, on which run, and how long they stay before prestiging; when worlds open; when each
research lands in a run and the long gaps between research; and a timeline of every player's runs. Toggles drop
dev-console players (presets and time skips are not real play) and partial runs (a run already under way when
the data starts, whose clock may count only one session).

Event semantics: docs/agents/analytics.md (Events table, "Run clock").
"""
import argparse
import ast
import csv
import datetime
import glob
import json
import os
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DATA_DIR = os.path.join(ROOT, "local", "analytics")
OUT = os.path.join(DATA_DIR, "pacing-report.html")
TEMPLATE = os.path.join(ROOT, "scripts", "pacing_report_template.html")
GAME_DATA = os.path.join(ROOT, "Assets", "Data", "game_data.json")
# The run plan prestige_plan.py loads (written by retier_sim.py --write-plan since P6 round 2).
PRESTIGE_PLAN = os.path.join(ROOT, "scripts", "prestige_plan_runs.json")

EVENTS = ("research_completed", "tier_reached", "wall_reached", "world_unlocked", "prestige_completed")


# ── Parsing (pure, unit-tested in scripts/test_pacing_report.py) ───────────────────────────────────────────────

def lower_keys(row):
    """Column lookup that ignores case (Snowflake upper-cases unquoted aliases) and stray spaces."""
    return {(k or "").strip().lower(): v for k, v in row.items()}


def parse_time(value):
    """Epoch seconds (UTC) from a SQL Data Explorer timestamp: ISO 8601 with T or a space, optional fraction,
    optional Z / offset / ' UTC'. Naive times are UTC. None if unreadable."""
    if value is None:
        return None
    s = str(value).strip()
    if not s:
        return None
    if s.upper().endswith(" UTC"):
        s = s[:-4]
    if s.endswith("Z") or s.endswith("z"):
        s = s[:-1] + "+00:00"
    s = s.replace(" ", "T", 1)
    # Python before 3.11 accepts only 0, 3 or 6 fraction digits; trim nanoseconds to microseconds.
    if "." in s:
        head, rest = s.split(".", 1)
        digits = ""
        while rest and rest[0].isdigit():
            digits, rest = digits + rest[0], rest[1:]
        s = head + "." + (digits + "000000")[:6] + rest
    try:
        t = datetime.datetime.fromisoformat(s)
    except ValueError:
        return None
    if t.tzinfo is None:
        t = t.replace(tzinfo=datetime.timezone.utc)
    return t.timestamp()


def to_int(value):
    if value is None or str(value).strip() == "":
        return None
    try:
        return int(float(value))
    except ValueError:
        return None


def to_float(value):
    if value is None or str(value).strip() == "":
        return None
    try:
        return float(value)
    except ValueError:
        return None


def to_bool(value):
    return str(value).strip().lower() in ("true", "1", "yes", "t")


def read_events(rows):
    """Rows of the pacing.sql export (dicts) -> event dicts, unknown event names and rows with no player dropped."""
    events = []
    for raw in rows:
        r = lower_keys(raw)
        name = (r.get("event_name") or "").strip()
        player = (r.get("player_id") or "").strip()
        t = parse_time(r.get("event_timestamp"))
        if name not in EVENTS or not player or t is None:
            continue
        events.append({
            "t": t,
            "name": name,
            "player": player,
            "phase": (r.get("phase") or "").strip(),
            "version": (r.get("client_version") or "").strip(),
            "env": (r.get("environment") or "").strip(),
            "run": to_int(r.get("run_count")),
            "run_sec": to_int(r.get("run_sec")),
            "total_sec": to_int(r.get("total_sec")),
            "id": (r.get("research_id") or "").strip(),
            "world": (r.get("world_id") or "").strip(),
            "tier": to_int(r.get("tier")),
            "networth": to_float(r.get("networth")),
            "earned": to_int(r.get("prestige_earned")),
            "dev": to_bool(r.get("dev_console")),
        })
    return events


def build_players(events):
    """Groups events into players and their runs.

    run_count is the 1-based run number on every event (prestige_completed sends the run it ends), so events join
    to their run. A run is `partial` when it is the first run seen for the player but not run 1: the data started
    mid-run, and a run that began before #767 counts only its last session. Rows without a run number (research and
    tier events from builds before #767) are dropped.
    """
    by_player = {}
    for e in sorted(events, key=lambda e: (e["player"], e["t"])):
        by_player.setdefault(e["player"], []).append(e)

    players = []
    for pid, evs in by_player.items():
        runs = {}
        for e in evs:
            if e["run"] is None or e["run"] < 1:
                continue
            run = runs.setdefault(e["run"], {
                "n": e["run"], "start": e["t"], "end": None, "phase": e["phase"], "version": e["version"],
                "research": [], "tiers": [], "walls": [], "worlds": [], "prestige": None, "lastSec": 0,
            })
            run["start"] = min(run["start"], e["t"])
            sec = e["run_sec"] if e["run_sec"] is not None else 0
            run["lastSec"] = max(run["lastSec"], sec)
            if e["name"] == "research_completed":
                run["research"].append([sec, e["id"], e["t"]])
            elif e["name"] == "tier_reached":
                run["tiers"].append([sec, e["tier"], e["t"]])
            elif e["name"] == "wall_reached":
                run["walls"].append({"id": e["id"], "sec": sec, "t": e["t"], "networth": e["networth"]})
            elif e["name"] == "world_unlocked":
                run["worlds"].append([sec, e["world"], e["t"], e["total_sec"]])
            elif e["name"] == "prestige_completed":
                run["prestige"] = {"sec": sec, "t": e["t"], "networth": e["networth"], "earned": e["earned"]}
                run["end"] = e["t"]
        if not runs:
            continue
        ordered = [runs[n] for n in sorted(runs)]
        for i, run in enumerate(ordered):
            run["partial"] = i == 0 and run["n"] > 1
            p = run["prestige"]
            for w in run["walls"]:
                w["atWall"] = max(0, p["sec"] - w["sec"]) if p else None     # play seconds at the wall
                w["atWallCal"] = max(0, p["t"] - w["t"]) if p else None      # calendar seconds (idle time too)
        players.append({
            "id": pid,
            "dev": any(e["dev"] for e in evs),
            "phases": sorted({e["phase"] for e in evs if e["phase"]}),
            "versions": sorted({e["version"] for e in evs if e["version"]}),
            "last": max(e["t"] for e in evs),
            "runs": ordered,
        })
    players.sort(key=lambda p: -p["last"])
    return players


def plan_targets(source):
    """Target research per run of the plan (run 1 first), from prestige_plan_runs.json or, for older plans, from a
    PLAN list in prestige_plan.py's source (read without importing the script)."""
    try:
        return [r["target"] for r in json.loads(source)["runs"]]
    except (ValueError, KeyError, TypeError):
        pass
    tree = ast.parse(source)
    for node in tree.body:
        if isinstance(node, ast.Assign) and any(getattr(t, "id", None) == "PLAN" for t in node.targets):
            return [row[0] for row in ast.literal_eval(node.value)]
    return []


def game_names(data):
    """Display names for research and worlds, research order, and the wall research ids (shop-gated)."""
    research = data.get("research", [])
    return {
        "research": {r["id"]: r.get("display_name") or r["id"] for r in research},
        "order": [r["id"] for r in research],
        "walls": [r["id"] for r in research if r.get("required_upgrades")],
        "worlds": {w["id"]: w.get("display_name") or w["id"] for w in data.get("worlds", [])},
    }


def newest_csv(folder):
    files = glob.glob(os.path.join(folder, "*.csv"))
    return max(files, key=os.path.getmtime) if files else None


# ── Main ───────────────────────────────────────────────────────────────────────────────────────────────────────

def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    ap.add_argument("csv", nargs="?", help="SQL Data Explorer export (default: newest CSV in local/analytics/)")
    ap.add_argument("--out", default=OUT, help="HTML to write (default: local/analytics/pacing-report.html)")
    args = ap.parse_args(argv)

    path = args.csv or newest_csv(DATA_DIR)
    if not path or not os.path.exists(path):
        sys.exit(f"No CSV found. Export docs/analytics/pacing.sql from SQL Data Explorer into {DATA_DIR}")

    with open(path, encoding="utf-8-sig", newline="") as f:
        events = read_events(csv.DictReader(f))
    players = build_players(events)
    with open(GAME_DATA, encoding="utf-8") as f:
        names = game_names(json.load(f))
    with open(PRESTIGE_PLAN, encoding="utf-8") as f:
        plan = plan_targets(f.read())

    page = {
        "generated": datetime.datetime.now().strftime("%Y-%m-%d %H:%M"),
        "source": os.path.basename(path),
        "eventCount": len(events),
        "envs": sorted({e["env"] for e in events if e["env"]}),
        "names": names,
        "plan": plan,
        "players": players,
    }
    with open(TEMPLATE, encoding="utf-8") as f:
        html = f.read().replace("/*DATA*/null", json.dumps(page, ensure_ascii=False, separators=(",", ":")))
    os.makedirs(os.path.dirname(os.path.abspath(args.out)), exist_ok=True)
    with open(args.out, "w", encoding="utf-8", newline="\n") as f:
        f.write(html)
    runs = sum(len(p["runs"]) for p in players)
    print(f"{len(events)} events, {len(players)} players, {runs} runs -> {args.out}")


if __name__ == "__main__":
    main()
