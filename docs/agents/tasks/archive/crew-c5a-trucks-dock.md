# C5a: the truck dock, orders, loaders and storage piles

**Required reading:**
- `docs/agents/README.md`, `architecture.md`, `ecs-patterns.md`, `save-system.md`, `ui-toolkit.md`.
- `economy-balance.md`: "Crew world money", "Crew payroll", "Crew logistics".
- `tasks/archive/crew-c4b-transporters.md` and `tasks/archive/crew-c4c-priorities-job-board.md`: CrewJobBoard, CrewHauler, priorities
  and the Jobs view.
- `tasks/archive/crew-c2d-crew-panel.md`: base veins. The dock is placed the same way.
- On branch `docs/crew-plan`, in `docs/agents/tasks/archive/feature-metallurgy-workers.md`, the sections "Trucks and orders"
  and "Logistics (job board)" (destinations).
- In the sandbox, `Assets/Scripts/Engineering/EngSim.cs`: `Trucking`, `NewOrder`, `OrderItems`, `OrderPay`, `Bays`,
  the spot sale in `Payday`, `SphereHold`, and the `PrioOrder` and surplus parts of `JobBoard`. **This is the reference
  behaviour, with numbers the crew sim tuned.**

**Status:** done, shipped with the Engineering (crew) world; archived 2026-12-29 (audit #1057). For current behaviour read `docs/agents/crew-world.md`. The status below is history.
**Status at the time:** implemented 2026-12-08 on `feat/c5-crew-trucks` (PR pending review). **Size:** L. **Suggested model:** Sonnet (implement), Opus (review).
**Branch:** `feat/c5-crew-trucks`, from `integration/engineering`. The PR targets `integration/engineering`.

## Why

In the crew world, money comes from **truck orders**, not Maxwell's Demon (the owner's decision, 2026-12-07). Trucks
arrive at a dock with an order. Transporters bring the goods, loaders load them, and the truck pays when full,
above list price for deeper goods. Goods no order wants are kept in **storage piles**, which the owner moved here from
C4c, or sold cheaply at the dock.

C5b, next, brings research goods to a lab.

## Rules (constants in `game_config`, from the sim's defaults)

| | Rule |
|---|---|
| Demon | **Off in the crew world.** Use `WorldRules.SetDemonEnabled`, as Chemistry does. Nothing is sold through it there. |
| Dock | `truck_dock`, a **base building**: free, placed from data at a fixed cell on `site_foundry` (`base_buildings: [{building, x, y}]`, like `base_fields`), added on grid load when missing. It can't be moved or demolished. Footprint 3x2, placeholder look. Its site role is **loader** (C2c slots and the C4a arrival rule apply), with 2 slots per bay up to the bay count. |
| Bays | min(4, 1 + loaders ÷ `crew_loaders_per_bay` 2). One truck per bay. |
| Truck | Away for `crew_truck_turnaround` **60 s**, then arrives with an order: one item and `crew_order_size` **20**. The item is picked from the products the company makes among the **order items** (unlocked crew products within `crew_order_span` **2** chain steps of the newest), else any order item. Pick with a seeded RNG, saved, so tests are stable. Orders have no deadline: a truck waits until full. |
| Loading | Arrived loaders load **one truck at a time** at `crew_load_rate` **0.5 items/s** x their level multiplier, from the dock's stock. A strike stops loading. |
| Pay | When full: qty x `money_value` x (1 + `crew_order_premium` **0.1** x chain depth), into Money and Lifetime. The truck leaves, and the turnaround restarts. |
| Hauling to the dock | For each waiting truck, the dock needs the truck's item: qty - loaded - dock stock - incoming, at `PrioOrder` (after building inputs, before surplus; EngSim's numbers). |
| Surplus | Goes to the **nearest storage pile with room**, else to the dock. |
| Spot sale | On each payday, dock stock that no waiting truck wants sells at `crew_vein_price` **0.8** x `money_value`, into Money and Lifetime. |
| Storage pile | `storage_pile`: 1x1, **$500**, holds **100** items in any mix (`crew_pile_capacity`). No workers, no recipe, placeholder look. It's a surplus destination, and **a source** for building needs and truck orders (the board's nearest source with free stock). Hauling priority (C4c) applies. |
| Sphere parts | Items the current megastructure stage still needs (`MegastructureService`) are **held**: never ordered, never spot-sold, never sent as surplus. They stay in the building's output for the player to collect, as today. This is EngSim's `SphereHold`. |
| Chain depth | `crew_money.py` already computes depth. Write it to items as `crew_depth`, the order premium reads it, and `--check` covers it. |

