<!--
  Player-facing notes for the NEXT release (#502). When integration merges into release/**, CI publishes
  this text to Remote Config (whatsnew.notes, with the build's version as whatsnew.version) and every player
  on that build or newer sees it once. Rewrite it in the integration -> release PR; leave it unchanged for a
  hotfix and nobody sees the same notes twice. Plain text, one "- " point per line (the game font has no bullet glyph), under 1,200 characters.
  What testers should check goes in docs/what-to-test.md instead. Never name features that are switched off on phones
  (engineering.enabled, for one).
  HTML comments like this one are stripped. See scripts/whats_new.py.
-->
- See it before you build it: placing a building shows its own see-through model, and belts show their whole route before you confirm.
- The Lepton Field is now called the Electron Field, since electrons are what it makes.
- A quicker start: the first two research projects finish in seconds, and the Builder opens on the tab you need.
