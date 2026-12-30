# C2c: workers, payroll and strikes in the crew world

**Required reading:**
- `docs/agents/README.md`, `architecture.md`, `ecs-patterns.md`, `save-system.md`, `data-pipeline.md`.
- `tasks/archive/crew-c2b-money.md`, for `MoneyWallet` and `CrewMoney`.
- On branch `docs/crew-plan`, `docs/agents/tasks/archive/feature-metallurgy-workers.md`, sections "Workers and payroll",
  "Rules / Money and payroll", "Rules / Workers" and "Crew size".
- `Assets/Scripts/Engineering/EngSim.cs`: its hire, payday, strike and promotion code is the reference behaviour.

**Status:** done, shipped with the Engineering (crew) world; archived 2026-12-29 (audit #1057). For current behaviour read `docs/agents/crew-world.md`. The status below is history.
**Status at the time:** built 2026-12-08 on `feat/c2c-crew-payroll` (uncommitted), review pending. **Size:** L. **Suggested model:** Sonnet (implement), Opus (review).
**Branch:** `feat/c2c-crew-payroll`, stacked on `feat/c2b-crew-money` (PR #859), which is stacked on #858. The PR
targets `integration/engineering`; retarget it after the stack merges.

## Why

The owner decided on 2026-12-08 that in C2 hired workers already **staff building slots**. A crew-world building
needs a worker of its role to run, and promotion speeds it up. Workers don't walk yet; walking arrives with agents in
C4. Payroll and strikes therefore matter from day one. The Crew panel UI is the next chunk (C2d). This chunk is the
model, the save, the ECS hook and a dev-console way to drive it.

## Rules (the sim's defaults, all in `game_config` as `crew_*` keys)

| Rule | Value |
|---|---|
| Roles | miner, smelter, forger, operator, transporter, loader, builder. **Only miner, smelter and forger can be hired in C2.** The others have no post until C4-C6. Keep them in the data, refuse them in `CanHire`. |
| Salary per minute, L1 | miner 15, smelter 25, forger 30, operator 15, transporter 10, loader 10, builder 12 ($). Each promotion level multiplies the salary by **1.25**. |
| Payday | Every **60 s of factory time** (use `FactoryClock`, as production does). Pay = the sum of salaries of all workers, strikers included. |
| Strike | If money can't pay the whole payroll, pay none of it. The **newest** workers strike until the rest can be paid; pay the rest. A striking worker doesn't work. At each payday, strikers return newest-last if the money covers them too. Nobody quits. |
| Hire | Needs a free **bed** and money >= (payroll + the new salary): the next payday must be covered. The spec's net-income gate deadlocks the first hire, so C2 uses this cash rule, like the sandbox. |
| Beds | **10** free beds per run, plus **20** per crew quarters, capped at **100** (`crew_base_beds`, `crew_beds_per_quarters`, `crew_cap`). |
| Crew quarters | A new crew-world building, `crew_quarters`: 2x2, **$1,500**, no recipe, no power. Placeholder look: a plain box, like other no-structure buildings. Demolishing it is refused while the beds would drop below the crew size. |
| Promotion | Level 1-5. The fee is **10 paydays of the new salary**, paid at once. It must be affordable and leave the next payday covered. Each level adds **+100% work**: a level-L worker gives L units. |
| Staffing | Each crew building has **2 job slots**. A slot is filled by a worker of the building's role, assigned to it. A building's work multiplier = the sum of its non-striking workers' units. **0 = the building does not run.** 1 unit = today's speed, so one L1 worker runs it as now, and two L1 workers run it at 2x. |
| Building role | The role is decided by what the building is doing: Metal Harvester = miner. Materials Forge: smelter while its recipe is `iron_oxide` or `aluminium_ingot`, forger otherwise. Component Fabricator = forger. Put this in data: `crew_role` on each crew recipe, with harvester collection recipes = miner (role per the sim's CHAIN). A worker on a slot whose role no longer matches (recipe changed) counts 0 until reassigned or retrained. |
| Retraining | At the crew cap (no free bed), a worker can be **retrained** to another role for free, keeping its level and dropping its post. Under the cap it costs nothing either: C2 has no retraining fee. |
| Fire | A worker can be dismissed at any time, freeing the bed. No refund. |
| Prestige | Workers, posts, the payday timer and strikes are run-scoped (`currentRun`) and reset. |
| Offline / other world live | Payroll runs only while the crew world is live. Offline and in other worlds: no payday, no production (C9 adds the snapshot). |

## Work

1. **Data.**
   - `game_config`: `crew_payday_seconds`, `crew_salary_growth`, `crew_promo_paydays`, `crew_promo_effect`,
     `crew_max_level`, `crew_slots_per_building`, `crew_base_beds`, `crew_beds_per_quarters`, `crew_cap`.
   - `crew_roles`: an array of `{id, salary, hireable}`.
   - `crew_role` on each crew recipe.
   - The new `crew_quarters` building (world Engineering, `money_cost` 1500; add it to `crew_money.py`'s
     `BUILDING_COSTS`).
   - Import all of it: `CrewRoleSO` or a plain array on the config asset, whichever fits the importer best.
2. **Pure rules: `CrewRules` (static, no Unity, fully unit-tested).**
   - `Salary(role, level)`, `Payroll(roster)`, `Beds(quartersCount)`, `CanHire`, `PromotionFee`, `CanPromote`.
   - `Payday(roster, money)`: returns the money after pay and the striker set, newest-first.
   - `WorkUnits(workersOnBuilding, role)`.
   - Mirror `EngSim`'s behaviour where it fits.
3. **Save.** `currentRun.crew` (a list of `CrewWorkerSaveData { int id; string role; int level; int postPosKey (-1 =
   none); bool striking; }`), `currentRun.crewNextId` and `currentRun.paydayTimer`. Use whatever building identity the
   grid save already uses for a building's position (see `ManagerAssignmentEntry.buildingPosKey`, removed in C1, for
   the old pattern). Load and flush through the usual path. An old save loads with an empty crew.
4. **Service: `CrewService`.** Self-bootstrapped like `WorldService` (no scene wiring), or placed the way
   `WorldTaskService` is; follow the existing pattern.
   - It holds the roster. On a world switch and on load it is live only in the crew world.
   - API: `Hire(role)`, `Fire(id)`, `Promote(id)`, `Assign(id, buildingPosKey)`, `Unassign(id)`, `Retrain(id, role)`.
     Each returns a result enum with the refusal reason (`NoBed`, `CantCoverPayday`, `NotHireable`, `MaxLevel`,
     `SlotsFull`, `WrongRole`, ...).
   - `OnRosterChanged`.
   - The payday tick uses factory time.
   - When a building is demolished, its workers lose their post. Hook the existing demolish path.
5. **ECS hook.**
   - A `CrewStaff { float WorkMult; }` component on crew-world buildings, written by `CrewService` whenever the roster,
     strikes, recipes or buildings change.
   - `ProductionSystem` and `CollectorSystem`: where a building has `CrewStaff`, a `WorkMult` of 0 means it doesn't
     run (no progress, no harvest), otherwise speed x `WorkMult`.
   - Buildings outside the crew world never get the component, so nothing else changes.
   - Check how the idle snapshot reads speed; the crew snapshot is already empty (C2b).
6. **Dev console:** `crew hire <role>`, `crew fire <id>`, `crew promote <id>`, `crew assign <id>` (to the
   inspector-selected building, or by grid x,y), `crew list`, `crew payday` (force one). Add them to the dev console's
   help list, following its existing command pattern.
7. **Docs.**
   - `architecture.md`: CrewService, CrewRules, CrewStaff.
   - `economy-balance.md`: a "Crew payroll" section with the table above.
   - `save-system.md`: the fields.
   - Note the two deviations from the spec (the cash hire gate, and the 10 free beds) as "C2 choices, owner can
     change".

## Tests (EditMode)

- `CrewRulesTests`:
  - salary growth, payroll sum, beds and cap;
  - the hire gate, both refusals and success;
  - the promotion fee and its gate, and max level;
  - payday paid in full;
  - payday short: the newest strike, and the rest are paid exactly;
  - strikers return when covered;
  - work units for L1 x2 and L3 + L1, a wrong-role worker giving 0, and strikers giving 0.
- Building role: the Materials Forge on `iron_oxide` needs a smelter, on `steel` a forger; the harvester needs a miner.
- Data: every crew recipe has a `crew_role`, `crew_quarters` exists with $1,500, and there are 3 hireable roles.
- Save round trip of the crew fields; an old save loads empty.
- ECS: a crew building with `WorkMult` 0 makes no progress, and one with 2 makes double (use the existing
  `ProductionSystem` test fixture pattern).
- `CrewService`: hire, assign and payday on a small seeded roster, without ECS if the service allows it; keep the
  logic in `CrewRules` so it can be tested.

## Rules

- Unity MCP:
  - Always pass `unity_instance="mobile-idle-builder@7e658c20054c636b"`. Never call `set_active_instance`.
  - **Never enter Play mode.** Run EditMode tests only.
  - Run a full baseline first. After C# edits, `refresh_unity` (compile), then prove the compile (the count
    changed).
  - If the Editor stops answering for over 2 minutes, stop and report.
- Don't touch `Assets/Resources/Fonts/Exo2-Bold SDF.asset`. Don't commit, push, or open a PR.
- No em dashes or curly quotes in PowerShell. Use the Grep tool.
- `game_text.py --todo` lists ALL untranslated keys in English. Apply only a dict of the keys you translated, then
  check `git diff --stat` of `es.json`.
- Python checks must exit 0: `crew_money.py --check`, `game_text.py --check`, `research_tracks.py --check`,
  `test_gamedata_pack.py` and `test_gamedata_publish.py`.

## Done when

- [ ] The full EditMode suite passes via MCP, with the counts before and after.
- [ ] A report with:
  - files changed;
  - a worked example: hire 2 miners and 1 smelter from the $2,000 seed. What does payday cost, and what happens if
    money runs short?
  - every place production now reads `CrewStaff`;
  - decisions beyond the brief, and anything unsure.
