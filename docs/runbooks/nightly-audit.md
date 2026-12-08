# Nightly audit (Claude Code)

`.github/workflows/nightly-audit.yml` has Claude Code read the code every night at 08:17 UTC, one focus per weekday.
It reports and never changes code. Tools and prompts live in `tools/nightly-audit/`.

**What starts it.** GitHub's own `schedule` trigger is best effort: under load it fires hours late or not at all
(2026-12-07's run started 13 hours late, 2026-12-08's never started, and the 20-minute Discord Forum Sync ran only
2 or 3 times a day). So the Discord Cloudflare Worker (`scripts/discord/broadcast-worker`, cron trigger `17 8 * * *`)
dispatches the workflow with `scheduled=true`. The workflow's own cron (`17 11 * * *`) is only the backup. Both are
**timer runs** (titled "Nightly Audit (timer)"): the kill switch and the skip-if-unchanged rule apply to them, and a
timer run is skipped when another one already started that UTC day, so the backup never audits twice. A manual run
without `scheduled` always goes ahead. The Worker's dispatches use its `GITHUB_TOKEN` (fine-grained PAT, Actions:
write); if that token expires, the backup cron still runs, just unreliably.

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

1. `plan` picks the focus (or the `focus` input of a manual run), the branch (`ref` input, else the `AUDIT_REF`
   variable, else the newest `release/*`, else `develop`), the model and effort, and whether to skip an unchanged
   branch. It does not run at all on a timer run while `AUDIT_ENABLED` is `false`, and a timer run is skipped when
   another timer run already started that UTC day.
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

### 1. Anthropic access

The Run Claude step signs in with the first of these that is set:

1. **`CLAUDE_CODE_OAUTH_TOKEN` secret: the owner's Max plan (in use since 2026-12-07).** The runs count toward the
   Max plan's usage limits (shared with the owner's own Claude Code use) instead of billing the Console.
   `AUDIT_MAX_BUDGET_USD` still applies: Claude Code enforces it on a subscription login too, so it is the usage cap
   (see Cost). The step unsets every `ANTHROPIC_*`
   credential so nothing reaches the Console. Setup:
   ```
   claude setup-token                       # on the owner's machine; signs in in the browser, prints a long-lived token
   gh secret set CLAUDE_CODE_OAUTH_TOKEN    # paste the token at the prompt (never on the command line)
   ```
2. **Workload identity** (below), billing the Console. The first runs failed with "Credit balance is too low"
   because the Console org has no API credits; it still works as a fallback once credits are bought.
3. **`ANTHROPIC_API_KEY` secret**, billing the Console.

#### Workload identity (no stored key)

This path bills the Claude API (Console), not a claude.ai subscription. It signs in with **workload identity
federation**: each run asks GitHub for an OIDC token (audience `https://api.anthropic.com`, which is why the job
has `id-token: write`) and exchanges it at `https://api.anthropic.com/v1/oauth/token` for a short-lived access
token. Nothing long-lived is stored in GitHub.

1. In the Console, use a workspace for this spend alone (e.g. `nightly-audit`). Its limits are **rate** limits
   (tokens and requests per minute, per model), not a dollar cap; the dollar cap is `AUDIT_MAX_BUDGET_USD` below.
2. Create the federation rule for GitHub Actions and a service account with access to that workspace. **Narrow the
   rule's conditions** to this repository and this workflow on `main` (the token's `repository` and
   `job_workflow_ref` claims, e.g. `aclemetson/mobile-idle-builder/.github/workflows/nightly-audit.yml@refs/heads/main`).
   The repo is public: a rule that matches any workflow or branch lets any workflow the owner pushes mint tokens.
3. Set the IDs as repository **variables** (identifiers, not secrets):
   ```
   gh variable set ANTHROPIC_FEDERATION_RULE_ID --body fdrl_...
   gh variable set ANTHROPIC_ORGANIZATION_ID    --body <org uuid>
   gh variable set ANTHROPIC_SERVICE_ACCOUNT_ID --body svac_...
   gh variable set ANTHROPIC_WORKSPACE_ID       --body wrkspc_...
   ```
4. Delete the Console's `anthropic-wif-test.yml` sample workflow once it has passed; it runs on every push.

**Fallback:** with `ANTHROPIC_FEDERATION_RULE_ID` unset, the job uses an `ANTHROPIC_API_KEY` secret instead (a key
created in the same workspace, `gh secret set ANTHROPIC_API_KEY`).

### 2. Optional repository variables

| Variable | Default | Use |
|---|---|---|
| `AUDIT_ENABLED` | unset (on) | **kill switch**: `gh variable set AUDIT_ENABLED --body false` stops the timer runs (Worker and backup cron); `--body true` (or `gh variable delete AUDIT_ENABLED`) turns them back on. Manual runs still work while it is off |
| `AUDIT_MODEL` | per focus (below) | one model for every focus, overriding the table |
| `AUDIT_EFFORT` | per focus (below) | one effort level (`low` to `xhigh`) for every focus |
| `AUDIT_MAX_TURNS` | `80` | lower to cap a run's length |
| `AUDIT_MAX_BUDGET_USD` | `15` | hard cap per run in API-equivalent dollars (Claude Code `--max-budget-usd`), enforced on the Max plan token as well as the Console paths; 7 runs a week at the cap is $105 at most. The usage cap: see Cost |
| `AUDIT_REF` | newest `release/*`, else `develop` | pin one branch instead |

