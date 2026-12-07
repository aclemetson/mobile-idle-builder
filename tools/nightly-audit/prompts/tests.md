# Focus: test gaps (Friday)

Tests live in `Assets/Scripts/Tests/` (both test assemblies are editor-only; see `docs/agents/` for the test notes).
You cannot run Unity here, so this is a reading audit.

- Map the risky systems (save/load and migration, economy and prestige math, offline earnings, research gates,
  tournaments, IAP reward granting, redeem codes, localization keys) to the tests that cover them. Report the
  riskiest code with no test, with the specific cases a test should pin (edge values, migrations from old saves).
- Tests that can never fail (no assertion, asserting a constant, swallowed exceptions) or that test a copy of the
  logic instead of the real code.
- Commits in the last 7 days (`git log --since="7 days ago" --stat`) that changed behaviour without touching a test.
- Python checks in `scripts/` that CI runs (`.github/workflows/pr-tests.yml`) and the data they guard: anything
  important in `Assets/Data/game_data.json` that no check covers.

For each gap, sketch the test: name, setup, assertion.
