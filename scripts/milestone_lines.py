"""Milestone lines (g20, 2026-12-22): Progression achievements in stages, written into Assets/Data/achievements.json.

Two kinds of line, both shown one stage at a time (AchievementLines):
  LINES    item lines, "make N of an item", 5 stages, ids prog_line_<key>_<stage>
  STAGED   the older Progression ladders (crafts, buildings, research, tiers, prestige, codex, prestige currency).
           Existing achievements keep their id, amount and reward (the server pays Progression once per id), get a
           line and stage and are no longer hidden; new stages (ids prog_stage_<key>_<stage>) fill each ladder out.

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
    # Engineering, days 40-71 (g20, 2026-12-22): stage 1 at about 60% of one building's output once the run passes the item's research
    ("aluminium", "aluminium_ingot", 250, 40, 35, "Light Metal", "Make {n} Aluminium Ingots.", "Metal ligero", "Fabrica {n} Lingotes de aluminio."),
    ("titanium", "titanium_alloy", 20, 49, 35, "Tough Stuff", "Make {n} Titanium Alloy.", "Material resistente", "Fabrica {n} de Aleación de titanio."),
    ("carbon_fiber", "carbon_fiber", 40, 51, 35, "Woven Strength", "Make {n} Carbon Fiber.", "Fuerza tejida", "Fabrica {n} de Fibra de carbono."),
    ("wafer", "semiconductor_wafer", 20, 54, 35, "Clean Room", "Make {n} Semiconductor Wafers.", "Sala blanca", "Fabrica {n} Obleas semiconductoras."),
    ("superconductor", "superconductor", 20, 62, 35, "Zero Resistance", "Make {n} Superconductors.", "Resistencia cero", "Fabrica {n} Superconductores."),
    ("containment", "plasma_containment_ring", 6, 65, 35, "Bottled Star", "Make {n} Plasma Containment Rings.", "Estrella embotellada", "Fabrica {n} Anillos de contención de plasma."),
    ("metamaterial", "metamaterial", 25, 68, 35, "Bending Light", "Make {n} Metamaterial.", "Luz curvada", "Fabrica {n} de Metamaterial."),
    ("orbital_frame", "orbital_frame", 5, 71, 35, "Space Frame", "Make {n} Orbital Frames.", "Estructura espacial", "Fabrica {n} Armazones orbitales."),
]


# line key: [(stage, existing id) or (stage, new id, name, description, Spanish name, Spanish description, trigger,
#            target id, amount, crystals)], stages in order. Top stages from the prestige plan (2026-12-22): about
#            4,400 main research and 24,000 prestige currency by day 78 (Dyson Sphere); 64 prestiges by then.
STAGED = {
    "crafts": [(1, "prog_first_craft"), (2, "prog_craft_1000"), (3, "prog_craft_10000"), (4, "prog_craft_100000"),
               (5, "prog_stage_crafts_5", "Planet Forge", "Craft 2,000,000 items total.", "Forja planetaria",
                "Fabrica 2.000.000 objetos en total.", "CraftItem", "", 2000000, 75)],
    "buildings": [(1, "prog_first_building"), (2, "prog_buildings_10"), (3, "prog_buildings_50"),
                  (4, "prog_stage_buildings_4", "Urban Sprawl", "Place 2,000 buildings total.", "Expansión urbana",
                   "Coloca 2.000 edificios en total.", "PlaceBuilding", "", 2000, 40),
                  (5, "prog_stage_buildings_5", "Megacity", "Place 10,000 buildings total.", "Megaciudad",
                   "Coloca 10.000 edificios en total.", "PlaceBuilding", "", 10000, 60)],
    "research": [(1, "prog_first_research"), (2, "prog_research_10"),
                 (3, "prog_stage_research_3", "Research Fellow", "Complete 1,000 research projects total.",
                  "Investigación avanzada", "Completa 1.000 investigaciones en total.", "CompleteResearch", "", 1000, 40),
                 (4, "prog_stage_research_4", "Professor", "Complete 4,000 research projects total.", "Cátedra",
                  "Completa 4.000 investigaciones en total.", "CompleteResearch", "", 4000, 60),
                 (5, "prog_stage_research_5", "Theory of Everything", "Complete 15,000 research projects total.",
                  "Teoría del todo", "Completa 15.000 investigaciones en total.", "CompleteResearch", "", 15000, 100)],
    "tiers": [(1, "prog_tier_2"), (2, "prog_tier_3"), (3, "prog_tier_4"), (4, "prog_tier_5")],
    "prestige": [(1, "prog_first_prestige"), (2, "prog_prestige_5"), (3, "prog_prestige_25"), (4, "prog_prestige_100"),
                 (5, "prog_stage_prestige_5", "Endless Cycle", "Complete 250 prestige runs.", "Ciclo sin fin",
                  "Completa 250 partidas de prestigio.", "Prestige", "", 250, 300)],
    "codex": [(1, "prog_stage_codex_1", "First Entries", "Unlock 25 codex entries.", "Primeras entradas",
               "Desbloquea 25 entradas del códice.", "UnlockCodex", "", 25, 5),
              (2, "prog_codex_10"),
              (3, "prog_stage_codex_3", "Naturalist", "Unlock 100 codex entries.", "Naturalista",
               "Desbloquea 100 entradas del códice.", "UnlockCodex", "", 100, 40),
              (4, "prog_codex_50"),
              (5, "prog_stage_codex_5", "Living Encyclopedia", "Unlock 200 codex entries.", "Enciclopedia viviente",
               "Desbloquea 200 entradas del códice.", "UnlockCodex", "", 200, 200)],
    "higgs": [(1, "prog_stage_higgs_1", "Higgs Collector", "Accumulate 1,000 Higgs Bosons earned across all runs.",
               "Coleccionista de Higgs", "Acumula 1.000 bosones de Higgs entre todas las partidas.",
               "TotalPrestigeCurrencyEarned", "", 1000, 15),
              (2, "prog_stage_higgs_2", "Higgs Saver", "Accumulate 5,000 Higgs Bosons earned across all runs.",
               "Ahorrador de Higgs", "Acumula 5.000 bosones de Higgs entre todas las partidas.",
               "TotalPrestigeCurrencyEarned", "", 5000, 30),
              (3, "prog_prestige_currency_1000"),
              (4, "prog_stage_higgs_4", "Higgs Magnate", "Accumulate 25,000 Higgs Bosons earned across all runs.",
               "Magnate de Higgs", "Acumula 25.000 bosones de Higgs entre todas las partidas.",
               "TotalPrestigeCurrencyEarned", "", 25000, 75),
              (5, "prog_stage_higgs_5", "Higgs Field", "Accumulate 100,000 Higgs Bosons earned across all runs.",
               "Campo de Higgs", "Acumula 100.000 bosones de Higgs entre todas las partidas.",
               "TotalPrestigeCurrencyEarned", "", 100000, 120)],
}
GENERATED = ("prog_line_", "prog_stage_", "prog_side_")


def nice(x):
    """Round to 2 significant figures (25, 200, 1,200, 7,500 ...)."""
    if x < 100:
        return int(round(x))
    p = 10 ** (len(str(int(x))) - 2)
    return int(round(x / p) * p)


def stages_of_lines():
    for key, item, amount, day, crystals, name, desc, es_name, es_desc in LINES:
        for s, (ax, rx) in enumerate(zip(STAGE_X, REWARD_X), start=1):
            n = nice(amount * ax)
            yield {"id": f"prog_line_{key}_{s}", "displayName": name, "description": desc.format(n=f"{n:,}"),
                   "category": "Progression", "triggerType": "CraftItem", "triggerTargetId": item,
                   "triggerQuantity": n, "paidCurrencyReward": int(5 * round(crystals * rx / 5)), "isHidden": False,
                   "line": key, "stage": s,
                   "_es": (es_name, es_desc.format(n=f"{n:,}".replace(",", ".")))}


def entry(a):
    """One achievement in the file's house format: key and colon padded to 23 columns."""
    return "    {\n" + ",\n".join(f'      {(json.dumps(k) + ":").ljust(23)}{json.dumps(v, ensure_ascii=False)}'
                                for k, v in a.items() if not k.startswith("_")) + "\n    }"


