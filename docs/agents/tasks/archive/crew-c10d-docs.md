# C10d: crew world docs and the playtest checklist

**Required reading:** `docs/agents/README.md` (including its Maintenance section), `architecture.md`, and every
`docs/agents/tasks/crew-*.md` brief from C2a to C10a. Treat these briefs as history: the code is the truth when the two
disagree.

**Status:** done, shipped with the Engineering (crew) world; archived 2026-12-29 (audit #1057). For current behaviour read `docs/agents/crew-world.md`. The status below is history.
**Status at the time:** done 2026-12-09. **Size:** M. **Suggested model:** Sonnet (write), Opus (review).
**Branch:** `docs/c10d-crew-docs` from `origin/integration/engineering`. The PR targets `integration/engineering`.
**Docs only:** no C# changes and no data changes. If you find a bug, note it in your report instead of fixing it.

## Why

The crew world (Engineering) was built in about 20 PRs (C1 to C11, C10a). What we know about it sits in the task
briefs, which drift as later phases change earlier rules. Some examples:
- C7 set the walk speed, and C10a changed it.
- The C6b tutorial gate moved into data.
- The Component Fabricator was split into three buildings.
- The Demon is off in the crew world.

A cheap-model agent working on the crew world in C10b or later should read one doc and know where everything is.

## Work

1. **New deep-dive: `docs/agents/crew-world.md`.** Read the code (`CrewService`, `CrewRules`, `CrewMoney`, `CrewHauler`,
   `CrewJobBoard`, `CrewBuild`, `CrewHeat`, `CrewMegasite`, `CrewHintService`, `CrewTutorial`, `CrewIdleAnalyzer`,
   `CrewDevCommands`, the crew UI) and the `game_config` `crew_*` keys. Cover:
   - **The loop:** money, payroll and payday, the hire gate, beds and quarters, roles and levels, promotion.
   - **The map:** base buildings (dock, lab, power plant) and where they are, base veins, piles, the megastructure site.
   - **Jobs:**
     - The job board and its priority order (`Prio*`).
     - Each role's job: miner, smelter and so on, transporter, loader, operator, builder (Build/Maintain).
     - Hauling rules and heat.
   - **Trucks and the dock:** orders, premium, spot sale, the supply truck.
   - **Power, construction, wear and maintenance.**
   - **Research:** research costs money plus goods, and the lab modes (Auto/Now/Hold).
   - **The Dyson Sphere** and how the crew builds it.
   - **Offline:** what `CrewIdleAnalyzer` pays and what it doesn't.
   - **The tutorial** (9 steps, the `crew_sites` flag, `BuildingBuilt`) and the first-time hints.
   - **Saves:** crew save data, `crewWorldVersion` resets, the old-save migrations (Fabricator, tutorial ids).
   - **Dev commands:** every `crew ...` command, one line each.
   - **Constants:** a table of every `crew_*` `game_config` key, its value, and what it does. Generate it from
     `game_data.json`, and say so.
   - **Placeholders waiting for C10b:**
     - Preventive Maintenance prices.
     - The Entropy Surge rate.
     - Offline lifetime money counting net.
     - The heat numbers.
     - Lab goods timing.
     - The Base Metals/Roasting cost against the $2k start.
     - A vein tap counting as the first sale.
   - **Files:** a "where to look" table mapping each topic to the files that handle it.

   Keep it tight: tables and short rules, no history. It is a reference, not a changelog.
2. **README routing:** add a "crew world / Engineering" row to the `docs/agents/README.md` routing table pointing at
   `crew-world.md`, plus whichever other docs a crew task also needs.
3. **Fix drift in the other docs.** Grep `docs/agents/*.md` for crew, Engineering, Metallurgy, Demon, entropy,
   Component Fabricator, `metal_harvester`, managers, walk speed and tutorial, and fix every statement that is now
   wrong about the crew world. Two examples: C10a didn't document the `BuildingBuilt` condition or the `crew_sites`
   step flag in the tutorial section, and nothing mentions `crewHintsSeen` in `save-system.md`. Move long crew detail
   into `crew-world.md` and link to it, and keep other docs short. Update each doc's "Verified against" stamp where
   there is one.
4. **The playtest checklist: `docs/testing/engineering-playtest.html`.** The `PHASES` array lists each phase's checks.
   Make every check true for the game as it is today:
   - Check each check's numbers (prices, timers, positions), names and dev commands against code and data. Every
     command in `cmds` must exist in `CrewDevCommands` (or the console) with that syntax.
   - Fix checks the later phases made out of date: the tutorial (C2-era checks that mention seams, the Demon, entropy
     or the old steps), walk speed, the Fabricator, and construction during the tutorial.
   - Fill in missing `prs` numbers:
     - C2: #858, #859, #861, #862.
     - C3: #867.
     - C4: #868, #869, #870.
     - C5: #871, #872.
     - C6: #873, #874, #877.
     - C9: #879.
     - C7: #881.
     - C11: #884, #886.
     - C10: #887.
   - Add a check for anything a phase shipped that has no check yet.
   - Keep the page's structure, its db shape (`checks/<id>`, `general`) and its existing check **ids**: the owner's
     saved notes are keyed by id. Only add new ids; never rename or remove one. If a check no longer applies, keep its
     id and say so in its text.
   - Keep the style: `see` says what the player should see, in plain words.

## Rules

- Never stage `Assets/Resources/Fonts/Exo2-Bold SDF.asset` or `Assets/_Recovery*`.
- No Play mode, no worktrees. Unity MCP is fine for reading state if you need it, but you shouldn't need it.
- Don't commit or open the PR. Leave the work in the tree and report back with:
  - the files you changed;
  - the drift you fixed, as a list;
  - the playtest checks you changed or added, by id;
  - any bugs or contradictions you found between briefs and code.
