# Crystals on UGS Economy: setup and rollout

Design and phases: `docs/agents/tasks/feature-economy-crystals.md`. Everything is behind the Remote Config flag
`economy.enabled` (default **false**): off, the save holds the balance as before. Do these steps per environment
(development first), and turn the flag on only after phases 1-4 have shipped in the build players run.

## 1. Economy configuration (dashboard, once per environment)

The UGS CLI has no Economy deploy support, so this is set up by hand (it changes rarely).

1. Unity Cloud -> (project, environment) -> **Economy** -> Configuration.
2. **Currency**: ID `CRYSTALS` (exactly; `CrystalRules.CurrencyId`), name "Crystals", initial balance `0`, no maximum.
3. **Publish** the configuration. Until it is published the Cloud Code functions return `economy_config` and the
   game keeps showing the cached balance.
4. **Real Money Purchases** (crystal packs; needed once `economy.enabled` is on, or packs stay pending). One per
   pack. The ID is the store product id in upper case (`CrystalRules.PurchaseIdFor`), and the reward is the
   pack's crystals (`PremiumShopCalculator.CrystalPackTiers`):

   | ID | Google Play / App Store product id | Reward |
   |---|---|---|
   | `CRYSTALS_TIER1` | `crystals_tier1` | 600 `CRYSTALS` |
   | `CRYSTALS_TIER2` | `crystals_tier2` | 3,200 `CRYSTALS` |
   | `CRYSTALS_TIER3` | `crystals_tier3` | 7,500 `CRYSTALS` |
   | `CRYSTALS_TIER4` | `crystals_tier4` | 20,000 `CRYSTALS` |

5. **Store keys** (Economy -> Settings): the Google Play **license key** (Play Console -> Monetize -> Monetization
   setup -> Licensing) and the App Store **shared secret** (App Store Connect -> the app -> App information). Without
   them every receipt check fails, and the game keeps the purchases pending (no crystals, nothing lost). They
   arrive once the keys are set.
6. Publish again after any change.

How a purchase flows with the flag on: `IAPService.ProcessPurchase` returns `Pending` and sends the receipt to
Cloud Code `CrystalRedeem`, which has Economy check it with the store and grant the reward. The purchase is
confirmed to the store only on a definite answer: paid, already redeemed, or invalid (a forged or foreign
receipt). Anything else leaves it pending. It is retried when the app resumes, and the store redelivers it on
the next launch. The Editor's fake store can't be checked, so those purchases are confirmed without crystals.

## 2. Access Control (block client Economy writes)

`live-ops/access-policy-economy.json` denies players every Economy write. Cloud Code uses the service token, so
only our functions (and receipt redemption, phase 4) can change a balance. Apply it per environment: dashboard
**Access Control** -> Project policies -> add the statement from the file, or `PATCH`
`https://services.api.unity.com/access/v1/projects/{projectId}/environments/{environmentId}/resource-policy` with
the file's `statements`. A request it blocks returns 403 with code **56**, which the game does not treat as a ban
(`AccountSuspension` keys on the per-player code 57 only).

## 3. Cloud Code

The functions (`CrystalWallet`, later `Spend` / `Grant`) live in `PveModule` and ship with its normal deploy
(`docs/runbooks/pve-backend-setup.md`). Nothing extra to deploy.

## 4. Turning it on

1. Development: Remote Config `economy.enabled = true`. Launch an internal build: the log shows
   `[Crystals] Moved N◆ from the save to the server (one time).` on the first launch and the HUD shows the server
   balance. Player Management -> the player -> Economy shows the same balance.
2. Production: the same, after the device checks in the task file pass.

To turn it off again, set `economy.enabled = false`: the game goes back to the save balance, which is the last
server balance the device saw (spends and grants made while on are in it).
