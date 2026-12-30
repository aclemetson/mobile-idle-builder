# Feature Flags

Externally-controlled toggles that change behavior **without an app-store rebuild**, separated by
environment (dev vs prod). Use these to ship a feature hidden, kill a misbehaving system, or stage a
rollout. Backed by **Unity Remote Config** (UGS) — the same ecosystem as Auth/Cloud Save, so no new vendor.

> Verified against: `feature/feature-flags`, 2026-06-21; production builds + Prod Publish Version (#416) 2026-12-01; PvE tournaments (TournamentService) 2026-11-23; game-data publisher (#210), maintenance schedule (#224) and single UGS session (#209) 2026-11-26; qa environment (f6) 2026-12-02.; crew-world flag (c13) 2026-12-08. Managers removed (C1), 2026-12-08. release/0.8, 2026-12-29 (audit #1060/#1057 fixes: opt-in card wording).

## How it works

- **Provider:** Unity Remote Config (`com.unity.remote-config`, assembly `Unity.RemoteConfig`). Guarded by
  the `REMOTE_CONFIG` versionDefine in `MobileIdleBuilder.asmdef` (same pattern as `UNITY_PURCHASING`), so
  the project still compiles if the package is absent — flags just fall back to cache/defaults.
- **Resolution order (every read):** remote (fetched this session) > on-disk cache (last known values) >
  compile-time default in `FeatureFlags`. Defaults are chosen so a total fetch failure leaves the game in
  its current shipped state.
- **Cache:** `feature_flags.json` in `LocalSaveService.SaveDirectory` (`FeatureFlagService.cs`; `persistentDataPath` unless a test overrides it). Loaded synchronously in
  `FeatureFlagService.Awake`, so reads are correct from the previous session *before* the network fetch
  finishes. `FetchAsync` overlays fresh remote values and rewrites the cache.
- **Environment:** inherited from the existing UGS init in `UGSCloudSaveService.InitializeAsync`
  (`UgsEnvironment.Resolve`: editor / `DEV_ENVIRONMENT` → `development`, `QA_ENVIRONMENT` → `qa` (external
  testers, f6, `docs/runbooks/qa-environment.md`), store builds → `production`). A value set in one dashboard
  environment does not affect the others. `FeatureFlags.IsQaBuild` is true only in QA builds (badge, Settings >
  Report a bug); `IsTestBuild` = dev or QA. `DEV_ENVIRONMENT` is not in
  ProjectSettings (#416): only `BuildScript`'s Development variant adds it (`StoreVersion.ExtraDefines`, with
  `DEVELOPMENT_BUILD`), so `BuildAndroid` / `BuildIOS` and any build from the Build window are production builds.
- **Timing:** services read flags during `Awake`/`Start` and the HUD during init — all *after* the cache is
  loaded but the network fetch lands later (post-UGS-auth, in `SaveManager.ReconcileWithCloud`). So a flag
  change flips on the **next launch** (once cached). Acceptable for kill-switches. Same-session live
  application is intentionally out of scope (would need an `OnFlagsChanged` event).

### Key files
- `Assets/Scripts/RemoteConfig/FeatureFlags.cs` — registry: keys, defaults, typed accessors, `All[]`.
- `Assets/Scripts/RemoteConfig/FeatureFlagResolver.cs` — pure resolution/merge helpers (unit-tested).
- `Assets/Scripts/RemoteConfig/FeatureFlagService.cs` — singleton: self-bootstraps via
  `[RuntimeInitializeOnLoadMethod]` (no scene placement — no serialized fields, can't be lost in a refactor),
  loads cache, `FetchAsync`.
- Fetch hook: `SaveManager.ReconcileWithCloud` (after UGS init, before the cloud-save gate), via
  `FetchIfStaleAsync`: it reuses the splash gate's fetch when that is under 2 min old
  (`FeatureFlagResolver.IsFresh`), so a returning player fetches once per launch (#209).
- Tests: `Assets/Scripts/Tests/FeatureFlagResolverTests.cs`.

## Shipped flags

| Key | Type | Default | Gates |
|---|---|---|---|
| `pve.enabled` | bool | `true` | Weekly PvE tournaments (kill-switch, 2026-11-23). Off: the Tournament drawer button stays and its panel shows Disabled, headlined "Coming Soon" (2026-11-26: production keeps it off until PvE launches); `TournamentService` sends no snapshots and the panel fetches no status. Replaced `pvp.enabled` (the dead PvP stub). |
| `iap.mode` | string | per build: dev `real`, QA `simulated_budget`, production `real` | How real-money purchases run (`IapMode`, replaced `iap.enabled` 2026-12-12). `disabled`: `IAPService.Start` skips store init and the premium shop hides the Crystals tab (the kill switch; tabs that spend owned crystals stay). `simulated`: an in-game confirmation instead of the store, nobody is charged, no limit. `simulated_budget`: the same, out of `iap.simulated_budget_usd` per month. `real`: the store (store test accounts are not charged). **Production builds accept only `disabled` and `real`**; a missing or unknown value is the build's default (`FeatureFlags.ResolveIapMode`). Read once per launch (`IAPService.Mode`; UI must ask that, not the flag). Rules: `SimulatedStore`; purchases are logged in `SaveData.simulatedPurchases` and taken back by a production build. |
| `iap.simulated_budget_usd` | int | `20` | Monthly test budget in US dollars for `iap.mode = simulated_budget`; refills on the 1st of the UTC month. Crystals packs and Ad-Free count against it. |
| `economy.enabled` | bool | `false` | Server-held Crystals (`CrystalWallet`, `docs/agents/tasks/feature-economy-crystals.md`): on, the Cloud Save `crystal_ledger` holds the balance (Cloud Code writes it) and `SaveData.paidCurrency` is a display cache; the first call per player migrates the save balance once. Off = the save is the balance (shipped behaviour). Setup: `docs/runbooks/economy-setup.md` |
| `engineering.enabled` | bool | `false` | Engineering (the one crew world since C2a, 2026-12-08: ore to the Dyson Sphere; `docs/agents/tasks/archive/c13-hide-crew-worlds.md`). Off: `WorldGate.IsHidden` (via `WorldGate.IsCrewWorld`) hides the world: `WorldTasks.All`/`For` leave out its delivery set (no Biology "Path to Engineering" strip, no credit, no unlock), `WorldService.UnlockWorld`/`SwitchTo` refuse it, and the Worlds panel, Research tabs/list, Statistics tabs and prestige-shop tracks (`furnace_heat`, `precision`) skip it. No save change; a save already in a hidden world logs one Warning. **The Unity Editor always reads it as on** (`#if UNITY_EDITOR` in `FeatureFlags.EngineeringEnabled`), so the crew world can be built while devices stay off. Dashboard: `false` in every environment until the crew world ships (2026-12-08) |
| `ads.enabled` | bool | `true` | `AdService.Start` skips ad-provider init; HUD hides `btn-rewards` (the tile also waits for the first prestige, `HUDController.RewardsVisible`, 2026-12-01: the tutorial run has no ads); the idle-return "Double" button is suppressed. The full reward/limit flow ships, but ads run on `MockAdProvider` until the LevelPlay SDK is wired (see `docs/runbooks/levelplay-ads-setup.md`). |
| `ads.mode` | string | per build: dev `empty`, QA `simulated`, production `real` | How rewarded ads run (`AdsMode`, replaced `ads.test_mode` 2026-12-12). `empty`: the "Test Ad" card (`TestAdProvider`, `TestAdOverlayController`): Finish grants the reward at once, Skip/back grants nothing. `simulated`: a full-screen countdown as long as a real ad (`SimulatedAdProvider`, `SimulatedAdOverlayController`, `simulated-ad-modal`); closing early asks first and costs the reward. `real`: LevelPlay on a device, the instant mock in the Editor. **Production builds ignore the key and are always `real`**; a missing or unknown value is the build's default, never real ads in a dev or QA build (`FeatureFlags.ResolveAdsMode`). Read once at startup, so a change applies on the next launch. `ads.enabled` is still the on/off switch. |
| `ads.simulated_seconds` | int | `30` | Length of a simulated ad, clamped to 5-120. |
| `cloudsave.enabled` | bool | `true` | `SaveManager` skips cloud data sync (local-only). **UGS still initializes** so Remote Config can load — this gates save sync, not auth. |
| `dailyevents.enabled` | bool | `true` | `DailyEventService.EnsureToday` no-ops; the login reward card, the Achievements dot for it and its daily notification are hidden. |
| `season.enabled` | bool | `false` | Seasons (#642, `SeasonService`): the drawer's Season button and panel, task counting, claims and the red dot. The dev console's `season on` forces it for one session. |
| `season.id` | string | `""` | Which build-side definition to load from `Resources/Seasons/<id>.json`; empty = `season_0`. |
| `season.def` | string | `""` | A whole season definition as JSON (the `SeasonDefinition` shape); when set it wins over the build's copy, so a season ships without a build. A definition that fails `SeasonRules.Validate` is refused and logged. |
| `notifications.enabled` | bool | `true` | Local OS notifications (`NotificationService`): off schedules nothing on background and never shows the opt-in card. Already-scheduled ones are cancelled on the next launch/resume. See `notifications.md`. |
| `push.enabled` | bool | `true` | Remote push registration (`RemotePushService`, UGS Push Notifications). Also needs `analytics.enabled` on, since UGS targets the push token through Analytics. Off: the device never registers this launch. Already-registered tokens stay valid until the app is reinstalled. |
| `maintenance.enabled` | bool | `false` | Master maintenance switch. See "Maintenance mode" below. Default off ⇒ fail-open. |
| `maintenance.message` | string | (generic) | Body text shown on the maintenance screen. |
| `maintenance.untilUtc` | string | `""` | ISO-8601 UTC estimated-return time; blank ⇒ no time line shown. |
| `maintenance.startsUtc` | string | `""` | ISO-8601 UTC start of a scheduled window (#224). With `maintenance.enabled` on and a future start, players still get in, and everyone in GameScene who has fetched since is sent to the splash at that moment, with no fetch. Blank (or unreadable) ⇒ maintenance applies at once. |
| `maintenance.pollSeconds` | int | `300` | Mid-session re-fetch interval, clamped to 60-1800 s (`MaintenancePollSchedule.ClampPollSeconds`). Lower it ahead of an unscheduled window; it takes effect after the client's next fetch. |
| `analytics.enabled` | bool | `false` | Master switch for `TelemetryService` (UGS Analytics). **Default off** ⇒ telemetry is opt-in: flip on to open a collection phase. Each player must also have allowed gameplay analytics in the privacy choice (f2, `PrivacyConsent`); the flag never overrides a "no". See `analytics.md`. |
| `analytics.studio.enabled` | bool | `false` | Also send every event to our own store (`StudioSink`, #864). Needs `analytics.enabled` and the player's consent as well. Turn on per environment once the privacy policy covers it. |
| `analytics.studio.url` | string | `"https://clemteksoftworks.com/api/telemetry"` | Where `StudioSink` posts batches and account deletion sends its `DELETE`. Blank = the sink records nothing. |
| `analytics.phase` | string | `"default"` | Label stamped on every event as `collection_phase` so collection windows stay segmentable in Data Explorer. |
| `gamedata.updatedUtc` | string | `""` | ISO-8601 UTC publish stamp of the current game values. Drives the one-shot update-notice modal (`GameUpdateNotice.ShouldShow` vs `SaveData.lastSeenGameDataUtc`); blank ⇒ never shown. Bump it to announce a balance change to everyone on next launch. |
| `gamedata.version` | int | `0` | Monotonic, human-facing version label. Low-cardinality dimension on the `game_update_notice` analytics event (rollout reach). |
| `gamedata.noticeTitle` | string | `"Game Updated"` | Title shown on the update-notice modal. |
| `gamedata.noticeMessage` | string | (generic) | Body text shown on the update-notice modal. |
| `whatsnew.version` | string | "" | Build version the what's-new notes are for (#502). Written by CI with `whatsnew.notes`. |
| `whatsnew.notes` | string | "" | Player-facing release notes (#502), from `docs/whats-new.md`. Shown once per text (`SaveData.lastSeenWhatsNewHash`) on builds >= `whatsnew.version`, never to new players (`WhatsNew.Decide`, `WhatsNewTests`). They share the update-notice card (left-aligned, scrolls); when `gamedata.updatedUtc` also changed, the balance message is appended. Blank = no notice. |
| `broadcast.id` | string | "" | Dev broadcast (#661): UTC timestamp id (`20261130T1000Z`) written by `.github/workflows/dev-broadcast.yml` to the development environment only. Shown once when the id sorts after `SaveData.lastSeenBroadcastId` (set on dismiss), new players included (`Broadcast.ShouldShow`, `BroadcastTests`). Queued after What's new / the data notice (`NoticeQueue`). Runbook: `docs/runbooks/dev-broadcast.md`. |
| `broadcast.title` | string | "" | Broadcast card title; blank = "Message from the developer". |
| `broadcast.message` | string | "" | Broadcast body; blank = no broadcast. |
| `broadcast.untilUtc` | string | "" | Optional ISO-8601 UTC expiry; blank or unparseable = never expires. |
| `broadcast.minVersion` | string | "" | Optional minimum app version; older builds skip the message. |
| `wipe.atUtc` | string | "" | Scheduled reset of internal testers, ISO-8601 UTC (`TesterWipe`, written by `dev-wipe.yml`, development only). A dev build replaces any save created before it once it passes. Blank = none. Runbook: `docs/runbooks/dev-broadcast.md`. |
| `gamedata.overrides` | string | `"{}"` | JSON blob of curated **scalar** overrides applied onto the baked SOs at boot (`GameDataOverrides`). Covers `config` (GameConfigSO), `items` (ItemSO sell values), `research` (ResearchSO costs/durations). Empty ⇒ baked baseline. Takes effect next cold start. See "Game-data overrides" below. |
| `gamedata.pack` | string | `""` | Pointer to the live-ops data packs: the CCD bucket and one entry (`base`, `version`, `path`, `sha256`) per build data hash. See "Data packs" below. Blank ⇒ every build runs its own numbers. |
| `gamedata.pack.enabled` | bool | `true` | Off switch for data packs: off ⇒ built-in numbers from the next launch, pointer untouched. |
| `gamedata.noticePack` | string | `""` | sha256 of the pack the update card announces, written by Publish Game Data with `announce` (#766). The card shows only once that pack is running (`GameUpdateNotice.PackReady`). Blank ⇒ the card shows at once (an overrides change). |
| `links.feedbackEmail` | string | `"support@clemteksoftworks.com"` | Recipient of Settings > Support > **Send Feedback** (`mailto:` prefilled with version, player id, device; built by `HUDSettingsSubController.BuildFeedbackMailto`). Read at tap time. |
| `links.privacyPolicyUrl` | string | `"https://clemteksoftworks.com/privacy/"` | Opened by Settings > Support > **Privacy Policy**. Source is the `clemteksoftworks-site` repo (`privacy/index.html`, Cloudflare Pages); the old GitHub Pages `docs/privacy-policy.html` now redirects there. Read at tap time. |
| `links.discordUrl` | string | `"https://discord.gg/aVt8Z9ntkC"` | Community invite (#533), the server's permanent invite. Settings > Support > **Join our Discord** shows only when this is an https `discord.gg/...` or `discord.com/invite/...` link (`HUDSettingsSubController.IsDiscordInvite`); blank or anything else hides it. Checked each time Settings opens. |
| `links.bugReportUrl` | string | `"https://discord.gg/aVt8Z9ntkC"` | QA builds only (`FeatureFlags.IsQaBuild`): where Settings > **Report a bug** opens when the tester page can't be reached (`HUDSettingsSubController.ReportBugInForum`, f6). It copies the build details to the clipboard first. Defaults to the Discord invite; point it at the testers' bug forum in the qa environment. Read at tap time. |
| `links.testerLinkUrl` | string | `"https://clemteksoftworks.com/api/tester/link"` | Test builds (`FeatureFlags.IsTestBuild`): the studio site endpoint that hands out the player's tester page link (`TesterPage`, site `src/tester.js`). Settings > **Tester page** opens the page at its checklist, and **Report a bug** (QA) at its bug form; the page also has the idea form and the day-3 / day-14 surveys, stored on the site's Feedback tab. Blank or not https hides the button and Report a bug goes to `links.bugReportUrl`. Read at tap time. |
| `update.enabled` | bool | `false` | Master switch for the boot-time update prompt. See "App update prompt" below. Default off: a fetch failure never prompts. |
| `update.latest.android` / `update.latest.ios` | string | `""` | Newest published build version (semver, matches `Application.version`). An older build shows "Update" / "Later". Written by CI in **development** after each Play internal / TestFlight upload; in **production** by the Prod Publish Version workflow when a release goes live. Blank: no prompt. |
| `update.minimum.android` / `update.minimum.ios` | string | `""` | Oldest supported version. A build below it gets a blocking prompt (no "Later"). Set by hand for breaking save/economy changes. Blank: never forced. |
| `update.url.android` / `update.url.ios` | string | `""` | Link the Update button opens. Blank falls back to the Play listing (Android, dev and prod; opted-in internal testers get the test build there), `itms-beta://` (iOS dev, opens TestFlight), or no button (iOS prod: set the App Store link in production before launch). |
| `update.message` | string | (generic) | Body text of the update prompt. |

## Game-data overrides

`gamedata.overrides` is a curated, **scalar-only** override layer over the baked `game_data.json` baseline (the full dataset still ships in the build and is the offline fallback). It lets you re-tune select numbers **without a store release**.

- **Schema** (arrays of entries — `JsonUtility` can't deserialize id-keyed maps):
  ```json
  { "config":   [ { "field": "prestigeBaseValue", "value": 600 } ],
    "items":    [ { "id": "iron", "field": "baseSellValue", "value": 2 } ],
    "research": [ { "id": "automation_i", "field": "durationSeconds", "value": 300 } ] }
  ```
- **Allow-list:** only fields in the `Set*Field` switches of `GameDataOverrides.cs` are honored (ids/refs/arrays are never overridable, so the importer's cross-references stay intact). Unknown field/id ⇒ ignored. See `Assets/Data/overrides.sample.json` for the documented field set.
- **Applied at boot** in-place onto the shared loaded SOs by their owners (`GameBootstrap` → GameConfig, `ItemDatabase`, `ResearchService`), so every consumer sees the override with no per-consumer change.
- **Timing:** fetched/cached via this same Feature Flag service (remote > cache > default), so a freshly-published blob takes effect on the **next cold start** — pair it with a `gamedata.updatedUtc` bump to notify players.
- **Publishing (#210):** don't edit the keys by hand. `live-ops/gamedata.json` (version, notice text, overrides) is the source. The `publish-gamedata.yml` workflow validates it on PRs (`scripts/gamedata_publish.py`: fields from the `Set*Field` switches, ids from `game_data.json`, finite non-negative numbers; tests in `scripts/test_gamedata_publish.py`). On manual dispatch it writes all `gamedata.*` keys in one PUT: development by default, production only with `confirm=production`; `announce` stamps `gamedata.updatedUtc`. See `live-ops/README.md`. `set-remote-config.ps1` keeps a key's dashboard type, so `gamedata.version` stays an int.
- **Anything else** (recipes, buildings, fields, worlds, the megastructure, or a re-tune of many numbers) goes in a data pack.

## Data packs (#765)

Large re-tunes ship as a pack: the `game_data.json` numbers that differ from one build's data. Full design: `docs/design/live-ops-game-data.md`, section 3.

- **Code:** `GameDataPackService` (find, download, check, save, apply), `GameDataPackValues` (one explicit setter per path in `live-ops/pack_fields.json`), `GameDataHash`, and `Resources/GameDataIndex.asset` (this build's data hash, written by the importer).
- **When:** on the loading screen (`LaunchGate`), before GameScene loads, so it applies on the same launch. A new install gets it after sign-in (`SaveManager.ReconcileWithCloud`). Never after the save is applied.
- **Order:** built-in numbers, then the pack, then `gamedata.overrides`.
- **Failure** (offline, slow, bad checksum, another build's pack, one bad value): the last good pack for this build, else the built-in numbers.
- **A new tunable number** needs a path in `pack_fields.json` and a setter in `GameDataPackValues`; `GameDataPackTests` fails until both agree with the importer.
- **Code that copies a balance number into a cache** must be refreshed in `GameDataPackService.AfterChange`, or a new install's first session keeps the old value.
- **Publishing** (#766): the Publish Game Data workflow uploads a pack to CCD and writes the pointer (`pack` input), rolls back (`rollback_to`), or uploads for an A/B Game Override (`upload_only`). Steps: `../runbooks/live-ops-data.md`; details: `live-ops/README.md`, "Publishing a pack". The pointer entries also carry `ref` (the release the pack was made against), which the game ignores and the workflow uses to drop builds below `update.minimum.*`.

## Maintenance mode

When `maintenance.enabled` is true the title screen shows a maintenance panel (message +
"Estimated back: <local time>" + Retry) **instead of loading GameScene**.

- **Splash gate** (`MaintenanceGate.IsUnderMaintenanceAsync`, called from `LaunchGate` on the title screen): runs a
  time-boxed UGS init + flag fetch before GameScene loads. Checked on every load that comes from the splash.
- **Mid-session** (`MaintenanceWatcher`, self-bootstrapped): polls every `maintenance.pollSeconds` (5 min) while
  in GameScene, and immediately when the app returns from the background (at most one check per 10 s;
  `MaintenancePollSchedule`, #224). A window scheduled with `maintenance.startsUtc` is armed from the
  fetched flags and trips at its start on the server clock (`ServerClock`, device clock fallback). Only an armed
  schedule trips without a fetch, so a player who got in through fail-open with stale cached flags is not bounced. If
  maintenance is active it flushes the save (`SaveManager.SaveLocal` + `SaveToCloud`) and returns to the
  splash, which goes straight to the title screen and its maintenance panel.
- **Fail-open:** any fetch failure/timeout ⇒ NOT in maintenance (offline players are never locked out).
- **Account-link-safe, one sign-in per launch (#209):** the gate only restores an existing cached session and
  never creates a player. A brand-new install (no session token) skips the check. GameScene's normal Google/anon
  sign-in then does the first fetch, and `MaintenanceWatcher` acts on any new successful fetch
  (`FeatureFlagService.FetchCount`) straight away, so a new player who arrives during maintenance is sent back to
  the splash right after signing in. Cached values alone never trip the watcher. Env name is shared via
  `UgsEnvironment.Name`.
- Time formatting is the pure, unit-tested `MaintenanceGate.FormatEstimatedReturn`; the active/scheduled decision
  and poll clamp are `MaintenancePollSchedule.IsActive` / `IsScheduledAhead` / `ClampPollSeconds` (`MaintenancePollScheduleTests`).
- **Always a new campaign:** each maintenance window (scheduled or emergency) is a **newly created** Remote Config
  Game Override (campaign). Never edit and re-enable an existing one, even a finished one with the same keys. Found
  in the #224 device tests (2026-11-26). After the window, disable the override and leave it; the next window gets
  a new one.
- **Planned window:** set `maintenance.startsUtc` at least one poll interval (5 min) ahead, then `maintenance.enabled`
  on. Foreground players leave at the start, give or take a second. Backgrounded apps check when resumed. **Emergency:**
  `maintenance.enabled` on with a blank start reaches players within one poll (5 min worst case, sooner if
  `maintenance.pollSeconds` was lowered beforehand). Each trip logs its reason and lag behind the scheduled start
  (`[Maintenance] Active mid-session (...)`), for the on-device latency measurement. A push channel (Cloud
  Code project messages) is not built: the schedule covers planned windows without extra traffic.

## App update prompt

On boot, an out-of-date build pauses on the title screen and offers a link to update.

- **Decision** (`AppUpdateCheck.Decide`, pure, `AppUpdateCheckTests`): disabled or unparseable current version: none; current < `update.minimum.*`: **Required** (Update only); current < `update.latest.*`: **Optional** (Update / Later). Versions compare numerically via `System.Version` (`0.5.9 < 0.5.52`, missing parts = 0, `-suffix` ignored). The platform's keys are picked with `#if UNITY_IOS` (the Editor follows the active build target).
- **Where:** `LaunchGate.ShowUpdate`, after the maintenance gate answers (and after a maintenance Retry succeeds). It uses the flags the gate just fetched, or the cached ones if the gate timed out. UI: `update-panel` in `LoadingScreen.uxml` (shares the `.gate-panel` classes with the maintenance panel). Update calls `Application.OpenURL` and stays on the panel; Later loads GameScene.
- **CI writer:** `scripts/set-remote-config.ps1 -EnvironmentId <id> -Key <key> -Value <value>` (Remote Config Admin API, service-account Basic auth; GETs the environment's settings config, changes one key, PUTs the whole array back; `-DryRun` available). Called after the upload in `release-internal.yml` (`update.latest.android`) and `release-ios.yml` (`update.latest.ios`), both in **development**. The step is skipped while the secrets are missing and never fails the release (`continue-on-error`). `prod-release.yml` only puts the bundle on a testing track (you promote it in Play Console), so production's `update.latest.*` / `update.minimum.*` are written by the manual **Prod Publish Version** workflow (`prod-publish-version.yml`, #416) once the store release is live; it waits for approval on the `production` GitHub environment.
- **What's new (#502):** `release-internal.yml` (upload job) runs `scripts/whats_new.py <version> <json>`. That strips HTML comments from `docs/whats-new.md`, caps it at 1,200 chars and skips when blank. Then `set-remote-config.ps1 -JsonFile` writes `whatsnew.notes` + `whatsnew.version` in **one PUT** (so a player on an older build never sees newer notes with an older version). Rewrite `docs/whats-new.md` in each integration -> release PR. A hotfix that leaves it unchanged republishes the same text, which nobody sees twice. Use `- ` bullets: the game font has no bullet glyph.
- **Secrets:** `UGS_PROJECT_SERVICE_KEY_ID` / `UGS_PROJECT_SERVICE_KEY_SECRET` (the UGS service account `ci-project`, project role Remote Config Admin, since Remote Config has no environment roles; see `docs/runbooks/secrets.md`; the workflows map them onto the script's generic `UGS_SERVICE_KEY_ID` / `UGS_SERVICE_SECRET`, so another account can reuse the script), `UGS_PROJECT_ID`, `UGS_ENV_ID_DEVELOPMENT`, `UGS_ENV_ID_PRODUCTION` (on the `production` GitHub environment; used by Prod Publish Version and Publish Game Data).

## Adding a flag

1. Add a key constant, default constant, accessor, and an `All[]` entry in `FeatureFlags.cs`.
2. Wire the gate (service early-return after `base.Awake()`, and/or hide the HUD nav button in
   `HUDController.ApplyFeatureFlagGates`).
3. Create the key in the Unity Remote Config dashboard **for each environment** (development + production).
4. Update the table above.

For non-boolean remote **tuning** (not just on/off), use `GetFloat`/`GetInt`/`GetString` against the
relevant compile-time default (e.g. a `GameConfigSO` value) as the fallback.

## Future flags (documented, not built)

Candidates surfaced by the codebase audit — add when the feature lands:

- `events.enabled` / seasonal content — extends `DailyEventService`.
- `megastructure.enabled`, `multisite.enabled`, `achievements.enabled` — kill-switches for shipped systems.
- Tournament expansion behind sub-flags: friend leaderboards, spectating.
- **Tuning** (use `GetFloat`/`GetInt`): `idle.collectionRate`, `idle.capSeconds`, `prestige.base`, IAP tier
  values — would read remote overrides against `GameConfigSO` / `PremiumShopCalculator` defaults.

## Out of scope (this feature)
- Same-session live flag application (`OnFlagsChanged`).
- Remote tuning of economy scalars (only on/off kill-switches shipped).
- Audience/Game Override targeting beyond the environment split.
- A dedicated `staging` environment.
