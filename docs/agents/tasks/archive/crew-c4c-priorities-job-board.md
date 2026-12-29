# C4c: hauling priorities and the job board view

**Required reading:**
- `docs/agents/README.md`, `architecture.md`, `ui-toolkit.md`, `save-system.md`.
- `tasks/archive/crew-c4b-transporters.md`: CrewJobBoard, CrewHauler, reservations derived from hauls, and the Demon as
  surplus sink.
- `tasks/archive/crew-c2d-crew-panel.md`: the Crew panel and the inspector Crew section, which this extends.

**Status:** done, shipped with the Engineering (crew) world; archived 2026-12-29 (audit #1057). For current behaviour read `docs/agents/crew-world.md`. The status below is history.
**Status at the time:** implemented 2026-12-08 (branch `feat/c4c-crew-priorities`), PR pending. **Size:** M. **Suggested model:** Sonnet (implement), Opus (review).
**Branch:** `feat/c4c-crew-priorities`, from `integration/engineering`. The PR targets `integration/engineering`.

## Why

With transporters carrying everything (C4b), the player needs two things:
- **a way to steer them:** this building first, that one never;
- **a way to see what they're doing:** what's waiting, what's on the move, and whether more transporters are
  needed.

Storage piles were planned here, but the owner moved them to **C5**, with the truck dock and orders (2026-12-08).

## Rules

| | Rule |
|---|---|
| Setting | Every crew building has a hauling priority: **High**, **Normal** (default) or **Off**. The Demon is always Normal and can't be changed. |
| High | Within the same job class (building inputs, surplus), High buildings' needs and surplus are planned before Normal ones. Classes keep their order: inputs before surplus. Distance still breaks ties inside a priority. |
| Off | Transporters ignore the building completely: no deliveries to it, no pickups from it (not for needs, not as surplus). Hauls already under way finish. The building still runs on what it holds. |
| Saved | Run-scoped, in `currentRun.crewPriorities`: a list of `{posKey, priority}`, where only non-Normal entries are stored. Moving a building moves its entry. Demolishing removes it. A prestige clears it with the run. |

## Work

1. **Board.**
   - `CrewJobBoard` takes each building's priority.
   - Sort needs by (class, priority High first, then the board's existing order). Surplus follows the same rule.
   - Off buildings post no needs, and are never a source or a surplus origin.
   - Keep it pure, and extend its tests.
2. **Service and save.**
   - `CrewService.SetPriority(posKey, p)` / `GetPriority(posKey)`.
   - Save the field.
   - Hook the move and demolish paths that C4a and C4b already hook (`BuildingPlacer.MoveBuilding`,
     `DeconstructController.RemoveBuilding`).
3. **Inspector.**
   - In the crew building's Crew section (C2d), a 3-way segmented toggle: High / Normal / Off.
   - Off shows a short note: "Transporters ignore this building."
   - Follow `ui-toolkit.md`, and grep for the UXML and USS actually loaded.
4. **Job board view, in the Crew panel.**
   - Add a **Jobs** section (or tab, whichever fits the panel), refreshed once a second while open:
     - **Summary line:** "N transporters: X busy, Y idle. Z jobs waiting." When jobs wait and no transporter is idle:
       "Hire more transporters to keep up."
     - **Waiting:** the open needs in board order. Each row shows the building name and its priority badge, the item
       icon and name, how many are wanted, and how many are on the way. Cap at 20 rows, then "+N more".
     - **Moving:** each active haul. Each row shows the transporter number, the item icon with its qty, from → to,
       and the phase ("to pickup" / "delivering"), or "?" when Confused.
   - Build the rows from a **pure view-model** (`CrewJobView.Build(board snapshot, hauls, names)`) so it can be
     tested. The UI only renders it.
5. **Strings:** all through `Loc.Ui`, with Spanish. Follow the apply rule below.
6. **Docs:**
   - `economy-balance.md`: the priority rules in "Crew logistics".
   - `ui-toolkit.md`: the toggle and the Jobs section.
   - `save-system.md`: the field.
   - The spec moves storage piles to C5. Note this in `docs/agents/tasks/archive/crew-c4b-transporters.md`'s follow-ups, not
     the spec.

## Tests (EditMode)

- **The board:**
  - a High building's input need is planned before a nearer Normal one;
  - High surplus goes before Normal surplus;
  - inputs still come before any surplus;
  - an Off building gets no deliveries, and its output is never picked up (for a need or as surplus);
  - a haul already under way to a building that turns Off still finishes;
  - the Demon is always Normal.
- **Service and save:**
  - set and get;
  - Normal isn't stored;
  - a save round trip;
  - a move keeps the setting at the new key;
  - demolish removes it;
  - a prestige clears it.
- **The view-model:**
  - the summary numbers;
  - the "hire more" line only when jobs wait with no idle transporter;
  - row order matches the board;
  - the 20-row cap with "+N more";
  - Confused shows "?".
- If the project has UXML structure tests, add the new element names.

## Rules

- Unity MCP:
  - Always pass `unity_instance="mobile-idle-builder@7e658c20054c636b"`. Never call `set_active_instance`.
  - **Never enter Play mode.** Run EditMode tests only.
  - Run a full baseline first. After C# or data edits, refresh with a compile, then prove the compile (the count
    changed).
  - If the Editor stops answering for over 2 minutes, stop and report.
  - If `CloudReconcileTests` fails with "recipe_knowledge.json DirectoryNotFound", force a script reload
    (`refresh_unity` with `mode: force` and a compile) and rerun.
- Don't touch `Assets/Resources/Fonts/Exo2-Bold SDF.asset`. Don't commit, push or open a PR.
- No em dashes or curly quotes in PowerShell. Use the Grep tool.
- `game_text.py --todo` lists ALL untranslated keys in English. Apply only a dict of the keys you translated, then check
  `git diff --stat` of `es.json`. Reuse the existing Spanish terms: Transportista, Tripulación, Demonio de Maxwell.
- **Python checks must exit 0:** `crew_money.py --check`, `localization/game_text.py --check`, `research_tracks.py
  --check`, `test_gamedata_pack.py` and `test_gamedata_publish.py`.
- The UI can't be seen without Play mode: use no fixed heights that clip, and list what the owner should look at.

## Done when

- [ ] The full EditMode suite passes via MCP, with the counts before and after.
- [ ] A report with:
  - files changed;
  - the UXML and USS element names;
  - a visual checklist for the owner;
  - decisions beyond the brief, and anything unsure.