**Model and effort per focus** (the table in the `plan` job). Every focus runs **Opus 5.5 at Claude Code's default
effort** (owner decision, 2026-12-07); usage is bounded by `AUDIT_MAX_BUDGET_USD` instead of a cheaper model. The
evidence: on docs-drift against the same commit, Opus took 87 turns ($9.16 API-equivalent) and found 16 issues
including two real highs; Sonnet 5.5 at medium took 36 turns ($0.56), found 7, missed both highs and stopped at
"partial coverage". The table stays per focus so one focus can move to another model or effort later.

A busy model falls back to Sonnet 5.5 (`--fallback-model`). To compare models on one focus without touching the
issue: `gh workflow run nightly-audit.yml -f focus=docs-drift -f model=claude-sonnet-5-5 -f effort=high -f publish=false`;
the report is in the run's summary and a 7-day `audit-report-<run>` artifact (`gh run download <run>`); never for
security, which is not printed anywhere public.

**Which branch.** Work lands in a `release/*` branch before `develop`, so the audit reads the newest `release/*`
(version order) while one is open, and `develop` right after a release is merged and none is. The report's header
says which, with the commit. A timer run is **skipped** when that commit is the one its focus last reported on
(the issue body carries it in an `audited-sha` comment), so a quiet week uses nothing; security always runs. Nothing
needs to be pushed nightly for the audit to be useful.

### 3. First runs

Timer runs start once the workflow is on `main` and the Worker is deployed with its cron trigger
(`npx wrangler deploy` in `scripts/discord/broadcast-worker`). Then try one cheap focus by hand and read the issue:
```
gh workflow run nightly-audit.yml -f focus=docs-drift
```
Run `-f focus=performance` once while nobody needs the runner: the first Project Auditor run imports the whole
project for Android (expect 20+ minutes).

## Cost

**On the Max plan token** there is no per-run bill: each run uses part of the owner's Max usage allowance. The
owner's target is **at most 5% of the weekly Max allowance** for the whole audit week. Anthropic does not publish
the allowance in tokens or dollars, and no flag caps a run at a percentage, so the cap is Claude Code's
API-equivalent dollar figure (`--max-budget-usd`, which it enforces on a subscription login; a run over it ends
with `error_max_budget_usd` and still publishes the report it has written). Default: $15 a run, $105 a week at most.
Baseline: docs-drift on Opus 5.5 (2026-12-07) took 87 turns, about 8 minutes, $9.16 API-equivalent.

**Calibrating the 5%.** Each report header shows the run's API-equivalent dollars. Compare a week of those with the
weekly usage meter in claude.ai (Settings > Usage): if the week's runs used X% of the allowance for $Y in total, 5%
is about $(5Y/X) a week, so set `gh variable set AUDIT_MAX_BUDGET_USD --body <that / 7>`. If the runs crowd out
daytime work before then, lower the variable or turn the schedule off with `AUDIT_ENABLED=false`.

**On the Console paths:** Opus 5.5 is $4 per million input tokens and $20 per million output; most of a run is cached input (reading files).
Each report's header shows the turns and the dollar cost of that run, so the real figure is visible from the first
week. Every run stops at `AUDIT_MAX_BUDGET_USD` (default $15), which bounds the month at about 30 times that. A run
that hits the cap still publishes the partial report it has written (the prompt has Claude write it early); raise
the cap if reports keep ending in "Next time" lists that matter. The Console's workspace rate limits only slow a
run down; they do not cap spend.

## Rotation and failure

* **Max plan token:** the step log says "Auth: Max plan token". The token is long-lived (about a year). To rotate it,
  or if it was revoked or expired (the run fails with an authentication error): run `claude setup-token` again,
  then `gh secret set CLAUDE_CODE_OAUTH_TOKEN`. To cut access, revoke the token in claude.ai settings and delete
  the secret; the audit then falls back to workload identity. A run that hits the Max usage limit fails with a
  rate-limit result; it is not retried, and the next night's focus runs as usual.
* **Workload identity:** nothing to rotate. To cut access, disable the federation rule or the service
  account. If the API-key fallback is in use: new key in the workspace, `gh secret set ANTHROPIC_API_KEY`, delete the
  old key; a leaked key can spend up to the workspace limit and nothing else.
* **Token exchange failed:** the Run Claude step prints the API's error type. Usually the rule's conditions do not
  match this run (manual runs from a branch other than `main` carry a different `job_workflow_ref`).
* **No report:** the run fails with "Claude wrote no report"; the Run Claude step prints the result subtype
  (`error_max_turns`, API error) and the cost.
* **Auditor failed:** the audit still runs and says the input is missing; the auditor step prints the last 60 lines
  of the Unity log.
* **Security report not posted:** `DISCORD_STAFF_WEBHOOK` is unset. The run fails rather than publish anywhere public.
