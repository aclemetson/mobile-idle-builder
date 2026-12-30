# C10a: the crew tutorial, first-time hints and the intro (EN + ES)

**Required reading:**
- `docs/agents/README.md`, `architecture.md`, and the README's rows for tutorial/dialogue work: `data-pipeline.md` (the
  "Editing surfaces" section: dialogue editor, `apply_dialogue_edits.py`, `$id.property` tokens) and the
  localization doc it names.
- The crew tutorial today: `world_tutorials` -> `tutorial_metallurgy` in `Assets/Data/game_data.json` (steps `met_*`),
  dialogues `met_tut_*`, `Assets/Data/tutorial/tutorial_metallurgy.asset`, and `TutorialOverlayController` (see the
  `crew_transporter_hired` check near line 226, and how world tutorials are saved and resumed).
- How the crew world plays now: `CrewService`, `CrewRules`, `CrewMoney`, the truck dock and payday (C5a brief
  `crew-c5a-trucks-dock.md`), builders (`crew-c6b-construction.md`; there are no construction sites while the world
  tutorial runs), power (`crew-c6a-power.md`), wear (`crew-c6c-wear-maintenance.md`), the lab (`crew-c5b-research-goods.md`),
  heat (`crew-c7-heat.md`) and the megastructure site (`crew-c11d-megastructure-site.md`).

