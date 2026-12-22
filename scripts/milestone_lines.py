"""Milestone lines (g20, 2026-12-22): Progression achievements in 5 stages, written into Assets/Data/achievements.json.

Each line is "make N of an item", counted over the whole game (all runs, prestiges and ascensions). Stage 1 lands on
a day the content runway (scripts/content_runway.py) shows with no new research; each later stage needs STAGE_X times
stage 1, so it takes clearly longer. Only active production counts (ProductionAchievementBridge and manual crafts),
so stage 1 = recipe rate x 90 active minutes a day x days since unlock, rounded: a model guess, retune from beta data.

    python scripts/milestone_lines.py            # rewrite the lines in achievements.json + Spanish, print the table
    python scripts/milestone_lines.py --check    # fail if achievements.json differs from LINES

After a change: run it, then Unity MobileIdleBuilder > Import Achievements, and redeploy Cloud Code (the server pays
from the embedded achievements.json; the release workflow does it).
"""
import json
import os
import re
import subprocess
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PATH = os.path.join(ROOT, "Assets", "Data", "achievements.json")

STAGE_X = [1, 8, 50, 300, 2000]               # amount of each stage, times stage 1
REWARD_X = [1, 1.2, 1.6, 2, 3]                # crystals of each stage, times stage 1 (rounded to 5)

# key, item id, stage-1 amount, target day, stage-1 crystals, name, English verb + plural, Spanish name, Spanish verb + plural
LINES = [
    ("plasma", "plasma", 1000, 3, 25, "Fourth State", "Make {n} Plasma.", "Cuarto estado", "Fabrica {n} de Plasma."),
    ("water", "water", 1500, 7, 25, "Water Works", "Make {n} Water.", "Obras hidráulicas", "Fabrica {n} de Agua."),
    ("glucose", "glucose", 200, 10, 25, "Sugar Rush", "Make {n} Glucose.", "Subidón de azúcar", "Fabrica {n} de Glucosa."),
    ("gold", "gold", 500, 12, 25, "Alchemist", "Make {n} Gold.", "Alquimista", "Fabrica {n} de Oro."),
    ("atp", "atp", 25, 15, 25, "Charged Up", "Make {n} ATP.", "Con energía", "Fabrica {n} de ATP."),
    ("bacteria", "prokaryotic_cell", 30, 17, 25, "Petri Dish", "Grow {n} Bacteria.", "Placa de Petri", "Cultiva {n} Bacterias."),
    ("complex_cell", "eukaryotic_cell", 25, 19, 25, "Inner Workings", "Grow {n} Complex Cells.", "Maquinaria interna", "Cultiva {n} Células complejas."),
    ("mitochondria", "mitochondria", 150, 21, 35, "Powerhouse", "Make {n} Mitochondria.", "Central energética", "Fabrica {n} Mitocondrias."),
    ("slaked_lime", "slaked_lime", 300, 23, 35, "Lime Light", "Make {n} Slaked Lime.", "Cal y canto", "Fabrica {n} de Cal apagada."),
    ("tissue", "tissue", 10, 23, 35, "Fabric of Life", "Grow {n} Tissue.", "El tejido de la vida", "Cultiva {n} de Tejido."),
    ("worm", "organism", 10, 25, 35, "Wriggle Room", "Raise {n} Worms.", "Lombricultura", "Cría {n} Gusanos."),
    ("fish", "fish", 20, 26, 35, "School's In", "Raise {n} Fish.", "Banco de peces", "Cría {n} Peces."),
    ("organ", "organ", 50, 28, 35, "Inside Story", "Grow {n} Organs.", "Por dentro", "Cultiva {n} Órganos."),
    ("amphibian", "amphibian", 10, 28, 35, "Two Lives", "Raise {n} Amphibians.", "Dos vidas", "Cría {n} Anfibios."),
    ("mammal", "mammal", 10, 30, 35, "Warm Blooded", "Raise {n} Mammals.", "Sangre caliente", "Cría {n} Mamíferos."),
    ("steel", "steel", 50, 32, 35, "Forged", "Make {n} Steel.", "Forjado", "Fabrica {n} de Acero."),
    ("copper_wire", "copper_wire", 50, 32, 35, "Live Wire", "Make {n} Copper Wire.", "Cable vivo", "Fabrica {n} de Hilo de cobre."),
]


