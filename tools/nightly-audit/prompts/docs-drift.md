# Focus: docs drift (Saturday)

Agents and people work from `docs/agents/`, `CLAUDE.md` and `docs/runbooks/`. A wrong doc sends the next session in
the wrong direction, so drift is a real defect here.

- For each `docs/agents/` doc, check its concrete claims against the code: class and file names, method names,
  JSON fields, numbers in `docs/agents/economy-balance.md` against `Assets/Data/game_data.json`, flows and init
  order. Start with the docs touched least recently relative to the code they describe
  (`git log -1 --format=%cs -- <doc>` vs the code paths).
- `CLAUDE.md` rules that name files, scripts or settings that no longer exist.
- Runbooks whose commands, secret names or workflow names no longer match `.github/workflows/`.
- `docs/launch-schedule.html`: tasks marked done whose work is not in the code, or open tasks whose work landed.

Each finding: the doc and line, what it says, what the code says (file:line), and the corrected text.
