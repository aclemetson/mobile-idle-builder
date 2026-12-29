# Testing

**Scope:** Test layout, exact runner invocation, and what kind of test each change needs. Read before committing anything.

> Verified against: `deea0a4`, 2026-06-11; file counts refreshed 2026-12-07; EditMode count release/0.8, 2026-12-29 (audit #1060/#1057 fixes). If code contradicts this doc, trust the code and update this doc.

## Layout

| Suite | Location | Assembly | Notes |
|---|---|---|---|
| EditMode (about 340 files) | `Assets/Scripts/Tests/` | `MobileIdleBuilder.Tests` | Pure logic + manually-ticked ECS worlds. Fast. |
| PlayMode (20 files) | `Assets/Scripts/PlayModeTests/` | `MobileIdleBuilder.PlayModeTests` | Scene/service integration (save round-trips, services). |

## Running (the only sanctioned way)

```powershell
.\scripts\test-local.ps1 -TestPlatform editmode
.\scripts\test-local.ps1 -TestPlatform playmode
```

- Default Unity path: `C:\Program Files\Unity\Hub\Editor\6000.3.30f1\Editor\Unity.exe` (override with `-UnityPath`, or the `UNITY_PATH` env var when `-UnityPath` is not passed).
- The script kills orphaned batchmode Unity processes, refuses to run if the editor has the project open, runs `-batchmode -nographics -runTests -testResults TestResults\<platform>.xml`, waits up to 30 min, parses the NUnit XML, exit code 0 = all pass.
- **Never** add `-quit` to a `-runTests` invocation (kills Unity before results are written). **No results XML = the run did not happen** — check `TestResults\unity-<platform>.log`, do not assume pass (CLAUDE.md rules).
- CLAUDE.md mandates the FULL suite (both platforms) before commit. `test-local.ps1` defaults to `-TestPlatform editmode`, so run it again with `-TestPlatform playmode`. The `commit-unity` skill (if installed) wraps test → commit → push → PR.

## Pattern tests to copy

| When you write... | Copy |
|---|---|
| ECS system test (manual world tick) | `Assets/Scripts/Tests/ProductionSystemTests.cs`, `PrestigeSystemTests.cs` |
| Pure calculator/service logic | `Assets/Scripts/Tests/PremiumShopCalculatorTests.cs`, `OfflineCollectionServiceTests.cs` |
| SO/data integrity after import | `Assets/Scripts/Tests/SOSchemaTests.cs`, `RecipeValidationTests.cs`, `ItemBalanceTests.cs` |
| Save round-trip / legacy load | `Assets/Scripts/PlayModeTests/SaveSystemTests.cs` |
| Service with save interaction | `Assets/Scripts/PlayModeTests/AchievementServiceTests.cs`, `AchievementResetTests.cs` (UTC period resets), `ResearchServiceTests.cs` |

## What to test per change type

| Change | Required tests |
|---|---|
| `game_data.json` content | EditMode data-integrity (extend `RecipeValidationTests`/`ItemBalanceTests` if new invariants) + JSON parses |
| New save field | PlayMode round-trip + legacy-load (missing field → default) |
| New ECS system/component | EditMode manual-world test of the core rule |
| New service | EditMode unit if pure; PlayMode if it touches SaveManager/scene |
| UI panel | `HUDControllerTests.cs` pattern for wiring; manual visibility check in editor (tests can't catch clipping) |
| Timed/reset logic | Copy `AchievementResetTests.cs` — inject timestamps, never sleep |

## AI playtests (exploratory, not a gate)

`Playtests/README.md` covers agent-driven play sessions in the Editor via MCP for Unity: briefs, fixtures and reports. The runtime side is `Assets/Scripts/Playtest/` (editor and dev builds only): `PlaytestDriver` injects taps and drags through a virtual Input System mouse, `PlaytestState` and `PlaytestUi` read game and HUD state. MCP tools live in `Assets/Scripts/Playtest/Editor/` (its asmdef compiles only when `com.coplaydev.unity-mcp` is installed). Findings that matter should become regression tests here. Scenario briefs `stability-sweep`, `casual-idler`, `active-grinder` and `whale-speedrun` run from a full wipe; the timed ones record milestone timings in player time to `Playtests/benchmarks/` (compare with `python scripts/benchmark-report.py`). `PlaytestBenchmarkTests` covers milestone detection and `GameClock`.

## Gotchas

- `SingletonMonoBehaviour` logs an error on duplicate instances, which NUnit treats as failure — tests use the established setup/teardown patterns in existing service tests; copy them rather than instantiating singletons ad-hoc.
- Tests never touch the real save. A namespace-less `[SetUpFixture]` in each test assembly (`TestSaveDirectory.cs`) points `LocalSaveService.SaveDirectoryOverride` at a temp folder for the whole run, so `save.json` and every sidecar file (settings, recipe knowledge, cached flags) resolve there. Before this, `SaveWipeTests` overwrote and deleted the real files and a prestige test wrote through a leaked `SaveManager`, so every run reset Play Mode progress. Build save paths from `LocalSaveService.SaveDirectory`, never `Application.persistentDataPath`; `SaveWipeTests.TestRun_IsRedirectedAwayFromTheRealSaveFolder` fails if the redirect stops running. The per-fixture backup/restore in `SaveSystemTests.cs` still isolates fixtures from each other inside the temp folder.
- Test runs in the open Editor mute `GameLogger` below Error (same `TestSaveDirectory.cs` fixtures); batch mode keeps the full log. To assert on a warning, open `using var _ = new LogLevelScope(LogLevel.Warning);` before `LogAssert.Expect`.
- Tests run against **generated SO assets** — if you changed `game_data.json` and didn't re-import, tests validate stale data.
