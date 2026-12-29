# Live-ops data: change the balance without a store release

For whoever changes numbers on a live build. This page is the order of steps and what to do when something goes
wrong. The file formats and the checks behind each step are in [live-ops/README.md](../../live-ops/README.md), and
the design is in [live-ops-game-data.md](../design/live-ops-game-data.md).

## Which route?

| You want to | Use | Reaches players |
|---|---|---|
| Change a few game settings, item values or research costs | `overrides` in `live-ops/gamedata.json` | Next cold start, every build |
| Change recipes, buildings, fields, or a whole curve | A data pack | Next launch, only the build it was made for |
| Add an item, a recipe, a reference or text | A store release | Not possible here: numbers only |
| Change daily rewards, tournaments or achievement crystals | A build plus a Cloud Code deploy | Not possible here: the server reads them too |
| Turn a feature on or off | A flag ([feature-flags.md](../agents/feature-flags.md)) | Next cold start |

Only numbers listed in `live-ops/pack_fields.json` can go in a pack.

## Before the first pack

- The pack inputs (`pack`, `rollback_to`, `upload_only`) must be in `publish-gamedata.yml` on the branch you run from.
  On 2026-12-18 they were on `develop` and `release/0.8`, but not on `main`.
- No pack has been published for real yet. Do the first one on `development`, with `dry_run` on, then off.

## Make a pack

1. Find the release tag players run (for example `build/ios/0.8.3`) and cut a branch from it.
2. Change `Assets/Data/game_data.json`. Use the generator script when one owns the number
   (`rebalance_curve.py`, `stack_recipes.py`, `wall_gates.py`), so the numbers built from it change too.
3. Build and check it:
   ```
   python scripts/gamedata_pack.py build --base build/ios/0.8.3 --version 1
   python scripts/gamedata_pack.py validate
   ```
   Use a new `--version` for every pack. Never reuse a file name.
4. In the same PR, raise `version` in `live-ops/gamedata.json` and write the update card's title and message.
5. Open the PR into the current integration or release branch. Read the **Prestige plan before and after** table in
   the run summary: it shows what the change does to run lengths.

## Publish

Actions > **Publish Game Data** > Run workflow, on the branch that holds the pack:

| Step | `environment` | Other inputs | Then |
|---|---|---|---|
| 1 | development | `pack`, `dry_run` on | Read the payload |
| 2 | development | `pack` | Check on a dev build (below) |
| 3 | qa | `pack` | Approve in GitHub, check on a QA build |
| 4 | production | `pack`, `confirm` = `production` | Approve in GitHub |

Leave `announce` on to show the update card once. Turn it off for a silent fix.

**Check on a phone:** close the game fully and open it again with a connection. The changed number shows in the game,
and the update card appears once. The card waits for the pack, so no card can mean that the pack did not load.

## Roll back

Run the same workflow with `rollback_to` set to an earlier pack for the same build, and `pack` empty. Players get it
on their next launch. What players already earned or bought stays.

There is no earlier pack when the bad one was the first. Then, or when you need every pack off at once, set
`gamedata.pack.enabled` to false in the Unity Dashboard (Remote Config, right environment). Builds go back to their
built-in numbers on the next launch. Turn it on again after the fix.

`gamedata.overrides` are applied after a pack and are not touched by a rollback. To undo one, restore the old
`live-ops/gamedata.json` and publish again.

## Test two versions (A/B)

Development only, with internal testers.

1. Publish version A normally.
2. Run the workflow with `pack` = version B and `upload_only` on. The summary prints a pointer.
3. Unity Dashboard > Remote Config > Game Overrides: create an override for part of the testers that sets
   `gamedata.pack` to that pointer.
4. Compare the two groups in our own telemetry store: each batch carries the pack version in `pack`.
5. Delete the override, then publish the winner.

## The next store build

A build with new data ignores old packs, so the tuning must already be in its `game_data.json`. Merging the pack PR
does that. **Game Data Drift** fails the release if a number would fall back. Either merge the missing change, or, if
the number should go back, add it to `live-ops/drift_allow.json` with a reason.

## When something goes wrong

| What you see | Cause | Do this |
|---|---|---|
| `build` refuses | Something other than an allowed number changed | Read the line it names; undo that edit |
| "is not on this branch" | The workflow ran on a branch without the pack | Pick the branch that holds it |
| "not served ... with the right checksum" | The upload did not arrive, or the name was used before | Remote Config was not changed. Run again, or build with a new `--version` |
| Missing secret `UGS_CCD_...` | The upload key is missing or expired | [secrets.md](secrets.md), `ci-ccd` |
| Published, but a phone shows old numbers | Another build, offline, or a pack that failed its check | Compare the build with the pack's `baseRef`. The game keeps the last good pack or its built-in numbers |
| Only some players changed | They have not restarted, or run another build | Wait, or publish a pack for that build too |

## Weekly review (#768)

Every Monday at 04:00 UTC the site works out a review per environment from our own telemetry store and shows it on
**admin.clemteksoftworks.com/admin/review** (the Pacing tab). It compares real runs with the plan
(`scripts/prestige_plan_runs.json` at the build's release tag) and lists findings. A finding needs 3 players or more.

| Finding | Flag | A number to change? |
|---|---|---|
| Run length per run number | over 1.5x the plan's active hours (under 0.5x is a note) | No: the gaps show where the time goes |
| Research gap (play time since the research before) | over 60 min | Yes, when saving up or the research itself is most of the gap: its price or duration, cut by at most 25% |
| Wall (reaching it to prestiging) | over 90 min | No: walls lift in the prestige shop, which packs don't change |
| A building hardly anyone places after its research | under 10% | No |
| Main tutorial | the step that loses the most players | No |

`research_started.affordable_sec` splits a gap: waiting for money, able to pay but not started, and researching. If
players could pay long before they started, the price isn't the problem and no number is suggested.

**To act on it:**

1. Read the findings and the charts. Untick numbers you don't want. **Run now** redoes the review over 7, 14 or 28
   days, for example after a quiet week. **Dismiss** keeps it on record with a reason.
2. Pick the branch for the PR, write the update card and press **Approve**. The site starts **Apply Pacing Review**
   (`apply-pacing-review.yml`, on the branch you picked). It:
   - cuts `review/<environment>-<week>-<run>` from that branch,
   - builds the pack against the release tag of the build most players run (`scripts/pacing_review.py apply`),
     keeping the numbers of the newest earlier pack for that build,
   - writes the same numbers into the branch's `game_data.json`, raises `live-ops/gamedata.json`'s version and sets
     the card,
   - checks it like Publish Game Data, adds the prestige plan before and after to the PR,
   - opens a **draft PR** and starts **Publish Game Data to qa** from the review branch (approve it in GitHub).
3. Check on a QA build ("Check on a phone" above). Then publish to production from the same branch (step 4 of the
   Publish table).
4. Before merging the PR, run **MobileIdleBuilder > Import Game Data** in Unity and push the assets to the review
   branch. That push also starts the PR checks: a PR a workflow opens doesn't start them itself.

The review branch is cut from the integration branch, not from the release tag: the pack is still built against the
tag's data (`--base`), and the PR then changes only the tuned lines.

If Approve says the workflow wasn't found, `apply-pacing-review.yml` isn't on `main` yet (GitHub starts a manual
workflow only once it is). Without a release tag for the build players run (a dev build), the page shows the review but
can't make a pack.

The older manual route still works for UGS data: `docs/analytics/pacing.sql` with `python scripts/pacing_report.py`.
