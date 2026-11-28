"""Chemistry cycles, phase 1 (docs/agents/tasks/feature-chem-cycles.md): the Storage building.

    python scripts/storage_building.py      # edits Assets/Data/game_data.json in place (idempotent)

Then run MobileIdleBuilder > Import Game Data in the Editor.

Storage is shared (no world). 2x2, ports in local cells, port facing = the way items travel:
  Loop in      (0,0) facing East  - the belt that closes the loop runs in from the west
  Loop out     (0,1) facing West  - the first output port: what the loop is short of
  Overflow out (1,1) facing East  - the second output port: everything the loop does not need
StorageSystem tells the two outputs apart by order (first Output = Loop out), ConveyorSystem by facing.
"""
from gamedata_edit import GameData

g = GameData()

if not g.has("buildings", "storage"):
    o = dict(g.get("buildings", "filter"))
    o.pop("_comment", None)
    o.update(
        id="storage", display_name="Storage", building_id=31, category="Core",
        description="Keeps a set amount of material going round a closed loop. Belt Loop out through your "
                    "buildings and back into Loop in: it tops up anything the loop loses and sends what the "
                    "loop does not need out of Overflow.",
        is_item_filter=False, is_storage=True, footprint=[2, 2],
        ports=[
            {"port_type": "Input",  "local_cell": [0, 0], "local_facing": "East"},
            {"port_type": "Output", "local_cell": [0, 1], "local_facing": "West"},
            {"port_type": "Output", "local_cell": [1, 1], "local_facing": "East"},
        ],
        entropy_cost=5000, base_max_output_items=10, base_max_input_items_per_slot=20,
        upgrade_levels=[], storage_upgrade_levels=[], input_upgrade_levels=[],
        required_research="surplus_containment", available_from_start=False, world="",
        tutorial_note="Chemistry cycles: the loop's buffer. Counts chemistry items by their atoms, so a loop "
                      "is kept whole whatever form its atoms are in.",
        codex_entry="A buffer tank on a closed loop. It meters material in and out so the loop never runs dry "
                    "and never floods.")
    g.insert_after("buildings", "filter", o)

g.save()
print("storage building: ok")
