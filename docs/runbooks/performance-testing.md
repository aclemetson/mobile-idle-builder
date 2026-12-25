# Performance testing on a phone

How to collect frame-time numbers on a real device, for the pre-beta performance task (launch schedule p6, January 4-13) and the
two #958 audit findings that need a phone before we change code:

- **#958 item 2:** every building runs its animation script every frame, on screen or not.
- **#958 item 5:** the building inspector rebuilt its whole panel twice a second. 0.8.33 stopped the restyle (no change on the S25+); the Editor profile (2026-12-21) showed the rebuild itself is the spike, so it now runs once a second, with `Inspector.*` profiler markers for the next capture.

Needs a **dev build** (the dev console only exists in dev builds and the Editor).

## The readout

Open the dev console (shake the phone three times; the backtick key in the Editor) and type:

| Command | What it does |
|---|---|
| `perf` | Shows the readout (top left). Numbers cover the last 5 seconds. |
| `perf uncap` | Lifts the 30 fps cap while you measure, so frame time shows the real headroom. `perf cap` puts it back. |
| `perf anim off` / `perf anim on` | Pauses or resumes every building's animation script (item 2). |
| `perf copy` | Copies the readout plus the phone's model, GPU, memory, screen, quality level and game version. Paste it into chat. |
| `perf off` | Hides the readout and restores the frame cap and the animations. |

What the lines mean:

- **frame**: time between frames, average and p95 (the slowest 5%). Capped at 33 ms unless `perf uncap`.
- **scripts**: main-thread time from the start of Update to the end of PreLateUpdate (ECS systems, MonoBehaviour Update and LateUpdate). Not affected by the cap. This is the number for item 2.
- **main thread**: the whole main-thread frame, including UI Toolkit and render submission, but not the wait for the next frame. The number for item 5.
- **GC alloc**: managed memory allocated a second, the heap size and how many garbage collections ran in the last 5 s. Our dev builds are not Unity development players, so they show "(heap growth)": the sum of the heap's growth between frames, which reads a little low (memory freed in the same frame is missed) but tracks the allocation rate. Each collection can cause a hitch on Android, so fewer is better.
- **building anims**: how many building animation scripts are in the scene, and whether they are paused.

## Steps

Use a save with a big factory (many buildings and belts). Leave the phone still for 5 seconds before each `perf copy`, so the
5-second window holds only that state. Close other apps; plug the phone in or keep the battery above 30% (battery saver slows the CPU).

1. `perf`, then `perf uncap`. Wait 5 s. `perf copy` and paste: **baseline**.
2. `perf anim off`. Wait 5 s. `perf copy`: **animations off**. The drop in *scripts* is what item 2 would save at most.
3. `perf anim on`. Tap a busy building to open its inspector. Wait 5 s. `perf copy`: **inspector open**. Compare *main thread*
   (and its p95) with the baseline; the difference is item 5's cost plus the rest of the open panel.
4. Optional: repeat step 1 in each world (Physics, Chemistry, Biology) and zoomed out vs zoomed in.
5. `perf off`.

Best on a low-end Android phone (the audit's target: Mali-G52 / Adreno 610 class), then on the iPad for comparison.

## What decides the fix

- Item 2 is worth doing if *scripts* drops by more than about 1 ms with the animations off. The fix: write material values
  only on change, move steady motion into shaders, and skip off-screen buildings.
- Item 5 is worth doing if *main thread* p95 rises by more than about 2 ms with the inspector open. The fix: `ElementReuse.Take`
  touches the class list only when it changes, and progress bars use `style.scale` instead of a width percent.