def build(old):
    """The whole achievement list: STAGED applied to the existing entries, then the new stages and the item lines."""
    by_id = {a["id"]: a for a in old}
    out, es = [], {}
    staged = {}
    for key, stages in STAGED.items():
        for st in stages:
            staged[st[1]] = (key, st)
    for a in old:
        if a["id"].startswith(GENERATED):
            continue
        a = dict(a)
        if a["id"] in staged:
            key, st = staged[a["id"]]
            a["isHidden"] = False
            a["line"], a["stage"] = key, st[0]
        out.append(a)
    for key, stages in STAGED.items():
        for st in stages:
            if len(st) == 2:
                if st[1] not in by_id:
                    sys.exit(f"STAGED names {st[1]}, which achievements.json does not have")
                continue
            stage, aid, name, desc, es_name, es_desc, trigger, target, qty, crystals = st
            out.append({"id": aid, "displayName": name, "description": desc, "category": "Progression",
                        "triggerType": trigger, "triggerTargetId": target, "triggerQuantity": qty,
                        "paidCurrencyReward": crystals, "isHidden": False, "line": key, "stage": stage})
            es[f"achievement.{aid}.name"], es[f"achievement.{aid}.desc"] = es_name, es_desc
    for a in stages_of_lines():
        es[f"achievement.{a['id']}.name"], es[f"achievement.{a['id']}.desc"] = a.pop("_es")
        out.append(a)
    return out, es


