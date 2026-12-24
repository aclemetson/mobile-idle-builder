# Live ops: game-data publisher (#210)

Step by step, with rollback and troubleshooting: [docs/runbooks/live-ops-data.md](../docs/runbooks/live-ops-data.md).

`gamedata.json` is the reviewed source for the `gamedata.*` Remote Config keys. Use it to re-tune allow-listed
numbers and to announce the change, without a store release. Players get the new values on their next cold start.

| File field | Remote Config key | Notes |
|---|---|---|
| `version` | `gamedata.version` (int) | Raise it with each publish. Analytics uses it as a label on `game_update_notice`. |
| `notice.title` / `notice.message` | `gamedata.noticeTitle` / `gamedata.noticeMessage` | Text of the one-time update card (title max 60 chars, message max 600). |
| `overrides` | `gamedata.overrides` (string) | Same schema as `Assets/Data/overrides.sample.json`. `{}` sections run the baked values. |
| (workflow input `announce`) | `gamedata.updatedUtc` | Set to the publish time, so every player sees the card once. |

## Changing values

1. Edit `gamedata.json` in a PR. The **Publish Game Data** check validates it: JSON shape, fields allowed by
   the `Set*Field` switches in `Assets/Scripts/RemoteConfig/GameDataOverrides.cs`, ids that exist in
   `Assets/Data/game_data.json`, and finite, non-negative values. Run it locally with
   `python scripts/gamedata_publish.py validate`.
2. Merge, then in GitHub go to Actions > **Publish Game Data** > Run workflow. Pick the branch that holds the
   change, set the environment (default `development`) and leave `announce` on to show the update card.
   Turn on `dry_run` to see the payload without writing it.
3. Production also needs `confirm` set to `production`.
4. Cold-start a build pointed at that environment and check the card and the changed value.

The workflow writes all keys in one Remote Config PUT through `scripts/set-remote-config.ps1`, using the
`ci-project` service account (`UGS_PROJECT_SERVICE_KEY_ID` / `_SECRET`, Remote Config Admin), the same one
the release workflows use for Remote Config. A production publish waits for approval on the `production`
GitHub environment, which holds `UGS_ENV_ID_PRODUCTION` (docs/runbooks/secrets.md).

A development publish can run from any branch, which is how to try values on an internal build before
merging them. Publish `main` again afterwards to put development back on the merged values. Publishing replaces
`gamedata.overrides` entirely, so edits made by hand in the dashboard are overwritten. Keep this file as
the only source.

Manual workflows only show up once the workflow file is on `main`.

## Seasons (#642)

Each season is one file, `live-ops/seasons/<id>.json`, in the same shape as `Assets/Resources/Seasons/season_0.json`
(the id must match the file name). **Publish Season** (Actions, or the admin site's Game config page) writes it to
one environment in two places, so the game and the server run the same season:

| Where | What | Read by |
|---|---|---|
| Cloud Save custom item `season_<id>`, key `def` | the definition | the Cloud Code module (SeasonReport / SeasonClaim) |
| Remote Config `season.id`, `season.def` (string) | the id and the definition | the game, at the next cold start |

The Cloud Save copy is written first. `season.enabled` is not touched: turn seasons on with the flag.

1. Add or change the file in a PR. The checks run the game's own season rules on every file (the module test
   `LiveOpsSeasons_AllFilesPassTheGamesChecks`) and `scripts/test_season_publish.py`. A start that is not a Monday
   warns. Check locally with `python scripts/season_publish.py check live-ops/seasons/<id>.json`.
2. Actions > **Publish Season** > Run workflow: `season` = the file name, `environment`, `dry_run` on first (it is
   on by default), then off. Production also needs `confirm` = `production` and approval in GitHub.
3. Cold-start a build on that environment; `season` in the dev console shows the id and dates.

Don't change the dates, tasks or tiers of a season players are in: their points and claims are kept per season id.
Fix a running season by publishing a new id. The `ci-project` service account needs **Cloud Save Editor** as well
as Remote Config Admin.

## Data packs (#764)