**Status:** done, shipped with the Engineering (crew) world; archived 2026-12-29 (audit #1057). For current behaviour read `docs/agents/crew-world.md`. The status below is history.
**Status at the time:** implemented 2026-12-09 (9 steps: Ore Prospecting and the first Harvester were added before hiring, since base veins start bare). **Size:** M. **Suggested model:** Sonnet (implement), Opus (review).
**Branch:** `feat/c10a-crew-tutorial` from `origin/integration/engineering` (fetch first). The PR targets
`integration/engineering`.

## Owner decisions (2026-12-09)

- **C10 order:** the tutorial goes first; balance waits for the owner's playtest notes.
- **Shape:** a **short tutorial up to the first Roaster, plus just-in-time hints**. Power, wear, the lab, heat and the
  megastructure site each get one hint the first time the player meets them.
- **Transporter walk speed:** C7 made a promoted transporter walk at haul speed x level (3x at L3). The owner wants a
  **smaller bonus**, about **+25% per level** above 1 (L1 1.0x, L2 1.25x, L3 1.5x). Put it in `game_config` as
  `crew_walk_bonus_per_level` (0.25) so C10b can tune it. Change `CrewHeat.WalkSpeed` and its tests. The panel text,
  if any, has to match.

## The problem

The current crew tutorial is from before the crew. It says Maxwell's Demon turns smelted metal into entropy, grants
13B entropy (`met_grant`), and has the player place a Hematite Seam and a Metal Harvester. In the crew world, the
Demon is off, money is the currency (the $2k seed), the base veins are already on the map, and workers staff buildings.

## The tutorial (replace `tutorial_metallurgy`'s steps)

Keep the tutorial id and world (`world_engineering`). The Architect speaks, the dialogue is short, and there are **no
hard-coded balance numbers**: use `$id.property` tokens, or reword.

| # | Step | Advances when | Says, in short |
|---|---|---|---|
| 1 | `met_welcome` | dialogue done | Welcome to the foundry. You run a crew now, and pay them from what you sell. You start with a little money (token, not "$2k"). The Demon has no work here. |
| 2 | `met_hire_miner` | a miner is on the roster | Hire a miner at one of the ore veins (pulse the Crew button / the vein, whichever the hire flow really uses). |
| 3 | `met_hire_transporter` | a transporter is on the roster (today's `crew_transporter_hired`) | Ore just sits there until somebody carries it. Hire a transporter: they take it to the truck dock. |
| 4 | `met_first_sale` | the first money from a truck or a payday spot sale lands | The trucks buy what reaches the dock, and payday settles the rest. Watch your money. |
| 5 | `met_research_roasting` | `ResearchUnlocked` `roasting` | Research Roasting. |
| 6 | `met_build_roaster` | a Roaster is **finished** (built, not just placed) | Place a Roaster. A builder puts it up (hire one if there isn't one). |
| 7 | `met_next` | dialogue done | What's next: pig iron, steel, and one day a Dyson Sphere. Hints will show as new things come up. |

- Generalise the roster check: `crew_<role>_hired` for any role, through `CrewRules.HasRole`, not a second special case.
- For step 4, find the real "money from a sale" moment (truck order paid or payday spot sale) and fire one UI event,
  `crew_first_sale`. If the player already has sale income when the step starts, it advances at once.
- Step 6: construction sites are off while the world tutorial runs (C6b). Work out what that means for step 6. The
  likely fix is that they're off only **until step 6**, and the gate moves into the tutorial data rather than the code.
  Say what you did.
- Any step that can already be met when it starts must advance at once (no soft-lock), as `met_to_demon` does today.
- **Saves:** testers may be part-way through the old tutorial. Old step ids that no longer exist must not crash or
  strand anyone. Restart the crew tutorial from step 1 or skip it; pick the simpler one and say which. No refunds are
  needed (everyone is in dev).
- Delete the old steps and dialogues (`met_grant`, `met_place_ore`, `met_place_harvester`, `met_to_demon`, `met_tut_ore`,
  `met_tut_harvester`), and fix every reference to them, the `CrewHaulTests` one included.

## First-time hints (just in time)

Each shows **once per save**, the first time its condition is met in the crew world, never during the tutorial. Find
the existing one-shot hint or toast mechanism (the dialogue editor already edits "hints") and reuse it. Add one only if
nothing fits, and say why.

| Hint | When |
|---|---|
| Power | A building first runs short of power (`CrewPowered` ratio < 1), or the power plant is first placed. |
| Wear | A building first drops below the repair line, or is first repaired. |
| Lab goods | The lab first asks for goods. |
| Heat | A load first cools before reaching the Rolling Mill (or the mill is first built). |
| Megastructure | `dyson_engineering` is researched (the site is in the build menu). |

One or two short sentences each, with no balance numbers.

## Intro and Spanish

- The intro is step 1's dialogue: the first thing a player sees in the world. Make it a clear welcome in at most
  three lines.
- Every new or changed string gets Spanish in the same PR (`scripts/localization/game_text.py`). Read the
  `--todo`/`--apply` warning in the localization doc: apply **only** the keys you translated, then check
  `git diff --stat` on `es.json`. Match the existing Spanish terms ("Línea de montaje", not "Cadena de montaje";
  check the glossary or existing keys for crew, transporter, payday, dock, builder).
- Regenerate the dialogue editor page data if the pipeline does so (`dialogue_editor.py`). Say if it needs republishing.

## Tests (EditMode)

- The new step list: ids, order and conditions. Every `dialogue_id` exists, and every UI event a step waits on is fired
  somewhere in code.
- `crew_<role>_hired` for miner and transporter, and advancing at once when the role is already hired.
- `crew_first_sale` fires once and advances at once if sales already happened.
- Construction is allowed at step 6 (or however you solved it).
- An old save on a removed step id loads without throwing and ends up where you said.
- Each first-time hint shows once and never during the tutorial.
- Walk speed: L1/L2/L3 = 1.0/1.25/1.5 x `WalkSpeed` with the default config.
- `game_text.py --check` passes. No English strings are missing Spanish.

## Rules

- Never stage `Assets/Resources/Fonts/Exo2-Bold SDF.asset` or `Assets/_Recovery*`. Stage with
  `git add -A -- Assets docs scripts ':!Assets/Resources/Fonts/Exo2-Bold SDF.asset' ':!Assets/_Recovery*'`.
- Never enter Play mode. Never run PlayMode tests through MCP. No worktrees.
- After editing `game_data.json`, run Import Game Data in the open Editor through MCP, then the full EditMode suite.
  Check the console for `error CS` before trusting a test run.
- The owner may be playtesting in the same Editor. Expect reloads.
- Don't commit or open the PR: stop with the work in the tree and report back with what changed, the test count, and
  any open questions.

## Done when

The crew tutorial teaches today's crew loop up to the first finished Roaster, with no Demon, entropy or seams. The 5
hints show once each. Promoted transporters walk 1.25x/1.5x. Everything is in English and Spanish. The full EditMode
suite and the Python checks (`crew_money.py --check`, `localization/game_text.py --check`, `research_tracks.py --check`,
`test_gamedata_pack.py`, `test_gamedata_publish.py`) pass.
