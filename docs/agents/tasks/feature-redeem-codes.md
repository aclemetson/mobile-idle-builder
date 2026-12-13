# Feature: Redeem codes (#569)

**Status:** built 2026-12-06 on `feat/569-redeem-codes`, target `integration/2026-12-05d`. Pending: module deploy per
environment, the `ops-redeem-codes` service account, the server sign-in check confirmed in the logs, a phone check.

**As built (differs from the plan below):** the once-per-account record is the code's own key (`redeemedBy`, checked
and written with the use count in one locked write), not the player's history: Cloud Save has no create-if-missing,
so a first write to a new player item can't be guarded against a double tap. `redeem_history` keeps each reward
(the replay answer, `serverPays`/`paid`) and the wrong tries. One analytics event `code_redeemed` with a `result`
parameter instead of two. Account deletion takes the player off the codes' lists (`RedeemCodes.ForgetPlayer`).
**Size:** S-M (one PR; chart task l2, 0.5 wk, planned 2027-01-19 to 01-21, started early).
**Required reading:** `architecture.md`, `save-system.md` ("Cross-device saves"), `tasks/feature-economy-crystals.md`
(ledger, grants, `economy.enabled`), `tasks/feature-pve-tournaments.md` + `../runbooks/pve-backend-setup.md`
(Cloud Code module, deploy), `analytics.md`, `ui-toolkit.md`, `testing.md`.

## Why

Community and beta incentives (joining the Discord, finishing the closed beta, a weekly shout-out) need a way to
hand out rewards without a build. Testers in the closed beta (2027-01-18) are the first users.

## Decisions (owner, 2026-12-06)

| Question | Decision |
|---|---|
| Where codes live | Server side only (Cloud Code + Cloud Save). The client never decides whether a code is valid. |
| Once per what | **Once per account**, across every device. Cross-play already maps one Google / Apple account to one UGS player on every device, so the server records redemptions per UGS player id. |
| Guests | **Sign-in required.** Redeem Code works only when signed in with Google or Apple. A guest sees "Sign in to redeem codes" with the sign-in buttons. (Each guest install is a new player, so allowing guests would let a reinstall redeem a shared code again.) A guest who links Google keeps the same player id, so nothing is lost. |
| Making codes | A script in `scripts/` (repeatable), not hand-edited dashboard data. |
| Rewards | Crystals, and PvE cosmetics by id (`PveCosmetics.All`: name colour, title, belt theme). |
| Code shapes | Shared codes (e.g. `DISCORD2026`: expiry + total-use cap) and single-use codes (tester codes: cap 1). |

## Server (`CloudCode/PveModule/PveModule/RedeemCodes.cs`, new)

Function **`RedeemCode(code)`**. The name `CrystalRedeem` is taken (IAP packs): do not reuse it.

1. **Account check.** Refuse guests with `SignInRequired`. Try to check it on the server: read the player's
   linked identities (Player Authentication admin API, `externalIds` with `google.com` / `apple.com`) using the
   module's service token. If the service token is refused for that API, keep the client-side gate only and say
   so in the PR and in the runbook (the per-player rule below still holds; caps limit a modified client).
2. **Normalize** the code: trim, upper-case, drop spaces and dashes. Shared rules (normalize, result codes,
   reward model) go in `Assets/Scripts/Services/RedeemCodeRules.cs`, plain C# 9, linked into the module like
   `CrystalRules.cs` (add the `<Compile Include>` to `PveModule.csproj`).
3. **Look up** the definition in Cloud Save **custom data** (class `redeem_codes`, one key per code id; clients
   cannot read or write custom data). Definition: `{ id, rewardCrystals, cosmetics[], startsUtc?, expiresUtc?,
   maxUses (0 = unlimited), disabled }`. Unknown -> `Invalid`; not started / expired / disabled -> `Expired`.
   Unknown cosmetic ids in a definition are refused (`PveCosmetics.Find`), so a typo can't grant nothing.
4. **Once per player:** protected player item `redeem_history` (map code id -> `{ atUtc, reward }`). Already
   there -> `AlreadyUsed`, returning the original reward (a replay or double tap gets the same answer and no
   second grant).
5. **Use cap:** counter key per code in custom data (`redeem_uses_<id>`), incremented under its write lock
   (`PveStore.WithRetry`). At the cap -> `UsedUp`. Order: claim the per-player record first, then the counter,
   then pay; if the counter is full, remove the player's claim again. A crash between steps may at worst burn
   one use without paying; never pay twice.
