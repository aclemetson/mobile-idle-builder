# Focus: code cleanliness (Wednesday)

Unity Project Auditor ran on this checkout; compiler warnings for our assemblies are under `CodeCompilerMessage`
in `audit-in/project-auditor.json` (missing file = the auditor job failed; say so and carry on).

Look for code that costs the team time, not style nits:

- **Dead code:** public methods, classes, services and dev console commands with no callers (grep for every use,
  including reflection, UXML bindings, `SendMessage`, Unity event wiring in scenes/prefabs and MCP tools before
  calling anything dead). Obsolete feature flags whose feature shipped. Commented-out blocks.
- **Duplication:** the same logic in two or more places that has started to drift (formulas, save field handling,
  UI row building).
- **Recurring bug patterns from CLAUDE.md:** `Awake` overrides that skip `base.Awake()`; components or services
  that exist in code but are never instantiated or wired; init order races between Bootstrap/SubScene and
  singletons; materials on non-URP shaders.
- **Compiler warnings** worth fixing (unused fields, obsolete APIs, unreachable code), grouped.
- **Leftovers:** TODO/FIXME/HACK notes older than a release, debug logging outside `GameLogger` levels.

For dead code, a finding must name the grep you ran and say "no callers found" honestly.
