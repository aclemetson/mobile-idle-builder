# Engineering world (the crew): handoff

**Status:** history: the Engineering (crew) world this handoff started has shipped; archived 2026-12-29 (audit #1057). Read `docs/agents/crew-world.md` instead.

**Purpose:** everything a fresh session needs to carry on with the Engineering world, with no earlier chat. Read this
first, then the spec. Last updated 2026-12-08 (implementation kickoff).

**Read in this order:**
1. This file.
2. `docs/agents/tasks/archive/feature-metallurgy-workers.md`: the spec. The name is historical, and it now covers the whole
   Engineering world. Its "One world" and "Sandbox scene" sections are the newest.
3. `docs/agents/tasks/crew-c0-spike-results.md`: the C0 spike (on `feat/engineering-sandbox` / PR #843).
4. `docs/agents/tasks/archive/crew-c1-managers-removal.md`: the C1 impact map.
5. `docs/launch-schedule.html`: task c2, plus milestone m7 and task c13.

All of these live on branch **`docs/crew-plan`** (not merged anywhere; the owner said commit without a PR). Read
them with `git show origin/docs/crew-plan:<path>`.

**Where Engineering code goes (owner, 2026-12-08):** every Engineering PR targets **`integration/engineering`**. It
was cut from `release/0.6` and is merged into the release later, as one piece. Never target the dated
`integration/<date>` branches or `release/*` with Engineering work. Keep the branch current by merging
`release/0.6` into it now and then. On a version conflict, take the base's `ProjectSettings.asset` and bump.

---

## 1. What the Engineering world is

**One crew world, Engineering.** It replaces today's Metallurgy and Engineering worlds: you start with metalworking
and end by building the megastructure (the Dyson Sphere). Physics, Chemistry and Biology stay as they are: nature,
entropy, belts, fields. In Engineering, **humans build things**. You run a company: hire a crew, pay wages from what
your trucks earn, keep the plant powered and in repair. Every worker is visible and walks the map.

### Owner decisions (all confirmed)

| Date | Decision |
|---|---|
| 12-07 | **Money ($)** is the crew world's currency, earned from truck orders. Research and Improvements cost money. Prestige comes from **lifetime money earned** (a net-worth calculation). |
| 12-07 | **Workers and pay:** roles are miner, smelter, forger, operator, transporter, loader, builder. Salaries are paid every **60 s payday**, shown by a wheel timer in a HUD corner. Hiring needs a steady income. Promotions (levels 1-5, different uniforms) raise pay and work. If a payday is missed the crew **strikes until paid**, and nobody quits. Workers need pay only. Workers do **not** survive a prestige. |
| 12-07 | **Logistics:** transporters replace belts. They walk the shortest path around obstacles, and with no path they stand **confused**, with a "?" over the head. An automatic **job board** decides what they carry, with per-building priority. |
| 12-07 | **Power and builders:** buildings need power from a **coal generator** that needs operators. Builders construct buildings and put up **power poles** (limited reach; every building must be connected). They also maintain buildings that **wear**, with one Build/Maintain toggle per builder. The wear rate depends on Improvements research. |
| 12-07 | **Trucks** wait at the map edge and replace the Demon. Transporters bring stock, loaders load it, and the truck pays for its order. Trucks **wait (no deadlines)**. More loaders unlock more truck bays. |
| 12-07 | **Ore veins:** a few base veins sit on the map, undeletable. The player can tap one to sell raw ore when short of cash. The **seed grant** is set by the economy scaling. |
| 12-07 | **Managers are removed from every world** (C1). The prestige currency then goes to prestige-shop upgrades only. **No save migration** is needed for the crew world (only testers have been in it). |
| 12-07 | **Worker look: concept A+**, a smooth chunky toy of about 2.0-2.25k tris. Hat colour shows the role, and uniforms 1-5 show the promotion. Animation and LODs are done (concepts). |
| 12-07 | **Slow transporters:** 0.2 tiles/s, matching the walk animation. A **hand cart** carries 8. |
| 12-07 | **Crew about 100, not 200:** the cap comes from beds in **crew quarters**, and retraining at the cap is free and keeps the level. |
| 12-07 | **Research needs delivered goods:** money plus goods worth 10% of its cost, delivered to the lab. The goods are the newest product of the step before. |
| 12-08 | **One combined world** (this file's subject): metalworking first, the megastructure last. |
| 12-08 | **Not in the betas:** testers play up through Biology (the entropy worlds). Engineering lands for the **second test phase, the soft launch**, and must be in by global launch. It is the one exception to the content lock (see section 6). |

### Confirmed 2026-12-08 (were proposals)

- The crew builds the megastructure: haulers deliver each stage's parts to a site, then builders put the stage up.
  Stage rewards stay as they are.
- Roles stay at 7 (forgers run the assembly lines).
- **The ecosystem item** (Biology) is the one cross-world input to a Dyson node; a supply truck brings it from
  Biology's stock.
- 2-3 assembly buildings (Assembly Line, Clean Room, Antimatter Lab) plus the megastructure site, with concepts first.
- Testers' Metallurgy and Engineering progress is reset on load, not migrated.
- **C1:** full refund of every ✦ spent on managers (hires + stars), by lowering `prestigeCurrencySpent`, with a
  one-time notice and a telemetry event. No compensation for the lost boost in C1; a balance PR re-tunes from
  `prestige_plan.py` numbers afterwards.

### How the work is chunked (2026-12-08)

Small chunks, each with a task file and a suggested model: Opus for save safety and design, Sonnet for the bulk of
the implementation, Haiku for mechanical docs sweeps. Opus reviews every chunk before it is committed.

| Chunk | Task file | Model | Base |
|---|---|---|---|
| c13 hide crew worlds | `c13-hide-crew-worlds.md` | Sonnet | PR #847 into `integration/engineering` |
| C1a refund migration | `crew-c1a-manager-refund.md` | Opus | `feat/c1-managers-out` into `integration/engineering` |
| C1b code out | `crew-c1b-managers-code-out.md` | Sonnet | same branch |
| C1c data, scripts, docs | `crew-c1c-managers-data-docs.md` | Haiku/Sonnet | same branch |
| Sim C11 groundwork | (to write) | Sonnet | `docs/crew-plan` |

**Every chunk, c13 and C1 included, targets `integration/engineering`** (owner, 2026-12-08). Because c13 and C1
must be in the closed-beta build, `integration/engineering` (or at least those two) has to reach `release/0.6`
before 2027-01-18.

**Editor rule (c13):** `engineering.enabled` is `false` in every Remote Config environment; the Unity Editor always
reads it as on (`#if UNITY_EDITOR` in `FeatureFlags.EngineeringEnabled`), so the crew worlds stay workable in
GameScene. Tests pin it with `FeatureFlags.EngineeringEnabledOverride`.

---

## 2. The chain (game data `Assets/Data/game_data.json`)

**Metalworking:** these are the crew sim's `CHAIN` (`scripts/crew_sim/crew_sim.py`). Some game recipes are split in
two (new items pig iron, alumina, copper, silicon).

| Research (goods it needs) | Unlocks |
|---|---|
| start | harvester: hematite, coal, silica |
| Base Metal Ores (168 hematite) | harvester: bauxite, chalcopyrite, rutile |
| Roasting (80 chalcopyrite) | roaster: iron oxide (2 hematite) |
| Steelmaking (39 iron oxide) | blast furnace: pig iron (3 iron oxide + coal); steel mill: steel |
| Electrolysis (8 steel) | refinery: alumina; electrolysis cell: aluminium ingot; copper smelter: copper; wire mill: copper wire |
| Light Alloys (28 aluminium ingot) | alloy forge: titanium alloy (2 rutile + Al ingot), carbon fibre (4 coal) |
| Semiconductors (15 titanium alloy) | silicon furnace: silicon (4 silica + coal); fab: semiconductor wafer, aerogel (3 silica) |
| Superconductors (14 wafer) | alloy forge: superconductor (2 copper wire + Ti alloy) |
| Metamaterials (7 superconductor) | alloy forge: metamaterial (2 superconductor + 2 wafer) |

**Engineering** (game data, `world_engineering`; in the sim since C11a and the sandbox since C11b, PR #854):

| Item | Made from | Craft |
|---|---|---|
| circuit_board | 1 semiconductor_wafer + 2 copper_wire | 1800 s |
| plasma_containment_ring | 2 superconductor + 2 titanium_alloy | 2400 s |
| orbital_frame | 3 titanium_alloy + 2 carbon_fiber + 2 steel | 3600 s |
| quantum_processor | 2 circuit_board + 1 superconductor | 2400 s |
| antimatter_cell | 1 plasma_containment_ring + 2 aerogel | 3600 s |
| graviton_lens | 2 metamaterial + 1 quantum_processor | 5400 s |
| dyson_node | graviton_lens + orbital_frame + antimatter_cell + **ecosystem** | 7200 s |

The Engineering research is Circuitry, Containment, Structures, Antimatter, Gravitics, then Dyson Engineering, plus
grid_expansion_engineering_1-4. The megastructure is `megastructure.dyson_sphere` in game data, required research
`dyson_engineering`. Its 5 stages:

| Stage | Cost | Reward |
|---|---|---|
| Scaffold Ring | 10 nodes | output +0.1 |
| Support Lattice | 25 nodes + 5 frames | speed +0.1 |
| Inner Shell | 50 nodes + 20 frames + 2 lenses | output +0.25 |
| Stabilizer Array | 40 frames + 10 lenses | speed +0.25 |
| Stellar Engine | 100 nodes + 80 frames + 30 lenses | prestige gain +1.0 |

Today both worlds unlock by delivery tasks: Biology's stages open Metallurgy, and Metallurgy's open Engineering
(`more_world_tasks`). The worlds are `world_metallurgy` (site_foundry) and `world_engineering` (site_assembly).

---

## 3. The tuned numbers (crew sim, 2026-12-07)

Tuned in **`scripts/crew_sim/crew_sim.py`** (Python) with a line-for-line JS mirror, `crew_sim_engine.js`.
- **Page:** `crew_sim.html`, built from `crew_sim_template.html`. Published artifact:
  https://claude.ai/artifact/NGsTgE7tmvGZwXeZo8uwjJ (slug `ac472a5a-f6ca-46f7-8370-598161be6bfd`, private to the owner).
  To republish: copy the html to the scratchpad as `index.html`, run `list_files`, then `publish_files` with
  `base_version`.
- **Run:** `python crew_sim.py` (writes `baseline.json` + the page). **Never `--quick`**: it overwrites
  `baseline.json` with an empty sensitivity table.
- **Parity:** `python check_parity.py`, which needs node. Expect a worst difference of 0.000% on 78 cases (6 targets x 13 variants: electrolysis, superconductors, antimatter, gravitics, dyson_engineering and the megastructure run, which also compares every stage time).

**Key settings** (the defaults in `PARAMS`; everything not fixed by the plan is marked "assumed" and is a slider):

| Setting | Value |
|---|---|
| Crew limit (crewCap) | 100 |
| Work per worker (workRate) | 2.0 |
| Promotion | +100% work per level, fee 10 paydays |
| Hand cart (tCapacity) | 8 |
| Walk speed (tSpeed) | 0.2 tiles/s |
| Value bonus per chain step (depthBonus) | +30% |
| Research goods (goodsShare) | 10% of the research cost |
| Start making goods (goodsStartAt) | 0.2 of the research cost |
| Prestige conversion (prestigeConv) | 3000 e per $ |
| Seed grant | $2000 |
| Payday | 60 s |
| Salaries, $ per payday (L1) | miner 15, smelter 25, forger 30, operator 15, transporter 10, loader 10, builder 12 (x1.25 a level) |

**Result vs today** (Metallurgy runs 30 and 31 in `prestige_plan.py`):

| | Crew sim | Today |
|---|---|---|
| First prestige | 3h 11m | 3h 12m |
| Superconductors run | 5h 05m | 4h 53m |
| Crew | 100 | |
| Strikes | 0 | |
| Stars | 31 and 61 | 30 and 57 |

The crew at the first prestige is 25 miners, 24 smelters, 9 forgers, 2 operators, 33 transporters, 4 loaders and
3 builders.

**What the model taught us:**
- Salaries never limit the crew size; the player hires whatever pays back. Only an explicit cap does.
- Timing is set by the research timers (36 min each).
- A greedy player can't make goods. The sim's `planner=1` player plans whole chains: goods for the next research
  first, then the best $ per worker-second.
- Each research waits about 1-2 min for its goods, which only exist once the step before unlocks them. That is
  intended.

---

## 4. Code that exists

| Where | What | State |
|---|---|---|
| `feat/crew-c0-spike` (in PR #843) | C0 spike: flow fields (Burst), ECS walking agents, A+ worker meshes, `CrewInstanced` shader, `Assets/Scenes/Dev/CrewSpike.unity`, dev console `crew test` (phone benchmark) | Spike verdict GO in the Editor; **phone test pending** (owner) |
| `feat/engineering-sandbox` = **PR #843** into `integration/engineering` | Spike + the **Engineering sandbox** | Open; 3320/3320 EditMode pass locally |
| `docs/crew-plan` | Spec, C1 impact map, schedule rows, crew sim, `export_sandbox.py`, Blender worker scripts (`scripts/crew_workers/`) | Pushed, no PR |
| `feat/metallurgy-forge-glow` = **PR #839** into `integration/engineering` | Metallurgy look (Forge glow items, crucible forge, screw drill, ore seams) | Open; the item looks carry into Engineering |

### The sandbox (`Assets/Scenes/Dev/EngineeringSandbox.unity`)

It plays the crew economy without the game: no save, services or game singletons.
- **Editor:** open the scene and press Play; dev scenes play on their own.
- **Phone:** type `engineering` in the dev console, close the app and reopen it (one launch only). `crew test cancel`
  clears a pending boot.

**Files** (`Assets/Scripts/Engineering/`, namespace `MobileIdleBuilder.Engineering`):
- **`EngData.cs`:** loads `Resources/Engineering/engineering_sandbox.json` with JsonUtility. That file is written by
  `scripts/crew_sim/export_sandbox.py` from the crew sim's defaults. **Rerun the export after changing the sim.**
- **`EngSim.cs`:** the model, plain C# with no Unity calls, tested headless. It holds:
  - Map: 30x22 tiles of Ground, Vein, Rock or Building. The camp (dock, lab, quarters) sits by the east edge with the
    starting ores close by, because haulers are slow.
  - `EngBuilding`: In/Out stock, Incoming/Outgoing reservations, Staff, an entrance cell below the footprint's left
    column.
  - `EngWorker`: role, level, post, state Idle/Walking/Working/Confused, position, and haul fields.
  - `EngTruck`, plus money, payday, strike, power, research and the job board.
  - `Advance(dt)` runs steps of at most 0.1 s in this order: Payday, Power, Produce, Research, Trucking, JobBoard
    (every 0.5 s), then each worker's Act.
  - Pathing is a managed Dijkstra field per target cell (8 neighbours, no corner cutting), cached until the map changes.
- **`EngineeringSandboxController.cs`:** draws with `Graphics.RenderMeshInstanced`, one material per colour, using
  `CrewMeshes.Worker(2)` (A+), boxes and the "?" glyph. Input uses the Input System's `Pointer` and `Touchscreen`:
  tap, drag to pan, pinch or wheel to zoom. The UI is IMGUI: a top bar, tabs (Build, Crew, Research, Trucks, Log) and
  a building inspector.
- **`Assets/Scripts/Tests/EngSimTests.cs`:** 9 tests covering data consistency, reachability, the first 30 minutes
  (build, mine, haul, sell), research needing goods, haulers delivering goods, strikes, beds, the confused state and
  promotion.

**Rules the sandbox uses** (and where it differs from the plan):
- **Hiring:** needs a free bed (20 per quarters, up to 100) and cash for payroll plus the new salary. The plan's
  "steady income" gate is simplified to this.
- **Transporter promotion:** raises the carry amount (8 x work multiplier), not the walk speed. This is a sandbox
  choice.
- **Job board priority:** lab goods, megastructure stage parts, generator coal (stocks to 10), building inputs (stock to
  max(5, 2 x qty)), truck orders, then surplus output to the dock. Sphere parts are never sent to the dock.
- **Lab hauling:** Auto starts once cash reaches 0.2 x the research cost plus 2 paydays of payroll, as in the sim. It
  can also be set to Now or Hold.
- **Trucks:** they order what the company makes. Goods at the dock that no order wants sell at 80% on payday.
- **Power:** one shared pool. Supply is 200 eV per operator x level; furnaces draw 100, electrolysis 300, the Antimatter
  Lab 500 (`drawEVAntimatter`). Coal burns at 0.3 per 100 eV per minute. Low power slows powered buildings.
- **Assembly buildings (C11b):** Assembly Line 3x2, Clean Room 2x2, Antimatter Lab 2x2, staffed by forgers. The
  research list is kept in order (not a tree).
- **Supply truck:** starts once dyson_node is unlocked; it leaves when the dock's ecosystem stock plus unloading is at
  most `supplyBatch`/2, arrives after `supplyTrip` s, charges `supplyBatch x supplyPrice x price(ecosystem)` on arrival
  (waits if cash < cost + payroll; the sim charges on departure). Loaders unload it into the dock; haulers take it on.
- **Megastructure site:** a 4x4 `megasite` (cost 0, placeholder), unlocked by `dyson_engineering`, one only, put up by
  builders. The current stage's missing parts come on the job board; with all parts on site, free builders spend
  `stageBuildWork` builder-seconds (work multiplier applies), then the next stage starts. Output and Speed rewards
  multiply crafting progress; PrestigeGainMultiplier is only stored.
- **While the sphere goes up:** a building stops at `outCap` plus that item's sphere parts still needed; sphere parts are
  not sold. Known gap: parts already at the dock are held but never hauled to the site.
- **Dev:** "Skip to Engineering" (Research tab, debug builds) researches to superconductors and grants cash and inputs.
- **Walk speed:** builders and the other roles walk at 2x the hauler speed.
- **Strikes:** on strike, nobody moves. Tapping veins is the way out.
- **Not in it yet:** power poles, wear and maintenance, heat, per-building priorities, upgrades, prestige (the
  prestige-gain reward is only stored), and real building models.

---

## 5. Phases (spec "Phases")

| Phase | Content | Estimate |
|---|---|---|
| **C0 Spike** | Done; phone test pending | 1 wk |
| C1 Managers out | Every world, one PR. Must land before the **closed beta (2027-01-18)**, because testers play the entropy worlds. Impact map: `crew-c1-managers-removal.md`. Needs the owner's refund answer. | 1 wk |
| C2 Money + payroll | | 2 wk |
| C3 Buildings + chain | | 2 wk |
| C4 Agents + job board | | 3 wk |
| C5 Trucks + research goods | | 1 wk |
| C6 Power + builders + wear | | 2.5 wk |
| C7 Heat | | 1 wk |
| C8 Worker art | Parallel | 2 wk |
| C9 Offline | | 1 wk |
| **C11 One world** | Merge Metallurgy into Engineering; assembly buildings and the 7 recipes; Engineering research with goods; megastructure site; supply truck; sim and sandbox extended | 2 wk |
| C10 Finish | Balance, tutorial, intro EN + ES, perf | 2 wk |

That is about 20.5 weeks of work, or about 18.5 with the art in parallel.

---

## 6. Schedule (`docs/launch-schedule.html`, 2026-12-08)

- **Open beta (2027-02-22) tests up through Biology only.** Metallurgy and Engineering are hidden in beta builds:
  task **c13**, a small flag change before the closed beta.
- **c2 runs 2026-12-09 to 2027-04-16** (about 18 weeks, with reduced capacity 21 Dec to 1 Jan).
- **The world goes on (milestone m7) in the soft-launch build of 2027-04-19.** It is tested in the soft launch
  (2027-04-05 to 05-14) and must be solid by the global RC (05-17). Global launch is 05-27.
- **The content-lock exception:** the content lock (2027-03-26) holds for everything else. The Engineering world is the
  one feature that lands after it, behind its flag. CLAUDE.md says so too.
- **Cut line at the content lock (03-26):** if agents, job board, trucks, power and builders (C4-C6) are not in by
  then, Engineering ships as the first update after global launch.
- **Heat (C7):** with the extra 3 weeks, Heat stays in. It is the first thing to cut if C11 or C10 run long.

---

## 7. Next steps, in order

1. **Owner:** run `crew test` on the phone (from PR #843's build). (Proposals and the C1 refund were confirmed
   2026-12-08.)
2. **Merge PRs #843 and #839 into `integration/engineering`** once CI is green. Check each base first with
   `gh pr view N --json baseRefName`. The second one to merge will conflict on the version: take the base's file and
   bump.
3. **c13:** hide Metallurgy and Engineering in beta builds. A remote flag, default off; the Biology "Path to ..."
   delivery stage stays hidden. Do it before 2027-01-18.
4. **C1 managers removal:** follow `crew-c1-managers-removal.md` (migration first, then deletions). Before the closed
   beta.
5. **Extend the crew sim to the whole world (C11 groundwork): done (C11a, 2026-12-08).** Kept for reference:
   - Add the 7 Engineering recipes and the research to `CHAIN`, `RESEARCH_ORDER` and `RESEARCH_GOODS`.
   - Treat the megastructure stages as end goals, and use today's Engineering runs in `prestige_plan.PLAN` as targets.
   - Keep JS parity, rebuild the page and republish the artifact.
   - Then rerun `export_sandbox.py`, and add the assembly buildings and a megastructure site to the sandbox.
6. **Then C2 onward in the real game.** The sandbox's `EngSim` rules are the reference for behaviour. The game version
   uses ECS: the spike's Burst flow fields and agents, and the job board as a system.

---

## 8. Working notes (environment gotchas)

- **Worktrees:**
  - `E:\Programming\unity\mobile-idle-builder-labs` is on `feat/engineering-sandbox`. Unity has it open as instance
    `mobile-idle-builder-labs@0b1ec877b8023f20`; call `set_active_instance` first, because two Editors share the MCP
    server.
  - The main dir `E:\Programming\unity\mobile-idle-builder` is on other work (`fix/chem-playthrough`) with owner WIP.
- **Commits to `docs/crew-plan`** use plumbing, never a checkout:
  1. Point `GIT_INDEX_FILE` at a temporary file.
  2. `git read-tree origin/docs/crew-plan`.
  3. `git hash-object -w <file>`.
  4. `git update-index --add --cacheinfo 100644,<sha>,<path>`.
  5. `git write-tree`, then `git commit-tree <tree> -p origin/docs/crew-plan -F msg`.
  6. `git push origin <commit>:refs/heads/docs/crew-plan`.
- **Never commit** `Assets/Resources/Fonts/Exo2-Bold SDF.asset`. It is always dirty, and it is owner/TMP churn.
- **Media stays local:** renders and clips go in `renders/`, never in git.
- **Versions:** every commit bumps the version (pre-commit hook). On a version conflict when merging integration, take
  integration's `ProjectSettings.asset` and run `scripts/bump-version.ps1`.
- **MCP `execute_code`** only has CodeDom (C# 6): no dynamic, no local functions, full type names. A long
  `Advance()` can make the call return null while it still ran, so check the state afterwards.
- **Shell:** `rtk grep` has no `rg` and falls back. Prefer the Grep tool. Write Python edit scripts with heredocs
  using `<<'EOF'`.
- **Tests:**
  - Run the EditMode suite through MCP `run_tests` (EditMode is the full suite; never PlayMode through MCP).
  - Stop Play first.
  - After a failed compile the DLLs are stale: check the console for `error CS` before trusting a pass.
- **Spec name:** the file is still `feature-metallurgy-workers.md`, to keep links working. Read "Metallurgy" there as
  the crew world (Engineering).
- **Memory:** `project_metallurgy_workers.md` in the agent memory has the decision log.
