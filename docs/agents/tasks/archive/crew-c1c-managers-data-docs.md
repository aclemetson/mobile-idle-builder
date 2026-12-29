# C1c: remove managers from data, scripts and docs (managers out, part 3 of 3)

**Required reading:** `docs/agents/README.md`, `docs/agents/data-pipeline.md`,
`docs/agents/tasks/archive/crew-c1-managers-removal.md` (the impact map: "Order of changes" steps 5 (data), 6 and 8 are this
task).
**Status:** done, shipped with the Engineering (crew) world; archived 2026-12-29 (audit #1057). For current behaviour read `docs/agents/crew-world.md`. The status below is history.
**Status at the time:** done 2026-12-08 on `feat/c1-managers-out` (uncommitted until reviewed). **Size:** M, mechanical. **Suggested model:** Haiku for
the docs/text sweep, Sonnet if the Python CI checks need fixing.
**Branch:** `feat/c1-managers-out`. No C# changes: C1b did those.

## What to do

1. **Game data:**
   - Remove `_managers_note` and `managers` from `Assets/Data/game_data.json`, and bump `_meta.version`.
   - Validate the JSON parses: `python -c "import json;json.load(open('Assets/Data/game_data.json',encoding='utf-8'))"`.
   - Re-run Import Game Data via MCP. Nothing manager-related should be generated.
2. **Scripts / CI** (step 6):
   - `scripts/localization/game_text.py`: drop the `gd["managers"]` line. Re-run it without `--check` to drop the
     orphan `es.json` keys, then run it with `--check` (CI runs that).
   - `live-ops/pack_fields.json` manager and `star_*` keys, and `scripts/test_gamedata_pack.py` fixtures. Run
     `python scripts/test_gamedata_pack.py` and `python scripts/test_gamedata_publish.py`.
   - `scripts/prestige_plan.py`: set the manager column to 1.0 everywhere the map lists. **Don't** re-tune anything
     else: the owner wants a separate balance PR. Regenerate its outputs (`docs/balance/prestige-pacing.html`/.xlsx,
     `docs/testing/prestige-test-plan.html`), and check that `wall_gates.py` and `pacing_report.py` still run.
     Report the new first-prestige and run-10 times next to the old ones (the balance PR uses them).
3. **Docs and store** (step 8):
   - `docs/agents/economy-balance.md`, and the other agent docs the map lists (refresh each "Verified against"
     stamp).
   - Archive notes: add "Removed in C1 (2026-12)" to the top of `tasks/archive/feature-managers.md` and
     `feature-manager-upgrades.md`, then move both rows in `docs/agents/README.md` to say so.
   - Store copy in `docs/store/store-listing.md`: remove "Hire managers" (both places) and reword the sentence
     around it.
   - Playtest briefs `Playtests/.../stability-sweep.md` and `player-actions.md`, and the repo `README.md`.
   - Add a `docs/whats-new.md` line: "Managers have retired. Every ✦ you spent on them has been refunded."
     Match the file's style: `- ` bullets, no em dashes.
4. **Final sweep:** use the Grep tool for `manager` (case-insensitive) over `docs/`, `scripts/`, `live-ops/`,
   `Playtests/` and `README.md`. List every hit left, with the reason (for example SaveManager, or history in
   archive/CHANGELOG).

## Done when

- [ ] The JSON parses, the localization `--check` passes, and the Python CI tests pass.
- [ ] The full EditMode suite still passes (MCP `run_tests`, EditMode).
- [ ] **Don't commit.** Report the files changed, the pacing numbers before and after, and the sweep list.
- Never stage `Assets/Resources/Fonts/Exo2-Bold SDF.asset`. No PowerShell scripts with em dashes or curly quotes.
