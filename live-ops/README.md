# Live ops: game-data publisher (#210)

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

## Data packs (#764)

A data pack carries a re-tune too large for `gamedata.overrides`: any number listed in `pack_fields.json`, as
changes against one release build's `game_data.json`. Plan and runtime: `docs/design/live-ops-game-data.md`.
Packs are made and checked here. Uploading them to CCD (#766) and the game reading them (#765) come later, so a
pack in `packs/` does nothing in the game yet.

1. Cut a branch from the release tag players run (for example `build/ios/0.6.312`), not from an integration
   branch: integration may hold new content, and a pack refuses anything but numbers.
2. Change `Assets/Data/game_data.json` the usual way, through the generator scripts where they own the numbers
   (`rebalance_curve.py`, `stack_recipes.py`, `wall_gates.py`), so every derived value is regenerated.
3. `python scripts/gamedata_pack.py build --base <release tag> --version <n>` writes
   `packs/gamedata-pack-<base>-<n>.json`. `<base>` is the release's data hash, which the game compares with its
   own, so a pack never reaches another build. Raise `<n>` for each new pack; a name is never reused (CCD keeps
   serving an overwritten file for up to 5 minutes).
4. Open the PR. **Publish Game Data** validates every pack against its base and puts the prestige plan before
   and after the pack in the run summary. Balance Checks run on the edited `game_data.json` as for any PR.

Each pack is complete against its base, never on top of an older pack. Large changes (over 10x either way) are
printed as warnings. `build` refuses: ids added or removed, any change to text, references, flags or list
order, fields outside `pack_fields.json` (including `game_config.pve`, daily rewards and
`belt_items_per_tile`), values out of range, and values moved between 0 and non-zero.

Other commands: `validate [pack ...]`, `apply <pack> --base <ref> --out <file>` (base plus pack, for a hand
check), `hash [file | --ref <ref>]`. `testdata/data_hash_cases.json` (from `hash-cases`) holds the hash
answers the game's C# side must match.
