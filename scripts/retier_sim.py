"""P6 re-tier: whole-game prestige simulation (Physics, Chemistry, Biology, Engineering) and the Re-tier Lab page.

The model lives once, in scripts/retier_engine.js (run here through node, and in the browser by the page):
Physics -> Biology on the prestige_plan.py model, Engineering (the crew world) on the crew sim
(scripts/crew_sim/crew_sim_engine.js), and a greedy, gate-aware planner that picks each run's target and shop levels.

    python scripts/retier_sim.py --report          # scenario S0 (today's game data), one line per run
    python scripts/retier_sim.py --check-plan      # replay prestige_plan.PLAN on entropy only: must match its --report
    python scripts/retier_sim.py --scenarios       # every scenario's headline
    python scripts/retier_sim.py --html            # docs/balance/retier-lab.html (engine + data + scenarios)
    python scripts/retier_sim.py --report --scenario S1

Needs node on PATH and openpyxl (prestige_plan.py imports it).
"""
import json
import os
import re
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, "crew_sim"))
import prestige_plan as pp   # noqa: E402
import wall_gates  # noqa: E402
import crew_sim              # noqa: E402

GAME_DATA = os.path.join(ROOT, "Assets", "Data", "game_data.json")
OUT_HTML = os.path.join(ROOT, "docs", "balance", "retier-lab.html")
TEMPLATE = os.path.join(HERE, "retier_lab_template.html")
ENGINE = os.path.join(HERE, "retier_engine.js")
CREW_ENGINE = os.path.join(HERE, "crew_sim", "crew_sim_engine.js")
WORLD_NAMES = {1: "Physics", 2: "Chemistry", 3: "Biology", 4: "Engineering"}

# crew_sim param <- game_config key: the crew world as the game ships it (crew_sim's own defaults are its plan values).
CREW_GAME = {
    "moneyScale": "crew_money_scale", "seedGrant": "crew_seed_grant", "payday": "crew_payday_seconds",
    "salaryGrowth": "crew_salary_growth", "promoCost": "crew_promo_paydays", "promoEffect": "crew_promo_effect",
    "maxLevel": "crew_max_level", "crewCap": "crew_cap", "workRate": "crew_work_rate",
    "goodsShare": "crew_goods_share", "goodsStartAt": "crew_goods_start_at", "depthBonus": "crew_depth_bonus",
    "orderPremium": "crew_order_premium", "orderSize": "crew_order_size", "orderSpan": "crew_order_span",
    "truckTurnaround": "crew_truck_turnaround", "loadRate": "crew_load_rate", "loadersPerBay": "crew_loaders_per_bay",
    "tSpeed": "crew_haul_speed", "tCapacity": "crew_cart_capacity", "bufferUnits": "crew_buffer_units",
    "wearRate": "crew_wear_rate", "maintainRate": "crew_maintain_rate", "buildWork": "crew_build_work",
    "evPerOperator": "crew_ev_per_operator", "drawEV": "crew_draw_ev", "drawEVElectro": "crew_draw_ev_electro",
    "drawEVAntimatter": "crew_draw_ev_antimatter", "coalUse": "crew_coal_use", "plantSlots": "crew_plant_slots",
    "plantCost": "crew_plant_cost", "slotsPerBuilding": "crew_slots_per_building", "supplyPrice": "crew_supply_price",
    "supplyBatch": "crew_supply_batch", "supplyTrip": "crew_supply_trip", "stageBuildWork": "crew_stage_build_work",
    "outCap": "crew_out_cap", "veinPrice": "crew_vein_price", "prestigeConv": "crew_prestige_conv",
}


def upgrade_tiers():
    src = open(os.path.join(ROOT, "Assets", "Scripts", "Services", "PersistentUpgradeService.cs"), encoding="utf-8").read()
    src = src[src.index("public static readonly UpgradeDef[] All"):]
    out = {}
    for m in re.finditer(r'new UpgradeDef\(\s*"(\w+)"(.*?)\}\s*(?:,[^)]*?)?\)\s*,', src, re.S):
        t = re.search(r"tier:\s*(\d)", m.group(0))
        out[m.group(1)] = int(t.group(1)) if t else 1
    return out


