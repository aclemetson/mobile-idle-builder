# C3: the Materials Forge splits into six buildings

**Required reading:**
- `docs/agents/README.md`, `architecture.md`, `data-pipeline.md`, `save-system.md`, `economy-balance.md` ("Crew world
  money", "Crew payroll").
- `visual-design.md`: the `structure_kind` section only.
- `tasks/archive/crew-c2b-money.md` and `tasks/archive/crew-c2c-workers-payroll.md`, for `crew_money.py`, `money_cost` and `crew_role`.

**Status:** done, shipped with the Engineering (crew) world; archived 2026-12-29 (audit #1057). For current behaviour read `docs/agents/crew-world.md`. The status below is history.
**Status at the time:** done (2026-12-08, awaiting review). **Size:** M. **Suggested model:** Sonnet (implement), Opus (review).
**Branch:** `feat/c3-crew-buildings`, from `integration/engineering`. The PR targets `integration/engineering`.

## Why

Today one building, the Materials Forge, makes every metal. The plan splits it so the chain reads as real metalworking
and each step needs its own building and crew.

**Owner decision, 2026-12-08:** **6 grouped buildings** (not the sim's 10), with **placeholder looks now**; Blender
concepts are a later follow-up. The crew sim was re-run with this grouping (docs/crew-plan). Every milestone lands
within the same minute as before, because the sim's price growth counts per recipe, so the grouping is balance-neutral.

## The six buildings (replace `materials_forge`)

| id | Name | Recipes | $ | Unlocked by | Look |
|---|---|---|---|---|---|
| `roaster` | Roaster | iron_oxide, alumina | 1,500 | roasting | placeholder (`None`) |
| `blast_furnace` | Blast Furnace | pig_iron, copper_cathode, metallurgical_silicon | 3,000 | steelmaking | placeholder |
| `rolling_mill` | Rolling Mill | steel, copper_wire | 4,000 | steelmaking | placeholder |
| `electrolysis_cell` | Electrolysis Cell | aluminium_ingot | 6,000 | electrolysis | placeholder |
| `alloy_forge` | Alloy Forge | titanium_alloy, carbon_fiber, superconductor, metamaterial | 15,000 | light_alloys | **`MaterialsForge`** (the approved crucible forge; it is the old Forge's successor) |
| `fab` | Fab | semiconductor_wafer, aerogel | 20,000 | semiconductors | placeholder |

**Build each one as a copy of `materials_forge`'s entry:**
- Keep its fields: 1x1 footprint, ports, input slots, rates, upgrade levels, `flow_draw` and `entropy_cost`.
- Change only the id, name, recipes, `required_research`, `structure_kind`, a short description and the codex line.
- Use new `building_id`s, appended after the highest existing one.

C4 replaces belts in the crew world, so the sizes stay 1x1 until the looks arrive.

**Remove `materials_forge`** from the data, and every reference to it in `game_data.json` (recipes'
`valid_buildings`, research `unlocks_buildings`, tutorial steps if any). Keep `MaterialsForgeStructure.cs` and the
`MaterialsForge` structure kind, because the Alloy Forge uses them.

## New items and recipes (craft times from the sim)

| Item id | Name | Recipe | Time | Building | Role | Unlock |
|---|---|---|---|---|---|---|
| `pig_iron` | Pig Iron | 3 iron_oxide + 1 coal | 150 s | blast_furnace | smelter | steelmaking |
| `alumina` | Alumina | 2 bauxite | 120 s | roaster | smelter | electrolysis |
| `copper_cathode` | Copper | 2 chalcopyrite | 120 s | blast_furnace | smelter | electrolysis |
| `metallurgical_silicon` | Silicon Metal | 4 silica + 1 coal | 300 s | blast_furnace | smelter | semiconductors |

The sim calls the last two `copper` and `silicon`. Those ids are Physics elements here, so the crew world gets its
own (the Chemistry rule: never reuse Physics ids). Item `base_sell_value` (entropy), from the sim:
- pig_iron 68,315,000
- alumina 14,794,000
- copper_cathode 19,136,000
- metallurgical_silicon 21,125,000

Set `world: world_engineering` on all four, and pick colours that fit the Forge glow family (`visual-design.md`).

**Changed recipes**, now fed by the new items, with the sim's times:

| Recipe | Inputs | Time | Building | Role |
|---|---|---|---|---|
| steel | 1 pig_iron | 150 s | rolling_mill | forger |
| aluminium_ingot | 1 alumina | 120 s | electrolysis_cell | smelter |
| copper_wire | 1 copper_cathode | 120 s | rolling_mill | forger |
| semiconductor_wafer | 1 metallurgical_silicon | 300 s | fab | forger |

All other Forge recipes keep their inputs and times and move to the building in the table above. Every crew recipe
keeps or gets its `crew_role` (C2c).

**Research unlocks:**
- `roasting`: roaster + iron_oxide.
- `steelmaking`: blast_furnace, rolling_mill + pig_iron, steel.
- `electrolysis`: electrolysis_cell + alumina, copper_cathode, aluminium_ingot, copper_wire.
- `light_alloys`: alloy_forge + its two.
- `semiconductors`: fab + metallurgical_silicon, wafer, aerogel.
- `superconductors` and `metamaterials`: unchanged.

Add the new items to `unlocks_items` where they unlock.

## Money and tools

- `scripts/crew_money.py`: put the six in `CREW_BUILDINGS` and `BUILDING_COSTS` (prices above), and remove
  `materials_forge`. Run `--apply`.
  - Depths change: steel becomes depth 3 through pig iron, so its money value rises ×1.3, which matches the sim.
  - Report the new money values of the 4 new items, steel and the wafer.
- Any other script that names `materials_forge` (`apply_item_timeline.py`, `item_timeline.py`,
  `chemistry_streams.py`, `chemistry_tutorial_v2.py`): update it if it produces game data or a check that runs in CI;
  leave stale names in old one-off migration scripts alone and say which.
- `docs/gameplay_loop_data.js`, `docs/item-timeline.html` and `docs/dialogue-editor.html` are human references:
  regenerate them if a script does that, otherwise leave them and list them.
- **Spanish** for every new name and description, following the apply rule below.

## Saves

Testers' saves may hold a placed `materials_forge` on the Foundry. Check what `GridSaveService` does with a building id
the database no longer has:
- **If it skips the building cleanly,** with no exception and no half-made entity, add a test that proves it, and
  you're done.
- **If it doesn't,** make it skip with one warning log.

Crew workers posted to the vanished building count 0 until reassigned (C2c's rule), which is fine. No refund is
needed (owner: everyone is in dev).

## Tests (EditMode)

- Update the tests that name `materials_forge`:
  - `CrewWorldContentTests`
  - `MoneyWalletTests`
  - `CrewPayrollTests` and `CrewPanelTests`: the role tests now use the Roaster (smelter) and Rolling Mill (forger)
  - `ChemistryStreamContentTests`
  - `EnergyConstructStructureTests`
- Add a new `CrewBuildingsTests`:
  - the six buildings exist with their prices, worlds, `required_research`, recipes and structure kinds;
  - `materials_forge` is gone;
  - each new item is made by exactly one crew recipe, with the inputs, times and role above;
  - the chain is closed: every crew recipe's inputs are mined or made by a crew recipe, `ecosystem` excepted (it
    comes from Biology);
  - every crew recipe's building is unlocked by the same research as the recipe, or earlier.
- The unknown-building save test.

## Rules

- Unity MCP:
  - Always pass `unity_instance="mobile-idle-builder@7e658c20054c636b"`. Never call `set_active_instance`.
  - **Never enter Play mode.** Run EditMode tests only.
  - Run a full baseline first. After C# or data edits, refresh with a compile and run Import Game Data, then prove
    the compile (the count changed).
  - If the Editor stops answering for over 2 minutes, stop and report.
- Don't touch `Assets/Resources/Fonts/Exo2-Bold SDF.asset`. Don't commit, push or open a PR.
- No em dashes or curly quotes in PowerShell. Use the Grep tool.
- `game_text.py --todo` lists ALL untranslated keys in English. Apply only a dict of the keys you translated, then check
  `git diff --stat` of `es.json`.
- Python checks must exit 0: `crew_money.py --check`, `localization/game_text.py --check`, `research_tracks.py
  --check`, `test_gamedata_pack.py` and `test_gamedata_publish.py`. Also run any check in `.github/workflows` that reads
  `game_data.json`.
- Update `docs/agents/` where it names the Materials Forge: `architecture.md`, `economy-balance.md`,
  `visual-design.md` (the Forge look now belongs to the Alloy Forge) and `chemistry-biology.md`.

## Done when

- [ ] The full EditMode suite passes via MCP, with the counts before and after.
- [ ] A report with:
  - files changed;
  - the new money values;
  - what the save does with an old `materials_forge`;
  - the scripts and docs left stale, and why;
  - decisions beyond the brief, and anything unsure.
