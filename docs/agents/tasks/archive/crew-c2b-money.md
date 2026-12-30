# C2b: money in the crew world

**Required reading:** `docs/agents/README.md`, `architecture.md` (EntropyWallet, NetWorthSystem, EntropySinkSystem,
WorldRules), `save-system.md`, `data-pipeline.md`, `ecs-patterns.md`, `economy-balance.md` (net worth, prestige). On
branch `docs/crew-plan`, read `docs/agents/tasks/archive/feature-metallurgy-workers.md`: "Owner decisions" (Money), "Rules"
(Money and payroll), and "Research goods" (values, prestige conversion).
**Status:** done, shipped with the Engineering (crew) world; archived 2026-12-29 (audit #1057). For current behaviour read `docs/agents/crew-world.md`. The status below is history.
**Status at the time:** built 2026-12-08 on `feat/c2b-crew-money` (uncommitted), review pending. **Size:** L. **Suggested model:** Sonnet (implement), Opus (review).
**Branch:** `feat/c2b-crew-money`, stacked on `feat/c2a-one-crew-world` (PR #858). Its PR targets
`integration/engineering`; retarget it after #858 merges.

## Why

The crew world runs on **money ($)**, not entropy (owner, 2026-12-07). Money is earned by selling goods, spent on
buildings and research, and turned into prestige through lifetime money. This chunk is the money itself. Workers and
payroll come next (C2c), and trucks replace the Demon later (C5). Until then, the crew world's Demon pays money.

## Rules (from the spec and the C11a crew sim; numbers are the sim's defaults)

| Rule | Value |
|---|---|
| Where | Only where `WorldGate.IsCrewWorld(activeWorldId)`. Every other world is unchanged. |
| Wallet | `Money` (double, $ held), `LifetimeMoney` (double, $ earned this run), `MoneySpent` (double). Run-scoped: a prestige resets them (they live in `SaveData.currentRun`). |
| Seed grant | **$2,000** (`game_config.crew_seed_grant`), given once per run, the first time the crew world is live (`currentRun.crewSeeded`). |
| Item money value | `money_value = value_e / crew_money_scale x (1 + crew_depth_bonus) ^ depth`, with `crew_money_scale` **100,000** e per $ and `crew_depth_bonus` **0.3**. `depth` is the item's chain step in the crew world: 0 for an item no crew recipe makes, else 1 + the deepest input. |
| Earning | The crew world's Demon sells for `money_value` (x tournament stars, as the entropy price does) into `Money` and `LifetimeMoney`, not entropy. Delivery logging (`DemonDelivery`) is unchanged, so the world tasks still count. |
| Research cost | `money_cost = cost_e / crew_money_scale` for every research of the crew world (tab or required world). Research discounts (Memory Resonance) apply as they do to entropy. |
| Building cost | `money_cost` from the sim's $ table: `metal_harvester` **300** (harvester), `materials_forge` **4,000** (placeholder until C3 splits it), `component_fabricator` **30,000** (assembly line). The building cost growth and the CostReduction discount apply as for entropy. Demolish refunds money. |
| Other spends in the crew world | Field purchases (ore fields), building upgrades in the inspector and any other `EntropyWallet` spend made **while the crew world is live** are charged in money at `cost_e / crew_money_scale`. World and site unlocks stay entropy. |
| Net worth | It gains `LifetimeMoney x crew_prestige_conv` with **3,000** e per $. The money held and spent are not added again, because lifetime already counts them. |
| Idle / offline | The crew world's idle snapshot pays nothing for now, neither entropy nor money. Money offline is C9. Document this. |

Put the four constants in `game_config` (`crew_money_scale`, `crew_depth_bonus`, `crew_seed_grant`,
`crew_prestige_conv`). The importer passes them to the game config asset.

## Work

1. **Data script `scripts/crew_money.py`** (new, plain Python like the other data scripts):
   - Reads `game_data.json` and computes `money_value` for every item a crew recipe makes or takes, `money_cost` for
     every crew research, and `money_cost` for the three crew buildings (the table above).
   - Writes them in (`--apply`). `--check` exits 1 if they drift.
   - Add `--check` to the Balance Checks CI job next to the others (`.github/workflows`); see how `research_tracks.py
     --check` is wired.
   - A header comment cites the sim's defaults as the source.
2. **Import:** add `moneyValue` (ItemSO), `moneyCost` (ResearchSO, BuildingSO) and the config fields, then re-import.
3. **Wallet:**
   - Add a `CrewMoney` ECS singleton (Money, Lifetime, Spent, plus a `byte Live` set by `WorldRules` when the live
     world is the crew world).
   - Add a static `MoneyWallet` modelled on `EntropyWallet`: `Balance`, `TrySpend`, `SpendUpTo`, `Earn`, and a single
     `Spend(cost_e)` helper that picks the currency. All crew spends go through it. Never hand-roll `Money -=`.
   - Load and save the fields via `ECSLoadBridge` and the save flush, like `BaseCurrency`. Add the save fields with
     comments to `CurrentRunData`.
4. **Earning:** in `EntropySinkSystem`, when `CrewMoney.Live`, add the money value instead of entropy. Look the value
   up in a Burst-friendly table (extend `ItemValueTable` with a money price, or a parallel singleton). Leave
   `AutomationIncome` alone in the crew world: it is the entropy income readout.
5. **Spending:** route every `EntropyWallet.TrySpend` / `SpendUpTo` call site through a helper that charges money when
   the crew world is live: ResearchService, HUDController placement, inspector upgrades, FieldPurchaseService and
   demolish refunds. Leave SiteService and WorldService unlocks on entropy.
   - "Can afford" checks and greyed buttons must read the same currency.
6. **Net worth:** add `LifetimeMoney x crew_prestige_conv` in `NetWorthSystem.Compute` (a new parameter) and in the
   idle snapshot's net-worth path if it has one.
7. **Seed grant:** when the crew world becomes live with `crewSeeded` false, add $2,000 to Money only (not lifetime)
   and set the flag. Do this on a world switch and on load.
8. **HUD:**
   - In the crew world, the top currency readout shows money with a `$` prefix and the usual short number format,
     instead of entropy.
   - Building costs in the build menu, research cards and the tree, inspector upgrade costs and field prices show `$`.
   - Use one formatter (`MoneyFormat`).
   - Grep first for which UXML and USS load at runtime (CLAUDE.md).
   - Text goes through `Loc.Ui`, with Spanish added (the brief for #851's mistake: apply only the keys you
     translated).
9. **Docs:** add the money flow to `architecture.md` (MoneyWallet and CrewMoney rows), `economy-balance.md` (a "Crew
   world money" section) and `save-system.md` (the fields).

## Tests (EditMode)

- `MoneyWalletTests`: TrySpend all-or-nothing, SpendUpTo clamps, Earn adds to Money and Lifetime, and negative or zero
  amounts are refused.
- Currency choice: a spend while the crew world is live takes money and leaves entropy untouched; elsewhere, the
  reverse.
- `crew_money.py` values match the formula for an ore (depth 0) and a two-step product.
- Net worth includes lifetime money times the conversion.
- The seed grant is given once per run, is not counted in lifetime, and a prestige resets everything.
- Save round trip of the new fields; an old save without them loads with 0.
- The crew Demon pays money: use the `EntropySinkSystem` test pattern already in the suite, if one exists.

## Rules

- Unity MCP:
  - Always pass `unity_instance="mobile-idle-builder@7e658c20054c636b"`. Never call `set_active_instance`.
  - **Never enter Play mode.** Run EditMode tests only.
  - After C# edits: `refresh_unity` (compile), then prove the compile happened (the test count changed) before
    trusting a pass.
  - If the Editor stops answering, stop and report (a "scene modified externally" dialog).
- Don't touch `Assets/Resources/Fonts/Exo2-Bold SDF.asset`. Don't commit, push or open a PR.
- No em dashes or curly quotes in PowerShell. Use the Grep tool for search.
- `game_text.py --todo` lists ALL untranslated keys in English. Apply only a dict of the keys you translated, then
  check `git diff --stat` of `es.json`.

## Done when

- [ ] `crew_money.py --check` exits 0, and the other Python checks still do.
- [ ] The full EditMode suite passes via MCP, with the count reported (before and after).
- [ ] A report: files changed, every spend site and the currency it now uses, a worked example (cost of the first
      research and of a metal harvester in $; the money value of hematite and steel), and anything unsure.