A data pack carries a re-tune too large for `gamedata.overrides`: any number listed in `pack_fields.json`, as
changes against one release build's `game_data.json`. Plan and runtime: `docs/design/live-ops-game-data.md`.
Packs are made and checked here, the game reads them (#765), and **Publish Game Data** uploads them and points the
game at them (#766). A pack in `packs/` does nothing until it is published.

1. Cut a branch from the release tag players run (for example `build/ios/0.6.312`), not from an integration
   branch: integration may hold new content, and a pack refuses anything but numbers.
2. Change `Assets/Data/game_data.json` the usual way, through the generator scripts where they own the numbers
   (`rebalance_curve.py`, `stack_recipes.py`, `wall_gates.py`), so every derived value is regenerated.
3. `python scripts/gamedata_pack.py build --base <release tag> --version <n>` writes
   `packs/gamedata-pack-<base>-<n>.json`. `<base>` is the release's data hash, which the game compares with its
   own, so a pack never reaches another build. Raise `<n>` for each new pack; a name is never reused (CCD keeps
   serving an overwritten file for up to 5 minutes).
4. Open the PR into the current integration (or release) branch, like any other change. The branch was cut from
   the tag, which is already in that branch's history, so the PR carries only the pack and its `game_data.json`
   edit: that merge is what puts the tuning into the next build. If the branch has changed the same numbers since,
   the conflict shows here and gets settled here. **Publish Game Data** validates every pack against its base and puts the prestige plan before
   and after the pack in the run summary. Balance Checks run on the edited `game_data.json` as for any PR.

Each pack is complete against its base, never on top of an older pack. Large changes (over 10x either way) are
printed as warnings. `build` refuses: ids added or removed, any change to text, references, flags or list
order, fields outside `pack_fields.json` (including `game_config.pve`, daily rewards and
`belt_items_per_tile`), values out of range, and values moved between 0 and non-zero.

### Publishing a pack (#766)

5. Merge the pack PR. Then Actions > **Publish Game Data** > Run workflow, on the branch that holds the pack, with
   `pack` set to its file name (for example `gamedata-pack-ab12cd34ef567890-3.json`). Keep `announce` on and put
   the card text in `gamedata.json` (`notice`, and raise `version`) in the same PR.
6. The job uploads the pack to the environment's `gamedata` CCD bucket (a new release; older packs stay), downloads
   it back through the route the game uses and checks the sha256, then writes Remote Config in one PUT:
   `gamedata.pack` (this pack becomes the entry for its base, other builds keep theirs, builds below every
   `update.minimum.*` are dropped), the notice keys and, with `announce`, `gamedata.noticePack` = the pack's sha256.
   The update card then waits until that pack is the one running, and a build the pack isn't for never shows it.
   The run log lists what changed in the pointer.
7. Order: development, then qa, then production (`confirm` = `production`, and approval on the `production`
   GitHub environment). `dry_run` shows the payload without uploading or writing.

**Rolling back:** run the workflow with `rollback_to` set to an earlier pack's file name for the same base (it must
still be in `packs/` on the branch you run from). There is no upload: the job checks the bucket still serves it,
then points the base's entry at it. Players get it on their next launch. To take every pack off at once, set
`gamedata.pack.enabled` to false in the dashboard; the pointer is left as it is.

**A/B with internal testers** (owner decision 2026-12-06: development only): run the workflow on development with
`pack` = the second pack and `upload_only` on. It uploads the pack and prints a pointer in the run summary without
changing Remote Config. In the Unity Cloud Dashboard, development environment, Remote Config > Game Overrides,
create an override for a share of players (or the tester audience) that sets `gamedata.pack` to that pointer.
Compare the groups in our own telemetry store by the batch's `pack` (pack version). When the test ends, delete the override (or publish the winner
normally). A later publish rewrites only the base value, so the override keeps the B pointer until removed.

### Keeping builds and packs in step

A build with new data has a new data hash, so it starts with no pack: whatever a live pack tuned has to be in its
`game_data.json` already, or players who update fall back to the old balance. Step 4 above puts it there, and
**Game Data Drift** (`.github/workflows/gamedata-drift.yml`, `scripts/gamedata_drift.py`) makes sure, at each
step of the chain:

| Environment | Checked before the build (fails on lost tuning) | Old packs retired |
|---|---|---|
| development | Release Internal, and PRs into `integration/**` and `release/**` that touch the data | after the Play internal upload: every pack not made for this build's data |
| qa | Release QA, and PRs into `develop` that touch the data | after the QA track upload, the same way |
| production | Prod Release (waits for approval: production's environment ID lives in the `production` environment) | by Prod Publish Version when a new `update.minimum` is set: packs for builds below the lowest minimum. Players who haven't updated keep their tuning until they have to update |

For every live pack, each number it changes is compared with the build's data: **carried** (the pack's value) is
fine; **lost** (back to the value from before the pack) fails; a **third value** (re-tuned since) or a number
whose entry is **gone** is a warning. A pack made for the build's own data (a code-only release) keeps applying
and isn't checked. The pack file must be on the branch, with the sha256 the pointer names.

- **A number that should go back:** add it to `drift_allow.json` with a reason, and remove the line once that
  pack is retired.
- **`gamedata.overrides`** apply to every build, the new one included, so the check warns while any are live.
  Fold them into `game_data.json` in the release and empty `overrides` in `gamedata.json`.
- Publishing also drops entries for builds below every `update.minimum.*`. Remove one by hand in the dashboard
  sooner if nobody runs that build (`pack` in our telemetry store).

The upload uses the `ci-ccd` service account (`UGS_CCD_SERVICE_KEY_ID` / `UGS_CCD_SERVICE_KEY_SECRET`,
docs/runbooks/secrets.md); the pointer goes through `ci-project`, like the rest of this workflow.

Other commands: `validate [pack ...]`, `apply <pack> --base <ref> --out <file>` (base plus pack, for a hand
check), `hash [file | --ref <ref>]`. `testdata/data_hash_cases.json` (from `hash-cases`) holds the hash
answers the game's C# side must match.
