# Focus: performance (Tuesday)

Unity Project Auditor ran on this checkout for Android (Release code). Its findings for our own code, assets and
settings are in `audit-in/project-auditor.json` (by category, worst first). If the file is missing, the auditor job
failed; say so in the Summary and audit by reading code alone.

1. Triage the auditor output. Its code rules fire on any allocation or slow API anywhere; only per-frame and
   per-item paths matter. Confirm a finding only when the call sits on a hot path (`Update`, `LateUpdate`,
   ECS systems' `OnUpdate`, belt and conveyor item movement, UI refresh loops, anything per item or per building).
   Group repeats of one rule into one finding with the worst locations.
2. Then read the hot paths yourself for what the auditor misses: LINQ or boxing in per-frame code, `GetComponent`
   or `Find` per frame, string building for UI every frame instead of on change, UI Toolkit layout thrash
   (style changes that force relayout each frame), unbounded lists, material or mesh instantiation per item,
   coroutines or allocations in the ECS/MonoBehaviour bridge, work done for off-screen objects.
3. Asset and settings findings (texture sizes and compression, mesh read/write, audio load type, shader variants,
   quality and player settings) matter on low-end Android. Report the ones with real memory or build-size impact.

Mobile frame budget is the yardstick: name the likely cost (allocations per frame, ms, MB) where you can.
