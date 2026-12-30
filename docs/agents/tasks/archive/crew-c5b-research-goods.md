# C5b: research goods hauled to the lab

**Required reading:**
- `docs/agents/README.md`, `architecture.md`, `save-system.md`, `ui-toolkit.md`.
- `elements-and-isotopes.md`: "Research packs". The game already gates research on delivered items
  (`ResearchDeliveries`, `DeliveriesMet`); read that code first.
- `tasks/archive/crew-c5a-trucks-dock.md`: base buildings, piles, the job board's order and surplus classes.
- `tasks/archive/crew-c4b-transporters.md` and `tasks/archive/crew-c4c-priorities-job-board.md`.
- On branch `docs/crew-plan`, in `docs/agents/tasks/archive/feature-metallurgy-workers.md`, the section "Research goods".
- In the sandbox, `EngSim.cs`: `LabMode`, `DeliverGoods`, `GoodsAtLab`, and the `PrioLab` need in `JobBoard`.
- In the crew sim, `git show origin/docs/crew-plan:scripts/crew_sim/crew_sim.py`: `RESEARCH_GOODS` and the
  `goods_qty` formula.

**Status:** done, shipped with the Engineering (crew) world; archived 2026-12-29 (audit #1057). For current behaviour read `docs/agents/crew-world.md`. The status below is history.
**Status at the time:** implemented 2026-12-08 (review pending). **Size:** M. **Suggested model:** Sonnet (implement), Opus (review).
**Branch:** `feat/c5b-crew-research-goods`, stacked on `feat/c5-crew-trucks` (PR #871). The PR targets
`integration/engineering`; retarget it after #871 merges.

## Why

The plan's rule (owner, 2026-12-07) is that **a crew research needs goods hauled to the lab** as well as its money.
The goods are the newest product the research before it unlocked, so every research proves the last chain works.
Without this, money alone sets the pace and the production chain doesn't matter.

## Rules

| | Rule |
|---|---|
| Goods | From the sim's `RESEARCH_GOODS`: base_metals hematite, roasting chalcopyrite, steelmaking iron_oxide, electrolysis steel, light_alloys aluminium_ingot, semiconductors titanium_alloy, superconductors semiconductor_wafer, metamaterials superconductor, circuitry metamaterial, containment quantum_processor, structures plasma_containment_ring, antimatter orbital_frame, gravitics antimatter_cell, dyson_engineering graviton_lens. Ore Prospecting (free) and the grid expansions have none. |
| Quantity | qty = ceil(`crew_goods_share` **0.1** x research `money_cost` / (item `base_sell_value` / `crew_money_scale`)). This is the sim's formula: base value, no depth bonus. |
| Data | `scripts/crew_money.py` writes them as the research's existing `deliveries: [{item, quantity}]` field, and `--check` covers them. **Reuse the delivery-pack system**: same field, same `ResearchDeliveries` progress, same `DeliveriesMet` gate in `ResearchService.CanPurchase`. |
| Where | In the crew world the goods go to **the lab**, not the Demon, which is off there. The lab is `crew_lab`: a free **base building** (2x2, placeholder look), placed from `base_buildings` on `site_foundry` like the dock. It can't be moved or removed, has no workers and no recipe. A transporter's drop at the lab adds to `ResearchDeliveries` exactly as a Demon batch does for Physics packs. Find where the Demon path records them, and call the same code. |
| Which research | The lab wants the deliveries of every crew research that is **available** (prerequisites met, not owned, not in progress) and whose deliveries aren't met. The chain is mostly linear, so usually one. |
| Lab mode | A setting on the lab: **Auto** (default), **Now**, **Hold**. Auto hauls a research's goods once money >= `crew_goods_start_at` **0.2** x its money cost + 2 x payroll (EngSim's `DeliverGoods`). Now always hauls. Hold never does. It is run-scoped and saved. |
| Priority | Lab needs come **first** (`PrioLab`, before building inputs), as in EngSim. Sources are building outputs and piles (C5a's nearest free stock). Sphere holds don't apply to research goods. |
| Pay order | Unchanged from the packs: goods first, then the player buys the research (money), then the timer runs. The sim starts the timer when both are in, so the time is the same. Note the difference in `economy-balance.md`. |

## Work

1. **Data:** `crew_goods_share` and `crew_goods_start_at` in `game_config`; the deliveries via `crew_money.py`
   (print the table: research, item, qty); `crew_lab` and its `base_buildings` cell (not overlapping the dock
   (14..16, 3..4), the veins, or the spawn (10,3)).
2. **Board:** lab needs at `PrioLab`, gated by the lab mode and the Auto rule. Keep it pure and tested.
3. **Drop at the lab:** the haul drop calls the delivery-pack recording. Find whether progress survives prestige for
   packs (`ResearchDeliveries` says it does for Physics). **Crew research is run-scoped** (money resets each run), so
   check that crew research delivery progress resets on prestige the way the crew research itself does. If it
   doesn't, make it reset, scoped to crew research only, and test it.
4. **UI:**
   - The research card and tree text for packs says "Deliver to the Demon: ...". In the crew world, say "Deliver to
     the lab: Hematite 40/168".
   - The lab's inspector: the wanted goods with progress, and the Auto / Now / Hold toggle with a one-line
     explanation of Auto.
   - The Jobs view shows lab needs with a lab badge.
   - Spanish for every string.
5. **Saves:** the lab mode; old saves get the lab on load (C5a's base-building path).
6. **Docs:** `economy-balance.md` gets a "Crew research goods" table (research, item, qty), the Auto rule and the pay
   order. Also update `architecture.md` and `save-system.md`.

## Tests (EditMode)

- **Data:**
  - each crew research's deliveries match the formula and `RESEARCH_GOODS`;
  - Ore Prospecting and the grid expansions have none;
  - the lab is a base building at its cell, free, and can't be moved or removed.
- **Board:**
  - lab needs come before building inputs;
  - only available crew research with unmet deliveries counts;
  - Hold posts none and Now always posts;
  - Auto posts only at the cash threshold, and does so at it;
  - sphere holds don't block research goods.
- **The lab drop:**
  - it adds to the delivery progress, and `DeliveriesMet` turns true at the quantity;
  - extra items beyond the need are kept or refused, whichever the pack code does (say which);
  - crew delivery progress resets on prestige and Physics packs don't.
- **UI text:** "Deliver to the lab" in the crew world, and "Deliver to the Demon" elsewhere.
- **Saves:** the lab mode round trip, and an old save gaining the lab.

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
- The UI can't be seen without Play mode: use no fixed heights that clip, and list what the owner should look at.

## Done when

- [ ] The full EditMode suite passes via MCP, with the counts before and after.
- [ ] A report with:
  - files changed;
  - the goods table;
  - the lab's cell;
  - how delivery progress resets on prestige;
  - a visual checklist;
  - decisions beyond the brief, and anything unsure.
