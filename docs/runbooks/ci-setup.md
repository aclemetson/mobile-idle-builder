# CI/CD Setup Guide

> **Current status (2026-11-21): running.** The pipeline was paused from 2026-11-17 (every workflow
> `workflow_dispatch` only) and is back on its original triggers: PR Tests on every PR into develop,
> main, `release/**` and `integration/**`; Release Internal when a PR merges into `release/**`; Release
> iOS when a PR merges into `release/**` (since 2026-11-30); Bump Version when a `release/**` branch is
> created. Prod Release is manual-only and builds `main` (#416). All five are enabled in GitHub, and `Edit Mode Tests` is again a required check
> on the "Protect main and develop" ruleset. `Unity tests ran` (2026-12-18, #984) should be required too: GitHub counts a
> skipped check as passed, so without it a PR whose Unity tests never ran can merge. As of 2026-12-19 it is **not** in the
> ruleset; add it once the job is on `develop` (before that, PRs into develop would wait for a check that never reports). Still run the suite locally before each PR
> (`scripts/test-local.ps1`, see `docs/agents/testing.md`); CI is the second line.
>
> Manual runs still work alongside the triggers: `gh workflow run "PR Tests" --ref <branch>` tests any
> branch, and `gh workflow run "Release Internal" --ref release/<x.y>` rebuilds and uploads a release
> branch to the Play **internal** track (and sets `update.latest.android` in the UGS **development**
> environment). A manual Release Internal run only builds `release/*` branches. Production lanes
> (Prod Release, Release iOS `variant=production`, Prod Publish Version) are manual and `main`-only (#416).
>
> **To pause again:** set each workflow's `on:` to `workflow_dispatch` only, `gh workflow disable` the
> ones that should not run, and drop `Edit Mode Tests` (and `Unity tests ran`, once it is there) from the ruleset's required checks (a required
> check that never runs blocks every PR into develop/main).

## At a glance

```mermaid
flowchart LR
  PR["PR into integration/**, release/**,<br/>develop or main"] --> T["pr-tests.yml<br/>EditMode + PlayMode tests<br/>(self-hosted Windows runner)"]
  T -->|merge into release/**| A["release-internal.yml<br/>signed .aab -> Google Play internal<br/>+ PvE Cloud Code module -> UGS development"]
  T -->|merge into release/**| I["release-ios.yml<br/>.ipa -> TestFlight Internal Tests"]
  M["main"] -.->|manual| P["prod-release.yml<br/>production .aab -> Play testing track<br/>(promote in Play Console)"]
  M -.->|manual, variant=production| IP["release-ios.yml<br/>production .ipa -> App Store Connect<br/>(submit by hand)"]
  P -.->|release live| PV["prod-publish-version.yml<br/>update.latest.* in UGS production"]
```

Hardening in place:
- Every action is pinned to a full commit SHA (with the tag in a comment), and Dependabot proposes updates.
- Each workflow declares least-privilege `permissions:`. Only the jobs that push a tag or commit get `contents: write`: Bump Version, Prod Release, and the build-tagging jobs (Release Internal `upload`, Release QA `upload` and `ios`, Release iOS `distribute`).
- Self-hosted jobs only run for same-repository PRs. Fork PRs never reach the build machine.
- Signing keys, the Play service account and Apple credentials live only in GitHub Actions secrets. They are never in the repo.

One-time setup steps to activate the GitHub Actions pipeline.

## Branch → Track Model

The pipeline maps each branch to a Google Play track:

| Branch event | Workflow | Track / action |
|--------------|----------|----------------|
| Any PR (`develop` / `main` / `release/**` / `integration/**`) | `pr-tests.yml` | edit + play mode tests, `Unity tests ran` (fails when the Unity tests were skipped or did not pass), Cloud Code module tests (`dotnet test`), balance checks (+ version-code guard on release PRs) |
| PR merged **into** `release/**` | `release-internal.yml` | `.aab` → Google Play **internal** |
| PR merged **into** `release/**` | `release-ios.yml` | `.ipa` → **TestFlight** (`TESTFLIGHT_GROUPS`, "Internal Tests") |
| `release/**` branch **created** | `bump-version.yml` | stamp version from the branch name onto that branch |
| Push to `develop` (after `qa` approval) | `release-qa.yml` | QA `.aab` → Play closed track `qa`; QA `.ipa` → TestFlight `TESTFLIGHT_QA_GROUPS` (f6) |
| Manual on `main` | `prod-release.yml` (`-f track=beta\|alpha\|internal`) | production `.aab` → the chosen Play **testing** track; promote it to production in Play Console |
| Manual on `main` | `release-ios.yml` (`-f variant=production`) | production `.ipa` → App Store Connect (`TESTFLIGHT_PROD_GROUPS`); submit it for review by hand |
| Manual on `main`, after a store release is live | `prod-publish-version.yml` | `update.latest.<platform>` (and optional `update.minimum.*`) in UGS **production** |

Both stores get the same build of the same commit for internal testers: every PR merged into
`release/**` (normally an `integration/*` promotion) sends Android to the Play internal track
and iOS to TestFlight. Until 2026-11-30 iOS built only on pushes to `develop`, to save macOS
minutes; standard GitHub-hosted runners, `macos-latest` included, are free and unlimited on
public repositories, so it now follows every release merge.

### Dev and production builds (#416)

`DEV_ENVIRONMENT` is not in `ProjectSettings.asset`. `BuildScript` picks a `BuildVariant`
(`Assets/Scripts/Editor/StoreVersion.cs`):

| Variant | Build methods | Extra defines | UGS environment | Store code | Lanes |
|---|---|---|---|---|---|
| Development (0) | `BuildAndroidDevelopment[Apk]`, `BuildIOSDevelopment` | `DEVELOPMENT_BUILD;DEV_ENVIRONMENT` | development | N x 10 + 0 | Release Internal, Release iOS (release merges) |
| QA (1) | `BuildAndroidQa`, `BuildIOSQa` | `QA_ENVIRONMENT` | qa | N x 10 + 1 | Release QA (push to `develop`, after the `qa` approval; `qa-environment.md`) |
| Production (2) | `BuildAndroid[Apk]`, `BuildIOS`, and any build from the Build window | none | production | N x 10 + 2 | Prod Release, Release iOS `variant=production` |

The production lanes follow **build once, promote**: the bundle testers smoke-test on a testing track (or
TestFlight) is the one promoted to production. Prod Release refuses to build if `DEV_ENVIRONMENT` is back in
ProjectSettings and fails unless the build log shows `Android build variant: Production, extra defines: (none)`.
Production runs only on `main` (the `production` GitHub environment also allows only `main`).

A push to `develop` ships to external testers through **Release QA** (`release-qa.yml`, f6): the Play closed
track `qa` and the external TestFlight group (`release-ios.yml` called with `variant=qa`), on the UGS `qa`
environment, after an approval on the `qa` GitHub environment. Setup and flow: `qa-environment.md`.

Tests and the version-code guard run **once**, as required checks on the PR (`pr-tests.yml`)
before the merge is allowed. The merge then triggers `release-internal.yml`, which only
builds and uploads — it does not re-run tests or the guard.

Builds and tests run on the self-hosted Windows runner (zero cloud minutes). Only the
lightweight version-code guard and the Play upload run on `ubuntu-latest` (the
`r0adkll/upload-google-play` action is Linux/Docker only).

### Release Branch Created: Automatic Version Stamp

When a `release/**` branch is **created**, `bump-version.yml` derives the version from the
branch name and commits it to that branch as `github-actions[bot]`:

| Branch | `bundleVersion` |
|--------|-----------------|
| `release/0.4` | `0.4.0` |
| `release/0.4.1` | `0.4.1` |

Anything else (`release/foo`) fails the workflow rather than guessing. The stamp reaches
`develop` through the normal release PR — nothing ever pushes to `develop` directly.

It intentionally does **not** touch `AndroidBundleVersionCode` — see below.

Two constraints pin this design; both are easy to regress:

- **Never push to `develop`.** It is protected (PR + 1 review) *and* carries the "Unity
  Tests" ruleset. Both are bypassable only by a **repository admin**, and
  `github-actions[bot]` is not one — no `permissions:` grant changes that, because that
  key controls API scope, not rule bypass. The workflow originally bumped `develop` after
  the release PR merged and was rejected with `GH013: Repository rule violations`.
- **Stamp at branch creation, not on the release PR.** A push made with `GITHUB_TOKEN`
  does not trigger workflows. Committing the bump once the PR exists would move the PR head
  to a commit that "Unity Tests" never runs on, leaving the required check stuck on
  *Expected* forever. For the same reason the commit message must **not** carry `[skip ci]`
  — GitHub honours that marker on a PR head commit and would skip `pr-tests`.

Because the stamp now lands *before* the release ships, a release branch carries its own
version. Under the old post-merge design the bump minted the *next* version, so the branch
named `release/0.4` would have shipped the version created when `release/0.3` merged —
release 0.3 in fact went to the stores as `0.2.199`.

## Version Code Rules

`AndroidBundleVersionCode` must be **strictly increasing and globally unique for the
lifetime of the app**. Google Play permanently rejects a code it has seen before, so it
must never be reset. It is owned by the local pre-commit hook (`scripts/bump-version.ps1`),
not by the minor-version bump.

**Store codes (#416).** The committed `AndroidBundleVersionCode` (N) is a counter, not the code a
store sees. Each build uploads `N x 10 + variant` (dev 0, QA 1, production 2) as the Android
versionCode and the iOS `CFBundleVersion`, so the dev and production builds of one commit never
collide, and every build of a later commit is above every build of an earlier one. `BuildScript`
sets the store code for the build only and puts N back afterwards. The switch on 2026-12-01 jumped
the uploaded codes from N (571) to N x 10 (5720+); Play's limit is 2,100,000,000.

`scripts/check-version-code.py` enforces this. It authenticates with the Google Play
service account, lists every uploaded bundle's version code (read-only — it opens an edit
and deletes it, never commits), and fails unless N x 10 is greater than the Google Play
maximum and N is greater than the committed code on the base release branch tip
(`scripts/test_check_version_code.py`). It runs as a
**pre-merge check** on PRs into `release/**` (`pr-tests.yml`) — a red check tells you to bump
the code before merging.

The Play upload in `release-internal.yml` is the final backstop: if a duplicate code somehow
reaches it (e.g. two PRs merged back-to-back without the guard re-running), Google Play
rejects the upload, so a bad code can never silently ship. Recover by pushing a one-line
`AndroidBundleVersionCode` bump. To close that window entirely, enable branch-protection
"Require branches to be up to date before merging" on `release/**` so stale PRs must rebase
and re-run the guard (needs GitHub Pro on private repos).

## 1. Self-Hosted Runner (Windows build machine)

The build and test jobs run on your local machine to avoid consuming GitHub Actions cloud minutes.

1. Go to: **GitHub repo → Settings → Actions → Runners → New self-hosted runner**
2. Select **Windows** platform
3. Follow the download + configure instructions shown
4. When prompted for labels, use: `self-hosted,windows,unity`
5. Install as a Windows service so it starts automatically:
   ```powershell
   .\svc.cmd install
   .\svc.cmd start
   ```
6. Set the `UNITY_PATH` environment variable on the runner machine if Unity is not installed at the default path:
   ```
   C:\Program Files\Unity\Hub\Editor\6000.3.30f1\Editor\Unity.exe
   ```
   To set permanently: System → Advanced system settings → Environment Variables → add `UNITY_PATH`.
   Restart the runner service afterwards (services only read env vars at start).
   `build-android.ps1`, `sign-aab.ps1` and `test-local.ps1` all honour it.

   Gotcha: newer Unity Hub versions install as `...\Editor\6000.3.30f1-x86_64\`. Either rename
   the folder to the plain version (then re-add it in Hub via **Locate**) or set `UNITY_PATH`.
   A build log whose "Register platform support module" lines list only `WindowsStandalone`
   means CI is running an editor without Android support ("build target was unsupported").
7. Add Windows Defender exclusions for `C:\actions-runner\_work` and the Unity editor folder.
   IL2CPP writes thousands of object files; real-time scanning each one slows builds 2-3x.

### Warm Library between Android builds

A cold Android build is ~11 min of asset import plus 60-90 min of IL2CPP C++ compile on this
machine. Unity caches both in `Library/`, but every checkout's `git clean -ffdx` deletes it (and
`pr-tests.yml` shares the same workspace). So the release workflows run
`scripts/ci-library-stash.ps1`: **Save** (`if: always()`) moves `Library/` to
`<RUNNER_WORKSPACE>\_library-stash\<internal|prod|qa>` after the build, and **Restore** moves it
back before the next one. Same-volume moves are instant. Expect the first build after a fresh
runner (or a deleted stash) to be slow; `build-android.ps1` allows 150 min for that. Delete the
stash folder to force a cold build.

`pr-tests.yml` uses the same script with its own stash, `_library-stash\tests` (editor target,
so it never shares a Library with the Android builds). It replaced `actions/cache`, whose save
step failed on this runner (`gzip: command not found`), so every PR test run cold-imported.

## 2. PR Tests

Edit and play mode tests run directly on the self-hosted runner via `scripts/test-local.ps1`.
No license secrets needed — Unity is already activated on the machine.

### GitHub-hosted fallback (when server-windows is offline)

A `Pick test runner` job (ubuntu-latest) runs first. If no self-hosted runner with the `unity`
label is online, the `Edit Mode Tests` job runs on `ubuntu-latest` instead: game-ci
`unity-test-runner` in Docker, edit and play mode, activated with the same `UNITY_LICENSE`,
`UNITY_EMAIL` and `UNITY_PASSWORD` secrets as the iOS lane, Library in `actions/cache`. It is the
same job either way, so the required `Edit Mode Tests` check keeps its name. A cold hosted run
imports the whole project, so expect it to be slower than the warm self-hosted run.

- **One-time setup:** add a repo secret `RUNNER_STATUS_TOKEN`, a fine-grained personal access
  token for this repository only with **Administration: Read-only** (reading runner status
  needs it; `GITHUB_TOKEN` cannot). Without it the picker warns and uses the self-hosted
  runner, as before.
- **A runner that is online but busy** still gets the job (it queues). The fallback is only for
  a runner that GitHub reports offline.
- **Try the fallback on purpose:** `gh workflow run "PR Tests" --ref <branch> -f runner=github-hosted`
  (`self-hosted` forces the other way; `auto` is the default).
- **Re-run a PR that was stuck while the runner was down:** cancel the queued run and push or
  re-run; the new run picks again.

### Self-Hosted Runner Approval Gate

Because the runner executes PR code on a physical machine, `pr-tests.yml` requires an
explicit approval before the `test` job runs on it. Protections, from outer to inner:

1. **Fork check** — `if: github.event.pull_request.head.repo.full_name == github.repository`
   on both the gate and the `test` job. Fork PRs never reach the runner.
2. **`self-hosted-approval` environment** — a protected GitHub Environment whose only
   protection rule is a required reviewer (the repo owner). The `approval-gate` job is bound
   to it, so it **pauses in "Waiting"** until the owner clicks **Approve** in the PR / Actions
   UI. It runs on `ubuntu-latest`, so the self-hosted machine is untouched while waiting.
3. **Owner bypass** — the gate's `if` includes `author_association != 'OWNER'`, so the owner's
   own PRs **skip** the gate and run immediately. The `test` job depends on the gate via
   `needs` + `always() && (result == 'success' || result == 'skipped')`.

Net behavior:

| PR author | Gate | Tests on runner |
|-----------|------|-----------------|
| Repo owner | skipped | run immediately |
| Any other same-repo author | waits for owner approval | run only after **Approve** |
| Fork | n/a (blocked by fork check) | never |

This applies to **all** PRs that hit the runner (`develop`, `main`, `release/**`, `integration/**`) — the gate
has no branch filter. The `version-guard` job is unaffected; it runs only on `ubuntu-latest`.

**One-time setup** (already done; recreate if the environment is deleted):

```bash
# Add the owner (user id from `gh api users/<login> --jq .id`) as required reviewer.
gh api -X PUT repos/<owner>/<repo>/environments/self-hosted-approval \
  -F "reviewers[][type]=User" -F "reviewers[][id]=<owner-user-id>"
```

Or in the UI: **Settings → Environments → New environment → `self-hosted-approval` →
Required reviewers → add yourself**.

**Defense-in-depth (settings only):** set **Settings → Actions → General → Fork pull request
workflows from outside collaborators** to **"Require approval for all external contributors"**.
This backstops the fork check above for any future workflow edit that drops it.

## 3. Android Keystore Secret

The keystore file is gitignored. Encode it to base64 and store it as a secret.

```powershell
# Run from the project root
$bytes = [System.IO.File]::ReadAllBytes("secrets\user.keystore")
[System.Convert]::ToBase64String($bytes) | Set-Clipboard
```

Add to GitHub Secrets:
- `ANDROID_KEYSTORE_BASE64` — paste the base64 string from clipboard
- `ANDROID_KEYSTORE_PASS` — keystore password
- `ANDROID_KEY_ALIAS` — `mobile-idle-builder`
- `ANDROID_KEY_PASS` — key password

## 4. Google Play (Internal Testing)

1. In **Google Play Console**: ensure the app has at least one release in any track (required to use the API)

2. Create a service account:
   - Google Play Console → Setup → API access → Create new service account
   - Link to a Google Cloud project → Create key (JSON type)
   - Grant the service account **Release manager** permission in Play Console

3. Add to GitHub Secrets:
   - `GOOGLE_PLAY_JSON_KEY` — paste the full JSON content of the service account key file

This same service account is used by both the internal upload and the version-code guard.

## 5. iOS / TestFlight

The iOS lane (`release-ios.yml`) runs on **GitHub-hosted** runners (not the self-hosted
Windows machine -- iOS archiving requires macOS) on every PR merged into `release/**`, or by hand
with `gh workflow run "Release iOS" --ref release/<x.y>`. It keeps the macOS job small by
splitting the work, following GameCI's recommended iOS flow:

1. **`build` (ubuntu-latest)** -- `game-ci/unity-builder` v6 (pinned by SHA) generates the Xcode project.
   Unity activation works here via the Docker image (Personal license). Output is uploaded
   as the `ios-xcode-project` artifact. The `unityci/editor` image series is pinned with
   `containerRegistryImageVersion` (`4`, also in pr-tests.yml; a whole number, since `4.0.0` becomes `ios-NaN`): the action's default `3` has no
   images for Unity 6000.3.30f1. After a Unity upgrade, check Docker Hub has
   `ubuntu-<version>-ios-<series>` before merging.
2. **`release` (`xcode-27` runner, Xcode 27.1)** -- downloads the artifact, checks the generated Info.plist
   has a `UIApplicationSceneManifest` (iOS 27 SDK apps without one do not launch), and runs
   `scripts/archive-upload-ios.sh`: `xcodebuild archive` + `-exportArchive` +
   `xcrun altool --upload-app` to TestFlight. Signing is **automatic / cloud-managed**
   via an App Store Connect API key (`-allowProvisioningUpdates`) -- no `.p12` or
   provisioning profile to manage.

> Cost note: the repository is public, so standard GitHub-hosted runners (`ubuntu-latest`,
> `macos-latest`) are free and unlimited (checked 2026-11-30 in GitHub's "Choose the runner for a
> job" docs). Larger runners (`-large`, `-xlarge`) are billed even on public repos: don't switch
> to one. If the repo goes private, macOS minutes draw from the plan's included compute at
> about 10x the Linux rate. The Free plan allows 5 concurrent macOS jobs, and macOS jobs can
> wait to start at busy times.

### CocoaPods: who owns the Podfile

**The Mobile Dependency Resolver (EDM4U) owns the Podfile. Never write it yourself.**

EDM4U collects every `<iosPod>` across the `*Dependencies.xml` files and generates the
Podfile at `PostProcessBuild` order **40**. `archive-upload-ios.sh` then runs `pod install`
on the macOS runner and archives the `.xcworkspace`. Today that means three pods:

| Pod | Declared in |
|-----|-------------|
| `GoogleSignIn` | `Assets/GoogleSignIn/Editor/GoogleSignInDependencies.xml` |
| `IronSourceSDK` | `Assets/LevelPlay/Editor/IronSourceSDKDependencies.xml` |
| `IronSourceUnityAdsAdapter` | `Assets/LevelPlay/Editor/ISUnityAdsAdapterDependencies.xml` |

EDM4U already emits `platform :ios` (from the PlayerSettings deployment target) and
`use_frameworks! :linkage => :static` — its default since 1.2.170 — so a hand-written
Podfile adds nothing and can only lose pods.

`IOSGoogleSignInPostProcess` used to overwrite the generated Podfile with a
GoogleSignIn-only one at order 100. That silently deleted both IronSource pods and the
archive died on the macOS runner half an hour later with `'IronSource/LPMAdInfo.h' file not
found`. If you must modify the Podfile, **append** to it between orders **40 and 50** (the
window EDM4U documents), after generation and before `pod install`.

`IOSPodfileVerifier` (order 45) now guards this: it re-reads the `<iosPod>` entries from the
`*Dependencies.xml` files and fails the build if any of them is absent from the generated
Podfile, so a dropped pod fails the quick Ubuntu job with the pod named instead of the
half-hour macOS one.

EDM4U is now Unity's `com.unity.external-dependency-manager` package (it replaced the bundled
Google DLLs with LevelPlay 9.7.1). Keep **Swift Package Manager Integration** off in
Project Settings > External Dependency Manager > iOS Resolver. The package turns it on by
default, which leaves the two IronSource pods out of the Podfile (their XML also declares Swift
packages) and fails `IOSPodfileVerifier`. Builds read the setting from
`ProjectSettings/GvhProjectSettings.xml` (`Google.IOSResolver.SwiftPackageManagerEnabled`);
`ExternalDependencyManagerResolverSettings.asset` is only the copy the settings window shows.
`IosPodSettingsTests` checks both committed files.
CocoaPods gets no new releases since December 2026, so a later LevelPlay SDK may exist only as a
Swift package. Before moving to one, update EDM to 2.2.0 or newer (2.1.1 doesn't embed a Swift
package's own dependencies in the app), and change the verifier and the test.

### Dev console

The TestFlight lane builds with `BuildScript.BuildIOSDevelopment()`, which adds the
`DEVELOPMENT_BUILD` define (dev console and dev tooling, shake to open) without making a
debuggable player, and `DEV_ENVIRONMENT` (UGS development), the same as the Android internal
lane's `BuildAndroidDevelopment()`. `BuildIOS()` is the App Store build (no dev console, UGS
production).

### App Store lane (#416)

`gh workflow run "Release iOS" --ref main -f variant=production` builds `BuildIOS()` from `main`,
archives and uploads it like the TestFlight lane, and adds What to Test notes. It joins only the
groups in the `TESTFLIGHT_PROD_GROUPS` variable (unset: none, though a group with access to all
builds still gets it), skips the development `update.latest.ios` write and the `build/ios/*` tag.
Smoke-test that build in TestFlight, then in App Store Connect add it to the app version and
submit it for review by hand. Once it is live, run Prod Publish Version with `platform=ios`.

### Build number

`BuildScript` sets `CFBundleVersion` to the store code (`AndroidBundleVersionCode` x 10 + variant,
see "Version Code Rules"), so one monotonic counter feeds both stores. There is no
separate pre-merge iOS guard; TestFlight rejecting a duplicate build number is the
backstop (the same role the Play upload plays for Android).

### One-time Unity license (`.ulf`) for game-ci

The hosted Ubuntu runner is not pre-activated, so game-ci needs a Personal license file:

1. Add a temporary workflow step (or run the `game-ci/unity-request-activation-file@v2`
   action) to produce a `Unity_v6000.x.alf` file; download it from the run artifacts.
2. Go to <https://license.unity3d.com/manual>, upload the `.alf`, and download the
   returned `Unity_v6000.x.ulf`.
3. Paste the **entire contents** of the `.ulf` into the `UNITY_LICENSE` secret.
4. Also set `UNITY_EMAIL` and `UNITY_PASSWORD` (your Unity ID) -- game-ci Personal needs
   all three.

### Apple-side setup (one-time)

In the **Apple Developer** portal:
1. Register the App ID `com.clemtek.mobileidlebuilder` (Identifiers) and enable the
   **In-App Purchase** and **Sign in with Apple** capabilities (plus any other capability the app uses;
   Sign in with Apple: `sign-in-with-apple-setup.md`).
2. Note your **Team ID** (Membership) -> store it as the `APPLE_TEAM_ID` repo *variable*.

In **App Store Connect**:
3. Create the app (My Apps -> +) against that bundle ID.
4. Create an **App Store Connect API key** (Users and Access -> Integrations -> App Store
   Connect API) with the **Admin** role (cloud-managed signing fails with App Manager; see `secrets.md`). Download the `.p8` (one-time) and note the
   **Key ID** and **Issuer ID**.
5. TestFlight: create the tester groups CI hands builds to (see "Tester distribution" below): an
   **internal** group (App Store Connect users, no review) and an **external** group for beta testers
   (anyone with an email or the public link). Fill in **Test Information** (beta app description, feedback
   email, contact details) once, or the external group's Beta App Review submission is refused.
6. For IAP testing: sign the Paid Apps agreement, create the IAP products, and add a
   Sandbox tester.

### iOS GitHub secrets / variables

| Name | Kind | Source |
|------|------|--------|
| `UNITY_LICENSE` | secret | contents of the `.ulf` (steps above) |
| `UNITY_EMAIL` | secret | Unity ID email |
| `UNITY_PASSWORD` | secret | Unity ID password |
| `APP_STORE_CONNECT_KEY_ID` | secret | ASC API Key ID |
| `APP_STORE_CONNECT_ISSUER_ID` | secret | ASC API Issuer ID |
| `APP_STORE_CONNECT_API_KEY_P8` | secret | base64 of the `.p8` (`base64 -i AuthKey_XXX.p8 \| pbcopy`) |
| `APPLE_TEAM_ID` | **variable** | Apple Developer Team ID |
| `TESTFLIGHT_GROUPS` | **variable** | TestFlight group names, comma separated, e.g. `Internal,Beta` (#647) |
| `TESTFLIGHT_PROD_GROUPS` | **variable** | groups for production builds (`variant=production`); optional (#416) |

## 5a. Tester distribution (#647)

Every build that reaches a store goes to its testers with notes and gets a git tag.

| | Android (`release-internal.yml`, every merge into `release/**`) | iOS (`release-ios.yml`, every merge into `release/**`) |
|---|---|---|
| Testers | Play **internal testing** track: one email list holding the dev group and the beta testers (up to 100) | TestFlight groups named in `TESTFLIGHT_GROUPS` (now "Internal Tests" only; the external group comes with the develop lane) |
| Notes | Play release notes, `whatsnew/whatsnew-en-US`, 500 characters | "What to Test", en-US, 4,000 characters |
| Review | none on the internal track | Apple's Beta App Review for the **external** group, on the first build of each version (about a day); internal testers get it as soon as processing ends |
| Tag | `build/android/<version>` on the release-branch merge commit | `build/ios/<version>` on the same release-branch merge commit |

Beta testers get every build, not only promoted ones (decided 2026-11-29). iOS moved from develop to release merges
on 2026-11-30 (macOS runners are free on this public repo).

**Notes** come from `docs/what-to-test.md` (what testers should try; the Discord beta post uses it too) plus a last
line `Build <version> (<build number>), commit <sha>`; `scripts/whats_new.py --tester` writes them and cuts long notes
on a whole line, so keep the file under 450 characters for Play. Blank tester notes fall back to `docs/whats-new.md`,
the player text of the in-game what's-new card. Production uses `--store`, which only ever reads the player text.
Both files are rewritten by hand in the PR into `release/**`. The "Tester notes reminder" step in PR Tests
(`scripts/ci/check_tester_notes.py`) warns, without failing, when a PR changes the game but not the tester notes.

**iOS distribution** runs in its own `distribute` job on ubuntu, after the macOS upload, so waiting out App
Store processing (10-30 min, up to 60) is billed at 1x. `scripts/ios/testflight_distribute.py` uses the same App
Store Connect API key: it waits for the build to be `VALID`, sets What to Test, adds the build to each named
group (an internal group with "access to all builds" already has it and is skipped), and submits for Beta App
Review when a group is external (an "already submitted / approved" reply is logged, not failed). With
`TESTFLIGHT_GROUPS` unset the build gets its notes and joins no group; a name that does not exist fails the job
and lists the app's groups. The upload is never undone: add the build to a group by hand in App Store Connect.

**Tags** are lightweight tags made through the API by `scripts/ci/tag_build.py`. A re-run of the same version
leaves the tag alone; tagging never fails a release. To find a tester's build: `git show build/ios/0.6.210`.

**Setup:** create the two TestFlight groups and set `TESTFLIGHT_GROUPS` (Settings -> Secrets and variables ->
Actions -> Variables). For Android, put the dev and beta testers' emails on the internal testing track's email
list in Play Console. Helper tests: `python -m unittest scripts/test_tester_distribution.py` (also run by both
jobs before they use the helpers).

## 6. GitHub Actions Permissions

Ensure the repo allows Actions to create tags, releases, and the version bump commit:
- Settings → Actions → General → Workflow permissions → **Read and write permissions**

## Secrets Summary

Full inventory, blast radius and rotation procedures: `docs/runbooks/secrets.md`.

| Secret | Source | Used By |
|--------|--------|---------|
| `ANDROID_KEYSTORE_BASE64` | base64 of `secrets/user.keystore` | builds |
| `ANDROID_KEYSTORE_PASS` | keystore password | builds |
| `ANDROID_KEY_ALIAS` | `mobile-idle-builder` | builds |
| `ANDROID_KEY_PASS` | key password | builds |
| `GOOGLE_PLAY_JSON_KEY` | GCP service account JSON | internal, QA and Prod Release uploads, version guard, Play Store Listing |
| `UNITY_LICENSE` | contents of the `.ulf` | iOS build and the hosted PR test fallback (game-ci activation) |
| `UNITY_EMAIL` | Unity ID email | same as `UNITY_LICENSE` |
| `UNITY_PASSWORD` | Unity ID password | same as `UNITY_LICENSE` |
| `APP_STORE_CONNECT_KEY_ID` | ASC API Key ID | iOS archive + TestFlight upload |
| `APP_STORE_CONNECT_ISSUER_ID` | ASC API Issuer ID | iOS archive + TestFlight upload |
| `APP_STORE_CONNECT_API_KEY_P8` | base64 of the `.p8` | iOS archive + TestFlight upload |
| `APPLE_TEAM_ID` (variable) | Apple Developer Team ID | iOS build + archive |
| `IOS_SIGNING_CERT_P12_BASE64` / `IOS_SIGNING_CERT_PASSWORD` | fixed Apple Development certificate (`.p12`, base64) and its password; `secrets.md` procedure F | iOS archive (stops a new certificate per run) |
| `UGS_PROJECT_SERVICE_KEY_ID` / `UGS_PROJECT_SERVICE_KEY_SECRET` | key of UGS service account **`ci-project`** (Remote Config Admin, Cloud Save Editor) | Remote Config writes: internal + iOS update prompt, what's new, Publish Game Data; Publish Season (Remote Config + Cloud Save `season_<id>`); reads and pack retirement in Game Data Drift |
| `UGS_CCD_SERVICE_KEY_ID` / `UGS_CCD_SERVICE_KEY_SECRET` | key of **`ci-ccd`** (organization role Cloud Content Delivery API Public Editor) | Publish Game Data: data pack uploads to CCD (#766) |
| `UGS_DEV_SERVICE_KEY_ID` / `UGS_DEV_SERVICE_KEY_SECRET` | key of **`ci-development`** (Cloud Code Editor in development) | internal: Cloud Code deploy |
| `UGS_SYMBOLS_SERVICE_KEY_ID` / `UGS_SYMBOLS_SERVICE_KEY_SECRET` | key of **`ci-symbols`** (Observability Symbols Uploader) | internal, QA + prod: Diagnostics symbol upload (Basic header = base64 of `keyId:secret`, built in the workflow); UGS Key Check |
| `UGS_PROJECT_ID` / `UGS_ENV_ID_DEVELOPMENT` | UGS project / development environment ids | internal: Remote Config + symbol upload |
| `UGS_ENV_ID_PRODUCTION` | production environment id, in the **`production`** GitHub environment | Publish Game Data to production, Prod Publish Version |
| `UGS_ENV_ID_QA`, `UGS_QA_SERVICE_KEY_ID` / `UGS_QA_SERVICE_KEY_SECRET` | qa environment id and the key of **`ci-qa`** | Release QA, Release iOS (qa), Publish Game Data / Dev Broadcast (qa) |
| `RUNNER_STATUS_TOKEN` | fine-grained PAT (Administration: read-only) | PR Tests: is server-windows online |
| `DISCORD_DEV_WEBHOOK` | dev channel webhook URL | Dev Broadcast, Dev Wipe |
| `QA_LANE_ENABLED`, `PLAY_QA_TRACK`, `TESTFLIGHT_QA_GROUPS` (variables) | QA lane switch, Play track, TestFlight groups | Release QA, Release iOS (qa) |
| `DISCORD_BOT_TOKEN` | Foundry Bot token (Discord Developer Portal) | Discord Forum Sync |
| `DISCORD_BETA_WEBHOOK` / `DISCORD_PATCH_NOTES_WEBHOOK` / `DISCORD_STAFF_WEBHOOK` | channel webhook URLs | beta announcement (internal), Discord Announce, failure alerts (all release workflows) |
| `DISCORD_GUILD_ID`, `DISCORD_*_FORUM_ID`, `DISCORD_*_PING_ROLE_ID` (variables) | Discord IDs (Developer Mode > Copy ID) | Discord Forum Sync, announcements |

One UGS service account per job (Unity Cloud Dashboard > Administration > Service accounts); roles, scopes and
rotation are in `docs/runbooks/secrets.md`. After creating or rotating a key, run **UGS Key Check** (it checks each
key's allowed and refused calls, and that each `UGS_ENV_ID_*` secret names the right environment); `scripts/rotate-ugs-key.ps1` does that for you. **Secret Rotation Reminder**
(`secret-rotation-reminder.yml`, Mondays, main only) opens an issue when a UGS key is due, from the
`UGS_ROTATED_<ACCOUNT>` repository variables.

### The UGS CLI in CI

Jobs that call `ugs` (the Cloud Code deploys in Release Internal and Release QA, the pack upload in Publish Game Data, UGS
Key Check) install it with `scripts/ci/install-ugs-cli.sh`: the GitHub release binary, downloaded with the job's own token
and run only if it matches the SHA256 pinned in the script. To upgrade, change `VERSION` and `SHA256` there; the hash is the
asset digest from `gh api repos/Unity-Technologies/unity-gaming-services-cli/releases/tags/v<version>`. If a job fails with
"does not match its known hash", the binary was not run: find out why the release file changed before touching the pin.

The Discord secrets, variables and workflows (`discord-sync.yml`, `discord-announce.yml`, the `discord-alert` jobs) are
set up in `docs/community/discord-server.md` ("Automation"). All of them skip while unset.

## Local Testing

Run Unity edit mode tests locally without triggering CI:

```powershell
.\scripts\test-local.ps1
```

Override Unity path if needed:
```powershell
.\scripts\test-local.ps1 -UnityPath "C:\path\to\Unity.exe"
```

Results are saved to `TestResults\editmode.xml`.
