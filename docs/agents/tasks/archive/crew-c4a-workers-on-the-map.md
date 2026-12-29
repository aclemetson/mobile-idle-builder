# C4a: workers on the map

**Required reading:**
- `docs/agents/README.md`, `architecture.md`, `ecs-patterns.md`, `save-system.md`.
- `tasks/crew-c0-spike-results.md`: all of it. The "Recommended approach for C4" is the design.
- `tasks/archive/crew-c2c-workers-payroll.md` (CrewService, CrewRules, CrewStaff, posts).
- The spike code in `Assets/Scripts/Crew/` and its tests, `CrewSpikeTests`.
- In the sandbox, `Assets/Scripts/Engineering/EngSim.cs`: how workers walk to posts and where they stand.

**Status:** done, shipped with the Engineering (crew) world; archived 2026-12-29 (audit #1057). For current behaviour read `docs/agents/crew-world.md`. The status below is history.
**Status at the time:** implemented on `feat/c4a-crew-agents` (2026-12-08), awaiting review. **Size:** L. **Suggested model:** Sonnet (implement), Opus (review).
**Branch:** `feat/c4a-crew-agents`, from `integration/engineering`. The PR targets `integration/engineering`.

## Why

C4 puts the crew on the map. C4 is split:
- **C4a (this):** site workers walk.
- **C4b:** transporters and the job board replace belts.
- **C4c:** priorities, a job board view and storage piles.

Today a hired worker counts at its building the moment it's assigned (C2c). After C4a, every worker is a figure on the
map. It walks from the crew quarters to its post, and **counts only once it's standing there**. The map now matters:
a post with no path doesn't run.

## What to build

### 1. Navigation for the live crew world (`CrewNav`)

- While the crew world is live, create the `CrewNav` singleton and a `CrewFlowFieldCache` sized to the crew site's
  grid. Destroy them when another world goes live.
  - The spike's `CrewMoveSystem` already needs `CrewNav`, so it stays off elsewhere. The `CrewSpike` dev scene must
    still work: it creates its own.
- **Blocked cells** are those under any building footprint. Belts, fields, base veins and empty ground are
  walkable. Cells outside the unlocked grid area are blocked.
- **Obstacle changes:** placing, moving, demolishing, a grid load and a grid expansion each call `SetBlocked` for the
  cells involved, which bumps `ObstacleVersion`.
- **Rebuild over frames,** as the spike recommends:
  - Rebuild at most **2** stale fields per frame (a const).
  - Schedule them as jobs that complete before the move system, without `Complete()` on the main thread in
    `OnUpdate`.
  - Agents keep their old field meanwhile.
- **Move system:** keep the Burst bin and the parallel `IJobEntity`. Schedule it without completing it in
  `OnUpdate`, and drop the per-frame `ToComponentDataArray` (bin in a job), as the spike recommends.

### 2. Where workers stand

- **Work spot** of a building: the first walkable cell next to its footprint, in a fixed order (south side first,
  then east, north, west, then corners). If every neighbour is blocked, the building has no work spot and a worker
  posted there is Confused.
- Two workers on one building stand on the same spot. The move system's separation spreads them.
- **Home:** the work spot of the nearest crew quarters, else a fixed spawn cell at the map's south edge (data:
  `crew_spawn` on `site_foundry`, `{x, y}`). Unassigned workers go home and idle there.
- Put the spot rules in a pure static (`CrewSpots`) so they can be tested.

### 3. One agent per worker (`CrewAgentSync` in `CrewService` or beside it)

- While the crew world is live, keep one `CrewAgent` entity per roster worker. Link them by worker id: add a
  `CrewWorkerRef { int Id; byte Role; byte Level; }` component.
- **Hire:** spawn at home. **Fire:** destroy. **Assign / unassign / retrain:** set the destination to the new work
  spot or home.
- **Entering the crew world (load, world switch):** spawn each posted worker **already at its work spot** (Arrived),
  and each unassigned one at home. Positions are not saved.
- A demolished building sends its workers home (C2c already drops their post). A building placed or moved changes
  the spots, so re-target the affected workers.

### 4. A worker counts only at its post

