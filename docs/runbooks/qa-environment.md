# QA environment for external testers (f6, #660)

External testers get **QA builds**: the store build (no dev console, no cheats) talking to its own UGS
environment, `qa`. Their saves, crystals, tournaments and analytics never mix with internal `development` builds
or real players in `production`. The closed beta (2027-01-18) runs on it.

| | Development (internal) | QA (external testers) | Production |
|---|---|---|---|
| Build | `BuildAndroidDevelopment`, `BuildIOSDevelopment` | `BuildAndroidQa`, `BuildIOSQa` | `BuildAndroid`, `BuildIOS` |
| Defines | `DEVELOPMENT_BUILD;DEV_ENVIRONMENT` | `QA_ENVIRONMENT` | none |
| UGS environment | `development` | `qa` | `production` |
| Store code | N x 10 + 0 | N x 10 + 1 | N x 10 + 2 |
| Lane | release merge -> Release Internal + Release iOS | push to `develop` -> **Release QA** (after approval) | manual on `main` |
| Play | internal track | closed track `qa` (`PLAY_QA_TRACK`) | production |
| TestFlight | `TESTFLIGHT_GROUPS` | `TESTFLIGHT_QA_GROUPS` (external group) | `TESTFLIGHT_PROD_GROUPS` |
| Git tag | `build/android/<v>`, `build/ios/<v>` | `build/android-qa/<v>`, `build/ios-qa/<v>` | |