# The engine's planner defaults (retier_engine.js PLANNER), shown as the page's lever bases.
PLANNER_DEFAULTS = {"WallMin": 75, "WallRepeats": 3, "MaxRunH": 30, "MaxRuns": 90, "PaybackDays": 30, "CrewSim": 1}


def opening_stretch(research, g, pos):
    """The runs before Engineering first opens: WOVEN research up to Mammals costs its full price and shop levels
    (afterwards it runs beside Engineering, see prestige_plan.load_curve). Same order and indexes as the main curve."""
    last = pos["bio_mammals"]
    res = {r["id"]: r for r in g["research"]}
    uix = {u: j for j, (u, _, _) in enumerate(pp.UPGRADES)}
    out = []
    for r in research[:last + 1]:
        src = res[r["id"]]
        if r["id"] in wall_gates.WOVEN:
            r = dict(r, cost=float(src["cost_base_currency"]), timer=src["duration_seconds"],
                     needs=[[uix[q["upgrade"]], q["level"]] for q in src.get("required_upgrades") or []])
        out.append(r)
    return {"k": last + 1, "research": out}


def build_data():
    curve, cfg = pp.load_curve()
    inputs = pp.input_rows(cfg)
    I = {it[0]: it[2] for it in inputs if it[1] is not None}
    g = json.load(open(GAME_DATA, encoding="utf-8"))
    res = {r["id"]: r for r in g["research"]}
    gates = pp.load_gates()
    uix = {u: j for j, (u, _, _) in enumerate(pp.UPGRADES)}
    tiers = upgrade_tiers()
    research = []
    for k, (rid, block, cost, rate, timer, mem, opening, world, gated) in enumerate(curve):
        r = res[rid]
        wr, wopen = pp.WORLD_RATES.get(rid, ([0.0] * 6, 0))
        research.append({"n": k + 1, "id": rid, "name": r.get("display_name") or rid, "block": block, "cost": cost,
                         "baseCost": float(r.get("cost_base_currency") or 0),
                         "rate": rate, "timer": timer, "open": opening, "world": world, "gated": gated,
                         "rworld": pp.WORLD_CODE.get(r.get("world") or "world_physics", 1),
                         "wr": wr, "wopen": wopen, "late": pp.late_node(rid), "speedup": round(pp.speedup(rid), 6),
                         "needs": [[uix[u], lv] for u, lv in gates.get(rid, [])]})
    ids = [r["id"] for r in research]
    pos = {rid: k for k, rid in enumerate(ids)}

    def first_world(w):
        return next((k for k, r in enumerate(research) if r["rworld"] == w), None)

    # Shop tiers (ShopTiers.cs): reached-count thresholds. 2 = Oxygen's research visible, 3 = Chemistry unlocked,
    # 4 = Biology unlocked, 5 = Engineering unlocked.
    # Shop tiers as ShopTiers.Derived opens them: 2 when Oxygen's research is visible (its prerequisites done), 3 once
    # Chemistry's first research is done (the world is open), 4 once Biology's is, 5 once Mammals are delivered and Engineering opens.
    tier_at = {2: pos["cno_cycle"], 3: first_world(2) + 1, 4: first_world(3) + 1,
               5: pos["bio_mammals"] + 1}
    crew_d = crew_sim.load_data()
    crew_game = {k: g["game_config"][v] for k, v in CREW_GAME.items() if v in g["game_config"]}
    assert ids[-1] == "dyson_engineering", ids[-1]
    return {
        "generated": pp.datetime.date.today().isoformat(),
        "research": research,
        "opening": opening_stretch(research, g, pos),
        "upgrades": [{"id": u, "short": pp.SHORT[u], "label": label, "costs": costs, "tier": tiers.get(u, 1)}
                     for u, label, costs in pp.UPGRADES],
        "shopStep": pp.SHOP_STEP,
        "inputs": I,
        "inputRows": [{"label": it[0]} if it[1] is None else
                      {"key": it[0], "label": it[1], "value": it[2], "unit": it[3], "note": it[4]} for it in inputs],
        "stageGates": [list(x) for x in pp.load_stage_gates(curve)],
        "tierAt": tier_at,
        "worldFirst": {w: first_world(w) for w in (1, 2, 3, 4)},
        "entryIdx": pos["ore_prospecting"],
        "megaOnLast": True,
        "blocks": sorted({r["block"] for r in research}, key=lambda b: min(r["n"] for r in research if r["block"] == b)),
        "handPlan": [{"target": t, "levels": list(lv[:-1])} for t, *lv in pp.PLAN],
        "crew": {"data": crew_d, "defaults": crew_sim.DEFAULTS, "game": crew_game, "gameKeys": CREW_GAME,
                 "params": [{"key": p[0], "label": p[1], "value": p[2], "min": p[3], "max": p[4], "step": p[5],
                             "unit": p[6], "group": p[7], "source": p[8]} for p in crew_sim.PARAMS]},
        "phases": [{"id": p["id"], "world": p["world"], "name": p["name"], "start": p["start"], "end": p["end"]}
                   for p in _phases() if p["start"] is not None],
    }


