# Live-ops game data in Unity Cloud (#530)

Status: plan approved 2026-12-06 (owner decisions at the end), widened 2026-12-12 to the whole loop: collect,
review, approve, publish, tell players ("Owner decisions (2026-12-12)" at the end). Schedule item l1. Phases 1
to 7 are done; the weekly review (phase 6, #768) was built 2026-12-28 on the admin site (section 4).

## Why this matters

After the content lock (2027-03-26), balance can change only through cloud game data. Soft launch tuning
(from 2027-04-05) depends on it, and so do limited-time offers (l3) and live events (l4). The game can't
currently change most numbers without a store release.

## What exists today

- `game_data.json` is the source of truth. The Editor-only `GameDataImporter` turns it into ScriptableObjects.
  The build ships those SOs, and they work offline as the baseline.
- `gamedata.overrides` (Remote Config string) is applied to the loaded SOs at boot by `GameBootstrap`,
  `ItemDatabase` and `ResearchService` (`GameDataOverrides.cs`). It takes effect on the **next cold start**.
- `live-ops/gamedata.json` and the **Publish Game Data** workflow (#210) validate the overrides and write them
  to Remote Config in a single PUT. Production waits for approval.
- `gamedata.updatedUtc` / `version` / `noticeTitle` / `noticeMessage` show a one-time "Game Updated" card.

### The gap

| | Today |
|---|---|
| Fields that can be overridden | 27 in total: 17 `game_config` scalars, 2 item fields (`baseSellValue`, `isotopeSellMultiplier`) and 4 research fields (cost, prestige cost, duration, field cooldown multiplier) |
| Not overridable at all | recipes (craft times, input and output quantities), buildings (prices, speed, power draw), fields, sites, megastructure, daily rewards |
| Size | `game_data.json` is 1.10 MB (101 KB gzipped) and holds about 9,600 numbers: 4,556 in recipes, 2,202 in buildings, 1,582 in items, 730 in research |
| Remote Config limit | 65,535 characters per string in the current Admin API docs (10,000 in older ones). A rebalance of the whole curve touches thousands of numbers, about 400 KB in the overrides format, so it doesn't fit |
| Derived values | Many numbers are generated: research costs and values come from `rebalance_curve.py`, 245 stacked recipes from `stack_recipes.py`, wall gates and reprices from `wall_gates.py`. Overriding a base recipe by hand leaves every stacked recipe built from it unchanged |

The current system is fine for a hotfix to a few values. It can't carry a real re-tune, which is exactly
what the soft launch will need.

## 1. Inventory: what can change at runtime

The rule: **numbers can change, structure can't.** No new ids, no new or removed recipes, no changed
references. New items also need icons, translations and code paths, so they wait for a build. After the
content lock they aren't allowed anyway.

| Data | Read where | Safe at runtime? | Notes |
|---|---|---|---|
| `game_config` scalars | `GameConfigSO`, at boot | Yes (already done for 17) | Extend the allow-list to the rest of the numeric fields |
| Item values | `ItemDatabase`, at boot | Yes (already done) | |
| Research costs and timers | `ResearchService`, at boot | Yes (already done) | Wall gates (`required_upgrades`) are structure, so they stay out |
| Recipe craft time, quantities, heat, loop entropy | `RecipeSO`, then `BuildingPlacer` builds `RecipeProcessData` and buffers when a building is placed | Probably, **to verify in phase 3** | Placed buildings are respawned from SOs on every grid load, so an override applied before `LoadGrid` should reach them. The SubScene only bakes the fixed buildings (the Demon). Changing input quantities changes the size of the input buffers, so a test has to cover it |
| Stacked recipes | generated rows in `game_data.json`, read by `StackRules` | Only if they're regenerated | The pack generator has to run `stack_recipes.py` and ship the stacked rows too (see section 2) |
| Building price, speed, power draw, link radius | `BuildingSO`, read through `BuildingPlacementController.availableBuildings` | Yes, after a small registry | `feature-flags.md` already names "no central runtime registry" as the blocker |
| Fields (yield, cooldown, purchase cost) | `FieldGenerator`, `FieldPurchaseService` | Yes, same registry issue | |
| Daily rewards, `game_config.pve`, name filter | **also read by Cloud Code** (`PveGameConfig`, `CrystalGrantTables` embed `game_data.json`) | **No** | The server would disagree with the client. They change with a module redeploy, as now |
| Achievements crystals | `achievements.json` + Cloud Code | No | Same reason |
| Dialogue, tutorial steps | | No | Text and flow are content. `$token` references already show changed numbers automatically |

**Telemetry we already have** (`analytics.md`): `player_snapshot` every 5 minutes (net worth, entropy/s,
prestige count, tier, research count, play time), `prestige_completed` (run time, net worth, currency
earned), `research_completed`, `tier_reached`, `tutorial_step` (lifetime play time), `pve_league`, and
`ad_reward` / `iap_purchase`.

**Gaps for the pacing review:**
- `research_completed` and `tier_reached` have no run time. Add `playtime_run_sec` and `run_count`.
- Nothing records when a wall is reached, or how long a player sits at a wall before prestiging. Add a
  `wall_reached` event.
- There's no world unlock event. Add `world_unlocked`.
- No event says which data a player is running. Add a `data_pack` dimension to every event (see section 3).

## 2. Delivery: where the data lives

### Options

| | Remote Config only (today) | **CCD file + Remote Config pointer** (recommended) | Cloud Code endpoint | Full file replacement |
|---|---|---|---|---|
| Size | 65 K characters per key | No practical limit for us. A full re-tune is about 400 KB, a typical change a few KB | Response size: not checked | 1.1 MB |
| Per-environment | Yes | Yes: buckets sit in an environment; one bucket for each of dev, qa and prod | Yes | |
| Targeting and A/B tests | Game Overrides (audience, % rollout, app version) | **Kept**: Remote Config still chooses which pack each player gets | Would need to be built | |
| Rollback | Republish | Point Remote Config back at the previous pack. Old packs stay on CCD | Redeploy | |
| Cost | Free | 50 GB a month free, then $0.08/GB. Uploads count too | Per call, every launch | |
| Runtime work | Done | Download, check the hash, cache, apply | Same as CCD | Needs a runtime importer that builds SOs. `GameDataImporter` is Editor-only (AssetDatabase), so this is a rewrite |
| Fits "numbers only" | Yes | Yes | Yes | No: it invites structural changes the client can't take |

### Recommendation: Remote Config chooses, CCD carries

- **The pack**: `gamedata-pack-<version>.json`, a list of changes to numbers only, addressed by string id
  and field, in the same shape as today's overrides but covering the allow-list from section 1.
  It also carries `version`, `base` (the data hash of the build it was made against, see "Packs across
  builds" below) and the `sourceCommit` of the game data it was made from.
- **CCD** stores the packs: one public bucket per environment, holding every pack ever published under
  unique names, so a file never changes once it exists. A public bucket needs no auth. That's fine here,
  because the same numbers can already be read from the APK. Client URL (environment route, confirmed in
  phase 1; the route without `environments/<env>` reads production only and is deprecated):
  `https://<projectId>.client-api.unity3dusercontent.com/client_api/v1/environments/<env>/buckets/<bucket>/release_by_badge/latest/entry_by_path/content/?path=gamedata-pack-<v>.json`.
- **Remote Config** holds the pointer: `gamedata.pack` = a list with **one entry per live baseline**,
  `{"bucket":"<bucket id>","packs":[{"base":"ab12...","version":12,"path":"gamedata-pack-12.json","sha256":"..."},
  {"base":"cd34...","version":3,"path":"gamedata-pack-cd34-3.json","sha256":"..."}]}`, plus the existing
  notice keys. A build applies only the entry whose `base` equals its own data hash. That keeps environments, Game
  Overrides (a pack for 10% of players, or for one app version), single-PUT publishing and rollback, all
  of which work today.
- `gamedata.overrides` stays as the hotfix path for a value or two, applied on top of the pack.

### Packs across builds

A pack is a set of changes against **one build's baseline**, never against another pack. Each publish makes a
complete pack for that baseline (every number that differs from the build), so only the newest pack per
baseline matters, and rolling back means pointing at an older one.

- **Data hash:** when the importer runs, it stores `dataHash` in `Resources/GameDataIndex.asset`: the sha256 of
  `game_data.json` (BOM removed, CRLF turned to LF, so a Windows checkout and the Linux iOS build host
  agree), first 16 hex characters. `gamedata_pack.py` computes the same hash from the release tag's file
  and writes it as the pack's `base`. A test checks that the C# and Python hashes match.
- **Choosing a pack:** the game takes the entry in `gamedata.pack.packs` whose `base` equals its
  `dataHash`. If there's no match, it uses its built-in data. So a pack made for another build is never
  applied, and a build whose data didn't change (a code-only release) keeps using the same pack.
- **When a build ships with new data:** the live pack's tuning is already in `game_data.json`, because
  packs are made from edits there. The new build has a new hash and starts with no pack. The publish
  workflow adds its entry the first time a pack is made for it. The old build's entry stays, so players
  who haven't updated keep their tuning.
- **Cleanup:** the publish workflow drops entries for baselines below `update.minimum.*`, and an entry
  can be removed by hand once almost nobody runs that build (analytics `data_pack`).
- **Drift (2026-12-13, owner):** a pack's edit is merged into the integration branch like any change, and Game
  Data Drift checks each environment's live packs before that environment's build (development, qa,
  production), failing when the build would undo their tuning. As the reconciled build reaches each environment
  its old packs are retired: development and qa at once, production when the minimum version passes them
  (`live-ops/README.md`, "Keeping builds and packs in step").
- **`gamedata.overrides` (hotfix) has no base.** It applies to every build, so fold its values into
  `game_data.json` and empty it when a build with new data ships.

**Bandwidth check:** a client downloads only when the pointer's hash differs from its cached pack. At a
worst-case 400 KB a pack, 50 GB covers about 125,000 full downloads a month. A typical change of a few KB
covers millions. The CDN gzips on the fly (phase 1), and `game_data.json` itself gzips to 9% of its size,
so real downloads are about a tenth of those sizes.

**Making a pack** (`scripts/gamedata_pack.py build`): make the change in `game_data.json` the usual way, with
the generator scripts (`rebalance_curve.py`, `stack_recipes.py`, `wall_gates.py`) on a live-ops branch, so
every derived value is regenerated. The script then compares numbers against `game_data.json` at the
release tag players run, and writes only the numbers that changed. It refuses structural differences: ids
added or removed, changed references, or fields outside the allow-list. This way packs are always
consistent with the generators, never edited by hand.

**Pack format (#764).** `live-ops/pack_fields.json` lists the fields a pack may change, with range rules
(`int`, `min`, `positive`; no value moves between 0 and non-zero). One change per line:
`{"s":"recipes","id":"proton","p":"inputs[up_quark].quantity","v":3}`. `s` is the section, `id` the entry (none
for `game_config` and `megastructure`) and `p` the path, where a list step names its entry by key (`inputs[<item>]`,
`upgrade_levels[<level>]`, `stages[<id>]`; keys in `list_keys`). The header has `format`,
`version`, `base` (data hash), `baseRef`, `baseCommit`, `sourceCommit` and `createdUtc`. How to make one:
`live-ops/README.md`, "Data packs".

**Checks before publishing** (CI, extending `gamedata_publish.py validate`): JSON shape, the allow-list,
ids that exist in the target release, finite values and per-field ranges (no zero craft times),
`economy_plan.py --check`, and a `prestige_plan.py --report` run on the patched data with the walls, gaps
and days to Megastructure printed in the PR.

### Phase 1 results (#763, 2026-12-06)

Done in the free tier with no payment card. The UGS CLI is the npm package `ugs` (2.1.0; `npx -y ugs@2.1.0`).

| Question | Answer |
|---|---|
| Service account | `ci-ccd`: organization role **Cloud Content Delivery API Public Editor** + project role **Unity Environments Viewer**. CCD has no project or environment roles, so it can write every environment's buckets (`docs/runbooks/secrets.md`) |
| Buckets | `gamedata`, public, one per environment: development `5d1f9e36-1b25-482e-a4f3-aa922e99ffec`, qa `ec04ad70-6277-49d6-90e3-dc78d5b9d3b0`, production `aaa88bce-5864-46d6-aa10-4ba3a65a1aad`. Project `1018413c-79e4-42b3-b114-9fdd70b5d380` |
| Upload from CI | `UGS_CLI_SERVICE_KEY_ID` / `UGS_CLI_SERVICE_SECRET_KEY` / `UGS_CLI_PROJECT_ID` / `UGS_CLI_ENVIRONMENT_NAME` / `UGS_CLI_BUCKET_NAME` env vars, no login step; `ugs ccd entries sync <dir> -r -n "<notes>"` uploads and makes a release in about 1 s. Never pass `-x` on a publish (it deletes old packs, which rollback needs) |
| `latest` badge | Created and moved automatically to each new release; no badge commands needed |
| Client route | The environment route above answers 307 to a signed Google Cloud Storage URL, no auth. The route without an environment returned 404 for a development bucket (it reads production) |
| Integrity | The final response's `ETag` is the file's MD5 and matched the upload. The pointer still carries sha256 |
| gzip | Sent as `Content-Encoding: gzip` when asked (`Accept-Encoding: gzip`); UnityWebRequest decompresses it |
| New file under `latest` | Served 1 s after the release |
| **Overwritten file** | **Old copy served for up to 5 minutes**: the 307 redirect is cached until the next 5-minute mark (`Expires` 16:40, then 16:45). So pack names are never reused; a new pack is always a new path, which is served at once |
| Caching on the device | The storage response is `Cache-Control: private, max-age=0`, so nothing stale is kept by HTTP caches; the game keeps its own cached copy |
| Limits | File size, entry count and rate limits are not stated in the docs; a pack is well under 1 MB |

## 3. Runtime

`GameDataPackService.Run` does the whole job, twice per launch:

1. **Loading screen (`LaunchGate`)**, after the maintenance and update checks and before GameScene loads. Nothing
   has read a number yet, so the pack applies on **this** launch. The loading line says "Checking game data..." and
   "Downloading game data...".
2. **After sign-in (`SaveManager.ReconcileWithCloud`)**, right after the flag fetch. A returning player's pack is
   already running, so this ends at once. A new install reads Remote Config for the first time here. The loading
   screen is still up and `ECSLoadBridge` waits for it before the save is applied.

Each run picks the `gamedata.pack` entry whose `base` is this build's data hash, then uses the saved copy if its
sha256 matches, else downloads. A download is checked (size, sha256, format, base, every id, path and value) before
it replaces the saved copy (`gamedata_pack.dat` in the save folder). One bad change refuses the whole pack.

- **Applying** (`GameDataPackValues`): explicit setters for every path in `live-ops/pack_fields.json`, on the shared
  assets, remembering the built-in numbers so a withdrawn pack comes off and a new one never stacks on the old.
  `gamedata.overrides` still goes on top. In the Editor the built-in numbers come back when Play ends.
- **Never blocks play:** a launch waits at most 10 s. After that, offline, or on any failure, the game starts on the
  last good pack for this build, or the built-in numbers. A slow download carries on for the next launch.
- **Never mid-run:** `LockForRun` is called as the save goes into ECS. From then on a pack only goes into the saved
  copy. So time away is paid at the old rate (the idle snapshot holds the rates it was played on), and buildings
  already placed take the new numbers as the grid loads, because saves hold no balance numbers.
- **SubScene values:** the prestige wall and starting entropy are baked from the config, so `ApplyLoadedSave` writes
  them again from the live config.
- **Off switch:** `gamedata.pack.enabled` (default true). Off means the built-in numbers from the next launch.
- **Telemetry (with #864):** stamp `data_pack` (the version) on every event, so the review can compare players by
  pack, and so an A/B split through Game Overrides can be measured.

## 4. Automated review

**As built (#768, 2026-12-28):** UGS Analytics has no free export, so the review runs in the site's Worker on our own
store, not in a GitHub job. As batches arrive, their pacing events go to a slim `pacing_events` table (no gzip to undo
later). Every Monday the cron works out a review per environment (rules only, `src/pacing.js` in the site repo) and
the admin page shows it with a checkbox per number. Approving it starts `apply-pacing-review.yml`, which builds the
pack, opens a draft PR and publishes to qa. Steps and limits: `docs/runbooks/live-ops-data.md`, "Weekly review". The
plan as first written:

A scheduled GitHub workflow runs weekly, sharing the pull with #529 (PvE analytics), which needs the same
data export:

1. Pull the last week's events from UGS Analytics.
2. Compare them by pack against `prestige_plan.py` targets: time to the first prestige and to each wall,
   run length per prestige, research gaps over 60 minutes, `tutorial_step` drop-off, and entropy/s against
   the curve.
3. Flag outliers: walls that hold players more than 1.5x the plan, runaway income (net worth over 3x the
   curve at the same play time), items or buildings almost nobody uses, and the step where most players quit.
4. Write a report (an artifact or markdown in `docs/analytics/`). Where the fix is a number, open a **draft
   PR** with the changed `game_data.json` and the pack. **Nothing is ever published automatically.** A
   person merges, then runs the publish workflow, which waits for approval in production.

Applying fixes automatically isn't recommended before or during the soft launch: one bad publish reaches
every player on their next launch (#530 risk).

## 5. Telling players

- Reuse what exists: the publish workflow's `announce` input stamps `gamedata.updatedUtc`, and the update
  card shows `noticeTitle` / `noticeMessage` once. The notice has to go out in the same PUT as the pointer.
  The pack and the card both land on the player's next launch, so they line up. The workflow also writes
  `gamedata.noticePack` (the announced pack's sha256), and the card waits until that pack is really the one
  running (#766): a slow download shows it a launch later, and a build the pack isn't for never shows it.
- For a larger re-tune, also send a push campaign (UGS Push, live as of 2026-12-03) and a Discord post
  (the broadcast bot).
- `game_update_notice` (`data_version`) already measures reach.

## Phases (each becomes an issue)

| # | Phase | Size | Notes |
|---|---|---|---|
| 1 (#763, **done** 2026-12-06) | **CCD spike**: a bucket in each environment (dev, qa, prod); upload and release from CI with a service account (UGS CLI, which the docs recommend); confirm the client route (badge route vs the newer environment route), cache headers, gzip, how fast "latest" updates, and whether billing needs a payment card | 0.5 d | Answers the unknowns below before any code |
| 2 (#764, built 2026-12-06) | **Pack format and generator**: `scripts/gamedata_pack.py build/validate`, the `base` data hash, structural refusal, ranges, the plan sim in the PR, tests | 2 d | Replaces the overrides part of `gamedata_publish.py` |
| 3 (#765, built 2026-12-12) | **Runtime**: section 3. The `data_pack` dimension moved to the telemetry work | 3 d | `GameDataPackService`, `GameDataPackValues`, `GameDataPackTests` |
| 4 (#766, built 2026-12-13) | **Publish workflow**: upload to CCD, then update this build's entry in the Remote Config pointer list (keep the other baselines, drop those below `update.minimum.*`) and the notice in one PUT; a `rollback_to` input; production approval | 1 d | Extends `publish-gamedata.yml` |
| 5 (#767) | **Telemetry additions**: `wall_reached`, `world_unlocked`, run time on research and tier events | 0.5 d | Ship before the closed beta so the data exists |
| 6 (#768, **built** 2026-12-28) | **Weekly review**: site page, rules, Apply Pacing Review workflow | 2 d | Draft PR, publishes to qa only |
| 7 (#769) | **Docs and runbook**: `docs/runbooks/live-ops-data.md`, `feature-flags.md`, `data-pipeline.md`, `analytics.md` | 0.5 d | |

That's about 9.5 days, which fits l1's 2 weeks. Phase 5 should land before the closed beta (2027-01-18) so
the review has data from the start. Phases 1 to 4 need to be done by the open beta (2027-02-22), where
balance is first tuned on real players.

## Owner decisions (2026-12-06)

1. **Delivery:** CCD carries the packs, and Remote Config holds the pointer (section 2). `gamedata.overrides`
   stays as the hotfix path.
2. **Billing:** there's no payment card on the UGS org. Build and test inside the free tier (50 GB a month).
   If the dashboard won't turn CCD on without a card, phase 1 stops and asks the owner.
3. **Review job:** a report plus a **draft PR** with the suggested numbers. The owner must approve the PR,
   and the production publish still waits for approval. Nothing is published automatically.
4. **A/B tests:** start with the internal tester group. That means Game Overrides in the `development`
   environment, which dev builds use. The qa and production environments stay on one pack until there's a
   reason to split them.

## Owner decisions (2026-12-12)

These replace "the next cold start" and "a draft PR" above.

1. **A pack applies on the launch that finds it.** The check runs on the loading screen before the game loads.
2. **Player data** goes to our own database (Cloudflare D1) as well as Unity Analytics.
3. **Review page** on the studio admin site: suggestions with charts and reasons, a checkbox each.
4. **Approve publishes to `qa`.** Production needs a second approval in GitHub.
5. **Suggestions come from rules and the pacing simulation**, with no AI and no running cost.

## Sources

- Unity CCD client API (routes, public vs private buckets, badges): https://docs.unity.com/en-us/oas-content-delivery-client/latest
- CCD overview (buckets per environment, releases, badges, CLI): https://docs.unity.com/en-us/ccd
- CCD pricing (50 GB/month free, $0.08/GB after, uploads count): https://support.unity.com/hc/en-us/articles/35114118738324-CCD-How-does-the-Cloud-Content-Delivery-pricing-model-work
- UGS pricing page: https://unity.com/products/gaming-services/pricing
- Remote Config Admin API limits (5 MB config, 65,535-character strings): https://docs.unity.com/en-us/oas-remote-config-admin/latest
