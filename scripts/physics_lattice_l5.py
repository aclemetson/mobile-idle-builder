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

# node -> (quantity of each item, items). Balance pass 2026-12-05 (scripts/lattice_balance.py): about 10% of the
# progression curve's wait for the node, one base-speed building per element (the first 20/10 were 1-3% of it, so
# the pack held nothing up). Delivered once per save.
PACKS = {
    "fusion_ii":         (150, ["lithium", "beryllium", "boron"]),                          # Light, ~13 m
    "fusion_iii":        (60,  ["nitrogen", "fluorine", "sodium", "aluminum"]),             # Burning, ~13 m
    "explosive_burning": (40,  ["gold", "neodymium", "zirconium"]),                         # Heavy, ~20 m
    "iron_convergence":  (100, ["phosphorus", "chlorine", "potassium", "scandium", "vanadium"]),   # Deep burn, ~38 m
}


def want(node):
    q, items = PACKS.get(node, (0, []))
    return [{"item": i, "quantity": q} for i in items]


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