Hire: `loader` becomes hireable ($10 at L1, C2c's table).

## Work

1. **Data:**
   - the 7 constants and `crew_pile_capacity`;
   - the `truck_dock` and `storage_pile` buildings (in `crew_money.py`: the dock at $0, the pile at $500);
   - `base_buildings` on `site_foundry`, at a cell on the start area's edge that doesn't overlap the base veins
     (6,8), (9,8), (12,8) or the spawn (10,3);
   - `crew_depth` on items;
   - `loader` hireable.
2. **Pure rules:** `CrewTrucks` (static, no Unity): bays, order items, the order pick, pay, the spot sale and the
   loading step (dt, loaders' work, trucks, dock stock). Mirror EngSim. `CrewJobBoard` gains the dock order needs,
   piles as destinations and sources, and sphere holds.
3. **Service:** `CrewTruckService` (or inside `CrewService`) ticks trucks on factory time while the crew world is
   live. It uses `MoneyWallet.Earn` and the dock's and piles' slot buffers through the same APIs C4b uses. Put the
   spot sale in C2c's payday.
4. **Saves:** trucks per bay (away timer, item, qty, loaded, load accumulator) and the RNG state, in `currentRun`.
   Dock and pile stock live in their buildings' buffers, so they're already saved. Old saves get the dock added on
   load.
5. **UI:**
   - The dock's inspector: one row per bay, showing the item icon and name, loaded/qty and the pay, or "away 0:42",
     plus the loaders' load rate. Show "no loaders" when there are none.
   - A storage pile's inspector: its contents and capacity.
   - The Jobs view (C4c) shows order needs with a truck badge.
   - Strings through `Loc.Ui`, with Spanish.
6. **Look:** parked trucks are a simple box per occupied bay (instanced, like C4b's load box). A truck that's away
   isn't drawn. The real art comes later.
7. **Tutorial:** the crew tutorial step `met_to_demon` (rewritten in C4b) says to carry the ore to Maxwell's Demon.
   Change its hint to the dock ("...to carry the ore to the truck dock."), and update the Spanish. Keep its event.
8. **Docs:**
   - `economy-balance.md`: "Crew trucks", with the table above and a worked example.
   - `architecture.md`, `save-system.md` and `ui-toolkit.md`.
   - Note that world delivery tasks don't change: nothing is delivered **in** Engineering to open another world. If a
     test or code assumes the crew world's Demon exists, list it.

## Tests (EditMode)

- **`CrewTrucks`:**
  - bays for 0/1/2/3/6/10 loaders;
  - order items within the span;
  - the order pick prefers what's being made, with a seeded RNG;
  - pay = qty x value x (1 + 0.1 x depth);
  - one truck loads at a time at 0.5 x level;
  - a strike stops loading;
  - a full truck pays and leaves, then returns after 60 s with a new order;
  - the spot sale sells only unwanted stock at 0.8 and keeps sphere parts.
- **Board:**
  - order needs sit between inputs and surplus;
  - surplus goes to the nearest pile with room, else the dock;
  - a pile is a source for needs and orders;
  - sphere parts are never ordered, sold or sent as surplus;
  - pile capacity is respected.
- **Data:**
  - the dock is a base building at its cell, free, and can't be moved or removed;
  - the pile costs $500;
  - `crew_depth` matches `crew_money.py`;
  - `loader` is hireable;
  - the Demon is off in the crew world.
- **Saves:** a truck round trip with the RNG, and an old save getting its dock.

## Rules

- Unity MCP:
  - Always pass `unity_instance="mobile-idle-builder@7e658c20054c636b"`. Never call `set_active_instance`.
  - **Never enter Play mode.** Run EditMode tests only.
  - Run a full baseline first. After C# or data edits, refresh with a compile (and run Import Game Data if the data
    changed), then prove the compile (the count changed).
  - If the Editor stops answering for over 2 minutes, stop and report.
  - If `CloudReconcileTests` fails with "recipe_knowledge.json DirectoryNotFound", force a script reload
    (`refresh_unity` with `mode: force` and a compile) and rerun.
- Don't touch `Assets/Resources/Fonts/Exo2-Bold SDF.asset`. Don't commit, push or open a PR.
- No em dashes or curly quotes in PowerShell. Use the Grep tool.
- `game_text.py --todo es out.json` lists ALL untranslated keys in English. Apply only a dict of the keys you
  translated (`--apply es in.json`), then check `git diff --stat` of `es.json`. Reuse the existing Spanish terms:
  Transportista, Tripulación, Cargador.
- **Python checks must exit 0:** `crew_money.py --check`, `localization/game_text.py --check`, `research_tracks.py
  --check`, `test_gamedata_pack.py` and `test_gamedata_publish.py`.
- The UI can't be seen without Play mode: use no fixed heights that clip, and list what the owner should look at.

## Done when

- [ ] The full EditMode suite passes via MCP, with the counts before and after.
- [ ] A report with:
  - files changed;
  - the dock's cell;
  - a worked example: one Roaster making iron oxide, 2 loaders, 3 transporters and a pile. What do trucks order and
    pay, and what is spot-sold?
  - anything that assumed a crew-world Demon;
  - a visual checklist;
  - decisions beyond the brief, and anything unsure.
