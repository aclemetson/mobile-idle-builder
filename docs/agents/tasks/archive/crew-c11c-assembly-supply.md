# C11c: assembly buildings and the Ecosystem supply truck

**Required reading:**
- `docs/agents/README.md`, `architecture.md`, `ecs-patterns.md`, `save-system.md`, `ui-toolkit.md`.
- `economy-balance.md`: the crew sections ("Crew trucks", "Crew power", "Crew heat").
- `tasks/archive/crew-c3-buildings-chain.md` (how crew buildings were grouped and added), `tasks/archive/crew-c5a-trucks-dock.md`
  (dock, loaders, trucks), `tasks/archive/crew-c6a-power.md` (draw classes).
- On branch `docs/crew-plan`, in `docs/agents/tasks/archive/feature-metallurgy-workers.md`: "One world: metalworking to
  megastructures".
- In the sandbox, `Assets/Scripts/Engineering/EngSim.cs`: `Supply`, `SupplyCost`, `SupplyNeeded`. In the crew sim
  (`git show origin/docs/crew-plan:scripts/crew_sim/crew_sim.py`): `BUILDINGS` and the Engineering rows of `CHAIN`.

**Status:** done, shipped with the Engineering (crew) world; archived 2026-12-29 (audit #1057). For current behaviour read `docs/agents/crew-world.md`. The status below is history.
**Status at the time:** done (2026-12-08, branch feat/c11c-crew-assembly, not yet merged). **Size:** M. **Suggested model:** Sonnet (implement), Opus (review).
**Branch:** `feat/c11c-crew-assembly`, from `integration/engineering`. The PR targets `integration/engineering`.

## Owner decisions (2026-12-08)

- Split the Component Fabricator into the sim's three assembly buildings.
- Dyson Nodes get their Ecosystem by a **supply truck** that buys Ecosystems from the player's Biology stock.
- Roles stay at 7: forgers staff assembly.

## Rules

| | Rule |
|---|---|
| Buildings | `assembly_line` **$30,000** (circuit board, plasma containment ring, orbital frame, dyson node), `clean_room` **$50,000** (quantum processor, graviton lens), `antimatter_lab` **$80,000** (antimatter cell). Use the sim's prices, the forger role, crew slots as other production buildings, and placeholder looks. Each is unlocked by the research that unlocks its recipes today. Power classes come from the sim: antimatter cell is 3 (500 eV), the rest are 1. |
| Fabricator | `component_fabricator` is retired from the crew world: move its recipes and remove it from the build menu. Old saves: the crew world's progress is tester-only, so on load **replace** a placed Fabricator with an Assembly Line at the same cell when it fits, else refund its price as money. Say which you did. Keep `building_id` stability rules (GridSaveService skips unknown ids). |
| Wear | All three wear (C6c's rule: they have a role and a power class). Update the test that pins the 14 crew buildings. |
| Supply truck | It's active once the `dyson_node` recipe is unlocked. It runs while the dock's Ecosystem stock plus what's waiting is at most half a batch. Every `crew_supply_trip` **300** s it brings up to `crew_supply_batch` **10** Ecosystems. |
| Where Ecosystems come from | **The player's Biology stock.** Find where Biology's items are held: the shared player inventory, or a per-world store. The truck takes min(batch, stock). With none in stock it waits, and the dock shows "No Ecosystems in stock: make them in Biology". |
| Price | Charged on arrival: count x `crew_supply_price` **1.0** x the Ecosystem's `money_value`. It waits while money < cost + payroll (EngSim). |
| Unloading | Arrived Ecosystems wait at the dock. **Loaders unload them** into the dock's stock (using loading capacity, like EngSim), and transporters haul them to Assembly Lines making dyson nodes, as any dock stock. Make sure the dock's stock isn't spot-sold or put on a truck: Ecosystems are never an order item, and the spot sale skips them. |
| Offline (C9) | `CrewIdleAnalyzer`: dyson nodes are limited by the supply rate (batch / trip) and by Biology stock at save time. Keep it simple and conservative. |
| Research goods | Unchanged (C5b already covers circuitry .. dyson_engineering). |

## Work

1. **Data via `crew_money.py`:**
   - the 3 buildings with prices, recipes moved, power classes and `crew_depth` where needed;
   - `crew_supply_trip`, `crew_supply_batch` and `crew_supply_price`;
   - `--check` covers them.
2. **Migration:** the Fabricator swap or refund, tested.
3. **Pure rules:** `CrewSupply` (static): when active, the arrival, the cost, the stock take, waiting for money, and
   unloading with loader capacity.
4. **Service:** tick it with the trucks (C5a). Save the timer and the waiting count in `currentRun`.
5. **UI:**
   - The dock inspector gets a supply row: "Supply truck: 2:14 away, 10 Ecosystems for $X", "Unloading 4", or "No
     Ecosystems in stock".
   - The build menu shows the 3 new buildings.
   - Spanish for all of it: Línea de montaje, Sala limpia, Laboratorio de antimateria. Check the existing glossary
     first.
6. **Playtest page:** add C11c checks to `docs/testing/engineering-playtest.html` (in the `PHASES` array, as a new
   phase `c11`). Use the existing check format and keep the ids stable.
7. **Docs:** `economy-balance.md` gets "Crew assembly and supply". Also update `architecture.md` and
   `save-system.md`.

## Tests (EditMode)

- **Data:**
  - the 3 buildings, prices, recipes per building, and power classes;
  - the Fabricator is gone from the crew build menu;
  - `crew_money.py --check`.
- **Migration:** a saved Fabricator becomes an Assembly Line, or is refunded.
- **`CrewSupply`:**
  - inactive before `dyson_node` is unlocked;
  - starts at half a batch or less;
  - arrives after 300 s;
  - takes min(batch, stock) and charges count x value;
  - waits for money and for stock;
  - loaders unload at their rate.
- **Board:** Ecosystems at the dock are hauled to an Assembly Line making dyson nodes, and are never ordered or
  spot-sold.
- **Offline:** dyson nodes are capped by the supply rate.
- **Saves:** the supply state round trips.

## Rules

- Unity MCP:
  - Always pass `unity_instance="mobile-idle-builder@7e658c20054c636b"`. Never call `set_active_instance`.
  - **Never enter Play mode.** The owner is playtesting in the Editor while you work: don't touch Play mode, and if
    the Editor is in Play mode, **wait and don't refresh or run tests** until it leaves (check `manage_editor`
    state). Run EditMode tests only.
  - Run a full baseline first. After C# or data edits, refresh with a compile (and run Import Game Data if the data
    changed), then prove the compile (the count changed).
  - If the Editor stops answering for over 2 minutes, stop and report.
  - If `CloudReconcileTests` fails with "recipe_knowledge.json DirectoryNotFound", force a script reload
    (`refresh_unity` with `mode: force` and a compile) and rerun.
- Don't touch `Assets/Resources/Fonts/Exo2-Bold SDF.asset`. Don't commit, push or open a PR.
- No em dashes or curly quotes in PowerShell. Use the Grep tool.
- `game_text.py --todo es out.json` lists ALL untranslated keys in English. Apply only a dict of the keys you
  translated (`--apply es in.json`), then check `git diff --stat` of `es.json`.
- **Python checks must exit 0:** `crew_money.py --check`, `localization/game_text.py --check`, `research_tracks.py
  --check`, `test_gamedata_pack.py` and `test_gamedata_publish.py`.
- Never write ECS buffers from a Burst job.

## Done when

- [ ] The full EditMode suite passes via MCP, with the counts before and after.
- [ ] A report with:
  - files changed;
  - where Biology's Ecosystems are held, and how the truck takes them;
  - the migration choice;
  - a worked example: one Assembly Line on dyson nodes, the supply cost per node, and the node rate the supply
    allows;
  - a visual checklist;
  - decisions beyond the brief, and anything unsure.
