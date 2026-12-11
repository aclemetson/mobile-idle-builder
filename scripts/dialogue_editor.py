"""Dialogue editor: writes docs/dialogue-editor.html from Assets/Data/game_data.json.

    python scripts/dialogue_editor.py

The page lists every dialogue in the order the player meets it (Physics tutorial, then each world tutorial, then
dialogues that code plays, then dialogues nothing plays any more), next to the tutorial step that opens it and that
step's hint. You can edit line text, speaker, the pause flag, highlight and action, add, delete and reorder lines,
edit step hints, and Save. Saves live in the published artifact's database (doc `edits/working`, history in
`versions`); scripts/apply_dialogue_edits.py writes a save back into game_data.json and the translation tables.
"""
import json
from datetime import datetime, timezone
from pathlib import Path

import dialogue_tokens

ROOT = Path(__file__).resolve().parent.parent
DATA = ROOT / "Assets" / "Data" / "game_data.json"
OUT = ROOT / "docs" / "dialogue-editor.html"
TEMPLATE = Path(__file__).resolve().parent / "dialogue_editor_template.html"
# String tables per language; Data/<lang>.json holds the game data's translations (scripts/localization/game_text.py).
LOCALE_DIR = ROOT / "Assets" / "Resources" / "Localization"

# Dialogues that C# plays directly, not through a tutorial step.
CODE_TRIGGERS = {
    "intro_cyclotron": "First time the Cyclotron Kick opens (CyclotronController)",
    "pve_intro": "First tournament visit, full intro (TournamentIntroController)",
    "pve_intro_weekly": "Tournament intro for the weekly league (TournamentIntroController)",
    "crew_hint_power": "Engineering: first time a building runs short of power, once per save, never during the tutorial (CrewHintService)",
    "crew_hint_wear": "Engineering: first time a building drops below the repair line, once per save (CrewHintService)",
    "crew_hint_lab": "Engineering: first time the lab asks for research goods, once per save (CrewHintService)",
    "crew_hint_heat": "Engineering: first time the Rolling Mill is built or a load goes cold before it, once per save (CrewHintService)",
    "crew_hint_megastructure": "Engineering: once Dyson Engineering is researched and the site is in the build menu, once per save (CrewHintService)",
}


def label(step_id):
    s = step_id.replace("_", " ").strip()
    return s[:1].upper() + s[1:]


def languages():
    langs = ["en"]
    if LOCALE_DIR.is_dir():
        langs += sorted({p.stem for p in LOCALE_DIR.glob("*.json") if p.stem not in ("en", "languages")})
    return langs


def translations():
    """{language: {English: translation}} for dialogue lines and hints."""
    out = {}
    for path in sorted((LOCALE_DIR / "Data").glob("*.json")):
        rows = json.loads(path.read_text(encoding="utf-8"))["entries"]
        out[path.stem] = {r["src"]: r["text"] for r in rows if r["key"].startswith(("dialogue.", "hint."))}
    return out


