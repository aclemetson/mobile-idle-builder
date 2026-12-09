"""Physics lattice L6 (2026-12-05): intro dialogues for what the lattice added.

    python scripts/physics_lattice_l6.py            # write the dialogues and research intro_dialogue links
    python scripts/physics_lattice_l6.py --check    # exit 1 if game_data.json differs

Each dialogue plays once per save, the first time its research completes (research `intro_dialogue`,
ResearchIntros / ResearchIntroService). Later wording edits go through the Dialogue editor and
scripts/apply_dialogue_edits.py like every other dialogue; this script only creates them and links them, and leaves
an existing dialogue's lines alone. Spanish: scripts/localization/game_text.py (dialogue.<id>.<n> keys).
"""
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from gamedata_edit import GameData  # noqa: E402

ARCHITECT = "The Architect"

# research id -> (dialogue id, lines)
INTROS = {
    "deuterium_extraction": ("lattice_deuterium_extractor", [
        "The Deuterium Extractor draws Deuterium straight out of the fields. No Harvesters and no crafting in between.",
        "It is two tiles by three: two rows of quark fields and one row of lepton fields under it. Turn it until every tile sits on its field.",
    ]),
    "cno_cycle": ("lattice_research_packs", [
        "Some research needs more than entropy. Stellar Forge waits for a pack of Lithium, Beryllium and Boron delivered to the Demon.",
        "Send them to the Demon as usual: they still sell, and each one counts toward the pack. A delivered pack stays delivered when you prestige.",
    ]),
    "mid_elements": ("lattice_photon_plasma", [
        "Photon Fields are in the Build menu now. They give Gamma Photons, the same light your Fusion Reactors give off.",
        "Heat Hydrogen with a Gamma Photon in the Atom Generator to make Plasma. Magnesium, Silicon, Sulfur and Argon each burn one in the Fusion Reactor's part slot.",
    ]),
    "fusion_stacking_1": ("lattice_fusion_stacking", [
        "Build a Fusion Reactor on top of another to stack them. A stack runs several fusion steps in one building: Helium and parts in, the heavier element out.",
        "A stack runs faster and draws less power than its layers would apart. Raise its Stack Efficiency in the building's panel to save more.",
        "Stacking research resets when you prestige, along with the buildings.",
    ]),
    "spallation_stacking_1": ("lattice_spallation_stacking", [
        "Spallation Chambers stack too. Each layer chips one more proton off: one heavy element and Neutron Flux in, an element several steps lighter out.",
    ]),
    "decay_stacking_1": ("lattice_decay_stacking", [
        "Decay Chambers stack too. Each layer lets the nucleus decay once more; a full stack takes Uranium all the way down to Lead.",
    ]),
}

AFTER = "intro_cyclotron"   # new dialogues go after this one, in INTROS order
OURS = {did for did, _ in INTROS.values()}   # other scripts link their own intros (chemistry_salts.py); leave those


def stale(r):
    return r.get("intro_dialogue") in OURS and r["id"] not in INTROS


def dialogue(did, lines):
    return {
        "_comment": "2026-12-05 Physics lattice L6: plays once per save when its research completes (ResearchIntros).",
        "id": did,
        "lines": [{"speaker_name": ARCHITECT, "text": t, "portrait_path": "TODO", "pause_game": True,
                   "highlight_target": "", "action": ""} for t in lines],
    }


def main():
    g = GameData()
    d = json.loads(g.text)
    have = {x["id"] for x in d["dialogues"]}
    research = {r["id"]: r for r in d["research"]}
    diffs = [f"dialogue {did}" for did, _ in INTROS.values() if did not in have]
    diffs += [f"research {rid}" for rid, (did, _) in INTROS.items() if research[rid].get("intro_dialogue") != did]
    diffs += [f"research {r['id']} (stale)" for r in d["research"] if stale(r)]
    for x in diffs:
        print("differs:", x)
    if "--check" in sys.argv:
        sys.exit(1 if diffs else 0)

    last = AFTER
    for rid, (did, lines) in INTROS.items():
        if did not in have:
            g.insert_after("dialogues", last, dialogue(did, lines))
        last = did
        if research[rid].get("intro_dialogue") != did:
            g.update("research", rid, intro_dialogue=did)
    for r in d["research"]:
        if stale(r):
            g.update("research", r["id"], intro_dialogue="")
    g.save()
    print(f"{len(diffs)} written")


if __name__ == "__main__":
    main()
