# Feature: The crew: money, workers, builders and trucks (the Engineering world)

> **2026-12-08, owner: Metallurgy and Engineering become one crew world, Engineering.** You start with metalworking
> (ore to metamaterials) and finish by building the megastructure (the Dyson Sphere). Wherever "Metallurgy" below
> means the crew world, read **Engineering**. See "One world: metalworking to megastructures" for the plan, and
> "Sandbox scene" for `Assets/Scenes/Dev/EngineeringSandbox.unity`, which plays the crew economy on its own.

**Status:** done: this plan was built as the Engineering (crew) world in C0-C13 and shipped; archived 2026-12-29 (audit #1057). `docs/agents/crew-world.md` is the current reference. The status below is history.
**Status at the time:** plan v3, 2026-12-07 (owner answered the open questions). Owner decisions are recorded below; each open question must be answered
before the phase that needs it starts. This is the largest system in the game: the spike (C0) decides go or no-go
before anything else is built.
**Schedule:** c2. Must land by **content lock 2027-03-26** (owner: before launch, not needed for the closed or open
beta). That only fits if it starts now, in parallel with the closed-beta work. See "Schedule".
**Required reading:** `docs/agents/architecture.md`, `docs/agents/ecs-patterns.md`, `docs/agents/save-system.md`,
`docs/agents/economy-balance.md`, `docs/agents/visual-design.md` ("Metallurgy: Forge glow"),
`docs/agents/chemistry-biology.md` (worlds), `tasks/archive/feature-managers.md`, `tasks/archive/feature-power-draw.md`.

## The idea

Physics, Chemistry and Biology are about nature, and you play them with entropy, belts and fields. In Metallurgy,
**humans build things**. You run a company: you hire a crew, pay their wages from what your trucks earn, and keep
the plant powered and in repair. The player balances:

1. upgrading buildings,
2. hiring and promoting workers (every hire and promotion raises the payroll),
3. heat (metal leaves furnaces hot and cools while it is carried; some steps need it hot),
4. logistics (people walk the map: distance and obstacles matter),
5. power (a generator, its operators, power poles with limited reach),
6. wear (buildings deteriorate; builders keep them up).

Engineering is built on the same system afterwards, adding its own roles and buildings.

## Owner decisions (2026-12-07)

**Money**
- Money ($) is a new currency. Physics, Chemistry and Biology keep entropy; Metallurgy and Engineering use money.
- Money is earned from truck orders.
- Workers do **not** survive a prestige.
- **Research and Improvements** cost money in crew worlds.
- **Prestige:** a crew world adds to the prestige currency from its **lifetime money earned** in the run (a net-worth
  calculation).
- **Ore veins:** a few base ore veins on the map. They start without a harvester on them, the player can tap them for
  raw ore and sell it for cash when short, and they can't be deleted. This is the way out of a cash crunch.

**Workers and payroll**
- **Payroll:** every worker has a salary, paid periodically. Hiring needs a steady income that covers the new salary.
  Promotions improve a worker and raise their salary. ~~There is no hard cap on workers: income limits the crew.~~
  **Amended 2026-12-07:** the crew is capped at about **100** by beds in crew quarters (see Crew size).
- **Research needs delivered goods (2026-12-07, owner):** besides money, each research needs goods hauled to the lab
  before its timer starts, so the production chain matters, not just cash (see Research goods).
- **Unpaid workers:** if payday can't be met, they strike (a strike sign over them) until they are paid. Nobody quits.
- **Roles:**
  - miners (Metal Harvester),
  - smelters and forgers (the furnaces),
  - operators (the power plant),
  - transporters (carry everything),
  - loaders (truck dock),
  - builders (construction, power poles, maintenance).
- **On the map:** all workers are visible, working at their sites. Promoted workers wear different uniforms.

**Transporters**
- Transporters replace belts in Metallurgy.
- They walk freely along the shortest path and never through obstacles. With no path, they stand confused, with a
  question mark over the head.
- An **automatic job board** decides what they carry where (see Rules).

**Power and builders**
- Buildings need power from a generator, and the power plant needs its own workers.
- Builders construct buildings and put up power poles. Power lines reach only so far, and every building must be
  connected.
- Builders have one toggle: **Build** or **Maintain**. On Maintain they go by themselves to the buildings that need it.
- Buildings deteriorate. The rate depends on Improvements research.

**Trucks**
- Trucks at the side of the map replace Maxwell's Demon.
- Transporters bring stock to the dock, loaders load it, and the truck drives off and pays for its order.
- More loaders unlock more trucks.

**Other decisions**
- **Managers** are removed from every world (and manager upgrades with them).
- **Buildings and items:** 5-6 buildings split out of the Materials Forge; pig iron, silicon, alumina and copper added.
- **Saves:** nobody is in Metallurgy yet, so no save migration is needed for it.

## Rules (proposed; balance numbers come in C10)

### Money and payroll
- **Payday:** every 60 s of factory time, salaries are taken from money. Once the first salary is running, a **wheel
  timer** in a corner of the HUD counts down to payday.
- **Net income** is a rolling average over the last few paydays: truck revenue minus payroll.
- **Hiring a worker of salary `s`** needs `netIncome >= s` (plus a small margin) and enough money for one payday.
  **Promotion** uses the same gate, for the salary difference. This is the "steady income" rule, and it is why no cap
  is needed.
- **Strike:** if a payday can't be met in full, workers strike, newest first, until the shortfall is covered. They
  return at the next payday that covers them. Trucks still pay for what was loaded, so a factory recovers.
- **Prestige:** money and all workers reset. Each run starts with a **seed grant**, enough to get started (the first
  miner, transporter, loader, builder and operator). The amount is set by the economy scaling in C10.
- **Out of cash:** the base ore veins can always be tapped (like a manual field tap) for raw ore, and raw ore can be
  sold straight for cash. Veins can't be deleted, so a stalled factory can always restart.

### Workers
- A worker is an entity with a role, a level (promotion, 1-5, each with its own uniform), a salary and a job.
- **Site roles** (miner, smelter, forger, operator, loader) fill a building's **job slots**. Slots come from the
  building's level. Each filled slot adds work rate; a building with no worker of its role does not run.
- **Promotion improves:**
  - site roles: work rate,
  - transporters: speed and carrying capacity,
  - builders: build and repair speed,
  - loaders: loading speed.
- **Crew size (2026-12-07, owner: ~100 workers; supersedes the ~200 rule):** the crew is capped by **beds in crew
  quarters**, a building the player builds up to about **100** beds. Income alone never limited the crew in the
  simulator (the player hires whatever pays back; salaries x2 still gave 226 workers), so the cap is explicit. To make
  100 people run the factory:
  - each worker does **2x** the site work it did in the ~200 model (one craft at a time, faster),
  - each promotion level still adds **+100% work** (fee 10 paydays of the new salary), so the crew is near level 5
    by the end of a run,
  - transporters carry **8** (the hand cart, see Logistics),
  - at the cap, a worker can be **retrained** onto another post for free (keeps its level), so the player reshapes
    the crew as new chains unlock instead of firing and hiring.
  Simulator (`scripts/crew_sim`, planner player): first Metallurgy prestige **3h 11m** (target 3h 12m), Superconductors
  run **5h 05m** (4h 53m before, +4%), no strikes. Crew at the first prestige: 25 miners, 24 smelters, 9 forgers,
  2 operators, 33 transporters, 4 loaders, 3 builders. The time is set by the research timers; without goods and with
  the cap the planner gets 3h 28m, so the cap itself costs little.

### Research goods
- **Rule:** a research's timer starts only when its money is paid **and** its goods are delivered to the lab. The
  goods are the newest product the research before it unlocked, so every research proves the last chain works:

  | Research | Goods (simulator default, 10% of the research's $ cost) |
  |---|---|
  | Base Metals | 126 hematite |
  | Roasting | 60 chalcopyrite |
  | Steelmaking | 29 iron oxide |
  | Electrolysis | 6 steel |
  | Light Alloys | 21 aluminium ingots |
  | Semiconductors | 12 titanium alloy |
  | Superconductors | 11 semiconductor wafers |
  | Metamaterials | 5 superconductors |

- Transporters haul research goods **before** truck orders (job board priority), and finished goods before inputs.
- **Values rise per chain step:** every item is worth **+30% per chain step** on top of its base value (iron oxide
  x1.3, steel x2.2, titanium alloy x2.9), so a refining worker earns clearly more than a miner. Before this, one
  refining worker earned about what one miner did, and the capped crew just sold raw ore. Copper and silicon (whose
  ids collide with the cheap Physics atoms) are priced from their inputs.
- **Prestige conversion:** with a 100-person company earning more per head, net worth is **3,000 e per $** of
  lifetime money (was 100,000), which gives today's prestige currency (31 vs 30 and 61 vs 57) and puts the money
  threshold just before the last research, so both money and production matter.
- **Engineering (c12)** builds on this with multi-part assemblies and bigger orders; delivered goods start here in
  Metallurgy because without them Metallurgy's crew doesn't affect pacing.

### Logistics (job board)
- Every building posts **needs** (input below target) and **ready output**.
- A free transporter takes the job with the best score: priority, then walking distance. It walks to the source,
  picks up up to its capacity, and walks to the destination.
- **Transporter pace (2026-12-07, owner):** walk at **0.2 tiles/s** at level 1, the speed the A+ walk animation
  plants its feet at (no sliding; playback rate follows speed, so promoted transporters stride faster). To keep the
  crew size, a transporter carries **8 items** in a **hand cart** (was 4, the 4-ingot stack in the carry clip; the
  cart needs its own carry/push clip in C4), and maps keep trips short: a storage pile or dock within about **5 tiles**
  of the buildings it serves. With 4 items, a third of the 100-person crew hauled and the run took 3h 24m; with the
  cart, 33 transporters and 3h 11m.
- **Destinations:** a building that needs the item. Otherwise the truck dock, if an open order wants it. Otherwise
  a storage pile.
- **Player priority:** each building has High / Normal / Off.
- **Pathing:** grid paths around buildings and obstacles, shortest first. A flow field per destination keeps it
  cheap with many workers. With no path, the worker stands confused (a "?" over the head), and the job returns to
  the board after a timeout.

### Heat
- Items leave furnaces hot and cool over time, **including while carried**.
- Hot-input recipes only accept items above a heat threshold: the Wire Drawer takes hot copper, a rolling step takes
  hot steel. Cool input is refused, and the transporter takes it to storage instead.
- Slow transporters or long walks therefore cost output: they push the player to promote transporters and to lay
  out the factory well.
- The cooling look already in the game (#839) switches from "distance to a forge" to the item's real heat.

### Power
- **Generator:** a coal-fired power plant produces eV and needs operators. Transporters deliver its coal, so power
  ties into logistics: no coal, no power.
- **Power poles:** builders put them up. Each pole links to others within `lineReach` tiles. A building is
  connected if it sits within a pole's reach on a network that includes a generator.
- **Unconnected or unpowered buildings** don't run, and show a "no power" sign.
- **Reuse:** the proximity grid (`PowerGridSystem`, per-network eV pools #831) already does most of this. Poles are
  relays that builders build, and a power line is drawn between linked poles.

### Builders, construction and wear
- **Construction:** placing a building (or pole) in a crew world creates a **construction site**. Builders on Build
  bring it up over its build time; it costs money, not entropy.
- **Wear:** each building has a condition from 100% to 0%, lost at `wearRate`. Improvements research lowers the rate.
  Below 50% it slows; at 0% it is broken and stops.
- **Maintenance:** builders on Maintain go by themselves to the lowest-condition building in reach and repair it.
  The toggle is per builder.

### Trucks and orders
- **Truck dock:** at the side of the map, with truck bays. Bays unlock as more loaders are hired.
- **Each arriving truck has an order:** items and quantities, with a payment above list price for harder items.
  Transporters bring stock, loaders load it, and the truck leaves and pays. Orders have no deadline: a truck waits
  until it is full.
- **Orders follow progress:** early orders ask for ingots, later ones for superconductors.
- **Replaces Maxwell's Demon** in crew worlds. The world's delivery tasks (the gate to the next world) count goods
  shipped on trucks.

### Offline / idle
- **Model:** a steady-state snapshot at save time, like `RebuildIdleSnapshot`. Throughput is the minimum of
  production, transport capacity (transporters x capacity / average trip time), loading capacity and order demand.
- Payroll is subtracted. If the snapshot's net income is negative, the factory is treated as striking.
- Wear is applied against the snapshot's builder maintenance capacity. Buildings can't break offline beyond the
  online rule (keep it friendly).

## Phases (one PR each unless noted)

| Phase | Content | Estimate |
|---|---|---|
| **C0 Spike** | Pathfinding + 200 walking agents on a low-end Android phone at 30 fps (the owner accepts 200 if the grid-size research keeps maps within it: find the largest grid that stays at 200 agents) (flow fields, ECS/Burst, instanced worker mesh); Blender worker concept (base human, roles, uniforms) for the owner to pick. **Go / no-go gate.** | 1 wk |
| C1 Managers out | Remove managers and manager upgrades from every world: data, save fields, shop, achievements, tutorial, tests. The prestige currency goes to prestige-shop upgrades only (owner) | 1 wk |
| C2 Money + payroll | Money currency, crew-world flag on worlds, payday + wheel timer, net income, hire/promote gates, strikes, seed grant, base ore veins (tap, sell, undeletable), research + improvements in money, prestige from lifetime money, crew quarters (bed cap ~100) + free retraining, Crew panel UI | 2 wk |
| C3 Buildings + chain | Split the Materials Forge into 5-6 buildings, add pig iron / silicon / alumina / copper, move recipes, research chain; Forge glow looks (concepts first) | 2 wk |
| C4 Agents + job board | Worker entities, flow-field pathing, the confused state, site workers in slots, transporters replacing belts in crew worlds, priorities | 3 wk |
| C5 Trucks | Dock, bays, orders, loaders, payment; world delivery tasks via shipments; research goods delivered to the lab (job board priority over orders); Demon off in crew worlds | 1 wk |
| C6 Power + builders | Power plant + operators, construction sites, poles + lines + connectivity, Build/Maintain toggle, wear + Improvements research | 2.5 wk |
| C7 Heat | Item heat while carried, hot-input recipes, cooling look from real heat | 1 wk |
| C8 Worker art | Final rigged worker, 7 roles x 5 uniforms, walk / carry / work / confused animations baked for mobile (vertex animation) | 2 wk (parallel with C4-C6) |
| C9 Offline | Steady-state snapshot for crew worlds, payroll and wear offline | 1 wk |
| C11 One world | Merge Metallurgy into Engineering (data, gates, UI, tests); assembly buildings + the 7 Engineering recipes on the crew; Engineering research with goods; megastructure site built by the crew; Biology supply truck; sim + sandbox extended | 2 wk |
| C10 Finish | Balance (economy-balance.md, prestige_plan.py), Metallurgy tutorial + intro dialogue EN + ES, docs, performance pass | 2 wk |

**About 18.5 weeks of work, or about 16.5 with the art in parallel.**

## Schedule

**Rescheduled 2026-12-08 (owner).** The betas test up through Biology. The Engineering world lands for the second test
phase, the soft launch:
- **c2** runs 2026-12-09 to 2027-04-16.
- **m7:** the world goes on in the soft-launch build on 2027-04-19.
- It is tested during the soft launch (04-05 to 05-14) and must be solid by the global RC (05-17).
- **c13:** Metallurgy and Engineering are hidden behind a flag in beta builds, before the closed beta.
- It is the one exception to the content lock (2027-03-26), behind the flag until m7.
- **Order of work:** C0 is done (the phone test is pending). C1 (managers out of every world) comes before the closed
  beta (2027-01-18), because testers play the entropy worlds. Then C2-C9, C11, and C10 last.
- **Cut line at the content lock (03-26):** if C4-C6 are not in, Engineering ships as the first update after global
  launch.
- **Heat (C7)** stays in, and it is the first cut if C11 or C10 run long.
- Closed-beta and open-beta work wins any clash.
- **Handoff:** `engineering-world-handoff.md` has the full state for a fresh session.

## One world: metalworking to megastructures (2026-12-08)

**Owner:** "one combined world where we start with our metal working and end by creating our megastructures". This
replaces c12, Engineering on the crew as a separate world after Metallurgy.

The data already chains this way. Engineering's items are made from Metallurgy's outputs, and the Dyson Sphere stages
use Engineering's items. The run is one company climbing one chain:

| Step | Made from (game data) | Craft |
|---|---|---|
| Ores to metamaterials | the chain in "Research goods" (Base Metal Ores ... Metamaterials) | |
| Circuit board | 1 semiconductor wafer + 2 copper wire | 1800 s |
| Plasma containment ring | 2 superconductor + 2 titanium alloy | 2400 s |
| Orbital frame | 3 titanium alloy + 2 carbon fibre + 2 steel | 3600 s |
| Quantum processor | 2 circuit board + 1 superconductor | 2400 s |
| Antimatter cell | 1 containment ring + 2 aerogel | 3600 s |
| Graviton lens | 2 metamaterial + 1 quantum processor | 5400 s |
| Dyson node | graviton lens + orbital frame + antimatter cell + **1 ecosystem (Biology)** | 7200 s |
| **Dyson Sphere** | 5 stages: 10 to 100 nodes, 5 to 80 frames, 2 to 30 lenses (`megastructure` in game data) | |

Research runs on from Metamaterials into Engineering's tree: Circuitry, Containment, Structures, Antimatter,
Gravitics, Dyson Engineering. Each needs delivered goods, the same rule as "Research goods".

**Proposed rules (owner to confirm):**
- **The megastructure is built by the crew:** haulers deliver each stage's parts to a megastructure site, then builders
  put the stage up. Stage rewards stay as they are (output, speed and prestige multipliers).
- **Roles stay at 7:** forgers run the assembly lines, so the worker art (7 roles x 5 uniforms) doesn't grow. An
  eighth role (technician) is an option if assembly should feel different.
- **Ecosystem from Biology:** a supply truck at the dock brings it from the Biology world's stock. This is the one
  cross-world input. The alternative is a crew-made stand-in item.
- **Buildings:** 2-3 assembly buildings (Assembly Line for boards, frames and rings; Clean Room for processors and
  lenses; Antimatter Lab for cells), plus the megastructure site. Concepts first, as with the Forge buildings.

**What changes in the game (C11 below):**
- **Worlds and gates:** world_metallurgy is removed and its items, research, site and grid-expansion lines move to
  world_engineering (named Engineering). Biology's "Path to ..." delivery stages unlock it, and the Metallurgy to
  Engineering delivery stage goes.
- **Content that follows:** music, backdrop (one instead of two), Worlds UI, PvE and achievements that name either
  world, prestige snapshots, content tests (MetallurgyContentTests and others) and localization.
- **Saves:** only testers have been in either world. Reset that world's progress on load (no migration), as already
  decided for Metallurgy.
- **Pacing:** today's Metallurgy and Engineering runs become one world's runs. The crew sim gets the Engineering chain,
  with today's Engineering timing as targets, and the sandbox gets the same data.

**Schedule:** the work grows by about 2 weeks (C11), with about 0.5 week saved on backdrops (one world, not two). c2
already fills the window to the content lock. **Recommendation:** move C7 Heat (1 wk) to post-launch and take the rest
from C10's buffer, so the date holds. **Superseded 2026-12-08:** the world now lands for the soft launch (see "Schedule"), so the extra
weeks fit and Heat stays in.

## Sandbox scene (2026-12-08)

`Assets/Scenes/Dev/EngineeringSandbox.unity` (branch `feat/engineering-sandbox`) plays the crew economy without the
game: no save, services or game singletons. It opens on its own in the Editor (dev scene rule). On a phone, type
`engineering` in the dev console, close the app and reopen it (one launch only).

- **Code:** `Assets/Scripts/Engineering/`. `EngSim` is the plain C# model (map, buildings, workers, job board, payday,
  strikes, power, trucks, research with goods), with no Unity calls so tests run it headless (`EngSimTests`).
  `EngineeringSandboxController` draws it (the C0 A+ workers and the CrewInstanced shader) and plays it through IMGUI.
- **Data:** `Resources/Engineering/engineering_sandbox.json`, written by `scripts/crew_sim/export_sandbox.py` from
  the crew sim's defaults, so the sandbox plays the tuned numbers.
- **Plays:** a 30x22 map with ore veins and rocks, plus a starting dock, lab and crew quarters (20 beds; more quarters
  add beds up to the limit of 100). You place buildings, and builders walk over and put them up. Hiring needs a free
  bed and cash for the next payday. Workers walk to their posts at 0.2 tiles/s (haulers) or 0.4 (others). Haulers
  take jobs from the board in this order: lab goods, generator coal, building inputs, truck orders, then surplus to
  the dock. A worker with no path shows "?" and hands the job back after 4 s. Trucks order what the company makes,
  and loaders fill them. Goods at the dock that no truck wants sell at 80% on payday. Missing a payday means a strike
  until the crew is paid; nobody quits. You can tap veins for spot sales (6 a minute). Research needs its money and
  its goods at the lab. Lab hauling can be set to Auto (once cash reaches 20% of the cost plus two paydays, as in
  the sim), Now or Hold.
- **Test aids:** speed 1x-60x, a +$10k button, and quick research timers (x0.1).
- **Not in it yet:** power poles (power is one shared pool), wear and maintenance, heat, per-building hauling
  priorities and the job board UI, building upgrades, prestige, real building models.

## Answered (2026-12-07)

1. **Seed grant:** depends on the economy scaling (C10); enough to get started. Base ore veins (tap and sell) cover a
   cash crunch, and they can't be deleted.
2. **Research and Improvements in crew worlds:** money.
3. **Prestige:** from lifetime money earned in the run (net worth).
4. **Order deadlines:** none; trucks wait until full.
5. **Payday:** 60 s, with a wheel timer in a HUD corner once salaries are running.
6. **Generator:** burns coal, delivered by transporters.
7. **Workers' needs:** pay only.
8. **Prestige currency after managers:** prestige-shop upgrades only, for now.
9. **Performance target:** 200 workers is fine, as long as the grid-size research keeps maps at a size that needs no
   more.

## Still open (decide in the phase)

- Order generation: which items, quantities and price premiums per stage (C5, with the balance in C10).
- Salaries and promotion costs per role and level, and wear rates (C10).
- Worker and building looks: Blender concepts for the owner to pick (C0, C3, C8).
