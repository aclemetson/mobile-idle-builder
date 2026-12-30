# C4b: transporters and the job board replace belts

**Required reading:**
- `docs/agents/README.md`, `architecture.md`, `ecs-patterns.md`, `save-system.md`.
- `tasks/archive/crew-c4a-workers-on-the-map.md` (CrewNav, CrewAgentSync, work spots, the arrival rule) and
  `tasks/archive/crew-c2c-workers-payroll.md`.
- On branch `docs/crew-plan`, in `docs/agents/tasks/archive/feature-metallurgy-workers.md`, the section "Logistics (job
  board)".
- In the sandbox, `Assets/Scripts/Engineering/EngSim.cs`: `JobBoard`, `AddNeed`, `NearestSource`, `NearestWorker`,
  `StartHaul`, `Capacity`, `WalkSpeed`, and the haul arrival and Confused code. **This is the reference behaviour, with
  numbers the crew sim tuned.** Mirror it.

**Status:** done, shipped with the Engineering (crew) world; archived 2026-12-29 (audit #1057). For current behaviour read `docs/agents/crew-world.md`. The status below is history.
**Status at the time:** implemented on `feat/c4b-crew-transporters` (2026-12-08), awaiting review. **Size:** L. **Suggested model:** Sonnet (implement), Opus (review).
**Branch:** `feat/c4b-crew-transporters`, stacked on `feat/c4a-crew-agents` (PR #868). The PR targets
`integration/engineering`; retarget it after #868 merges.

## Why

The crew world is about people, so in it **transporters carry every item, not belts**. A harvester's ore waits in
its output until a transporter walks over, loads its hand cart and wheels it to the building that needs it. Whatever
nobody needs goes to Maxwell's Demon, which sells it for money (C2b). Trucks replace the Demon in C5.

## Rules (from EngSim; constants in `game_config`)

| Rule | Value |
|---|---|
| Role | `transporter` becomes **hireable** (salary $10 at L1, C2c's table). Transporters have no post: they live at home and take jobs. |
| Speed | `crew_haul_speed` **0.2 tiles/s** (C4a added it). Promotion follows EngSim's `WalkSpeed`. |
| Cart | `crew_cart_capacity` **8** at L1; capacity = round(8 x the worker's level multiplier), as EngSim's `Capacity`. |
| Needs | For each **running** crew building (one with at least one worker of its role assigned, as EngSim's `Staff.Count > 0`): for each input of its current recipe, need = max(`crew_buffer_units`, 2 x the recipe qty) - in the input buffer - already incoming. Take `crew_buffer_units` from the sim's `bufferUnits` default and export it like the other constants. Harvesters have no needs. |
| Order | Needs sorted by priority: building inputs (`PrioInput`), then **surplus**. Lab goods and truck orders are C5. Keep EngSim's priority numbers. |
| Matching | For each need: the nearest source with free stock (output minus outgoing reservations), then the nearest idle transporter to that source. qty = min(cart, need left, free stock). Reserve: outgoing on the source, incoming on the destination. |
| Surplus | A building's output nobody asked for, once free >= min(cart, half its output capacity), is hauled to **the Demon**, as EngSim's dock rule. |
| Trip | Walk to the source's work spot, pick up (taking the reserved items out of the output buffer), walk to the destination's work spot, then drop: into the input buffer, or into the Demon's intake so `EntropySinkSystem` sells it for money and world tasks count it. Release the reservations. |
| No path | Confused: after **4 s** (EngSim's `ConfusedRetry`) the job goes back to the board, reservations are released, and any carried items go back to the source (or are dropped at the destination if that is reachable, as EngSim does). |
| Belts | **None in the crew world.** The build menu hides belts there, and placement refuses one. Saves that still hold Foundry belts drop them on load (see Saves). |
| Other transfers | Any direct building-to-building output transfer (port adjacency) is off in the crew world: everything moves by hand. Check `ProductionSystem` and the port code for one. |

## Work

1. **Data and config.** Add `crew_cart_capacity` and `crew_buffer_units` to `game_config`, make `transporter`
   hireable, and add Spanish for any new UI text.
2. **Pure job board: `CrewJobBoard`** (static, no Unity). Mirror `EngSim.JobBoard`:
   - inputs: buildings with buffers, reservations, the recipe, staffing, work spot cell and output capacity;
     transporters with cell, level, idle or busy, and Confused;
     a distance function (flow-field cost, or Manhattan in tests);
   - output: haul assignments.
   - Unit-test it thoroughly. It holds the rules.
3. **Hauling state.**
   - A `CrewHaul` component on transporter agents: phase (ToSource / ToDest / Idle), source and destination entity,
     item id, qty, carried, and a Confused timer.
   - Reservations live in `CrewService` (or a component on buildings), so the board sees them.
   - A main-thread system (or `CrewService`) runs the board a few times a second. On arrival it does the pickup or the
     drop through the existing buffer APIs (find them: the building input and output `DynamicBuffer`s and the Demon's
     intake). It never writes buffers from a Burst job.
4. **Agent sync.** Transporters' destinations come from their haul, not a post: C4a's sync must not send a busy
   transporter home. Idle transporters go home.
5. **Belts off.**
   - In the crew world: the build menu hides belt tools, and placement refuses belts with a toast ("Workers carry
     everything here").
   - Turn off any port-adjacency push there.
   - Check the tutorial for the crew world (`tutorial_metallurgy`) for belt steps. If any exist, list them in the
     report; don't rewrite the tutorial (C10 does that).
6. **Saves.**
   - `CrewWorldReset.Version` 2: on load, remove every belt on the Foundry grid, once. No refund.
   - Save each transporter's haul in `CrewWorkerSaveData` (phase, source and destination by grid position key, item,
     qty and carried).
   - On load, a carrying transporter resumes to its destination. One that hadn't picked up yet drops its job, and the
     board re-plans.
   - Reservations are rebuilt from the saved hauls.
7. **Drawing.** A carrying transporter shows its load: a small box on the agent, tinted by the item's colour (one
   instanced draw is fine). The real cart is C8.
8. **Docs.**
   - `architecture.md`: the job board and hauling.
   - `economy-balance.md`: "Crew logistics", with the table above.
   - `save-system.md`: the haul fields and reset version 2.
   - `ecs-patterns.md`: how the main-thread hauling stays off the Burst jobs.

## Tests (EditMode)

- `CrewJobBoard`:
  - input need = max(buffer, 2 x qty) minus stock and incoming;
  - an unstaffed building has no needs;
  - inputs come before surplus;
  - the nearest source with free stock, then the nearest idle transporter;
  - qty is capped by cart, need and free stock;
  - reservations stop a double booking;
  - the surplus threshold, and surplus going to the Demon;
  - promotion raises the cart;
  - a Confused transporter takes no job.
- Hauling, in an ECS world without the scene where possible:
  - pickup removes items from the source's output;
  - a drop adds them to the destination's input;
  - a drop at the Demon pays money (the C2b sink path);
  - the Confused timeout returns the job and releases reservations.
- Belts: refused in the crew world, allowed elsewhere. Reset version 2 removes Foundry belts once and leaves other
  sites' belts alone.
- Save round trip of a haul; reservations rebuilt on load.
- `transporter` is hireable, and `crew_cart_capacity` and `crew_buffer_units` are in the config.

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
- `game_text.py --todo` lists ALL untranslated keys in English. Apply only a dict of the keys you translated, then check
  `git diff --stat` of `es.json`.
- **Python checks must exit 0:** `crew_money.py --check`, `localization/game_text.py --check`, `research_tracks.py
  --check`, `test_gamedata_pack.py` and `test_gamedata_publish.py`.

## Done when

- [ ] The full EditMode suite passes via MCP, with the counts before and after.
- [ ] A report with:
  - files changed;
  - the buffer APIs used for pickup, drop and the Demon;
  - where belts are refused, and the adjacency push you turned off (if any);
  - any tutorial belt steps found;
  - a worked example: a harvester and a Roaster, one miner, one smelter and two transporters. Who carries what?
  - a visual checklist for the owner;
  - decisions beyond the brief, and anything unsure.

## Follow-ups

- **Storage piles moved to C5** (the owner's call, 2026-12-08), with the truck dock and orders. C4c (`crew-c4c-priorities-job-board.md`) took the hauling priorities and the Jobs view instead.
