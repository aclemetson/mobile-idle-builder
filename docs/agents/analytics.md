# Analytics / Telemetry

Player-data collection for **economy balancing** — how currency rates scale, how net worth grows per
run, when/how often players prestige, how big builds get, where progression stalls. Backed by **UGS
Analytics** (`com.unity.services.analytics`), the same ecosystem as Auth / Cloud Save / Remote Config.

> Verified against: `feature/player-telemetry-analytics`, 2026-06-23; beta events (#567) 2026-11-26; player consent + EndUserConsent (f2, #536) 2026-12-01; `managers_refunded` (C1) 2026-12-08; studio events (live balance loop step 2) 2026-12-12.

## How it works

- **Package:** `com.unity.services.analytics` 6.3.0 (depends on `services.core` 1.16.0, already present).
  Guarded by the `ANALYTICS` versionDefine in `MobileIdleBuilder.asmdef` (same pattern as `REMOTE_CONFIG`),
  so the project still compiles if the package is absent — the sink just no-ops.
- **Sink abstraction:** `IAnalyticsSink` (interface) → `UnityAnalyticsSink` (live: `StartCollection` /
  `StopCollection` grant or deny the `AnalyticsIntent` of Unity's consent signal through `UnityConsentBridge`
  (`EndUserConsent.SetConsentState`), `RecordEvent(CustomEvent)`). The old `StartDataCollection` is obsolete on
  Unity 6.2+ and throws once the consent signal is in use, so never call it (#536). Tests inject a recording
  mock. A second sink could be added later without touching any gameplay tap (mirrors `ICloudSaveService`).
- **Player consent (f2, #536):** collection needs **both** the `analytics.enabled` flag **and** the player's
  answer to the first-launch privacy card (`PrivacyConsent.Analytics`; `TelemetryService.DecideStart`). The card
  (`PrivacyConsentPrompt`, LoadingScreen.uxml) is shown to everyone once, before GameScene loads; Settings >
  Privacy changes it, and `TelemetryService.OnConsentChanged` stops collection at once (or starts it, once UGS is
  ready). The choice lives in PlayerPrefs (`privacy.consent.*`), per device. `UnityConsentBridge` sets an explicit
  analytics **Denied** at every launch (BeforeSceneLoad), because Unity treats no signal as granted and the SDK
  starts on any Granted it reads at UGS init; only `StartIfEnabled` grants it. `PrivacyConsent.CurrentVersion`
  bump = ask everyone again. Ads side: `AdConsent.ApplyToAdNetworks` (LevelPlay GDPR per network + CCPA), see
  `docs/runbooks/levelplay-ads-setup.md`.
- **Service:** `TelemetryService` — self-bootstrapping singleton (`[RuntimeInitializeOnLoadMethod]`, no scene
  placement, persists across scenes), never throws. Started from `SaveManager.InitialCloudReconcile` *after*
  reconcile so UGS auth + Remote Config flags are ready and `playerId` is synced. Runs on **every** exit path
  (including when the cloud-save kill-switch is off — analytics is independent of cloud save).
- **Gating / phasing:** collection is **off by default**, gated by the `analytics.enabled` flag. Every event
  is stamped with `player_id` and `collection_phase` (`analytics.phase` flag) so collection windows stay
  segmentable. Flags are fetched once per launch ⇒ a toggle takes effect on the **next app start** (right
  granularity for phase boundaries). See `feature-flags.md`.
- **The startup window (`_startDecided`):** UGS auth + the Remote Config fetch take **seconds** (~3.5s on a
  real device), and gameplay is already running in that time — an **offline research completion resolves in
  `ResearchService.Start()` on the first frame**. So `TelemetryService` has *three* states, not two:
  collecting, disabled, and **not-yet-decided**. Events recorded before the flag resolves are **buffered**
  (bounded at 64), then **drained** into the sink once collection starts, or **discarded unsent** if analytics
  turns out to be disabled — buffering never leaks data for a player who isn't being collected from. Stamps are
  applied at *drain* time in `Emit`, because a buffered event's player id and phase don't exist yet when it is
  recorded. Treating "not decided" as "disabled" is what made every offline research completion invisible.
- **Free tier:** UGS Analytics is free to 50k MAU with 13-month raw retention; dashboard/Data-Explorer CSV
  export is free. (Automated Snowflake "Data Access" raw streaming is the paid add-on — not used.)

### Key files
- `Assets/Scripts/Analytics/IAnalyticsSink.cs` — backend abstraction. Calls return `bool` (accepted or not) and
  `Describe()` reports backend state; implementations must not throw, but must not hide failure either.
- `Assets/Scripts/Analytics/UnityAnalyticsSink.cs` — live UGS sink (`#if ANALYTICS`).
- `Assets/Scripts/Analytics/StudioSink.cs` — our own event store (#864); see "Our own store" below.
- `Assets/Scripts/Analytics/TelemetryService.cs` — singleton: `StartIfEnabled`, `Record*` (all funnelled through
  `Emit`, which counts accepted/refused), snapshot loop, lifecycle flush.
- `Assets/Scripts/Analytics/TelemetryService.Studio.cs` — sessions, the studio events below, the extra snapshot fields, and
  `TelemetryEvents` (which events exist and which are studio only).
- Flags: `analytics.enabled` / `analytics.phase` / `analytics.studio.enabled` / `analytics.studio.url` in `FeatureFlags.cs`.
- Taps: `SaveManager.InitialCloudReconcile` (start), `AchievementService.Notify{BuildingPlaced,
  ResearchCompleted,TierReached}`, `PrestigeSystem.OnUpdate` (rich pre-reset event), `MegastructureService.Deduct`;
  beta events (#567): `TutorialOverlayController`, `AdService`, `IAPService`, `TournamentService`, `HUDSettingsSubController`.
- Consent: `Assets/Scripts/Privacy/PrivacyConsent.cs` (the stored choice), `Privacy/UnityConsentBridge.cs`
  (EndUserConsent), `UI/PrivacyConsentPrompt.cs` (first-launch card), Settings toggles in `HUDSettingsSubController`.
- Tests: `Assets/Scripts/Tests/TelemetryServiceTests.cs`, `PrivacyConsentTests.cs`, `PrivacyConsentPromptTests.cs`.
- Dashboard + data dictionary: `docs/analytics/`. Pacing report (#767): `docs/analytics/pacing.sql` (SQL Data Explorer
  export) + `scripts/pacing_report.py` -> `local/analytics/pacing-report.html`; see `docs/analytics/README.md`.

## Events (v1)

Custom events must also be registered as schemas in the UGS dashboard (snake_case). Every event additionally
carries `player_id` + `collection_phase`.

Types below are the UGS schema types to register (`Int` covers C# `int` and `long`; `Float` covers `float`).
**The schema must match these names and types exactly** — the dashboard rejects an event whose name is not
registered, and marks it *invalid* when a param's type disagrees. Both failures look identical from inside the
game: the SDK reports success and nothing appears in the dashboard.

Every event also carries `player_id` (String) + `collection_phase` (String).

**Run clock (#767):** `run_count` on `research_completed`, `tier_reached`, `wall_reached` and `world_unlocked` is the
1-based run number, the same value `prestige_completed` sends when that run ends, so events join to their run.
`playtime_run_sec` is `RunPlaytime.Seconds`: lifetime `SaveData.playtimeSec` minus `CurrentRunData.playtimeStartSec`,
which `PrestigeRunReset.ResetRun` stamps at each prestige. The first run counts from 0; a run that began before the
stamp existed falls back to this session's run time until its next prestige.

| Event | Params (type) | Tap |
|---|---|---|
| `prestige_completed` | run_count (Int), networth_before (Float), prestige_currency_earned (Int), playtime_run_sec (Int), building_count (Int), highest_tier (Int) | `PrestigeSystem.OnUpdate` (values captured pre-reset). `playtime_run_sec` is the run's foreground play time across sessions (`RunPlaytime`, #767; before #767 it was this session only) |
| `building_placed` | building_id (String), building_count_after (Int) | `AchievementService.NotifyBuildingPlaced` |
| `research_completed` | research_id (String), entropy_spent_total (Int), run_count (Int), playtime_run_sec (Int) | `AchievementService.NotifyResearchCompleted` |
| `tier_reached` | tier (Int), run_count (Int), playtime_run_sec (Int) | `AchievementService.NotifyTierReached`, driven by `TierProgress.NotifyItemProduced` from both production paths (manual craft + automated recipe output) |
| `wall_reached` | research_id (String, the wall's research), networth (Float), run_count (Int), playtime_run_sec (Int) | `ResearchService.CompleteResearch` via `WallGate.ReachedBy` (#767): the completed research was the last prerequisite of a wall whose prestige shop levels are still missing, in an open world. Not sent when the levels are owned (the player walks through). Time at the wall = the next `prestige_completed` with the same `run_count` minus this event's time |
| `world_unlocked` | world_id (String), playtime_total_sec (Int, lifetime), run_count (Int), playtime_run_sec (Int) | `WorldService.UnlockWorld` (#767) |
| `megastructure_stage` | stage (Int) | `MegastructureService.Settle` on stage completion (from `Deduct`, and from `CompleteStageFromCrew` in the crew world) |
| `broadcast_shown` | broadcast_id (String) | `HudChromeSubController.MaybeShowBroadcast` when a dev broadcast (#661) is queued for display (`broadcast.id` newer than `SaveData.lastSeenBroadcastId`) |
| `managers_refunded` | refund_amount (Int) | `HudChromeSubController.MaybeShowManagerRefund`, when the player dismisses the one-time "Managers have retired" card (C1). Once per save: the amount is cleared on dismiss |
| `game_update_notice` | data_version (Int) | `HudChromeSubController.MaybeShowGameUpdateNotice` when the update modal is shown (newer `gamedata.updatedUtc` than the saved marker) |
| `player_snapshot` | networth (Float), base_currency (Int), entropy_per_sec (Float), prestige_currency (Int), paid_currency (Int), prestige_count (Int), building_count (Int), highest_tier (Int), megastructure_stage (Int), research_unlocked_count (Int), playtime_total_sec (Int), field_collections (Int), field_cooldown_sec (Float), power_nodes_total (Int), power_nodes_linked (Int), dev_console_used (Boolean) | snapshot loop (1, 3, 5 and 10 min after collection starts, then every 5; `WaitForSecondsRealtime`, so dialogue pauses don't stall it) + 10 s after each prestige, once the new run is saved. Our own store gets more fields, see "Studio events" |
| `notification_permission` | source (String: `startup_prompt`, `startup_prompt_declined`, `startup_prompt_never`, `settings`; on-time reminders card: `exact_after_opt_in`, `exact_startup`, `exact_dev`, each with a `_declined` variant), granted (Boolean) | `NotificationService.RequestRoutine` after the OS answers; the opt-in card's "Not now" sends `startup_prompt_declined` / false (`startup_prompt_never` when "Don't ask again" is ticked). The on-time card sends `exact_*` / true when "Open settings" is tapped (the OS page's answer is not reported) |
| `notification_preference` | enabled (Boolean) | `NotificationService.SetEnabledFromSettings` when the Settings toggle changes. Push campaign audiences exclude players whose latest value is false |
| `notification_opened_local` | notification_kind (String, `NotificationKind` name) | `NotificationService.ReportLaunchNotification` when the app opens from a tapped local notification |
| `dev_console_used` | command (String) | `DevConsoleController.SubmitCommand` on a successful command; once per session (command name only, no args) |
| `tutorial_step` | step_id (String), step_index (Int), playtime_total_sec (Int) | `TutorialOverlayController.ReportStep`: each step entered (ECS advance or a UI-event advance), plus `complete` (step_index = step count) when a flow finishes; not on a prestige end. World flows prefix the id with the world id (`world_chemistry/...`, `world_biology/...`, `world_engineering/...`). A reload re-entering a step does not re-send it, except step 0. `playtime_total_sec` is **lifetime** foreground play time (`SaveData.playtimeSec`), unlike the session-relative `playtime_*` params elsewhere (#567) |
| `ad_reward` | placement (String, `AdPlacement` name), granted (Boolean), ad_free (Boolean) | `AdService.ShowInternal` when the ad finishes: `granted` false when skipped or nothing to collect. Ad-Free owners (no ad played) send `ad_free` true. Blocked attempts (cap, cooldown, no fill) send nothing |
| `iap_purchase` | product_id (String), price (Float), currency (String, ISO) | `IAPService.OnPurchasePending` (IAP v5) for a known product once it is granted (or sent to the server), store's localized price; `IAPService.CompleteSimulated` for a simulated purchase (`iap.mode`, dev and QA builds only: USD, no money moved; filter by environment). The store can re-deliver a purchase (iOS restore, an Android pending purchase finishing on a later launch), so treat it as "purchase processed" and dedupe by player + product for ad_free |
| `pve_league` | action (String: `joined` / `finished`), league_tier (Int, position in `game_config.pve.leagues`, 0 = first, -1 unknown), rank (Int, 0 for joined) | `TournamentService.JoinAsync` (joined) and `ClaimAsync` when the week's reward is applied (finished, final rank). A player who never claims sends no `finished` |
| `feedback_opened` | source (String: `settings_email`, `settings_discord`, `settings_bug_report`; `telemetry_test` = the Settings > Telemetry test button, our store only) | `HUDSettingsSubController.OnSendFeedback` / `OnDiscord` / `OnReportBug` after the link opens |
| `code_redeemed` | result (String: `Ok`, `AlreadyUsed`, `Expired`, `UsedUp`, `Invalid`, `SignInRequired`, `RateLimited`, `RewardClaimed`, `Network`), code_id (String, empty unless Ok/AlreadyUsed), reward_crystals (Int), cosmetics (String, comma-joined ids) | `RedeemCodeService.RedeemAsync` after every server answer (#569); a malformed code never leaves the device and is not sent |
| `season_opened` | season_id (String), season_day (Int, 0 when the season isn't running), season_week (Int, 0 likewise), season_tier (Int), season_points (Int), season_claimable (Int) | `SeasonPanelSubController.Open` (#642), each time the Season panel opens. Our own store also gets `item_rate` (Float, items a second every world's idle snapshot delivers to a sink at 100%, what the season's off-screen counting uses; not sent to Unity) |
| `season_task_done` | season_id (String), task_id (String, without the daily `d:` prefix), task_kind (String: `daily` / `week` / `season`), stage (Int, 1-based), points (Int, this stage), season_day (Int), season_points (Int, total after) | `SeasonService.OnTriggered` for each stage a counted trigger completes |
| `season_tier_claimed` | season_id (String), season_tier (Int), reward_crystals (Int), reward_entropy (Float, entropy paid at claim time), reward_prestige (Int, ✦), season_day (Int) | `SeasonService.Claim` (Claim and Claim All) |
| `season_daily_done` | season_id (String), season_day (Int, the closed day), dailies_done (Int), dailies_total (Int, the definition's dailyCount) | `SeasonService.Roll` (`SeasonRules.Roll`) the first time the game runs after a UTC day the player played inside the season (a 15 s check, plus every count and panel open). A day never closes for a player who doesn't come back |
| `season_ended` | season_id (String), season_tier (Int, reached), season_points (Int), tiers_claimed (Int) | `SeasonService.Roll`, once per season (`SeasonSaveData.endReported`) for a player with points or claims: the first time the game sees the end pass, or a new season id replaces an unreported one. Only while `season.enabled` is on |

## Our own store (StudioSink, #864)

Every event, Unity's and the studio-only ones, also goes to `POST https://clemteksoftworks.com/api/telemetry`
(`src/telemetry.js` in the `clemteksoftworks-site` repo), which keeps it in Cloudflare D1 (`telemetry_batches`).

- **Switches:** `analytics.enabled` + the player's consent (as for Unity) **and** `analytics.studio.enabled`
  (default off, per environment). `TelemetryService.StartStudio` creates the sink when collection starts;
  withdrawing consent throws away what was still queued and takes nothing new.
- **Queue:** events wait in `telemetry_queue.jsonl` in the save folder (at most 3,000; oldest dropped first) and go
  in batches of up to 200: every 5 minutes, at 100 queued, and when the app loses focus or pauses. A failed batch
  is retried after 60 s, doubling to 30 min; it keeps its id (a hash of its event ids), so the site stores it once
  even if the first try arrived. A 400/413 answer drops the batch rather than block the queue.
- **Who sent it:** the player's UGS access token as `Authorization: Bearer`. The site checks Unity's signature
  (keys at `player-auth.services.api.unity.com/.well-known/jwks.json`), this project (`aud upid:`), and takes the
  player id (`sub`) and environment (`aud envName:`) from the token; the body never carries a player id.
  No token yet (not signed in) = the batch waits.
- **Batch header:** `batch`, `app` (app version), `platform` (android / ios / editor / other), `pack`
  (`GameDataPackService.ActiveVersion`). Session id and phase are on each event.
- **Site checks:** event names against an allow-list (a copy of `TelemetryEvents.All`;
  `StudioSinkTests.TheSiteKnowsEveryEventTheGameSends` fails when they drift: update both), parameter names
  `[a-z0-9_]`, strings cut at 200 chars, 256 KB and 500 events per batch, 30 batches a minute per player.
- **Storage:** one row per batch, events gzip-compressed (`events` BLOB); 180 days, then the daily clean-up deletes it.
- **Pacing review (#768):** the pacing events of each batch (`prestige_completed`, `research_completed`,
  `research_started`, `wall_reached`, `world_unlocked`, `building_placed`, `tutorial_step`, `dev_console_used`, only
  the fields the review reads) also go to `pacing_events` as plain JSON, deleted with the rest. The weekly review on
  the admin site's Pacing tab reads them (`docs/runbooks/live-ops-data.md`, "Weekly review"). Renaming one of those
  params or events breaks the review: update `PACING_PARAMS` / `PACING_EVENTS` in the site's `src/telemetry.js` too.
- **Deleting:** in-game account deletion calls `DELETE /api/telemetry` (`StudioSink.DeleteRemoteAsync`, after
  `DeleteMyData`), and `SaveWipe` deletes the local queue. A 404 counts as nothing stored.
- `analytics status` adds a "Studio store:" line (queued, sent, failed tries, dropped, last answer).

## Studio events (our own store only)

Unity rejects an event or a field whose schema wasn't registered by hand, so these go **only** to the studio sink,
never to `UnityAnalyticsSink`. They also show in `analytics log` in the dev console. Same flag and consent rules as
everything else. The studio
copy of every event also carries `session_id`. To add one: a constant in `TelemetryEvents` + `StudioOnly`, a `Record*`
method in `TelemetryService.Studio.cs`, a row here. A new field on an existing Unity event goes in `Emit`'s extras.

"run" = also carries `run_count` + `playtime_run_sec`.

| Event | Params | When |
|---|---|---|
| `session_start` | new_install, seconds_away, device, os, memory_mb, language, playtime_total_sec (lifetime), run_count | Launch, or return after 30 min or more away |
| `session_end` | reason (`pause` / `quit`), length_sec, last_tutorial_step, fps_avg, fps_low (worst 5 s), playtime_total_sec (lifetime); perf (p6, 2026-12-21): fps_low_buildings + fps_low_world (factory size and world in that worst window, -1 / "" without a full window), buildings_max, heap_peak_mb (managed heap), low_memory (Application.lowMemory count), thermal_max (0 normal, 1 warm, 2 hot, 3 very hot, -1 unknown; `DevicePerf`, iOS via Plugins/iOS/Thermal.mm, Android PowerManager API 29+), battery_start, battery_end (percent, -1 unknown), on_charger (any sample on a charger: ignore the drain) | **Every** time the app goes to the background, with the running total, because a phone may kill it there. Keep the last one per `session_id` |
| `game_loaded` | load_sec (process start to save applied), buildings, world_id | Once per launch, when the factory is on screen; a return from the background is not a load |
| `offline_return` (run) | seconds_away, seconds_paid, cap_sec, entropy_earned, money_earned, items_earned, resumed | Income for time away was paid. Nothing is sent when the factory had no production line; `session_start.seconds_away` still shows the absence. Doubled = an `ad_reward` with placement `DoubleOffline` right after |
| `shop_upgrade_bought` (run) | upgrade_id, level, cost, balance_after | Prestige shop upgrade |
| `crystals_changed` | amount (+ in, - out), source, item, balance_after | Every Crystal in or out. A dev-console grant has item `dev_console` |
| `recipe_set` (run) | building_id, recipe_id, auto | Player picks a recipe; `auto` = the only recipe was set for them |
| `building_upgraded` (run) | building_id, kind (speed, stack, storage, input), level, cost | |
| `field_bought` (run) | field_id, count, cost | |
| `research_started` (run) | research_id, cost, balance_before, paid_money, duration_sec, affordable_sec, lab_free_sec | `affordable_sec` = how long they could already pay; `lab_free_sec` = how long a lab stood empty. Both count from this launch |
| `daily_claimed` | day, crystals, entropy, prestige_currency | |
| `achievement_claimed` | achievement_id, category, crystals, prestige_currency | |
| `cyclotron_result` (run) | energy, kicks, perfects, multiplier, crystals | Cyclotron game finished |
| `world_task_stage` (run) | stage_id, completed, total, world_id | Delivery stage finished |
| `shop_opened` | tab, source (`hud` / `tab`), balance | Shop opened or tab changed |

Extra `player_snapshot` fields for our store: `playtime_lifetime_sec`, `run_count`, `playtime_run_sec`, `active_world`,
`buildings_running` / `_blocked` (output full) / `_starved` (inputs missing) / `_unpowered` / `_no_recipe`,
`surplus_share` (share of income from auto-sold overflow), `next_research_id`, `next_research_cost`, `research_running`.
Buildings that craft nothing (generators, relays, storage, springs), switched-off buildings and construction sites are not counted.

### Dev console in alpha builds (#169)

Alpha builds are `BuildAndroidDevelopment`, so the dev console ships to testers and can skew balancing
data. A successful console command sets the sticky `SaveData.devConsoleUsed` flag and emits `dev_console_used`.
**To clean a dataset, drop every `player_id` that has a `dev_console_used` event or a `player_snapshot` with
`dev_console_used = true`.** The flag lives only on the snapshot, not on every event. A new param on every event
would need every dashboard schema updated, or UGS would mark all events invalid.

### Offline / deferred completions

Timed things resolve **at load**, not while the player watches. Research is the one that matters today: the
timer ticks offline (`activeResearchCompleteUtc`) and `ResearchService.Start()` → `ProcessActiveTimer()` →
`CompleteResearch()` completes it on the first frame of the *next* launch, which is inside the startup window
above. It reaches the dashboard via the pre-start buffer, not the live path.

The other taps are safe by construction, and it's worth knowing *why* rather than re-deriving it: `ECSLoadBridge`
waits for `SaveManager.CloudReconcileDone` before `ApplyLoadedSave()`, and `StartIfEnabled()` runs immediately
after that flag is set — so production (`tier_reached`), placement, prestige, megastructure and snapshots all
happen after collection is live. The one exception is `game_update_notice`: `ECSLoadBridge` gives up waiting
after a **5s timeout**, so on a slow network it can fire before telemetry starts. The buffer covers that too.

**When adding a tap, ask where it fires.** Anything reachable from a `Start()`/`Awake()`, an offline-progress
calculation, or a load-time modal lands in the startup window and depends on the buffer. Anything driven by
player input after load does not.

### IL2CPP stripping (`Assets/link.xml`) — device-only, and completely silent

**Android/iOS are IL2CPP with managed stripping; the editor is Mono with none.** UGS Analytics serialises
arbitrary event parameters (`IDictionary<string, object>`) inside its async upload, making it the most
reflection-dependent UGS assembly we use — and the stripper will happily remove what it needs.

`Assets/link.xml` preserves the UGS assemblies from the stripper. **`Unity.Services.Analytics` must stay in
it.** It was omitted when analytics was first added (PR #95), and the result was a perfect silent failure that
took a long debugging session to find:

- `RecordEvent` returns **true** — it only enqueues; nothing is serialised yet.
- `Flush()` returns **ok** — it only *starts* the upload and returns.
- The upload then throws on a `Task` **nobody awaits**. An unobserved Task exception is **not logged by Unity**.
- Result: `analytics status` reports every event accepted, the flush clean, and **logcat is empty**. The editor
  works perfectly the whole time. Every device build drops every event.

The lesson generalises: **"no exception in logcat" is not evidence that a background upload succeeded.**
`TelemetryService.SurfaceUnobservedTaskExceptions` (dev builds) now hooks `TaskScheduler.UnobservedTaskException`
so this class of failure prints instead of vanishing. If you add another UGS package, add it to `link.xml`.

### The collect endpoint is a *different host* — and gets DNS-blocked

**This is the one that will fool you, because every other UGS service keeps working.**

| Service | Host |
|---|---|
| Analytics events | `collect.analytics.unity3d.com` |
| Cloud Save / Auth / Remote Config | `services.api.unity.com` |

A DNS blocklist that catches `analytics.*` kills analytics **while leaving Cloud Save, Auth and Remote Config
untouched**. The game looks completely healthy. Observed for real: a dev phone resolved
`services.api.unity.com` fine and returned `unknown host` for `collect.analytics.unity3d.com`, while the
editor on a PC with a different resolver worked perfectly the whole time.

**Check the VPN first.** The actual culprit was a VPN on the dev phone — most filter tracker domains by
default, and `analytics.*` is on every such list. It is by far the likeliest cause on a developer's own
device, ahead of Pi-hole, AdGuard, NextDNS, or router/ISP filtering. Turning it off fixed everything
instantly.

**It self-heals, so don't build a retry.** The UGS SDK persists its event buffer to disk and drains it once
a network resolves the host. When the VPN went off, events recorded across *three separate sessions hours
earlier* all uploaded at once. Blocked events are delayed, not lost, and any queue/retry logic we added
would only duplicate this badly. (Same mechanism observed when a stopped editor session's events arrived on
a later launch.) The exception is a player who blocks *permanently* — see the sampling-bias note in
`docs/analytics/data-dictionary.md`.

It is invisible from inside the game by default: the DNS failure happens inside the SDK's async upload, is
swallowed, and every event still reports **accepted**. Event Manager shows neither *valid* nor *invalid* —
nothing ever arrived to be judged. **Neither-valid-nor-invalid is the fingerprint of a network block**;
a schema problem shows up as *invalid*.

`TelemetryService.ProbeCollectEndpoint` (dev builds) now probes that host on start and reports it in
`analytics status` as `collect endpoint: reachable / UNREACHABLE`. It is deliberately **not** player-facing:
a player behind a blocker has no bug to fix, the game is unaffected, and many block trackers on purpose.

To confirm a suspected block, resolve the host from the device and from another network:
`adb shell ping -c 1 collect.analytics.unity3d.com` — or just retest on cellular.

### Settings > Telemetry (dev and QA builds)

QA builds have no dev console, so `TelemetryCheckPanel` adds a Telemetry tab to Settings in test builds
(`FeatureFlags.IsTestBuild`; built in code, English only, never in production). The checks are in `TelemetryCheck.cs`:

- **Check connection:** environment, consent, both flags, sign-in, and whether our server and Unity Analytics answer.
- **Check for VPN blocking:** compares the analytics host with `services.api.unity.com` and our server. Only analytics
  unreachable = likely a VPN, ad blocker or private DNS. It can't prove who blocks it.
- **Send a test event:** one `feedback_opened` with `source = telemetry_test`, straight to our store, past the queue and
  its retry wait, and shows the site's answer. Needs consent and a sign-in, but not the flags (it names a flag that is
  off). It doesn't go to Unity. Leave `telemetry_test` out when counting feedback.

### Nothing arriving in the dashboard?

**Start with `analytics status` in the dev console.** It reports the whole client-side chain in one line —
collecting or not, the phase, the UGS `services=` / `signedIn=` state, the environment the events are being
sent to, and how many events the backend has *accepted vs refused* this session. Everything below the client
boundary is silent by design, so let the counters tell you which half of the pipe is broken:

- **Accepted > 0 but nothing in the dashboard** ⇒ the events left the device and were dropped server-side.
  That is a **schema problem** (link 2) or an **environment problem** (link 3), not a game problem.
- **Refused > 0** ⇒ the SDK itself rejected the call; the `[Telemetry] event '<name>' was NOT accepted`
  warning and the sink's own exception message name the cause (link 1 / link 4).

1. **`analytics.enabled` is false by default.** `TelemetryService.StartIfEnabled` stays inert and logs
   `[Telemetry] Disabled (analytics.enabled=false)`. Set the Remote Config key for the environment under test.
   `analytics fire` bypasses the flag, so use it to isolate this link. **No player consent** logs
   `[Telemetry] Not collecting: the player has not consented to analytics` (Settings > Privacy > Gameplay
   Analytics on); `analytics status` prints the consent and the `EndUserConsent` state.
2. **Schemas not registered** in Analytics → Event Manager, or a name/type mismatch against the table above.
   Unregistered events are rejected outright; mismatched params count as *invalid*. The Event Manager's
   "valid / invalid received (last 24h)" counters are the only place this is visible. Note the client cannot
   see this at all — `analytics fire` reporting "accepted" says only that the *SDK* took the event.
3. **Environment mismatch.** Editor + `DEV_ENVIRONMENT` builds (the internal-track / TestFlight dev builds,
   `BuildScript` Development variant) report to `development` (see `UgsEnvironment`), so a `production` dashboard
   view will read empty for them no matter what the game does. Store builds (#416) report to `production`.
   `analytics status` prints the environment actually in use.
4. **Not signed in / UGS not initialized.** Collection starts from `SaveManager.InitialCloudReconcile`, after
   UGS init + auth. If the consent signal cannot be set, `StartCollection` returns false and logs
   `[Telemetry] Backend refused StartCollection — events will NOT reach the dashboard`.

**Buffering:** UGS batches events in memory and uploads on its own cadence (~1 min), so `Emit` returning
"sent" means the SDK *took* the event, not that it left the device. `TelemetryService` therefore flushes at
three lifecycle boundaries — `OnApplicationFocus(false)`, `OnApplicationPause(true)`, and
`OnApplicationQuit` — all routed through `FlushIfPending`, which skips the flush when nothing has been
recorded since the last one. Anything recorded and *not* flushed is still subject to the SDK's upload delay —
don't read an empty dashboard in the first minute as a failure.

Why all three boundaries: **no single one covers every platform.** Android fires focus-loss *then* pause when
the app is backgrounded; the editor and standalone desktop fire only focus-loss (`OnApplicationPause` depends
on the Run In Background setting). Hooking pause alone — the original implementation — meant an event recorded
in the **editor** never uploaded at all until some later launch happened to drain the buffer, which reads
exactly like a broken pipeline. `FlushIfPending` makes Android's double-fire collapse to one upload, and leaves
the pending count set when a flush fails so the next boundary retries.

**`OnApplicationQuit` is best-effort and delivery must not rest on it.** `AnalyticsService.Flush()` starts an
async upload and returns immediately, so the process can die before the request completes — which is exactly
what happens when you Stop play mode in the editor. What actually saves the tail of a session is that the **SDK
persists its own buffer across sessions** and drains it on a later launch (observed: events recorded in a
stopped editor session arrived after a subsequent launch). So a truncated flush *delays* events; it doesn't
lose them. `analytics status` reports the pending count, which is the number at risk of that delay.

`field_collections` (Integer) = session-cumulative manual field taps that yielded an item, bumped via
`TelemetryService.NotifyFieldCollected` from `ManualFieldCollector`. `field_cooldown_sec` (Float) = the current
effective field tap cooldown (base × research mult × (1 − prestige reduction)); the lever for tuning the
manual-collection loop. `power_nodes_total` / `power_nodes_linked` (Integer) = placed power buildings vs how many
chain back to a generator (read from the `PowerGridState` singleton); the gap is stranded relays, the signal that
power-building link ranges are mistuned.

`entropy_per_sec` = NetWorth growth rate over the snapshot interval — a clean income-rate proxy, since
spending entropy moves BaseCurrency→TotalEntropySpent without changing NetWorth (only production raises it).
Two small exceptions since 2026-11-19: a discounted purchase raises NetWorth by its discount (list price counts),
and items piling up inside buildings count at their Demon price, so a backed-up factory reads as income until sold.
`player_snapshot.playtime_total_sec` is session-relative (`realtimeSinceStartup`), not a lifetime total; our store also gets
`playtime_lifetime_sec`.

## Reading the data
Two paths, split by what Data Explorer v2 can do:
- **Data Explorer v2 (free, in-dashboard)** — measures are built-in metrics + **event counts**; custom
  parameters are **dimensions/filters only — you cannot aggregate a parameter value**. So it's for
  count-by-parameter distributions (building_id, research_id, stage, run_count, highest_tier), funnels, and
  retention, segmented by `collection_phase`.
- **CSV → `docs/analytics/dashboard.html`** — for the value curves Data Explorer can't produce (net worth per
  run, `entropy_per_sec` over playtime, run-length, currency balances). One-click **Export CSV** from Data
  Explorer (free dashboard export, not the paid Snowflake stream), then load it in the HTML page.

The metric→balancing-lever map is in `docs/analytics/data-dictionary.md`; that doc also flags which metrics
are Data-Explorer-native vs CSV-only.

## Editor / device smoke test
Dev console (`DevConsoleController`, `#if UNITY_EDITOR || DEVELOPMENT_BUILD`):

- **`analytics fire`** (`TelemetryService.DevFireAll`) — force-starts collection (ignores the flag), sends one of
  every event with sample data, `Flush()`es so they upload immediately, and reports **how many the backend
  accepted vs refused** plus the backend's own state. It reports counters, not a canned string: an earlier
  version printed "Fired: ..." unconditionally, which made a fully broken pipeline look identical to a healthy one.
- **`analytics log`** / **`analytics log <count>`** - the newest events with their values, marked `both` (Unity and us) or `studio`.
- **`analytics coverage`** - which events fired since launch and which never did. Use both to walk a feature.
- **`analytics status`** (`TelemetryService.DevStatus`) — collecting?, phase, player, UGS state, environment, and
  the session's accepted / refused / awaiting-upload counts.

"Accepted" means the SDK took the event, **not** that it will appear in the dashboard — an unregistered schema is
dropped server-side and the client never learns about it. See `docs/analytics/README.md`.

## Out of scope (v1)
- Sampling/batching (needed before store-scale release). Consent gating is live (see "Player consent" above).
- Automated/live HTML feed (would need paid UGS Data Access or a second sink).
- Same-session phase switching (flags are once-per-launch).
