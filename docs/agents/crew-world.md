# Crew world (Engineering)

One page for anyone working on the crew world: where everything is, what the rules are, and what is still a placeholder. The code is the truth; the old task briefs (`tasks/archive/crew-c*.md`, plus `tasks/crew-c0-spike-results.md`) are history and drift. Numbers here come from `game_data.json` (`game_config.crew_*`, `crew_roles`, buildings, recipes) and the code named in each row.

> Verified against: `integration/engineering` at `71b7d8b3` plus C10b (opening, offline lifetime), 2026-12-09. Task brief paths: release/0.8, 2026-12-29 (audit #1060/#1057 fixes). The constants table is generated from `Assets/Data/game_data.json` (see its section).

The crew world is `world_engineering`, one site (`site_foundry`), from ore to the Dyson Sphere. Metallurgy no longer exists as a world (C2a). It runs on **money ($), not entropy**, with **workers instead of belts** and **no Maxwell's Demon** (`WorldRules.DemonOn` is false for it). `WorldGate.IsCrewWorld(id)` is the branch test; `engineering.enabled` (feature flag, off on devices until launch, always on in the Editor) hides the world.

## The loop

| Part | Rule | Code |
|---|---|---|
| Money | `MoneyWallet` over the `CrewMoney` singleton: `Money`, `Lifetime` (the prestige input), `Spent`. Run-scoped. $5,000 seed grant once per run (Money only). Never hand-roll `Money -=` | `Services/MoneyWallet.cs`, `Components/CrewMoney.cs` |
| Income | Truck orders (premium), the dock's payday spot sale, tapped ore sold from the inventory (80% of `money_value`), and offline pay. Net income per minute (earned minus payroll, last 5 paydays) is shown in the Crew panel. The inspector shows no value rows for crew buildings (`ShowsValueRows`): money comes from trucks, not from a building | `CrewTrucks`, `CrewInventorySale`, `CrewLedger` |
| Payday | Every `crew_payday_seconds` of factory time. Pay = salaries of the whole crew, strikers included. Short of money: the **newest** workers (highest id) strike one by one until the rest are paid exactly; strikers work nothing; they return (oldest first) as soon as money covers them. The timer holds at 0 with an empty crew. On a payday the dock's spot sale runs first | `CrewRules.Payday/Tick`, `CrewService.Update/TickTrucks` |
| Roles | miner (harvesters), smelter (Roaster, Blast Furnace, Electrolysis Cell), forger (Rolling Mill, Alloy Forge, Fab, Assembly Line, Clean Room, Antimatter Lab), operator (coal plant), transporter (no post), loader (dock), builder (no post). All seven are hireable. A building's role is its recipe's `crew_role`, or the building's own `crew_role` (dock: loader, plant: operator). A new building under construction has none | `CrewRules.*`, `CrewService.RoleOf` |
| Salary / min at L1 | miner 15, smelter 25, forger 30, operator 15, transporter 10, loader 10, builder 12 (`crew_roles`). x `crew_salary_growth` per level | `CrewRules.Salary` |
| Hire gate | A free bed, and money >= payroll + the new salary (the next payday must be covered). Refusals are `CrewResult` values with words in `CrewText.Reason` | `CrewRules.CanHire` |
| Beds | `crew_base_beds` + `crew_beds_per_quarters` per **built** quarters (a site gives none), capped at `crew_cap`. Demolishing quarters is refused while it would leave fewer beds than workers | `CrewRules.Beds`, `CrewService.CanRemoveQuarters` |
| Levels / promotion | Level 1 to `crew_max_level`. Fee = `crew_promo_paydays` x the new salary, paid at once; the money left must still cover the next payday at the raised salary. A level-L worker gives `1 + crew_promo_effect x (L-1)` work units (so L). Retrain (free, keeps level, drops post and builder target) and fire (frees the bed, no refund) any time | `CrewRules.Promotion*`, `Retrain`, `Fire` |
| Posts | A post is the building's anchor key `x * 10000 + y`. Two job slots per building; the dock has 2 per bay (up to 8); a coal plant `crew_plant_slots`. A building's work multiplier (`CrewStaff.WorkMult`) = sum of units of its non-striking workers with the right role who **stand at their post** (work spot, see Map). 0 = the building does not run. Moving a building moves its posts; demolishing drops them | `CrewRules.WorkUnits`, `CrewService.RefreshStaff` |
| Prestige | The roster, posts, money, trucks, supply truck, lab mode, priorities and site stock all live in `currentRun` and reset. Research, tutorial, hints seen, and the Dyson Sphere stages survive | `PrestigeRunReset` |

## The map

| Part | Rule | Code |
|---|---|---|
| Site | `site_foundry` (`crew_spawn` (10, 3)). The build area starts at x/y 3-16 and grows with Grid Expansion research (`grid_expansion_engineering_1..4`). Workers walk; a cell is blocked under a building or outside the area. No belts: the belt tool is hidden and placement refuses ("Workers carry everything here") | `CrewBeltRules`, `CrewNavHost` |
| Base veins | Hematite (6, 8), coal (9, 8), quartz sand (12, 8): always present, never moved or removed. A tap puts one ore in the inventory ("+1 Hematite") and rests the vein `crew_vein_cooldown` (30 s); a tap while it rests says "Hematite: ready in 22 s". The drawer's inventory has a Sell button per item in the crew world (all of it, at `crew_vein_price` x `money_value`). A Metal Harvester may still stand on one | `site_foundry.base_fields`, `FieldGenerator.EnsureBaseFields`, `BaseFieldRules`, `ManualFieldCollector`, `CrewInventorySale`, `HUDStatusBarController.SellAll` |
| Base buildings | Truck dock (14, 3) 3x2, research lab (14, 6) 2x2, first coal plant (9, 5) 2x2. No building draws port arrows (chevrons) in this world: there are no belts (`PortArrowRules.DrawsPorts`). Added on grid load when missing; the dock and lab (and the first plant, on its base cell) can't be moved or demolished; they are never construction sites | `site_foundry.base_buildings`, `BaseBuildingRules`, `GridSaveService.EnsureBaseBuildings` |
| Work spot | The first walkable cell touching the footprint: south (left to right), east, north, west, then corners. No spot = the worker is Confused ("?") and counts 0 | `CrewSpots.WorkSpot` |
| Home | Idle workers wait at the nearest built crew quarters' work spot, else the spawn cell | `CrewSpots.Home` |
| Piles | `storage_pile` $500, 1x1, `crew_pile_capacity` items of any mix | |
| Poles | `power_pole` $300, 1x1, relays power, makes none | |
| Megastructure site | `megastructure_site`, 4x4, $0, one per world, appears after `dyson_engineering`; locked (no move, no demolish) once a stage is up. Wants the current stage's parts | `CrewMegasite`, `BuildingSO.onePerWorld` |
| Build menu | Metal Harvester $300 (needs `ore_prospecting`), Roaster $1,500, Blast Furnace $3,000, Rolling Mill $4,000, Electrolysis Cell $6,000, Alloy Forge $15,000, Fab $20,000, Assembly Line $30,000, Clean Room $50,000, Antimatter Lab $80,000, Crew Quarters $1,500 (2x2), Storage Pile $500, Power Pole $300, Coal Power Plant $5,000 (more than the free one), Megastructure Site. The Component Fabricator no longer exists | `game_data.json` `buildings` |

## Jobs

Transporters carry every item between buildings. `CrewJobBoard` (pure, snapshot-based, mirrors `EngSim.JobBoard`) plans; `CrewHauler` (main thread, every 0.25 s from `CrewService.TickHauling`) runs the hauls, the builders and the drops.

**Job board priority order (`CrewJobBoard.Prio*`, lowest first):**

| # | Prio | Need |
|---|---|---|
| 0 | `PrioLab` | Research goods the lab still lacks, when its mode allows (Auto/Now/Hold) |
| 1 | `PrioSite` | The current Dyson Sphere stage's parts at the megastructure site |
| 2 | `PrioCoal` | Coal for a staffed coal plant, kept at `CrewPower.CoalStock` (10) |
| 3 | `PrioInput` | Recipe inputs of running buildings: `max(crew_buffer_units, 2 x recipe qty) - held - incoming` |
| 4 | `PrioOrder` | What the waiting trucks order, at the dock |
| 5 | `PrioSurplus` | Output nobody asked for, once free stock >= min(cart, half the output capacity): to the nearest pile with room, else the dock, else (legacy) a Demon. Sphere parts held for the sphere are never sent |

**Crew panel layout (owner 2026-12-10).** The four views (Hiring, Crew, Jobs, Routes) sit in `crew-body`, a `menu-body` like the Builder's: a rail on the left in landscape, tabs on top in portrait. `crew-main` holds a sub-tab row built in code (`crew-subtabs`, `CrewMenu`) over the three lists: Hiring and Crew sort by job (All, then one tab per role; Crew lists only the roles someone holds; a chosen role that empties falls back to All), Jobs by Waiting / Moving, Routes by On a route / No route. Every view shows cards, three a row (`BuilderGrid` with `RecipeMenu.CardWidth`, `CrewPanelSubController.Grid` / `LayOutGrids`). Hiring: name, what the role does (`CrewMenu.RoleBlurb`), L1 pay, how many are hired, the refusal reason, Hire at the bottom. Crew: name, pay or strike, the post (tap to go there), a builder's Build | Maintain switch (the old Builders area is gone; the Builders sub-tab lists them), Promote, then Retrain | Fire. Jobs: item icon, building, what it wants, badge; Moving cards show the haul, route and phase. Routes: name, status, From and To. An open Retrain or route picker shows full width at the top of its list (`crew-picker`, one at a time) instead of inside a card.

**Transporter routes (owner 2026-12-09).** Each transporter can have a **From** building (where it picks up first) and a **To** building (where it delivers first), either, both or neither (`routeFrom` / `routeTo` on the worker, anchor keys, 0 = any). Set on the Crew panel's **Routes** tab (menu rethink 2026-12-10; one row per transporter, numbered in id order like the Jobs tab): its From / To buttons open a grid of buildings (icon + numbered name, "Any" first; `CrewService.RouteChoices`). Before the ordinary matching, each idle routed transporter takes one job on its route (`CrewJobBoard.TryRoute`): the first open need (board order) at its To that its From (else the nearest source) can fill; else its From's surplus to its To when that is a pile or the dock (or to the nearest pile, then the dock, when To is unset; a pile's stock goes only to the dock). Routes are strict (owner 2026-12-10; they were route-first-then-anything, and transporters kept carrying off their routes): nothing on the route, or a route end gone, Off or unreachable, and it waits; a routed transporter never joins the ordinary board. A route change takes effect at once: `CrewService.SetRoute` drops a current job that does not fit (`CrewRoutes.Fits`) through `AbandonHaul` (a carried load as `AbandonJob`). The tile under each building name shows what it harvests or makes (`HUDBuildingInspectorSubController.OutputNames`). Each transporter row on the Routes tab has a status line (`CrewText.RouteStatus`): what it carries, or, for a routed one with no job, why it waits (`CrewJobBoard.WhyWaiting` through `CrewService.RouteWaits`: a route end gone or Off, nothing to pick up, the To needs nothing, the To needs an item the From lacks, or the lab holding its goods on Auto / Hold). The panel header's last figure is Workers / beds (amber when full); beds = `crew_base_beds` 10 + `crew_beds_per_quarters` 20 per Crew Quarters ($1,500), up to `crew_cap` 100. Routes follow a moved building, clear when it is demolished (`CrewRoutes.Move/Drop`) and on retrain.

**Names and creation order.** Every crew building but poles and quarters gets a number within its type in creation order, never reused in a run ("Roaster 2"; `CrewNames`, `currentRun.crewNames` / `crewNameCounters` / `crewNameSeq`, keyed by anchor key, moved and dropped like priorities). The number lies on the ground in front of the building (`CrewBuildingLabels`; the dock, lab and site have none); the full name is the inspector title, the Jobs tab's and the route picker's. The board lists buildings in creation order (`BuildHaulBuildings` sorts by `seq`), so equal jobs serve older buildings first.

Inside a class, buildings set to **High** go first. **Off** buildings post no needs and are never a source or surplus origin (hauls under way finish). The dock, lab, site, quarters and the Demon are always Normal (`CrewService.SetPriority` refuses them). Per need: the nearest source with free stock, then the nearest idle transporter; qty = min(cart, need, free stock). A construction site is invisible to the board.

| Role | Job |
|---|---|
| Miner, smelter, forger | Stand at the post; the building runs at x work units x power ratio x condition factor |
| Transporter | No post. Walks (`crew_haul_speed` x `1 + crew_walk_bonus_per_level x (level-1)`) to the source's work spot, picks up, walks to the destination, drops. Cart = `round(crew_cart_capacity x units(level))`. Confused 4 s (no path) = the job goes back to the board, the load goes to the destination if reachable, else back to the source. Fire and retrain call `Abandon` first |
| Loader | Posts on the dock. Loads waiting trucks, and unloads the supply truck first, at `crew_load_rate` x units |
| Operator | Posts on a coal plant: eV = `crew_ev_per_operator` x units, only with coal |
| Builder | No post. Order: construction sites (nearest first), then the Dyson Sphere stage (Build-mode builders only, once the site is built and holds every part), then maintenance. A **Maintain** builder (per-worker toggle, saved as `buildMode`) skips sites and the stage and repairs the lowest-condition building with any wear, then moves on to the next lowest (`CrewWear.PickBelow`; owner 2026-12-10, one stood at a building it had finished). A Build builder maintains too when nothing is open, but only buildings below 90% |

**Hauling and heat.** Metal leaves a furnace (a building whose output item has `crew_hot`: pig iron, copper cathode) hot. Heat lives only on the transporter's load: a hot item picked up at a **furnace** starts with `crew_heat_seconds`, counts down in real seconds while carried; pile and dock stock is cold. A hot-input recipe (`crew_hot_input`: the Rolling Mill's steel and copper wire) takes a hot item only while it still has heat; a cold load is refused, counted, and goes to the nearest pile with room for all of it, else the dock. A hot need takes furnace sources only. A level-1 transporter can carry hot `crew_haul_speed x crew_heat_seconds` = 0.6 x 40 = 24 tiles (L3: 36); a farther need is posted but flagged "too far to arrive hot" in the Jobs view. Loads glow orange, fading with the heat. Code: `CrewHeat`, `CrewJobBoard.RefusedSink`, `CrewHauler.RefuseCold`.

## Trucks and the dock

| Part | Rule | Code |
|---|---|---|
| Bays | `min(4, 1 + loaders / crew_loaders_per_bay)`, loaders counted at the dock's post, 2 slots per bay | `CrewTrucks.Bays/LoaderSlots` |
| Truck | A new bay's first truck arrives after 10 s. A truck is away `crew_truck_turnaround` after it pays; it comes back with one order: `crew_order_size` of one item. No order possible: it retries after 10 s. No deadline: it waits until full | `CrewTrucks.Step` |
| The road (2026-12-10) | Trucks are drawn the whole trip: out of their bay straight down their own lane, across a turning pad on the shore, over an arched bridge across the water ring and into a tunnel in the near hills (they go dark and vanish); back out of the same tunnel, a swing on the pad and a reverse up their lane. Drive out `LeaveDrive` 7 s, drive in `ArriveDrive` 10 s, ending when the truck reaches the dock (its away timer). The order is picked as the drive in starts (`next`); a truck with no order isn't drawn. Spacing: trucks reach the dock at least `ArrivalGap` 6 s apart (`Staggered` pushes a new away time later; new bays too), full trucks queue at their bays `LeaveGap` 2.5 s apart and never cross the pad while a returning truck turns there (`LeaveDelay`, saved as `leave`; `trip` is the whole away time). The dock's columns south of it are road: nothing can be built there (`GridRenderer.IsBuildable`). The dock's bollards sit at the apron's ends (MetalBodies patched to match the mockup) | `CrewTrucks.Staggered/LeaveDelay`, `CrewTruckRoute`, `CrewRoadMesh`, `CrewService.GetTruckViews`, `CrewAgentRenderer.DrawTrucks` |
| Order item | Products unlocked (a crew recipe available) within `crew_order_span` chain steps of the newest, preferring ones a built building is making; seeded saved RNG (`crewTruckRng`). Never Ecosystems, never a held sphere part | `CrewTrucks.OrderItems/PickItem` |
| Loading | One truck at a time, `crew_load_rate` x summed loader units (arrived, not striking) x the dock's condition factor, from the dock's input buffer | `CrewTrucks.LoadPerSecond` |
| Pay | `qty x money_value x (1 + crew_order_premium x crew_depth)` when full | `CrewTrucks.OrderPay` |
| Spot sale | On a payday, before pay: dock stock no waiting truck wants (and the sphere does not hold) sells at `crew_vein_price` x `money_value`. Ecosystems are never sold | `CrewTrucks.SpotSale` |
| Supply truck | Once a recipe taking Ecosystems (the Dyson Node's) is available, a truck is sent when the dock holds (plus waiting) at most half a batch. It arrives after `crew_supply_trip` with min(`crew_supply_batch`, Biology's Ecosystem stock in the player inventory), charged on arrival at count x `crew_supply_price` x money_value. It waits with no stock, or while money < cost + payroll. Loaders unload it into the dock's **output** buffer (trucks get no loading meanwhile); transporters carry it to the Assembly Line. The inspector shows the phase | `CrewSupply`, `CrewService.TickTrucks/TryGetSupply` |

## Power, construction, wear and maintenance

| Part | Rule | Code |
|---|---|---|
| Power | A plant makes `crew_ev_per_operator` x its arrived operators' units, only while it holds coal, x its condition factor. A building draws only while working: production by `recipes[].crew_power` (1 `crew_draw_ev`, 2 `crew_draw_ev_electro` (aluminium ingot), 3 `crew_draw_ev_antimatter` (antimatter cell)); since 2026-12-10 (owner: every building pulls a little) harvesters `crew_draw_ev_harvester` 25 while mining, the dock `crew_draw_ev_dock` 50 while a truck is parked and a loader posted, the lab `crew_draw_ev_lab` 50 while a crew research runs, the quarters `crew_draw_ev_quarters` 10 always (`CrewPower.Harvester/Dock/Lab/Quarters`, classes 4-7). An upgraded building draws x `1 + crew_draw_level_share (0.5) x (upgrade output rate - 1)` (x2 speed = x1.5 draw, x4 = x2.5, x8 = x4.5). Networks use the proximity grid's rules (nodes link within the larger link radius, a node covers a footprint inside its influence radius; a network needs a plant). Ratio = min(1, supply / demand), per network; a production building on no network does not run; a harvester or the dock never drops below `crew_hand_ratio` 0.5 (works by hand, so a new run cannot lock up on coal; the dock's load rate is x its ratio); the lab and quarters only take a share. The map draws the lines (`CrewPowerLines`, concept B): the plant's main H-frame at its front-right corner, a service pole with a meter lamp at each drawing building's back-right corner, a wire from the nearest covering node (`CrewPower.Wires`), arc-blue beads on live wires; the HUD strip reads `CrewService.TryGetPowerTotals` ("used / made kW"). The crew world shows power in **kW** (owner 2026-12-10: it is power, not energy; `CrewText.PowerStrip`, `PlantOutput`, `PlantStatus`, `NetworkText`, `BuildingPowerText`); the `crew_*_ev*` config keys keep their names and the same numbers. Coal burned = min(supply, demand) / 100 x `crew_coal_use` per minute, from the plant holding most | `CrewPower`, `CrewService.RefreshPower/TickPowerPlants` |
| Construction | A player-placed crew building is a **site** (`UnderConstruction`, `crew_build_work` builder-seconds; money paid on placement). A site has no staff, power, haul needs, beds or bays. Each arrived, non-striking builder removes dt x units. Base buildings are never sites. **Placements are instant while the crew tutorial runs, until the step flagged `crew_sites`** (`met_build_roaster` on); then they follow the normal rule | `CrewBuild`, `CrewService.BuildWorkFor/TutorialActive` |
| Wear | A built building that wears (harvesters, production buildings, plants, the dock; not poles, piles, quarters, the lab, the site) loses `crew_wear_rate` points an hour x (1 - research reduction). >= 50%: full speed; below, x condition / 50; at 0 broken (stops, draws nothing). A plant's eV and the dock's load rate take the factor too. A bar shows below 90% (amber below 50%, red at 0) | `CrewWear`, `CrewCondition` |
| Maintenance | A Maintain builder repairs `crew_maintain_rate` points a minute x units at the building's entrance, up to 100 | `CrewWear.PickTarget`, `CrewHauler.TickBuilders` |
| Preventive Maintenance I-III | Improvement research, effect `CrewWearReduction` 0.2 each (not compounded), no goods | `research` |

## Research

Crew research costs **money plus goods**. Nine stages also wait for an item from Physics, Chemistry or Biology, delivered there each run (`world_deliveries`, see `economy-balance.md` "Woven worlds"). Money (`money_cost`) is charged when bought. Goods are the research's `deliveries`, hauled to the lab by transporters from building outputs and piles (not from the dock), counted through `ResearchDeliveries` (the same progress as Physics packs). The lab wants the goods of every available crew research (prerequisites met, not owned, not running) whose goods are not all in. Lab mode (saved `currentRun.crewLabMode`, per run): **Auto** (default) hauls once money >= `crew_goods_start_at` x the research's money cost + 2 paydays of payroll; **Now** always; **Hold** never. Surplus goods are not kept; delivery progress resets on prestige (`ResearchDeliveries.ResetCrew`). `ore_prospecting` (shown as Metal Foundry) is free (90 s timer); Base Metals $500 + 8 hematite (150 s); Roasting $1,000 + 5 coal (150 s). Both goods come from base veins the run starts with (owner 2026-12-09; Roasting used to want chalcopyrite, which needs a bought seam). These three are the opening table (`OPENING` in `scripts/crew_money.py`, C10b); every later research keeps its list price, goods and 40-minute timer. Full price list: `economy-balance.md` "Crew research goods". Code: `CrewLab`, `CrewService.LabWants/DropAtLab`.

## The Dyson Sphere

Built by the crew, not contributed (other worlds still contribute). Stage parts are hauled to the megastructure site (`PrioSite`) and held in `currentRun.crewMegasite`, not a building buffer. With the site built and every part of the current stage on it, Build-mode builders at its entrance remove dt x units of `crew_stage_build_work`. At 0 the parts are spent and `MegastructureService.CompleteStageFromCrew` grants the stage through the contribution path (reward, `GlobalProductionBonus`, save, panel); the next stage starts at a full stage. A part any remaining stage needs (less what the site holds) is never ordered, loaded, spot-sold or sent as surplus (`CrewMegasite.Hold`, `CrewService.SphereHold`), and its maker stops at `crew_out_cap` + the parts still needed (`ApplySphereLimit`). Stages never complete offline. Parts: `megastructure` stage data (stage 1: 10 Dyson Nodes).

## Offline

`CrewIdleAnalyzer` (pure; `CrewIdleBuilder` reads the saved grid) writes `moneyPerSecond` (net of payroll), `crewGrossPerSecond` (before wages, C10b), `crewWearLossPerHour` and `crewWearKeys` into the site's `IdleCollectionSnapshot`. Money is paid net; **lifetime money (the prestige input) grows by the gross** (`IdleCollectionResult.LifetimeExtra`, `MoneyWallet.CreditLifetime`), as it does online. A striking crew earns and owes nothing, so lifetime grows by 0 too.

| Pays | Does not |
|---|---|
| Steady-state money a second: built, staffed buildings x units x condition x power ratio, input-limited chain; transport limit (carts x haul speed / 2 x mean trip); truck limit (loaders, bays, order demand), the rest at the spot rate; the supply truck's Ecosystems (limited by Biology's stock) with their price off the net | Research goods hauling, Dyson Sphere stages, construction, payday and strikes (net <= 0 = earns 0 and owes nothing), walking, coal burn, vein taps |
| Paid through `MoneyWallet.Earn` by the offline return, Time Warp (shop and ad), Double Offline and other-world income; the Entropy Surge and entropy ad pay 10% of the crew world's lifetime money this run in $ (owner 2026-12-10). Ad-Free's +20% does not apply to money | A hot-input building with no furnace in hot range makes nothing (limit "heat") |
| Wear: each wearing building loses wear less its share of the builders' repair, **never below 50%** | |

Code: `OfflineCollectionService`, `OtherWorldsEarner`, `ECSLoadBridge.AddMoney`, `AdService`, `CrewService.ApplyOfflineWear`. Rules and a worked example: `economy-balance.md` "Crew offline".

## The tutorial and first-time hints

World tutorial `tutorial_metallurgy` (world `world_engineering`, steps `met_*`, dialogues `met_tut_*`), nine steps:

| # | Step | Advances when |
|---|---|---|
| 1 | `met_welcome` | dialogue done (three lines) |
| 2 | `met_research_prospecting` | `ore_prospecting` researched |
| 3 | `met_place_harvester` | a Metal Harvester is placed (instantly built) |
| 4 | `met_hire_miner` | UiEvent `crew_miner_hired` |
| 5 | `met_hire_transporter` | UiEvent `crew_transporter_hired` |
| 6 | `met_first_sale` | UiEvent `crew_first_sale` (the run has earned any money: a truck, the spot sale **or tapped ore sold from the inventory**) |
| 7 | `met_research_roasting` | `roasting` researched (Base Metals first; its hint sends a harvester and miner to the coal vein for Roasting's 5 coal) |
| 8 | `met_build_roaster` | `BuildingBuilt` roaster (finished, not placed); step flag **`crew_sites: true`** |
| 9 | `met_next` | dialogue done; also `crew_sites: true` |

- `crew_<role>_hired` is any role (`CrewTutorial.TryRoleOf`, `CrewRules.HasRole`); `TutorialOverlayController` polls `CrewTutorial.IsMet` every frame, so a step already true advances at once.
- `crew_sites` is a `TutorialStepDef` field (data: `crew_sites` on the step). `CrewService.TutorialActive()` reads the current step's flag: placements are instant before the flagged step and normal construction from it.
- `ConditionType.BuildingBuilt` (`TutorialSystem`) counts finished buildings only (not `UnderConstruction`).
- An old save on a removed step id (`met_grant`, `met_place_ore`, `met_research`, `met_to_demon`, ...) restarts the crew tutorial from step 1 (`TutorialFlows.Load`); steps that are already true then advance at once. A finished tutorial stays done.

First-time hints (`CrewHints`, `CrewHintService` polls once a second): one Architect line, non-pausing, once per save (`SaveData.crewHintsSeen`, survives prestige), never during a tutorial or outside the live crew world; the dialogues are ordinary `dialogues` entries (`crew_hint_*`). Order when several are due: power (a power-class building's network ratio < 1), wear (a built building below 90%), lab (the lab asks for goods), heat (the Rolling Mill is placed, or a hot-input building refused a cold load), megastructure (`dyson_engineering` researched).

## Saves

| Field | Meaning |
|---|---|
| `currentRun.money / lifetimeMoney / moneySpent / crewSeeded` | the wallet |
| `currentRun.crew` (`CrewWorkerSaveData`) / `crewNextId` / `paydayTimer` | id, role, level, `postPosKey`, `striking`, the transporter's haul mirror (`haul*`, `haulHeat`), the builder's `buildSite` and `buildMode` |
| `currentRun.crewPriorities`, `crewTrucks`, `crewTruckRng`, `crewSupply`, `crewMegasite`, `crewLabMode` | priorities (High/Off only), one truck per bay, the order RNG, the supply truck, site parts and stage work, lab mode |
| `currentRun.crewNames / crewNameCounters / crewNameSeq`; worker `routeFrom / routeTo` | building numbers and creation order; a transporter's route (0 = any) |
| `BuildingSaveData.buildWork`, `crewWear` | site work left; condition points lost |
| `IdleCollectionSnapshot.moneyPerSecond / crewWearLossPerHour / crewWearKeys` | the offline snapshot |
| `SaveData.crewHintsSeen` | hint ids shown (survives prestige) |
| `SaveData.crewWorldVersion` | `CrewWorldReset.Version` = 2 |

**Migrations (all on load, in `ECSLoadBridge.ApplyLoadedSave`):** `CrewWorldReset` version 1 (C2a) folded Metallurgy into Engineering and reset testers' crew progress once (crew research, grid, tutorial, megastructure stage); version 2 (C4b) removed every belt from the Foundry grid, no refund. `CrewAssemblyMigration` (C11c) turns a saved Component Fabricator (building id 10, never reuse it) into an Assembly Line at the same cell when it fits, else removes it and refunds $30,000 to `run.money`. Old tutorial step ids restart the crew tutorial (above). Older saves lack the later fields and read as: no haul, built, new, Auto lab mode, all Normal.

## Dev commands

Editor and development builds (`CrewDevCommands`, `DevConsoleController`). `crew <...>` acts on the live crew world and refuses with a `CrewResult` otherwise.

| Command | Does |
|---|---|
| `crew hire <role>` | hire a worker (any of the seven roles) |
| `crew fire <id>` | dismiss a worker |
| `crew promote <id>` | promote one level for the fee |
| `crew assign <id>` / `crew assign <id> <x> <y>` | post a worker on the inspected building / the building at that cell |
| `crew unassign <id>` | take a worker off its post |
| `crew retrain <id> <role>` | retrain (free, keeps level, drops post) |
| `crew list` | roster, payroll, beds, money, time to payday |
| `crew payday` | settle a payday now (strikes included) |
| `crew money <amount>` | add money (held and lifetime); the amount must be above 0 |
| `crew wear <percent>` | set the condition (0-100) of every wearing building |
| `crew build done` | finish every construction site now |
| `crew trucks now` | bring every away truck in (arrives with an order) |
| `crew supply now` | bring the Ecosystem supply truck in |
| `crew ecosystems <n>` | add Ecosystems to the player inventory (Biology's stock) |
| `crew stage now` | put the current stage's missing parts on the site and finish its work |
| `crew perf <n>` / `crew perf off` | grow the roster to n workers (mixed roles, no cost, no bed check, at most the crew cap) and show the performance readout over the live world (frame ms avg and p95 over 5 s, crew systems ms, GC KB/s, flow-field rebuilds/s); add money with `crew money` so payday does not strike them |
| `crew test` / `crew test cancel` | boot the CrewSpike device test (100 walking workers, ~3 min) on the next launch / undo |
| `engineering` | boot the Engineering sandbox scene (`EngineeringSandbox`, `EngSim`) on the next launch |
| `visit world world_engineering` / `visit return` | enter the world fresh (unlocked, buildings cleared, tutorial from the start) / come back |
| `skip tutorial` | finish the live tutorial (the crew one when you are in the crew world) |
| `away <seconds>` | simulate the app closed (60 s or more) |

## Constants

Every `game_config` key that starts `crew_`, with the value in `Assets/Data/game_data.json`. **Generated from `game_data.json`** (read the `game_config` object and print the `crew_*` keys). Economy keys (`crew_money_scale`, `crew_depth_bonus`, `crew_seed_grant`, `crew_prestige_conv`, `crew_goods_share`) are written by `scripts/crew_money.py` (`--apply`/`--check`), never by hand. Defaults in `CrewConfig` (`Services/CrewRules.cs`) apply where an imported asset has a key unset. Salaries are the top-level `crew_roles` list.

**Money**

| Key | Value | What it does |
|---|---|---|
| `crew_money_scale` | 100000 | e of base value per $ (item/research/building money values derive from it) |
| `crew_depth_bonus` | 0.3 | item money value grows x(1 + this) per chain step: value x 1.3^depth |
| `crew_seed_grant` | 5000 | $ given once per run, to Money only (not Lifetime); the opening table's value (was 2000), enough for the Chalcopyrite seam |
| `crew_prestige_conv` | 3000 | e of net worth per $ of lifetime money |
| `crew_vein_price` | 0.8 | a base-vein tap and the dock spot sale pay this share of money_value |
| `crew_vein_cooldown` | 30 | s between taps of a base vein sold for cash (research and the shop do not shorten it) |

**Payroll and beds**

| Key | Value | What it does |
|---|---|---|
| `crew_payday_seconds` | 60 | s of factory time between paydays |
| `crew_salary_growth` | 1.25 | salary x this per level above 1 |
| `crew_promo_paydays` | 10 | promotion fee = this many paydays of the new salary |
| `crew_promo_effect` | 1.0 | work units added per level: a level-L worker gives 1 + this x (L-1) |
| `crew_max_level` | 5 | top worker level |
| `crew_slots_per_building` | 2 | job slots per building (the dock has 2 per bay, a coal plant has crew_plant_slots) |
| `crew_base_beds` | 10 | free beds before any crew quarters |
| `crew_beds_per_quarters` | 20 | beds per built crew quarters |
| `crew_cap` | 100 | most beds (and workers) in all |

**Walking and hauling**

| Key | Value | What it does |
|---|---|---|
| `crew_work_rate` | 2.0 | work per work unit on recipes and harvests (the sim's `workRate`; C10b) |
| `crew_walk_speed` | 1.0 | tiles/s a site worker walks (promotion does not change it) |
| `crew_haul_speed` | 0.6 | tiles/s a level-1 transporter walks (owner 2026-12-09: walkers 0.4 -> 1.0, transporters 0.2 -> 0.6, cart 8 -> 3, heat 120 -> 40 s, so hauling and the hot range stay about the same) |
| `crew_walk_bonus_per_level` | 0.25 | transporter walk speed +this share per level above 1 (L2 1.25x, L3 1.5x) |
| `crew_cart_capacity` | 3 | items a level-1 transporter carries (cart = round(this x level units)) |
| `crew_buffer_units` | 5 | stock the job board keeps at a consumer: max(this, 2 x recipe qty) |

**Trucks and the dock**

| Key | Value | What it does |
|---|---|---|
| `crew_truck_turnaround` | 60 | s a truck is away after it pays, before the next order |
| `crew_order_size` | 20 | items in one truck order |
| `crew_order_span` | 2 | orders ask for products within this many chain steps of the newest unlocked one |
| `crew_load_rate` | 0.5 | items/s a level-1 loader loads (loaders also unload the supply truck at this rate) |
| `crew_order_premium` | 0.1 | order pay = qty x money_value x (1 + this x chain depth) |
| `crew_loaders_per_bay` | 2 | bays = min(4, 1 + loaders / this) |
| `crew_pile_capacity` | 100 | items a storage pile holds, any mix |

**Research goods**

| Key | Value | What it does |
|---|---|---|
| `crew_goods_share` | 0.1 | research goods are worth this share of its money cost (used by crew_money.py to size the deliveries, not read at runtime) |
| `crew_goods_start_at` | 0.2 | Auto lab mode: haul goods once money >= this x the research money cost + 2 paydays |

**Power**

| Key | Value | What it does |
|---|---|---|
| `crew_ev_per_operator` | 200 | eV a level-1 operator makes at a plant holding coal |
| `crew_draw_ev` | 100 | eV a working power-class-1 building draws |
| `crew_draw_ev_electro` | 300 | class 2 (electrolysis) draw |
| `crew_draw_ev_antimatter` | 500 | class 3 (antimatter cell) draw |
| `crew_draw_ev_harvester` | 25 | a harvester's draw while it mines (owner 2026-12-10) |
| `crew_draw_ev_dock` | 50 | the dock's draw while a truck is parked and a loader posted |
| `crew_draw_ev_lab` | 50 | the lab's draw while a crew research runs |
| `crew_draw_ev_quarters` | 10 | crew quarters' draw, always |
| `crew_draw_level_share` | 0.5 | an upgraded building draws 1 + this x (its upgrade output rate - 1) |
| `crew_hand_ratio` | 0.5 | a harvester or the dock with no power works by hand at this speed |
| `crew_coal_use` | 0.3 | coal burned per 100 eV used, per minute |
| `crew_plant_slots` | 3 | operator slots of a coal plant |
| `crew_plant_cost` | 5000 | $ for a coal plant past the free first one |

**Construction, wear, heat**

| Key | Value | What it does |
|---|---|---|
| `crew_build_work` | 30 | builder-seconds a new crew building takes to put up |
| `crew_wear_rate` | 15 | condition points a built wearing building loses an hour (before research) |
| `crew_maintain_rate` | 2 | condition points a level-1 builder repairs a minute |
| `crew_heat_seconds` | 40 | s of heat a hot load picked up at a furnace starts with |

**Supply and the Dyson Sphere**

| Key | Value | What it does |
|---|---|---|
| `crew_supply_trip` | 300 | s between Ecosystem supply trucks |
| `crew_supply_batch` | 10 | most Ecosystems one supply truck brings |
| `crew_supply_price` | 1.0 | x the Ecosystem money_value per Ecosystem, charged on arrival |
| `crew_stage_build_work` | 1800 | builder-seconds a Dyson Sphere stage takes once its parts are on site |
| `crew_out_cap` | 20 | output stock a sphere-part maker stops at, plus the parts still needed |

## The opening (C10b, 2026-12-09)

Owner decision: a new player finishes the first Roaster about **20 minutes** after entering Engineering. `OPENING` in `scripts/crew_money.py` is the one table that differs from the formulas; `CrewOpeningTests` pins it.

| Step | Before | Now |
|---|---|---|
| Seed grant | $2,000 | $5,000 |
| Ore Prospecting timer | 40 min | 90 s |
| Base Metals | $58,300, 168 hematite, 40 min | $500, 8 hematite, 150 s |
| Roasting | $58,300, 80 chalcopyrite, 40 min | $1,000, 5 coal, 150 s |
| Steelmaking timer | 40 min | 105 min (money and goods unchanged) |
| Electrolysis timer | 40 min | 105 min (money and goods unchanged) |

Roasting asks for coal, which comes from a vein the run starts with (owner 2026-12-09; it first asked for 3 chalcopyrite). Chalcopyrite has no vein at the start: Base Metals unlocks a Chalcopyrite Vein seam (`fields`, $2,920 for the first, x2 each), the player places it and puts a Metal Harvester on it (90 s a chalcopyrite at one work unit), the first copper step after the tutorial. The $5,000 seed grant was sized for buying that seam and was kept. `crew_work_rate` 2.0 (owner 2026-12-09, the crew simulator's `workRate`) makes each work unit craft and harvest twice as fast; it scales only recipe and harvest progress (`CrewService` writes `CrewStaff.WorkMult = units x work rate`, read by `ProductionSystem` and `CollectorSystem`; `CrewIdleAnalyzer` uses it offline). Builders, hauling, loading, operators and the stage work are not scaled, as in the sim. Measured with the hand model: the first Roaster takes about 16-17 min with the work rate (13-14 min in the first real run, which has the shop's x1.82, -25% costs and -10% timers); timers alone are 6.5 min. Research timers run one at a time (one lab), so the old opening was 2 h of timers before any money mattered. The fast opening is kept, and the time it saves is added back right after the tutorial (owner 2026-12-09): Steelmaking and Electrolysis take 6,300 s each instead of 2,400 s, so every crew run is about as long as it was before C10b (simulator, work rate 2, within 2%: runs 31 / 32 / 36 / 38 / 42 = 3.93 / 5.98 / 10.09 / 11.00 / 11.88 h against 3.95 / 5.86 / 10.16 / 11.04 / 11.91 h). Every other research keeps its price and timer (`cost_base_currency` is untouched, so net worth, prestige and the Preventive Maintenance prices do not move).

## C10b measurements and recommendations (owner picks)

- **Preventive Maintenance** (was $29,150 / $30,850 / $130,000; now $5,000 / $8,000 / $20,000, owner 2026-12-09): in the simulator, cutting wear to 12 / 9 / 6 points an hour changes the run by under 0.1 h; the saving is builders (5 on Maintain -> 4 -> 3 -> 2, $12 a minute each = $720 an hour), so payback is about 40 h, 43 h and 180 h. None repays inside one 11 h run, and research resets with the run. The owner chose $5,000 / $8,000 / $20,000 (`MAINTENANCE_PRICES` in `crew_money.py`); paybacks at those prices are about 7 h, 11 h and 28 h.
- **Heat**: a level-1 transporter carries a hot load `0.6 x 40` = 24 tiles, L2 30, L3 36, L5 48. The start area is 14 x 14 (corner to corner about 26), so a furnace next to the mill (under 10 tiles, about 17 s) needs no promotion. (Measured at 0.2 tiles/s and 120 s; both were rescaled together, so the reach is the same.)
- **Lab goods timing**: the lab only wants a research's goods once its prerequisites are owned, so goods are never early; they hold each research up by 25-200 s (average about 70 s, about 16 min of an 11 h run, 2%). Recommendation: keep `crew_goods_start_at` 0.2; optionally let the lab ask for the next research's goods while its prerequisite is still running, which hides the wait.
- **Entropy Surge** pays 10% of the crew world's lifetime money this run (at least $1). Owner 2026-12-10: it was 10% of the whole net worth (every world) at 3,000 e per $, which paid $10M against a far smaller crew world.
- **First sale**: a vein tap still counts (`CrewTutorial.IsMet`); nothing to change.

## Performance (C10c, 2026-12-09)

Measured in the Editor (Mono, safety checks on, so a phone's IL2CPP build differs; C0's guess is 5-8x slower per core on a low-end phone). Benchmarks: `CrewPerfTests` (category `Perf`; CI cannot exclude a category, so the class stays under about 2 s). They log `[Perf]` lines. Synthetic world: 100 workers (35 transporters, 5 builders, the rest posted), 40 buildings, 3 piles, the dock.

| What | How often | Cost now (dev PC, Editor) | Grows with |
|---|---|---|---|
| Move system (Burst, parallel) | every frame | about 0.1 ms at 100 crew (C0: 0.2 ms at 200) | agents, cells (the bin job) |
| Instanced worker drawing | every frame | about 0.1 ms, 10-25 draws | agents |
| `CrewService.Update` bookkeeping (roster stamp, power coal, wear/truck accumulators) | every frame | under 0.05 ms | roster |
| Hauler tick: snapshot of the buildings + `CrewHauler.Tick` + job board | 4 Hz | busy crew 1.7-1.9 ms (half of it the snapshot, 0.9 ms); all 30+ transporters idle 2.7-3.1 ms (was 3.4); job board `Plan` alone 0.6-0.7 ms (was 0.9) | buildings x needs, idle transporters, ECS reads |
| `RefreshStaff` + power solve | 4 Hz and on roster change | power solve 0.05 ms; staffing was O(buildings x workers), now one pass over the roster | buildings, workers |
| `TickWear`, `TickTrucks` | 2 Hz / 4 Hz | a building scan each | buildings |
| Flow-field rebuild after one obstacle change (all fields stale) | on place / move / demolish / Grid Expansion | 22x22: 41 fields 3-5 ms in one thread (0.08-0.13 ms a field); 60x60: 29-34 ms (0.7-0.8 ms a field). The game rebuilds 2 a frame on Burst worker threads, so a phone sees about 20 frames of 1-2 fields | destinations x cells |
| Crew panel (open only) | poll 4 Hz, rebuild on a roster change | rebuilds every worker row (hundreds of elements) | workers |
| Jobs tab (open only) | 1 Hz | rebuilds the whole list | transporters |
| Hint service | 1 Hz | one building scan until all five hints are seen, then nothing | buildings |

**What C10c changed (no rule changes):** the hauler and its builder pass reuse their scratch collections instead of allocating about 20 per tick; the region labels are cached per `ObstacleVersion` (a whole-grid flood fill every tick before, 15 KB at 60x60); the job board's surplus order is a partition, not an `IndexOf` sort; the renderer no longer allocates 3 arrays per construction site per frame; `TickPowerPlants` no longer allocates a list per frame; staffing indexes the roster by post once; the Crew panel's `Key()` is O(workers) instead of O(workers^2) (`CrewRules.CanPromote` overload with the payroll passed in); truck and supply events fire `OnDockChanged` instead of `OnRosterChanged`, so the worker list stops rebuilding up to 4 times a second while the supply truck unloads; the crew tutorial's role parser is cached; hints stop scanning once all are seen.

**Budget:** crew managed work under 1 ms a frame averaged, and the 4 Hz hauler tick under about 3 ms on the phone's target (30 fps = 33 ms; the tick lands in one frame out of 8). The owner's phone run (`crew perf 100`, the `perf-device` check) fills in the real numbers.

**Recommendations left for later (bigger than a cheap fix):**
- Pool the board snapshot: `CrewHaulBuilding.Read` allocates a `CrewBoardBuilding` with 8 collections per building per tick; reuse them per entity and update in place (or write only changes). It is half the hauler tick.
- Move the hauler's needs and matching to Burst jobs, or run the board only when something changed (an output buffer, a worker going idle) instead of every 0.25 s.
- Flow fields: invalidate only the fields a change can touch (region-limited), and cap the `SetBlocked` `Pending.Complete()` stalls to one per change, not one per cell.
- Crew panel and Jobs tab: update rows in place instead of `Clear()` and rebuild; cap the Moving list.
- `ResearchService.GetEffectTotal` (via `WearReduction`, 2 Hz) allocates a list and scans all research; cache by research revision.
- `SaveManager.SaveLocal()` runs on the main thread after every finished construction site: time it with a large save.
- The GC numbers in `CrewPerfTests` are Mono heap deltas and noisy (0.4-9 KB for the same tick); read the times, and use the `crew perf` GC figure on a device build.

## Placeholders still open

First guesses that the owner's playtest notes will settle. Do not treat them as final.

| Placeholder | Today |
|---|---|
| Preventive Maintenance prices | $5,000 / $8,000 / $20,000 (owner 2026-12-09, `MAINTENANCE_PRICES`) |
| Entropy Surge rate | Changed (owner, 2026-12-10): the surge and the entropy ad pay 10% of `CrewMoney.Lifetime` (at least $1), priced before the ad: `AdService.CrewSurgeMoney`. The Statistics panel's Engineering tab is in $ (lifetime money, goods held, net income, idle) |
| The heat numbers | `crew_heat_seconds` 40, `crew_walk_bonus_per_level` 0.25, `crew_haul_speed` 0.6 |
| Lab goods timing | Auto starts at 20% of the research price plus 2 paydays (`crew_goods_start_at`); goods are 10% of the price (`crew_goods_share`) |
| A vein tap counts as the first sale | Kept (owner, 2026-12-09): `crew_first_sale` is true once `Lifetime` > 0, so a base-vein tap ends the "first sale" step (`CrewTutorial.IsMet`) |

## Files: where to look

| Topic | Files (`Assets/Scripts/...`) | Tests |
|---|---|---|
| Rules, payroll, hiring, `CrewConfig`, `CrewResult` | `Services/CrewRules.cs`, `Services/CrewService.cs`, `Services/CrewLedger.cs`, `Services/CrewPriorities.cs` | `CrewRulesTests`, `CrewPayrollDataTests`, `CrewStaffSystemTests` (all in `CrewPayrollTests.cs`), `CrewPriorityTests` |
| Money | `Services/MoneyWallet.cs`, `Components/CrewMoney.cs`, `Gameplay/BaseFieldRules.cs`, `Gameplay/ManualFieldCollector.cs` | |
| Workers on the map | `Crew/*` (`CrewNavHost`, `CrewFlowFields`, `CrewMoveSystem`, `CrewAgentRenderer`, `CrewComponents`), `Services/CrewAgentSync.cs`, `Services/CrewSpots.cs` | `CrewAgentTests`, `CrewSpikeTests` |
| How workers and trucks look | `Crew/CrewBodies.cs` (the A+ figures, owner pick 2026-12-07, baked by `scripts/crew_workers/bake_workers.py` into `Resources/CrewBodies.bytes`: per role walk / work / confused flipbooks, transporters also carry; level-2 outfit for every level, promotion uniforms not drawn yet), `Crew/CrewAgentRenderer.cs` (workers pass through each other since 2026-12-10, no separation in `CrewMoveSystem`; the renderer fans out the ones standing in one cell, `StandOffset`; picks loop and frame from the agent's state; the walk speeds up with the walk speed, at most 2.6 cycles a second; parked trucks are the dock concept's flatbed, `MetalBodies` `crew_truck`, in four slots across the dock's front, `TruckSpot`). The shader is `CrewInstanced` with `_VertexColor` 1 | `CrewLookTests` |
| Job board, hauling, builders | `Services/CrewJobBoard.cs`, `Services/CrewHauler.cs`, `Services/CrewJobView.cs`, `Services/CrewBeltRules.cs` | `CrewHaulTests` |
| Trucks, dock, supply | `Services/CrewTrucks.cs`, `Services/CrewSupply.cs`, `Gameplay/BaseBuildingRules.cs`, `Crew/CrewTruckRoute.cs`, `Crew/CrewRoadMesh.cs` | `CrewTruckTests`, `CrewTruckRoadTests`, `CrewAssemblyTests` |
| Research goods, lab | `Services/CrewLab.cs`, `Services/ResearchDeliveries.cs` | `CrewLabTests` |
| Power | `Services/CrewPower.cs`, `Components/CrewPowered.cs`, `Systems/ProductionSystem.cs`, `Systems/CollectorSystem.cs`, `Crew/CrewPowerLines.cs` | `CrewPowerTests`, `CrewPowerEveryBuildingTests`, `CrewPowerStripTests` |
| Construction | `Services/CrewBuild.cs`, `Components/UnderConstruction.cs`, `CrewHauler.TickBuilders` | `CrewConstructionTests` |
| Wear and maintenance | `Services/CrewWear.cs`, `Components/CrewCondition.cs` | `CrewWearTests` |
| Heat | `Services/CrewHeat.cs` | `CrewHeatTests` |
| Dyson Sphere | `Services/CrewMegasite.cs`, `Services/MegastructureService.cs`, `UI/MegastructureSubController.cs` | `CrewMegasiteTests` |
| Offline | `IdleCollection/CrewIdleAnalyzer.cs`, `IdleCollection/CrewIdleBuilder.cs`, `IdleCollection/OfflineCollectionService.cs`, `IdleCollection/OtherWorldsEarner.cs` | `CrewOfflineTests` |
| Tutorial and hints | `Services/CrewTutorial.cs` (`CrewTutorial` and `CrewHints`), `Services/CrewHintService.cs`, `Services/TutorialFlows.cs`, `UI/TutorialOverlayController.cs`, `Systems/TutorialSystem.cs`; data `world_tutorials` and `dialogues` in `Assets/Data/game_data.json` | `CrewTutorialTests` |
| Saves and migrations | `SaveSystem/SaveData.cs`, `SaveSystem/CrewWorldReset.cs`, `SaveSystem/CrewAssemblyMigration.cs`, `SaveSystem/ECSLoadBridge.cs` | `CrewWorldResetTests` |
| UI | `UI/CrewPanelSubController.cs`, `UI/CrewText.cs`, `UI/HUDBuildingInspectorSubController.cs` (Crew section), `Assets/UI/GameHUD.uxml` | `CrewPanelTests` |
| Dev commands | `DevConsole/CrewDevCommands.cs`, `DevConsole/DevConsoleController.cs` (`crew test`, `engineering`, `visit`, `away`) | |
| Hidden by flag, world content, buildings | `Services/WorldGate.cs`, `Services/WorldRules.cs`, `RemoteConfig/FeatureFlags.cs` (`engineering.enabled`) | `CrewWorldsHiddenTests`, `CrewWorldContentTests`, `CrewBuildingsTests` |
| The sim the rules mirror | `Engineering/EngSim.cs`, `Engineering/EngineeringSandboxController.cs`, scenes `Assets/Scenes/Dev/EngineeringSandbox.unity` and `CrewSpike.unity` | |
| Numbers and prices | `scripts/crew_money.py`, `Assets/Data/game_data.json`, `economy-balance.md` ("Crew ..." sections) | |
| Playtest checklist | `docs/testing/engineering-playtest.html` (the `PHASES` array; ids are keys of the owner's saved notes: add, never rename) | |
