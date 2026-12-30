# C1a: manager refund migration (managers out, part 1 of 3)

**Required reading:** `docs/agents/README.md`, `docs/agents/architecture.md`, `docs/agents/save-system.md`,
`docs/agents/analytics.md`, `docs/agents/tasks/archive/crew-c1-managers-removal.md` (the impact map: read sections 1 and
"Owner decisions").
**Status:** done, shipped with the Engineering (crew) world; archived 2026-12-29 (audit #1057). For current behaviour read `docs/agents/crew-world.md`. The status below is history.
**Status at the time:** done 2026-12-08 on `feat/c1-managers-out` (Opus). Deviation: the telemetry event carries only `refund_amount` (sent when the card is dismissed, after the lists are cleared). **Size:** S-M. **Suggested model:** Opus (save safety; a mistake here loses players' ✦ for good).
**Branch:** `feat/c1-managers-out`, cut from `release/0.6`. C1a, C1b and C1c are three sessions on this one branch
and ship as one PR (the impact map's "one PR") into **`integration/engineering`** (owner, 2026-12-08: all
Engineering-plan work goes there, including c13 and C1). It has to reach `release/0.6` before the closed beta
(2027-01-18).

## Owner decisions (2026-12-08)

- **Full refund:** hires plus stars, up to 20,925✦ per save (all 8 hires = 1,395✦, all stars = 19,530✦).
- **How:** lower `prestigeCurrencySpent`, clamped at 0. Lifetime earned stays the same, and Ascension
  (`AscensionRules.cs`, `prestigeCurrency = prestigeCurrencySpent`) stays correct.
- **One-time notice** telling the player what was refunded, and **a telemetry event**.
- **Lost boost:** no compensation in this PR. A balance PR follows C1 (rerun `prestige_plan.py` with managers at 1.0).

## What to build (additive only: nothing is deleted in C1a, and the game still compiles and plays with managers)

1. `Assets/Scripts/SaveSystem/ManagerRetirement.cs`: `public static ManagerRefund Migrate(SaveData save)`, modelled
   on `SiteRetirement.Migrate`.
   - **Hard-coded cost table** (the SOs are deleted in C1b). Hire costs come from `hire_cost_prestige`. Star costs
     come from `star_costs` (index = star tier; reaching tier n paid `star_costs[1..n-1]`... check how
     `ManagerService` charges stars and mirror it exactly, with a test per manager that matches today's
     `ManagerSO` data while it still exists). Copy the values from `Assets/Data/game_data.json` `managers`.
   - Refund = the sum over `hiredManagers` (unknown ids count 0) of hire + stars paid
     (`managerStars`; a missing entry means tier 1, nothing paid).
   - `save.prestigeCurrencySpent = max(0, spent - refund)`.
   - Clear `hiredManagers`, `managerStars` and `managerAssignments`, so it runs once. Record the refund in a new
     `SaveData.managerRefundPending` (long), which the notice reads and clears.
2. **Call it** in `ECSLoadBridge.ApplyLoadedSave`, next to `SiteRetirement`, **before** the line that copies
   `prestigeCurrencySpent` into ECS (about :252).
   - Also check the offline / cloud-reconcile paths: a cloud save chosen after load must be migrated too. Read
     `save-system.md` "Cross-device saves" and the save clobber guard notes.
3. **Keep the legacy fields** (`hiredManagers`, `managerStars`, `managerAssignments`) in `SaveData`, marked
   `// legacy: read once by ManagerRetirement; remove after global launch (2027-05-27)`. Their element types
   (`ManagerAssignmentEntry`, `ManagerStarEntry`) must stay compilable after C1b deletes
   `Components/ManagerAssignmentData.cs`. If they live there, move them next to `SaveData` now.
4. **Notice:** queue a one-time card through `NoticeQueue` (the same path as What's new / Broadcast): "Managers have
   retired. We've refunded {0}✦ you spent on them." Use `Loc.Ui` and add the Spanish line (see
   `tasks/archive/feature-localization.md`). Clear `managerRefundPending` on dismiss. No card when the refund is 0.
5. **Telemetry:** `TelemetryService.RecordManagersRefunded(long refund, int hires)`. Follow an existing Record*
   method, and add the event to `docs/agents/analytics.md` and the UGS event schema doc it names. It respects the
   existing consent + `analytics.enabled` gates.
6. **Tests** (EditMode, `ManagerRetirementTests`):
   - refund maths: one hire, all hires, stars at each tier, unknown ids
   - the clamp at 0
   - the lists are cleared
   - runs only once (a second call refunds 0)
   - a legacy JSON save with the fields present round-trips through `JsonUtility` and migrates
   - Ascension invariant: earned minus spent rises by exactly the refund

## Done when

- [ ] The full EditMode suite passes (MCP `run_tests`, EditMode only; check for `error CS` first).
- [ ] Hand check in the Editor without Play: run `Migrate` via MCP `execute_code` on a copy of a real save (never the
      live save file; see the play-mode-save memory), and print before and after.
- [ ] Committed on `feat/c1-managers-out` (one commit, "feat(c1): refund managers on load"). No PR yet.