Same app id and bundle id for all three (the store code's last digit keeps them apart). QA builds show a badge
(bottom left, `v0.6.250 QA`), the version line in Settings says `QA`, and Settings > Support has **Tester page** and
**Report a bug**. Both open the tester page on the studio site (`links.testerLinkUrl`): the build's checklist (from
`docs/what-to-test.md` at the build's tag), bug, idea and day-3 / day-14 survey forms, read on the admin site's Feedback
tab. When the site can't be reached, Report a bug copies version, environment, player id and device to the clipboard
and opens `links.bugReportUrl` instead.
Ads and purchases follow `ads.mode` and `iap.mode` in the qa environment; production builds never simulate either.

**Money in the closed beta (decided 2026-12-12, replaces "no purchases" from #840):** nobody is charged, but testers
meet the same choices as players.
- **Ads** are simulated (`ads.mode = simulated`): a 30 s countdown (`ads.simulated_seconds`) that has to run out before
  the reward. Unity's terms forbid live ads to beta testers
  ([Unity Ads FAQ](https://docs.unity.com/grow/en-us/ads/references/faq); full sources in
  `docs/testing/beta-plan.md`), so never set `ads.mode = real` in `qa` while testers are on it. Live ad fill is
  checked by internal testers on LevelPlay test devices.
- **Purchases** are simulated with a budget (`iap.mode = simulated_budget`): Crystals packs and Ad-Free can be bought
  from a pretend $20 a month (`iap.simulated_budget_usd`, refills on the 1st, UTC). The store is never contacted and
  Restore Purchases is hidden. `iap.mode = disabled` turns purchases off.
- **Moving to production:** a QA save opened by a production build loses the simulated crystals and Ad-Free
  (`SimulatedStore.StripForProduction`). Tell testers this before the beta ends.

Both modes are the QA build's own defaults, so they hold even without the dashboard keys. The old `iap.enabled` and
`ads.test_mode` keys only matter to builds from before 2026-12-12.

## How a QA release happens

1. A `release/* -> develop` PR merges (PR Tests already passed).
2. **Release QA** starts and waits on the `qa` GitHub environment. Approve it in the run page (or reject: nothing ships).
3. In parallel: the Android QA bundle builds on the Windows runner, Cloud Code deploys to `qa`, and `release-ios.yml`
   runs with `variant=qa`.
4. Android goes to the Play closed track; iOS goes to TestFlight and joins the external group (Beta App Review the
   first time, then usually automatic).
5. The qa environment gets `update.latest.android/ios` (the in-game update prompt) and the what's-new notes, the
   builds are tagged, and Discord gets "QA build is ready" in the beta channel.

By hand: `gh workflow run "Release QA" --ref develop`. Message QA testers in game:
`gh workflow run dev-broadcast.yml -f environment=qa -f message="..."`. Publish live-ops game data to them:
**Publish Game Data** with `environment=qa` (waits on the `qa` approval).

## One-time setup (owner)

Nothing below is in code. Until a step is done, the matching workflow step is skipped or fails with a clear message.

### Unity Gaming Services
- [ ] Create the `qa` environment in the project.
- [ ] Copy Remote Config from `development` into `qa` (feature flags, `ads.*`, `economy.*`, `analytics.*`,
      maintenance, `links.*`). Set `links.bugReportUrl` to the testers' bug forum. Then set
      `ads.mode = simulated`, `ads.simulated_seconds = 30`, `iap.mode = simulated_budget` and
      `iap.simulated_budget_usd = 20` in `qa`.
- [ ] Cloud Save, Leaderboards and the other products tournaments use: enable them in `qa`.
- [ ] Deploy Cloud Code once by hand or let the first Release QA do it (needs the `ci-qa` key below); the crystal
      ledger / economy modules too if `economy.enabled` will be on.
- [ ] Analytics on in `qa`. Its events stay apart from `development` in the balancing dashboard (filter by environment).
- [ ] Push: FCM and APNs keys for `qa`.
- [ ] Service account `ci-qa`: Cloud Code Editor in `qa` only (mirror `ci-development`). Remote Config in qa is written with `ci-project`.
- [ ] Sign-in: the same Google and Apple client ids as dev work (same app id); nothing new.

### Google Play
- [ ] Play Console > Testing > Closed testing > **Create track** named `qa` (or set the repo variable `PLAY_QA_TRACK`).
- [ ] Testers: a Google Group or email list on that track; share the opt-in link.
- [ ] Don't add closed-beta testers as license testers: their purchases are simulated in the game. License testers are for
      internal IAP testing only.
- [ ] Closed testing needs the Data safety form, content rating and app access filled in (`docs/store/`).

### App Store Connect
- [ ] TestFlight > **External testing** group (e.g. "QA"); public link or invites.
- [ ] Beta App Review info: description, what to test, contact (first external build only).
- [ ] No sandbox tester accounts for external testers: QA builds simulate purchases in the game. Sandbox accounts stay for
      internal testing (`app-store-iap-testing.md`).
- [ ] Export compliance and the privacy answers (`store-privacy-declarations.md`); f5's privacy manifest ships in the build.

### GitHub
- [ ] Environment **`qa`**: required reviewer (you), deployment branch rule `develop`.
- [ ] Secrets: `UGS_ENV_ID_QA`, `UGS_QA_SERVICE_KEY_ID`, `UGS_QA_SERVICE_KEY_SECRET` (the `ci-qa` account).
- [ ] Variables: `TESTFLIGHT_QA_GROUPS` (the external group's name), optional `PLAY_QA_TRACK`.
- [x] Add the `ci-qa` key to `ugs-key-check.yml` (2026-12-05, #534): it must reach Cloud Code in `qa` and be
      refused Remote Config and everything in development. Rotate it with `scripts/rotate-ugs-key.ps1 -Account ci-qa` (secrets.md, procedure A).
- [ ] **Last:** repository variable `QA_LANE_ENABLED` = `true`. Release QA does nothing until then (GitHub would
      create a missing `qa` environment with no reviewers, so the lane must not run before the environment exists).
      Then run it once by hand: `gh workflow run "Release QA" --ref develop`.

## Tester support

- **A tester's save:** Unity Cloud dashboard, `qa` environment, Player Management (same steps as
  `player-support.md`, in `qa`).
- **Roll back:** Play Console: halt the closed-track release and promote the previous one. TestFlight: expire the
  build; testers keep the previous one. Then set `update.latest.*` in `qa` back to that version.
- **Grant late-game access:** not built; QA builds have no dev console by design. Grant crystals or prestige
  currency from the dashboard (Cloud Save) if a tester needs to reach late content.
