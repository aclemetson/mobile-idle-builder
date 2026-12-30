# C6c: wear and maintenance

**Required reading:**
- `docs/agents/README.md`, `architecture.md`, `ecs-patterns.md`, `save-system.md`, `ui-toolkit.md`.
- `economy-balance.md`: "Crew payroll", "Crew power", "Crew construction", and the Research split's Improvement
  track (optional boosts, shown on their own tab).
- `tasks/archive/crew-c6b-construction.md`: builders, `CrewBuild`, `UnderConstruction`, `TickBuilders`.
- On branch `docs/crew-plan`, in `docs/agents/tasks/archive/feature-metallurgy-workers.md`: "Builders, construction and
  wear".
- The crew sim, `git show origin/docs/crew-plan:scripts/crew_sim/crew_sim.py`: `wearRate`, `maintainRate`, the
  `upkeep` line (about line 660) and the condition step (about line 991).

**Status:** done, shipped with the Engineering (crew) world; archived 2026-12-29 (audit #1057). For current behaviour read `docs/agents/crew-world.md`. The status below is history.
**Status at the time:** implemented 2026-12-08 on `feat/c6c-crew-wear` (PR pending review); rules in `economy-balance.md` "Crew wear". **Size:** M. **Suggested model:** Sonnet (implement), Opus (review).
**Branch:** `feat/c6c-crew-wear`, stacked on `feat/c6b-crew-construction` (PR #874). The PR targets
`integration/engineering`.

## Why

Buildings deteriorate, and builders on **Maintain** keep them up. This gives builders lasting work after construction
and makes the crew's size matter. It is the last part of C6.

## Rules (crew sim defaults, constants in `game_config`)

| | Rule |
|---|---|
| Condition | Each **built** crew building that wears has a condition from 100% to 0%. New buildings start at 100%. |
| Which wear | Buildings with a crew role or a power class: harvesters, production buildings, the plant(s) and the dock. **Not** veins, poles, piles, quarters or the lab. |
| Wear | Condition drops by `crew_wear_rate` **15** %/h x (1 - the wear reduction from research) while the crew world is live (offline is C9). |
| Effect | At 50% or more, full speed. Below 50%, speed x condition/50. At 0% the building is **broken**: it stops and shows "broken". Apply this as a factor beside `CrewStaff.WorkMult` and `CrewPowered.Ratio` in `ProductionSystem` and `CollectorSystem`. A plant's supply and the dock's load rate are multiplied by it too. |
| Toggle | Each builder has **Build** (default) or **Maintain**, saved per worker. Set it in the Crew panel's builder rows and on the inspector's builder list. |
| Build | As C6b: the nearest site. With no site, a Build builder **also maintains**, so a small crew isn't stuck. Say if this differs from EngSim. |
| Maintain | The builder walks to the **lowest-condition** wearing building below 90% (ties go to the nearest) and repairs it at `crew_maintain_rate` **2** %/min x level multiplier while standing at its entrance, not on strike, up to 100%. Then it picks again. Two Maintain builders don't pick the same building while others are below 90%. |
| Research | A new 3-step Improvement line for the crew world, "Preventive Maintenance I/II/III": wear -20% / -40% / -60% (not compounded). `crew_money.py` writes it, with its costs and prerequisites: Base Metals, Electrolysis and Semiconductors. Price each at 0.5x its prerequisite's `money_cost`, with no goods. It resets with the run, like crew research. Add an effect type (`CrewWearReduction` or the codebase's naming) if none fits. |
| Rough sizing | One level-1 builder on Maintain holds 120%/h, which is about 8 buildings at 15%/h. Put this in the docs. |

## Work

1. **Data:**
   - `crew_wear_rate` and `crew_maintain_rate` in `game_config`;
   - the 3 research entries and their effect, via `crew_money.py` (and `--check`);
   - Spanish names.
2. **State:** an ECS component, `CrewCondition { float Value }`, on wearing crew buildings once they're built. It's
   saved in the grid save; old saves load at 100%. The builder mode goes on `CrewWorkerSaveData`.
3. **Pure rules:** `CrewWear` (static): wear per tick, the speed factor, broken, the maintain target pick, and repair
   per tick. It's tested without ECS.
4. **Systems:** a main-thread wear tick (beside C6b's `TickBuilders`), the maintain branch in the builder logic, and
   the factor in production, collectors, plant supply and dock loading.
5. **Look:** a condition bar or tint on worn buildings (below 50% amber, 0% red), reusing `BuildingProgressBars` if
   that fits. Draw nothing at 90% or above.
6. **UI:**
   - Inspector: "Condition: 72%" (and "broken", with a hint to put a builder on Maintain).
   - The Build/Maintain toggle per builder.
   - The research shows on the Improvement tab.
   - Spanish for every string.
7. **Docs:** `economy-balance.md` gets "Crew wear" with the sizing. Also update `architecture.md`, `save-system.md`
   and `ecs-patterns.md`.

## Tests (EditMode)

- **`CrewWear`:**
  - wear per hour, and with each research step;
  - the factor at 100/50/25/0;
  - broken at 0;
  - repair = 2%/min x level, capped at 100;
  - the target pick: lowest condition, below 90, ties to the nearest, no doubling up;
  - Build builders maintain when there are no sites.
- **Effects:**
  - production at 25% condition runs at half speed;
  - a broken building doesn't run;
  - plant supply and dock loading scale.
- **Which wear:** veins, poles, piles, quarters, the lab and sites don't.
- **Saves:** condition and builder mode round trip, and an old save loads at 100%.
- **Data:** the research costs, prerequisites and effects match `crew_money.py`.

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
  translated (`--apply es in.json`), then check `git diff --stat` of `es.json`.
- **Python checks must exit 0:** `crew_money.py --check`, `localization/game_text.py --check`, `research_tracks.py
  --check`, `test_gamedata_pack.py` and `test_gamedata_publish.py`.
- Never write ECS buffers from a Burst job. Complete the C4a move job's dependency before touching `CrewAgent` data.
- The UI can't be seen without Play mode: use no fixed heights that clip, and list what the owner should look at.

## Done when

- [ ] The full EditMode suite passes via MCP, with the counts before and after.
- [ ] A report with:
  - files changed;
  - which buildings wear;
  - the research table (name, prerequisite, cost, effect);
  - a worked example: 10 wearing buildings and 1 builder on Maintain, with and without Preventive Maintenance II;
  - a visual checklist;
  - decisions beyond the brief, and anything unsure.
