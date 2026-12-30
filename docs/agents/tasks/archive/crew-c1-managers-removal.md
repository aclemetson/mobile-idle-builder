# C1: removing managers (impact map)

**Status:** done, shipped with the Engineering (crew) world; archived 2026-12-29 (audit #1057). For current behaviour read `docs/agents/crew-world.md`. The status below is history.

Read-only audit, 2026-12-07, against `integration/2026-12-07e`. Paths are repo-relative; line numbers are from that
date. This is one PR: about 34 files deleted, 50-60 modified and 2-4 added. Parent plan:
`feature-metallurgy-workers.md` (phase C1).

## Two findings that shape the PR

**The refund needs the save fields to stay for now.**
- Saves are read with `JsonUtility`, which drops unknown fields on the next save.
- Deleting `hiredManagers`, `managerStars` and `managerAssignments` from `SaveData` loses what was spent, for good
  (cloud saves included).
- So: keep them as legacy read-only fields for at least one release, and refund through a one-off migration.

**Pacing loses a large boost.**
- `scripts/prestige_plan.py` assumes managers give 1.2-1.6x income on runs 3-9 and 2.0x from run 10.
- Live, managers reached 2.8x craft speed (Chronomancer 5★), 8x output (Demiurge 5★) and a draw of 0.2 (Conductor 5★).

## Order of changes in the PR

1. **Migration:**
   - Add `SaveSystem/ManagerRetirement.Migrate(save)`, a copy of `SiteRetirement.Migrate`.
   - Call it in `ECSLoadBridge.ApplyLoadedSave` next to `SiteRetirement` (:222), before :252, where
     `prestigeCurrencySpent` is copied into ECS.
   - It computes the refund from a hard-coded cost table (the SOs will be gone).
   - It refunds by lowering `prestigeCurrencySpent` (clamped at 0), which keeps lifetime earned unchanged. Ascension
     sets `prestigeCurrency = prestigeCurrencySpent` (`AscensionRules.cs:69`), so this stays correct.
   - It then clears the three lists so it runs only once.
   - Tests: the refund maths, clearing, only once, a legacy save with the fields present.
   - Refund amounts from current data: all 8 hires 1,395✦; all stars 19,530✦; at most 20,925✦ per save.
2. **Consumers:**
   - `ProductionSystem` :209-215 and `CollectorSystem` :101-106: `outMult` starts at `globalOutputMult`.
   - `PowerGridSystem` :194-197: use `DrawEV`.
   - `GridSaveService`:
     - :559-561 `ReapplyAllAssignments`: remove.
     - :834-848 idle snapshot: drop only the `ManagerService` factor. The getter also carries `megaOutputMult`
       (megastructure × Quantum Yield × world output), so it must stay.
     - `CraftIdleSpeed` :947-958: loses its `managerSpeed` parameter.
   - `PrestigeSystem` :115, `PrestigeRunReset` :11/:25/:38-39 and `BuildingPlacementController` :594-595: remove the
     manager calls.
   - Inspector, `HUDBuildingInspectorSubController`:
     - the speed-upgrade hook at :869-871
     - `AddManagerSection` :524-589
     - `ReadOutputMult` :1651-1658
   - `IdleGraphAnalyzer` :103 / `StreamIdleAnalyzer` :40/:122: rename the parameter (optional).
3. **UI:**
   - `HUDController` :32/:67/:125/:203/:356/:371/:413/:437/:517-522.
   - `GameHUD.uxml`: the `btn-managers` tile :116-119 and `managers-panel` :275-287.
   - `TutorialPulseResolver` :40.
   - `MegastructureSubController` :147: reword the Ascension note.
   - `GameScene.unity`: remove the `ManagerService` (Services GO) and `ManagersSubController` (HUD GO) components in
     the Editor, not by hand.
   - `GlyphIcon.Kind.Managers` is append-only: keep the member, stop using it.
4. **Delete:**
   - `Services/ManagerService.cs`, `Components/ManagerAssignmentData.cs`, `ScriptableObjects/ManagerSO.cs` (also holds
     `ManagerBonusType`), `ScriptableObjects/ManagerDatabaseSO.cs`, `UI/ManagersSubController.cs`.
   - `SfxId.Manager` + `Resources/Sfx/manager.wav` + `scripts/sfx/recipes.json:1124`: delete all together, or keep
     all (`SfxTests` loops over every SfxId).
5. **Data:**
   - `game_data.json` `_managers_note`/`managers` :27940-27990 (consider bumping `_meta.version`).
   - Importer `GameDataImporter.cs` :42, :72-73, :272-276, :301, :766-805.
   - `GameDataModel.cs` :26, :48, `ManagerJson` ~:503.
   - Generated assets: `Assets/Data/managers/`, `Resources/ManagerDatabase.asset`.
   - Re-run Import Game Data.
6. **Scripts / CI:**
   - `scripts/localization/game_text.py:97` reads `gd["managers"]`: delete the line or `pr-tests.yml:102` fails.
     Re-run it without `--check` to drop the orphan `es.json` keys.
   - `live-ops/pack_fields.json` :113-120 (and the unused `star_*` keys) and `scripts/test_gamedata_pack.py` :28/:75/:86
     (a CI fixture in `publish-gamedata.yml:77`).
   - `prestige_plan.py`: set the manager column to 1.0 (:59-60, :71, the `PLAN` rows, :323/:443/:448/:717/:747/:757/:847/:851).
   - Both HTML templates.
   - Regenerate `docs/balance/prestige-pacing.html`/.xlsx and `docs/testing/prestige-test-plan.html`. Check
     `wall_gates.py` and `pacing_report.py`.
7. **Tests:**
   - Delete `ManagerServiceTests`, `ManagerDataTests`, `PlayModeTests/ManagerSaveTests` (replace with the migration test).
   - Remove `CollectorSystemTests` :153-167 and `PowerGridSystemTests` :320-337.
   - Edit `PrestigeSystemTests` :448-478, `OtherWorldsIncomeTests` :161-189, `OfflineCollectionServiceTests` :563-586
     (rename), `DrawerTilesTests` :13.
   - Then run the full suite and the Python CI checks.
8. **Docs and store:**
   - `economy-balance.md` (:15, :63, :92, :198-213, :254-262).
   - Other agent docs: `ecs-patterns`, `save-system`, `ui-toolkit`, `chemistry-biology`, `data-pipeline`,
     `elements-and-isotopes` :472, `feature-flags` :163, `README` :63-64, task docs.
   - Store copy `docs/store/store-listing.md` :49/:177 ("Hire managers").
   - Playtest briefs `stability-sweep.md:30` and `player-actions.md:47`.
   - `README.md:44`; progression/gameplay HTML docs.

Not touched by managers: analytics, achievements, tutorial/dialogue, daily rewards, IAP, redeem codes, Cloud Code,
Discord, cloud save.

## Risks

- **Live speed and output drop** for current players. The live output factors left: Quantum Yield, megastructure,
  world shop tracks, Biology genes.
- **Brownout on update:** grids sized around PowerDiscount managers go over capacity.
- **Pacing model:** runs 10+ up to about 2x longer. Wall-gate prices were tuned with the boost.
- **Saved idle snapshots** still carry manager multipliers until the next `RebuildIdleSnapshot` (low impact).
- **No migration means the refund is lost for good.**

## Owner decisions needed before C1

1. **Refund ✦ spent on managers?** Full (hires + stars, up to 20,925✦), hires only, or none. If refunding: show a
   one-time notice, and add a telemetry event (none exists)?
2. **How to refund:** lower `prestigeCurrencySpent` (recommended) or raise `prestigeCurrency`.
3. **Make up for the lost boost?** Buff Quantum Yield / Assembly Line / megastructure, raise `prestige_currency_scale`,
   add generator eV for the lost PowerDiscount, or accept slower pacing.
4. **How long to keep the legacy save fields:** one release, or longer?
5. **Keep or delete:** `GlyphIcon.Kind.Managers`, `SfxId.Manager` + clip, the archive design docs.
6. **Store copy** ("Hire managers"): change it with C1?