def _phases():
    import item_timeline
    return item_timeline.PHASES


# ── Scenarios ────────────────────────────────────────────────────────────────────────────────────────────────
# Levers: I (prestige_plan inputs), worldCost {1..4}, blockCost {block}, nodeCost {research id}, crew {crew_sim
# params}, planner {WallMin, WallRepeats, MaxRunH, MaxRuns, PaybackDays, CrewSim}.
# Fitted 2026-12-11 with fit_gaps() and a gate-depth grid (--fit reproduces S1 and S3's node prices from their gates).
GAP_FIX = {"deuterium_extraction": 0.756, "fusion_ii": 0.328, "mid_elements": 0.261, "spallation_11": 0.647,
           "spallation_10": 0.528, "spallation_9": 0.595, "fatty_acids": 0.654, "iron_convergence": 0.794,
           "decay_branches": 0.748, "fusion_iii": 0.817}
# Round 2 applied S3 (below) to game_data.json through wall_gates.py on 2026-12-11, so "today" is now S3. The other
# rows are what-ifs on top of it; the result before round 2 is kept in BEFORE_FILE for the comparison row.
# S3 as fitted (on release/0.6 257d0b7d): nodeCost GAP_FIX + energy_currency 0.7132, biology_lab 0.6963; gateX
# Chemistry 0.5, Biology 1.5, Engineering 1.4 (the earlier fits S1 "gap fix" and S2 "deeper late gates" are in git).
SCENARIOS = {
    "S0": {"name": "Round 2 (in game)", "levers": {},
           "note": "game_data.json after round 2: the 12 research that set a run's longest grind repriced toward 50 min, "
                   "and wall-gate depth moved from Chemistry (0.5x) to Biology (1.5x) and Engineering (1.4x). "
                   "Every grind is under 60 min and the first clear lands near day 83."},
    "A1": {"name": "Casual player", "levers": {"I": {"Sessions": 3, "ActiveMin": 30}},
           "note": "Three sessions and 30 active minutes a day instead of five and 45: how long the same game takes a "
                   "lighter player."},
    "A2": {"name": "Deeper Engineering", "levers": {"gateX": {"4": 1.25}},
           "note": "Engineering's gates asking 1.25x today's levels (Precision 9 for Dyson Engineering): grinds stay short, "
                   "but the game no longer clears within the planner's 90 runs. Today's depth is near the edge."},
}
RECOMMENDED = "S0"
BEFORE_FILE = os.path.join(ROOT, "docs", "balance", "retier-lab-before.json")
VERDICT = [
    "Before round 2 (release/0.6 257d0b7d) the game cleared around day 62 and 13 runs had a single research grind over "
    "60 min (Silicon's mid_elements the worst, 112 min). The crew world was the short part (21 days against 33).",
    "Raising research cost to stretch the game always breaks the 60 min grind target (costs x2 gave 71 runs over it). "
    "Gate depth (shop levels a wall asks for) adds days through repeat runs instead and keeps every grind short.",
    "Applied (S3 of the fit): the 12 research the gap fit lists repriced, kept at or above their prerequisites, and gate "
    "depth moved from Chemistry to Biology and Engineering. Biology arrives earlier than the item timeline (day ~17 "
    "against 30); its share of the game is longer.",
    "The run plan this page shows is the plan the dev console uses: prestige_plan.py reads it from "
    "scripts/prestige_plan_runs.json, so 'prestige snapshot <n>' and 'block fresh' buy these runs' shop levels.",
    "Crew sim finding: at some exact shop-level mixes its chain planner never makes the 2 Plasma Containment Rings "
    "Structures needs and the run idles; the lab re-runs those without research goods and flags them. Worth fixing in crew_sim.",
    "Sensitivity: the first-clear day moves most with the prestige currency scale, Engineering gate depth and Physics "
    "research cost (which also breaks the grind target when raised). Gate depth rounds up to whole shop levels, so "
    "small changes can move the day either way.",
    "The simulated player is greedy and well informed (it buys idle upgrades early). A casual player is slower; the "
    "Casual player row and the Player levers show how much.",
]
SENS_FILE = os.path.join(ROOT, "docs", "balance", "retier-lab-sensitivity.json")
SENS_LEVERS = [("Sessions a day", ["I", "Sessions"]), ("Active minutes a day", ["I", "ActiveMin"]),
               ("Prestige currency scale", ["I", "PScale"]), ("Physics cost", ["worldCost", "1"]),
               ("Chemistry cost", ["worldCost", "2"]), ("Biology cost", ["worldCost", "3"]),
               ("Engineering cost", ["worldCost", "4"]), ("Biology gate depth", ["gateX", "3"]),
               ("Engineering gate depth", ["gateX", "4"]), ("Crew work rate", ["crew", "workRate"])]


