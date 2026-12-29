# Crew C0 spike: walking workers at scale (results)

**Status:** spike done 2026-12-07 on `feat/crew-c0-spike` (Editor numbers). **Device test pending** (owner checklist below).
**Plan:** `docs/agents/tasks/archive/feature-metallurgy-workers.md` (branch `docs/crew-plan`), phase C0 + the Logistics/Pathing rules.
**Question:** can ~200 walking workers with grid pathfinding run at 30 fps on a low-end Android phone?

**Answer (Editor + assumed scaling): GO.** The crew simulation is a small slice of the frame. At 200 agents on a 60x60
grid it costs about 0.3 ms of CPU per frame on the dev PC, about 2.5 ms at an assumed 8x slower phone, against a
33.3 ms budget at 30 fps. The only real cost is a **flow-field rebuild when an obstacle changes**, a one-frame spike
that C4 must spread over frames (see "Recommended approach"). **Largest grid for 200 agents: 60x60** (the biggest
tested; the game's maps are 22x22 today). Rendering cost on a phone GPU is not measured yet: that is the device test.

## What was built

All in namespace `MobileIdleBuilder.Crew`, folder `Assets/Scripts/Crew/` (nothing runs in the game: the move system
requires the `CrewNav` singleton, which only the dev scene creates).

| File | What |
|---|---|
| `CrewFlowFields.cs` | `CrewFlowField` (Burst-safe Dijkstra, 8 neighbours, cost 10 straight / 14 diagonal, no cutting a blocked corner; `TryNextCell` picks the neighbour minimising cost + step), `BuildFlowFieldJob` (Burst `IJobParallelFor`, one destination per index), `CrewFlowFieldCache` (walkable grid, one cached field per destination cell, `ObstacleVersion` makes every field stale on any obstacle change, `RebuildStale`). |
| `CrewComponents.cs` | `CrewAgent` (position, cell, target, speed, state, timer, heading, rng seed), `CrewAgentState` (Walking / Arrived / Confused), `CrewNav` singleton (read-only views of the cache arrays), `CrewSpikeStats` (timings). |
| `CrewSteering.cs` | Per-agent rules: follow the field, separation push (radius 0.35 cell), slide along walls and never enter a blocked cell, Confused when no neighbour has a path (re-tries another destination after 4 s, like a job returning to the board), Arrived pause then ping-pong to another destination. |
| `CrewMoveSystem.cs` | ISystem: Burst counting sort of agents by cell (`BinAgentsJob`), then Burst parallel `MoveAgentsJob` (IJobEntity). OnUpdate is not Burst only so it can time the jobs. |
| `CrewMeshes.cs` | Code-built worker (172 tris: legs, 8-sided torso, arms, low-poly head, nose), pixel "?" marker, cube, ground quad. |
| `CrewSpikeController.cs` | Dev-scene driver: grid with random 1-3 x 1-3 obstacle blocks (20% fill), 8 destinations, agents, `Graphics.RenderMeshInstanced` drawing (matrices built in a Burst job), IMGUI readout and buttons (agents 50/100/200/400, grid 20/30/40/60, Add obstacle, Benchmark). |
| `Assets/Shaders/CrewInstanced.shader` | Tiny URP unlit + fake light, `multi_compile_instancing`; added to `GraphicsSettings` `m_AlwaysIncludedShaders`. |
| `Assets/Scenes/Dev/CrewSpike.unity` | Camera, light, the controller. Plays on its own (StartSceneDefaults dev-scene rule), no save. |
| `Assets/Scripts/Tests/CrewSpikeTests.cs` | 11 EditMode tests: octile costs on an open grid, around a wall without corner cutting (hand-computed 68 / 64), enclosed cell unreachable, 25 random grids against a brute-force Bellman-Ford, greedy walk cost = field value, no path -> Confused (and recovers when the wall opens), the ECS system marks a walled-off agent Confused, agents never enter blocked cells, destination cache per cell, obstacle change invalidates and the rebuilt field goes around, worker mesh < 600 tris. |

## Measurements (Editor, Play mode, CrewSpike scene)

PC: AMD Ryzen 7 2700X (8 cores / 16 threads), RTX 3060, Unity 6000.3.6f1 Editor, Burst on with safety checks
(Editor defaults). 8 destinations, 20% obstacle fill. 1.5 s warm-up, 4 s sample; rebuild = average of 8 obstacle adds.

| Grid | Agents | Frame avg / p95 ms (Editor) | Move system avg / max ms (parallel) | Move avg ms (1 thread) | Render prep ms | Rebuild all 8 fields ms (parallel / 1 thread) | Per field ms (1 thread) |
|---|---|---|---|---|---|---|---|
| 20x20 | 200 | 11.15 / 14.95 | 0.217 / 0.576 | 0.226 | 0.088 | 0.19 / 0.48 | 0.059 |
| 20x20 | 400 | 10.57 / 13.59 | 0.281 / 0.870 | 0.325 | 0.095 | 0.21 / 0.42 | 0.052 |
| 30x30 | 200 | 10.04 / 12.21 | 0.204 / 0.893 | 0.202 | 0.084 | 0.33 / 1.13 | 0.141 |
| 30x30 | 400 | 10.24 / 12.33 | 0.270 / 0.588 | 0.308 | 0.094 | 0.33 / 1.00 | 0.125 |
| 40x40 | 200 | 10.22 / 12.21 | 0.210 / 0.339 | 0.195 | 0.087 | 0.47 / 2.01 | 0.251 |
| 40x40 | 400 | 10.24 / 12.57 | 0.274 / 0.523 | 0.286 | 0.097 | 0.46 / 1.75 | 0.219 |
| 60x60 | 200 | 9.82 / 11.88 | 0.209 / 0.897 | 0.198 | 0.091 | 1.02 / 4.07 | 0.509 |
| 60x60 | 400 | 10.13 / 12.83 | 0.289 / 0.504 | 0.304 | 0.105 | 0.89 / 3.98 | 0.497 |

Extra: 1600 agents on 60x60, move system 0.48 ms (parallel).

Reading the table:
- **Frame time (~10 ms) is the Editor** (Game view, inspector, Editor loop), flat across every row; the crew work
  inside it is the move + render-prep + pathing columns.
- **Move system** barely grows from 200 to 400 agents: most of it is fixed overhead (copying the agent array,
  allocations, scheduling). Single-threaded is no slower at this size, so a phone with weak worker threads loses little.
- **Pathing costs nothing per frame** while obstacles don't change (fields are cached). A change rebuilds every
  destination's field: about 0.5 ms per field on 60x60 single-threaded, roughly proportional to cell count
  (0.06 ms at 20x20, 0.25 ms at 40x40).

## Phone estimate

**Assumption:** a low-end Android phone (e.g. 4x Cortex-A53/A55 class, Mali-G52 class GPU) runs this Burst code
**5-8x slower per core** than the 2700X, with 2-4 usable worker threads. Worst case below uses 8x and single-threaded.

| Per frame, 200 agents | PC | Phone (8x) | Share of 33.3 ms (30 fps) |
|---|---|---|---|
| Move system, 60x60 | 0.20 ms | ~1.6 ms | 5% |
| Render prep (matrices + 4 instanced draws) | 0.09 ms | ~0.7 ms | 2% |
| **Crew total, steady** | ~0.3 ms | **~2.4 ms** | **7%** |
| Obstacle change, 60x60, 8 destinations (1 thread) | 4.1 ms | ~33 ms | one dropped frame |
| Obstacle change, 40x40, 8 destinations (1 thread) | 2.0 ms | ~16 ms | half a frame |
| Obstacle change, 60x60, 1 field | 0.5 ms | ~4 ms | 12% |

- **200 agents fit comfortably at 60x60** for steady walking; 400 do too (~2.5-3 ms).
- **Largest grid for 200 agents: 60x60**, as long as rebuilds are spread over frames (one or two fields per frame,
  below). Without that, 40x40 is the largest where rebuilding everything at once stays within a frame on a slow phone.
  Since the cost is per destination, a map with many destinations (C4: every building's input and output, maybe
  30-40) must use the spread-out rebuild at any size.
- The 30 fps question on a phone is really the **rest of the game plus GPU fill**, which this spike can't measure in
  the Editor: see the device checklist.

## Recommended approach for C4

*C4a status (2026-12-08): items 1-4 and 6 are done (`CrewNavHost`, `CrewMoveSystem`, `CrewAgentSync`; see `architecture.md` "Crew on the map"); 5 (rendering) is done with `RenderMeshInstanced`, the uniforms stay C8; 7 is untouched (22x22 maps).*

1. **Keep flow fields per destination** (done C4a: slots are freed when unused) (`CrewFlowFieldCache`): one per building port / dock bay / storage pile, built
   on demand, cached, dropped when the building goes. Memory is 4 bytes x cells per field (60x60 = 14 KB; 40 fields =
   576 KB).
2. **Spread rebuilds over frames** (done C4a: 2 per frame, scheduled). On an obstacle change, mark fields stale and rebuild at most N per frame (N = 2 on
   a phone), nearest/most-used first, and schedule them as jobs that complete before the move system instead of
   `Complete()` on the main thread. Agents keep walking on the old field meanwhile (it is only wrong near the new
   obstacle; `Move` already refuses to enter a blocked cell). Smarter later only if needed: rebuild only fields whose
   region the change touches.
3. **Placing or removing a building = an obstacle change** (done C4a): placement, demolish and grid load call
   `SetBlocked` for the footprint, which bumps the cache's version.
4. **Move system** (done C4a): keep the Burst bin + parallel IJobEntity; schedule it without completing in OnUpdate in the real
   system (the spike completes to time it). Remove the per-frame `ToComponentDataArray` by binning in a job.
5. **Rendering:** `Graphics.RenderMeshInstanced` is enough at 200-400 (render prep 0.1 ms). C8's vertex-animated
   uniforms fit this: one draw per role x uniform x animation, or a per-instance property (needs the
   `UNITY_INSTANCING_BUFFER` path in the shader). BatchRendererGroup only if the device test shows CPU draw cost.
6. **Confused state** (done C4a, site workers stay Confused until a path opens): as built (no neighbour with a path -> Confused, "?" marker, job back to the board after a timeout).
7. **Grid size:** design Metallurgy maps at **up to 60x60** (today's maps are 22x22, so there is a lot of room).

## Risks

- **GPU on low-end phones** not measured: 200 x 172 tris is only ~35k tris, but overdraw, the rest of the scene and
  the HUD are unknown. The device test decides.
- **Rebuild spikes** with many destinations (above). Mitigation is designed, not built.
- **Crowding at a destination:** separation is simple; 50+ agents on one cell jostle. C4 should give each building
  several approach cells (queue slots) instead of one target cell.
- **Thermal throttling** on long sessions can double the phone factor; the steady cost (~2.4 ms) has the margin.
- **Editor numbers** include Burst safety checks (slower than a build) but not IL2CPP/ARM differences.

## Owner checklist: the phone test

The test runs itself. `CrewSpike` is in the build's scene list, and a dev-console command boots the next launch
straight into it, before the game loads anything (no save is read or written there).

1. Make a normal **development** Android build (all scenes, as usual) and install it on the slowest phone you have.
2. In the game, open the dev console (shake) and type **`crew test`**. The game saves and the app closes.
3. **Reopen the app.** It skips the logo and the game and goes straight into the crew test, which runs on its own
   (about 3 minutes; the top line shows the stage). Leave the phone alone and plugged in.
4. When it says **DEVICE TEST DONE**, tap **Copy results** and paste them to Claude (Discord or chat). The report is
   also saved on the phone (path at the bottom) and written to logcat as `[CrewDeviceTest]` lines.
5. Tap **Close app**. The next launch is the normal game. (`crew test cancel` undoes step 2 if you change your mind.)

What it runs (uncapped frame rate, vsync off; workers drawn in 7 role colours, one draw each):

| # | Stage |
|---|---|
| 1 | A+ (2,220 tris), 200 workers, 40x40, game zoom (12 tiles across) |
| 2 | A+, 200 workers, 40x40, whole map |
| 3 | **A+, 200 workers, 60x60, whole map (the pass/fail stage)** |
| 4 | A+, 400 workers, 60x60 |
| 5 | A (524 tris), 200 workers, 60x60 |
| 6 | stand-in (172 tris), 200 workers, 60x60 |
| 7 | Obstacle hitch: 8 obstacles added 1 s apart on stage 3's setup (every path field rebuilds that frame) |
| 8 | 60 s soak on stage 3's setup: first 10 s vs last 10 s (thermal throttling) |

Each stage: 3 s warm-up, 8 s sample; fps, frame avg/p95/p99/max, % of frames over 33 ms, GPU and CPU main-thread
frame time (FrameTimingManager; `enableFrameTimingStats` is on in Player Settings), crew move and render-prep ms.

**Pass:** stage 3 at 30 fps or better with p95 under 33.3 ms, the worst obstacle hitch at most one dropped frame
(66.7 ms), and still 30 fps after the soak. Stages 4-6 show where the cost is if it fails (workers, mesh detail or
the rest of the frame).

The manual buttons (agents, grid, worker detail, Add obstacle, Benchmark) still work when the scene is opened in the
Editor.
