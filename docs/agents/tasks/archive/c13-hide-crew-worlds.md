# c13: hide Metallurgy and Engineering behind a remote flag

**Required reading:** `docs/agents/README.md`, `docs/agents/architecture.md`, `docs/agents/feature-flags.md`,
`docs/agents/chemistry-biology.md` (worlds), `docs/agents/testing.md`.
**Status:** done, shipped with the Engineering (crew) world; archived 2026-12-29 (audit #1057). For current behaviour read `docs/agents/crew-world.md`. The status below is history.
**Status at the time:** done on `feat/c13-hide-crew-worlds` (2026-12-08), PR into `integration/engineering`. Follow-up the same day
(owner): the Editor always sees the crew worlds (`#if UNITY_EDITOR`); every Remote Config environment holds the flag
`false`; the two Biology lines that named Metallurgy were reworded (EN + ES).
**Size:** S. **Suggested model:** Sonnet (implement), Opus (review).

## Why

The closed beta (2027-01-18) and open beta (2027-02-22) test the entropy worlds only: Physics, Chemistry and
Biology. Metallurgy and Engineering are being rebuilt as one crew world (the Engineering plan, task c2) and land
for the soft launch. Until then, beta players must never see them. Today Biology's last delivery stages
("Path to Metallurgy") unlock Metallurgy, and Metallurgy's unlock Engineering (`more_world_tasks`).

## What to build

One remote flag, **`engineering.enabled`** (bool, **default `false`**). When it is off, the two crew worlds
(`WorldGate.Metallurgy`, `WorldGate.Engineering`) are hidden:

1. **Flag:** add the key, default, accessor and `All[]` entry in `Assets/Scripts/RemoteConfig/FeatureFlags.cs`,
   following the existing entries.
2. **One rule:** `WorldGate.IsHidden(string worldId)`, true when the flag is off and the id is one of the two
   crew worlds. Add a pure overload `IsHidden(string worldId, bool crewEnabled)` and test that one.
3. **Delivery tasks:** `WorldTasks.All` must leave out task sets whose `worldId` is hidden. This removes the
   Biology "Path to Metallurgy" strip, stops crediting deliveries to it (live: `WorldTaskService.DrainDeliveries`;
   offline: `OfflineCollectionService`), and stops the unlock (`WorldTaskService.UnlockWorldIfComplete`).
   - `All` is cached and `Focus`/`ShownIn` run every frame. Don't allocate per call: keep the raw cached array, and
     rebuild a filtered cached array only when the flag value differs from the one it was built with.
   - Tests set `WorldTasks.All` directly (`internal set`); keep that working. Tests that use crew-world task sets
     (`MultiWorldTaskTests`, `MinePacingTests`) must still pass. They read game data or set `All`, so check each.
   - `WorldTasks.For(worldId)` for a hidden world returns null.
4. **Worlds:** `WorldService.UnlockWorld` and `WorldService.SwitchTo` refuse a hidden world (return false and log
   at Info). The dev console (`WorldVisit`, `DevConsoleController` world commands) may bypass the rule. That is
   fine, but don't break them.
5. **Worlds panel:** `WorldsSubController` must not draw a card, a locked teaser or an "Opens with ..." line for a
   hidden world.
6. **Anything else that names a crew world to the player.** Grep for `world_engineering` (`world_metallurgy` was folded into it in C2a, 2026-12-08),
   `WorldGate.Metallurgy`, `WorldGate.Engineering`, `requiredWorld` and `AllWorlds` in non-test code. Candidates
   found so far: `ResearchPanelSubController` (research tree blocks for the crew worlds), `StatsSubController`,
   `WorldStats`, `PersistentUpgradeService` (prestige-shop tracks tied to a world, such as `furnace_heat` and
   `precision`: hide a track whose world is hidden), `BuildAreaRules`, achievements and notifications (check them).
   Hide each player-facing mention, and list what you changed and what you left (with the reason) in the PR body.
   - The Biology "Early Humans" research description ends "They carry the way to Metallurgy." Leave the data
     alone (it's right once the flag is on). Note it in the PR as a known leftover.
7. **A save that is already in a hidden world** (internal testers, development environment only): no relocation.
   Log one Warning at load if the active world is hidden, so a
   misconfigured environment shows up.

## Not in scope

- No save fields and no migration. The flag only hides; it changes no progress.
- No change to `game_data.json`, the crew sim or the Engineering sandbox.
- Remote Config dashboard keys: the owner creates them (`false` everywhere; the Editor reads it as on). Say so in
  the PR body.

## Acceptance

- [ ] Flag off (the default): a Biology save with every Biology stage done shows no "Path to Metallurgy" strip,
      delivers nothing to it, and never unlocks Metallurgy. The Worlds panel shows Physics, Chemistry and Biology
      only. No research block, shop track or stat names Metallurgy or Engineering.
- [ ] Flag on: everything behaves exactly as today.
- [ ] EditMode tests:
  - `WorldGate.IsHidden` truth table
  - `WorldTasks.All` filtered when off and complete when on, with no allocation on repeat reads (same array
    instance)
  - `WorldService.IsUnlocked`/`PrereqsMet` unchanged
  - one test per hidden UI or shop rule that has a pure helper
- [ ] The full EditMode suite passes through MCP `run_tests` (EditMode only; never PlayMode through MCP). Check the
      console for `error CS` first (stale DLLs pass falsely).
- [ ] `docs/agents/feature-flags.md`: a row in "Shipped flags" and a refreshed "Verified against" stamp.
- [ ] This file's Status line updated.

## Working rules for the implementing session

- Work in the main working copy (the folder the Unity Editor has open) on `feat/c13-hide-crew-worlds`. The Unity Editor has this folder
  open, so use the Unity MCP with `unity_instance` set to the `mobile-idle-builder@...` instance (a second Editor,
  `mobile-idle-builder-labs`, shares the MCP server). Read `mcpforunity://instances` to get the exact name.
- **Do not commit, push or open a PR.** Leave the changes in the working tree for review.
- **Never stage or touch** `Assets/Resources/Fonts/Exo2-Bold SDF.asset` (owner churn).
- Use the Grep tool, not shell `grep`.
- Don't enter Play mode (it overwrites the owner's cloud save).
