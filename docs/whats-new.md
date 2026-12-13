<!--
  Player-facing notes for the NEXT release (#502). When integration merges into release/**, CI publishes
  this text to Remote Config (whatsnew.notes, with the build's version as whatsnew.version) and every player
  on that build or newer sees it once. Rewrite it in the integration -> release PR; leave it unchanged for a
  hotfix and nobody sees the same notes twice. Plain text, one "- " point per line (the game font has no bullet glyph), under 1,200 characters.
  What testers should check goes in docs/what-to-test.md instead. Never name features that are switched off on phones
  (engineering.enabled, for one).
  HTML comments like this one are stripped. See scripts/whats_new.py.
-->
- The prestige currency has a name: Higgs Bosons, with a new symbol to match.
- Sort items right on the belt. Research Belt Filters, then choose which item leaves by each side of a split. They replace the Filter building.
- Items now glide smoothly along belts instead of jumping from tile to tile.
- Chemistry has a new closed cycle, the Lime Cycle.
- The Codex has tabs, and every item tells you what it is and where it is used in real life.
- Power Relays can be rotated. They start with a shorter reach, and upgrades extend it.
- Research costs after the early game have been rebalanced.
- Fixed: some late Biology upgrades showed the wrong cost.
