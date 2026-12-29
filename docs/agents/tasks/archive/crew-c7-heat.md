# C7: heat, where hot metal has to arrive hot

**Required reading:**
- `docs/agents/README.md`, `architecture.md`, `ecs-patterns.md`, `save-system.md`.
- `economy-balance.md`: the crew sections, especially "Crew logistics" and "Crew offline".
- `tasks/archive/crew-c4b-transporters.md` (CrewHauler loads, pickup and drop) and `tasks/archive/crew-c5a-trucks-dock.md` (piles as
  surplus sinks).
- On branch `docs/crew-plan`, in `docs/agents/tasks/archive/feature-metallurgy-workers.md`: "Heat". The crew sim does not model
  heat, so the numbers below are first guesses for C10.

**Status:** done, shipped with the Engineering (crew) world; archived 2026-12-29 (audit #1057). For current behaviour read `docs/agents/crew-world.md`. The status below is history.
**Status at the time:** implemented on `feat/c7-crew-heat` (2026-12-08), awaiting review and PR. **Size:** M. **Suggested model:** Sonnet (implement), Opus (review).
**Branch:** `feat/c7-crew-heat`, from `integration/engineering`. The PR targets `integration/engineering`.

## Why

Slow transporters or long walks should cost output. They push the player to promote transporters and to lay out the
factory well. Metal leaves the Blast Furnace hot, and the Rolling Mill only works it while it's hot.

## Rules (constants in `game_config`)

| | Rule |
|---|---|
| Hot items | `pig_iron` and `copper_cathode`, both made by the Blast Furnace. Mark them in data as `crew_hot: true` on the items. |
| Hot inputs | The Rolling Mill's two recipes, pig_iron -> steel and copper_cathode -> copper_wire, need them hot. Mark the recipes `crew_hot_input: true`, written by `crew_money.py` and checked. |
| Where heat is tracked | **Only on a transporter's load.** Items sitting in the furnace's output stay hot (they're in the furnace), and items in the mill's input stay hot (it's a hot-working station). A load of a hot item picked up from a **furnace** starts with `crew_heat_seconds` **120** s of heat, which counts down while it's carried. A hot item picked up from a pile or the dock is **cold**. |
| Arriving cold | A load whose heat ran out before the drop is **refused** by a hot-input building. The transporter takes it on as surplus (the nearest pile with room, else the dock, the C5a surplus rule) and the need stays open. Cold pig iron and copper cathode still sell and still fill orders. |
| The board | For a hot-input need, take sources only from furnace outputs, and prefer the nearest. If the path from a source is longer than a level-1 transporter can walk loaded in `crew_heat_seconds`, still post the job (the player learns from it), but mark it "too far to arrive hot" for the Jobs view. |
| Speed | A transporter's level multiplier speeds its walk (check how C4a applies it). A faster transporter keeps more of the 120 s. |
| Offline (C9) | `CrewIdleAnalyzer`: a hot-input building gets nothing from a furnace whose distance can't be walked hot at the transporters' average level. Add a test. |
| Look | A hot load's box glows orange and fades to the item's normal tint as its heat runs out. Reuse C4b's load box and tint. A hot-input building's inspector shows "Needs hot: Pig Iron" and counts the loads refused cold. |

## Also in this PR: dev commands for playtesting

The owner is starting a crew playtest checklist. Add these to `CrewDevCommands`, with help text:
- `crew money <amount>`: add money (`MoneyWallet.Earn`, held and lifetime).
- `crew wear <percent>`: set every wearing building's condition, to test wear and maintenance.
- `crew build done`: finish every construction site.
- `crew trucks now`: bring every away truck in now.

## Work

1. **Data:** `crew_heat_seconds`; `crew_hot` on items; `crew_hot_input` on recipes.
2. **Pure rules:** `CrewHeat` (static): a load's starting heat by source, the countdown, refused or accepted, and walk
   time versus heat.
3. **The hauler:** heat on loads (saved with C4b's carried loads), refusal and redirect at the drop, and the board's
   source filter and the "too far" flag.
4. **Look and UI** as in the table, with Spanish.
5. **Offline** as in the table.
6. **The dev commands** above.
7. **Docs:** `economy-balance.md` gets "Crew heat" with a worked example: tiles a level-1 versus level-3 transporter
   can carry hot in 120 s. Also update `architecture.md` and `save-system.md`.

## Tests (EditMode)

- **`CrewHeat`:**
  - from a furnace, a load starts with 120 s of heat;
  - from a pile, it's cold;
  - the countdown;
  - a hot-input drop accepts a hot load and refuses a cold one;
  - a normal building takes either.
- **Hauler:**
  - a refused load goes on to a pile or the dock, and the need stays open;
  - hot-input needs take only furnace sources;
  - a source too far is flagged.
- **Offline:** a mill too far from its furnace makes nothing in the snapshot.
- **Data:** `crew_hot` and `crew_hot_input` match `crew_money.py`.
- **Commands:** each dev command does what it says, with the crew world live, and refuses otherwise.
- **Saves:** a carried hot load round trips with its heat.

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
  - the worked example (tiles carried hot at L1 and L3);
  - the dev commands and their output;
  - a visual checklist;
  - decisions beyond the brief, and anything unsure.