def sensitivity(data, sid=RECOMMENDED, delta=0.25):
    """Each lever -25% / +25% on a scenario: first-clear day and runs over the gap target."""
    base = SCENARIOS[sid]["levers"]
    jobs, keys = [], []
    for label, path in SENS_LEVERS:
        cur = base
        for k in path:
            cur = cur.get(k) if isinstance(cur, dict) else None
        if cur is None:
            cur = data["inputs"][path[1]] if path[0] == "I" else (
                data["crew"]["game"].get(path[1], data["crew"]["defaults"].get(path[1])) if path[0] == "crew" else 1)
        for sgn in (-1, 1):
            L = json.loads(json.dumps(base))
            o = L
            for k in path[:-1]:
                o = o.setdefault(k, {})
            v = cur * (1 + sgn * delta)
            o[path[-1]] = round(v) if path[1] == "Sessions" else v
            jobs.append({"levers": L})
            keys.append((label, sgn))
    res = run_jobs(data, jobs)
    rows = {}
    for (label, sgn), r in zip(keys, res):
        h = r["headline"]
        rows.setdefault(label, {"lever": label})["lo" if sgn < 0 else "hi"] = {
            "days": h["days"], "cleared": h["cleared"], "over": h["over_gap"], "worst": h["worst_gap"]}
    out = {"scenario": sid, "delta": delta, "rows": list(rows.values())}
    with open(SENS_FILE, "w", encoding="utf-8", newline="\n") as f:
        json.dump(out, f, indent=1)
    return out


def fit_gaps(data, base, aim=50, rounds=8, verbose=True):
    """Reprice the research that sets a run's longest gap past GapTarget toward `aim` minutes (cost x aim / gap),
    re-planning each round; the wall_gates.REPRICE method, automated. Returns the nodeCost dict."""
    ids = {r["id"] for r in data["research"]}
    nc = dict(base.get("nodeCost", {}))
    for i in range(rounds):
        r = run_jobs(data, [{"levers": dict(base, nodeCost=nc)}])[0]
        if verbose:
            print_headline(r, f"  fit round {i}: ")
        bad = {}
        for x in r["runs"]:
            if x["gap_min"] > data["inputs"]["GapTarget"] and x["gap_node"] in ids:
                bad[x["gap_node"]] = max(bad.get(x["gap_node"], 0), x["gap_min"])
        if not bad:
            break
        for n, g in bad.items():
            nc[n] = round(nc.get(n, 1) * aim / g, 4)
    return nc


