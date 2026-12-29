# Feature: Physics lattice (scenario D) - wider item tree, Deuterium Extractor, stacking, research deliveries

**Required reading:** `docs/agents/README.md`, `architecture.md`, `elements-and-isotopes.md` ("The descent"), `economy-balance.md` ("Derived economy", improvement lines), `data-pipeline.md`. Design artifact (trees, planner, Iron map): https://claude.ai/artifact/Pk3Cs3efBxYMwetWX2mSjm (scenario D tab, "Building planner for D", "Iron with every upgrade, on the map").

**Status:** done: L1-L6 shipped (on develop, #747), closed by the owner 2026-12-11; archived 2026-12-29 (audit #1057). The Item Timeline migration in the L1 row (`scripts/apply_item_timeline.py`) is one-shot: do not re-run it. The status below is history.
**Status at the time:** L1-L6 landed on release/0.6 (e.g. `ResearchDeliveries` stage `physics_lattice_l5`, `PhysicsLatticeL2Tests`); owner play test of the whole lattice pending (launch schedule row c6).

## Why

Playtests: Physics past Carbon is "a bunch of Fusion Reactors with Helium branching off". In `game_data.json` every rung after Carbon is `last rung + helium_4` or `last rung + hydrogen`, the descent is one 54-step spallation line (Hg to Co), Iron is the only recipe that joins two branches, and 17 items are sell-only. Scenario D (chosen by the owner 2026-12-05) makes the tree a lattice, makes side elements needed, and gives the player efficiency unlocks that fold long chains.

## What D is (target state)

1. **Burning lattice.** Even rungs fuse two built nuclei (Z adds up): `Mg = C + C`, `Si = O + C`, `S = O + O`, `Ar = Ne + O`, `Ca = Ne + Ne`, `Ti = Mg + Ne`, `Cr = Mg + Mg`. C, O, Ne keep `+ He`. Odd elements keep the `+ H` capture (`capture_*`). Li/Be/B by spallation of C/O: `Li = C + p`, `Be = O + p`, `B = O + n` (each gives back 1 He). Mg..Ar also take 1 Plasma; Ca..Cr and Fe take 1 Tungsten wall.
2. **Parts:** `plasma` (H + photon), `neutron_flux` (2 n + Be, **makes 4**), `tungsten_wall` (W + Mo), `control_rod` (B + Ag).
3. **Fission returns** as the descent's entry points: `U-235 + flux -> Ba + Kr`, `Pu + flux -> Xe + Zr`. Spallation becomes three shorter lines: Tl -> Hg..W, Ba -> Cs..Mo (Ag on the way), Kr -> Br..Co. Spallation and breeding use flux, not raw neutrons.
4. **Photon field** (new `FieldType.Photon`, Harvester `collect_photon`). **No neutron field**: neutrons come from the Nucleon Harvester.
5. **Deuterium Extractor** (new building, 2x3) placed over an up-quark field, a down-quark field and a lepton field; makes Deuterium straight from them (planner assumes 1 s).
6. **Stacking** (new system), three **improvement** lines (reset on prestige, owner 2026-12-05): Fusion Reactor (cap 5), Spallation Chamber (cap 5), Decay Chamber (cap 5; was 6, owner cut it 2026-12-05 because the U chain is five decays). A stack of n folds n same-building steps into one footprint, crafting at 80% of its layers' total time and power (upgrades to 50%).
7. **Research deliveries** (the "packs"): some Physics nodes also need sets of side elements delivered to the Demon (Light: Li, Be, B; Burning: N, F, Na, Al; Deep burn: P, Cl, K, Sc, V; Heavy: Au, Nd, Zr).

Planner result with every upgrade (Fusion 5, Spallation 5, Decay 6 as planned, 5 as built, Extractor, Flux x4): the smallest Iron build is 23 buildings, 117 belt tiles, fits Grid Expansion III (20x20) and makes one Iron every ~6.8 min (bottleneck: the single Helium reactor).

## Design rules (keep runtime simple)

- **A stacked recipe is an ordinary recipe.** `scripts/stack_recipes.py` generates them into `game_data.json` (`stack_of: <base recipe>`, `min_stack: n`) by folding inputs made by the same building, multiplying quantities, keeping every non-folded input (parts, H, flux). `ProductionSystem`, offline `IdleGraphAnalyzer` and the recipe pipeline need no stack logic; only placement, the picker filter and visuals do.
- **A stack is one building entity** with `StackHeight` (saved in `BuildingSaveData`). Placing the same building on top of one raises the height if the matching improvement level allows it, at the normal next-building price. Demolish pops the top layer.
- **Stack efficiency (owner, 2026-12-05):** a stack crafts in 80% of the total craft time of its layers (sum of the folded recipes' times x 0.8) and draws 80% of their total power. Building upgrades (a stack-efficiency upgrade line per stackable building) lower both to 50%. The generator writes the base 80% craft time into the stacked recipe. As built (L3): the efficiency level is baked into `RecipeProcessData.CraftTime` and `PowerConsumer.DrawEV` where those are set (`StackRules.CraftTime` / `DrawEV`), so `ProductionSystem` is unchanged; offline progress uses the recipe's 80% time, as it ignores speed levels too.
- **Reuse buildings** (owner, 2026-12-05): Plasma in the Atom Generator (3 slots), Flux / Wall / Control rod in the Isotopic Manipulator. The only new building is the Deuterium Extractor.
- **Research deliveries reuse the Demon delivery mechanic** (`world_tasks`, `DemonDelivery`, `WorldTasks`), not a new pack item or lab building.
- Item ids stay; recipes keep their ids where the output is the same element (inputs change). New ids only for new recipes.

## Phases (one PR each, all into the live integration branch)

| # | Scope | Code | Est. |
|---|---|---|---|
| L1 | Lattice data: recipes above, parts, Flux x4, fission splits back, three spallation lines, neutron field retired (`collect_neutron` -> `harvest_neutron` save migration). Research reorder: Be/B move into `cno_cycle` (they need O); the descent (`heavy_elements` .. `spallation_*`) moves before `explosive_burning` because Ca..Cr need the Tungsten wall. Update `docs/balance/item-timeline-plan.json`, rerun `apply_item_timeline.py`, `rebalance_curve.py`, `prestige_plan.py`, `economy_plan.py --check`. | data + scripts | 1 wk |
| L2 | Photon field + Plasma; Deuterium Extractor (placement pattern from `NucleonHarvesterMerge`: covers an up, a down and a lepton field; fee rule so neither path is cheaper), research node after `nucleon_harvesting` + `deuterium_synthesis`, after the tutorial's end. | C# + data + art | 1 wk |
| L3 | Stacking core with the Fusion Reactor: `stack_recipes.py`, `StackHeight` component + save, place-on-top in `BuildingPlacementController`, picker filter (`min_stack <= height`), stacked visual + lifted progress bar, 80% time and power with the stack-efficiency upgrade (to 50%), `fusion_stacking` improvement line via `research_tracks.py`. Fusion Reactor input slots 2 -> per-recipe distinct inputs (Fe stack needs 5). | C# + data + art | 2 wk |
| L4 | Spallation + Decay stacking: lines `spallation_stacking`, `decay_stacking`; generator folds spallation steps and decays. | data + small C# | 2 d |
| L5 | Research deliveries: research nodes with `deliveries[]`, research panel shows progress, Demon credits them (survive prestige like world tasks). | C# + data + UI | 3-4 d |
| L6 | Dialogue/hints for the new buildings (EN + ES via `apply_dialogue_edits.py`), codex text, docs (`elements-and-isotopes.md`, `economy-balance.md`, `data-pipeline.md`), launch schedule rows. | data + docs | 2 d |

## Testing

**Data (EditMode, run in CI):**
- `LatticeRecipeTests` (new): each Physics element H..Fe has its D recipe; no rung is `previous + He` past Ne; sell-only items limited to an allow-list (At); every part has at least 2 consumers.
- `StackRecipeTests` (new): every generated stacked recipe equals the fold of its base recipes (inputs x quantities), folds only same-building steps, respects caps, keeps parts; regenerating is a no-op (generator idempotent).
- `FissionDataTests`: restored splits conserve protons (Ba 56 + Kr 36 = 92, Xe 54 + Zr 40 = 94) and gain value.
- `NeutronCaptureTests`: three lines with entry points Tl, Ba, Kr; each step uses flux.
- `FusionLadderDataTests`, `RecipeUnlockOrderTests`, `ProgressionBalanceTests`, `IgnitionRebalanceTests`, `ChemistryFeedstockTests`: update for the new recipes; `RecipeUnlockOrderTests` must stay green after the research reorder.
- Flux recipe outputs 4; `economy_plan.py --check` (CI Balance Checks) green.

**Runtime (EditMode harness in `PlayModeTests`):**
- `StackPlacementTests`: stacking needs the improvement level; height increments and pops; picker lists only `min_stack <= height`; save/load round trip. (Prestige clears every building and the improvement lines together, so no stack ever outlives its research.)
- `StackEfficiencyTests`: a stack of n crafts in 0.8 x the summed layer time and draws 0.8 x the summed power; each upgrade level lowers both; floor 0.5; online and offline agree.
- `DeuteriumExtractorPlacementTests`: valid only over up + down + lepton; fee rule; refuses partial cover.
- Offline: `IdleGraphAnalyzer` earns the same from a stacked recipe as from the online run (one stacked Iron chain), and counts Flux x4.
- Research deliveries: Demon delivery credits a node, survives save/load and prestige.
- Localization test (no English-only text) stays green.

**Play checks (MCP, Editor open, back up the save first):**
- `/playtest first-session`: the tutorial is unchanged up to Carbon (it ends there; `fuse_carbon` stays `3 He`).
- Build the stacked Iron layout from the artifact by script: fits 20x20, Iron reaches the Demon, rate near one per 7 min.
- `/playtest automation-loop` and a stability sweep with a big stacked factory (perf).
- Phone check: stack visuals, tapping a stack, placing on top.
- Research packs (L5): judge the pack sizes in play (balance pass 2026-12-05: Stellar Forge 150 each, Oxygen Burning 60, Explosive Burning 40, Iron Convergence 100; about 10% of the curve's wait for the node, 13-38 min with one base-speed building per element). Note how long each pack holds the node up and whether the side elements are already flowing when the node opens; `research deliver <id>` skips a pack. The Prestige Test Plan cards for runs 7, 10 and 21 list them.
- Stack efficiency prices (balance pass: the building's own speed-upgrade prices, Fusion 4.5K/18K/72K): judge in the same run. Watch power: a 5-high stack at 80% uses ~3.2x the energy per item of the same steps apart (x1.25 at 50%), the owner's 80% power rule; see `scripts/lattice_balance.py`.
- Owner hand playtest of a Physics run to the Silicon gate and one past it; compare with `prestige_plan.py` (current plan: about 12.4 active h over the first three walls).

## Decisions (owner, 2026-12-05)

1. Stacks craft in 80% of their layers' total time and draw 80% of their power; building upgrades take both to 50%.
2. Stacking lines are improvement research (reset on prestige).
3. Caps: Fusion 5, Spallation 5, Decay 5 (6 at first; cut to 5 on 2026-12-05, the U -> Pb chain is five decays).
4. Ca..Cr wait on the descent (Tungsten wall): the L1 research reorder goes ahead.
5. Reuse the Atom Generator (Plasma) and Isotopic Manipulator (Flux, Wall, Control rod).

Still open: stack-efficiency upgrade costs and levels (suggest 80/70/60/50 as 3 levels per building). Not a concern: stacks after prestige, because prestige resets the buildings and the stacking lines together.

## L1 status (2026-12-05)

Written by `scripts/physics_lattice.py --apply` (then `scripts/wall_gates.py`), on `feat/physics-lattice-l1`; EditMode suite green (2945). What differs from the plan above:
- **Plasma moved to L2**: it needs the Photon field. Mg..Ar fuse without it for now.
- **No Helium back from Li/Be/B**: the Item Timeline prices recipes from inputs only and `progression_curve.py` counts byproducts as value, so a returned Helium was paid twice (Lithium became the best earner before the Oxygen wall and cut r1's tuned first-wall runs ~20%). Add it back once the model credits byproducts.
- **No Plutonium split**: bred Plutonium is a Deep Physics item worth ~30x Xenon + Zirconium, so the split would destroy value. Xe and Zr come only from spallation.
- **Spallation lines**: Tl -> Hg..La (24 steps), Ba -> Cs..Rb (19), Kr -> Br..Co (9). The U-235 split opens with `spallation_5`, which also unlocks the Fission Reactor and Krypton.
- **Neutron field**: retired by density 0 at the Actinide Vein instead of a save migration; `collect_neutron` stays so saved fields work until the next prestige.
- **Fusion Reactor** has 3 input slots (Part); **Fission Reactor** 3 inputs (new West and North input ports).
- **Prices**: descent research rescaled by plan share (e.g. `heavy_elements` 2.34M -> 1.56M, `explosive_burning` 1.7M -> 40.7M after `spallation_11` 25.5M); `decay_branches` reprice 4.54M -> 2.92M in `wall_gates.py`. Prestige plan: runs 1-9 unchanged, runs 10-19 0.6-2 h faster, 20+ about 0.2-0.6 h slower.
- Not yet checked in play: a run through the descent with the new order (MCP playtest) and the Fission Reactor's extra input ports on a real map.

## L2 status (2026-12-05)

Written by `scripts/physics_lattice_l2.py --apply` on `feat/physics-lattice-l2` (stacked on L1); EditMode suite green (2958). Owner: test all of L together at the end.
- **Photon field** (`photon_field`, type `Photon`) yields the existing `gamma_photon` (the Fusion Reactor's byproduct), so field and fusion feed the same part. Bought from the Build menu after `mid_elements` (100K, x2 each); listed at density 0 on `site_origin` so the menu knows it. Harvester recipe `collect_photon` (2.5 s).
- **Plasma** = Hydrogen + Gamma Photon in the Atom Generator (5 s, value 145); Mg, Si, S and Ar take one in the Fusion Reactor's Part slot. Item Timeline row before Magnesium; values moved ~+150 on Mg..Ar.
- **Deuterium Extractor** (owner 2026-12-05: 2x3, every tile on a field): `field_layout` rows south first `Lepton,Lepton / Quark,Quark / Quark,Quark`, checked per tile by `FieldLayout` (turns and mirrors with the building; banner "Turn {0} to fit its fields."). Field tiles have no up/down polarity, so the rule is by field type. `extract_deuterium` 1 s, output port at the lepton end, 2000 entropy, new `BuildingStructureKind.DeuteriumExtractor` energy construct.
- **Research `deuterium_extraction`** (moved 2026-12-06, owner: after `cno_cycle`, 370K, 5 min, and the Extractor and Nucleon Harvester now draw power, 40 / 10 eV at Lv1) was first 25K after `fusion_i` only (not after `nucleon_harvesting`): research may never cost less than a prerequisite, and at 236K+ it slowed prestige runs 3-5 by ~45% in `prestige_plan.py`. At 25K runs move +0.03..0.09 h.
- **No merge path** (Harvesters into an Extractor) and so no fee rule: it is bought from the Build menu only.
- Not yet checked in play: placing the Extractor over real fields at each rotation, its construct, buying the Photon field.

## L3 status (2026-12-05)

On `feat/physics-lattice-l3` (stacked on L2); EditMode suite green (2970). Owner: test all of L together at the end.
- **Data:** `scripts/stack_recipes.py` (`--check` like the balance scripts) folds every Fusion Reactor recipe depth first: an input the reactor makes with exactly one plain recipe is replaced by that recipe's inputs (Helium has two recipes and is never folded; parts, H, p, n, Plasma are not reactor outputs). One stacked recipe per height where the fold first reaches that many layers: 57 recipes `<base>_stack<n>`, `stack_of`, `min_stack`, method label "Stack of n", the base recipe's research. Time = 0.8 x quantity-weighted sum of the layers' times (Iron x5: 12 He + 2 Plasma + 2 W-wall + H + Co, 156 s). The script also writes `fusion_reactor` `stack_cap` 5, `stack_effect` `FusionStack` and `stack_efficiency_levels` (0.8 / 0.7 20K / 0.6 80K / 0.5 320K; costs are a proposal, owner open item).
- **Research:** Fusion Stacking I-IV (`research_tracks.py`): 400K x3 after `cno_cycle`, effect `FusionStack` +1 each (heights 2-5), improvement track, reset on prestige. New `ResearchEffectType` values `FusionStack`, `SpallationStack`, `DecayStack` (the last two for L4).
- **Runtime:** `BuildingStack {Height, Level}` on every stackable building (`BuildingPlacer`), saved as `stackHeight` / `stackLevel`. `StackRules` holds the rules (max height, factor, craft time, draw, fallback recipe, spent). Placing a Fusion Reactor on one with room adds a layer at the normal price (`BuildingPlacementController.StackTargetAt`; full stack: "This stack is as high as research allows."). Removing a stack takes the top layer off (refund like one building); a recipe that no longer fits falls back to the tallest stack of the same base recipe, unused inputs sold and outputs moved to the inventory as on a recipe change. Inspector: picker lists each recipe once, at its tallest stack that fits (`StackRules.PickerList`, L4), "Stack: n of m layers", Stack Efficiency upgrade row. New buildings never default to a stacked recipe (`RecipeAvailability.SoleAvailable`). Net worth backfill counts layers and efficiency.
- **Inputs:** no slot change needed: input capacity is per item and crafts larger than the buffer are gathered in `CraftStaging`, so the 5-input Iron stack works with the reactor's 3 ports.
- **Visual:** see L4 (now generic for every stackable kind).
- Tests: `PhysicsLatticeL3Tests`; `FusionLadderDataTests` / `NeutronCaptureTests` now pick the plain recipe; `ResearchTrackTests` lists the line.
- Not yet checked in play: stacking on the grid, the layered construct, the inspector rows, removing a layer, a stack across save/load.

## L4 status (2026-12-05)

On `feat/physics-lattice-l4` (stacked on L3); EditMode suite green (2982).
- **Data:** `stack_recipes.py` `STACKABLE` now holds the Spallation Chamber (`neutron_capture`, cap 5, `SpallationStack`) and the Decay Chamber (`radioactive_containment`, cap 5, `DecayStack`). 245 stacked recipes in all: 57 fusion, 178 spallation (n steps down a line take 1 heavier element + n Neutron flux and give n protons), 10 decay (U -> Th -> Ra -> Rn -> Po -> Pb, n alphas). Efficiency prices follow each line's first price / 20, x4 a level: Fusion 20K/80K/320K, Spallation 250K/1M/4M, Decay 100K/400K/1.6M.
- **Research:** Spallation Stacking I-IV (5M x3 after `spallation_1`, block `metal_descent`) and Decay Stacking I-IV (2M x3 after `heavy_elements`, block `actinide_descent`). **Decay cap 5 (owner 2026-12-05):** the only decay chain is five steps, so the planned cap 6 could never be reached; the owner cut it to 5.
- **Picker:** with 52 spallation recipes a 5-high stack would list ~230; `StackRules.PickerList` shows each base recipe once, as the tallest stack that fits. Adding a layer does not switch the running recipe (the player picks the taller one, so belts are never rerouted unasked).
- **Visual (all stackable kinds):** `EnergyConstructStructure.SetStackHeight` lifts the live construct to the top layer and fills the layers below with still copies of its glowing parts (not the moving nuclei or flyer); a layer rises `Rise(fw, fh)` = 0.4 x the longer footprint side (the 2x2 Decay Chamber 0.8), and the progress bar follows.
- Tests: `PhysicsLatticeL4Tests`; `DecayChainTests`, `NeutronCaptureTests`, `ProgressionBalanceTests` (spallation speed by depth) look at plain recipes only.
- Pacing unchanged (stacked recipes stay out of `progression_curve.analyse`).

## L5 status (2026-12-05)

On `feat/physics-lattice` (all of L1-L4 consolidated there); EditMode suite green.
- **Data:** `scripts/physics_lattice_l5.py` (`--check`) writes research `deliveries` (item + quantity, the recipe ingredient shape). Packs: Stellar Forge (`fusion_ii`) = Li, Be, B x150 (Light); Oxygen Burning (`fusion_iii`) = N, F, Na, Al x60 (Burning); Explosive Burning = Au, Nd, Zr x40 (Heavy); Iron Convergence = P, Cl, K, Sc, V x100 (Deep burn). Every item is made by research before its node (tested). Sizes from the balance pass below (first proposal was 20/20/10/10).
- **Runtime:** `ResearchSO.deliveries`; `ResearchDeliveries` (pure rules) keeps progress in `SaveData.researchDeliveryKeys/Values` ("researchId|itemId"), outside the run, so it survives save/load and prestige; Ascension (and the dev block-start presets) clear it. An item reaching the Demon counts toward the first research in data order that needs it, is not researched this run and belongs to the Demon's world; anything over the quantity is ignored (it still sold). Credited live by `WorldTaskService.DrainDeliveries` and offline / by bonuses in `OfflineCollectionService.CreditDemonDeliveries`.
- **Gate + UI:** `ResearchService.CanPurchase` needs `DeliveriesMet`; the research card and tree node show "Deliver to the Demon: Lithium 3/20, ..." once the prerequisites are done and redraw as items arrive (`ResearchDeliveries.Revision`). Finishing a pack toasts "Delivered: {0} can start." and saves.
- Dev console: `research deliver <id>` fills a pack.
- Tests: `PhysicsLatticeL5Tests` (data, credit order, save/load + `PrestigeRunReset.ResetRun`, Ascension, offline credit).

## L6 status (2026-12-05)

On `feat/physics-lattice`; EditMode suite green.
- **Intro dialogues:** `scripts/physics_lattice_l6.py` (`--check`) adds six dialogues (The Architect, pausing) and links them with research `intro_dialogue`: `deuterium_extraction` (Extractor footprint and turning), `cno_cycle` (research packs, Stellar Forge's first), `mid_elements` (Photon field, Plasma), `fusion_stacking_1`, `spallation_stacking_1`, `decay_stacking_1`. No balance numbers in the text (data-pipeline rule); later wording goes through the Dialogue editor like any dialogue.
- **Runtime:** a new general mechanism, since post-tutorial Physics had no way to play a dialogue: `ResearchIntros` (pure) + `ResearchIntroService` (bootstrapped singleton, checks once a second) plays the first researched node whose intro has not played, once no dialogue is showing and the tutorial is not running. Seen ids survive prestige (`SaveData.researchIntrosSeen`); a save that already has the research when it first meets the feature counts it as seen (`researchIntroVersion`).
- **Codex:** the new parts and the Photon field already had codex text from L1/L2; Plasma's codex now has Spanish. `scripts/dialogue_editor.py` lists research intros under their research.
- **Docs:** `elements-and-isotopes.md` (L3-L6 summary), `data-pipeline.md` (deliveries, intros, stack fields), this file.
- Tests: `PhysicsLatticeL6Tests`.
- Not yet checked in play: each intro showing once, after the research, without clashing with another dialogue.

## Balance pass (2026-12-05)

`scripts/lattice_balance.py` measures what `progression_curve.py` leaves out, in minutes of the curve's income (5 buildings on the best recipe) where each thing opens:
- **Packs:** the first 20/20/10/10 took 2-5 min with one base-speed building per element against 140-400 min the curve spends reaching the node, so they held nothing up. Now ~10% of that wait: 150/60/40/100 (13, 13, 20, 38 min). Delivered once per save, so only the first run reaching each node pays (runs 7, 10 and 21 of the prestige plan; not in `prestige_plan.py`'s hours).
- **Stack Efficiency:** the first prices (stacking line / 20, x4) cost 5-7x more per gain than the same building's speed upgrades, and are bought per stack. Now equal to the speed-upgrade prices (Fusion 4.5K/18K/72K, Spallation 15K/60K/240K, Decay 3K/12K/48K): 0.2-11 min of income.
- **Stacking lines:** level I costs 61 (Fusion), 82 (Spallation) and 93 (Decay) min of income where it opens, x3 a level; kept.
- **Power (not changed, owner's rule):** a stack of h at factor f draws h x f of one building and crafts in f x the steps' time, so energy per item is h x f^2 of the same steps apart: 3.2x for a 5-high stack at 80%, 1.25x at 50%. Stacks trade power for space and belts until Stack Efficiency is bought. On the play-test list.
- **Prestige Test Plan:** cards now say where a run stops and what the next wall needs from the shop (owner's run-10 note: Explosive Burning needs Entropy Echo I, bought after that prestige), list packs and new lattice features, and the page has lattice feature checks. Since L1 Explosive Burning (Titanium) falls in run 21 together with Iron and its Echo 1 / Overdrive 2 gate was owned from run 11, so the owner dropped the gate (2026-12-05, `wall_gates.py`).
- **Snapshots buy the plan (owner 2026-12-05):** `prestige snapshot <n>` now starts the run with the plan's upgrade levels bought (the card's list); `prestige snapshot <n> shop` keeps the currency unspent.

## Schedule

Rows c6 (L1 + L2), c7 (L3), c8 (L4-L6) in `docs/launch-schedule.html`. Proposed: L1 + L2 Dec 7-18 (before closed beta, 2027-01-18); L3 Dec 21 - Jan 8; L4 + L5 Jan 11-15; L6 Jan 13-15. If L3 slips, ship L1 + L2 to closed beta and L3-L5 as a closed-beta update before open beta (2027-02-22). Everything is done well before content lock (2027-03-26). r2 (P6 re-tier) must land first: L1 reruns the same balance scripts.
