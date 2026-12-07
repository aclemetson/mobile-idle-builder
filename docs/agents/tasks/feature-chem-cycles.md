# Feature: Chemistry Cycles + Storage building

**Status:** on develop (2026-12-07); later cycles not yet played. Build history: planned 2026-11-28. Phase 1 (Storage on belts) built on `feat/chem-cycles-1-storage`: `storage` building (id 31, after `surplus_containment`, `scripts/storage_building.py`), `StorageSystem`, `StorageRules`, `ChemFormula`, inspector loop list, save field `storageTargets`, `StorageTests`. Phase 2 (Storage in streams) built on `feat/chem-cycles-2-streams` (stacked on phase 1): mouth delivery, side drop for both ports, bank census, open-overflow sale. Phase 3 (cycle framework, Water + Methane, Feed in, tutorial chapter) built on `feat/chem-cycles-3-cycles`, Editor play-checked 2026-11-28 (loop on its list, loop pay on its two steps only). Phase 4 (Nitrogen, Methanol, Photosynthesis cycles + Photobioreactor) built on `feat/chem-cycles-4-more-cycles` (tests only, no Editor play check of the new cycles). Phase 5 (docs): `data-pipeline.md` (is_storage, cycles, heat/loop_entropy), `save-system.md` (storageTargets), README index, on `feat/chem-cycles-5-docs`. All five phases built 2026-11-28 (PRs #621-#625). **Redesigned 2026-11-29** (PR #633): the Storage is 1x1 and sits on a stream (input, Loop out at 90 degrees, Overflow straight on), its setting counts elements, the loop joins the stream above it, Feed in and the reserve are gone; see `architecture.md` StorageSystem and `chemistry-biology.md` "Storage loops", which supersede the plan below. Not done: an Editor or on-device play of the Methane, Nitrogen, Methanol and Photosynthesis cycles (only the Water cycle tutorial chapter was played); belt loops are not modelled offline.
**Size:** XL (5 PRs, one per phase below).
**Required reading:** `architecture.md`, `chemistry-biology.md` (Streams), `data-pipeline.md`, `ecs-patterns.md`,
`ui-toolkit.md` (inspector), `save-system.md` (BuildingSaveData), `economy-balance.md` (Derived economy),
`testing.md`.

## Context

Chemistry is currently a linear chain: mined H2/O2/graphite/N2 become molecules, and the molecules go to the Calorimeter. The user wants research to guide players into building closed **cycles** (burn methane, split the water, turn the CO2 back into methane, repeat) that earn more than sinking. To keep a loop closed without the sources flooding it, a new **Storage** building (Chemistry only since #783) holds a set amount of material in the loop, tops up any loss, and sends the surplus out a second output to the sink.

Decisions so far (user, 2026-11-28):
- **Pay:** per craft. Each step building on a complete loop pays **1.5 x the cycle's wage x craft time**. A burn step used on its own gets just enough heat to earn about 1x wage. So: sink CH4 < burn + sink the products < run the cycle.
- **Methane return:** a Sabatier reactor (CO2 + 4 H2 -> CH4 + 2 H2O).
- **Loop count:** by elements. The player enters items and numbers; Storage keeps the loop's total atoms on that budget. Physics items have no formula, so there it falls back to counting items.
- **Cycles:** all five below.

## Pricing model

The Chemistry wage comes from the Item Timeline plan (`docs/balance/item-timeline-plan.json`, `scripts/economy_plan.py`: wage(H) = 20 x 2^((H-1)/10) per building-second at active hour H; about 34/s at First Chemistry). Two new recipe fields, both written by the pricing script and never hand-set:

- `heat` (entropy per craft, paid wherever the recipe runs): only cycle-step recipes get it. `heat = max(0, wage x craft - (output value - input value))`, so one building on the step earns about one wage even when its products just go to the sink. Products keep their existing prices: the pricing step skips cycle-step recipes (CO2 is already priced by C + O2, and electrolysis outputs are worth less than water).
- `loop_entropy` (entropy per craft, paid instead of `heat` on a complete loop) = `cycle wage x craft x cycle_wage_multiplier` (game_config, default 1.5). Every recipe named in a cycle gets it, including the existing Water, Ammonia and Methanol recipes. Those keep their normal value when they run outside a loop.

Since the loop sells nothing, each step building earns about 1.5 wage with no feedstock cost, against about 1 wage on a linear chain. A later cycle unlocks at a higher wage, so it takes over from the one before it. Cycle research nodes are `"advances_curve": false`, so adding them does not reprice every later item and research.

First-pass numbers (estimated; the script sets the real ones):

| Cycle (unlocked by) | Steps per loop (craft s) | Loop target | Sink the contents | Burn, then sink | Per loop on a cycle |
|---|---|---|---|---|---|
| 1 Water (`water_cycle`, after `chemistry_lab`) | Water 2 H2 + O2 -> 2 H2O (15) - Electrolysis 2 H2O -> 2 H2 + O2 (15) | 2 H2, 1 O2 | 392 | 890 | ~1.5k |
| 2 Methane (`carbon_cycle`, after `molecular_synthesis`) | Combustion CH4 + 2 O2 -> CO2 + 2 H2O (20) - Electrolysis x2 (30) - Sabatier CO2 + 4 H2 -> CH4 + 2 H2O (30) | 1 CH4, 2 O2 | 1,584 | ~2,260 | ~4.2k |
| 3 Nitrogen (`nitrogen_cycle`, after `nitrogen_fixation`) | Ammonia burn 4 NH3 + 3 O2 -> 2 N2 + 6 H2O (30) - Electrolysis x3 (45) - Ammonia N2 + 3 H2 -> 2 NH3 x2 (144) | 4 NH3, 3 O2 | ~6.7k | ~7.8k (with heat) | ~11.8k |
| 4 Methanol e-fuel (`methanol_cycle`, after `carbonyl_chemistry`) | Methanol burn 2 CH3OH + 3 O2 -> 2 CO2 + 4 H2O (30) - RWGS CO2 + H2 -> CO + H2O x2 (60) - Electrolysis x3 (45) - Methanol CO + 2 H2 x2 (60) | 2 CH3OH, 3 O2 | ~4.9k | above sink | ~11.7k |
| 5 Photosynthesis (`photosynthesis`, after `sugars`) | Respiration C6H12O6 + 6 O2 -> 6 CO2 + 6 H2O (45) - Photosynthesis 6 CO2 + 6 H2O -> C6H12O6 + 6 O2 (90) | 1 glucose, 6 O2 | ~24.3k | above sink | ~49k |

Every step balances atom for atom. The checks: the Methane loop makes 4 H2O and uses 4; the Methanol loop needs 6 H2, which 3 electrolysis crafts supply, along with the 3 O2 the burn uses.

## Data: `cycles` in game_data.json

A new top-level `cycles[]` list: `id`, `display_name`, `description`, `research`, `steps[] {recipe, crafts_per_loop}`, `loop_target[] {item, quantity}`. The importer builds `CycleSO` plus `CycleDatabaseSO` (Resources). It drives the cycle-complete check, the Storage preset, the research card's "Cycle" line, offline income and the tests.

## New content

- Buildings (`world: world_chemistry`, bank layout like the other reaction buildings, with a `flow_draw`): **Combustor** (water-cycle burn uses the existing Water recipe; methane / ammonia / methanol burns, respiration), **Electrolyzer**, **Sabatier Reactor** (Sabatier, and reverse water-gas shift later), **Photobioreactor** (photosynthesis). The Water, Ammonia and Methanol steps stay in their current buildings.
- Recipes: `electrolysis`, `methane_combustion` (the id is mapped to CO2 in `LegacyRecipeIds.cs:70`, so pick a new id such as `methane_burn` or remove that mapping), `sabatier`, `ammonia_burn`, `methanol_burn`, `reverse_water_gas_shift`, `respiration`, `photosynthesis`. Burns put the second product in `byproducts`.
- Research: five off-curve nodes, one per cycle, each opening its buildings and recipes. Each has a short dialogue on unlock, and the first one explains Storage.
- Authored through a script (`scripts/chemistry_cycles.py`, same pattern as `chemistry_streams.py` using `gamedata_edit.GameData`), and added as rows in the Item Timeline plan so `economy_plan.py` prices them.

## Storage building (Chemistry only)

`storage`: `world_chemistry` (was shared until #783: the owner wants it out of Physics and Biology), 2x2. Ports: **Loop in**, **Loop out**, **Overflow out**. The template is the Filter: `isItemFilter` ports in JSON, `BuildingPlacer.AddFilterComponents`, per-side routing through `OutputPortFilter` and `ConveyorSystem.NextFeedItem`, and settings saved like `portFilters`. Storage gets its own `StorageTag`, `StorageTarget` buffer and routing rule instead of the per-item route.

**Layout in stream worlds: no ring streams.** The code accepts a closed ring, but the ring breaks: tiles go dry depending on processing order (`StreamFlowSystem.cs:127`), nothing reaches a mouth, Pass 4 never pulls from the Spring, and `GridSaveService` saves chains only from chain heads, so the ring disappears on reload. The loop is a normal stream drawn in a U instead: Spring, head, the reaction banks, then the mouth back beside the head. Storage sits at the mouth and touches the head:
- **Loop in = the mouth.** `ConveyorSystem.TryPickInput` (`:871`) delivers a tail only to `EntropySinkTag` buildings. Allow `StorageTag` too. With no recipe set, `DecideDeposit` already takes any item up to the cap, and a full Storage lets the mouth sell the item as surplus (`:213`), so the stream never jams.
- **Loop out = side drop onto the stream that ends at this Storage**, beside its head. That uses `StreamSideDrop` (`:635`) with route-aware dropping (it skips `OutputPortFilter` buildings today, `:651`).
- **Overflow out = side drop onto any other stream it touches.** Usually that is a short second channel with its own Spring running into a Calorimeter. If none is touching, overflow is sold at the surplus rate, like an open mouth, so nothing stalls. (No building feeds another directly anywhere in the code, so an adjacent Calorimeter alone is not enough.)
- The inspector warns when the loop stream does not end at this Storage ("Not a closed loop").

**On belts** (Physics, Metallurgy, Engineering): Loop out and Overflow out feed the belt heads in front of them through Pass 4, with a per-port route as the Filter has. The loop belt runs from Loop out through the buildings and back into Loop in.

Settings (inspector, saved in `BuildingSaveData`): up to 4 rows of `{item, count}`, plus a "Use cycle" picker that fills the rows from a cycle's `loop_target`. The panel shows the loop's element budget against what it holds now ("C 1/1 - H 4/4 - O 4/4") and which cycle it detects ("Methane Cycle: complete" or "missing Sabatier Reactor").

Behaviour (a new `StorageSystem`, before `ConveyorSystem`):
1. **Loop region:** everything reachable from Loop out back to Loop in. In stream worlds that is the stream network (`StreamNetworks`) Loop out drops into and whose mouth is this Storage, plus the bank buildings on it. On belts it is the belt and building graph from Loop out forward to Loop in.
2. **Census** (every 0.5 s): add up the atoms of every item on the region's tiles and in its buildings' input, staging and output slots. Items without a formula count as themselves. Storage's own stock is not counted.
3. **Arrivals at Loop in:** if the loop is short of what the item contains, it goes straight back out Loop out. Otherwise it fills the reserve (stock up to the budget, so a leak can be refilled), and anything past that goes out Overflow.
4. **Top-up:** while the loop is short, release from stock first a listed item, then any item whose atoms fit inside the shortfall without overshooting. If nothing fits, wait.
5. **Cycle detection:** the region holds a complete cycle when, for every step of some `CycleSO`, a building on the region has that step's recipe set. Buildings on the region whose recipe is a step of a complete cycle get a `LoopMember` flag, which ProductionSystem reads.

Element formulas: move the private `Atoms(symbol)` from `ChemistryFeedstockTests.cs:54` (subscript map plus the regex `([A-Z][a-z]?)(\d*)`) into a runtime static `Services/ChemFormula.cs`, cached per item id. The test then calls the runtime version.

## Payout

Copy the existing per-craft `ByproductEntropy` payout in `ProductionSystem.cs:198-218`. It adds `x outMult x entropyBoost` to `BaseCurrency`, `AutomationIncome.Total` and `AutomationIncome.Unboosted`. When a craft finishes, a `LoopMember` building pays `loop_entropy`, and otherwise pays `heat` if it has any. Use a fractional carry, like ConveyorSystem's `_surplusCarry` (`:248`), in place of the per-craft `(long)` cast. A small "+e" float shows over the building. The FactoryClock 2x applies naturally, because the pay is per craft.

Offline: both analyzers assume a DAG. `IdleGraphAnalyzer` (Kahn order) gives a loop 0, and `StreamIdleAnalyzer` loses items carried back upstream. So loops are handled analytically before the walk. For each Storage with a complete cycle, the loop runs at the bottleneck rate `min over steps(building rate x flow ratio / crafts_per_loop)`, and its income is that rate x the sum of `loop_entropy` per loop. Its step buildings are then taken out of the normal walk. Feeds into the loop go to Overflow, which is valued as a chain into the sink (or at the surplus rate).

## Chemistry tutorial: the Water cycle chapter

The user asked (2026-11-28) for the Water cycle to be part of the Chemistry tutorial. Today the tutorial (`world_tutorials` -> `tutorial_chemistry`, 13 steps, built by `scripts/chemistry_tutorial_v2.py`) ends after the first water reaches the Calorimeter (`chem_calorimeter`, `chem_flow`). New steps go after `chem_calorimeter`, and `chem_flow` stays the last step:

1. `chem_cycle_intro`: dialogue `chem_tut_cycle`. "Water burned from hydrogen can be split back. Close the loop and it pays every turn, with nothing used up."
2. `chem_research_cycle`: `ResearchUnlocked water_cycle` (pulse `btn-research`).
3. `chem_place_storage`: `BuildingMin storage 1` on a `cells:` glow beside the first stream, so its Overflow drops onto that stream and reaches the Calorimeter.
4. `chem_place_spring_2` and `chem_draw_loop`: a second Spring, then a U-shaped channel from it whose mouth is the Storage. Uses `ConveyorLinked spring -> storage`.
5. `chem_loop_feed`: a Hydrogen Seep, an Oxygen Vent and two Extractors on the loop's bank. This repeats steps the player already did, and it primes the loop.
6. `chem_loop_banks`: a second Molecular Synthesizer set to Water, plus an Electrolyzer (`BuildingRecipeSet` for each).
7. `chem_storage_target`: tap the Storage and pick "Use cycle: Water Cycle". New condition `StorageTargetSet`.
8. `chem_cycle_running`: new condition `CycleRunning water_cycle` (a Storage reports the cycle complete and one step has paid `loop_entropy`). Dialogue `chem_tut_cycle_done` explains that extra gas now leaves through Overflow, and that the loop only tops up losses.

Supporting changes:
- Two new `TutorialSystem` advance conditions: `StorageTargetSet`, and `CycleRunning {cycle_id}`.
- The `chem_grant` reward rises by the cost of `water_cycle`, the Storage, a Spring, two fields, two Extractors, the Synthesizer and the Electrolyzer.
- The fixed layout cells are chosen in the Editor so they do not collide with the v2 layout: Spring (5,11), channel along y=10, banks on y=9, Calorimeter at (9,9).
- Extend the script (a new `scripts/chemistry_tutorial_cycle.py`, or v2 grows) and `ChemistryTutorialV2Tests`.
- `water_cycle` stays a cheap node in `chemistry_entry` so the tutorial never stalls on it. Saves that finished the Chemistry tutorial before this change do not replay it: the new steps sit after a completed flow, so only fresh runs see them. Check this against `TutorialFlows` and `SaveData.worldTutorials`.

## Phases (one PR each, into the current integration branch)

1. **Storage on belts** (Physics/Demon worlds): building, ports, settings and inspector, save/restore, item-count census, overflow, tests.
2. **Storage in streams:** Storage as a mouth receiver (`TryPickInput`), route-aware side drop for Loop out and Overflow, the stream loop region (a U-shaped stream whose tail ends at the Storage), the element census via `ChemFormula`, and the "Not a closed loop" warning, with tests.
3. **Cycle framework plus cycles 1-2:** `cycles` data/SO/importer, `heat` / `loop_entropy` fields and payout, `LoopMember`, the pricing script, Combustor, Electrolyzer and Sabatier Reactor, the Water and Methane cycles, research and dialogues, offline income, and the tutorial's Water cycle chapter.
4. **Cycles 3-5:** Nitrogen, Methanol and Photosynthesis content plus the Photobioreactor, rerun the pricing.
5. Docs: `chemistry-biology.md` (Cycles section), `economy-balance.md`, `architecture.md` (StorageSystem row), the Item Timeline plan, and a task file at `docs/agents/tasks/feature-chem-cycles.md`.

## Verification

- EditMode tests: every cycle balances atom for atom and closes (sum over steps of crafts x (outputs - inputs) = 0); `ChemFormula` parses every Chemistry symbol; the Storage census, top-up, reserve and overflow rules (pure functions, like `StreamRules`); cycle detection; payout picks `loop_entropy` over `heat`; ordering per cycle: sink < burn+sink < one loop; offline loop income equals the bottleneck rate x the loop pay.
- The existing `ChemistryFeedstockTests`, `StreamTests`, `StreamIdleTests` and `StreamNetworkTests` stay green. Run the full suite via MCP `run_tests` (EditMode only, never with batchmode while the Editor is open).
- Tutorial: `tutorial restart world_chemistry`, then play every step through `chem_cycle_running`. Check each glow cell, that no step stalls, and that the grant covers every purchase.
- Play check via MCP (back up the save first): `block fresh chemistry_entry`, build a U-shaped stream for the Water cycle with a Storage, confirm the census holds 2 H2 + 1 O2, then delete an item on the stream and see Storage top it up, see the overflow reach the Calorimeter, and see the entropy rate in the stats panel at about 1.5x wage per step building.
