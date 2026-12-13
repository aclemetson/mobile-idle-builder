# CLAUDE.md

Project rules for AI coding agents (Claude Code loads this file automatically). Most rules here were added after a real bug or a failed run; see `docs/agents/README.md` for the full context pack and `CONTRIBUTING.md` for the human-facing version.

## Agent Context Pack
- Before implementing anything, read `docs/agents/README.md` and `docs/agents/architecture.md`, then ONLY the deep-dive docs the README routing table names for your task type
- Feature assignments live in `docs/agents/tasks/` — follow the task file's "Required reading" line; do not re-explore the codebase for facts those docs already state
- For balance numbers use the distilled `docs/agents/economy-balance.md`; open `docs/gameplay_loop_data.js` only for specific value lookups (the gameplay-loop HTML/JS/CSS is human-only reference)
- If your change makes any `docs/agents/` doc wrong, update that doc in the same PR (see Maintenance in `docs/agents/README.md`)

## Launch Schedule
- The release plan is `docs/launch-schedule.html` (the `TASKS` array is the source of truth): closed beta 2027-01-18, open beta 2027-02-22, content lock 2027-03-26, Android soft launch 2027-04-05, global launch 2027-05-27
- Design and scope decisions must fit the schedule: size work to its bar, prefer the option that keeps the date, and flag anything that would push a critical-path item (research split/pacing -> P6 re-tier -> closed beta -> open beta -> soft launch -> global)
- New features not on the chart are post-launch by default; raise them with the owner before starting instead of slipping them in
- After content lock, only bug fixes, balance changes through cloud game data, and launch ops; no new features
- When a task finishes early or slips, update its dates in `docs/launch-schedule.html` in the same PR and say what moved; a finished task gets `done: true` (crossed out on the page)

## Git Workflow
- All work merges into `develop` only via a release branch (e.g., `release/0.3`) through a PR — never commit directly to `develop` or `main`
- After running tests and committing on a feature branch, open a PR targeting the correct release branch (confirm the target before creating)
- CI runs PR Tests on every PR into develop, main, `release/**` and `integration/**` (see `docs/runbooks/ci-setup.md`); still run the test suite locally before every PR
- The Unity splash screen never ships: `m_ShowUnitySplashScreen` and `m_ShowUnitySplashLogo` stay 0 in `ProjectSettings/ProjectSettings.asset` (`NoUnitySplashTests` fails CI otherwise, and the `NoUnitySplash` build hook turns it off). Before every merge, including integration -> release, check both are 0 on the source branch; never commit a ProjectSettings diff that turns them back on
- For a PR into `release/**` that changes the game, rewrite `docs/what-to-test.md` (what testers should try; sent to TestFlight, Play testing and Discord) and, if players will notice, `docs/whats-new.md` (the in-game card). Leave out features that are switched off on phones
- For a PR into `develop`, review `docs/store/store-listing.md` (and the privacy declarations) against the release and fill in the template's "Store listing" section; for other targets delete that section

## Testing
- Always run the full Unity test suite before committing: `scripts/test-local.ps1 -TestPlatform editmode` and `scripts/test-local.ps1 -TestPlatform playmode`
- Fix any tests that break as a result of your changes, including previously-passing regression tests
- Use the `commit-unity` skill, if installed (it lives outside this repo), for the full test → commit → push → PR workflow

## Media Stays Local
- Only what the game ships lives in the repo, under `Assets/` (and `Packages/`). Concept renders, store/social images, video, audio, Blender files, spreadsheets and other media made anywhere else stay on the machine that made them (proprietary work in progress, and repo size)
- `.gitignore` ignores media extensions outside `Assets/`, and every `renders/`, `out/` and `local/` folder; `scripts/ci/check_media.py` fails the PR if one is tracked anyway. Never `git add -f` media
- Content tools commit their code and templates only; their content (post text, video scripts, footage) goes in the tool's `local/` folder
- Docs link published copies (the studio press kit on clemteksoftworks.com) instead of repo files

## Unity Project Conventions
- Always verify MonoBehaviour subclasses call `base.Awake()` when overriding Awake (recurring source of bugs)
- Check that new components/services are actually instantiated in the scene and serialized fields are wired before declaring done
- When editing files, confirm we're working in the directory Unity is currently reading from (not a stale worktree)
- For ECS+MonoBehaviour code, watch for initialization race conditions between Bootstrap/SubScene and singletons
- For UI/UXML changes: grep the codebase first to confirm which UXML and USS are actually loaded at runtime before editing — avoid editing unused standalone files (e.g., edit `GameHUD.uxml`, not a standalone modal UXML that is never loaded)
- When creating materials, use the URP-appropriate shader (Unlit/Lit) to avoid magenta rendering on Android

## Verification Before Done
- After multi-file edits, run the relevant Unity tests if present
- For UI/UXML changes, verify the element is actually visible and not clipped by parent sizing (zero-height wrappers, wrong CSS class)
- For tutorial/dialogue/JSON changes, validate JSON parses and check the runtime flow end-to-end before reporting success

## Editing Etiquette
- Avoid replace_all on patterns that may match recursively—it has caused stack overflows in this codebase
- When refactoring rotation/port/direction logic, change one convention at a time and verify before chaining further edits

## Scripting / CI
- Never use em dashes (`—`), en dashes (`–`), or curly quotes in PowerShell scripts — they break parsing silently
- Never pass `-quit` to Unity in a `-runTests` invocation — it terminates Unity before tests complete and produces no results file
- Unity batchmode test runs must produce a `-testResults` XML file; if none appears, check the log before assuming tests passed
