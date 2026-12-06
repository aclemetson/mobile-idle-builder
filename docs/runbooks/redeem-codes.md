# Redeem codes (#569)

Players type a code in **Settings > Redeem Code** and get crystals and/or a cosmetic. Codes live on the server
only (no build needed): Cloud Save custom item `redeem_codes`, one key per code, in each environment. The Cloud
Code function `RedeemCode` (module `PveModule`, `CloudCode/PveModule/PveModule/RedeemCodes.cs`) checks every
attempt. Spec: `docs/agents/tasks/feature-redeem-codes.md`.

## Rules players see

- **Once per account, on every device.** A Google or Apple account is one UGS player on all its devices, and the
  code's key lists every player who redeemed it. Redeeming again (another phone, a reinstall, a double tap) says
  "This account already redeemed that code" and grants nothing.
- **Guests can't redeem.** They see "Sign in with Google or Apple to redeem codes". (A guest install is a new player
  each time, so it can't be held to once per account.) Linking Google to a guest keeps the same player, so
  nothing is lost by signing in first.
- Expired, disabled, used up, unknown: each has its own message. Ten wrong codes in an hour locks the account
  out of trying for the rest of that hour.
- Crystals: with `economy.enabled` on they are paid into the server ledger (`crystal_ledger`, order key
  `redeem:<code>`); off, the game adds them to the save. Cosmetics always go into the save (`pveCosmetics`).

## One-time setup (per environment)

1. Unity Cloud > Administration > Service accounts: create `ops-redeem-codes` with the environment role
   **Cloud Save Editor** in the environments you will make codes in (development, qa, production). Make a key and keep
   it in the password manager (inventory row in `secrets.md`).
2. Deploy the PvE module with the `RedeemCode` function to that environment (`pve-backend-setup.md`,
   `scripts/deploy-cloud-code.sh`). Old builds don't call it, so deploying early is safe.
3. After the first deploy, check the server-side sign-in check works (below).

## Make codes

Set the environment variables for one shell (PowerShell shown):

```powershell
$env:UGS_REDEEM_SERVICE_KEY_ID = "..."; $env:UGS_REDEEM_SERVICE_KEY_SECRET = "..."
$env:UGS_PROJECT_ID = "..."; $env:UGS_ENV_ID_PRODUCTION = "..."   # or _DEVELOPMENT / _QA
```

A shared code (Discord, a weekly shout-out). Dates are UTC; a bare `--expires` date lasts to the end of that day:

```
python scripts/redeem_codes.py --env production create DISCORD2026 --crystals 100 --expires 2027-03-31 --max-uses 5000 --note "Discord join"
```

Single-use tester codes (one per tester; the CSV is written to the current folder, hand one line to each person):

```
python scripts/redeem_codes.py --env qa create --count 30 --prefix BETA --crystals 250 --cosmetic title_idle_physicist --note "closed beta wave 1"
```

Add `--dry-run` to see what would be written. Rewards: `--crystals N` and/or `--cosmetic <id>` (repeatable; ids from
`Assets/Scripts/PvE/PveCosmetics.cs`, a typo is refused). Codes are 4-24 letters/digits; the game ignores case,
spaces and dashes. Existing codes are never overwritten: pick a new code.

**Keep shared codes capped** (`--max-uses`). The list of redeemers lives in the code's own key, and one key holds
up to a few MB, so tens of thousands of uses per code is fine. Use a new code per campaign rather than one forever code.

## Check, disable, enable

```
python scripts/redeem_codes.py --env production list                # uses / cap, reward, dates, notes
python scripts/redeem_codes.py --env production show DISCORD2026    # the stored JSON, redeemers included
python scripts/redeem_codes.py --env production disable DISCORD2026 # players then see "That code has expired."
python scripts/redeem_codes.py --env production enable DISCORD2026
```

Edits are written with the key's write lock, so an edit never erases a redemption that landed meanwhile (the
script says to run it again). Don't edit a code's key by hand in the dashboard: a save there without the lock can drop
redeemers.

## Support

- "My code didn't work": `show` the code (expired? used up? disabled?). The player's own record is their protected
  Cloud Save item `redeem_history` (Player Management > the player > Cloud Save): `redeemed` lists their codes and
  rewards, `failuresUtc` their recent wrong tries.
- Lost crystals with economy on: the ledger's `orders` holds `redeem:<code>` once paid. A redemption that died before
  paying is paid on the player's next attempt with the same code.
- Analytics: `code_redeemed` with `result` (Ok, AlreadyUsed, Expired, UsedUp, Invalid, SignInRequired,
  RateLimited, Network); `code_id` only for real codes.

## Checking the server-side sign-in check

`RedeemCode` reads the caller's linked identities (Player Authentication `GetPlayer` with the player's own token)
and refuses a player without Google or Apple. If that lookup fails, it logs `RedeemCode <player> account check
failed` (Cloud Code > Logs) and allows the call, because the game already hides the field from guests and
once-per-account still holds. After the first deploy, redeem once from a signed-in device and look for that warning;
if it shows, the check is not running on the server and a modified client could redeem as a guest (each guest
still only once per code, and caps still apply).

## Store rules

Both stores allow promo codes for in-game currency. Never tie a code to a rating or a review (no "review us for a
code"); giveaways for joining Discord or finishing the beta are fine.
