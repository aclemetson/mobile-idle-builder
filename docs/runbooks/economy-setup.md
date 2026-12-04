# Server-held Crystals: setup and rollout

Design and phases: `docs/agents/tasks/feature-economy-crystals.md`. Everything is behind the Remote Config flag
`economy.enabled` (default **false**): off, the save holds the balance as before.

UGS Economy closed to new projects on 2026-09-08, so this project doesn't use it. Following Unity's recommended
replacement (Cloud Code + Cloud Save + Remote Config), the balance is the `balance` field of the protected Cloud
Save player item `crystal_ledger`. Players can read it, and only the Cloud Code module writes it. Do these steps
per environment, development first.

## 1. Receipt-check settings (dashboard, once per environment)

Cloud Save -> Game Data (custom items) -> create custom ID **`crystal_settings`**, key **`settings`**, value:

```json
{ "googlePlayPublicKey": "<base64 key>", "packageName": "com.clemtek.mobileidlebuilder" }
```

The key is Play Console -> the app -> Monetize -> Monetization setup -> **Licensing** -> the base64 RSA public key.
It's a public key, not a secret. Until it's set, Google Play crystal packs stay pending: no crystals, nothing
lost, and they're paid once the key is there.

App Store purchases are not verified yet. They're paid on their transaction id, which also stops a second
redemption (an accepted risk until App Store Server API checks are added; see the task spec).

## 2. Cloud Code

The functions (`CrystalWallet`, `CrystalSpend`, `CrystalGrant`, `CrystalRedeem`) live in `PveModule` and ship
with its normal deploy (`docs/runbooks/pve-backend-setup.md`). Nothing else needs deploying. The module embeds
`achievements.json` and `game_data.json` (the grant amounts), so redeploy it after changing either.

## 3. Turning it on

1. Development: Remote Config `economy.enabled = true`. On an internal build, the dev console's `crystals` shows
   the state. The log shows `[Crystals] Moved N◆ from the save to the server (one time).` on the first launch.
   Player Management -> the player -> State -> `crystal_ledger` shows the same `balance`.
2. Try a shop purchase, a research skip, an achievement claim, the login reward, and a test crystal pack (a Play
   license tester account). Check each in `crystal_ledger`.
3. Production: the same steps, after the device checks pass.

To turn it off again, set `economy.enabled = false`. The game goes back to the save balance, which is the last
server balance the device saw.

## How purchases flow (flag on)

`IAPService.OnPurchasePending` (IAP v5, #536) leaves the order pending in the store (no `ConfirmPurchase` until the
server answers) and sends its unified receipt (`Order.Info.Receipt`) to Cloud Code `CrystalRedeem`:
1. **Google Play:** checks the signature with the license key, then that the package, product and state match.
2. **One record per order, project-wide** (the private custom item `crystal_orders`): a receipt can't be redeemed
   twice or by another player.
3. **Credit:** the pack's crystals are added to the ledger balance.

The purchase is confirmed to the store only on a definite answer: paid, already redeemed, or invalid (a forged,
mismatched or foreign receipt). Anything else, including a missing key, leaves it pending. It's retried when the
app resumes, and the store redelivers it on the next launch. The Editor's fake store can't be checked, so those
purchases are confirmed without crystals.
