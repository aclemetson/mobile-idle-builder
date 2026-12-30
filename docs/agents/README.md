# Agent Context Pack

Layered, token-efficient context for AI coding sessions on this repo. Read this file + `architecture.md` first (always), then ONLY the deep-dive docs the routing table names for your task. Do not re-explore the codebase for facts these docs already state. CLAUDE.md (auto-loaded) holds the workflow rules and recurring pitfalls — it is not duplicated here.

> Verified against: `release/0.6`, 2026-12-08 (routing paths and task index; managers retired in C1; crew trucks C5a); crew world row and `crew-world.md` added 2026-12-09 (C10d, `integration/engineering` at `ecbe986d`); task index, seasons routing row and archived crew briefs: release/0.8, 2026-12-29 (audit #1060/#1057 fixes).

## Routing table

| Your task involves… | Read |
|---|---|
| anything (always) | `architecture.md` |
| items / recipes / buildings / research / new content type / game_data.json | `data-pipeline.md` |
| elements / isotopes / particles / fusion / fission / fissile fields / periodic table | `elements-and-isotopes.md` |
| worlds / tracks / chemistry / biology / organic compounds / a second or third map | `chemistry-biology.md` |
| crew world / Engineering (workers, payroll, trucks, power, wear, heat, the Dyson Sphere, crew tutorial and hints, crew dev commands) | `crew-world.md` first, then `economy-balance.md` ("Crew ..." sections), `save-system.md` (crew fields) and `../testing/engineering-playtest.html` (the checklist). The crew task briefs (`tasks/archive/crew-c*.md`; the C0 spike results stay in `tasks/crew-c0-spike-results.md`) are history: where they disagree with the code or `crew-world.md`, the code wins |
| save fields, persistence, cloud, offline earnings, timed effects | `save-system.md` |
| OS notifications (local reminders), notification permission, Android channels, iOS badge | `notifications.md` |
| HUD, panels, UXML/USS, sub-controllers | `ui-toolkit.md` (research tree tiles and pictures: also `tasks/feature-research-tree-icons.md`) |
| ECS systems, components, authoring, Mono↔ECS, multipliers/bonuses | `ecs-patterns.md` |
| balance numbers, currencies, costs, formulas | `economy-balance.md` (values and research costs are generated: "Derived economy") |
| remote toggles, feature gating, kill-switches, env-specific behavior | `feature-flags.md` |
| live-ops game data packs, Cloud Content Delivery (CCD), balance changes without a build (#530) | `../design/live-ops-game-data.md` + `feature-flags.md` ("Game-data overrides") |
| QA builds, the `qa` UGS environment, external testers, Release QA | `../runbooks/qa-environment.md` + `feature-flags.md` |
| changing balance on a live build (data packs, overrides, rollback, A/B) | `../runbooks/live-ops-data.md` + `feature-flags.md` |
| Social posting (self-hosted Postiz on server-windows, `tools/postiz/`) | `../runbooks/postiz-self-host.md` + `../marketing/studio-brand.md` section 5 |
| marketing, social handles, bios, studio website/email, Clemtek Softworks brand | `../marketing/studio-brand.md` (studio-level) + `../marketing/marketing-plan.md` (Quantum Foundry) |
| telemetry, analytics events, player data collection, balancing dashboards | `analytics.md` |
| privacy consent (first-launch card, Settings > Privacy, GDPR/CCPA, EndUserConsent, ATT) | `analytics.md` ("Player consent") + `../runbooks/levelplay-ads-setup.md` section 5 + `../runbooks/store-privacy-declarations.md` |
| crash/exception reporting, Cloud Diagnostics, debug data to Unity Cloud, symbol upload | `../runbooks/cloud-diagnostics-setup.md` |
| CI secrets, API keys, service accounts, key rotation, a new `secrets.*` in a workflow | `../runbooks/secrets.md` |
| building/structure visuals, procedural meshes, shaders, art direction | `visual-design.md` |
| rewarded ads, ad SDK, LevelPlay go-live | `../runbooks/levelplay-ads-setup.md` |
| PvE tournaments, leagues, player names, item stars, Cloud Code module | `tasks/feature-pve-tournaments.md` + `../runbooks/pve-backend-setup.md` |
| seasons / live events / season pass / season rewards | `tasks/feature-live-events.md` + `save-system.md` ("Seasons") + `notifications.md` (season kinds) + `analytics.md` (season events) |
| player support in the Unity Cloud dashboard (ban, delete, logs), account deletion | `../runbooks/player-support.md` + `tasks/feature-account-deletion.md` |
| redeem codes (Settings > Redeem Code, making codes, `RedeemCode` Cloud Code) | `tasks/feature-redeem-codes.md` + `../runbooks/redeem-codes.md` |
| sign-in providers (Google, Sign in with Apple), account linking | `save-system.md` (Cross-device saves) + `tasks/feature-sign-in-with-apple.md` + `../runbooks/sign-in-with-apple-setup.md` |
| player-facing text, translations, language picker | `tasks/archive/feature-localization.md` |
| any code change (before committing) | `testing.md` |
| AI playtests (agent plays in the Editor via MCP), playtest briefs, fixtures, `playtest_*` tools | `../../Playtests/README.md` |

## Feature assignments (`tasks/`)

Each task file opens with its own Required-reading line and a Status line; update Status when work lands. A task spec is written first (scope, required reading, acceptance criteria), implemented by one session, then reviewed by another before merge.

### Open

| Task | Status | Size |
|---|---|---|
| `tasks/feature-live-events.md` — seasons: tasks, points, free + premium track, relics, cosmetics, Remote Config gates per environment (#642, l4a/l4b/l4) | phase 2 (server points and claims, bands, results card) built 2026-12-23 on top of version 1 (2026-12-22, free track, `season.enabled`); next: Season 1 in the closed beta (l4b), pass (l4) | XL (6 phases) |
| `tasks/feature-worlds-chem-bio.md` — Chemistry & Biology tracks (worlds) | P6 merged (#691-#696); owner hand test pending | XL (5 phases + deferred re-tier) |
| Other languages (p4, follow-up of `tasks/archive/feature-localization.md`) | planned for March, once the UI settles | M |
| `tasks/feature-pve-tournaments.md` — weekly 24h league tournaments (UGS Cloud Code), nicknames, item stars | on develop (phase 6 via #652) | XL (6 phases) |
| `tasks/feature-economy-crystals.md` — server-held Crystals (Cloud Code + Cloud Save balance, checked grants, Google Play receipt checks) behind `economy.enabled` | code complete (PRs #612-#617), rollout pending (settings item + flag) | XL (6 PRs) |
| `tasks/feature-chem-cycles.md` — Chemistry cycles (water, methane, nitrogen, methanol, photosynthesis) + Storage building (Chemistry only, #783), loop pay 1.5x wage | on develop; later cycles not yet played | XL (5 PRs) |
| `tasks/feature-chem-acids-bases.md` — uses for the mined salts: Lime Cycle (quicklime), acid + base -> salt recipes, bone mineral (no longer in Path to Biology stage 3); `ChemFormula` parentheses | on develop (#885, 2026-12-09) | M (1-2 PRs) |
| `tasks/feature-sign-in-with-apple.md` — Sign in with Apple on iOS (#564): link/switch like Google, Settings button, Cloud Code token revocation on account deletion | on develop (#731); device check passed 2026-11-29 | M (2 PRs) |
| `tasks/feature-account-deletion.md` — Settings "Delete account" (store requirement) + Cloud Code `DeleteMyData` | on develop (#731); device check pending | M |
| `tasks/feature-research-tree-icons.md` — research tree as same-size picture tiles + details card under the tree (p15), `ResearchIcons` picture rule, research `icon` field | on release/0.8 (#963), new art included; phone look pending | M (1 wk) |
| `tasks/feature-redeem-codes.md` — Settings > Redeem Code (#569): server-checked codes, once per account on every device, sign-in required, `scripts/redeem_codes.py` | on develop (#760); production module deploy pending | S-M |

### Done (`tasks/archive/`)

Kept as a record of how each feature was specified. They describe the code at the time they landed; for current behaviour trust the code and the deep-dive docs above.

| Task | Status | Size |
|---|---|---|
| `tasks/archive/feature-daily-events.md` — login rewards + daily challenges | done (PRs #54-56) | S |
| `tasks/archive/feature-managers.md` — hireable building managers | done (PR #63); removed in C1 (2026-12) | M |
| `tasks/archive/feature-manager-upgrades.md` — manager star tiers (✦) | done (PR #65); removed in C1 (2026-12) | M |
| `tasks/archive/feature-megastructure.md` — Dyson Sphere endgame project | done (branch `feature/megastructure`) | M |
| `tasks/archive/feature-power-draw.md` — proximity eV power grid (makes PowerDiscount live) | done (feature/power-draw) | M–L |
| `tasks/archive/feature-multi-grids.md` — multiple build sites | done (PRs #58-61) | XL (4 phased PRs) |
| `tasks/archive/fix-341-recipe-switch-outputs.md` — recipe switch moves old-recipe outputs to inventory | done (PR #346) | S |
| `tasks/archive/feature-339-research-effects.md` - research effects (Transportation I = +10% belt speed) | done (PR #347) | M |
| `tasks/archive/feature-302-placement-power-preview.md` - power range while placing a powered building | done (PR #348) | M |
| `tasks/archive/fix-303-tutorial-polish.md` - tutorial polish from the 2026-10-31 playtests | done (PR #349) | S |
| `tasks/archive/fix-mobile-particle-magenta.md` - field particles render magenta on Android (shader variant stripped) | fix applied (release/0.3); pending on-device verification | S |
| `tasks/archive/feature-336a-recipe-names.md` - recipes named after their product, picker method line | done (PR #350) | M |
| `tasks/archive/feature-336b-recipes-tab-grouping.md` - Recipes tab on game_data.json, grouped by item (#287 step 2) | done (PR #351) | M-L |
| `tasks/archive/feature-301-belt-drawing-ux.md` - belt drawing feedback (301a) and router cost (301b) | done (PRs #352, #353) | L |
| `tasks/archive/feature-item-value-readouts.md` - item worth in the Recipes tab and building inspector | done (PR #354) | M |
| `tasks/archive/feature-stats-panel.md` - Statistics menu: automation income/s and idle projection | done (merged) | M |
| `tasks/archive/feature-belt-density.md` - 2 items per belt tile (game_config, adjustable); belts carry 2/s instead of 0.66/s | done (merged) | L |
| `tasks/archive/feature-ignition-rebalance.md` - quarks-to-Carbon craft times + harvester upgrades that actually apply | done (merged) | M |
| `tasks/archive/feature-full-input-autosell.md` - items reaching a full input are sold at the Surplus Brokerage rate | done (merged) | M |
| `tasks/archive/feature-belt-speed-research.md` - Transportation I/II as x2/x4 belt speed tiers | done (merged) | M |
| `tasks/archive/feature-cyclotron-kick.md` - post-Carbon pacing: Foundations ramp + Cyclotron Kick minigame (timed entropy boost + Insight upgrades) | done, testing (merged) | L |
| `tasks/archive/feature-physics-lattice.md` - Physics lattice (scenario D): wider item tree, Deuterium Extractor, stacking, research deliveries | done (#747); closed by the owner 2026-12-11 | L (six steps) |
| `tasks/archive/feature-localization.md` - player-facing text (`Loc.Ui`), language picker, Spanish, translations (f7) | done 2026-12-03 (f7, #705 #712) | L (four PRs) |
| `tasks/archive/feature-metallurgy-workers.md` + `tasks/archive/crew-c*.md`, `c13-hide-crew-worlds.md`, `engineering-world-handoff.md` - the crew world (Engineering), C1-C13 | done, shipped; current reference `crew-world.md` (the C0 spike results stay in `tasks/crew-c0-spike-results.md`) | XL |

Session prompt format: *"Read docs/agents/README.md, then implement docs/agents/tasks/feature-X.md."*

## Maintenance

- Any PR that changes a system covered by a doc here MUST update that doc and refresh its `Verified against` stamp in the same PR.
- If code contradicts a doc, trust the code and fix the doc.
- Line citations are paired with symbol names — if a line number drifted, grep the symbol.
- Task files: update the Status line (pending / in-progress / done — PR #) when work starts/lands.