6. **Pay.** Crystals with `economy.enabled` on: add to `crystal_ledger` in the same write as a ledger record
   (as tournament `Claim` does). Flag off: return the amount and the client adds it (`TournamentRules.ApplyReward`
   `serverPaysCrystals` pattern). Cosmetics: return the ids; the client adds them to `SaveData.pveCosmetics`
   (and the server's PvE profile if cosmetics are held there; check `PveTournament.cs`).
7. Result JSON `{ result, rewardCrystals, cosmetics[], serverPaidCrystals }`, `result` one of `Ok`, `AlreadyUsed`,
   `Expired`, `UsedUp`, `Invalid`, `SignInRequired`, `RateLimited`.
8. **Brute force:** at most 10 failed attempts per player per hour (`redeem_history` keeps the failure times) ->
   `RateLimited`.

Tests in `PveModule.Tests` (`ModuleTests.cs` style): each result code, normalization, cap reached under two
concurrent redemptions (lock conflict path), replay returns the first reward, cap rollback, rate limit,
economy on/off payment.

## Client

- `RedeemCodeService` (`Assets/Scripts/Services/`, static or self-bootstrapped like `TournamentService`):
  `RedeemAsync(code)` -> calls `RedeemCode` through the module client used by `PveApi`; applies the reward to
  the save once (record the code id in `SaveData.redeemedCodes` too, so an `AlreadyUsed` replay after a lost
  response still grants locally exactly once), forces a save, toasts, `Sfx` reward sound.
- Offline or a network error: "Couldn't reach the server, try again." Nothing is applied.
- Banned (`AccountSuspension`): treat like the other PvE calls.
- **Settings > Redeem Code** in `Assets/UI/GameHUD.uxml` (grep first: edit the Settings panel actually loaded,
  near `settings-account`): text field, Redeem button (disabled while a call runs: no double taps), result
  line. Guest: the field is hidden, "Sign in to redeem codes" shows with the existing Google / Apple buttons.
- Messages (English + Spanish in the localization tables, `project_localization`): success names the reward;
  already used; expired; used up; not a valid code; sign in first; too many tries, wait a bit.
- **Analytics:** `code_redeemed` (`code_id`, `reward_crystals`, `cosmetics`) through `TelemetryService`, and
  `code_redeem_failed` (`result`) without the typed text. Document both in `analytics.md`.
- EditMode tests: rules (normalize, result -> message), apply-once on replay, guest gate.

## Admin script (`scripts/redeem_codes.py`, uv)

`create` (id, crystals, cosmetics, expiry, max uses, `--count N` for N random single-use codes, printed and
written to a CSV), `list` (with uses), `disable`. Uses the UGS Cloud Save admin REST API with the service account
already used for Cloud Code deploys (`docs/runbooks/secrets.md`); `--env development|qa|production`. Random codes:
10 characters from an alphabet without 0/O/1/I.

## Discord (`/code`, `/claim`; owner, 2026-12-06)

Staff commands plus a member self-serve claim, environment per command. The Worker in
`scripts/discord/broadcast-worker/` (`src/codes.js` rules, `src/commands.js` handlers, `src/ugs.js` Cloud Save calls)
writes `redeem_codes` and the new `redeem_campaigns` item directly with its own service account; production needs the
Developer role. A campaign hands each Discord user one single-use code tagged with `campaign`; `RedeemCode` adds the
player to the campaign's `redeemedBy` under its lock before taking the code (and takes them off again if the code is
refused), so a reward is once per game account per campaign: `RewardClaimed` otherwise. Account deletion clears it.
Runbook section "Discord".

## Docs

- `docs/runbooks/redeem-codes.md`: create a code, hand out tester codes, disable one, read uses; store rules
  (rewards may never be tied to ratings or reviews).
- `architecture.md` service row, `analytics.md` events, this file's Status, chart task l2 dates in
  `docs/launch-schedule.html` (finished early).
- Deploy: the module change needs `scripts/deploy-cloud-code.sh` per environment (owner).

## Done when

- [ ] Redeem UI in Settings with success / already used / expired / used up / invalid / sign-in messages
- [ ] `RedeemCode` Cloud Code function with tests; once per account across devices; safe against double taps
      and replays
- [ ] Guests cannot redeem
- [ ] Script creates shared and single-use codes; runbook written
- [ ] Full test suite green (`scripts/test-local.ps1`) and module tests green

## Non-goals

- Codes that grant entropy, prestige currency or items (later, if live ops wants them).
- A dashboard UI for codes.
- Per-device limits.
