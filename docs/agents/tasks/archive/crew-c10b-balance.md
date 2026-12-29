# C10b: crew world balance, first pass

**Required reading:**
- `docs/agents/README.md`, then `docs/agents/crew-world.md`, the crew reference. Its "Placeholders waiting for C10b"
  table is this task's list.
- `economy-balance.md`, its crew sections.
- `scripts/crew_money.py`: every crew price is derived there; never hand-edit a derived value in `game_data.json`.
- The crew simulator, on branch `docs/crew-plan` under `scripts/crew_sim/` (`crew_sim.py`, `crew_sim_engine.js`,
  `baseline.json`). Copy it to the scratchpad with `git show origin/docs/crew-plan:<path>`. Don't check it out and don't
  commit it here.

**Status:** done, shipped with the Engineering (crew) world; archived 2026-12-29 (audit #1057). For current behaviour read `docs/agents/crew-world.md`. The status below is history.
**Status at the time:** done 2026-12-09 (also: crew_work_rate 2.0, Preventive Maintenance $5k/$8k/$20k, Steelmaking + Electrolysis 6300 s to keep run lengths). **Size:** M. **Suggested model:** Sonnet (implement), Opus (review).
**Branch:** `feat/c10b-crew-balance` from `origin/integration/engineering`. The PR targets `integration/engineering`.

## Owner decisions (2026-12-09)

| Placeholder | Decision |
|---|---|
| The opening | A new player should finish the **first Roaster about 20 minutes** after entering Engineering. Today, from the $2,000 start, Base Metals and then Roasting each cost $58,300 plus ore deliveries. Make the opening cheaper; **later research keeps its price**, so the long run, about 11 h to Dyson Engineering, barely moves. |
| Entropy Surge | **Keep** the current rule, 10% of net worth paid as money, which matches every world. It's not a placeholder. Just check the early-game amount isn't silly (it pays at least $1) and say what it pays at 5, 20 and 60 minutes. |
| Offline lifetime money | Lifetime money (the prestige input) earned offline counts **gross**, as online does: what was earned while away, before wages. Today it grows by net. |
| First sale | A vein tap **still counts** as the first sale. Document it; there's nothing to change. |

## Work

1. **Measure the opening.** Give the time from entering the crew world (fresh, $2,000, tutorial on) to a finished
   Roaster as it stands today. Step by step:
   - the free Ore Prospecting;
   - a harvester on the hematite vein;
   - hiring and payroll;
   - sales: truck orders, payday spot sale, taps;
   - Base Metals money, its hematite deliveries and research timer;
   - Roasting's money, its chalcopyrite deliveries (**where does chalcopyrite come from at that point?** Trace it: a
     vein, a seam to place, a research) and its timer;
   - the Roaster's price and a builder putting it up.

   Use the sim where it models the step, and the game's data and code where it doesn't. Say which you used for each
   step. Assume a player who acts promptly, taps veins when they're ready, and doesn't watch ads.
2. **Retune the opening to about 20 minutes.** Change whichever levers give the cleanest result, in `crew_money.py`
   (an explicit `OPENING` override table with a comment naming this decision, rather than scattered edits):
   - the Base Metals and Roasting money;
   - their delivery quantities;
   - research timers for those two;
   - the seed grant;
   - the cost of the first harvester or Roaster.

   Leave every research after Roasting unchanged. Re-run the measurement and show both timelines. If the sim gives
   the later run (Dyson Engineering, sphere), show that it moved by less than about 2%.
3. **Offline lifetime gross:** `CrewIdleAnalyzer` (or wherever C9 adds lifetime) adds gross earnings to lifetime money,
   and pays net into money as today. Add tests.
4. **Measure, don't change:**
   - **Preventive Maintenance prices**, $29,150 / $30,850 / $130,000: is each one worth buying when it unlocks (payback
     time from less wear)?
   - **Heat**: `crew_heat_seconds` 120 with walk +25% per level. How far can each level carry hot metal, and does a
     sensible base layout (furnace near mill) need promotion at all?
   - **Lab goods timing**, `crew_goods_start_at` / `crew_goods_share`: do goods ever hold up a research after the
     timer, or arrive far too early?

   For each, give a recommendation with numbers. The owner picks.
5. **Text fixes found in C10d:**
   - `crew_hint_lab` says goods come "from the dock". They come from building outputs and piles: fix the English and
     the Spanish.
   - The `crew hire` dev-command description still says "(miner, smelter or forger)".
   - `CrewResult.NotHireable` and its "No post for this role yet." text are dead code: remove them if nothing uses
     them, along with the Spanish key if it's unused.
   - `site_foundry._note_metal` in `game_data.json` still says "the Demon is back".
6. **Docs and checklist:**
   - Update the placeholder table and the constants table in `crew-world.md`, and the crew numbers in
     `economy-balance.md`.
   - Update every number that changed on `docs/testing/engineering-playtest.html`. Keep the check ids; add a check
     "Opening pace: first Roaster in about 20 min".

## Tests and checks

- The full EditMode suite runs through MCP after Import Game Data. Check for `error CS` first.
- `crew_money.py --check`, `localization/game_text.py --check` (apply **only** the keys you translated, then diff
  es.json), `research_tracks.py --check`, `test_gamedata_pack.py` and `test_gamedata_publish.py` all pass.
- A test pins the opening prices (Base Metals and Roasting money and goods) to the `OPENING` table, so they can't drift
  back silently.

## Rules

- Never stage `Assets/Resources/Fonts/Exo2-Bold SDF.asset` or `Assets/_Recovery*`.
- No Play mode, no PlayMode tests through MCP, no worktrees. The owner may be playing in the same Editor; expect
  reloads.
- Don't commit or open the PR. Leave the work in the tree and report back with:
  - both opening timelines, step by step;
  - what you changed and why;
  - the item 4 measurements and recommendations;
  - test counts and check results;
  - open questions.