def run_jobs(data, jobs):
    with tempfile.TemporaryDirectory() as tmp:
        dp, jp = os.path.join(tmp, "data.json"), os.path.join(tmp, "jobs.json")
        json.dump(data, open(dp, "w", encoding="utf-8"))
        json.dump(jobs, open(jp, "w", encoding="utf-8"))
        out = subprocess.run(["node", os.path.join(HERE, "retier_run.js"), dp, jp], capture_output=True, text=True,
                             encoding="utf-8")
        if out.returncode:
            sys.exit(out.stderr)
        return json.loads(out.stdout)


def print_runs(res, data):
    up = data["upgrades"]
    print(f"{'run':>3} {'world':<11} {'prestige after':<24} {'act h':>6} {'gap m':>6} {'longest grind':<22} "
          f"{'pc +':>5} {'bank':>6} {'days':>5} {'cum d':>6} {'stop':<6} bought")
    for r in res["runs"]:
        b = {}
        for u in r["bought"]:
            b[up[u]["short"]] = b.get(up[u]["short"], 0) + 1
        crew = f" crew {r['crew']['h']:.1f}h{' STALL' if r['crew']['stall'] else ''}" if r["crew"] else ""
        print(f"{r['run']:>3} {WORLD_NAMES.get(r['world'], '?'):<11} {r['target']:<24} {r['active_h']:>6.1f} "
              f"{r['gap_min']:>6.0f} {r['gap_node']:<22} {r['stars']:>5} {r['bank']:>6.0f} {r['days']:>5.1f} "
              f"{r['cum_days']:>6.1f} {r['stop']:<6} {', '.join(f'{k}+{v}' for k, v in b.items())}{crew}")
    print_headline(res)


def print_headline(res, name=""):
    h = res["headline"]
    ent = ", ".join(f"{WORLD_NAMES[int(w)]} d{d:.1f}" for w, d in sorted(h["world_entry_day"].items()))
    print(f"{name}{h['runs']} runs, {h['active_h']:.0f} active h, {'cleared' if h['cleared'] else 'NOT cleared'} "
          f"day {h['days']:.1f}; gaps over target {h['over_gap']}, worst {h['worst_gap']:.0f} min "
          f"({h['worst_gap_node']}, run {h['worst_gap_run']}); crew stalls {h['stalls']} (goods retries {h.get('goods_retries', 0)}); entry {ent}")


def check_plan(data):
    """Replay prestige_plan.PLAN on the entropy model (no crew sim) and compare with prestige_plan.simulate()."""
    curve, cfg = pp.load_curve()
    ref = pp.simulate(curve, pp.input_rows(cfg), model_only=True)
    res = run_jobs(data, [{"levers": {}, "opts": {"useCrew": False, "fixedPlan": data["handPlan"]}}])[0]
    worst = 0.0
    for a, b in zip(ref, res["runs"]):
        for key in ("active_h", "gap_min", "stars", "days_ads"):
            x, y = a[key], b["days" if key == "days_ads" else key]
            d = abs(x - y) / max(abs(x), 1e-9)
            worst = max(worst, d)
            if d > 1e-6:
                print(f"run {a['run']} {key}: prestige_plan {x:.6g} vs engine {y:.6g}")
    print(f"plan replay: {len(ref)} runs, worst relative difference {worst:.2e}")
    return worst < 1e-6


