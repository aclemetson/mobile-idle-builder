"""Physics lattice L5 (scenario D, owner 2026-12-05): research deliveries ("packs").

    python scripts/physics_lattice_l5.py            # write the deliveries into game_data.json
    python scripts/physics_lattice_l5.py --check    # exit 1 if game_data.json differs

Some Physics research also needs a set of side elements delivered to Maxwell's Demon before it can start, so the side
elements the lattice makes are needed, not only sold. Each pack opens the next stretch of the tree; every element in a
pack is made by research before the node. Deliveries survive prestige (like the world delivery tasks): a pack is
delivered once per save. The items still sell for entropy as they reach the Demon.

Runtime: ResearchSO.deliveries, ResearchDeliveries (pure rules + save), ResearchService.CanPurchase.
"""
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from gamedata_edit import GameData  # noqa: E402

# node -> [(item, quantity)]. Quantities are a proposal: about a few minutes of one side building each.
PACKS = {
    "fusion_ii":         [("lithium", 20), ("beryllium", 20), ("boron", 20)],                        # Light
    "fusion_iii":        [("nitrogen", 20), ("fluorine", 20), ("sodium", 20), ("aluminum", 20)],     # Burning
    "explosive_burning": [("gold", 10), ("neodymium", 10), ("zirconium", 10)],                       # Heavy
    "iron_convergence":  [("phosphorus", 10), ("chlorine", 10), ("potassium", 10), ("scandium", 10),
                          ("vanadium", 10)],                                                         # Deep burn
}


def want(node):
    return [{"item": i, "quantity": q} for i, q in PACKS.get(node, [])]


def main():
    g = GameData()
    d = json.loads(g.text)
    diffs = [r["id"] for r in d["research"] if (r.get("deliveries") or []) != want(r["id"])]
    for x in diffs:
        print("differs:", x)
    if "--check" in sys.argv:
        sys.exit(1 if diffs else 0)
    for rid in diffs:
        g.update("research", rid, deliveries=want(rid))
    g.save()
    print(f"{len(diffs)} written")


if __name__ == "__main__":
    main()
