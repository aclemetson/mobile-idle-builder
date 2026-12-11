# Feature: Lime Cycle + Acids and Bases (uses for the mined salts)

**Status:** built 2026-12-08 on `feat/chem-lime-cycle` (stacked on #875): `scripts/chemistry_salts.py` writes everything below; Spanish, belt visuals and tests (`ChemistrySaltsTests`) done. Not yet played in the Editor or on device; prestige plan measured (+1%, see "Path to Biology hook"). Owner approved the full scope 2026-12-08. Schedule row `c11` in `docs/launch-schedule.html`.
**Size:** M (2 PRs: data + parser, then hook/pacing/text/visuals; or one PR if it stays small).
**Required reading:** `architecture.md`, `chemistry-biology.md` (Life chemistry, Streams, Storage loops, Cycles), `tasks/feature-chem-cycles.md` (Pricing model), `data-pipeline.md`, `economy-balance.md`, `testing.md`. For belt looks and icons: `visual-design.md` (ionic minerals). Do not re-explore the stream or cycle code; those docs describe it.

## Context

`mineral_salts` (Chemistry, after `phosphorus_chemistry`) unlocks the Halite, Sylvite and Limestone beds, but no recipe, cycle or delivery uses `halite` (NaCl), `sylvite` (KCl) or `limestone` (CaCO3). A player can only mine them and sell them at the Calorimeter (~4k each). This feature gives all three real uses in Chemistry by linking them to the acids the player already makes by then (sulfuric, nitric, phosphoric) and to ammonia, and adds the one thing missing, a strong base: lime.

Decisions (owner, 2026-12-08):
- Stays in Chemistry. No Biology recipes.
- Quicklime and a closed **Lime Cycle** on the existing cycle system.
- **Acid + base -> salt** recipes for every mined salt.
- **Path to Biology hook**: one product becomes a delivery.
- Sodium hydroxide and chlorine gas stay retired (they are refunded on load through `ECSLoadBridge.RetiredItems`; do not reuse their ids or add chlor-alkali electrolysis).
- Solvay process (soda ash, with ammonia recycled) is post-launch: it takes material in and puts product out, which today's cycle rules (nothing used up) do not support.

## New items (`world: world_chemistry`, category `Molecule`, `is_harvested: false`)

| id | Name | Symbol | Made by |
|---|---|---|---|
| `quicklime` | Quicklime | CaO | Calcination |
| `slaked_lime` | Slaked Lime | Ca(OH)₂ | Slaking |
| `hydrochloric_acid` | Hydrochloric Acid | HCl | Salt cake, Saltpeter |
| `sodium_sulfate` | Sodium Sulfate (salt cake) | Na₂SO₄ | Salt cake (byproduct) |
| `calcium_chloride` | Calcium Chloride | CaCl₂ | Limestone fizz |
| `gypsum` | Gypsum | CaSO₄ | Gypsum |
| `bone_mineral` | Bone Mineral (calcium phosphate) | Ca₃(PO₄)₂ | Bone mineral |
| `potassium_nitrate` | Saltpeter | KNO₃ | Saltpeter |
| `ammonium_chloride` | Sal Ammoniac | NH₄Cl | Sal ammoniac |

Next free `item_id` is 241 (max is 240 on 2026-12-08; recheck). Codex entries are short and factual, like the existing ones (e.g. bone mineral: "Calcium phosphate. The hard part of bones and teeth.").

## Recipes

All balance atom for atom (checked by `ChemistryFeedstockTests.EveryChemistryReaction_Balances`, which reads formulas from item symbols). Byproducts go in `byproducts` and leave onto the stream.

**Lime Cycle** (research `lime_cycle`):

| id | Reaction | Building |
|---|---|---|
| `calcination` | CaCO₃ -> CaO + CO₂ (byproduct) | Combustor (it is the kiln) |
| `slaking` | CaO + H₂O -> Ca(OH)₂ | Molecular Synthesizer |
| `carbonation` | Ca(OH)₂ + CO₂ -> CaCO₃ + H₂O (byproduct) | Sabatier Reactor |

Cycle entry in `cycles[]`: `lime_cycle`, "Lime Cycle", "Burn limestone to quicklime, slake it, and let it take the CO2 back (how lime mortar sets).", steps `calcination` x1, `slaking` x1, `carbonation` x1, `loop_target` 4 `limestone` + 4 `water`. Net per trip is zero: the CO2 from the kiln and the water from carbonation stay on the loop.

**Acids and Bases** (research `acids_and_bases`), all in the Compound Synthesizer:

| id | Reaction |
|---|---|
| `salt_cake` | 2 NaCl + H₂SO₄ -> 2 HCl + Na₂SO₄ (byproduct) |
| `limestone_fizz` | CaCO₃ + 2 HCl -> CaCl₂ + CO₂ + H₂O (both byproducts) |
| `gypsum` | Ca(OH)₂ + H₂SO₄ -> CaSO₄ + 2 H₂O (byproduct) |
| `bone_mineral` | 3 Ca(OH)₂ + 2 H₃PO₄ -> Ca₃(PO₄)₂ + 6 H₂O (byproduct) |
| `saltpeter` | KCl + HNO₃ -> KNO₃ + HCl (byproduct) |
| `sal_ammoniac` | NH₃ + HCl -> NH₄Cl |

`slaking` must also run outside a loop (a linear Calorimeter chain feeding the gypsum and bone-mineral recipes), like Water and Ammonia do today. `limestone_fizz` is the only recipe with two byproducts. `RecipeSO.byproducts` is an array, but check that the stream drop and the offline `StreamIdleAnalyzer` handle two. If they don't, extend the code to handle two; don't unbalance the equation to dodge it.

## Research

Both nodes are side nodes off `mineral_salts`, so the main path to ATP stays the same length:
- `lime_cycle`: prereq `mineral_salts`, unlocks quicklime, slaked lime and the three cycle recipes, `"advances_curve": false` (like the other cycle nodes).
- `acids_and_bases`: prereqs `mineral_salts` + `lime_cycle`, unlocks the six acid-base recipes and their items.

Both get `required_world: world_chemistry`, Chemistry branch, the `chem_sulfur_phosphorus` block (or the block `mineral_salts` is in), and a short unlock dialogue (EN + ES): the first says lime is the first strong base; the second says an acid and a base make a salt and water.

## Pricing (as built)

`chemistry_salts.py` prices with the Item Timeline plan's formula at limestone's day (wage ~204/s from `economy_plan.build`), but does **not** add plan rows: a new row in phase c5 moves every later c5 row's day and reprices the game, which `economy_plan.py --check` (CI) would flag. A new product = (inputs - byproducts + wage x craft) / output quantity; salt cake's HCl and sodium sulfate share its value per unit. Cycle steps: `loop_entropy` = wage x craft x 1.5, `heat` = whatever the step's value gain leaves short of one wage (carbonation 16.4k, the others 0). A trip round the Lime Cycle pays 24.5k over 80 building-seconds (1.5 wage). Research: `lime_cycle` 4.48M (1.1x `mineral_salts`), `acids_and_bases` 4.73M, both `advances_curve: false`. Values: quicklime 9.04k, slaked lime 13.6k, HCl and sodium sulfate 8.32k, saltpeter 11.5k, sal ammoniac 19.1k, calcium chloride 28.3k, gypsum 29.8k, bone mineral 68k.

## Path to Biology hook

Add `bone_mineral` x30 to stage `bio_task_3` "Building Blocks" (in `more_world_tasks`, delivered at Chemistry's Calorimeter). New description: "An amino acid, a sugar, a base and bone mineral: the first letters of life's alphabet, and its frame." Stage 3 rather than 2: stage 2 (Acids and Oils) can be finished before `mineral_salts`, while stage 3 already needs `amino_acids`, which comes after it. 30 bone mineral = 90 slaked lime + 60 phosphoric acid.

**Measured 2026-12-08** (`prestige_plan.py --report`, before/after): +0.1-0.2 active h per Chemistry run from run 17; ATP on day 17.3 (was 17.1); the whole plan 343.3 active h / 54.2 days with ads (was 340.0 / 53.7, +1%); every gate still OK. Quantity kept at 30.

This puts `lime_cycle` + `acids_and_bases` on the path to Biology. Rerun `scripts/prestige_plan.py` and check how much later Biology opens. If it's more than a few percent, lower the quantity or the two nodes' prices before changing anything else, and report the before/after days to the owner.

## Code changes

- **`ChemFormula` parses parentheses (done 2026-12-08, ahead of this task).** `Services/ChemFormula.cs` reads `(...)n` and `[...]n` groups, nested too (`StorageTests.ChemFormula_MultipliesGroups_RejectsBrokenOnes`). Every caller goes through it. The Recipes page shows each item's own formula under its name (`RecipeMenu.FormulaText`), so the new items show theirs as soon as their symbols are set.
- Data authored by a new script, `scripts/chemistry_salts.py`, following `chemistry_cycles.py` (`gamedata_edit.GameData`, recipe ids fixed by an append-only `NEW_RECIPE_IDS` tuple, idempotent). Don't edit `chemistry_cycles.py`'s id list. `item_timeline.py` / `apply_item_timeline.py` don't know about later changes (see `chemistry-biology.md`), so edit `game_data.json` and the plan JSON directly through the new script.
- Import, then check that the Recipes panel lists the new recipes only in Chemistry (`WorldGate.RecipeInWorld`) and that the cycle shows in the Cycle Filter's "Use cycle" picker.

## Look and text

- Belt visuals: ionic ones (quicklime, slaked lime, the calcium salts, sodium sulfate, saltpeter, sal ammoniac) as ionic contact clusters, like halite/sylvite/limestone (`visual-design.md`, bond order 0); HCl as a small molecule from PubChem through `scripts/belt_items/build_molecules.py` / `molecules_extra.json`. Icons: MobileIdleBuilder > Generate Molecule Icons.
- Spanish alongside English for every item name, codex entry, research card, dialogue and the stage description (`feature-localization.md`; apply only the keys you translated, then diff `es.json`).

## Verification

- EditMode suite via MCP `run_tests` in the open Editor (never batchmode with the Editor open); `ChemistryFeedstockTests`, `ChemistryCycleTests`, `ChemistryContentTests`, `StreamTests`, `StreamIdleTests`, `StorageTests` stay green. New tests: parser parentheses; Lime Cycle closes (sum of crafts x (out - in) = 0); pay order sink < burn+sink < loop; every new item has a maker and (except end products) a user; every mined salt is an input to at least one recipe; `bio_task_3` lists `bone_mineral`.
- Play check via MCP (back up the save first, see the Play-touches-save note): reach `mineral_salts` (`block` command or dev console), research both nodes, build a Lime Cycle loop with a Cycle Filter set by "Use Lime Cycle", confirm it reports complete and the steps pay `loop_entropy`; run a linear chain Limestone Bed -> Combustor -> Synthesizer -> Compound Synthesizer (bone mineral) -> Calorimeter and see stage 3 count it.
- Update `chemistry-biology.md` (Life chemistry: the salts' uses; Cycles: Lime Cycle; Path to Biology stage 3), this file's Status, the README task index, and the `c11` schedule row (dates, `done: true` when finished).
