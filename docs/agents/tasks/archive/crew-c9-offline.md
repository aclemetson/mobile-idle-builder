# C9: the crew world offline

**Required reading:**
- `docs/agents/README.md`, `architecture.md`, `save-system.md` ("Idle/offline earnings" in full: snapshots,
  `siteSnapshots`, `OfflineCollectionService`, Time Warp, Double Offline, Entropy Surge, `WorldPrimer`).
- `economy-balance.md`: "Crew world money", "Crew payroll", "Crew trucks", "Crew power", "Crew construction",
  "Crew wear".
- The crew rules you'll reuse: `CrewTrucks`, `CrewPower`, `CrewWear`, `CrewRules` (payroll), and `CrewStaff.WorkMult`.
- On branch `docs/crew-plan`, in `docs/agents/tasks/archive/feature-metallurgy-workers.md`: "Offline / idle".

**Status:** done, shipped with the Engineering (crew) world; archived 2026-12-29 (audit #1057). For current behaviour read `docs/agents/crew-world.md`. The status below is history.
**Status at the time:** done (C9, 2026-12-08). **Size:** M. **Suggested model:** Sonnet (implement), Opus (review).
**Branch:** `feat/c9-crew-offline`, from `integration/engineering` once C6c (PR #877) has merged. Otherwise stack it
on `feat/c6c-crew-wear`. The PR targets `integration/engineering`.

## Why

Today the crew world earns nothing while the app is closed, or while the player is in another world (C2b:
`BuildSiteSnapshot` returns an empty snapshot for it). An idle game has to pay offline. C9 gives the crew world a
**money** snapshot that's friendly and roughly matches what it makes live.

## Rules

| | Rule |
|---|---|
| Snapshot | Built at save time like the other worlds' (`RebuildIdleSnapshot` / `BuildSiteSnapshot`), by a new pure `CrewIdleAnalyzer`. Inputs: the grid, the roster (posts, levels, roles), power networks, conditions and config. Output: **money per second** (net of payroll), plus the per-item truck shipments per second for the docs and tests. |
| Production | Each built, staffed building crafts at its recipe rate x `WorkMult` of its posted workers x its network's power ratio x its condition factor, limited by its inputs (the chain, like the other analyzers). A harvester is limited by its staff. |
| Transport | Carried items per second are at most transporters x `crew_cart_capacity` x walking speed / (2 x the average trip). Measure the trip from the grid: the mean distance between producers and their consumers or the dock. Scale every flow down evenly when transport is short. |
| Trucks | Shipped per second is at most the dock's load rate (loaders' `WorkMult` x `crew_load_rate` x the dock's condition) and the order demand (bays x `crew_order_size` / (`crew_truck_turnaround` + the load time)). Pay at the order price: value x (1 + 0.1 x depth), for the items the company makes within the order span. Anything beyond those limits sells at the spot rate (0.8) as surplus. |
| Payroll | net = gross - payroll / `crew_payday`. **If net <= 0, the factory is treated as striking: it earns 0 and owes nothing** (friendly: no debt or strike is started by being away). Say if the live rules suggest otherwise. |
| Wear | Offline, each wearing building loses max(0, wear - its share of the builders' maintain capacity) x elapsed time, but **never drops below 50%** (no slowdown or breaking from being away). |
| Research | Research timers already run offline (`ResearchService`). Research goods aren't hauled offline. |
| Paying out | The offline return, Time Warp (ad and shop), Double Offline and Entropy Surge pay the crew world's money through `MoneyWallet.Earn` (and `Lifetime`) wherever they pay entropy today for other worlds. Follow each one and list it. Other sites and worlds behave as before. |
| Coming back | `WorldPrimer` should leave crew buildings as they are. Crew agents re-spawn at their posts as C4a does. Check the world doesn't start empty or stalled; if it does, note it. |

## Work

1. `CrewIdleAnalyzer` (pure, no Unity) and `CrewIdleSnapshot` (money/s, shipments/s, the limits that bound it). It
   goes in `siteSnapshots` the same way (extend `IdleCollectionSnapshot` with a `money` field if that's cleanest).
2. Wire it into `BuildSiteSnapshot` for the crew world, and wire the payout paths above.
3. The offline return popup says "+$12,345 while you were away" for the crew world, in Spanish too. Find how the
   popup shows entropy and add money beside it.
4. Offline wear on return, using the elapsed time the payout uses (the idle cap applies).
5. **Docs:** the crew world's offline rules in `save-system.md` ("Idle/offline earnings"), replacing the "pays nothing
   offline" line; `economy-balance.md` gets "Crew offline" with a worked example; update `architecture.md`.

## Tests (EditMode)

- **Analyzer:**
  - a one-chain factory pays the order price for what it makes;
  - a transport, loading or order limit each caps it;
  - power and condition scale it;
  - an unbuilt building or a striking-net factory gives 0;
  - payroll is subtracted.
- **Payout:**
  - the offline return pays money into Money and Lifetime;
  - Time Warp in the crew world pays money;
  - other worlds' entropy is unchanged.
- **Wear:** offline wear floors at 50% and respects maintenance capacity.
- **Parity:** for the C5a worked example (one Roaster, 2 loaders, 3 transporters), the snapshot's $/s is within 20% of
  a tick-by-tick run of the pure rules over 30 minutes, or say why not.
- **Saves:** the snapshot round trips, and an old save (no money field) pays 0 without errors.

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

## Done when

- [ ] The full EditMode suite passes via MCP, with the counts before and after.
- [ ] A report with:
  - files changed;
  - every payout path and what it pays in the crew world;
  - the parity result;
  - a worked example;
  - what the player sees on return;
  - decisions beyond the brief, and anything unsure.
