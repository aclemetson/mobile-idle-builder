# C11d: the crew builds the Dyson Sphere

**Required reading:**
- `docs/agents/README.md`, `architecture.md`, `ecs-patterns.md`, `save-system.md`, `ui-toolkit.md`.
- The megastructure today: `MegastructureService`, `MegastructureSO`, `MegastructureSubController`, and the
  `megastructure` block in `game_data.json` (the Dyson Sphere, 5 stages, rewards). Parts are contributed from the
  inventory.
- `tasks/archive/crew-c5a-trucks-dock.md` (sphere holds: today's crew parts stay in their building for the player to collect),
  `tasks/archive/crew-c5b-research-goods.md` (a base building that wants goods, `PrioLab`), `tasks/archive/crew-c6b-construction.md`
  (builders, `CrewBuild`) and `tasks/archive/crew-c11c-assembly-supply.md`.
- In the sandbox, `Assets/Scripts/Engineering/EngSim.cs`: `SphereOn`, `SphereNeed`, `SphereHold`, `OutLimit`,
  `StageReady`, `MegaSite`, `PrioSite` in `JobBoard`, and the builder's `OnStage` branch in `BuilderJob` and `Arrive`.
- On branch `docs/crew-plan`, in `feature-metallurgy-workers.md`: "One world: metalworking to megastructures".

**Status:** done, shipped with the Engineering (crew) world; archived 2026-12-29 (audit #1057). For current behaviour read `docs/agents/crew-world.md`. The status below is history.
**Status at the time:** implemented 2026-12-08 on `feat/c11d-crew-megasite` (not committed; PR into `integration/engineering` pending review). **Size:** M. **Suggested model:** Sonnet (implement), Opus (review).
**Branch:** `feat/c11d-crew-megasite`, stacked on `feat/c11c-crew-assembly` (PR #884). The PR targets
`integration/engineering`.

## Owner decision (2026-12-08)

The Dyson Sphere is **built by the crew**. Transporters haul each stage's parts to a megastructure site, then builders
put the stage up. Stage rewards stay as they are.

## Rules (crew sim defaults, constants in `game_config`)

| | Rule |
|---|---|
| Site | `megastructure_site`: 4x4, placeholder look, crew world only. It shows in the build menu once `dyson_engineering` is researched, is **free**, and **one per world**. It's built by builders like any building (C6b). It can't be moved or demolished once a stage is up. |
| Parts | The site wants the **current** stage's costs, less what it holds and what's incoming (`PrioSite`, right after lab goods, before coal and inputs, as EngSim). Sources are building outputs and piles. Parts at the site are held, not sold. |
| Holds | C5a's sphere hold changes: parts the remaining stages need are still never ordered or spot-sold, but now they're **hauled to the site** instead of waiting to be collected. A building making a sphere part stops at `crew_out_cap` **20** + the parts still needed (EngSim's `OutLimit`) while the sphere is going up. |
| Stage work | When every part of the current stage is on site, builders put it up: `crew_stage_build_work` **1800** builder-seconds, at `dt x WorkMult` per builder standing at the site's entrance, not on strike. Construction sites come first; then the stage; then maintenance (C6c). Both Build and Maintain builders help on a stage? Follow EngSim, and say what it does. |
| Complete | The stage's parts are consumed, and **`MegastructureService` completes the stage** through the same code path inventory contributions use, so rewards, saves, achievements, analytics and the panel all work as today. Builders go idle, and the next stage's work starts at 1800. |
| Panel | In the crew world, the Megastructure panel shows each part as on-site/needed and the stage's build progress, and hides the Contribute buttons with the line "Your crew hauls the parts to the megastructure site." Other worlds are unchanged. |
| Offline (C9) | Stages don't complete offline. Parts made offline count toward the site only when hauled live (keep it simple and say so). |
| Prestige | Same as the megastructure today; check what survives. |

## Work

1. **Data:**
   - `megastructure_site` via `crew_money.py` ($0, unlocked by `dyson_engineering`, one per world);
   - `crew_stage_build_work` and `crew_out_cap`;
   - `--check`.
2. **Pure rules:** `CrewMegasite` (static): the current stage's needs, holds, the output limit, stage ready, stage work,
   and complete. Mirror EngSim.
3. **Board and builders:** `PrioSite` needs, the builder stage branch, and the output limit in `ProductionSystem` (or
   wherever the C5a hold lives today). Save the site's stage work in `currentRun`.
4. **The bridge to `MegastructureService`:** a method that completes a stage from crew parts (no inventory), used only
   by the crew world. It's tested.
5. **UI:**
   - The site inspector: the stage name, parts on site/needed, build progress, and the builders on it.
   - The panel change above.
   - A Jobs badge, "Sphere".
   - Spanish for all of it.
6. **Playtest page:** add checks to phase `c11` in `docs/testing/engineering-playtest.html`, and a dev command
   `crew stage now` that fills the current stage's parts at the site and finishes its work.
7. **Docs:** `economy-balance.md` gets "Crew megastructure". Also update `architecture.md` and `save-system.md`, and
   the megastructure line in the docs that says parts are contributed from inventory.

## Tests (EditMode)

- **`CrewMegasite`:**
  - needs = the current stage's costs - on site - incoming;
  - holds;
  - the output limit = 20 + still needed;
  - ready only with all parts;
  - stage work = dt x level, summed;
  - complete consumes the parts and advances.
- **Board:**
  - site needs come after lab goods and before coal;
  - sources are outputs and piles;
  - parts are never ordered or spot-sold.
- **Builders:** construction before stage, stage before maintenance, and a strike stops them.
- **Service:**
  - completing a crew stage gives the same reward and save state as an inventory contribution;
  - other worlds still contribute from inventory.
- **Data:**
  - the site is free, one per world, gated by `dyson_engineering`;
  - it can't be removed once a stage is built.
- **Saves:** stage work and the site round trip.

## Rules

- Unity MCP:
  - Always pass `unity_instance="mobile-idle-builder@7e658c20054c636b"`. Never call `set_active_instance`.
  - **Never enter or exit Play mode yourself.** The owner may be playtesting in this Editor: if it's in Play mode
    when you need to compile, import or run tests, wait (re-check every few minutes, up to 40 minutes), then stop and
    report. Run EditMode tests only.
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
- Never write ECS buffers from a Burst job. Complete the C4a move job's dependency before touching `CrewAgent` data.

## Done when

- [ ] The full EditMode suite passes via MCP, with the counts before and after.
- [ ] A report with:
  - files changed;
  - how a crew stage completes through `MegastructureService`;
  - the builder order and EngSim's answer on Maintain builders;
  - a worked example: stage 1 (10 Dyson Nodes) with 3 level-1 builders;
  - a visual checklist;
  - decisions beyond the brief, and anything unsure.
