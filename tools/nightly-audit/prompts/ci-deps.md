# Focus: CI, build and dependencies (Sunday)

- **Workflows** (`.github/workflows/`): steps that can silently pass (missing `set -e`, `continue-on-error`,
  Unity runs that do not check for a results file), duplicated logic between release workflows, timeouts missing
  on self-hosted jobs, jobs that would collide on the single self-hosted runner, actions not pinned to a SHA.
- **Scripts** (`scripts/`): PowerShell with em dashes, en dashes or curly quotes (they break parsing silently, see
  CLAUDE.md); Python checks that exit 0 on error.
- **Unity packages** (`Packages/manifest.json`, `Packages/packages-lock.json`): Dependabot cannot read these.
  Flag preview or experimental packages in a shipping build, packages that look unused (grep for their
  namespaces), and SDKs pinned far behind. You cannot reach the internet, so judge versions from the lock file and
  changelogs in the repo only; say when a check needs a human.
- **Native SDK config** (`Assets/Plugins/Android`, Gradle templates, `link.xml`): stale entries for removed SDKs.

Owner context: one person runs this project, the runner is `server-windows`, CI is described in
`docs/runbooks/ci-setup.md`.