def main():
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    raw = open(PATH, encoding="utf-8", newline="").read()
    crlf = "\r\n" in raw
    text = raw.replace("\r\n", "\n")
    items = {i["id"] for i in json.load(open(os.path.join(ROOT, "Assets", "Data", "game_data.json"), encoding="utf-8"))["items"]}
    rows, es = build(json.loads(text)["achievements"])
    missing = sorted({a["triggerTargetId"] for a in rows if a.get("line") in {l[0] for l in LINES}} - items)
    if missing:
        sys.exit(f"unknown items: {missing}")
    new = '{\n  "achievements": [\n' + ",\n".join(entry(a) for a in rows) + "\n  ]\n}\n"
    json.loads(new)
    if "--check" in sys.argv:
        if new != text:
            sys.exit("achievements.json differs from scripts/milestone_lines.py: run it")
        print("milestone lines: ok")
        return
    open(PATH, "w", encoding="utf-8", newline="").write(new.replace("\n", "\r\n") if crlf else new)
    tmp = os.path.join(ROOT, "Temp", "milestone_lines_es.json")
    os.makedirs(os.path.dirname(tmp), exist_ok=True)
    open(tmp, "w", encoding="utf-8").write(json.dumps(es, ensure_ascii=False))
    subprocess.run([sys.executable, os.path.join(ROOT, "scripts", "localization", "game_text.py"), "--apply", "es", tmp],
                   check=True, stdout=subprocess.DEVNULL)
    lines = {}
    for a in rows:
        if a.get("line"):
            lines.setdefault(a["line"], []).append(a)
    for key, st in lines.items():
        st.sort(key=lambda a: a["stage"])
        print(f"{key:<14}" + "  ".join(f"{a['triggerQuantity']:>9,} {a['paidCurrencyReward']:>3}◆" for a in st))
    lined = [a for a in rows if a.get("line")]
    print(f"{len(lines)} lines, {len(lined)} staged achievements, {sum(a['paidCurrencyReward'] for a in lined)}◆ in all; "
          f"new stages for the old ladders {sum(st[-1] for v in STAGED.values() for st in v if len(st) > 2)}◆")


if __name__ == "__main__":
    main()
