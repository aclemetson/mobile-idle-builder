# C2d: the Crew panel, payday wheel and base ore veins

**Required reading:**
- `docs/agents/README.md`, `architecture.md` and `ui-toolkit.md`, all of it. It says how panels, HUD tiles, the
  inspector and USS work here.
- `visual-design.md`, `save-system.md`.
- `tasks/archive/crew-c2b-money.md` and `tasks/archive/crew-c2c-workers-payroll.md`: `MoneyWallet`, `CrewService`, `CrewRules` and the
  dev console commands.
- On branch `docs/crew-plan`, `docs/agents/tasks/archive/feature-metallurgy-workers.md`, sections "Money and payroll" (the
  wheel timer, net income, out of cash) and "Workers".

**Status:** done, shipped with the Engineering (crew) world; archived 2026-12-29 (audit #1057). For current behaviour read `docs/agents/crew-world.md`. The status below is history.
**Status at the time:** built 2026-12-08 on `feat/c2d-crew-panel` (uncommitted), review pending. **Size:** L. **Suggested model:** Sonnet (implement), Opus (review).
**Branch:** `feat/c2d-crew-panel`, stacked on `feat/c2c-crew-payroll` (PR #861 -> #859 -> #858). The PR targets
`integration/engineering`; retarget it as the stack merges.

## Why

C2c built the crew model, which only the dev console can drive. C2d makes it playable: the player hires, assigns,
promotes and watches payroll, and can always get out of a cash crunch by tapping base ore veins. C2 is then complete.

## What to build

### 1. Crew panel (HUD tile + panel)

- **HUD tile "Crew":** visible only while the crew world is live, next to the existing tiles. Use the free
  `GlyphIcon.Kind.Managers` glyph if it reads as people; otherwise add a `Crew` kind at the end of the enum, which is
  append-only. The `SfxId.Manager` sound can be reused for the tile.
- **Panel layout:**
  - **Header:** money, payroll per payday, **net income per minute** (see 4), beds used / total, and a strike banner
    when anyone is on strike ("3 workers on strike until payday is covered").
  - **One section per hireable role** (miner, smelter, forger): salary at L1, count hired, and a **Hire** button.
    When disabled it shows the `CrewResult` reason in words (no free bed / can't cover the next payday).
  - **Roster list:** each worker shows role, level (stars or "L3"), post (building name and grid cell, or
    "unassigned"), and its strike state. Buttons: **Promote** (with the fee, disabled with the reason), **Retrain**
    (role picker), **Fire** (confirm). Tapping a posted worker selects its building (pan to it if a helper exists).
- Follow `ui-toolkit.md`: edit `GameHUD.uxml` and the USS actually loaded at runtime (grep first). Use a
  sub-controller like the other panels (`*SubController`), and the panel open/close sound path.

### 2. Building inspector, crew-world buildings

- A **Crew** section: the role this building needs now, its 2 slots (worker name and level, or "empty"), and the work
  multiplier ("x2.0" or "stopped: no smelter").
- **Hire into this slot:** hires a worker of the needed role and assigns it here in one tap. This is the main way to
  hire, since C2c's hire doesn't auto-assign.
- **Assign idle worker:** picks an unassigned worker of the right role. **Unassign** per slot.
- Crew quarters' inspector shows its beds (20) and the total.

### 3. Payday wheel

- A small circular timer in a HUD corner, counting down to payday. It shows once the crew world is live and the
  payroll is above 0.
- Flash red for a moment when a payday is short (strike). Use the existing radial/progress element if there is one;
  else a `VisualElement` drawn with `Painter2D` (colours via `.linear`, see `ui-toolkit.md`).

### 4. Net income

- `CrewService` (or a small `CrewLedger`) keeps the money earned per payday window and the payroll paid. The readout is
  **(earned - payroll) averaged over the last 5 paydays, per minute**. Run-scoped. It's fine to keep it in memory only,
  resetting on load.
- Test the averaging as pure code.

### 5. Base ore veins (the way out of a cash crunch)

- **Spec:** "a few base ore veins on the map. They start without a harvester on them, the player can tap them for raw
  ore and sell it for cash when short, and they can't be deleted."
- **On the Foundry:** one base vein each of **hematite, coal and quartz sand** (the sim's starting ores), always
  present from the start of a run.
  - Put them at fixed cells inside the starting build area (Grid Expansion level 0).
  - Mark them as base veins in data, a per-site list `base_fields: [{field, x, y}]` on `site_foundry`, rather than in
    code. Read how fields are generated and saved (`FieldGenerator`, `FieldPurchaseService`) and add them on grid load
    when missing.
  - They **can't be removed or sold** by any field-removal path. They can carry a Metal Harvester like any vein.
- **Tapping** a base vein (the existing field tap gesture, with its cooldown) in the crew world sells one ore at once
  for **80%** of its `money_value` (`crew_vein_price` 0.8 in `game_config`), into Money and Lifetime. Show a small
  "+$27.84" float like the other tap rewards. The sandbox allows 6 taps a minute: use the existing cooldown, and note
  what it allows.
- Other crew-world fields keep today's behaviour.

### 6. Strings and docs

- Every string goes through `Loc.Ui`, with Spanish added. Use "trabajadores" for workers and "nómina" for payroll.
  Use `game_text.py`'s apply rule below.
- `ui-toolkit.md`: the panel, the inspector section and the wheel. `economy-balance.md`: vein taps and net income.
  `architecture.md`: base veins.

## Tests (EditMode)

- Net income averaging (pure).
- Base veins:
  - data lists the 3 on `site_foundry`;
  - the grid-load helper adds them when missing and doesn't duplicate them;
  - removal is refused;
  - a tap pays 80% of `money_value` into Money and Lifetime.
- The inspector's "needed role" text for the Materials Forge on `iron_oxide` vs `steel`, and the stopped text.
  Keep this logic in a pure helper so it can be tested.
- "Hire into slot" = hire + assign: the worker ends up posted, and is refused when the slots are full.
- Panel visibility rule: the Crew tile shows only while the crew world is live (pure predicate).
- If the project has UI structure tests (UXML element lookups), add the new element names the same way.

## Rules

- Unity MCP:
  - Always pass `unity_instance="mobile-idle-builder@7e658c20054c636b"`. Never call `set_active_instance`.
  - **Never enter Play mode.** Run EditMode tests only.
  - Run a full baseline first. After C# edits, `refresh_unity` (compile), then prove the compile (the count changed).
  - If the Editor stops answering for over 2 minutes, stop and report.
- Don't touch `Assets/Resources/Fonts/Exo2-Bold SDF.asset`. Don't commit, push or open a PR.
- No em dashes or curly quotes in PowerShell. Use the Grep tool.
- `game_text.py --todo` lists ALL untranslated keys in English. Apply only a dict of the keys you translated, then check
  `git diff --stat` of `es.json`.
- Python checks must exit 0: `crew_money.py --check`, `game_text.py --check`, `research_tracks.py --check`,
  `test_gamedata_pack.py` and `test_gamedata_publish.py`.
- UI can't be seen without Play mode. Make the layout robust, with no fixed heights that clip, and list in the report
  exactly what the owner should look at.

## Done when

- [ ] The full EditMode suite passes via MCP, with the counts before and after.
- [ ] A report with:
  - files changed;
  - the UXML and USS files and element names;
  - where the 3 base veins sit;
  - the tap rate the cooldown allows;
  - a visual check list for the owner;
  - decisions beyond the brief, and anything unsure.
