# C6b: construction sites and builders

**Required reading:**
- `docs/agents/README.md`, `architecture.md`, `ecs-patterns.md`, `save-system.md`, `ui-toolkit.md`.
- `economy-balance.md`: "Crew payroll" and "Crew power".
- `tasks/archive/crew-c4a-workers-on-the-map.md` (walking, posts, arrival), `tasks/archive/crew-c4b-transporters.md` (non-post roles
  that pick jobs), `tasks/archive/crew-c6a-power.md` (base buildings, power sources).
- In the sandbox, `Assets/Scripts/Engineering/EngSim.cs`: `BuildLeft`, `Built`, `BuilderJob` and the builder branch of
  `Arrive` (around lines 1078-1121), and every `!b.Built` check (staffing, power, production, orders).
- On branch `docs/crew-plan`, in `docs/agents/tasks/archive/feature-metallurgy-workers.md`: "Builders, construction and
  wear".

**Status:** done, shipped with the Engineering (crew) world; archived 2026-12-29 (audit #1057). For current behaviour read `docs/agents/crew-world.md`. The status below is history.
**Status at the time:** implemented 2026-12-08 on `feat/c6b-crew-construction` (PR pending review); rules in `economy-balance.md` "Crew construction". **Size:** M. **Suggested model:** Sonnet (implement), Opus (review).
**Branch:** `feat/c6b-crew-construction`, stacked on `feat/c6a-crew-power` (PR #873). The PR targets
`integration/engineering`.

## Why

In the crew world nothing appears by magic: placing a building makes a **construction site**, and builders put it up.
This makes builders a real role and gives the player a reason to spread the crew. C6c adds wear and the Maintain
toggle.

## Rules (crew sim defaults, constants in `game_config`)

| | Rule |
|---|---|
| Site | Placing (buying) any crew-world building, including poles, piles, quarters and extra plants, creates it **under construction** with `crew_build_work` **30** builder-seconds left. The money is paid on placement, as today. |
| Not built | It **does nothing**: no staffing (workers aren't posted and don't count), no production or harvesting, no power supply or draw, not a haul source or destination, no beds (quarters), no truck bays. EngSim does the same with its `Built` checks. |
| Builders | `builder` becomes hireable ($12 at L1, C2c's table). A builder is a **non-post** role like the transporter: when idle it walks to the **nearest** unbuilt building's entrance (EngSim's Manhattan pick is fine), and while it stands there, not on strike, it removes `dt x WorkMult` of build work. Several builders on one site add up. When the work reaches 0 the building is built, the builder goes idle, and the posts refill (C2c's auto-assign). With nothing to build, builders go home (the spawn). |
| Base buildings | The vein, dock, lab and plant start built. **Old saves:** every building already on the grid when this ships is built. Only new placements start as sites. |
| Moving | Moving a site keeps its remaining work. Demolishing a site refunds as a building does today. |
| Other worlds | Unchanged. Placement outside the crew world is instant, as today. |
| First builder | A new crew-world run needs a builder before anything new stands up. Make sure the crew tutorial can't stall: if a tutorial step asks to place a building, check it. If it would stall, place nothing under construction while the tutorial is active, or post a hint to hire a builder. Say which you chose and why. |

## Work

1. **Data:** `crew_build_work` in `game_config`; `builder` hireable.
2. **State:** an ECS component on crew buildings, `UnderConstruction { float WorkLeft }`, added on placement in the
   crew world and removed when built. It's saved in the grid save, so old saves (no field) load as built. Every
   system that must ignore unbuilt buildings filters on it:
   - production (`ProductionSystem`, `CollectorSystem`);
   - staffing and arrival (`CrewService`);
   - the job board (`CrewJobBoard` snapshot);
   - crew power (`CrewPower.Solve` sources and consumers);
   - beds and bays.
3. **Pure rules:** `CrewBuild` (static): pick the nearest site, apply work, and report "done". Tested without ECS.
4. **Builders:** in the crew hauler/agent path, as C4b does for transporters: targets, walking (C4a flow fields),
   arrival, work on the main thread.
5. **Look:** a site draws its building at reduced alpha, or with a scaffold tint, plus a progress bar above it if one
   is cheap (reuse an existing world-space bar if there is one). Keep it simple; real art comes later.
6. **UI:**
   - The inspector on a site: "Under construction: 63%", the builders working it, and "Hire a builder" when there
     are none. Keep the rest of the inspector hidden.
   - The Crew panel's role list includes builders.
   - Spanish for every string.
7. **Saves:** `WorkLeft` per building in the grid save, plus the builders' targets as C4b saves transporters.
8. **Docs:** `economy-balance.md` gets "Crew construction" with a worked example. Also update `architecture.md`,
   `save-system.md` and `ecs-patterns.md`.

## Tests (EditMode)

- **`CrewBuild`:**
  - nearest site;
  - work = dt x level multipliers, summed over builders;
  - done at 0;
  - a strike stops work;
  - no sites means builders go home.
- **Effects:** an unbuilt building
  - doesn't staff, produce, supply or draw power;
  - isn't on the board;
  - gives no beds or bays.

  It works once built.
- **Placement:**
  - in the crew world a building starts as a site with 30 work;
  - outside it, placement is instant;
  - base buildings and old-save buildings load built.
- **Saves:** `WorkLeft` and the builders' targets round trip.
- **Data:** `builder` is hireable, and `crew_build_work` is 30.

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
  - every system that now filters on `UnderConstruction`;
  - the tutorial decision;
  - a worked example: one builder at L1 versus three, on a Roaster;
  - a visual checklist;
  - decisions beyond the brief, and anything unsure.
