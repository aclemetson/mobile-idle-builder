# C11b: the Engineering chain and the Dyson Sphere in the sandbox

**Required reading:**
- `engineering-world-handoff.md` on branch `docs/crew-plan`, section 4 ("The sandbox"). Read it with
  `git show origin/docs/crew-plan:docs/agents/tasks/archive/engineering-world-handoff.md`.
- `crew-c11a-sim-engineering-chain.md` (the rules the sim uses).
- `Assets/Scripts/Engineering/EngSim.cs`, `EngData.cs`, `EngineeringSandboxController.cs` and
  `Assets/Scripts/Tests/EngSimTests.cs`.

**Status:** done, shipped with the Engineering (crew) world; archived 2026-12-29 (audit #1057). For current behaviour read `docs/agents/crew-world.md`. The status below is history.
**Status at the time:** done 2026-12-08 (Sonnet, Opus-reviewed), 19 EngSimTests. **Size:** M. **Suggested model:** Sonnet (implement), Opus (review).
**Branch:** `feat/c11b-sandbox-engineering`, cut from `integration/engineering`. Its PR goes into `integration/engineering`.

## Why

The crew sim (C11a) now runs the whole world: ore, to the Engineering chain, to the Dyson Sphere built by the crew. The
sandbox scene still stops at metamaterials. C2 onward rebuilds the sandbox's `EngSim` rules in the real game, so those
rules have to cover the Engineering half first, and the owner has to be able to play it.

## What to build

### 1. Data (`export_sandbox.py`, then `engineering_sandbox.json`)

The export script lives on `docs/crew-plan`. The session gives you a scratch copy of the C11a sim to work in.
- Add an `--out <path>` argument, and write to the real `Assets/Resources/Engineering/engineering_sandbox.json`.
- Export what the sim now has:
  - the 7 Engineering recipes and the 3 assembly buildings, with a `LOOK` entry each (assembly_line 3x2, clean_room 2x2,
    antimatter_lab 2x2) and distinct colours;
  - the Engineering research, with its goods;
  - a `megastructure` block: id, name, and the 5 stages (id, name, costs, reward type and value);
  - `megasite`, a building with footprint 4x4, unlocked by `dyson_engineering`;
  - a `supply` block: item `ecosystem`, `supplyPrice`, `supplyBatch`, `supplyTrip`;
  - the tune keys `drawEVAntimatter`, `stageBuildWork` and `outCap`.
- Item prices follow the existing formula. `ecosystem` must be in `items`.
- Every number comes from the sim's `DEFAULTS` or game data. Invent nothing in C#.

### 2. Model (`EngSim.cs`)

- **Assembly buildings:** forgers staff them like any crafting building. The Antimatter Lab draws `drawEVAntimatter`.
- **Research prerequisites:** if the sandbox's research is a list rather than a tree, keep its order; that is enough.
- **Supply truck:**
  - Starts once `dyson_engineering`'s recipe for dyson_node is unlocked (or the first time an `ecosystem` is needed).
  - Every `supplyTrip` seconds it brings `supplyBatch` ecosystems to the dock and charges
    `supplyPrice x price(ecosystem)` each when it arrives.
  - If the cash isn't there, it waits and doesn't come.
  - Loaders unload it: the items go into the dock's stock, and the job board takes them on to assembly lines making
    dyson_node, like any other input.
- **Megastructure site:**
  - Builders put it up like any building. There is one site; the Build tab hides it once it is placed.
  - Its stage needs (the current stage's costs minus what is on site) come on the job board **after lab goods and
    before generator coal**.
  - Once every part is on site, builders not busy constructing spend `stageBuildWork` builder-seconds on the stage
    (with the work multiplier, as in construction).
  - Then the stage completes and the next one starts. Rewards apply at once: OutputMultiplier and SpeedMultiplier
    multiply crafting output and speed, and PrestigeGainMultiplier is only stored, since the sandbox has no prestige.
- **While the sphere is going up** (site placed and stage < 5), the C11a rules apply:
  - A crafting building stops when its output stock reaches `outCap` plus the sphere parts of that item still needed.
  - Sphere parts at the dock are not sold.
- Keep the existing step order. Put the new work in clearly named methods (`Supply`, `MegaSite`).

### 3. Controller (`EngineeringSandboxController.cs`)

- **Build tab:** the new buildings, locked until their research is done.
- **Site inspector:** stage name, parts delivered / needed per item, build progress, and the rewards so far.
- **Top bar:** "Sphere n/5" once the site is placed. The Trucks tab gets a supply truck line (next arrival, stock).
- **Dev-only button "Skip to Engineering" (Research tab):**
  - Completes research up to `superconductors`.
  - Grants cash for 3 assembly buildings plus 10 paydays of payroll.
  - Gives the dock 20 of each Engineering input made before `circuitry`.
  - It exists so the owner can try the new half without playing 5 hours. It changes nothing else.

### 4. Tests (`EngSimTests.cs`, headless, EditMode)

- Data:
  - The 7 recipes are present.
  - Every Engineering recipe's building exists and needs a forger.
  - Research runs on to `dyson_engineering`, and the megastructure has 5 stages.
  - `ecosystem` has a price.
- An assembly line, staffed and powered and given inputs, makes circuit_board.
- The supply truck charges and delivers ecosystem, and waits when cash is short.
- The site:
  - parts hauled to it complete stage 1 once builders spend `stageBuildWork`;
  - the stage 1 reward raises output;
  - stage 5 completes in a set-up state (use helpers to seed stock; don't run hours).
- `outCap` stops a building while the sphere is going up, and doesn't stop it before.
- Sphere parts aren't sold at the dock.
- The existing 9 tests still pass, with no behaviour change before Engineering.

## Rules

- Unity MCP:
  - Always pass `unity_instance="mobile-idle-builder@7e658c20054c636b"`. Never call `set_active_instance`; another
    session uses it.
  - **Never enter Play mode.** It overwrites the owner's cloud save.
  - Run EditMode tests only, never PlayMode.
  - After a C# edit, call `refresh_unity` (compile request), then run `EngSimTests` by group or test name.
  - Prove that compilation happened: the test count must change, or the new tests must be listed. Tests from an old
    DLL can falsely pass.
- Don't touch `Assets/Resources/Fonts/Exo2-Bold SDF.asset`.
- Don't git commit, push, or open a PR. Opus reviews and commits.
- No em dashes or curly quotes in any PowerShell you write. Use the Grep tool for search.
- Update the handoff's sandbox section text in your report (Opus commits it to `docs/crew-plan`). Don't edit
  `docs/crew-plan`.

## Done when

- [ ] `export_sandbox.py --out ...` writes the JSON, and `EngData` loads it (a test proves it).
- [ ] `EngSimTests`: all old and new tests pass in the Editor via MCP, and the count changed as expected.
- [ ] A report with:
  - files changed;
  - the rules you chose wherever this brief left room;
  - the replacement text for the handoff's "Rules the sandbox uses" and "Not in it yet" lines.
