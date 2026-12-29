# C1b: remove managers from the code (managers out, part 2 of 3)

**Required reading:** `docs/agents/README.md`, `docs/agents/architecture.md`, `docs/agents/ecs-patterns.md`,
`docs/agents/ui-toolkit.md`, `docs/agents/data-pipeline.md`, `docs/agents/testing.md`,
`docs/agents/tasks/archive/crew-c1-managers-removal.md` (the impact map: "Order of changes" steps 2-5 and 7 are this task).
**Status:** done, shipped with the Engineering (crew) world; archived 2026-12-29 (audit #1057). For current behaviour read `docs/agents/crew-world.md`. The status below is history.
**Status at the time:** pending (after C1a is committed). **Size:** M-L, mostly mechanical. **Suggested model:** Sonnet.
**Branch:** `feat/c1-managers-out` (C1a is already on it). Don't change `ManagerRetirement` or the legacy save
fields: C1a owns them.

## What to do

Follow the impact map's steps in order. Its line numbers are from 2026-12-07: grep the symbol if a line has drifted.

1. **Consumers** (step 2):
   - `ProductionSystem`, `CollectorSystem`: `outMult` starts at `globalOutputMult`.
   - `PowerGridSystem`: use `DrawEV`.
   - `GridSaveService`:
     - Remove `ReapplyAllAssignments`.
     - In the idle snapshot, drop only the `ManagerService` factor and keep `megaOutputMult`.
     - Remove `CraftIdleSpeed`'s `managerSpeed` parameter.
   - `PrestigeSystem`, `PrestigeRunReset`, `BuildingPlacementController`: remove the manager calls. Leave
     `PrestigeRunReset`'s line for the legacy `managerAssignments` field alone: C1a's migration already cleared it,
     and a plain reset to an empty list is harmless.
   - `HUDBuildingInspectorSubController`: remove the speed-upgrade hook, `AddManagerSection` and `ReadOutputMult`'s
     manager part.
2. **UI** (step 3):
   - `HUDController` references.
   - `GameHUD.uxml`: remove the `btn-managers` tile and `managers-panel`. Grep first to confirm `GameHUD.uxml` is the
     file that's loaded (CLAUDE.md).
   - `TutorialPulseResolver`.
   - `MegastructureSubController`: reword the Ascension note, and update the Spanish string.
   - **Scene:** remove the `ManagerService` component (Services GO) and the `ManagersSubController` component (HUD GO)
     from `Assets/Scenes/GameScene.unity` in the Editor via MCP (`manage_components` remove), then save the scene.
     Do it **before** deleting the scripts, or the scene keeps a Missing Script.
   - Keep `GlyphIcon.Kind.Managers`, because the enum is append-only. Add a `// unused since C1` comment.
3. **Delete** (step 4): `ManagerService.cs`, `ManagerAssignmentData.cs` (C1a moved the save entry types out),
   `ManagerSO.cs`, `ManagerDatabaseSO.cs`, `ManagersSubController.cs`, plus their `.meta` files.
   - **Keep `SfxId.Manager` and its clip.** Deleting an enum member can shift serialized values. Mark it
     `// unused since C1`.
4. **Importer** (step 5, C# side only): `GameDataImporter` manager parts, `GameDataModel` `managers` and
   `ManagerJson`.
   - Delete the generated `Assets/Data/managers/` folder and `Resources/ManagerDatabase.asset` (with their metas).
   - **Leave `game_data.json` alone**: C1c removes its `managers` block. JsonUtility ignores the unknown key in the
     meantime.
   - Re-run Import Game Data via MCP `execute_menu_item`. It often needs a second call: check a generated asset's
     timestamp.
5. **Tests** (step 7):
   - Delete `ManagerServiceTests`, `ManagerDataTests` and `PlayModeTests/ManagerSaveTests`.
   - Delete `ManagerRetirementTests.CostTable_MatchesTheManagerData` (it reads ManagerDatabase; the hard-coded table
     in `ManagerRetirement` is then the only copy). Remove the `ManagerService.Instance?.LoadFromSave()` call next to
     `ManagerRetirement.Migrate` in `ECSLoadBridge.ApplyLoadedSave` (keep the Migrate call).
   - Trim `CollectorSystemTests`, `PowerGridSystemTests`, `PrestigeSystemTests`, `OtherWorldsIncomeTests`,
     `OfflineCollectionServiceTests` and `DrawerTilesTests` as the map says.
6. Finally, grep the whole `Assets/` tree for `Manager` (case-sensitive: `ManagerService`, `ManagerSO`,
   `hiredManager`, `managerStar`, `btn-managers`, `managers-panel`). Only C1a's legacy fields and migration may be
   left, plus unrelated names like `SaveManager` and `UIManager`.

## Done when

- [ ] No compile errors (`read_console`, look for `error CS`), and no Missing Script on GameScene (check with MCP
      `find_gameobjects` / `get_components` on the Services and HUD objects).
- [ ] The full EditMode suite passes through MCP `run_tests` (EditMode only; never PlayMode through MCP).
- [ ] **Don't commit.** Leave the working tree for Opus review. Report the files changed or deleted, the test
      result, and anything that didn't match the impact map.
- Never stage `Assets/Resources/Fonts/Exo2-Bold SDF.asset`. Never enter Play mode.
