# C2a: one crew world (Metallurgy folded into Engineering)

**Required reading:** `docs/agents/README.md`, `docs/agents/architecture.md`, `docs/agents/chemistry-biology.md`
("Worlds", "World tasks"), `docs/agents/data-pipeline.md`. On branch `docs/crew-plan`, read
`docs/agents/tasks/archive/feature-metallurgy-workers.md`, section "One world: metalworking to megastructures".
**Status:** done, shipped with the Engineering (crew) world; archived 2026-12-29 (audit #1057). For current behaviour read `docs/agents/crew-world.md`. The status below is history.
**Status at the time:** pending. **Size:** M. **Suggested model:** Sonnet (data, code, tests). Opus does the save reset and the
review.
**Branch:** `feat/c2a-one-crew-world`, cut from `integration/engineering`. Its PR goes into `integration/engineering`.

## Why

The owner decided on 2026-12-08 to do the merge first: one crew world, from ore to the Dyson Sphere. The world merge
was planned for C11. It comes first so that money (C2), the new buildings (C3) and everything after are built once, on
the world that ships. Only testers have been in either world, so nothing is migrated: that world's progress resets
(Opus adds this to the save code).

## The decisions (Opus, from the spec; ask the session before changing any)

| What | Becomes |
|---|---|
| Worlds | `world_metallurgy` is **removed**. `world_engineering` keeps its id and display name "Engineering". |
| Its site | `site_foundry` (the ore fields), renamed **"Foundry"** (unchanged). `site_assembly` is removed. `world_engineering.site_ids = ["site_foundry"]`. |
| Theme / backdrop | Engineering's theme stays. Metallurgy's theme goes. |
| Gate | Biology's "Path to Metallurgy" (`more_world_tasks`, `deliver_in: world_biology`, stages `metal_task_1-4`) becomes **"Path to Engineering"** with `world: world_engineering`. The old "Path to Engineering" (`deliver_in: world_metallurgy`, `eng_task_1-3`) is **removed**. Keep the stage ids `metal_task_1-4`; saves keep stage counts by id. |
| Research | The 9 Metallurgy research (ore_prospecting ... metamaterials) get `required_world: world_engineering`. `circuitry` gets the prerequisite `metamaterials`. Research blocks stay as they are. |
| Grid Expansion | One line per world. Keep the ids `grid_expansion_engineering_1-4`, but give them the **Metallurgy line's** costs and timers (the world now starts at ores). Remove `grid_expansion_metallurgy_1-4`. |
| Buildings | `materials_forge` and `metal_harvester` get `world: world_engineering`. `component_fabricator` is unchanged. |
| Tutorial | `tutorial_metallurgy` becomes the world's tutorial (`world: world_engineering`). `tutorial_engineering` is removed. C10 rewrites it anyway. |
| Intro dialogue | `intro_world_engineering` gets Metallurgy's opening lines (life needs tools, ores in the crust), then one line ending on the megastructure. `intro_world_metallurgy` is removed. Write the EN text, plus ES in the existing Spanish voice. |
| Shop tracks | `furnace_heat` and `precision` both move to `world_engineering` and stack there. The balance pass (C10) settles their numbers; note it in `economy-balance.md`. |
| c13 flag | `WorldGate.IsHidden` now has one crew world. Keep `FeatureFlags.EngineeringEnabled` and the Editor override as they are. |

## Work

1. **Game data:** edit `game_data.json` as in the table. Bump `_meta`. Re-import (`Tools > Game Data > Import`, or the
   importer the data-pipeline doc names, via Unity MCP `execute_menu_item`). Delete the generated assets the import
   orphans (`world_metallurgy.asset`, its WorldTasks set, tutorial and dialogue, the grid-expansion metallurgy research,
   `site_assembly`), together with their `.meta` files, and check that nothing references their GUIDs.
2. **Code:** remove every `world_metallurgy` / `WorldGate.Metallurgy` use (about 15 files, listed under "Impact" below):
   `WorldGate`, `WorldTasks`, `WorldTaskService`, `ResearchService`, `SaveData` (comment only), `MusicTracks`,
   `ConveyorToggle`, `WorldsSubController`, `BlockStartPresets`, `PersistentUpgradeService`, `GameDataImporter`.
   - Wherever code branches on "is a crew world", keep a single helper, `WorldGate.IsCrewWorld(id)`, true for
     `world_engineering`. C2 builds on it.
3. **Tests:** update `MetallurgyContentTests` (rename it `CrewWorldContentTests`), `MultiWorldTaskTests`,
   `CrewWorldsHiddenTests`, `AscensionTests`, `ChemistryContentTests`, `ChemistryGateContentTests`, `ResearchTabsTests`,
   `MinePacingTests`, `WorldGridExpansionTests`, `SfxTests`, `MusicTests`, `ResearchTrackTests`,
   `ProgressionBalanceTests` and `BiologyContentTests`. Add tests for:
   - Biology's path unlocks `world_engineering`;
   - `circuitry` needs `metamaterials`;
   - one Grid Expansion line in Engineering;
   - no data or code references `world_metallurgy`.
4. **Scripts:** update `prestige_plan.py` (world code 4 and 5 are now one world), `item_timeline.py`,
   `apply_item_timeline.py`, `mine_pacing.py`, `wall_gates.py`, `research_tracks.py` and `game_text.py` where they name
   the world. Regenerate the plan outputs and `PrestigeSnapshotData.g.cs` (`prestige_plan.py --snapshots`). Note any
   pacing change in the report.
5. **Localization:** run `game_text.py --todo es`, then `--apply`, then `--check`. Remove orphaned keys.
6. **Docs:** update `chemistry-biology.md` (worlds table), `economy-balance.md`, `architecture.md` where it lists the
   worlds, and `feature-flags.md` (the c13 row: one crew world).

## Not in this chunk

- **The save reset:** Opus does it in `ECSLoadBridge` / a migration. Don't touch the load path.
- Money and workers: C2b onward.

## Rules

- Unity MCP:
  - Always pass `unity_instance="mobile-idle-builder@7e658c20054c636b"`. Never call `set_active_instance`.
  - **Never enter Play mode.** Run EditMode tests only.
  - After C# edits, call `refresh_unity` (compile), then prove the compile happened (test count changed or new tests
    listed) before trusting a pass.
  - If the Editor stops answering, a "scene modified externally" dialog may be open. Stop and report; don't work
    around it.
- Don't touch `Assets/Resources/Fonts/Exo2-Bold SDF.asset`. Don't commit, push or open a PR.
- No em dashes or curly quotes in PowerShell. Use the Grep tool, not shell grep.
- Python checks: `game_text.py --check`, `test_gamedata_pack.py`, `test_gamedata_publish.py` and
  `test_pacing_report.py` must exit 0.

## Done when

- [ ] Nothing in `Assets/`, `scripts/` or `docs/agents/` names `world_metallurgy`, except dated history notes.
- [ ] The full EditMode suite passes via MCP, and the count is reported.
- [ ] A report with: files changed, the pacing change (if any), and anything you were unsure about.