def build(gd):
    dialogues = {d["id"]: d["lines"] for d in gd["dialogues"]}
    worlds = {w["id"]: w.get("display_name", w["id"]) for w in gd.get("worlds") or []}
    sections, used = [], set()

    def steps_section(sid, name, note, steps, scope):
        cards = []
        for n, s in enumerate([s for s in steps if "id" in s], 1):
            did = (s.get("on_enter") or {}).get("dialogue_id") or ""
            has_hint = "hint" in s
            if not did and not s.get("hint"):
                continue
            again = did in used
            used.add(did)
            cards.append({"step": s["id"], "no": n, "label": label(s["id"]), "dialogue": did, "repeat": again,
                          "hint": s.get("hint", "") if has_hint else None, "hintKey": f"{scope}/{s['id']}"})
        sections.append({"id": sid, "name": name, "note": note, "cards": cards})

    steps_section("physics", "Physics tutorial",
                  "The first session, from the intro to the first Carbon. Each card is a tutorial step: its dialogue "
                  "opens when the step starts, and the hint bar shows two seconds after the dialogue closes.",
                  gd["tutorial_steps"], "tutorial_steps")
    for wt in gd.get("world_tutorials") or []:
        wname = worlds.get(wt["world"], wt["world"])
        intro = "intro_" + wt["world"]
        steps_section(wt["world"].replace("world_", ""), f"{wname} tutorial",
                      f"Runs the first time the player enters {wname}. Finishing it shows: "
                      f"“{wt.get('completion_message', '')}”", wt["steps"], f"world_tutorials/{wt['id']}")
        if intro in dialogues:
            sections[-1]["cards"].insert(0, {"step": "", "no": 0, "label": f"{wname} unlocked",
                                             "trigger": "Plays once when the world unlocks in the Worlds panel",
                                             "dialogue": intro, "repeat": False, "hint": None, "hintKey": ""})
            used.add(intro)

    other = []
    for did in sorted(d for d in dialogues if d.startswith("intro_world_") and d not in used):
        wid = did[len("intro_"):]
        other.append({"step": "", "no": 0, "label": f"{worlds.get(wid, wid)} unlocked", "dialogue": did,
                      "trigger": "Plays once when the world unlocks in the Worlds panel", "repeat": False,
                      "hint": None, "hintKey": ""})
        used.add(did)
    for did, why in CODE_TRIGGERS.items():
        if did in dialogues:
            other.append({"step": "", "no": 0, "label": label(did), "dialogue": did, "trigger": why,
                          "repeat": False, "hint": None, "hintKey": ""})
            used.add(did)
    names = {r["id"]: r.get("display_name") or r["id"] for r in gd.get("research") or []}
    for r in gd.get("research") or []:   # research intros (lattice L6, ResearchIntros)
        did = r.get("intro_dialogue") or ""
        if did in dialogues and did not in used:
            other.append({"step": "", "no": 0, "label": label(did), "dialogue": did,
                          "trigger": f"Plays once per save when {names[r['id']]} is researched (ResearchIntros)",
                          "repeat": False, "hint": None, "hintKey": ""})
            used.add(did)
    for wt in [gd.get("world_tasks")] + list(gd.get("more_world_tasks") or []):
        for st in (wt or {}).get("stages") or []:
            if st.get("dialogue") and st["dialogue"] in dialogues and st["dialogue"] not in used:
                other.append({"step": "", "no": 0, "label": st.get("display_name", st["id"]),
                              "dialogue": st["dialogue"], "trigger": f"World task stage {st['id']}",
                              "repeat": False, "hint": None, "hintKey": ""})
                used.add(st["dialogue"])
    sections.append({"id": "features", "name": "Worlds and features",
                     "note": "Dialogues that the game plays outside a tutorial step.", "cards": other})

    retired = [{"step": "", "no": 0, "label": label(d), "dialogue": d, "repeat": False, "hint": None, "hintKey": "",
                "trigger": "Nothing plays this dialogue any more (its tutorial step was removed)"}
               for d in dialogues if d not in used]
    sections.append({"id": "retired", "name": "Not played",
                     "note": "Left over from retired tutorial steps. Edits here change nothing a player sees.",
                     "cards": retired})

    targets = sorted({l["highlight_target"] for ls in dialogues.values() for l in ls if l["highlight_target"]}
                     | {"electron_field", "quark_field", "atomic_assembler", "maxwells_demon"})
    actions = sorted({l["action"] for ls in dialogues.values() for l in ls if l["action"]} | {"pulse_field"})
    speakers = sorted({l["speaker_name"] for ls in dialogues.values() for l in ls})
    return {"sections": sections, "dialogues": dialogues, "targets": targets, "actions": actions,
            "speakers": speakers, "languages": languages(), "translations": translations(),
            "tokens": {"catalog": dialogue_tokens.catalog(gd), "order": dialogue_tokens.KIND_ORDER,
                       "props": dialogue_tokens.PROPS}, "version": gd.get("_meta", {}).get("version", ""),
            "generated": datetime.now(timezone.utc).isoformat()}


def main():
    gd = json.loads(DATA.read_text(encoding="utf-8"))
    payload = build(gd)
    blob = json.dumps(payload, separators=(",", ":"), ensure_ascii=False).replace("<", "\\u003c")
    html = TEMPLATE.read_text(encoding="utf-8").replace("/*BASELINE*/null", blob)
    OUT.write_text(html, encoding="utf-8", newline="\n")
    cards = sum(len(s["cards"]) for s in payload["sections"])
    print(f"wrote {OUT.relative_to(ROOT)} ({len(payload['dialogues'])} dialogues, {cards} cards)")


if __name__ == "__main__":
    main()