def nice(x):
    """Round to 2 significant figures (25, 200, 1,200, 7,500 ...)."""
    if x < 100:
        return int(round(x))
    p = 10 ** (len(str(int(x))) - 2)
    return int(round(x / p) * p)


def stages():
    for key, item, amount, day, crystals, name, desc, es_name, es_desc in LINES:
        for s, (ax, rx) in enumerate(zip(STAGE_X, REWARD_X), start=1):
            n = nice(amount * ax)
            yield {"id": f"prog_line_{key}_{s}", "displayName": name, "description": desc.format(n=f"{n:,}"),
                   "category": "Progression", "triggerType": "CraftItem", "triggerTargetId": item,
                   "triggerQuantity": n, "paidCurrencyReward": int(5 * round(crystals * rx / 5)), "isHidden": False,
                   "line": key, "stage": s,
                   "_es": (es_name, es_desc.format(n=f"{n:,}".replace(",", ".")))}


def entry(a):
    keys = ["id", "displayName", "description", "category", "triggerType", "triggerTargetId", "triggerQuantity",
            "paidCurrencyReward", "isHidden", "line", "stage"]
    return "    {\n" + ",\n".join(f'      {json.dumps(k) + ":":<22}{json.dumps(a[k], ensure_ascii=False)}' for k in keys) + "\n    }"


def main():
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    raw = open(PATH, encoding="utf-8", newline="").read()
    crlf = "\r\n" in raw
    text = raw.replace("\r\n", "\n")
    items = {i["id"] for i in json.load(open(os.path.join(ROOT, "Assets", "Data", "game_data.json"), encoding="utf-8"))["items"]}
    rows = list(stages())
    missing = sorted({a["triggerTargetId"] for a in rows} - items)
    if missing:
        sys.exit(f"unknown items: {missing}")
    # Drop every line entry (and the 2026-12-22 single side goals they replace), then append the lines in order.
    blocks = re.split(r"(?=\n    \{\n)", text[text.index("[") + 1:text.rindex("]")])
    kept = [b for b in blocks if b.strip() and not re.search(r'"id":\s*"prog_(line|side)_', b)]
    body = ",".join(b.rstrip().rstrip(",") for b in kept).rstrip(",")
    new = text[:text.index("[") + 1] + body + ",\n" + ",\n".join(entry(a) for a in rows) + "\n  " + text[text.rindex("]"):]
    json.loads(new)
    if "--check" in sys.argv:
        if new != text:
            sys.exit("achievements.json differs from scripts/milestone_lines.py: run it")
        print("milestone lines: ok")
        return
    open(PATH, "w", encoding="utf-8", newline="").write(new.replace("\n", "\r\n") if crlf else new)
    es = {}
    for a in rows:
        es[f"achievement.{a['id']}.name"], es[f"achievement.{a['id']}.desc"] = a["_es"]
    tmp = os.path.join(ROOT, "Temp", "milestone_lines_es.json")
    os.makedirs(os.path.dirname(tmp), exist_ok=True)
    open(tmp, "w", encoding="utf-8").write(json.dumps(es, ensure_ascii=False))
    subprocess.run([sys.executable, os.path.join(ROOT, "scripts", "localization", "game_text.py"), "--apply", "es", tmp], check=True)
    print(f"{'line':<14}{'day':>4}  " + "  ".join(f"stage {s}".rjust(14) for s in range(1, 6)))
    for key, *_ in LINES:
        st = [a for a in rows if a["line"] == key]
        print(f"{key:<14}{LINES[[l[0] for l in LINES].index(key)][3]:>4}  "
              + "  ".join(f"{a['triggerQuantity']:>8,} {a['paidCurrencyReward']:>3}◆" for a in st))
    print(f"stage 1 total {sum(a['paidCurrencyReward'] for a in rows if a['stage'] == 1)}◆, "
          f"all stages {sum(a['paidCurrencyReward'] for a in rows)}◆, {len(rows)} achievements")


if __name__ == "__main__":
    main()