- `CrewService` writes `CrewStaff.WorkMult`. A worker's units count only when its agent's state is **Arrived** at its
  own building's work spot.
  - Walking, Confused and striking workers count 0. Everything else stays as C2c has it: role match, level units
    and strikes.
- Keep the rule in `CrewRules` / `CrewSpots` as a pure function of (roster, arrived set), so it can be tested.
- **Speed:** site workers walk at **0.4 tiles/s** (`crew_walk_speed` in `game_config`). Add `crew_haul_speed` 0.2 now
  too, for C4b. Promotion doesn't change site workers' walking.

### 5. Drawing them

- `Graphics.RenderMeshInstanced` with the spike's A+ worker mesh (`CrewMeshes.Worker(2)`) and `CrewInstanced`, scaled
  to the game's tile size. Read how the grid maps cells to world positions; don't assume 1 unit = 1 tile.
- **Colour by role:** one draw per role with a `MaterialPropertyBlock` colour. The real uniforms are C8.
  - Miner: ochre.
  - Smelter: orange-red.
  - Forger: steel blue.
  - Transporter, loader, operator and builder: distinct muted colours.
- **Markers above the head:**
  - Confused: the spike's "?" mesh.
  - Striking: a small red sign. The spec calls for a strike sign over them; a red quad or the "!" variant of the "?"
    mesh is fine.
- Draw only while the crew world is live and the gameplay camera is on. Hide them under full-screen panels the way
  other world visuals hide, if such a rule exists. Check `HUDController` and the world visuals.

## Tests (EditMode)

- `CrewSpots`:
  - the work spot is south first, then the order above;
  - with every neighbour blocked there is none;
  - home is the nearest quarters, else the spawn cell.
- WorkMult counts only arrived workers:
  - posted and arrived = counts;
  - walking = 0;
  - Confused = 0;
  - arrived at the wrong building = 0;
  - striking = 0.
- Agent sync:
  - hire spawns one agent at home and fire destroys it;
  - assign sets the destination;
  - entering the world spawns posted workers Arrived at their spot.
- Obstacles:
  - placing a building marks its footprint blocked and bumps the version;
  - demolishing frees the cells;
  - a walled-off post makes its worker Confused, and it recovers when a wall is demolished (use the spike's ECS test
    pattern).
- Rebuild spreading: with 5 stale fields, one update rebuilds 2.
- The data: `crew_walk_speed` 0.4, `crew_haul_speed` 0.2, `crew_spawn` on `site_foundry`.
- `CrewSpikeTests` still pass.

## Rules

- Unity MCP:
  - Always pass `unity_instance="mobile-idle-builder@7e658c20054c636b"`. Never call `set_active_instance`.
  - **Never enter Play mode.** Run EditMode tests only.
  - Run a full baseline first. After C# or data edits, refresh with a compile (and run Import Game Data if the data
    changed), then prove the compile (the count changed).
  - If the Editor stops answering for over 2 minutes, stop and report.
  - If `CloudReconcileTests` fails with a "recipe_knowledge.json DirectoryNotFound" error, force a script reload
    (`refresh_unity` with `mode: force` and a compile) and rerun. It's stale Editor state, not your change.
- Don't touch `Assets/Resources/Fonts/Exo2-Bold SDF.asset`. Don't commit, push or open a PR.
- No em dashes or curly quotes in PowerShell. Use the Grep tool.
- **Python checks must exit 0:** `crew_money.py --check`, `localization/game_text.py --check`,
  `research_tracks.py --check`, `test_gamedata_pack.py` and `test_gamedata_publish.py`.
- **Docs:**
  - `architecture.md`: CrewNav in the game, the agent sync and the arrival rule.
  - `ecs-patterns.md`: the scheduled move and rebuild jobs.
  - `economy-balance.md`: walk speeds.
  - Mark the spike results doc's "Recommended approach" items as done where they are.

## Done when

- [ ] The full EditMode suite passes via MCP, with the counts before and after.
- [ ] A report with:
  - files changed;
  - where the game creates and destroys `CrewNav`;
  - every call site that marks obstacles;
  - how the work spot and home are chosen;
  - the per-frame cost you measured in EditMode, if you can (the spike's benchmark pattern);
  - a visual checklist for the owner;
  - decisions beyond the brief, and anything unsure.
