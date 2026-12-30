# C11a: extend the crew sim to the whole Engineering world

**Required reading:** `engineering-world-handoff.md` (sections 1-3), `feature-metallurgy-workers.md` ("One world:
metalworking to megastructures", "Research goods", "Trucks and orders"), then `scripts/crew_sim/crew_sim.py` top to
bottom.
**Status:** done, shipped with the Engineering (crew) world; archived 2026-12-29 (audit #1057). For current behaviour read `docs/agents/crew-world.md`. The status below is history.
**Status at the time:** done 2026-12-08 (Sonnet, Opus-reviewed): dyson_engineering 11h 08m vs 10h 24m today, sphere built 14h 32m, parity 0.000% on 78 cases. **Size:** M. **Suggested model:** Sonnet (implement), Opus (review).
**Where:** branch `docs/crew-plan`. The working copy for this task is a scratch export (the session gives the path).
Opus commits it with plumbing. Never check out `docs/crew-plan` in a Unity project folder.

## Why

Metallurgy and Engineering are now **one crew world** (owner, 2026-12-08): the company starts with ores and ends by
building the Dyson Sphere. The sim covers ores to metamaterials only. Before any game code (C2 onward), we need the
whole run's numbers: does the crew economy reach Dyson Engineering, and the megastructure, at a pace close to today's
Engineering runs, with about 100 workers?

## Confirmed rules (owner, 2026-12-08)

- The crew builds the megastructure: haulers deliver each stage's parts to a **megastructure site**, then **builders**
  put the stage up. Stage rewards stay as in game data.
- **7 roles:** forgers run the assembly lines.
- The **ecosystem** item (Biology) comes by a **supply truck** from Biology's stock.
- **3 assembly buildings:** Assembly Line, Clean Room, Antimatter Lab, plus the megastructure site.
- Research needs delivered goods (the existing `goodsShare` rule), all the way to Dyson Engineering.

## What to build

1. **Chain** (`CHAIN`): append the 7 Engineering recipes from game data (`world_engineering`: circuit_board,
   plasma_containment_ring, orbital_frame, quantum_processor, antimatter_cell, graviton_lens, dyson_node). Read the
   inputs and craft times from `game_data.json` (`craft None`, with the same assert the chain already uses).
   - Role: `forger` for all of them.
   - Buildings (new `BUILDINGS` entries; $ costs are **assumed** sliders, scaled from the alloy forge and fab):
     - `assembly_line`: circuit_board, plasma_containment_ring, orbital_frame, dyson_node
     - `clean_room`: quantum_processor, graviton_lens
     - `antimatter_lab`: antimatter_cell
   - Powered: all of them. The Antimatter Lab gets its own draw slider (`drawEVAntimatter`, assumed 500 eV). The others
     use `drawEV`.
   - The unlocking research is whichever game research unlocks that recipe. Read it from game data; don't guess.
2. **Ecosystem input:** dyson_node needs 1 `ecosystem`. Model the supply truck with new **assumed** sliders:
   - `supplyPrice`: $ per ecosystem, as a share of its value at `moneyScale`
   - `supplyBatch`: ecosystems per trip
   - `supplyTrip`: seconds per round trip
   - Loaders unload it like any truck. A dyson_node can't start without an ecosystem in stock.
3. **Research:**
   - Extend `RESEARCH_ORDER` with circuitry, containment, structures, antimatter, gravitics, dyson_engineering.
   - Extend `RESEARCH_GOODS` with the same rule as today: the newest product unlocked by the research before.
   - Add grid_expansion_engineering_1-4 only if the existing grid lines are modelled. If they're not, leave them out
     and say so.
4. **Targets:** add `antimatter: 35`, `gravitics: 37`, `dyson_engineering: 41` to `TARGETS` (0-based
   `prestige_plan.PLAN` rows).
   - `today_baseline()` must handle them: its segment starts at `ore_prospecting`, and today's Engineering is entered
     differently.
   - Check that the curve indices and the Metallurgy-plus-Engineering node list make sense. Write down what "today"
     means for each target in a comment.
5. **Megastructure** (`megastructure.dyson_sphere` in game data, 5 stages), after dyson_engineering completes:
   - Haulers deliver each stage's parts to the site (use the existing job-board priority, inserted after lab goods).
   - Builders then spend `stageBuildWork` builder-seconds per stage (**assumed** slider) in Build mode.
   - Apply each stage's reward as soon as it is built: OutputMultiplier and SpeedMultiplier fold into site work, and
     "prestige gain +1.0" goes into the prestige formula.
   - A new run mode, or a new target `megastructure`, runs to stage 5 or `maxHours`. Report the time to each stage.
6. **Outputs:**
   - `baseline.json` gains the new targets and a megastructure timeline.
   - The page shows the new targets in its target picker, plus a stage timeline. The template (`crew_sim_template.html`)
     drives the page: edit the template, then rebuild.
   - Print a summary table per target: crew vs today, prestige time, money time, crew size and role mix, strikes,
     stars.
7. **JS parity:** mirror every change in `crew_sim_engine.js`. Extend `check_parity.py` with the new targets and the
   megastructure run, and expect a worst difference of **0.000%**.

## Rules

- Run `python crew_sim.py` (never `--quick`) from `scripts/crew_sim`. `python check_parity.py` needs node.
- Keep the existing Metallurgy numbers unchanged: the electrolysis target must still read about 3h 11m, and the
  superconductors target 5h 05m. If they move, explain why.
- Every new number not fixed by game data or the confirmed rules is an **assumed** slider in `PARAMS`, with a source
  tag.
- `today_baseline()` reads `prestige_plan.PLAN`, which still has the manager column at 2.0 on this branch. C1 (PR #849)
  sets it to 1.0 and a balance PR follows. Don't change prestige_plan. Just note in the summary that today's targets
  will move.
- Don't touch `export_sandbox.py` or anything under `Assets/` (the sandbox comes next, in C11b).
- Don't commit, push or publish. Opus reviews, commits and republishes the artifact.

## Done when

- [ ] `python crew_sim.py` runs clean, writing `baseline.json` and `crew_sim.html`.
- [ ] `python check_parity.py` passes with a worst difference of 0.000%.
- [ ] Your report has the summary table, the assumed sliders you added with their defaults, and the findings:
      - Does the crew reach dyson_engineering under the crew cap, and how does it compare with today?
      - Where does the time go (research timers, goods, hauling, power)?
      - What would you tune first?
