# Nightly audit (Claude Code)

`.github/workflows/nightly-audit.yml` has Claude Code read the code every night at 08:00 UTC, one focus per weekday.
It reports and never changes code. Tools and prompts live in `tools/nightly-audit/`.

| UTC day | Focus | Tool input | Report goes to |
|---|---|---|---|
| Mon | security: economy trust, Cloud Code, IAP/ads, secrets, CI; triages open CodeQL alerts | CodeQL alerts | **private** staff Discord channel |
| Tue | performance: hot paths, allocations, mobile asset settings | Unity Project Auditor (Android) | issue "Nightly audit: Performance" |
| Wed | cleanliness: dead code, duplication, CLAUDE.md bug patterns, compiler warnings | Unity Project Auditor | issue "Nightly audit: Code cleanliness" |
| Thu | unused files: unreferenced assets, orphan scripts and docs | `find_unused_assets.py` | issue "Nightly audit: Unused files" |
| Fri | test gaps on risky systems | git history | issue "Nightly audit: Test gaps" |
| Sat | docs drift: `docs/agents/`, `CLAUDE.md`, runbooks vs code | git history | issue "Nightly audit: Docs drift" |
| Sun | CI, build scripts, Unity packages (Dependabot cannot read them) | none | issue "Nightly audit: CI, build and dependencies" |

**What it does not replace.** CodeQL (default setup, weekly), secret scanning with push protection and Dependabot
keep running; they cover known vulnerability patterns and dependency advisories. This audit covers what they
cannot judge.

## How a run works

1. `plan` picks the focus (or the `focus` input of a manual run) and the branch (`ref` input, else the `AUDIT_REF`
   variable, else `develop`).
2. Tuesday and Wednesday: `auditor` runs on `server-windows`. It checks the branch out, adds
   `com.unity.project-auditor` 1.0.2 (it ships with the 6000.3 editor) and `tools/nightly-audit/unity/` to that
   checkout for the run only, runs Unity in batchmode for Android, and uploads `project-auditor.json` (3-day
   artifact). Its Library is stashed as `audit`, apart from the test and build stashes; the first run imports cold.
3. `audit` runs on a GitHub-hosted runner: gathers inputs, builds the prompt (`prompts/common.md` + the focus file +
   owner notes), runs Claude Code with read-only tools plus `Write` for the report and `git log/show/diff/blame`. No
   web access, and the checkout holds no push credentials.
4. The report replaces the body of the focus's issue (label `nightly-audit`); security goes to Discord as a file.

**Answering a report.** Comment on the issue, e.g. `2: intended, the tutorial needs it` or `5: not a bug`. The next
run on that focus reads comments by the repository owner (only the owner: the repo is public) and stops reporting
dismissed items. Close the issue to start the focus fresh; the next run opens a new one.

## Setup (once)

### 1. API key

The audit bills the Claude API (Console), not a claude.ai subscription.

1. Sign in at <https://console.anthropic.com>. Under **Settings > Workspaces**, create a workspace named
   `nightly-audit`, so this spend is separate and capped on its own.
2. In that workspace, set a **monthly spend limit** (start around $150; see Cost below).
3. **API keys > Create key**, workspace `nightly-audit`, name `github-nightly-audit`. Copy it; it is shown once.
4. Store it as a repository secret without it touching your shell history:
   ```
   gh secret set ANTHROPIC_API_KEY
   ```
   (paste at the prompt). Or GitHub > Settings > Secrets and variables > Actions > New repository secret.

### 2. Optional repository variables

| Variable | Default | Use |
|---|---|---|
| `AUDIT_MODEL` | `claude-opus-5-5` | `claude-sonnet-5-5` halves the cost at some loss of judgement |
| `AUDIT_MAX_TURNS` | `80` | lower to cap a run's length |
| `AUDIT_REF` | `develop` | audit the live integration branch instead |

### 3. First runs

Scheduled runs start once the workflow is on `main`. Then try one cheap focus by hand and read the issue:
```
gh workflow run nightly-audit.yml -f focus=docs-drift
```
Run `-f focus=performance` once while nobody needs the runner: the first Project Auditor run imports the whole
project for Android (expect 20+ minutes).

## Cost

Opus 5.5 is $4 per million input tokens and $20 per million output; most of a run is cached input (reading files).
Each report's header shows the turns and the dollar cost of that run, so the real figure is visible from the first
week. If a focus is consistently expensive and quiet, lower `AUDIT_MAX_TURNS` or switch that night's model.

## Rotation and failure

* **Key rotation:** create a new key in the `nightly-audit` workspace, `gh secret set ANTHROPIC_API_KEY`, delete the
  old key. A leaked key can spend up to the workspace limit and nothing else.
* **No report:** the run fails with "Claude wrote no report"; the Run Claude step prints the result subtype
  (`error_max_turns`, API error) and the cost.
* **Auditor failed:** the audit still runs and says the input is missing; the auditor step prints the last 60 lines
  of the Unity log.
* **Security report not posted:** `DISCORD_STAFF_WEBHOOK` is unset. The run fails rather than publish anywhere public.
