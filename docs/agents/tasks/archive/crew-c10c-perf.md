# C10c: crew world performance

**Required reading:** `docs/agents/README.md`, `architecture.md`, `ecs-patterns.md`, `docs/agents/crew-world.md`
(its "where to look" table), `tasks/crew-c0-spike-results.md` (the spike's numbers, the phone estimate and the
device checklist), `testing.md`.

**Status:** done, shipped with the Engineering (crew) world; archived 2026-12-29 (audit #1057). For current behaviour read `docs/agents/crew-world.md`. The status below is history.
**Status at the time:** done 2026-12-09 (phase 1 audit + phase 2 fixes, benchmarks, `crew perf`). **Size:** M. **Suggested model:** Sonnet (audit + implement), Opus (review).
**Branch:** `feat/c10c-crew-perf` from `origin/integration/engineering`, cut **after C10b merges** (the owner said go
2026-12-09). The PR targets `integration/engineering`.

## Why

C0 measured the spike, about 200 walking agents with flow fields, at about 0.3 ms a frame on the dev PC, and estimated
about 2.5 ms on a low-end phone. Nothing has been measured since. The real crew world now runs a lot more:
- the job board and hauler;
- trucks and piles;
- power networks;
- construction and wear;
- heat;
- the lab;
- the megastructure site;
- the hint poller;
- the crew panel and inspector refreshes;
- the instanced worker drawing.

All of this runs at up to 100 crew (`crew` cap) on a map that grows with Grid Expansion. The world goes to players on
phones in the soft launch. The owner's phone test (`crew test`) is still pending.

**This Editor is never put in Play mode by an agent.** Measure through EditMode tests and code review. The owner does
the on-device part.

## Phase 1: audit (read only, no edits)

The C10b agent is still working in this tree. Until it finishes, **don't edit, stage or compile anything**, and don't
use Unity MCP for anything but reading the console.

Read every per-frame and per-tick crew path:
- `CrewService` update and `RefreshStaff`;
- `CrewJobBoard`, `CrewHauler`, `CrewAgentSync`, `CrewMoveSystem` / flow-field rebuilds (`CrewFlowFieldCache`,
  `ObstacleVersion`);
- `CrewBuild`, wear, `CrewPowered` and power networks, `CrewHeat`, `CrewMegasite`, the dock and trucks;
- `CrewHintService`, `TutorialOverlayController`'s crew polling;
- the crew UI (panel, Jobs view, inspector rows: how often they rebuild);
- worker rendering;
- `CrewIdleAnalyzer` on resume.

For each, write down:
- how often it runs (every frame, every tick, once a second, on change);
- what it costs, and how that grows with crew count, buildings and grid size (for example O(jobs x workers), or a
  LINQ scan of all entities per frame);
- **GC allocations** per frame or tick (LINQ, closures, `new List`, string formatting, boxing, `foreach` over
  interfaces);
- managed vs Burst code;
- anything that does a full flow-field rebuild on a common event (placing a pile, a construction site finishing).

Rank the findings by expected cost at 100 crew, 40 buildings and the largest grid. Put the audit in your report.

## Phase 2: measure and fix

Start only after I message you that C10b is committed and the branch is cut.

1. **EditMode benchmarks** (`CrewPerfTests`, category `Perf`, excluded from the normal CI run if the test framework
   allows; otherwise keep them under about 2 s total):
   - Build a synthetic crew world through the same pure classes the live code uses: 100 workers of mixed roles,
     about 40 buildings over the whole chain, 3 piles, the dock, the lab, an active megastructure site, the largest
     grid.
   - Time a steady tick of the job board and the hauler, and a flow-field rebuild after one obstacle change.
   - Assert **0 GC alloc per steady tick** where the code allows (`Is.Not.AllocatingGCMemory()`), and a generous time
     ceiling (for example 2 ms on the dev PC).
   - Log the numbers.
2. **Fix the top findings.** Fix what's cheap and safe:
   - allocation-free loops;
   - cached queries and lists;
   - throttled UI refreshes;
   - incremental or deferred flow-field rebuilds spread over frames, as C0 recommended.

   Don't change gameplay rules; tests must stay green. Big rewrites, such as moving managed code to Burst, go in the
   report as recommendations, not in this PR.
3. **A dev command for the phone test:** `crew perf <n>` in the live crew world. It hires up to n workers of mixed
   roles at no cost (dev only, like `crew money`). It also shows a small on-screen readout:
   - frame ms avg and p95 over 5 s;
   - crew systems ms;
   - GC allocs a second;
   - flow-field rebuilds a second.

   If `crew test` (C0) already has a readout, reuse it. The owner runs `crew perf 100` on the phone.
4. **The device checklist:** add a C10 check `perf-device` to `docs/testing/engineering-playtest.html`. It says what to
   run on the phone and what numbers to log in the notes: fps, the readout values, phone model. Update the existing
   `perf` check if it overlaps. Keep the check ids.
5. **Docs:** add a "Performance" section to `crew-world.md`: costs per system, the benchmark numbers, the budget, and
   the remaining recommendations.

## Rules

- Never stage `Assets/Resources/Fonts/Exo2-Bold SDF.asset` or `Assets/_Recovery*`.
- No Play mode, no PlayMode tests via MCP, no worktrees.
- Phase 2: after code changes, check the console for `error CS`, then run the full EditMode suite through MCP.
- Don't commit. Report:
  - the audit ranking;
  - what you fixed, with before and after benchmark numbers;
  - the new dev command;
  - test counts;
  - recommendations left for later.
