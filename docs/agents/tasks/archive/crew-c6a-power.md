# C6a: crew power: the coal plant, operators and poles

**Required reading:**
- `docs/agents/README.md`, `architecture.md`, `ecs-patterns.md`, `save-system.md`, `ui-toolkit.md`.
- `economy-balance.md` "Power" (the static-per-level model), and the proximity power grid code: `PowerGridSystem`,
  per-network eV pools (#831), and how sources, relays (`power_relay`), influence and link radii work.
- `tasks/archive/crew-c5a-trucks-dock.md` (base buildings) and `tasks/archive/crew-c4b-transporters.md` (job board classes).
- In the sandbox, `Assets/Scripts/Engineering/EngSim.cs`: `Power` (supply, demand, ratio, coal burn), the generator
  posts, `PrioCoal` in `JobBoard`, and `Produce` (power ratio x work).
- On branch `docs/crew-plan`, in `docs/agents/tasks/archive/feature-metallurgy-workers.md`, the section "Power".

**Status:** done, shipped with the Engineering (crew) world; archived 2026-12-29 (audit #1057). For current behaviour read `docs/agents/crew-world.md`. The status below is history.
**Status at the time:** implemented 2026-12-08 on `feat/c6a-crew-power` (PR pending review). The crew path reads `recipes[].crew_power` (not `requires_power`); see `economy-balance.md` "Crew power". **Size:** L. **Suggested model:** Sonnet (implement), Opus (review).
**Branch:** `feat/c6a-crew-power`, stacked on `feat/c5b-crew-research-goods`. The PR targets `integration/engineering`;
when the branches below it merge, sync this one with a no-change merge.

## Why

Furnaces need power. In the crew world, power is people and coal: a coal plant makes power only while operators
staff it and transporters keep it fed, and poles carry the power to the buildings.

C6 is split:
- **C6a (this):** power.
- **C6b:** construction sites and builders.
- **C6c:** wear and maintenance.

## Rules (crew sim defaults, constants in `game_config`)

| | Rule |
|---|---|
| Plant | `coal_power_plant`: 2x2 crew power source, site role **operator**, `crew_plant_slots` **3** slots. **The first is a free base building** (`base_buildings` on `site_foundry`, placed like the dock and lab: not over the dock (14..16, 3..4), the lab (14..15, 6..7), the veins at y 8 or the spawn (10,3)). More plants are placeable for `crew_plant_cost` **$5,000**. It can't be moved or demolished; extras can. |
| Supply | A plant makes `crew_ev_per_operator` **200** eV x the sum of its **arrived**, non-striking operators' level multipliers, and only while it holds coal. |
| Coal | Burned at `crew_coal_use` **0.3** coal per 100 eV **used** per minute (EngSim: min(supply, demand)), spread over the network's plants with coal. Transporters keep each staffed plant at 10 coal (`PrioCoal`, after lab goods and before building inputs). Coal comes from harvesters and piles. |
| Draw | Each crew recipe has a power class from the sim's chain: 0 none, 1 = `crew_draw_ev` **100**, 2 = `crew_draw_ev_electro` **300** (electrolysis), 3 = `crew_draw_ev_antimatter` **500**. Write it on recipes as `crew_power` with `crew_money.py` from the sim's `CHAIN`, and check it. A building draws only while it is **working** (has its inputs and staff). Harvesters and the Component Fabricator follow the sim's classes. |
| Networks | Reuse the proximity grid: plants are sources, `power_pole` is the relay (1x1, **$300** placeholder, crew world only, influence and link radii like `power_relay`), and consumers are powered when inside a source's or a pole's influence on a network. |
| Ratio | Per network: ratio = min(1, supply / demand). A powered crew building's speed is x ratio. A crew building with a power class that sits on no network, or on one with 0 supply, doesn't run ("no power"). Mirror `EngSim.Produce`: `work x ratio`. |
| Roles | `operator` becomes hireable ($15 at L1, C2c's table). |
| Other worlds | Physics power is unchanged. The crew path is used only while the crew world is live. |

## Work

1. **Data:**
   - the constants and `crew_plant_slots`;
   - `coal_power_plant` (structure placeholder) and `power_pole`;
   - the plant's `base_buildings` entry;
   - `crew_power` on recipes;
   - `operator` hireable;
   - crew buildings with a power class get `requires_power` (or the crew path reads `crew_power`, whichever fits the
     grid code better; say which).
2. **Pure rules:** `CrewPower` (static): supply per plant, demand per network, the ratio, the coal burn per tick, and
   whether a building is powered. Mirror EngSim, per network instead of one shared pool.
3. **System:** compute crew supply and demand per network from the existing grid's connectivity, write the ratio
   where `ProductionSystem` and `CollectorSystem` read speed (alongside `CrewStaff.WorkMult`), and burn coal from the
   plants' input buffers on the main thread (as C4b does for haul drops). It runs only while the crew world is live.
4. **Board:** `PrioCoal` needs for staffed plants (10 - stock - incoming), between lab and inputs.
5. **UI:**
   - The plant's inspector: operators, eV made, coal held, and "no coal" / "no operators".
   - A crew building's inspector: its draw, and the network ratio ("power 64%", or "no power").
   - The Jobs view: a coal badge.
   - Spanish for all of it.
6. **Saves:** plants, poles and coal live in buildings, so they're already saved. Old saves get the base plant.
7. **Docs:**
   - `economy-balance.md`: "Crew power", with a worked example.
   - `architecture.md` and `ecs-patterns.md`.

## Tests (EditMode)

- **`CrewPower`:**
  - supply = 200 x operator levels, only with coal;
  - strikers and walkers give 0;
  - the draw classes;
  - ratio = min(1, s/d);
  - coal burn = min(s, d) / 100 x 0.3 per minute, spread over plants with coal;
  - an unpowered building doesn't run.
- **Board:** coal needs between lab and inputs, and only for staffed plants.
- **Production:** a powered building at ratio 0.5 runs at half speed, and one with no network doesn't run. Use the
  `CrewStaff` test pattern.
- **Data:**
  - `crew_power` matches the sim's chain;
  - the plant is a free base building at its cell;
  - an extra plant costs $5,000;
  - the pole costs $300;
  - `operator` is hireable.
- **Isolation:** Physics power behaves exactly as before. Run the existing power tests.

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

## Done when

- [ ] The full EditMode suite passes via MCP, with the counts before and after.
- [ ] A report with:
  - files changed;
  - the plant's cell;
  - how the crew path plugs into the power grid;
  - a worked example: 1 plant, 2 operators, a Roaster and a Rolling Mill. What's the supply, demand, ratio and coal
    per minute?
  - a visual checklist;
  - decisions beyond the brief, and anything unsure.