def main():
    data = build_data()
    pick = sys.argv[sys.argv.index("--scenario") + 1] if "--scenario" in sys.argv else "S0"
    if "--check-plan" in sys.argv:
        sys.exit(0 if check_plan(data) else 1)
    if "--write-plan" in sys.argv:
        write_plan(data)
        return
    if "--fit" in sys.argv:
        for sid in ("S1", "S3"):
            base = {k: v for k, v in SCENARIOS[sid]["levers"].items() if k != "nodeCost"}
            print(sid, json.dumps(fit_gaps(data, base)))
        return
    if "--sens" in sys.argv:
        for row in sensitivity(data)["rows"]:
            print(f"{row['lever']:<26} -25%: day {row['lo']['days']:6.1f} over {row['lo']['over']:>2}   "
                  f"+25%: day {row['hi']['days']:6.1f} over {row['hi']['over']:>2}")
        return
    if "--scenarios" in sys.argv:
        res = run_jobs(data, [{"levers": s["levers"]} for s in SCENARIOS.values()])
        for (sid, s), r in zip(SCENARIOS.items(), res):
            print_headline(r, f"{sid} {s['name']}: ")
        return
    if "--report" in sys.argv:
        print_runs(run_jobs(data, [{"levers": SCENARIOS[pick]["levers"]}])[0], data)
    if "--html" in sys.argv:
        write_html(data)


def write_plan(data):
    """Scenario S0 (today's game data) as prestige_plan.py's PLAN: PLAN_FILE, read by prestige_plan.py and through it
    the dev console's prestige snapshots, block fresh and the Prestige Test Plan."""
    res = run_jobs(data, [{"levels": None, "levers": {}}])[0]
    up = [u["id"] for u in data["upgrades"]]
    runs = [{"run": r["run"], "target": r["target"], "levels": r["levels"], "world": WORLD_NAMES[r["world"]],
             "active_h": round(r["active_h"], 4), "days": round(r["days"], 4), "stars": r["stars"],
             "gap_min": round(r["gap_min"], 2), "gap_node": r["gap_node"], "stop": r["stop"],
             "crew_h": round(r["crew"]["h"], 4) if r["crew"] else None} for r in res["runs"]]
    doc = {"generated_by": "scripts/retier_sim.py --write-plan", "upgrades": up, "headline": res["headline"],
           "runs": runs}
    with open(pp.PLAN_FILE, "w", encoding="utf-8", newline="\n") as f:
        f.write(json.dumps(doc, indent=1, ensure_ascii=False))
    print_headline(res, "plan written: ")
    print(pp.PLAN_FILE)


def write_html(data):
    res = run_jobs(data, [{"levers": s["levers"]} for s in SCENARIOS.values()])
    scen = [{"id": sid, "name": s["name"], "note": s["note"], "levers": s["levers"], "result": r}
            for (sid, s), r in zip(SCENARIOS.items(), res)]
    if os.path.exists(BEFORE_FILE):     # stored result: shown as is (moving a lever re-runs on today's data)
        b = json.load(open(BEFORE_FILE, encoding="utf-8"))
        scen.append({"id": "B0", "name": "Before round 2", "levers": {}, "result": b["result"],
                     "note": "The game as it was before round 2 (" + b["name"].split("(")[-1].rstrip(")") + "), stored: "
                             "moving a lever re-runs on today's game data, not this."})
    sens = json.load(open(SENS_FILE, encoding="utf-8")) if os.path.exists(SENS_FILE) else None
    page = dict(data, scenarios=scen, recommended=RECOMMENDED, verdict=VERDICT, sensitivity=sens,
                planner=PLANNER_DEFAULTS)
    html = open(TEMPLATE, encoding="utf-8").read()
    html = html.replace("/*CREW_ENGINE*/", open(CREW_ENGINE, encoding="utf-8").read())
    html = html.replace("/*ENGINE*/", open(ENGINE, encoding="utf-8").read())
    html = html.replace("/*DATA*/null", json.dumps(page, separators=(",", ":"), ensure_ascii=False))
    os.makedirs(os.path.dirname(OUT_HTML), exist_ok=True)
    with open(OUT_HTML, "w", encoding="utf-8", newline="\n") as f:
        f.write(html)
    print(OUT_HTML)


if __name__ == "__main__":
    main()
