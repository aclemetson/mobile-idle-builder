# ECS Patterns (DOTS/Entities)

**Scope:** How systems, components, authoring, and the Mono↔ECS boundary work here. Read before writing or modifying any ECS code.

> Verified against: `5431d1a`, 2026-11-07 (ResearchEffects row #339); BeltSettings + collector level rows 2026-11-11; earlier `deea0a4`, 2026-06-11; EntropyWallet + CostReduction rows 2026-10-31 (#279); prestige multipliers live + research discounts + Entropy Surge 2026-11-11; FactoryClock 2026-11-19. If code contradicts this doc, trust the code and update this doc. Managers removed (C1), 2026-12-08.
> Power Relay (spreader) + shared `PowerCoverageMath` + placement radius preview added 2026-07-03.
> Range-limited node-to-node connectivity (`LinkRadius`/`IsGridLinked` now live) + dashed connection previews + `⚡` overlay toggle added 2026-07-04.

## Component inventory (`Assets/Scripts/Components/`)

Singletons (one entity each, baked in the SubScene): `PlayerProgressData`, `PrestigeData`, `TutorialStateData`, `PlayerInventoryTag` (+ `InventorySlot` dynamic buffer).

Per-building: `BuildingData` (type, level, `ProductionSpeed`, `IsActive`), `GridPosition`, `BuildingTransformData`, `BuildingFootprint`, `RecipeProcessData` (RecipeID, CraftTime, Progress, IsCrafting, InputsSatisfied), `PlacedPortData`, `OutputDirectionData`, `BuildingLocalInventory`/`BuildingInventoryConfig`, buffers `RecipeInputSlot`, `RecipeOutputSlot`, `BuildingInputSlot`, `CraftStagingSlot` (creation buffer, one craft's inputs; `CraftStaging`), `BuildingOutputSlot`. Tags: `EntropySinkTag`. Other: `ConveyorSegmentData` (+ the `ConveyorItem` buffer, `Components/ConveyorData.cs:27`/`:47`), `CollectorData`, `PowerNodeData` (generators + relays; incl. `LinkRadius`/`IsGridLinked`), `PowerConsumer` + `PowerStatus` (powered buildings), `ItemData`. Singleton: `PowerGridState`.

Buffer helpers live in `Assets/Scripts/Components/SlotBufferUtils.cs` (count/add/remove for inventory and slot buffers) — always use these, never hand-roll buffer loops.

## Anatomy of a system (copy `ProductionSystem.cs`)

Prefer **`ISystem`** (Burst); managed-heavy systems are `SystemBase`:

```csharp
[BurstCompile]
[UpdateInGroup(typeof(SimulationSystemGroup))]
public partial struct MySystem : ISystem
{
    public void OnCreate(ref SystemState state)
    {
        state.RequireForUpdate<PlayerProgressData>();   // gate until singletons exist
    }
    public void OnUpdate(ref SystemState state)
    {
        var progress = SystemAPI.GetSingleton<PlayerProgressData>();
        foreach (var (a, b) in SystemAPI.Query<RefRO<BuildingData>, RefRW<RecipeProcessData>>()) { ... }
        SystemAPI.SetSingleton(progress);               // write singleton back explicitly
    }
}
```

- Structural changes (destroy/create entities) inside iteration: the prestige reset uses `RunStateClearer.ClearLiveRunEntities(EntityManager)` (`SaveSystem/RunStateClearer.cs:21`, called at `PrestigeSystem.cs:90`) (query destroy of the run's buildings and belts). For other cases use a temp `EntityCommandBuffer` and play it back after the loop.
- **Item prices in Burst (#284):** `ItemValueTableSystem` (managed, `OrderFirst`) builds the `ItemValueTable` singleton, a blob of per-item prices by numeric id (`Starred` = baseSellValue x stars for inventory, `Demon` = SurplusSale.DemonPrice), and rebuilds it only when `ItemDatabase.Version` (load, remote overrides via `GameDataOverrides.ApplyItems`, `InjectForTesting`) or `ItemStars.Stamp` changes. `NetWorthSystem` and `EntropySinkSystem` are Burst `ISystem`s that read it (missing table = unknown-item prices: 0 / 1). A new runtime write to item values must bump `ItemDatabase.Version`; an ECS test that needs real prices adds `ItemValueTableSystem` to its world.
- **Burst work plus managed effects (#277):** `ConveyorSystem.OnUpdate` is plain C#; it runs the simulation as a `[BurstCompile] IJob` with `.Run()`, which lists what happened (`Deliveries`, `Sales`), then handles those lists with managed services. Its lookups are cached: rebuild when a query's `GetCombinedComponentOrderVersion` moves (created, destroyed, component added) or a changed-version filter is not empty (data written in place). A system doesn't see its own writes as changes. Give a filtered query its own component set, or it shares the filter with the system's other query on the same set.
- Managed calls (services, logging) are allowed only in **non-Burst** systems — `PrestigeSystem` calls `AchievementService.Instance?.NotifyPrestige()` because it is not Burst-compiled. Never call managed code from a `[BurstCompile]` method.
- Ordering: declare `[UpdateAfter(typeof(...))]` if you depend on another system's writes in the same frame.

## Authoring/baking (`Assets/Scripts/Authoring/`)

SubScene `Assets/Scenes/GameScene/TestSubScene.unity` holds authoring GameObjects; bakers convert them to entities at bake time. `PlayerInventoryAuthoring.cs` is the singleton-entity pattern: one authoring component bakes `PlayerInventoryTag` + `InventorySlot` buffer + `PrestigeData` defaults (`PlayerInventoryAuthoring.cs:42-46`) + `PlayerProgressData`. **A new singleton component is added in an existing authoring baker, not by creating a new SubScene object** — extend `PlayerInventoryAuthoring`'s baker and set defaults that match the `SaveData` field defaults (the ECSLoadBridge comment "defaults match SaveData defaults" is a real invariant).

Runtime entity creation (buildings placed during play) bypasses baking: `Assets/Scripts/Gameplay/BuildingPlacer.cs` creates entities directly with `EntityManager` (`PlaceBuilding()` sets `BuildingData.ProductionSpeed` from `BuildingSO.ProductionSpeedForLevel` at `BuildingPlacer.cs:69` and `RecipeProcessData.CraftTime = recipe.baseCraftTime` at `:85-93`).

## Sanctioned Mono↔ECS bridge patterns (pick one, don't invent)

1. **Load/flush singletons** — `ECSLoadBridge.ApplyLoadedSave()` / `FlushToSave()`: cached `EntityQuery` + `GetSingleton`/`SetSingleton`. For persisted state.
2. **Write-through on live purchase** — `ECSLoadBridge.AddEntropy()` (`ECSLoadBridge.cs:279`): guarded by `IsLoaded` and `query.IsEmpty`. For services granting currency.
   - **Spending entropy** (any purchase): `EntropyWallet.TrySpend(progressQuery, cost)` (or `SpendUpTo` for post-placement charges). Do not write `BaseCurrency -=` yourself.
3. **Direct query from UI** — `HUDController` / sub-controllers cache an `EntityQuery` in `SetECSContext(EntityManager)` and read singletons per-refresh (`PrestigeShopSubController.cs:31-36`). UI writes singletons only for player actions (e.g., purchase deducts `PrestigeData`).

Rules: always check `query.IsEmpty` before `GetSingleton`; never touch ECS before `ECSLoadBridge.IsLoaded`; remember anything written to ECS must be covered by `FlushToSave()` or it won't persist (see `save-system.md`).

## Where multipliers actually apply (gap map — important for new bonus features)

| Multiplier | Live ECS production | Idle snapshot | UI/cost |
|---|---|---|---|
| `BuildingData.ProductionSpeed` (upgrade level) | YES (`ProductionSystem.cs:81`) | YES (2026-12-07): crafters via `getCraftSpeed` = `GridSaveService.CraftIdleSpeed` (`ProductionSpeedForLevel`), collectors via `CollectorIdleRate` | shown in inspector |
| `PrestigeData.SpeedMultiplier` (Assembly Line; pure prestige value, the timed speed boost is NOT composed in) | YES — `ProductionSystem` craft progress and `CollectorSystem` harvest timer, composed with `GlobalProductionBonus.SpeedMult` | YES (`GridSaveService.RebuildIdleSnapshot` `speedMult`; the speed burst is NOT folded in, `OfflineCollectionService.BoostWeightedSeconds` weights the time away instead) | building inspector value rows (`ReadOutputMult`) |
| `PrestigeData.OutputMultiplier` (Quantum Yield) | YES — deposit multiplier in `ProductionSystem` and `CollectorSystem`, composed with `GlobalProductionBonus.OutputMult` | YES (folded into the per-source output multiplier) | building inspector value rows |
| `PrestigeData.CostReduction` | n/a | n/a | YES (`EntropyWallet.ReducedCost`: HUD build list + `OnBuildingPlaced`, `DemolishRefund`) |
| Collector speed level (`CollectorData.OutputRate` = `BuildingSO.CollectorRateForLevel`: `base_output_rate` at Lv1, the level's `upgrade_levels.output_rate` above) | YES - set at placement and load (`BuildingPlacer`, saved `level`) and on a speed upgrade (`HUDBuildingInspectorSubController.OnSpeedUpgradeBought`); `CollectorSystem` reads it. Before 2026-11-11 it was set once from the base rate, so Harvester upgrades did nothing | YES - `IdleGraphAnalyzer` `getCollectorRate` per building (`GridSaveService` passes the level-aware rate) | inspector "Output rate" |
| `GlobalProductionBonus.{OutputMult,SpeedMult}` (megastructure stage rewards, singleton on the player entity) | YES — `ProductionSystem` scales craft progress by `SpeedMult` and deposit qty by `OutputMult`; `CollectorSystem` scales deposit by `OutputMult` (both Burst, `HasSingleton`-guarded) | YES — folded into `GridSaveService.RebuildIdleSnapshot` (`SpeedMult` into `speedMult`, `OutputMult` into the per-source output multiplier) | Megastructure panel; `MegastructureService` writes the singleton on load / stage completion |
| `ResearchEffects.ConveyorSpeedMult` (research `effects`, singleton on the player entity; 1 + sum of `ConveyorSpeed` values, #339) | YES - `ConveyorSystem` advances belt items by `dt * mult / TransportTime`; `BeltPrimer` divides the chain transport time by it | NO - `IdleGraphAnalyzer` uses steady-state rates, never belt time | Research card line "+100% belt speed" (Transportation I x2, II +200% for x4 total); inspector speed-upgrade warning via `BeltCapacity`; `ResearchService` rewrites the singleton (dirty flag pushed from `Update`) on load / unlock / prestige reset |
| `FactoryClock.Rate` (speed burst: 2 while `speedBoostExpiryUtc` runs; `FactoryClockSystem`) | YES - scales delta time in `ProductionSystem`, `CollectorSystem`, `ConveyorSystem` (TryGetSingleton, missing = 1) | NO - snapshot unboosted; offline time weighted by the burst window | belt lattice scroll (`ConveyorVisualizer`) |
| `BeltSettings.ItemsPerTile` (game_config `belt_items_per_tile`, default 2, max 4; baked on the player entity by `PlayerInventoryAuthoring`) | YES - `ConveyorSystem` spaces belt items `1 / ItemsPerTile` tiles apart, so belt throughput = speed x ItemsPerTile; `BeltPrimer` primes at that spacing. Both fall back to 2 when the singleton is absent (tests) | NO - steady-state rates only | none (data only) |

If a feature needs a bonus to affect live production, either (a) bake it into `BuildingData.ProductionSpeed` at every site that sets it (`BuildingPlacer.cs:69`, upgrade at `HUDBuildingInspectorSubController.cs:303`, restore via `GridSaveService.LoadGrid` → `BuildingPlacer.PlaceBuilding`), or (b) make `ProductionSystem` read a singleton multiplier (one site, affects everything). Option (b) is simpler and is the recommended approach — but then also update `GridSaveService.RebuildIdleSnapshot()` so offline earnings stay consistent. **The megastructure feature is the worked example of (b):** the blittable `GlobalProductionBonus` singleton (baked on the player entity in `PlayerInventoryAuthoring`, written by `MegastructureService`) is read live by `ProductionSystem`/`CollectorSystem` and folded into the idle snapshot — copy this pattern for any future global multiplier rather than the per-placement baking. Live deposits use `OutputCarry.Take` (`Components/OutputCarry.cs`): the fraction of a fractional output multiplier is carried on the building (`RecipeProcessData.OutputCarry`, `CollectorData.OutputCarry`) to later crafts, so a 1.1x bonus on a 1-item recipe pays 11 items per 10 crafts instead of flooring to nothing. `ItemValue` readouts show that long-run average.

**Managers were removed in C1 (2026-12).** Per-building bonuses are gone: `ProductionSystem` and `CollectorSystem` start `outMult` at the global output multiplier, and `PowerGridSystem` uses `PowerConsumer.DrawEV` as is. The multiplier map above lists what is left.


## Power (proximity grid, single shared pool)

`PowerGridSystem` (`[UpdateBefore(typeof(ProductionSystem))]`, Burst) runs every frame and is the real power model:
- **Components.** Power nodes (generators AND relays) carry `PowerNodeData` (`MaxEV` = output eV, `InfluenceRadius` = coverage tiles, `LinkRadius` = node-to-node connection range, `IsGridLinked` = sim-computed connectivity result); consumers carry `PowerConsumer { DrawEV }` + `PowerStatus { IsConnected, ThrottleRatio }`. A singleton `PowerGridState { Supply, Draw, Ratio, ConnectedCount, DisconnectedCount, TotalNodeCount, LinkedNodeCount }` is created in `PowerGridSystem.OnCreate` and published each frame for the HUD + telemetry. All baked in `BuildingPlacer` from `BuildingSO` flags (`isPowerSource`/`requiresPower`) and per-level helpers `BuildingSO.PowerOutputForLevel`/`InfluenceRadiusForLevel`/`LinkRadiusForLevel`/`PowerDrawForLevel`; re-baked on upgrade (`HUDBuildingInspectorSubController.OnSpeedUpgradeBought`) and on load (`GridSaveService.LoadGrid` → `PlaceBuilding`). (`LinkRadius`/`IsGridLinked` were vestigial before 2026-07-04 — now live.)
- **Connectivity flood.** Before computing coverage, the system gathers every power node and floods connectivity: a node is *grid-linked* if it is a generator (`MaxEV > 0`) or chains, link by link, to one. Two nodes link when within `max(LinkRadiusA, LinkRadiusB)` of each other (footprint distance, same circle-vs-rect test as coverage). The result is written back to each `PowerNodeData.IsGridLinked`. **Only grid-linked nodes provide consumer coverage** and only linked generators add to `Supply` — a stranded relay (not chained to a generator) contributes nothing. Generators are always linked (seeded true), so `Supply` is unchanged from the pre-2026-07-04 behaviour; only relay coverage now depends on being wired in.
- **Model.** A consumer is *connected* if **any part of its footprint square overlaps a LINKED node's circular power area** (touching counts — a geometric circle-vs-rectangle overlap, NOT a cell-centre gap, so a square that only partially reaches into the radius still connects). The circle is centred on the node footprint with radius `Rc = InfluenceRadius + halfOfItsLargerDimension` (tiles), so along an axis it reaches exactly `InfluenceRadius` tiles past the node's edge — matching the ring the player sees. Global `Supply` = Σ linked generator `MaxEV`; global `Draw` = Σ connected consumers' `DrawEV × AppliedPowerMult`. `Ratio = Draw <= Supply ? 1 : Supply/Draw`. Each consumer's `ThrottleRatio` = connected ? `Ratio` : 0.
- **The overlap test** (closest point of the target square, each cell spanning ±0.5, to the circle centre ≤ `Rc`) lives inline in the Burst `PowerGridSystem.FootprintWithinRadius`/`IsWithinAnyGenerator`, and — for managed callers — in the shared `PowerCoverageMath.FootprintWithinRadius` static (`Assets/Scripts/Grid/`), which `GridRenderer` (coverage preview) and `BuildingVisualizer` (placement radius highlight) route through. The node-to-node link test is `PowerCoverageMath.NodesLinked` (ORs both footprint orderings for symmetry, radius = `max` of the two link ranges), mirrored inline in the Burst system. Change one, change all; unit spec is `PowerCoverageMathTests`.
- **Generators vs. Power Relays.** A **Power Relay** is still modeled purely as data: `is_power_source: true` + `base_output_ev: 0` → `MaxEV 0` (adds nothing to `Supply`) with a **large `influence_radius_tiles`** AND a **`link_radius_tiles`** so it can chain to a generator. It *extends coverage* without generating eV — but only while grid-linked; a relay out of link range of any generator is stranded (`IsGridLinked=false`) and provides no coverage at all. Generators keep a **small** influence radius (`basic_generator` 2→5) + link range 4→7; relays a **large** influence radius (`power_relay` 5→8) + link range 6→9. See `PowerGridSystemTests` relay/stranded cases.
- **Connection visualization** (`Assets/Scripts/Grid/`). `PowerConnectionGraph` (managed, unit-testable `BuildEdges`/`ComputeConnectivity` + an ECS `GatherFromEcs`) is the read-only mirror of the flood. `PowerConnectionRenderer` draws pooled dashed lines. Three views share them: the placement preview (`BuildingPlacementController.ShowConnectionPreview`, ghost → in-range nodes, torn down in `HideRadiusPreview`), the selection preview (`HUDBuildingInspectorSubController.ShowSelectedConnections`), and the map-wide `PowerConnectionOverlayController` toggled by the `⚡` HUD button (`HudChromeSubController.TogglePowerConnections`, persisted in `SettingsData.showPowerConnections`). The overlay draws both the dashed links AND a coverage ring (`PlacementRadiusIndicator`) around every grid-linked node. Note: flat ground decals that use a **transparent** material (the dashed lines; the generator/relay ripples) must render in a queue **after** the floor tiles (URP Unlit Transparent, queue 3000, no depth write) — they set `renderQueue = 3200` — or the floor sorts on top of them. The opaque radius ring writes depth and needs no such bump.
- **Gating.** `ProductionSystem` multiplies progress by `PowerStatus.ThrottleRatio` (0 = stalled/disconnected, <1 = brownout) and won't auto-start at ratio 0. Buildings without `PowerStatus` run unthrottled.
- **Nothing new is persisted** — power state recomputes from saved positions/levels on load. The legacy `CurrentEV` clamp is retained (kept for `PowerGridSystemTests`). No per-generator budgets, no power lines/routing, no recipe-dynamic draw (v1).

## Scheduled job chains without a main-thread Complete (crew agents, C4a)

`CrewMoveSystem` (`Assets/Scripts/Crew/`, non-Burst `ISystem` because it touches the managed `CrewFlowFieldCache`) is the pattern for a per-frame simulation that must not stall the main thread:
- One chain per frame, nothing completed in `OnUpdate`: `cache.ScheduleRebuildStale(2, dep)` (at most `CrewFlowFieldCache.MaxRebuildsPerFrame` stale flow fields, `BuildFlowFieldJob` parallel) -> `CopyPositionsJob` (IJobEntity, `[EntityIndexInQuery]`, writes a position snapshot, no `ToComponentDataArray`) -> `BinAgentsJob` (counting sort by cell) -> `MoveAgentsJob` (parallel IJobEntity, reads the snapshot for separation) -> `Dispose(handle)` on the TempJob arrays. The final handle becomes `state.Dependency`.
- **Readers of the agents** (renderer, `CrewAgentSync`) go through `EntityQuery` / `EntityManager`, which sync with the move job because it writes `CrewAgent`; none of them is per-frame work on the main thread except the renderer's one read.
- **The cache's NativeArrays are not component data**, so ECS cannot order them: the system stores the final handle in `CrewFlowFieldCache.Pending`, and every main-thread write to the cache (`SetBlocked`, `GetOrAddDestination`, `ReleaseUnused`, `Dispose`) completes `Pending` first. Those are rare events (an obstacle change, a roster change), never per-frame.
- `ScheduleRebuildStale` marks a slot built the moment it is scheduled; the job writes it before any job chained after it reads it. Agents walk on the old field until then (an unbuilt field reads Unreachable, so a new destination shows Confused for a frame or two; the renderer hides the "?" for the first 0.5 s).
- The `CrewNav` singleton never changes after it is created (`ToNav(wholeCapacity: true)`): writing it from the main thread would sync the move jobs.
- Only `CrewSpikeStats.CompleteForTiming` (the CrewSpike scene's readout) and `ForceSingleThread` complete inside the update.

## Testing ECS

EditMode tests create a private `World` + system instance and tick it manually — copy `Assets/Scripts/Tests/ProductionSystemTests.cs` (creates entities, sets `BuildingData{ProductionSpeed}`, asserts `Progress` advanced by `dt × speed` at `:158`) or `PrestigeSystemTests.cs`.

**`AutomationIncome` singleton (Statistics panel):** blittable `{ double Total; double Unboosted }` on the player entity (`Unboosted` = same income with the Cyclotron `EntropyIncomeBoost` divided out; the Entropy Surge prices from it) (baked 0 in `PlayerInventoryAuthoring`, not saved). Incremented, `HasSingleton`-guarded, at the three places automation adds entropy: `EntropySinkSystem` (`SystemAPI.SetSingleton`), `ConveyorSystem` surplus sales (`PaySurplus`, after its Burst job), and `ProductionSystem` escaping byproducts (Burst, `GetSingletonRW`). Nothing else counts (tutorial rewards, prestige, manual sales, ads). `UI/IncomeRateTracker` samples it each second into `Services/RollingRate`; a drop in Total (reload/prestige recreates the entity) clears the buffer.

## Main-thread hauling beside the move jobs (crew transporters, C4b)

`CrewHauler` (`Assets/Scripts/Services/`, plain C#, ticked every 0.25 s by `CrewService`) reads and writes ECS buffers (`BuildingOutputSlot`, `BuildingInputSlot`) and the agents' `CrewAgent` / `CrewHaul`. It stays off the Burst jobs like this:
- **It never writes a buffer from a job.** Pickup and drop are main-thread `EntityManager.GetBuffer` + `SlotBufferUtils` calls, done only for the agents that are Arrived at their stop. `CrewHaul` is written only by the hauler (the move jobs never touch it; they write `CrewAgent` only).
- **It completes the move dependency before touching `CrewAgent`:** `Tick`/`Abandon` call `cache.Pending.Complete()` first (the cache's `Pending` is the final handle of the move chain), and every `EntityManager.GetComponentData`/`SetComponentData<CrewAgent>` syncs with the move job as well. At 4 Hz that is cheap; nothing here runs per frame.
- **No `Fields` reads.** The hauler never reads the flow-field arrays (the rebuild job writes them). Reachability comes from `cache.Blocked` (written only on the main thread, under `Pending.Complete()` in `SetBlocked`) via `CrewHauler.Components`, and destinations through `GetOrAddDestination` (which completes `Pending` when it takes a new slot).
- **`EntropySinkSystem`** (a Burst `ISystem` on the main thread) is the only thing that empties the Demon's `BuildingInputSlot`; the hauler adds to it from the main thread between frames, so there is no overlap.
- The renderer reads `CrewHaul` through its query (`ToComponentDataArray`); nothing writes it from a job, so that read never syncs with the move job beyond the `CrewAgent` read it already makes.

## A crew-world ratio beside CrewStaff (crew power, C6a)

Crew buildings carry two optional components written from the main thread (`CrewService.RefreshStaff` / `RefreshPower`, every 0.25 s) and read in `ProductionSystem` and `CollectorSystem`: `CrewStaff.WorkMult` (who works there) and `CrewPowered.Ratio` (how much power its network gives it). Both are absent outside the crew world (`CrewService.Update` removes them when another world goes live), and an entity without them runs as before, so no other world changes.
- `CrewPowered.Ratio` is multiplied into `powerRatio` in `ProductionSystem` (so the "start only when `powerRatio > 0`" gate also holds an unpowered building back) and into the crew multiplier in `CollectorSystem`.
- The power networks are solved in managed code (`CrewPower.Solve`), not in `PowerGridSystem`'s Burst pass, because supply depends on the roster and the plants' coal: a crew plant's `PowerNodeData.MaxEV` is written from the main thread to mirror it for the overlay.
- Coal is burned with `EntityManager.GetBuffer<BuildingInputSlot>` on the main thread, as the hauler does for drops. Never touch it from a job; completing the C4a move job's dependency is the `EntityManager`'s job here.

## UnderConstruction filters (crew construction, C6b)

`UnderConstruction { WorkLeft, Total }` is an optional component on a crew building that is still a site. Absent = built (so old saves and other worlds need nothing). It is added in `BuildingPlacer.PlaceBuilding(..., buildWork)` and removed by `CrewHauler.TickBuilders` on the main thread when `WorkLeft` hits 0. Anything that treats a building as working must skip it: `ProductionSystem` and `CollectorSystem` (query `.WithNone`-style early-out), `CrewService.RefreshStaff` / `RefreshPower` / `RoleOf` / quarters count / dock lookup, `CrewJobBoard` (`Built()` filter in `BuildNeeds`, `OpenNeeds`, `Plan`), and `CrewPower.Solve` (nodes and users flagged `UnderConstruction` are dropped). Builders write the component from the main thread only, never from a Burst job.

## CrewCondition factor (crew wear, C6c)

`CrewCondition { float Value }` (100 = new, 0 = broken) is an optional component on a **built** crew building that wears (`CrewWear.Wears(id)`: harvesters, production buildings, plants, the dock; not poles, piles, quarters, the lab or a site). Absent = as new, so other worlds, old saves and a building not yet given one need nothing. `CrewService.TickWear` adds it at 100 and wears it on the main thread (a couple of times a second); `BuildingPlacer.PlaceBuilding(..., crewWear)` restores a saved one; `CrewHauler.TickBuilders` repairs it. It is one more factor beside `CrewStaff.WorkMult` and `CrewPowered.Ratio`: `ProductionSystem` and `CollectorSystem` do `crewMult *= CrewWear.Factor(value)` and skip a building at 0 (`CrewWear.Factor` is a plain static float function, safe in Burst). `CrewPower.PlantSupply(..., condition)` and `CrewTrucks.LoadPerSecond(..., condition)` multiply the plant's eV and the dock's load rate by the same factor, and a broken building is not "working", so it draws no power. The condition is only ever written from the main thread, never from a Burst job.
