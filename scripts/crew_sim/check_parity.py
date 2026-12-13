"""Run the Python model and the JS engine (crew_sim_engine.js, via node) on the same parameter sets and compare.

    python scripts/crew_sim/check_parity.py
"""
import json
import os
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import crew_sim as cs  # noqa: E402

doc = json.load(open(os.path.join(HERE, "baseline.json"), encoding="utf-8"))
D, today = doc["data"], doc["today"]
VARIANTS = [
    {},
    {"reservePaydays": 0, "seedGrant": 500},
    {"sal_miner": 30, "sal_transporter": 20, "salaryGrowth": 1.5},
    {"researchCostScale": 3, "researchTimerScale": 0.3},
    {"tSpeed": 0.6, "tCapacity": 1, "wearRate": 40, "maintainRate": 1},
    {"orderSize": 40, "truckTurnaround": 200, "orderPremium": 0.2, "promoCost": 30, "promoEffect": 0.25},
    {"coalUse": 1.5, "evPerOperator": 100, "payday": 120, "growthPerRecipe": 0},
    {"planner": 0, "crewCap": 0, "goodsShare": 0},
    {"planner": 0, "crewCap": 150},
    {"crewCap": 60, "goodsShare": 0.5, "depthBonus": 0},
    {"workRate": 1, "tCapacity": 4, "goodsStartAt": 0.6},
    # Engineering and the megastructure (C11a): supply truck, stage work, output cap, assembly costs and draws
    {"supplyBatch": 3, "supplyTrip": 600, "stageBuildWork": 7200, "outCap": 5, "sphereShare": 0.7},
    {"cost_assembly_line": 90000, "cost_antimatter_lab": 200000, "drawEVAntimatter": 1500, "supplyPrice": 3},
]
cases = []
for target in today:
    for v in VARIANTS:
        P = dict(cs.DEFAULTS, workMult=today[target]["workMult"])
        P.update(v)
        cases.append({"P": P, "target": target, "variant": v})
with tempfile.NamedTemporaryFile("w", suffix=".json", delete=False) as f:
    json.dump(cases, f)
    tmp = f.name
js = json.loads(subprocess.run(["node", os.path.join(HERE, "check_parity.js"), tmp], capture_output=True, text=True,
                               check=True).stdout)
os.unlink(tmp)
worst = 0.0
for c, j in zip(cases, js):
    p = cs.simulate(c["P"], D, dict(today[c["target"]], target=c["target"]), series=False)
    def pct(a, b):
        return abs(a - b) / a * 100 if a and b else (0.0 if a == b else 100.0)
    a, b = p["prestige_h"], j["prestige_h"]
    diff = pct(a, b)
    # the megastructure run: every stage's time, and the stars, must match too
    diff = max(diff, pct(p["mega_h"], j["mega_h"]), pct(p["stars"], j["stars"]) if p["stars"] else 0.0,
               *[pct(x, y) for x, y in zip(p["stage_h"], j["stage_h"])])
    worst = max(worst, diff)
    print(f"{c['target']:<16} {json.dumps(c['variant']):<90} py {a if a is None else round(a, 4)!s:>8} "
          f"js {b if b is None else round(b, 4)!s:>8}  diff {diff:.3f}%  crew {p['crew_total']}/{j['crew_total']}  "
          f"strikes {p['strike_paydays']}/{j['strike_paydays']}  sphere {p['mega_h'] if p['mega_h'] is None else round(p['mega_h'], 3)}"
          f"/{j['mega_h'] if j['mega_h'] is None else round(j['mega_h'], 3)}")
print(f"worst difference in time to prestige: {worst:.3f}%")
sys.exit(0 if worst <= 3 else 1)
