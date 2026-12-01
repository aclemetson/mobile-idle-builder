# Feature: Server-held Crystals (Cloud Code + Cloud Save)

**Status:** code complete 2026-11-28, behind `economy.enabled` (off). PRs #612 wallet, #613 spends, #614 grants,
#615 purchases, #616 docs, #617 the switch from UGS Economy to a Cloud Save balance. Rollout pending:
`docs/runbooks/economy-setup.md`, then the flag on in development, device checks, production.
**Size:** XL (6 PRs).
**Required reading:** `architecture.md`, `save-system.md`, `economy-balance.md` (Crystals), `feature-flags.md`,
`tasks/feature-pve-tournaments.md` (Cloud Code module patterns), `../runbooks/pve-backend-setup.md` (deploy).

## Why

Crystals (paid currency) live in `SaveData.paidCurrency` on the device, so anyone can edit them, and support
can't grant or refund them except by hand-editing a save. With a server-held balance: purchases are checked
against the store receipt, earned crystals are checked by Cloud Code, and support edits one field.

**No UGS Economy.** It closed to new projects on 2026-09-08 (found during rollout). The first five PRs were
built on it. #617 moved the balance to the protected Cloud Save item `crystal_ledger`, following Unity's
recommended replacement (Cloud Code + Cloud Save + Remote Config). Every other piece stayed.

## Decisions (user, 2026-11-28)

| Question | Decision |
|---|---|
| Offline | **Block crystal spends while offline.** The rest of the game keeps working offline. |
| Scope | **Crystals only.** Entropy, prestige currency, Strings, Insight stay in the save. |
| Earned crystals | **Server-checked grants**: tournament rewards paid by Cloud Code itself; achievement / daily / minigame / ad grants go through a Cloud Code function that checks the claim. |
| Existing balances | **Trust once, then server**: the save's balance moves to the server once (capped at 200,000◆), then the save copy is only a display cache. |
| After Economy closed | **Cloud Save balance**; Google Play receipts verified in Cloud Code; App Store purchases paid unverified (deduplicated) until App Store Server API checks are added. |

## Where crystals move, and the server rule

| Kind | Code | Server rule (Cloud Code, `CloudCode/PveModule/PveModule/Crystals.cs`) |
|---|---|---|
| Grant: achievement claim | `AchievementService.ClaimReward` -> `CrystalWallet.Credit` | id must exist with that reward (`achievements.json`, embedded); once per period: UTC day / ISO week / month, Progression once ever |
| Grant: login calendar | `DailyEventService.GrantReward` -> `Credit` | once per UTC day, at the server's own calendar position (seeded once from the client) |
| Grant: Cyclotron Kick bonus | `CyclotronProgress.Collect` -> `Credit` | 5◆, at most 6 per UTC day |
| Grant: rewarded ads | `AdService.GrantReward` -> `Credit` | Crystal Drop 25◆ 1/day; Entropy Surge crystal roll 10◆ up to 24/day |
| Grant: tournament reward | `Claim(week, economy)` | the server adds it to the ledger; the client adds none (`ApplyReward(serverPaysCrystals)`) |
| Grant: crystal pack | `IAPService.OnPurchasePending` (IAP v5, was `ProcessPurchase`) -> `CrystalWallet.RedeemAsync` -> `CrystalRedeem` | Google Play: signature (license key) + package/product/state; App Store: unverified. One record per order project-wide (`crystal_orders`) |
| Spend: shop | `PremiumShopService.TryBuy*` -> `CrystalSpend` | price from the shared `PremiumShopCalculator` tables; refused when short |
| Spend: research skip | `ResearchService.SkipActive` -> `CrystalSpend` | priced from the reported remaining time, capped at 30 days |

Every balance change is one read-modify-write of `crystal_ledger` under its write lock (`PveStore.WithRetry`).
The migration, a spend and a grant each land in a single write together with their record, so concurrent calls
can't double-spend or double-pay.

**Accepted risks:** the research skip is priced from the remaining time the client reports, so a lower report
only makes the player's own skip cheaper. App Store packs are not verified yet.

## Client

- `CrystalWallet` (`Assets/Scripts/Services/Crystals/`): reads the balance after the cloud reconcile and on resume
  (after any "which save?" choice). The first read runs the migration.
- **Spends:** charge the server, then set the cache to the new balance plus the price and run the unchanged local
  purchase.
- **Grants:** `Credit` shows the crystals at once and queues them in `SaveData.pendingCrystalGrants`. The queue
  is sent only after the first balance read, so the migration never counts a queued grant.
- **Purchases:** confirmed to the store only on a definite answer.
- **Cache:** `SaveData.paidCurrency` is the server balance plus what is still queued.
- **Shared code:** rules and models in `CrystalRules.cs` are compiled into the module too.
- **Dev console:** `crystals`, `crystals refresh`.

## Non-goals
- Strings, entropy, prestige currency on the server.
- Ad-view verification via LevelPlay server-to-server callbacks (the daily caps limit abuse instead).
- Offline spending.
